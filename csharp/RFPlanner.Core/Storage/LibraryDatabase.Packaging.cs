using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Storage;

public sealed partial class LibraryDatabase
{
    public const int MaxRflibArchiveEntries = 5000;
    public const long MaxRflibManifestBytes = 16L * 1024 * 1024;
    public const long MaxRflibSingleAssetBytes = 50L * 1024 * 1024;
    public const long MaxRflibTotalUncompressedBytes = 250L * 1024 * 1024;

    /// <summary>Exports selected (or all) entries + their S2P/PDF/Matching files into a self-contained .rflib ZIP package.</summary>
    public void ExportRflibPackage(string packagePath, IEnumerable<LibraryEntry> entries)
    {
        var list = entries.ToList();
        string? dir = Path.GetDirectoryName(packagePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = $"{packagePath}.{Guid.NewGuid():N}.tmp";

        byte[] manifestBytes = new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(list, ProjectStorage.JsonOptions));
        if (manifestBytes.LongLength > MaxRflibManifestBytes)
            throw new InvalidDataException(Pick($"器件包 manifest.json 超过导出大小上限（>{MaxRflibManifestBytes / (1024 * 1024)} MB），请分批导出", $"Package manifest.json exceeds export limit (>{MaxRflibManifestBytes / (1024 * 1024)} MB); export in smaller batches"));

        try
        {
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                int entryCount = 1;
                var manifestEntry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                using (var msOut = manifestEntry.Open())
                    msOut.Write(manifestBytes, 0, manifestBytes.Length);

                long totalAssetBytes = 0;
                byte[] copyBuf = new byte[32768];
                var addedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in list)
                {
                    if (item?.Assets == null) continue;
                    foreach (var asset in item.Assets)
                    {
                        if (asset == null) continue;
                        string ownerLabel = item.Stage?.PartNumber ?? item.Id;
                        if (!TryNormalizeManagedAssetRelPath(asset.RelativePath, out string rel))
                            throw new InvalidDataException(Pick($"导出失败：器件 {ownerLabel} 包含非法附件路径（{asset.RelativePath ?? ""}）", $"Export failed: component {ownerLabel} contains an invalid asset path ({asset.RelativePath ?? ""})"));
                        string? abs = ResolveSafePath(rel);
                        if (abs == null || !File.Exists(abs))
                            throw new InvalidDataException(Pick($"导出失败：器件 {ownerLabel} 的附件文件缺失（{rel}）", $"Export failed: missing asset file for {ownerLabel} ({rel})"));
                        if (!addedPaths.Add(rel)) continue;
                        if (++entryCount > MaxRflibArchiveEntries)
                            throw new InvalidDataException(Pick($"器件包条目数超过导出上限（>{MaxRflibArchiveEntries}），请分批导出", $"Package entry count exceeds export limit (>{MaxRflibArchiveEntries}); export in smaller batches"));
                        string assetLabel = $"{ownerLabel} ({Path.GetFileName(rel)})";
                        var fi = new FileInfo(abs);
                        if (fi.Length > MaxRflibSingleAssetBytes)
                            throw new InvalidDataException(Pick($"附件超过单文件导出上限（>{MaxRflibSingleAssetBytes / (1024 * 1024)} MB）：{assetLabel}", $"Asset exceeds single-file export limit (>{MaxRflibSingleAssetBytes / (1024 * 1024)} MB): {assetLabel}"));
                        var ze = zip.CreateEntry(rel, CompressionLevel.Optimal);
                        using var src = new FileStream(abs, FileMode.Open, FileAccess.Read, FileShare.Read);
                        using var dst = ze.Open();
                        long fileWritten = 0;
                        int read;
                        while ((read = src.Read(copyBuf, 0, copyBuf.Length)) > 0)
                        {
                            fileWritten += read;
                            totalAssetBytes += read;
                            if (fileWritten > MaxRflibSingleAssetBytes)
                                throw new InvalidDataException(Pick($"附件超过单文件导出上限（>{MaxRflibSingleAssetBytes / (1024 * 1024)} MB）：{assetLabel}", $"Asset exceeds single-file export limit (>{MaxRflibSingleAssetBytes / (1024 * 1024)} MB): {assetLabel}"));
                            if (totalAssetBytes > MaxRflibTotalUncompressedBytes)
                                throw new InvalidDataException(Pick($"器件包附件总体积超过导出上限（>{MaxRflibTotalUncompressedBytes / (1024 * 1024)} MB），超限附件：{assetLabel}", $"Package total asset size exceeds export limit (>{MaxRflibTotalUncompressedBytes / (1024 * 1024)} MB) at: {assetLabel}"));
                            dst.Write(copyBuf, 0, read);
                        }
                    }
                }
            }
            File.Move(tmp, packagePath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    public static bool TryNormalizeManagedAssetRelPath(string? rawRelPath, out string canonical)
    {
        canonical = "";
        if (string.IsNullOrWhiteSpace(rawRelPath)) return false;
        string norm = rawRelPath.Replace('\\', '/').Trim();
        if (norm.StartsWith('/') || norm.IndexOf(':') >= 0) return false;
        var rawParts = norm.Split('/');
        var clean = new List<string>(rawParts.Length);
        foreach (string seg in rawParts)
        {
            if (seg.Length == 0) continue; // collapse duplicate slashes like assets//s2p/...
            if (seg is "." or "..") return false;
            clean.Add(seg);
        }
        if (clean.Count < 2 || !clean[0].Equals("assets", StringComparison.OrdinalIgnoreCase))
            return false;
        clean[0] = "assets";
        canonical = string.Join('/', clean);
        return true;
    }

    public static bool IsManagedAssetRelPath(string? rawRelPath) =>
        TryNormalizeManagedAssetRelPath(rawRelPath, out _);

    internal static List<LibraryEntry> DeserializeValidatedLibraryEntries(string json, bool allowLibraryWrapper, bool stripUnsafeAssets = true)
    {
        var result = new List<LibraryEntry>();
        using var doc = JsonDocument.Parse(json);
        JsonElement arr;
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            arr = doc.RootElement;
        }
        else if (allowLibraryWrapper && doc.RootElement.ValueKind == JsonValueKind.Object
            && (doc.RootElement.TryGetProperty("entries", out arr) || doc.RootElement.TryGetProperty("Entries", out arr))
            && arr.ValueKind == JsonValueKind.Array)
        {
            // valid wrapper object
        }
        else
        {
            return result;
        }

        foreach (var el in arr.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            bool hasStageObj = (el.TryGetProperty("stage", out var stEl) || el.TryGetProperty("Stage", out stEl))
                && stEl.ValueKind == JsonValueKind.Object;
            if (!hasStageObj) continue;

            var entry = el.Deserialize<LibraryEntry>(ProjectStorage.JsonOptions);
            if (entry?.Stage == null || !Enum.IsDefined(entry.Stage.Kind)) continue;
            entry.Assets ??= new List<LibraryAsset>();
            if (stripUnsafeAssets)
            {
                var cleanAssets = new List<LibraryAsset>(entry.Assets.Count);
                foreach (var a in entry.Assets)
                {
                    if (a == null || !Enum.IsDefined(a.Kind) || !TryNormalizeManagedAssetRelPath(a.RelativePath, out string canon)) continue;
                    a.RelativePath = canon;
                    cleanAssets.Add(a);
                }
                entry.Assets = cleanAssets;
            }
            else
            {
                entry.Assets.RemoveAll(a => a == null || !Enum.IsDefined(a.Kind));
            }
            result.Add(entry);
        }
        return result;
    }

