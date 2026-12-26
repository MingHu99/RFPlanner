using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Storage;

/// <summary>
/// High-performance SQLite component library store with composite indexes,
/// relative-path asset vault (S2P / PDF / Matching), and .rflib ZIP packaging.
/// </summary>
public sealed partial class LibraryDatabase
{
    private readonly string _dbPath;
    private readonly string _libraryRootDir;
    private readonly string _connStr;

    public string DbPath => _dbPath;
    public string LibraryRootDir => _libraryRootDir;

    public LibraryDatabase(string dbPath, string? libraryRootDir = null)
    {
        _dbPath = Path.GetFullPath(dbPath);
        _libraryRootDir = Path.GetFullPath(libraryRootDir ?? Path.GetDirectoryName(_dbPath) ?? WorkspacePaths.LibraryDir());
        Directory.CreateDirectory(Path.GetDirectoryName(_dbPath)!);
        Directory.CreateDirectory(_libraryRootDir);
        _connStr = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Default
        }.ToString();
        InitializeSchema();
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connStr);
        try
        {
            conn.Open();
            using var pragma = conn.CreateCommand();
            pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
            pragma.ExecuteNonQuery();
            return conn;
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    private void InitializeSchema()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;

            CREATE TABLE IF NOT EXISTS components (
                id TEXT PRIMARY KEY,
                vendor TEXT NOT NULL,
                part_number TEXT NOT NULL,
                name TEXT NOT NULL,
                kind INTEGER NOT NULL,
                freq_range TEXT NOT NULL DEFAULT '',
                freq_min_mhz REAL,
                freq_max_mhz REAL,
                gain_db REAL NOT NULL,
                nf_db REAL NOT NULL,
                oip3_dbm REAL,
                oip2_dbm REAL,
                op1db_dbm REAL,
                vswr_in REAL NOT NULL DEFAULT 1.5,
                vswr_out REAL NOT NULL DEFAULT 1.5,
                pack_name TEXT NOT NULL DEFAULT '内置标准库',
                notes TEXT NOT NULL DEFAULT '',
                matching_notes TEXT NOT NULL DEFAULT '',
                stage_json TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_comp_vendor ON components(vendor COLLATE NOCASE);
            CREATE INDEX IF NOT EXISTS idx_comp_kind ON components(kind);
            CREATE INDEX IF NOT EXISTS idx_comp_vendor_kind ON components(vendor COLLATE NOCASE, kind);
            CREATE INDEX IF NOT EXISTS idx_comp_gain ON components(gain_db);
            CREATE INDEX IF NOT EXISTS idx_comp_nf ON components(nf_db);
            CREATE INDEX IF NOT EXISTS idx_comp_oip3 ON components(oip3_dbm);
            CREATE INDEX IF NOT EXISTS idx_comp_part ON components(part_number COLLATE NOCASE);
            CREATE INDEX IF NOT EXISTS idx_comp_freq ON components(freq_min_mhz, freq_max_mhz);

            CREATE TABLE IF NOT EXISTS component_assets (
                id TEXT PRIMARY KEY,
                component_id TEXT NOT NULL REFERENCES components(id) ON DELETE CASCADE,
                kind INTEGER NOT NULL,
                label TEXT NOT NULL DEFAULT '',
                relative_path TEXT NOT NULL,
                is_default INTEGER NOT NULL DEFAULT 0,
                notes TEXT NOT NULL DEFAULT ''
            );

            CREATE INDEX IF NOT EXISTS idx_assets_comp ON component_assets(component_id, kind);
            CREATE TABLE IF NOT EXISTS library_meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS deleted_builtins (component_id TEXT PRIMARY KEY);
            """;
        cmd.ExecuteNonQuery();
    }

    public int GetTotalCount()
    {
        using var conn = OpenConnection();
        return GetTotalCountInternal(conn);
    }

    public List<LibraryEntry> LoadAllEntries()
    {
        using var conn = OpenConnection();
        var entries = new List<LibraryEntry>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT id, vendor, freq_range, freq_min_mhz, freq_max_mhz, pack_name, notes, matching_notes, stage_json
                FROM components
                WHERE kind <> @adcKind
                ORDER BY vendor COLLATE NOCASE, part_number COLLATE NOCASE;
                """;
            cmd.Parameters.AddWithValue("@adcKind", ProjectStorage.LegacyAdcStageKindValue);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                entries.Add(ReadEntryRow(reader));
        }
        AttachAssetsToEntries(conn, entries);
        return entries;
    }

    public LibraryEntry? GetById(string id)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, vendor, freq_range, freq_min_mhz, freq_max_mhz, pack_name, notes, matching_notes, stage_json
            FROM components WHERE id = @id AND kind <> @adcKind LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@adcKind", ProjectStorage.LegacyAdcStageKindValue);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        var entry = ReadEntryRow(reader);
        reader.Close();
        AttachAssetsToEntries(conn, new List<LibraryEntry> { entry });
        return entry;
    }

    public void UpsertEntry(LibraryEntry entry, bool replaceAssets = false)
    {
        if (entry?.Stage == null || !Enum.IsDefined(entry.Stage.Kind)) return;
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction(deferred: false);
        List<string>? oldPaths = replaceAssets ? CollectComponentAssetPaths(conn, tx, entry.Id) : null;
        UpsertEntryInternal(conn, tx, entry, replaceAssets);
        tx.Commit();
        if (oldPaths != null && oldPaths.Count > 0)
            TryGarbageCollectOrphanAssets(conn, oldPaths);
    }

    public (int Added, int Updated) UpsertBatch(
        IEnumerable<LibraryEntry> incoming,
        bool matchByVendorPartKind = true,
        bool preserveSubSpecsOnUpdate = false)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction(deferred: false);
        var result = UpsertBatchInternal(conn, tx, incoming, matchByVendorPartKind, preserveSubSpecsOnUpdate);
        tx.Commit();
        return result;
    }

    private (int Added, int Updated) UpsertBatchInternal(
        SqliteConnection conn, SqliteTransaction tx, IEnumerable<LibraryEntry> incoming, bool matchByVendorPartKind, bool preserveSubSpecsOnUpdate = false)
    {
        int added = 0, updated = 0;

        foreach (var raw in incoming)
        {
            if (raw?.Stage == null || !Enum.IsDefined(raw.Stage.Kind)) continue;
            var item = NormalizeEntry(raw);

            string? existingId = null;
            if (matchByVendorPartKind)
            {
                using var find = conn.CreateCommand();
                find.Transaction = tx;
                find.CommandText = """
                    SELECT id FROM components
                    WHERE vendor = @v COLLATE NOCASE AND part_number = @p COLLATE NOCASE AND kind = @k
                    LIMIT 1;
                    """;
                find.Parameters.AddWithValue("@v", item.Vendor);
                find.Parameters.AddWithValue("@p", item.Stage.PartNumber);
                find.Parameters.AddWithValue("@k", (int)item.Stage.Kind);
                existingId = find.ExecuteScalar() as string;
            }
            else
            {
                using var find = conn.CreateCommand();
                find.Transaction = tx;
                find.CommandText = "SELECT id FROM components WHERE id = @id LIMIT 1;";
                find.Parameters.AddWithValue("@id", item.Id);
                existingId = find.ExecuteScalar() as string;
            }

            if (existingId != null)
            {
                if (preserveSubSpecsOnUpdate)
                {
                    using var load = conn.CreateCommand();
                    load.Transaction = tx;
                    load.CommandText = "SELECT id, vendor, freq_range, freq_min_mhz, freq_max_mhz, pack_name, notes, matching_notes, stage_json FROM components WHERE id = @id LIMIT 1;";
                    load.Parameters.AddWithValue("@id", existingId);
                    using var r = load.ExecuteReader();
                    if (r.Read())
                    {
                        var existing = ReadEntryRow(r);
                        MergeFlatCsvFieldsIntoExisting(existing, item);
                    }
                }
                item.Id = existingId;
                item.Stage.Id = existingId;
                updated++;
            }
            else
            {
                if (matchByVendorPartKind)
                    EnsureUniqueLocalComponentId(conn, tx, item);
                added++;
            }

            UpsertEntryInternal(conn, tx, item, replaceAssets: false);
        }

        return (added, updated);
    }

    private static LibraryEntry NormalizeEntry(LibraryEntry e)
    {
        e.Vendor = string.IsNullOrWhiteSpace(e.Vendor) ? "Custom" : e.Vendor.Trim();
        if (!Enum.IsDefined(e.Stage.Kind)) e.Stage.Kind = StageKind.Amplifier;
        e.Stage.Name = string.IsNullOrWhiteSpace(e.Stage.Name) ? e.Stage.Kind.DisplayName() : e.Stage.Name.Trim();
        e.Stage.PartNumber = string.IsNullOrWhiteSpace(e.Stage.PartNumber) ? e.Stage.Name : e.Stage.PartNumber.Trim();
        if (string.IsNullOrWhiteSpace(e.Id)) e.Id = $"lib-{Guid.NewGuid().ToString("N")[..8]}";
        e.Stage.Id = e.Id;
        if (string.IsNullOrWhiteSpace(e.PackName)) e.PackName = "内置标准库";
        e.Assets ??= new List<LibraryAsset>();
        e.Assets.RemoveAll(a => a == null);

        if (!double.IsFinite(e.Stage.GainDb)) e.Stage.GainDb = 0.0;
        if (e.Stage.Kind.IsPassive())
        {
            e.Stage.GainDb = Math.Min(e.Stage.GainDb, 0.0);
            e.Stage.NfDb = Math.Max(-e.Stage.GainDb, 0.0);
        }
        else
        {
            e.Stage.NfDb = double.IsFinite(e.Stage.NfDb) ? Math.Max(e.Stage.NfDb, 0.0) : 0.0;
        }
        e.Stage.VswrIn = double.IsFinite(e.Stage.VswrIn) ? Math.Clamp(e.Stage.VswrIn, 1.0, 20.0) : 1.5;
        e.Stage.VswrOut = double.IsFinite(e.Stage.VswrOut) ? Math.Clamp(e.Stage.VswrOut, 1.0, 20.0) : 1.5;
        if (e.Stage.Oip3Dbm.HasValue && !double.IsFinite(e.Stage.Oip3Dbm.Value)) e.Stage.Oip3Dbm = null;
        if (e.Stage.Oip2Dbm.HasValue && !double.IsFinite(e.Stage.Oip2Dbm.Value)) e.Stage.Oip2Dbm = null;
        if (e.Stage.Op1dbDbm.HasValue && !double.IsFinite(e.Stage.Op1dbDbm.Value)) e.Stage.Op1dbDbm = null;

        if (e.Stage.Kind == StageKind.SwitchFilterBank && e.Stage.FilterBank == null)
            e.Stage.FilterBank = FilterBankSpec.DefaultBroadband4Band();
        e.EnsureParsedFreqBounds();
        return e;
    }

    private void UpsertEntryInternal(SqliteConnection conn, SqliteTransaction tx, LibraryEntry entry, bool replaceAssets = false, bool clearDeletedTombstone = true)
    {
        NormalizeEntry(entry);
        string stageJson = JsonSerializer.Serialize(entry.Stage, ProjectStorage.JsonOptions);

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO components (
                id, vendor, part_number, name, kind, freq_range, freq_min_mhz, freq_max_mhz,
                gain_db, nf_db, oip3_dbm, oip2_dbm, op1db_dbm, vswr_in, vswr_out,
                pack_name, notes, matching_notes, stage_json, updated_utc
            ) VALUES (
                @id, @vendor, @part, @name, @kind, @freq, @fmin, @fmax,
                @gain, @nf, @oip3, @oip2, @op1, @vin, @vout,
                @pack, @notes, @match, @sjson, @utc
            )
            ON CONFLICT(id) DO UPDATE SET
                vendor = excluded.vendor,
                part_number = excluded.part_number,
                name = excluded.name,
                kind = excluded.kind,
                freq_range = excluded.freq_range,
                freq_min_mhz = excluded.freq_min_mhz,
                freq_max_mhz = excluded.freq_max_mhz,
                gain_db = excluded.gain_db,
                nf_db = excluded.nf_db,
                oip3_dbm = excluded.oip3_dbm,
                oip2_dbm = excluded.oip2_dbm,
                op1db_dbm = excluded.op1db_dbm,
                vswr_in = excluded.vswr_in,
                vswr_out = excluded.vswr_out,
                pack_name = excluded.pack_name,
                notes = excluded.notes,
                matching_notes = excluded.matching_notes,
                stage_json = excluded.stage_json,
                updated_utc = excluded.updated_utc;
            """;
        cmd.Parameters.AddWithValue("@id", entry.Id);
        cmd.Parameters.AddWithValue("@vendor", entry.Vendor);
        cmd.Parameters.AddWithValue("@part", entry.Stage.PartNumber ?? "");
        cmd.Parameters.AddWithValue("@name", entry.Stage.Name ?? "");
        cmd.Parameters.AddWithValue("@kind", (int)entry.Stage.Kind);
        cmd.Parameters.AddWithValue("@freq", entry.FreqRange ?? "");
        cmd.Parameters.AddWithValue("@fmin", (object?)entry.FreqMinMhz ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@fmax", (object?)entry.FreqMaxMhz ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@gain", entry.Stage.GainDb);
        cmd.Parameters.AddWithValue("@nf", entry.Stage.NfDb);
        cmd.Parameters.AddWithValue("@oip3", (object?)entry.Stage.Oip3Dbm ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@oip2", (object?)entry.Stage.Oip2Dbm ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@op1", (object?)entry.Stage.Op1dbDbm ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@vin", entry.Stage.VswrIn);
        cmd.Parameters.AddWithValue("@vout", entry.Stage.VswrOut);
        cmd.Parameters.AddWithValue("@pack", entry.PackName ?? "内置标准库");
        cmd.Parameters.AddWithValue("@notes", entry.Notes ?? "");
        cmd.Parameters.AddWithValue("@match", entry.MatchingNotes ?? "");
        cmd.Parameters.AddWithValue("@sjson", stageJson);
        cmd.Parameters.AddWithValue("@utc", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
        if (clearDeletedTombstone)
            ClearDeletedBuiltinInternal(conn, tx, entry.Id);

        var keptAssetIds = new HashSet<string>(StringComparer.Ordinal);
        if (entry.Assets.Count > 0)
        {
            foreach (var asset in entry.Assets)
            {
                if (string.IsNullOrWhiteSpace(asset.RelativePath)) continue;
                asset.ComponentId = entry.Id;
                if (UpsertAssetInternal(conn, tx, asset))
                    keptAssetIds.Add(asset.Id);
            }
        }

        if (replaceAssets)
        {
            if (keptAssetIds.Count == 0)
            {
                using var delAll = conn.CreateCommand();
                delAll.Transaction = tx;
                delAll.CommandText = "DELETE FROM component_assets WHERE component_id = @cid;";
                delAll.Parameters.AddWithValue("@cid", entry.Id);
                delAll.ExecuteNonQuery();
            }
            else
            {
                using var delOmitted = conn.CreateCommand();
                delOmitted.Transaction = tx;
                var idParams = new List<string>(keptAssetIds.Count);
                int idx = 0;
                foreach (var keepId in keptAssetIds)
                {
                    string p = $"@ka{idx++}";
                    idParams.Add(p);
                    delOmitted.Parameters.AddWithValue(p, keepId);
                }
                delOmitted.CommandText = $"DELETE FROM component_assets WHERE component_id = @cid AND id NOT IN ({string.Join(",", idParams)});";
                delOmitted.Parameters.AddWithValue("@cid", entry.Id);
                delOmitted.ExecuteNonQuery();

                using var promoteDef = conn.CreateCommand();
                promoteDef.Transaction = tx;
                promoteDef.CommandText = """
                    UPDATE component_assets SET is_default = 1
                    WHERE id IN (
                        SELECT MIN(id) FROM component_assets
                        WHERE component_id = @cid
                        GROUP BY kind
                        HAVING MAX(is_default) = 0
                    );
                    """;
                promoteDef.Parameters.AddWithValue("@cid", entry.Id);
                promoteDef.ExecuteNonQuery();
            }
        }
    }

    private bool UpsertAssetInternal(SqliteConnection conn, SqliteTransaction tx, LibraryAsset asset)
    {
        if (!TryNormalizeManagedAssetRelPath(asset.RelativePath, out string normPath) || ResolveSafePath(normPath) == null) return false;
        if (IsAssetOwnedByOtherComponent(conn, tx, normPath, asset.ComponentId)) return false;
        asset.RelativePath = normPath;

        // 1. Prefer existing asset row for the same (component_id, kind, relative_path) so re-imports are idempotent.
        string? sameOwnerPathId = null;
        using (var findSame = conn.CreateCommand())
        {
            findSame.Transaction = tx;
            findSame.CommandText = "SELECT id FROM component_assets WHERE component_id = @cid AND kind = @kind AND relative_path = @path COLLATE NOCASE LIMIT 1;";
            findSame.Parameters.AddWithValue("@cid", asset.ComponentId);
            findSame.Parameters.AddWithValue("@kind", (int)asset.Kind);
            findSame.Parameters.AddWithValue("@path", normPath);
            sameOwnerPathId = findSame.ExecuteScalar() as string;
        }

        if (!string.IsNullOrEmpty(sameOwnerPathId))
        {
            asset.Id = sameOwnerPathId;
        }
        else if (string.IsNullOrWhiteSpace(asset.Id))
        {
            asset.Id = $"ast-{Guid.NewGuid().ToString("N")[..8]}";
        }
        else
        {
            // 2. Prevent cross-component asset ID hijacking: if asset.Id belongs to another component, allocate a fresh ID.
            using var chkOwner = conn.CreateCommand();
            chkOwner.Transaction = tx;
            chkOwner.CommandText = "SELECT component_id FROM component_assets WHERE id = @id LIMIT 1;";
            chkOwner.Parameters.AddWithValue("@id", asset.Id);
            if (chkOwner.ExecuteScalar() is string existingOwner
                && !string.Equals(existingOwner, asset.ComponentId, StringComparison.Ordinal))
            {
                asset.Id = $"ast-{Guid.NewGuid().ToString("N")[..8]}";
            }
        }

        // 3. Enforce single default per (component_id, kind)
        if (asset.IsDefault)
        {
            using var clr = conn.CreateCommand();
            clr.Transaction = tx;
            clr.CommandText = "UPDATE component_assets SET is_default = 0 WHERE component_id = @cid AND kind = @kind AND id <> @id;";
            clr.Parameters.AddWithValue("@cid", asset.ComponentId);
            clr.Parameters.AddWithValue("@kind", (int)asset.Kind);
            clr.Parameters.AddWithValue("@id", asset.Id);
            clr.ExecuteNonQuery();
        }

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO component_assets (id, component_id, kind, label, relative_path, is_default, notes)
            VALUES (@id, @cid, @kind, @label, @path, @def, @notes)
            ON CONFLICT(id) DO UPDATE SET
                kind = excluded.kind,
                label = excluded.label,
                relative_path = excluded.relative_path,
                is_default = excluded.is_default,
                notes = excluded.notes;
            """;
        cmd.Parameters.AddWithValue("@id", asset.Id);
        cmd.Parameters.AddWithValue("@cid", asset.ComponentId);
        cmd.Parameters.AddWithValue("@kind", (int)asset.Kind);
        cmd.Parameters.AddWithValue("@label", asset.Label ?? "");
        cmd.Parameters.AddWithValue("@path", normPath);
        cmd.Parameters.AddWithValue("@def", asset.IsDefault ? 1 : 0);
        cmd.Parameters.AddWithValue("@notes", asset.Notes ?? "");
        cmd.ExecuteNonQuery();
        return true;
    }

    public bool DeleteEntry(string id, bool recordBuiltinTombstone = false)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction(deferred: false);
        var oldPaths = CollectComponentAssetPaths(conn, tx, id);
        int affected;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM components WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", id);
            affected = cmd.ExecuteNonQuery();
        }
        if (affected > 0 && recordBuiltinTombstone)
            RecordDeletedBuiltinInternal(conn, tx, id);
        tx.Commit();
        if (affected > 0 && oldPaths.Count > 0)
            TryGarbageCollectOrphanAssets(conn, oldPaths);
        return affected > 0;
    }

    private static List<string> CollectComponentAssetPaths(SqliteConnection conn, SqliteTransaction tx, string componentId)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(componentId)) return list;
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT relative_path FROM component_assets WHERE component_id = @cid;";
        cmd.Parameters.AddWithValue("@cid", componentId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            string p = r.GetString(0);
            if (!string.IsNullOrWhiteSpace(p)) list.Add(p);
        }
        return list;
    }

    public void UpdateMatchingNotes(string componentId, string matchingNotes)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE components SET matching_notes = @m, updated_utc = @utc WHERE id = @id;";
        cmd.Parameters.AddWithValue("@m", matchingNotes ?? "");
        cmd.Parameters.AddWithValue("@utc", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("@id", componentId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Copies an external S2P / PDF / Matching file into library\assets\{sub}\{vendor}\{part}\
    /// and binds it to the component in SQLite via a portable relative path.
    /// </summary>
    public LibraryAsset AttachAssetFile(string componentId, LibraryAssetKind kind, string sourceFilePath, string? label = null, bool makeDefault = true)
    {
        var entry = GetById(componentId) ?? throw new InvalidOperationException(Pick($"未找到器件 {componentId}", $"Component not found: {componentId}"));
        if (!File.Exists(sourceFilePath)) throw new FileNotFoundException(Pick("找不到目标文件", "Target file not found"), sourceFilePath);

        string safeVendor = WorkspacePaths.SanitizeFileName(entry.Vendor);
        string safePart = WorkspacePaths.SanitizeFileName(entry.Stage.PartNumber);
        string safeFile = WorkspacePaths.SanitizeFileName(Path.GetFileName(sourceFilePath));
        string relPath = $"assets/{kind.SubFolder()}/{safeVendor}/{safePart}/{safeFile}";

        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction(deferred: false);

        // Prevent overwriting another component's vault file when sanitized (vendor, part) collide
        int attempt = 0;
        while (IsAssetOwnedByOtherComponent(conn, tx, relPath, componentId))
        {
            if (++attempt > 16) throw new InvalidOperationException(Pick("无法分配唯一安全附件路径", "Unable to allocate a unique safe attachment path"));
            relPath = $"assets/{kind.SubFolder()}/{safeVendor}/{safePart}/{BuildUniqueVaultFileName(safeFile)}";
        }

        string destAbs = ResolveSafePath(relPath) ?? throw new InvalidOperationException(Pick("非法附件路径", "Invalid attachment path"));
        Directory.CreateDirectory(Path.GetDirectoryName(destAbs)!);
        bool needCopy = !string.Equals(Path.GetFullPath(sourceFilePath), destAbs, StringComparison.OrdinalIgnoreCase);
        string? stagedTmp = null;
        string? backupPath = null;
        bool promoted = false;
        bool createdNew = false;

        try
        {
            if (needCopy)
            {
                stagedTmp = $"{destAbs}.{Guid.NewGuid():N}.tmp";
                File.Copy(sourceFilePath, stagedTmp, overwrite: true);
            }

            // Check existing attachment state INSIDE the transaction (H-9: preserves wasDefault & avoids TOCTOU)
            string? existingAssetId = null;
            bool wasDefault = false;
            using (var chk = conn.CreateCommand())
            {
                chk.Transaction = tx;
                chk.CommandText = "SELECT id, is_default FROM component_assets WHERE component_id = @cid AND kind = @k AND relative_path = @p COLLATE NOCASE LIMIT 1;";
                chk.Parameters.AddWithValue("@cid", componentId);
                chk.Parameters.AddWithValue("@k", (int)kind);
                chk.Parameters.AddWithValue("@p", relPath);
                using var r = chk.ExecuteReader();
                if (r.Read())
                {
                    existingAssetId = r.GetString(0);
                    wasDefault = r.GetInt32(1) != 0;
                }
            }

            bool hasAnyOfKind;
            using (var cntCmd = conn.CreateCommand())
            {
                cntCmd.Transaction = tx;
                cntCmd.CommandText = "SELECT COUNT(*) FROM component_assets WHERE component_id = @cid AND kind = @k;";
                cntCmd.Parameters.AddWithValue("@cid", componentId);
                cntCmd.Parameters.AddWithValue("@k", (int)kind);
                hasAnyOfKind = Convert.ToInt32(cntCmd.ExecuteScalar()) > 0;
            }

            if (makeDefault)
            {
                using var clr = conn.CreateCommand();
                clr.Transaction = tx;
                clr.CommandText = "UPDATE component_assets SET is_default = 0 WHERE component_id = @cid AND kind = @k;";
                clr.Parameters.AddWithValue("@cid", componentId);
                clr.Parameters.AddWithValue("@k", (int)kind);
                clr.ExecuteNonQuery();
            }

            var asset = new LibraryAsset
            {
                Id = existingAssetId ?? $"ast-{Guid.NewGuid().ToString("N")[..8]}",
                ComponentId = componentId,
                Kind = kind,
                Label = string.IsNullOrWhiteSpace(label) ? Path.GetFileNameWithoutExtension(safeFile) : label.Trim(),
                RelativePath = relPath,
                IsDefault = makeDefault || wasDefault || !hasAnyOfKind
            };
            UpsertAssetInternal(conn, tx, asset);

            if (stagedTmp != null)
            {
                if (File.Exists(destAbs))
                {
                    backupPath = $"{destAbs}.{Guid.NewGuid():N}.bak";
                    File.Move(destAbs, backupPath, overwrite: true);
                }
                else
                {
                    createdNew = true;
                }
                File.Move(stagedTmp, destAbs, overwrite: true);
                stagedTmp = null;
                promoted = true;
            }

            tx.Commit();
            if (backupPath != null && File.Exists(backupPath))
            {
                try { File.Delete(backupPath); } catch { }
            }
            return asset;
        }
        catch
        {
            try { tx.Rollback(); } catch { }
            if (stagedTmp != null) { try { if (File.Exists(stagedTmp)) File.Delete(stagedTmp); } catch { } }
            if (backupPath != null && File.Exists(backupPath))
            {
                // Restore original vault asset even if promoting stagedTmp failed before promoted=true!
                try { File.Move(backupPath, destAbs, overwrite: true); } catch { }
            }
            else if (promoted && createdNew)
            {
                try { if (File.Exists(destAbs)) File.Delete(destAbs); } catch { }
            }
            throw;
        }
    }

    public void SetDefaultAsset(string componentId, string assetId, LibraryAssetKind kind)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction(deferred: false);
        using (var clr = conn.CreateCommand())
        {
            clr.Transaction = tx;
            clr.CommandText = "UPDATE component_assets SET is_default = 0 WHERE component_id = @cid AND kind = @k;";
            clr.Parameters.AddWithValue("@cid", componentId);
            clr.Parameters.AddWithValue("@k", (int)kind);
            clr.ExecuteNonQuery();
        }
        int updated;
        using (var set = conn.CreateCommand())
        {
            set.Transaction = tx;
            set.CommandText = "UPDATE component_assets SET is_default = 1 WHERE id = @aid AND component_id = @cid AND kind = @k;";
            set.Parameters.AddWithValue("@aid", assetId);
            set.Parameters.AddWithValue("@cid", componentId);
            set.Parameters.AddWithValue("@k", (int)kind);
            updated = set.ExecuteNonQuery();
        }
        if (updated == 0)
        {
            tx.Rollback();
            return;
        }
        tx.Commit();
    }

    public void RemoveAsset(string assetId)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction(deferred: false);

        string? compId = null;
        int kindVal = 0;
        bool wasDefault = false;
        string? removedRelPath = null;
        using (var sel = conn.CreateCommand())
        {
            sel.Transaction = tx;
            sel.CommandText = "SELECT component_id, kind, is_default, relative_path FROM component_assets WHERE id = @id LIMIT 1;";
            sel.Parameters.AddWithValue("@id", assetId);
            using var r = sel.ExecuteReader();
            if (r.Read())
            {
                compId = r.GetString(0);
                kindVal = r.GetInt32(1);
                wasDefault = r.GetInt32(2) != 0;
                removedRelPath = r.GetString(3);
            }
        }

        using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM component_assets WHERE id = @id;";
            del.Parameters.AddWithValue("@id", assetId);
            del.ExecuteNonQuery();
        }

        // If the deleted asset was the default, promote another remaining asset of the same (component, kind)
        if (wasDefault && !string.IsNullOrEmpty(compId))
        {
            using var prom = conn.CreateCommand();
            prom.Transaction = tx;
            prom.CommandText = """
                UPDATE component_assets SET is_default = 1
                WHERE id = (
                    SELECT id FROM component_assets
                    WHERE component_id = @cid AND kind = @k
                    ORDER BY id ASC LIMIT 1
                );
                """;
            prom.Parameters.AddWithValue("@cid", compId);
            prom.Parameters.AddWithValue("@k", kindVal);
            prom.ExecuteNonQuery();
        }

        tx.Commit();
        if (!string.IsNullOrWhiteSpace(removedRelPath))
            TryGarbageCollectOrphanAssets(conn, [removedRelPath]);
    }

    public string? ResolveSafePath(string? relativePath) =>
        WorkspacePaths.ResolvePathUnderRoot(_libraryRootDir, relativePath);

    /// <summary>
    /// Runs indexed SQLite filtering, vendor aggregation, and numeric sorting in milliseconds even at 100,000+ rows.
    /// </summary>
    public LibraryQueryResult Query(LibraryQuery q)
    {
        using var conn = OpenConnection();

        int totalAll = GetTotalCountInternal(conn);
        var whereParts = new List<string> { "kind <> @adcKind" };
        var baseParams = new List<(string Name, object Value)> { ("@adcKind", ProjectStorage.LegacyAdcStageKindValue) };

        if (q.Kinds != null && q.Kinds.Count > 0)
        {
            var kindNames = new List<string>();
            int ki = 0;
            foreach (var k in q.Kinds)
            {
                string pName = $"@k{ki++}";
                kindNames.Add(pName);
                baseParams.Add((pName, (int)k));
            }
            whereParts.Add($"kind IN ({string.Join(",", kindNames)})");
        }

        if (!string.IsNullOrWhiteSpace(q.SearchText))
        {
            string escaped = q.SearchText.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            var searchClauses = new List<string> { "part_number LIKE @q ESCAPE '\\' OR name LIKE @q ESCAPE '\\' OR vendor LIKE @q ESCAPE '\\' OR freq_range LIKE @q ESCAPE '\\' OR notes LIKE @q ESCAPE '\\' OR matching_notes LIKE @q ESCAPE '\\'" };
            baseParams.Add(("@q", $"%{escaped}%"));
            var (matchKinds, matchAliases) = PresetTextLocalizer.ExpandLibrarySearch(q.SearchText);
            if (matchKinds.Count > 0)
                searchClauses.Add($"kind IN ({string.Join(",", matchKinds.Select(k => (int)k))})");
            for (int ai = 0; ai < matchAliases.Count; ai++)
            {
                string aEsc = matchAliases[ai].Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
                string pName = $"@qa{ai}";
                searchClauses.Add($"name LIKE {pName} ESCAPE '\\'");
                baseParams.Add((pName, $"%{aEsc}%"));
            }
            whereParts.Add($"({string.Join(" OR ", searchClauses)})");
        }

        switch (q.FreqFilter)
        {
            case LibraryFreqFilter.LowAndIf:
                whereParts.Add("(freq_max_mhz IS NOT NULL AND freq_max_mhz <= 3500.0)");
                break;
            case LibraryFreqFilter.Broadband2To18:
                whereParts.Add("(freq_min_mhz IS NOT NULL AND freq_min_mhz <= 3000.0 AND (freq_max_mhz IS NULL OR freq_max_mhz >= 16000.0))");
                break;
            case LibraryFreqFilter.MicrowaveHigh:
                whereParts.Add("((freq_max_mhz IS NOT NULL AND freq_max_mhz >= 6000.0) OR (freq_max_mhz IS NULL AND freq_min_mhz IS NOT NULL))");
                break;
        }

        if (q.MinGainDb.HasValue)
        {
            whereParts.Add("gain_db >= @minGain");
            baseParams.Add(("@minGain", q.MinGainDb.Value));
        }
        if (q.MaxGainDb.HasValue)
        {
            whereParts.Add("gain_db <= @maxGain");
            baseParams.Add(("@maxGain", q.MaxGainDb.Value));
        }
        if (q.MaxNfDb.HasValue)
        {
            whereParts.Add("nf_db <= @maxNf");
            baseParams.Add(("@maxNf", q.MaxNfDb.Value));
        }
        if (q.MinOip3Dbm.HasValue)
        {
            whereParts.Add("(oip3_dbm IS NOT NULL AND oip3_dbm >= @minOip3)");
            baseParams.Add(("@minOip3", q.MinOip3Dbm.Value));
        }

        if (q.OnlyWithS2pScope || q.AssetFilter == LibraryAssetFilter.HasS2p)
            whereParts.Add("EXISTS (SELECT 1 FROM component_assets a WHERE a.component_id = components.id AND a.kind = 0)");
        if (q.AssetFilter == LibraryAssetFilter.HasPdf)
            whereParts.Add("EXISTS (SELECT 1 FROM component_assets a WHERE a.component_id = components.id AND a.kind = 1)");
        else if (q.AssetFilter == LibraryAssetFilter.HasMatching)
            whereParts.Add("(length(trim(matching_notes)) > 0 OR EXISTS (SELECT 1 FROM component_assets a WHERE a.component_id = components.id AND a.kind = 2))");

        string baseWhere = string.Join(" AND ", whereParts);

        // 1. Vendor sidebar counts (all active filters EXCEPT vendor itself)
        var vendorCounts = new List<(string Vendor, int Count)>();
        int totalMatchingAllVendors = 0;
        using (var vCmd = conn.CreateCommand())
        {
            vCmd.CommandText = $"""
                SELECT vendor, COUNT(*) AS cnt
                FROM components
                WHERE {baseWhere}
                GROUP BY vendor COLLATE NOCASE
                ORDER BY cnt DESC, vendor COLLATE NOCASE ASC;
                """;
            foreach (var (name, val) in baseParams) vCmd.Parameters.AddWithValue(name, val);
            using var vr = vCmd.ExecuteReader();
            while (vr.Read())
            {
                string v = vr.GetString(0);
                int c = vr.GetInt32(1);
                vendorCounts.Add((v, c));
                totalMatchingAllVendors += c;
            }
        }

        // Resolve vendor if no longer present under active filters
        string? effectiveVendor = q.Vendor;
        if (!string.IsNullOrWhiteSpace(effectiveVendor) && !vendorCounts.Any(x => string.Equals(x.Vendor, effectiveVendor, StringComparison.OrdinalIgnoreCase)))
            effectiveVendor = null;

        string itemWhere = baseWhere;
        if (!string.IsNullOrWhiteSpace(effectiveVendor))
            itemWhere += " AND vendor = @vendor COLLATE NOCASE";

        int totalForSelectedVendor = effectiveVendor == null
            ? totalMatchingAllVendors
            : vendorCounts.FirstOrDefault(x => string.Equals(x.Vendor, effectiveVendor, StringComparison.OrdinalIgnoreCase)).Count;

        string orderClause = q.SortField switch
        {
            LibrarySortField.PartNumber => q.SortDescending ? "part_number COLLATE NOCASE DESC" : "part_number COLLATE NOCASE ASC",
            LibrarySortField.Gain => q.SortDescending ? "gain_db DESC, part_number COLLATE NOCASE ASC" : "gain_db ASC, part_number COLLATE NOCASE ASC",
            LibrarySortField.Nf => q.SortDescending ? "nf_db DESC, part_number COLLATE NOCASE ASC" : "nf_db ASC, part_number COLLATE NOCASE ASC",
            LibrarySortField.Oip3 => q.SortDescending
                ? "CASE WHEN oip3_dbm IS NULL THEN 1 ELSE 0 END ASC, oip3_dbm DESC"
                : "CASE WHEN oip3_dbm IS NULL THEN 1 ELSE 0 END ASC, oip3_dbm ASC",
            _ => "vendor COLLATE NOCASE ASC, kind ASC, part_number COLLATE NOCASE ASC"
        };

        // 2. Fetch matching rows with SQL-level sorting & limit
        var items = new List<LibraryEntry>();
        using (var iCmd = conn.CreateCommand())
        {
            iCmd.CommandText = $"""
                SELECT id, vendor, freq_range, freq_min_mhz, freq_max_mhz, pack_name, notes, matching_notes, stage_json
                FROM components
                WHERE {itemWhere}
                ORDER BY {orderClause}
                LIMIT @lim;
                """;
            foreach (var (name, val) in baseParams) iCmd.Parameters.AddWithValue(name, val);
            if (!string.IsNullOrWhiteSpace(effectiveVendor))
                iCmd.Parameters.AddWithValue("@vendor", effectiveVendor);
            iCmd.Parameters.AddWithValue("@lim", Math.Clamp(q.Limit, 50, 5000));

            using var ir = iCmd.ExecuteReader();
            while (ir.Read())
                items.Add(ReadEntryRow(ir));
        }

        // 3. Batch-load assets for returned items in ONE query (zero N+1!)
        AttachAssetsToEntries(conn, items);

        return new LibraryQueryResult
        {
            Items = items,
            TotalMatchingAllVendors = totalMatchingAllVendors,
            TotalMatchingSelectedVendor = totalForSelectedVendor,
            TotalLibraryCount = totalAll,
            VendorCounts = vendorCounts
        };
    }

    private static int GetTotalCountInternal(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM components WHERE kind <> @adcKind;";
        cmd.Parameters.AddWithValue("@adcKind", ProjectStorage.LegacyAdcStageKindValue);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private static LibraryEntry ReadEntryRow(SqliteDataReader r)
    {
        string stageJson = r.GetString(8);
        var stage = JsonSerializer.Deserialize<Stage>(stageJson, ProjectStorage.JsonOptions) ?? new Stage();
        return new LibraryEntry
        {
            Id = r.GetString(0),
            Vendor = r.GetString(1),
            FreqRange = r.GetString(2),
            FreqMinMhz = r.IsDBNull(3) ? null : r.GetDouble(3),
            FreqMaxMhz = r.IsDBNull(4) ? null : r.GetDouble(4),
            PackName = r.GetString(5),
            Notes = r.GetString(6),
            MatchingNotes = r.GetString(7),
            Stage = stage
        };
    }

    private static void AttachAssetsToEntries(SqliteConnection conn, List<LibraryEntry> entries)
    {
        if (entries.Count == 0) return;
        var map = new Dictionary<string, LibraryEntry>(entries.Count, StringComparer.Ordinal);
        foreach (var e in entries) map[e.Id] = e;

        // Chunk in batches of 400 to stay well under SQLite variable limit
        const int batchSize = 400;
        for (int offset = 0; offset < entries.Count; offset += batchSize)
        {
            int count = Math.Min(batchSize, entries.Count - offset);
            using var cmd = conn.CreateCommand();
            var names = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                string pName = $"@c{i}";
                names.Add(pName);
                cmd.Parameters.AddWithValue(pName, entries[offset + i].Id);
            }
            cmd.CommandText = $"""
                SELECT id, component_id, kind, label, relative_path, is_default, notes
                FROM component_assets
                WHERE component_id IN ({string.Join(",", names)})
                ORDER BY kind ASC, is_default DESC, label COLLATE NOCASE ASC;
                """;
            using var ar = cmd.ExecuteReader();
            while (ar.Read())
            {
                string cid = ar.GetString(1);
                if (map.TryGetValue(cid, out var owner))
                {
                    owner.Assets.Add(new LibraryAsset
                    {
                        Id = ar.GetString(0),
                        ComponentId = cid,
                        Kind = (LibraryAssetKind)ar.GetInt32(2),
                        Label = ar.GetString(3),
                        RelativePath = ar.GetString(4),
                        IsDefault = ar.GetInt32(5) != 0,
                        Notes = ar.GetString(6)
                    });
                }
            }
        }
    }
}