    private static string ReadBoundedUtf8(Stream src, long maxBytes, string label)
    {
        using var ms = new MemoryStream();
        byte[] buf = new byte[16384];
        long total = 0;
        int read;
        while ((read = src.Read(buf, 0, buf.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
                throw new InvalidDataException(Pick($"器件包 {label} 超过安全大小上限（>{maxBytes / (1024 * 1024)} MB），已拒绝导入", $"Package {label} exceeds safety limit (>{maxBytes / (1024 * 1024)} MB); import rejected"));
            ms.Write(buf, 0, read);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static long ExtractEntryBounded(ZipArchiveEntry entry, string destPath, long maxSingleBytes, long remainingTotalBytes)
    {
        long limit = Math.Min(maxSingleBytes, remainingTotalBytes);
        using var src = entry.Open();
        using var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
        byte[] buf = new byte[32768];
        long copied = 0;
        int read;
        while ((read = src.Read(buf, 0, buf.Length)) > 0)
        {
            copied += read;
            if (copied > limit)
                throw new InvalidDataException(Pick($"器件包解压数据超出安全配额（已拦截疑似压缩炸弹）：{entry.FullName}", $"Extracted package data exceeds safety quota (suspected zip bomb blocked): {entry.FullName}"));
            dst.Write(buf, 0, read);
        }
        return copied;
    }

    /// <summary>
    /// Atomically imports a .rflib ZIP package with strict decompression quotas and manifest-allowlisted asset extraction (C-4):
    /// validates manifest &amp; archive paths first, extracts ONLY assets explicitly referenced by manifest.json,
    /// executes the SQLite transaction, and commits vault files with full rollback on error.
    /// </summary>
    public (int Added, int Updated) ImportRflibPackage(string packagePath)
    {
        using var zip = ZipFile.OpenRead(packagePath);
        if (zip.Entries.Count > MaxRflibArchiveEntries)
            throw new InvalidDataException(Pick($"器件包条目数过多（{zip.Entries.Count} > {MaxRflibArchiveEntries}），已拒绝导入", $"Package has too many entries ({zip.Entries.Count} > {MaxRflibArchiveEntries}); import rejected"));

        var manifest = zip.Entries.FirstOrDefault(ze =>
                string.Equals(ze.FullName.Replace('\\', '/').Trim().TrimStart('/'), "manifest.json", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException(Pick("无效的 .rflib 器件包：缺少 manifest.json", "Invalid .rflib package: missing manifest.json"));

        // 1. Parse and validate manifest with bounded memory read BEFORE touching disk or DB
        List<LibraryEntry> entries;
        using (var mStream = manifest.Open())
        {
            string manifestJson = ReadBoundedUtf8(mStream, MaxRflibManifestBytes, "manifest.json");
            if (string.IsNullOrWhiteSpace(manifestJson))
                throw new InvalidDataException(Pick("无效的 .rflib 器件包：manifest.json 内容为空", "Invalid .rflib package: manifest.json is empty"));
            entries = DeserializeValidatedLibraryEntries(manifestJson, allowLibraryWrapper: false, stripUnsafeAssets: false);
        }

        // 2. Validate EVERY archive path in memory first (blocks traversal & rooted paths even when manifest is empty)
        var zipAssetsByNorm = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var zEntry in zip.Entries)
        {
            if (string.IsNullOrEmpty(zEntry.Name)) continue; // directory entry
            string rawNorm = zEntry.FullName.Replace('\\', '/').Trim();
            if (string.Equals(rawNorm.TrimStart('/'), "manifest.json", StringComparison.OrdinalIgnoreCase)) continue;

            if (rawNorm.StartsWith('/') || rawNorm.IndexOf(':') >= 0)
                throw new InvalidDataException(Pick($"器件包包含不安全路径（已拦截）：{zEntry.FullName}", $"Package contains unsafe path (blocked): {zEntry.FullName}"));
            if (TryNormalizeManagedAssetRelPath(rawNorm, out string canonZipPath))
            {
                if (ResolveSafePath(canonZipPath) == null)
                    throw new InvalidDataException(Pick($"器件包包含不安全路径（已拦截）：{zEntry.FullName}", $"Package contains unsafe path (blocked): {zEntry.FullName}"));
                zipAssetsByNorm.TryAdd(canonZipPath, zEntry);
            }
            else if (ResolveSafePath(rawNorm) == null)
            {
                throw new InvalidDataException(Pick($"器件包包含不安全路径（已拦截）：{zEntry.FullName}", $"Package contains unsafe path (blocked): {zEntry.FullName}"));
            }
        }

        // 3. Stage extracted files & resolve canonical component-isolated destinations inside SQLite transaction
        //    so a malicious or colliding manifest.json can NEVER overwrite another component's vault file (S-1 / C-4).
        string runId = Guid.NewGuid().ToString("N")[..8];
        string stageDir = Path.Combine(_libraryRootDir, $".rflib_stage_{runId}");
        string backupDir = Path.Combine(_libraryRootDir, $".rflib_bak_{runId}");
        var stagedFiles = new List<(string StageAbs, string FinalAbs)>();
        var movedBackups = new List<(string BackupAbs, string FinalAbs)>();
        var newlyCreatedFiles = new List<string>();

        try
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction(deferred: false);

            // Pre-resolve canonical target component ID for each entry to verify asset path ownership
            var plannedExtractions = new List<(ZipArchiveEntry Entry, string TargetRel, string FinalAbs)>();
            var plannedDestinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long totalCopied = 0;

            foreach (var e in entries)
            {
                NormalizeEntry(e);
                string normVendor = e.Vendor;
                string normPart = e.Stage.PartNumber;

                string? targetCompId = null;
                using (var find = conn.CreateCommand())
                {
                    find.Transaction = tx;
                    find.CommandText = "SELECT id FROM components WHERE vendor = @v COLLATE NOCASE AND part_number = @p COLLATE NOCASE AND kind = @k LIMIT 1;";
                    find.Parameters.AddWithValue("@v", normVendor);
                    find.Parameters.AddWithValue("@p", normPart);
                    find.Parameters.AddWithValue("@k", (int)e.Stage.Kind);
                    targetCompId = find.ExecuteScalar() as string;
                }

                string safeVendor = WorkspacePaths.SanitizeFileName(normVendor);
                string safePart = WorkspacePaths.SanitizeFileName(normPart);

                for (int i = e.Assets.Count - 1; i >= 0; i--)
                {
                    var asset = e.Assets[i];
                    if (!TryNormalizeManagedAssetRelPath(asset.RelativePath, out string origRel) || ResolveSafePath(origRel) == null)
                        throw new InvalidDataException(Pick($"器件包清单包含非法附件路径：{asset.RelativePath}", $"Package manifest contains invalid asset path: {asset.RelativePath}"));

                    if (!asset.Kind.IsAllowedExtension(origRel))
                        throw new InvalidDataException(Pick(
                            $"器件包包含受安全策略禁止的附件类型：{Path.GetFileName(origRel)}（允许：{asset.Kind.AllowedExtensionsDisplay()}）",
                            $"Package contains a disallowed asset file type: {Path.GetFileName(origRel)} (allowed: {asset.Kind.AllowedExtensionsDisplay()})"));

                    if (!zipAssetsByNorm.TryGetValue(origRel, out var zEntry))
                    {
                        // Drop dangling asset reference not actually present in archive
                        e.Assets.RemoveAt(i);
                        continue;
                    }

                    string sub = asset.Kind.SubFolder();
                    string safeFile = WorkspacePaths.SanitizeFileName(Path.GetFileName(origRel));
                    string targetRel = $"assets/{sub}/{safeVendor}/{safePart}/{safeFile}";

                    // Verify targetRel is not owned by a DIFFERENT component in the vault or already claimed by another entry in this package
                    int attempt = 0;
                    while (plannedDestinations.Contains(targetRel) || IsAssetOwnedByOtherComponent(conn, tx, targetRel, targetCompId))
                    {
                        if (++attempt > 16)
                            throw new InvalidDataException(Pick($"无法为器件包附件分配唯一安全路径：{safeFile}", $"Unable to allocate unique safe path for asset: {safeFile}"));
                        targetRel = $"assets/{sub}/{safeVendor}/{safePart}/{BuildUniqueVaultFileName(safeFile)}";
                    }

                    string finalAbs = ResolveSafePath(targetRel)
                        ?? throw new InvalidDataException(Pick($"无法解析安全附件目标路径：{targetRel}", $"Unable to resolve safe target path: {targetRel}"));

                    asset.RelativePath = targetRel;
                    plannedDestinations.Add(targetRel);
                    plannedExtractions.Add((zEntry, targetRel, finalAbs));
                }
            }

            if (plannedExtractions.Count > 0)
            {
                Directory.CreateDirectory(stageDir);
                foreach (var (zEntry, targetRel, finalAbs) in plannedExtractions)
                {
                    string stageAbs = WorkspacePaths.ResolvePathUnderRoot(stageDir, targetRel)
                        ?? throw new InvalidDataException(Pick($"非法暂存路径：{targetRel}", $"Invalid staging path: {targetRel}"));
                    Directory.CreateDirectory(Path.GetDirectoryName(stageAbs)!);
                    long remaining = MaxRflibTotalUncompressedBytes - totalCopied;
                    if (remaining <= 0)
                        throw new InvalidDataException(Pick($"器件包总解压体积超出 {MaxRflibTotalUncompressedBytes / (1024 * 1024)} MB 安全配额", $"Package total extracted size exceeds {MaxRflibTotalUncompressedBytes / (1024 * 1024)} MB safety quota"));
                    totalCopied += ExtractEntryBounded(zEntry, stageAbs, MaxRflibSingleAssetBytes, remaining);
                    stagedFiles.Add((stageAbs, finalAbs));
                }
            }

            // 4. Execute SQLite upsert inside the same transaction
            var counts = UpsertBatchInternal(conn, tx, entries, matchByVendorPartKind: true);

            // 5. Promote staged files into vault (backing up pre-existing targets for rollback)
            try
            {
                if (stagedFiles.Count > 0)
                {
                    for (int i = 0; i < stagedFiles.Count; i++)
                    {
                        var (stageAbs, finalAbs) = stagedFiles[i];
                        Directory.CreateDirectory(Path.GetDirectoryName(finalAbs)!);
                        if (File.Exists(finalAbs))
                        {
                            Directory.CreateDirectory(backupDir);
                            string bakAbs = Path.Combine(backupDir, $"bak_{i}.bin");
                            File.Move(finalAbs, bakAbs, overwrite: true);
                            movedBackups.Add((bakAbs, finalAbs));
                        }
                        else
                        {
                            newlyCreatedFiles.Add(finalAbs);
                        }
                        File.Move(stageAbs, finalAbs, overwrite: true);
                    }
                }

                tx.Commit();
                return counts;
            }
            catch
            {
                try { tx.Rollback(); } catch { }
                foreach (var created in newlyCreatedFiles)
                {
                    try { if (File.Exists(created)) File.Delete(created); } catch { }
                }
                foreach (var (bakAbs, finalAbs) in movedBackups)
                {
                    try
                    {
                        if (File.Exists(bakAbs))
                            File.Move(bakAbs, finalAbs, overwrite: true);
                    }
                    catch { }
                }
                throw;
            }
        }
        finally
        {
            try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, recursive: true); } catch { }
            try { if (Directory.Exists(backupDir)) Directory.Delete(backupDir, recursive: true); } catch { }
        }
    }

    internal static string BuildUniqueVaultFileName(string safeFile)
    {
        string ext = Path.GetExtension(safeFile);
        if (ext.Length > 16) ext = "";
        string stem = Path.GetFileNameWithoutExtension(safeFile);
        string suffix = Guid.NewGuid().ToString("N")[..6];
        // Leave headroom (<= 98 chars total) so SanitizeFileName's 100-char cap (and any leading '_') never truncates _{suffix}.
        int maxStem = Math.Max(1, 98 - ext.Length - suffix.Length - 1);
        if (stem.Length > maxStem)
            stem = stem[..maxStem].TrimEnd('.', ' ');
        if (string.IsNullOrEmpty(stem)) stem = "asset";
        return WorkspacePaths.SanitizeFileName($"{stem}_{suffix}{ext}");
    }

    internal static void MergeFlatCsvFieldsIntoExisting(LibraryEntry existing, LibraryEntry csvIncoming)
    {
        var mergedStage = existing.Stage.Clone();
        var incStage = csvIncoming.Stage;
        var mask = csvIncoming.CsvFieldMask;
        mergedStage.Id = existing.Id;
        mergedStage.Vendor = incStage.Vendor;
        mergedStage.PartNumber = incStage.PartNumber;
        mergedStage.Name = incStage.Name;
        if (mask.HasFlag(CsvProvidedFields.Gain))
            mergedStage.GainDb = mergedStage.Kind.IsPassive() ? Math.Min(incStage.GainDb, 0.0) : incStage.GainDb;
        if (mergedStage.Kind.IsPassive())
            mergedStage.NfDb = Math.Max(-mergedStage.GainDb, 0.0);
        else if (mask.HasFlag(CsvProvidedFields.Nf))
            mergedStage.NfDb = incStage.NfDb;
        if (mask.HasFlag(CsvProvidedFields.Oip3)) mergedStage.Oip3Dbm = incStage.Oip3Dbm;
        if (mask.HasFlag(CsvProvidedFields.Oip2)) mergedStage.Oip2Dbm = incStage.Oip2Dbm;
        if (mask.HasFlag(CsvProvidedFields.Op1db)) mergedStage.Op1dbDbm = incStage.Op1dbDbm;
        if (mask.HasFlag(CsvProvidedFields.VswrIn)) mergedStage.VswrIn = incStage.VswrIn;
        if (mask.HasFlag(CsvProvidedFields.VswrOut)) mergedStage.VswrOut = incStage.VswrOut;
        if (mask.HasFlag(CsvProvidedFields.MaxPin)) mergedStage.MaxPinDbm = incStage.MaxPinDbm;
        if (mask.HasFlag(CsvProvidedFields.DcVoltage)) mergedStage.DcVoltageV = incStage.DcVoltageV;
        if (mask.HasFlag(CsvProvidedFields.DcCurrent)) mergedStage.DcCurrentMa = incStage.DcCurrentMa;
        if (mask.HasFlag(CsvProvidedFields.UnitCost)) mergedStage.UnitCost = incStage.UnitCost;

        if (!mask.HasFlag(CsvProvidedFields.FreqRange)) csvIncoming.FreqRange = existing.FreqRange;
        if (!mask.HasFlag(CsvProvidedFields.Notes)) csvIncoming.Notes = existing.Notes;
        if (!mask.HasFlag(CsvProvidedFields.MatchingNotes)) csvIncoming.MatchingNotes = existing.MatchingNotes;

        csvIncoming.Id = existing.Id;
        csvIncoming.PackName = string.IsNullOrWhiteSpace(existing.PackName) ? csvIncoming.PackName : existing.PackName;
        csvIncoming.Stage = mergedStage;
        if (csvIncoming.Assets.Count == 0 && existing.Assets.Count > 0)
            csvIncoming.Assets = existing.Assets;
        csvIncoming.EnsureParsedFreqBounds();
    }

    private static void EnsureUniqueLocalComponentId(SqliteConnection conn, SqliteTransaction tx, LibraryEntry item)
    {
        using var chk = conn.CreateCommand();
        chk.Transaction = tx;
        chk.CommandText = "SELECT 1 FROM components WHERE id = @id LIMIT 1;";
        chk.Parameters.AddWithValue("@id", item.Id);
        if (chk.ExecuteScalar() == null) return;

        string freshId = $"lib-{Guid.NewGuid().ToString("N")[..8]}";
        item.Id = freshId;
        item.Stage.Id = freshId;
        foreach (var a in item.Assets)
        {
            if (a != null) a.ComponentId = freshId;
        }
    }

    private static bool IsAssetOwnedByOtherComponent(SqliteConnection conn, SqliteTransaction tx, string relPath, string? targetCompId)
    {
        if (!TryNormalizeManagedAssetRelPath(relPath, out string canonTarget)) return true;
        string fileName = Path.GetFileName(canonTarget);
        using var chk = conn.CreateCommand();
        chk.Transaction = tx;
        if (string.IsNullOrEmpty(targetCompId))
        {
            chk.CommandText = "SELECT relative_path FROM component_assets WHERE relative_path LIKE @suffix COLLATE NOCASE;";
        }
        else
        {
            chk.CommandText = "SELECT relative_path FROM component_assets WHERE component_id <> @cid AND relative_path LIKE @suffix COLLATE NOCASE;";
            chk.Parameters.AddWithValue("@cid", targetCompId);
        }
        chk.Parameters.AddWithValue("@suffix", $"%{fileName}");
        using var r = chk.ExecuteReader();
        while (r.Read())
        {
            if (TryNormalizeManagedAssetRelPath(r.GetString(0), out string existingCanon)
                && string.Equals(existingCanon, canonTarget, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public string? GetMeta(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        using var conn = OpenConnection();
        using var ensure = conn.CreateCommand();
        ensure.CommandText = "CREATE TABLE IF NOT EXISTS library_meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);";
        ensure.ExecuteNonQuery();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM library_meta WHERE key = @k LIMIT 1;";
        cmd.Parameters.AddWithValue("@k", key);
        return cmd.ExecuteScalar() as string;
    }

    public void SetMeta(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS library_meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            INSERT INTO library_meta (key, value) VALUES (@k, @v)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        cmd.Parameters.AddWithValue("@k", key);
        cmd.Parameters.AddWithValue("@v", value ?? "");
        cmd.ExecuteNonQuery();
    }

    private static HashSet<string> LoadDeletedBuiltinIdsInternal(SqliteConnection conn, SqliteTransaction? tx)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT component_id FROM deleted_builtins;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            string id = r.GetString(0);
            if (!string.IsNullOrWhiteSpace(id)) result.Add(id);
        }
        return result;
    }

    public HashSet<string> GetDeletedBuiltinIds()
    {
        using var conn = OpenConnection();
        var result = LoadDeletedBuiltinIdsInternal(conn, null);
        // One-way merge of any legacy JSON tombstones written before the dedicated table existed
        string? legacyRaw = GetMeta("deleted_builtin_ids");
        if (!string.IsNullOrWhiteSpace(legacyRaw))
        {
            try
            {
                var list = JsonSerializer.Deserialize<List<string>>(legacyRaw);
                if (list != null)
                {
                    using var tx = conn.BeginTransaction(deferred: false);
                    foreach (string id in list.Where(s => !string.IsNullOrWhiteSpace(s)))
                    {
                        result.Add(id);
                        RecordDeletedBuiltinInternal(conn, tx, id);
                    }
                    using var delMeta = conn.CreateCommand();
                    delMeta.Transaction = tx;
                    delMeta.CommandText = "DELETE FROM library_meta WHERE key = 'deleted_builtin_ids';";
                    delMeta.ExecuteNonQuery();
                    tx.Commit();
                }
            }
            catch { }
        }
        return result;
    }

    /// <summary>
    /// Atomically seeds or upgrades built-in catalog entries (and optional library_meta entries such as customization pins)
    /// inside one BEGIN IMMEDIATE write transaction, consulting live deleted_builtins inside the lock so concurrent deletions
    /// can never be resurrected and migration pins commit or roll back atomically with their entries.
    /// </summary>
    public void UpsertBuiltinsRespectingTombstones(
        IEnumerable<LibraryEntry> candidates,
        bool onlyIfNotExists = false,
        IReadOnlyDictionary<string, string>? metaUpdates = null)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction(deferred: false);
        var deleted = LoadDeletedBuiltinIdsInternal(conn, tx);
        foreach (var raw in candidates)
        {
            if (raw?.Stage == null || !Enum.IsDefined(raw.Stage.Kind)) continue;
            var item = NormalizeEntry(raw);
            if (deleted.Contains(item.Id)) continue;
            if (onlyIfNotExists)
            {
                using var chk = conn.CreateCommand();
                chk.Transaction = tx;
                chk.CommandText = "SELECT 1 FROM components WHERE id = @id LIMIT 1;";
                chk.Parameters.AddWithValue("@id", item.Id);
                if (chk.ExecuteScalar() != null) continue;
            }
            UpsertEntryInternal(conn, tx, item, replaceAssets: false, clearDeletedTombstone: false);
        }
        if (metaUpdates != null && metaUpdates.Count > 0)
        {
            foreach (var kv in metaUpdates)
            {
                if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                using var mCmd = conn.CreateCommand();
                mCmd.Transaction = tx;
                mCmd.CommandText = """
                    CREATE TABLE IF NOT EXISTS library_meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                    INSERT INTO library_meta (key, value) VALUES (@k, @v)
                    ON CONFLICT(key) DO UPDATE SET value = excluded.value;
                    """;
                mCmd.Parameters.AddWithValue("@k", kv.Key);
                mCmd.Parameters.AddWithValue("@v", kv.Value ?? "");
                mCmd.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    private static void RecordDeletedBuiltinInternal(SqliteConnection conn, SqliteTransaction tx, string componentId)
    {
        if (string.IsNullOrWhiteSpace(componentId)) return;
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO deleted_builtins (component_id) VALUES (@id);";
        cmd.Parameters.AddWithValue("@id", componentId);
        cmd.ExecuteNonQuery();
    }

    private static void ClearDeletedBuiltinInternal(SqliteConnection conn, SqliteTransaction tx, string componentId)
    {
        if (string.IsNullOrWhiteSpace(componentId)) return;
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM deleted_builtins WHERE component_id = @id;";
        cmd.Parameters.AddWithValue("@id", componentId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Race-free orphan asset GC: acquires a BEGIN IMMEDIATE SQLite write lock (serialized against AttachAssetFile &amp;
    /// ImportRflibPackage), re-checks references inside the lock, atomically moves confirmed-orphan files to unique
    /// quarantine paths while holding the lock, then deletes quarantined files after commit.
    /// </summary>
    private void TryGarbageCollectOrphanAssets(SqliteConnection conn, IEnumerable<string> candidateRelPaths)
    {
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawRel in candidateRelPaths)
        {
            if (TryNormalizeManagedAssetRelPath(rawRel, out string canon))
                unique.Add(canon);
        }
        if (unique.Count == 0) return;

        var quarantined = new List<string>();
        using (var tx = conn.BeginTransaction(deferred: false))
        {
            foreach (string rel in unique)
            {
                if (HasAnyRemainingAssetReference(conn, tx, rel)) continue;
                string? abs = ResolveSafePath(rel);
                if (abs != null && File.Exists(abs))
                {
                    string qPath = $"{abs}.{Guid.NewGuid():N}.gc";
                    try
                    {
                        File.Move(abs, qPath, overwrite: false);
                        quarantined.Add(qPath);
                    }
                    catch { }
                }
            }
            tx.Commit();
        }
        foreach (string qPath in quarantined)
        {
            try { if (File.Exists(qPath)) File.Delete(qPath); } catch { }
        }
    }

    private static bool HasAnyRemainingAssetReference(SqliteConnection conn, SqliteTransaction tx, string canonTarget)
    {
        string fileName = Path.GetFileName(canonTarget);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT relative_path FROM component_assets WHERE relative_path LIKE @suffix COLLATE NOCASE;";
        cmd.Parameters.AddWithValue("@suffix", $"%{fileName}");
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (TryNormalizeManagedAssetRelPath(r.GetString(0), out string existingCanon)
                && string.Equals(existingCanon, canonTarget, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
