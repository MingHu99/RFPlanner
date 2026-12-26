using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Storage;

public sealed partial class ComponentLibrary
{
    private LibraryDatabase? _db;
    private long _entriesCacheRev = -1;
    private bool _hasUnpersistedOverlay;
    private List<LibraryEntry> _entries = new();

    [JsonPropertyName("entries")]
    public List<LibraryEntry> Entries
    {
        get
        {
            if (_db != null && !_hasUnpersistedOverlay && _entriesCacheRev != Revision)
            {
                _entries = _db.LoadAllEntries();
                _entriesCacheRev = Revision;
            }
            return _entries;
        }
        set
        {
            _entries = value ?? new();
            _entriesCacheRev = Revision;
            _hasUnpersistedOverlay = _db != null;
        }
    }

    /// <summary>Monotonic revision incremented on every library mutation for airtight UI cache invalidation.</summary>
    [JsonIgnore]
    public long Revision { get; private set; } = 1;

    [JsonIgnore]
    public bool IsSqliteBacked => _db != null;

    [JsonIgnore]
    public string? DatabasePath => _db?.DbPath;

    /// <summary>
    /// Loads (or initializes) the SQLite component library at &lt;workspace&gt;/library/rfplanner_library.db.
    /// Automatically migrates legacy components.json on first launch without deleting the JSON backup.
    /// </summary>
    public static ComponentLibrary LoadOrInit() =>
        OpenDatabase(WorkspacePaths.LibraryDbPath(), WorkspacePaths.LibraryDir(), migrateLegacyJson: true, seedBuiltins: true);

    private const string LegacyJsonMigratedMetaKey = "legacy_json_migrated";
    private const string BuiltinBackfillV1MetaKey = "builtin_backfill_v1";
    private const string SeedMigrationPinMetaPrefix = "seed_migration_pin_";
    private static readonly Lazy<HashSet<string>> BuiltinIdSet = new(() =>
        new HashSet<string>(BuiltinBroadbandCatalog().Entries.Select(e => e.Id), StringComparer.Ordinal));

    public static ComponentLibrary OpenDatabase(
        string dbPath,
        string? libraryRootDir = null,
        bool migrateLegacyJson = false,
        bool seedBuiltins = true)
    {
        var db = new LibraryDatabase(dbPath, libraryRootDir);
        var lib = new ComponentLibrary { _db = db };

        if (seedBuiltins)
        {
            var builtin = BuiltinBroadbandCatalog();
            var deletedBuiltins = db.GetDeletedBuiltinIds();
            bool alreadyInitialized = string.Equals(db.GetMeta(LegacyJsonMigratedMetaKey), "1", StringComparison.Ordinal);
            if (db.GetTotalCount() == 0)
            {
                if (migrateLegacyJson && !alreadyInitialized)
                {
                    string legacyJsonPath = Path.Combine(db.LibraryRootDir, "components.json");
                    if (File.Exists(legacyJsonPath))
                    {
                        ComponentLibrary? legacy = null;
                        try
                        {
                            string json = File.ReadAllText(legacyJsonPath, Encoding.UTF8);
                            legacy = JsonSerializer.Deserialize<ComponentLibrary>(json, ProjectStorage.JsonOptions);
                        }
                        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
                        {
                            // Ignore malformed or unreadable legacy JSON and seed built-in catalog below
                            legacy = null;
                        }

                        if (legacy != null && legacy.Entries.Count > 0)
                        {
                            // Backfill missing attenuator/matching metadata onto legacy built-in entries
                            // while respecting any existing built-in tombstones.
                            var builtById = builtin.Entries.ToDictionary(b => b.Id, StringComparer.Ordinal);
                            var validLegacy = new List<LibraryEntry>(legacy.Entries.Count);
                            var pinnedCustomizedIds = new HashSet<string>(StringComparer.Ordinal);
                            foreach (var e in legacy.Entries)
                            {
                                if (e?.Stage == null || !Enum.IsDefined(e.Stage.Kind)) continue;
                                e.Id ??= string.Empty;
                                if (deletedBuiltins.Contains(e.Id)) continue;
                                e.Assets ??= new List<LibraryAsset>();
                                e.Assets.RemoveAll(a => a == null);
                                if (!string.IsNullOrEmpty(e.Id) && builtById.TryGetValue(e.Id, out var b))
                                {
                                    if (e.Stage.Kind == StageKind.Attenuator && e.Stage.AttenuatorType == null && b.Stage.AttenuatorType.HasValue)
                                    {
                                        e.Stage.AttenuatorType = b.Stage.AttenuatorType;
                                        e.Stage.AttenStepDb = b.Stage.AttenStepDb;
                                    }
                                    if (string.IsNullOrWhiteSpace(e.MatchingNotes) && !string.IsNullOrWhiteSpace(b.MatchingNotes))
                                        e.MatchingNotes = b.MatchingNotes;
                                    if (TryMigrateLegacyBuiltinSeed(e, b, out var migrated, out bool isCustomizedLegacy))
                                    {
                                        validLegacy.Add(migrated);
                                        continue;
                                    }
                                    if (isCustomizedLegacy)
                                        pinnedCustomizedIds.Add(e.Id);
                                    else
                                        ApplyLegacyBuiltinBackfill(e, b);
                                }
                                validLegacy.Add(e);
                            }
                            if (validLegacy.Count > 0)
                            {
                                // Persist outside the JSON parse catch so SQLite failures propagate cleanly instead of setting legacy_json_migrated=1!
                                Dictionary<string, string>? pinMeta = pinnedCustomizedIds.Count > 0
                                    ? pinnedCustomizedIds.ToDictionary(pid => SeedMigrationPinMetaPrefix + pid, _ => "1", StringComparer.Ordinal)
                                    : null;
                                db.UpsertBuiltinsRespectingTombstones(validLegacy, onlyIfNotExists: true, metaUpdates: pinMeta);
                            }
                        }
                    }
                }

                // Ensure all built-in reference components exist atomically inside one write tx without resurrecting tombstones
                var existingIds = new HashSet<string>(db.LoadAllEntries().Select(e => e.Id), StringComparer.Ordinal);
                var missingBuiltins = builtin.Entries.Where(b => !existingIds.Contains(b.Id) && !deletedBuiltins.Contains(b.Id)).ToList();
                if (missingBuiltins.Count > 0)
                    db.UpsertBuiltinsRespectingTombstones(missingBuiltins, onlyIfNotExists: true);

                // Mark one-time migration/init complete so later emptying the DB never resurrects legacy components.json
                if (!alreadyInitialized)
                    db.SetMeta(LegacyJsonMigratedMetaKey, "1");
                db.SetMeta(BuiltinBackfillV1MetaKey, "1");

                // Bind bundled sample S2P files to matching reference components so S2P auto-inherit works out of the box
                if (migrateLegacyJson)
                {
                    try
                    {
                        string s2pDir = WorkspacePaths.EnsureSampleS2pFiles();
                        string lnaS2p = Path.Combine(s2pDir, "LNA_2_18GHz_sample.s2p");
                        string bpfS2p = Path.Combine(s2pDir, "BPF_6_12GHz_sample.s2p");
                        if (File.Exists(lnaS2p)
                            && !string.Equals(db.GetMeta(SeedMigrationPinMetaPrefix + "lib-cmd297"), "1", StringComparison.Ordinal)
                            && db.GetById("lib-cmd297") is { S2pCount: 0 })
                            db.AttachAssetFile("lib-cmd297", LibraryAssetKind.S2p, lnaS2p, "25°C 标称实测", makeDefault: true);
                        if (File.Exists(bpfS2p) && db.GetById("lib-bpf612") is { S2pCount: 0 })
                            db.AttachAssetFile("lib-bpf612", LibraryAssetKind.S2p, bpfS2p, "通带实测 S2P", makeDefault: true);
                    }
                    catch { }
                }
            }
            else
            {
                if (!alreadyInitialized)
                    db.SetMeta(LegacyJsonMigratedMetaKey, "1");
                bool runOneTimeBackfill = !string.Equals(db.GetMeta(BuiltinBackfillV1MetaKey), "1", StringComparison.Ordinal);
                // Idempotent upgrade for existing SQLite databases: add newly shipped built-ins (e.g. lib-qpa2212),
                // migrate exact untouched historical seeds, and perform one-time metadata backfill without resurrecting user-cleared fields.
                var existingById = db.LoadAllEntries().ToDictionary(e => e.Id, StringComparer.Ordinal);
                var upgrades = new List<LibraryEntry>();
                foreach (var b in builtin.Entries)
                {
                    if (!existingById.TryGetValue(b.Id, out var cur))
                    {
                        if (!deletedBuiltins.Contains(b.Id))
                            upgrades.Add(b);
                        continue;
                    }
                    if (string.Equals(db.GetMeta(SeedMigrationPinMetaPrefix + b.Id), "1", StringComparison.Ordinal))
                        continue;
                    if (TryMigrateLegacyBuiltinSeed(cur, b, out var migrated, out bool isCustomizedLegacy))
                    {
                        upgrades.Add(migrated);
                        continue;
                    }
                    if (isCustomizedLegacy || !runOneTimeBackfill)
                        continue;
                    if (ApplyLegacyBuiltinBackfill(cur, b))
                        upgrades.Add(cur);
                }
                if (upgrades.Count > 0)
                    db.UpsertBuiltinsRespectingTombstones(upgrades, onlyIfNotExists: false);
                if (runOneTimeBackfill)
                    db.SetMeta(BuiltinBackfillV1MetaKey, "1");
            }
        }

        lib.Revision++;
        return lib;
    }

    private static bool ApplyLegacyBuiltinBackfill(LibraryEntry cur, LibraryEntry b)
    {
        bool changed = false;
        // Only backfill zero DC bias / UnitCost when this row clearly comes from an ancient pre-SWaP-C schema
        // (both Stage.Vendor and MaxPinDbm unpopulated), so explicitly user-cleared 0 costs/biases on modern rows are preserved!
        bool isLegacyPreSwapcRow = string.IsNullOrWhiteSpace(cur.Stage.Vendor) && !cur.Stage.MaxPinDbm.HasValue;
        if ((string.IsNullOrWhiteSpace(cur.Vendor) || string.Equals(cur.Vendor, "Custom", StringComparison.OrdinalIgnoreCase))
            && !string.IsNullOrWhiteSpace(b.Vendor) && !string.Equals(b.Vendor, "Custom", StringComparison.OrdinalIgnoreCase))
        {
            cur.Vendor = b.Vendor;
            changed = true;
        }
        if (string.IsNullOrWhiteSpace(cur.Stage.Vendor) && !string.IsNullOrWhiteSpace(b.Stage.Vendor))
        {
            cur.Stage.Vendor = b.Stage.Vendor;
            changed = true;
        }
        if (!cur.Stage.MaxPinDbm.HasValue && b.Stage.MaxPinDbm.HasValue)
        {
            cur.Stage.MaxPinDbm = b.Stage.MaxPinDbm;
            changed = true;
        }
        if (isLegacyPreSwapcRow && cur.Stage.DcVoltageV <= 0.0 && cur.Stage.DcCurrentMa <= 0.0 && (b.Stage.DcVoltageV > 0.0 || b.Stage.DcCurrentMa > 0.0))
        {
            cur.Stage.DcVoltageV = b.Stage.DcVoltageV;
            cur.Stage.DcCurrentMa = b.Stage.DcCurrentMa;
            changed = true;
        }
        if (isLegacyPreSwapcRow && cur.Stage.UnitCost <= 0.0 && b.Stage.UnitCost > 0.0)
        {
            cur.Stage.UnitCost = b.Stage.UnitCost;
            changed = true;
        }
        if (cur.Stage.Kind == StageKind.Filter)
        {
            if (!cur.Stage.FilterPassbandStartMhz.HasValue && b.Stage.FilterPassbandStartMhz.HasValue)
            {
                cur.Stage.FilterPassbandStartMhz = b.Stage.FilterPassbandStartMhz;
                changed = true;
            }
            if (!cur.Stage.FilterPassbandStopMhz.HasValue && b.Stage.FilterPassbandStopMhz.HasValue)
            {
                cur.Stage.FilterPassbandStopMhz = b.Stage.FilterPassbandStopMhz;
                changed = true;
            }
            if (!cur.Stage.FilterRejectionDb.HasValue && b.Stage.FilterRejectionDb.HasValue)
            {
                cur.Stage.FilterRejectionDb = b.Stage.FilterRejectionDb;
                changed = true;
            }
        }
        if (cur.Stage.Kind == StageKind.Equalizer && Math.Abs(cur.Stage.EqualizerSlopeDb - 1.8) < 1e-3 && Math.Abs(b.Stage.EqualizerSlopeDb - 1.8) > 1e-3)
        {
            cur.Stage.EqualizerSlopeDb = b.Stage.EqualizerSlopeDb;
            changed = true;
        }
        if (cur.Stage.Kind == StageKind.Coupler && Math.Abs(cur.Stage.CouplerCouplingDb - 10.0) < 1e-3 && Math.Abs(b.Stage.CouplerCouplingDb - 10.0) > 1e-3)
        {
            cur.Stage.CouplerCouplingDb = b.Stage.CouplerCouplingDb;
            changed = true;
        }
        if (cur.Stage.Kind == StageKind.Attenuator && Math.Abs(cur.Stage.AttenStepDb - 0.5) < 1e-3 && Math.Abs(b.Stage.AttenStepDb - 0.25) < 1e-3)
        {
            cur.Stage.AttenStepDb = b.Stage.AttenStepDb;
            changed = true;
        }
        if (cur.Stage.Kind == StageKind.Amplifier && cur.Stage.Oip2Dbm.HasValue && Math.Abs(cur.Stage.Oip2Dbm.Value - 48.0) < 1e-3
            && b.Stage.Oip2Dbm.HasValue && Math.Abs(b.Stage.Oip2Dbm.Value - 48.0) > 1e-3)
        {
            cur.Stage.Oip2Dbm = b.Stage.Oip2Dbm;
            changed = true;
        }
        if (cur.Stage.Op1dbDbm.HasValue && cur.Stage.MaxPinDbm.HasValue
            && cur.Stage.Op1dbDbm.Value > cur.Stage.MaxPinDbm.Value + cur.Stage.GainDb - 1.0 + 1e-6)
        {
            cur.Stage.Op1dbDbm = b.Stage.Op1dbDbm;
            cur.Stage.MaxPinDbm = b.Stage.MaxPinDbm;
            changed = true;
        }
        return changed;
    }

    public LibraryQueryResult Query(LibraryQuery q)
    {
        if (_db != null && !_hasUnpersistedOverlay)
            return _db.Query(q);

        // In-memory fallback (used by standalone unit tests on BuiltinBroadbandCatalog)
        IEnumerable<LibraryEntry> scoped = _entries.Where(e => e.Stage != null && Enum.IsDefined(e.Stage.Kind));
        if (q.Kinds != null && q.Kinds.Count > 0)
            scoped = scoped.Where(e => q.Kinds.Contains(e.Stage.Kind));
        if (!string.IsNullOrWhiteSpace(q.SearchText))
        {
            string s = q.SearchText.Trim();
            var (matchKinds, _) = PresetTextLocalizer.ExpandLibrarySearch(s);
            scoped = scoped.Where(e =>
                (e.Stage.PartNumber?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                || (e.Stage.Name?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                || PresetTextLocalizer.Localize(e.Stage.Name).Contains(s, StringComparison.OrdinalIgnoreCase)
                || (e.Vendor?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                || (e.FreqRange?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                || (e.Notes?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                || (e.MatchingNotes?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)
                || matchKinds.Contains(e.Stage.Kind));
        }
        switch (q.FreqFilter)
        {
            case LibraryFreqFilter.LowAndIf:
                scoped = scoped.Where(e => e.FreqMaxMhz.HasValue && e.FreqMaxMhz.Value <= 3500.0);
                break;
            case LibraryFreqFilter.Broadband2To18:
                scoped = scoped.Where(e => e.FreqMinMhz.HasValue && e.FreqMinMhz.Value <= 3000.0 && (!e.FreqMaxMhz.HasValue || e.FreqMaxMhz.Value >= 16000.0));
                break;
            case LibraryFreqFilter.MicrowaveHigh:
                scoped = scoped.Where(e => (e.FreqMaxMhz.HasValue && e.FreqMaxMhz.Value >= 6000.0)
                    || (!e.FreqMaxMhz.HasValue && e.FreqMinMhz.HasValue));
                break;
        }
        if (q.MinGainDb.HasValue) scoped = scoped.Where(e => e.Stage.GainDb >= q.MinGainDb.Value);
        if (q.MaxGainDb.HasValue) scoped = scoped.Where(e => e.Stage.GainDb <= q.MaxGainDb.Value);
        if (q.MaxNfDb.HasValue) scoped = scoped.Where(e => e.Stage.NfDb <= q.MaxNfDb.Value);
        if (q.MinOip3Dbm.HasValue) scoped = scoped.Where(e => e.Stage.Oip3Dbm.HasValue && e.Stage.Oip3Dbm.Value >= q.MinOip3Dbm.Value);
        if (q.OnlyWithS2pScope || q.AssetFilter == LibraryAssetFilter.HasS2p) scoped = scoped.Where(e => e.S2pCount > 0);
        if (q.AssetFilter == LibraryAssetFilter.HasPdf) scoped = scoped.Where(e => e.HasPdf);
        else if (q.AssetFilter == LibraryAssetFilter.HasMatching) scoped = scoped.Where(e => e.HasMatching);

        var scopedList = scoped.ToList();
        var vendorCounts = scopedList
            .GroupBy(e => string.IsNullOrWhiteSpace(e.Vendor) ? "Custom" : e.Vendor.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Vendor: string.IsNullOrWhiteSpace(g.First().Vendor) ? "Custom" : g.First().Vendor.Trim(), Count: g.Count()))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Vendor, StringComparer.OrdinalIgnoreCase)
            .ToList();

        string? effVendor = q.Vendor;
        if (!string.IsNullOrWhiteSpace(effVendor) && !vendorCounts.Any(v => string.Equals(v.Vendor, effVendor, StringComparison.OrdinalIgnoreCase)))
            effVendor = null;

        IEnumerable<LibraryEntry> filtered = string.IsNullOrWhiteSpace(effVendor)
            ? scopedList
            : scopedList.Where(e => string.Equals(string.IsNullOrWhiteSpace(e.Vendor) ? "Custom" : e.Vendor.Trim(), effVendor, StringComparison.OrdinalIgnoreCase));

        filtered = q.SortField switch
        {
            LibrarySortField.PartNumber => q.SortDescending ? filtered.OrderByDescending(e => e.Stage.PartNumber, StringComparer.OrdinalIgnoreCase) : filtered.OrderBy(e => e.Stage.PartNumber, StringComparer.OrdinalIgnoreCase),
            LibrarySortField.Gain => q.SortDescending ? filtered.OrderByDescending(e => e.Stage.GainDb) : filtered.OrderBy(e => e.Stage.GainDb),
            LibrarySortField.Nf => q.SortDescending ? filtered.OrderByDescending(e => e.Stage.NfDb) : filtered.OrderBy(e => e.Stage.NfDb),
            LibrarySortField.Oip3 => q.SortDescending ? filtered.OrderByDescending(e => e.Stage.Oip3Dbm ?? double.NegativeInfinity) : filtered.OrderBy(e => e.Stage.Oip3Dbm ?? double.PositiveInfinity),
            _ => filtered.OrderBy(e => e.Vendor, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Stage.Kind).ThenBy(e => e.Stage.PartNumber, StringComparer.OrdinalIgnoreCase)
        };

        var finalList = filtered.Take(Math.Clamp(q.Limit, 50, 5000)).ToList();
        return new LibraryQueryResult
        {
            Items = finalList,
            TotalMatchingAllVendors = scopedList.Count,
            TotalMatchingSelectedVendor = effVendor == null ? scopedList.Count : vendorCounts.First(v => string.Equals(v.Vendor, effVendor, StringComparison.OrdinalIgnoreCase)).Count,
            TotalLibraryCount = _entries.Count(e => e?.Stage != null && Enum.IsDefined(e.Stage.Kind)),
            VendorCounts = vendorCounts
        };
    }

    public LibraryEntry? GetById(string id)
    {
        if (_db != null && !_hasUnpersistedOverlay) return _db.GetById(id);
        return _entries.FirstOrDefault(e => e.Id == id);
    }

    public void UpsertEntry(LibraryEntry entry, bool replaceAssets = false)
    {
        if (entry?.Stage == null || !Enum.IsDefined(entry.Stage.Kind)) return;
        entry.EnsureParsedFreqBounds();
        if (_db != null)
        {
            _hasUnpersistedOverlay = false;
            _db.UpsertEntry(entry, replaceAssets);
            Revision++;
            return;
        }
        int idx = _entries.FindIndex(e => e.Id == entry.Id);
        if (idx >= 0) _entries[idx] = entry;
        else _entries.Insert(0, entry);
        Revision++;
    }

    public void Save() => SaveTo(WorkspacePaths.LibraryPath());

    public void SaveTo(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string json = JsonSerializer.Serialize(new { entries = Entries }, ProjectStorage.JsonOptions);
        string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    public void AddStageAsEntry(Stage stage, string vendor = "Custom", string freqRange = "2–18 GHz")
    {
        if (stage == null || !Enum.IsDefined(stage.Kind))
            throw new InvalidOperationException(Pick("该器件类型不支持保存到射频器件库", "This stage kind cannot be saved to the RF component library"));
        var cloned = stage.Clone();
        string id = $"lib-custom-{Guid.NewGuid().ToString("N")[..6]}";
        cloned.Id = id;
        cloned.Vendor = string.IsNullOrWhiteSpace(vendor) ? "Custom" : vendor.Trim();
        cloned.Bypassed = false;
        cloned.S2pPath = null;
        cloned.S2pEmbeddedText = null;
        var entry = new LibraryEntry
        {
            Id = id,
            Vendor = cloned.Vendor,
            FreqRange = freqRange,
            PackName = "用户自定义",
            Notes = "用户保存器件",
            Stage = cloned
        };
        entry.EnsureParsedFreqBounds();

        if (_db != null)
        {
            _hasUnpersistedOverlay = false;
            _db.UpsertEntry(entry);
            Revision++;
            return;
        }
        _entries.Insert(0, entry);
        Revision++;
        try { Save(); } catch { }
    }

    public void RemoveById(string id, bool persist = true)
    {
        if (_db != null)
        {
            if (_db.DeleteEntry(id, recordBuiltinTombstone: BuiltinIdSet.Value.Contains(id)))
            {
                _hasUnpersistedOverlay = false;
                Revision++;
            }
            return;
        }
        if (_entries.RemoveAll(e => e.Id == id) > 0)
        {
            Revision++;
            if (persist)
            {
                try { Save(); } catch { }
            }
        }
    }

    public LibraryAsset AttachAssetFile(string componentId, LibraryAssetKind kind, string sourceFilePath, string? label = null, bool makeDefault = true)
    {
        if (_db == null) throw new InvalidOperationException(Pick("当前内存模式器件库不支持文件归档", "In-memory library mode does not support file attachments"));
        var asset = _db.AttachAssetFile(componentId, kind, sourceFilePath, label, makeDefault);
        _hasUnpersistedOverlay = false;
        Revision++;
        return asset;
    }

    public void SetDefaultAsset(string componentId, string assetId, LibraryAssetKind kind)
    {
        if (_db == null) return;
        _db.SetDefaultAsset(componentId, assetId, kind);
        _hasUnpersistedOverlay = false;
        Revision++;
    }

    public void RemoveAsset(string assetId)
    {
        if (_db == null) return;
        _db.RemoveAsset(assetId);
        _hasUnpersistedOverlay = false;
        Revision++;
    }

    public void UpdateMatchingNotes(string componentId, string matchingNotes)
    {
        if (_db != null)
        {
            _db.UpdateMatchingNotes(componentId, matchingNotes);
            _hasUnpersistedOverlay = false;
            Revision++;
            return;
        }
        var e = _entries.FirstOrDefault(x => x.Id == componentId);
        if (e != null) { e.MatchingNotes = matchingNotes; Revision++; }
    }

    public string? ResolveAssetFullPath(LibraryAsset? asset)
    {
        if (asset == null || string.IsNullOrWhiteSpace(asset.RelativePath)) return null;
        return _db != null
            ? _db.ResolveSafePath(asset.RelativePath)
            : WorkspacePaths.ResolveLibraryAssetPath(asset.RelativePath);
    }

    /// <summary>Import vendor library entries from .rflib (ZIP with assets), JSON, or CSV.</summary>
    public (int Added, int Updated) ImportFromFile(string path, bool persist = true)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".rflib" || ext == ".zip")
        {
            if (_db == null) throw new InvalidOperationException(Pick(".rflib 器件包仅支持在 SQLite 器件库模式下导入", ".rflib packages can only be imported in SQLite library mode"));
            var res = _db.ImportRflibPackage(path);
            if (res.Added > 0 || res.Updated > 0)
            {
                _hasUnpersistedOverlay = false;
                Revision++;
            }
            return res;
        }

        bool isCsv = ext == ".csv";
        List<LibraryEntry> incoming = isCsv
            ? ParseCsvEntries(File.ReadAllText(path, Encoding.UTF8))
            : ParseJsonEntries(File.ReadAllText(path, Encoding.UTF8));

        // Drop phantom asset references from plain JSON imports when the target file does not exist on disk.
        if (!isCsv)
        {
            foreach (var entry in incoming)
            {
                if (entry?.Assets == null || entry.Assets.Count == 0) continue;
                entry.Assets.RemoveAll(a =>
                {
                    if (a == null) return true;
                    string? resolved = ResolveAssetFullPath(a);
                    return string.IsNullOrEmpty(resolved) || !File.Exists(resolved);
                });
            }
        }

        if (_db != null && persist)
        {
            var res = _db.UpsertBatch(incoming, matchByVendorPartKind: true, preserveSubSpecsOnUpdate: isCsv);
            if (res.Added > 0 || res.Updated > 0)
            {
                _hasUnpersistedOverlay = false;
                Revision++;
            }
            return res;
        }

        if (_db != null && !persist && !_hasUnpersistedOverlay && _entriesCacheRev != Revision)
        {
            _entries = _db.LoadAllEntries();
            _entriesCacheRev = Revision;
        }

        int added = 0, updated = 0;
        foreach (var item in incoming)
        {
            if (item?.Stage == null || !Enum.IsDefined(item.Stage.Kind)) continue;
            item.Vendor = string.IsNullOrWhiteSpace(item.Vendor) ? "Custom" : item.Vendor.Trim();
            item.Stage.PartNumber = string.IsNullOrWhiteSpace(item.Stage.PartNumber) ? (item.Stage.Name ?? "Part").Trim() : item.Stage.PartNumber.Trim();
            item.Assets ??= new List<LibraryAsset>();
            item.Assets.RemoveAll(a => a == null);
            if (string.IsNullOrWhiteSpace(item.Id))
                item.Id = $"lib-imp-{Guid.NewGuid().ToString("N")[..6]}";
            item.Stage.Id = item.Id;
            item.EnsureParsedFreqBounds();

            if (item.Stage.Kind.IsPassive())
            {
                item.Stage.GainDb = Math.Min(item.Stage.GainDb, 0.0);
                item.Stage.NfDb = Math.Max(-item.Stage.GainDb, 0.0);
            }
            if (item.Stage.Kind == StageKind.SwitchFilterBank && item.Stage.FilterBank == null)
                item.Stage.FilterBank = FilterBankSpec.DefaultBroadband4Band();

            int existing = _entries.FindIndex(e =>
                string.Equals(e.Vendor, item.Vendor, StringComparison.OrdinalIgnoreCase)
                && string.Equals(e.Stage.PartNumber, item.Stage.PartNumber, StringComparison.OrdinalIgnoreCase)
                && e.Stage.Kind == item.Stage.Kind);
            if (existing >= 0)
            {
                if (isCsv)
                    LibraryDatabase.MergeFlatCsvFieldsIntoExisting(_entries[existing], item);
                item.Id = _entries[existing].Id;
                item.Stage.Id = item.Id;
                _entries[existing] = item;
                updated++;
            }
            else
            {
                if (_entries.Any(e => string.Equals(e.Id, item.Id, StringComparison.Ordinal)))
                {
                    item.Id = $"lib-imp-{Guid.NewGuid().ToString("N")[..8]}";
                    item.Stage.Id = item.Id;
                }
                _entries.Add(item);
                added++;
            }
        }
        if (added > 0 || updated > 0)
        {
            Revision++;
            if (_db != null && !persist)
            {
                _hasUnpersistedOverlay = true;
                _entriesCacheRev = Revision;
            }
            else if (persist)
            {
                try { Save(); } catch { }
            }
        }
        return (added, updated);
    }

    public void ExportRflib(string packagePath, IEnumerable<LibraryEntry>? subset = null)
    {
        if (_db == null) throw new InvalidOperationException(Pick("当前模式不支持导出 .rflib 器件包", ".rflib export is not supported in in-memory library mode"));
        _db.ExportRflibPackage(packagePath, subset ?? Entries);
    }

    public void ExportCsv(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        static string Esc(string? raw)
        {
            string s = raw ?? "";
            if (s.Length > 0 && (s[0] == '=' || s[0] == '@' || s[0] == '\t' || s[0] == '\r'
                || ((s[0] == '+' || s[0] == '-') && !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _))))
            {
                s = "'" + s;
            }
            return $"\"{s.Replace("\"", "\"\"")}\"";
        }
        var sb = new StringBuilder();
        sb.AppendLine("Vendor,PartNumber,Name,Kind,FreqRange,GainDb,NfDb,Oip3Dbm,Oip2Dbm,Op1dbDbm,VswrIn,VswrOut,Notes,MatchingNotes,MaxPinDbm,DcVoltageV,DcCurrentMa,UnitCost");
        foreach (var e in Entries)
        {
            var st = e.Stage;
            sb.AppendLine(string.Join(",",
                Esc(e.Vendor),
                Esc(st.PartNumber),
                Esc(st.Name),
                Esc(st.Kind.ToString()),
                Esc(e.FreqRange),
                st.GainDb.ToString("0.##", CultureInfo.InvariantCulture),
                st.NfDb.ToString("0.##", CultureInfo.InvariantCulture),
                st.Oip3Dbm?.ToString("0.##", CultureInfo.InvariantCulture) ?? "",
                st.Oip2Dbm?.ToString("0.##", CultureInfo.InvariantCulture) ?? "",
                st.Op1dbDbm?.ToString("0.##", CultureInfo.InvariantCulture) ?? "",
                st.VswrIn.ToString("0.##", CultureInfo.InvariantCulture),
                st.VswrOut.ToString("0.##", CultureInfo.InvariantCulture),
                Esc(e.Notes),
                Esc(e.MatchingNotes),
                st.MaxPinDbm?.ToString("0.##", CultureInfo.InvariantCulture) ?? "",
                st.DcVoltageV > 0.0 ? st.DcVoltageV.ToString("0.##", CultureInfo.InvariantCulture) : "",
                st.DcCurrentMa > 0.0 ? st.DcCurrentMa.ToString("0.##", CultureInfo.InvariantCulture) : "",
                st.UnitCost > 0.0 ? st.UnitCost.ToString("0.##", CultureInfo.InvariantCulture) : ""));
        }
        WriteAtomicUtf8(path, sb.ToString(), bom: true);
    }

    /// <summary>Generates a UTF-8-BOM Excel-friendly CSV batch import template for rapid vendor catalog ingestion.</summary>
    public static void ExportCsvTemplate(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var sb = new StringBuilder();
        sb.AppendLine("Vendor,PartNumber,Name,Kind,FreqRange,GainDb,NfDb,Oip3Dbm,Oip2Dbm,Op1dbDbm,VswrIn,VswrOut,Notes,MatchingNotes,MaxPinDbm,DcVoltageV,DcCurrentMa,UnitCost");
        sb.AppendLine(Pick("# Kind 支持英文或中文：Amplifier(放大器) / Filter(滤波器) / SwitchFilterBank(开关滤波组) / Mixer(混频器) / Attenuator(衰减器) / Equalizer(均衡器) / Switch(射频开关) / Splitter(功分器) / Coupler(耦合器) / Limiter(限幅器) / Cable(电缆)", "# Supported Kind values: Amplifier / Filter / SwitchFilterBank / Mixer / Attenuator / Equalizer / Switch / Splitter / Coupler / Limiter / Cable"));
        sb.AppendLine(Pick("# 提示：无源器件 GainDb 填负值（如 -2.0），NF 会自动等于插损；空列可留空；以 # 开头的行导入时自动忽略", "# Tip: Enter negative GainDb for passive parts (e.g. -2.0; NF defaults to loss). Empty columns are optional. Lines starting with # are ignored."));
        sb.AppendLine(Pick("# 示例行（删除行首 # 即可导入）：", "# Sample rows (remove leading # to import):"));
        sb.AppendLine(Pick("# ADI,HMC902-EXAMPLE,宽带低噪放示例,Amplifier,2-18 GHz,20.0,1.8,28.0,,16.0,1.5,1.5,请替换为实测或手册参数,50 Ω 隔直电容,12.0,5.0,80,", "# ADI,HMC902-EXAMPLE,Wideband LNA Sample,Amplifier,2-18 GHz,20.0,1.8,28.0,,16.0,1.5,1.5,Replace with datasheet or measured values,50 Ohm DC block,12.0,5.0,80,"));
        sb.AppendLine(Pick("# ADI,HMC1119-EXAMPLE,宽带数控衰减示例,Attenuator,DC-18 GHz,-3.5,3.5,45.0,,24.0,1.4,1.4,请替换为实测或手册参数,,24.0,3.3,5,", "# ADI,HMC1119-EXAMPLE,Wideband DSA Sample,Attenuator,DC-18 GHz,-3.5,3.5,45.0,,24.0,1.4,1.4,Replace with datasheet or measured values,,24.0,3.3,5,"));
        WriteAtomicUtf8(path, sb.ToString(), bom: true);
    }

    private static void WriteAtomicUtf8(string path, string content, bool bom)
    {
        string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, content, new UTF8Encoding(bom));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    private static List<LibraryEntry> ParseJsonEntries(string json) =>
        LibraryDatabase.DeserializeValidatedLibraryEntries(json, allowLibraryWrapper: true);

    private static string UnescapeCsvFormulaGuard(string? raw)
    {
        string s = (raw ?? "").Trim();
        if (s.Length >= 2 && s[0] == '\''
            && (s[1] == '=' || s[1] == '@' || s[1] == '\t' || s[1] == '\r'
                || ((s[1] == '+' || s[1] == '-') && !double.TryParse(s[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out _))))
        {
            return s[1..];
        }
        return s;
    }

    private static List<LibraryEntry> ParseCsvEntries(string rawCsv)
    {
        var list = new List<LibraryEntry>();
        bool sawFirstDataRow = false;
        int rowNum = 0;
        foreach (var cols in ReadCsvRecords(rawCsv))
        {
            rowNum++;
            if (cols.Count == 0) continue;
            string first = UnescapeCsvFormulaGuard(cols[0]);
            if (string.IsNullOrEmpty(first) && cols.All(string.IsNullOrWhiteSpace)) continue;
            if (cols.Count < 6) continue;
            if (!sawFirstDataRow)
            {
                sawFirstDataRow = true;
                if (first.Equals("Vendor", StringComparison.OrdinalIgnoreCase)
                    || first.Equals("厂商", StringComparison.OrdinalIgnoreCase)
                    || first.Equals("厂家", StringComparison.OrdinalIgnoreCase)
                    || (cols.Count > 1 && cols[1].Trim().Equals("PartNumber", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
            }

            var kindOpt = ParseStageKind(cols[3]);
            if (!kindOpt.HasValue) continue;
            var kind = kindOpt.Value;
            var st = Stage.DefaultForKind(kind, $"imp-{list.Count + 1}");
            st.PartNumber = UnescapeCsvFormulaGuard(cols[1]);
            string parsedName = UnescapeCsvFormulaGuard(cols[2]);
            st.Name = string.IsNullOrWhiteSpace(parsedName) ? st.PartNumber : parsedName;

            var mask = CsvProvidedFields.None;
            if (TryParseCsvNum(cols, 5, rowNum, "GainDb", allowClearToken: false, out bool gClear, out double g))
            {
                st.GainDb = kind.IsPassive() ? -Math.Abs(g) : g;
                mask |= CsvProvidedFields.Gain;
            }
            if (TryParseCsvNum(cols, 6, rowNum, "NfDb", allowClearToken: false, out _, out double nf))
            {
                st.NfDb = kind.IsPassive() ? Math.Max(-st.GainDb, 0.0) : Math.Max(nf, 0.0);
                mask |= CsvProvidedFields.Nf;
            }
            else if (kind.IsPassive()) st.NfDb = Math.Max(-st.GainDb, 0.0);

            if (TryParseCsvNum(cols, 7, rowNum, "Oip3Dbm", allowClearToken: true, out bool o3Clear, out double o3))
            {
                st.Oip3Dbm = o3Clear ? null : o3;
                mask |= CsvProvidedFields.Oip3;
            }
            else st.Oip3Dbm = null;

            if (TryParseCsvNum(cols, 8, rowNum, "Oip2Dbm", allowClearToken: true, out bool o2Clear, out double o2))
            {
                st.Oip2Dbm = o2Clear ? null : o2;
                mask |= CsvProvidedFields.Oip2;
            }
            else st.Oip2Dbm = null;

            if (TryParseCsvNum(cols, 9, rowNum, "Op1dbDbm", allowClearToken: true, out bool p1Clear, out double p1))
            {
                st.Op1dbDbm = p1Clear ? null : p1;
                mask |= CsvProvidedFields.Op1db;
            }
            else st.Op1dbDbm = null;

            if (TryParseCsvNum(cols, 10, rowNum, "VswrIn", allowClearToken: false, out _, out double vi))
            {
                st.VswrIn = Math.Clamp(vi, 1.0, 20.0);
                mask |= CsvProvidedFields.VswrIn;
            }
            if (TryParseCsvNum(cols, 11, rowNum, "VswrOut", allowClearToken: false, out _, out double vo))
            {
                st.VswrOut = Math.Clamp(vo, 1.0, 20.0);
                mask |= CsvProvidedFields.VswrOut;
            }
            if (TryParseCsvNum(cols, 14, rowNum, "MaxPinDbm", allowClearToken: true, out bool mpClear, out double mp))
            {
                st.MaxPinDbm = mpClear ? null : mp;
                mask |= CsvProvidedFields.MaxPin;
            }
            else st.MaxPinDbm = null;

            if (TryParseCsvNum(cols, 15, rowNum, "DcVoltageV", allowClearToken: false, out _, out double dv))
            {
                st.DcVoltageV = Math.Max(dv, 0.0);
                mask |= CsvProvidedFields.DcVoltage;
            }
            else st.DcVoltageV = 0.0;

            if (TryParseCsvNum(cols, 16, rowNum, "DcCurrentMa", allowClearToken: false, out _, out double dc))
            {
                st.DcCurrentMa = Math.Max(dc, 0.0);
                mask |= CsvProvidedFields.DcCurrent;
            }
            else st.DcCurrentMa = 0.0;

            if (TryParseCsvNum(cols, 17, rowNum, "UnitCost", allowClearToken: false, out _, out double uc))
            {
                st.UnitCost = Math.Max(uc, 0.0);
                mask |= CsvProvidedFields.UnitCost;
            }
            else st.UnitCost = 0.0;

            st.Vendor = string.IsNullOrWhiteSpace(first) ? "Custom" : first;

            if (kind == StageKind.Filter) st.FilterType = FilterTypeExtensions.InferFromText(st.Name, st.PartNumber) ?? FilterType.BandPass;
            else if (kind == StageKind.Splitter) st.SplitterType = SplitterTypeExtensions.InferFromText(st.Name, st.PartNumber) ?? SplitterType.Way2;
            else if (kind == StageKind.Switch) st.SwitchType = SwitchTypeExtensions.InferFromText(st.Name, st.PartNumber) ?? SwitchType.Spdt;
            else if (kind == StageKind.Attenuator) st.AttenuatorType = AttenuatorTypeExtensions.InferFromText(st.Name, st.PartNumber) ?? AttenuatorType.Dsa;

            string freqRange = cols.Count > 4 ? UnescapeCsvFormulaGuard(cols[4]) : "";
            if (!string.IsNullOrWhiteSpace(freqRange)) mask |= CsvProvidedFields.FreqRange;
            string notes = cols.Count > 12 ? UnescapeCsvFormulaGuard(cols[12]) : "";
            if (cols.Count > 12 && !string.IsNullOrWhiteSpace(notes)) mask |= CsvProvidedFields.Notes;
            string matchNotes = cols.Count > 13 ? UnescapeCsvFormulaGuard(cols[13]) : "";
            if (cols.Count > 13 && !string.IsNullOrWhiteSpace(matchNotes)) mask |= CsvProvidedFields.MatchingNotes;

            var entry = new LibraryEntry
            {
                Id = $"lib-csv-{Guid.NewGuid().ToString("N")[..6]}",
                Vendor = string.IsNullOrWhiteSpace(first) ? "Custom" : first,
                FreqRange = freqRange,
                PackName = "导入器件库",
                Notes = notes,
                MatchingNotes = matchNotes,
                Stage = st,
                CsvFieldMask = mask
            };
            entry.EnsureParsedFreqBounds();
            list.Add(entry);
        }
        return list;
    }

    private static bool TryParseCsvNum(
        List<string> cols, int idx, int rowNum, string colName, bool allowClearToken, out bool isExplicitClear, out double val)
    {
        isExplicitClear = false;
        val = 0.0;
        if (idx >= cols.Count) return false;
        string raw = UnescapeCsvFormulaGuard(cols[idx]);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (allowClearToken && (raw is "-" or "—" or "null" or "NULL"))
        {
            isExplicitClear = true;
            return true;
        }
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out val) && double.IsFinite(val))
            return true;
        throw new InvalidDataException(Pick($"CSV 第 {rowNum} 行「{colName}」数值格式无效：{raw}", $"CSV row {rowNum} column \"{colName}\" has invalid numeric value: {raw}"));
    }

    /// <summary>RFC-4180 multi-line aware CSV record parser (preserves quoted newlines inside Notes/MatchingNotes).</summary>
    private static List<List<string>> ReadCsvRecords(string text)
    {
        var records = new List<List<string>>();
        if (string.IsNullOrEmpty(text)) return records;
        int start = text[0] == '\uFEFF' ? 1 : 0;
        var row = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;

        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (!inQuotes && row.Count == 0 && string.IsNullOrWhiteSpace(field.ToString()) && c == '#')
            {
                // Skip entire unquoted # comment line (even with leading spaces) so stray quotes inside comments never swallow subsequent CSV rows,
                // while preserving quoted fields like "#1 RF Labs" exported by ExportCsv.
                field.Clear();
                while (i < text.Length && text[i] != '\r' && text[i] != '\n') i++;
                if (i + 1 < text.Length && text[i] == '\r' && text[i + 1] == '\n') i++;
                continue;
            }
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else
            {
                if (c == '"' && field.Length == 0)
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    row.Add(field.ToString());
                    field.Clear();
                }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    row.Add(field.ToString());
                    field.Clear();
                    records.Add(row);
                    row = new List<string>();
                }
                else
                {
                    field.Append(c);
                }
            }
        }

        if (inQuotes)
            throw new InvalidDataException(Pick("CSV 格式错误：存在未闭合的双引号，已中止导入以避免后续数据错位丢失。", "CSV syntax error: unclosed double quote; import aborted to prevent data corruption."));

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            records.Add(row);
        }
        return records;
    }

    private static StageKind? ParseStageKind(string text)
    {
        string t = (text ?? "").Trim();
        if (string.IsNullOrEmpty(t)) return null;
        if (Enum.TryParse<StageKind>(t, true, out var parsed))
            return Enum.IsDefined(parsed) ? parsed : null;
        if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            return null;
        if (t.Contains("ADC", StringComparison.OrdinalIgnoreCase) || t.Contains("模数")) return null;
        if (t.Contains("滤波组") || t.Equals("SFB", StringComparison.OrdinalIgnoreCase)) return StageKind.SwitchFilterBank;
        if (t.Contains("滤波") || t.Equals("FLT", StringComparison.OrdinalIgnoreCase)) return StageKind.Filter;
        if (t.Contains("混频") || t.Equals("MIX", StringComparison.OrdinalIgnoreCase)) return StageKind.Mixer;
        if (t.Contains("衰减") || t.Equals("ATT", StringComparison.OrdinalIgnoreCase) || t.Contains("DSA", StringComparison.OrdinalIgnoreCase)) return StageKind.Attenuator;
        if (t.Contains("均衡") || t.Equals("EQ", StringComparison.OrdinalIgnoreCase)) return StageKind.Equalizer;
        if (t.Contains("开关") || t.Equals("SW", StringComparison.OrdinalIgnoreCase)) return StageKind.Switch;
        if (t.Contains("功分") || t.Equals("DIV", StringComparison.OrdinalIgnoreCase)) return StageKind.Splitter;
        if (t.Contains("耦合") || t.Equals("CPL", StringComparison.OrdinalIgnoreCase)) return StageKind.Coupler;
        if (t.Contains("限幅") || t.Equals("LIM", StringComparison.OrdinalIgnoreCase)) return StageKind.Limiter;
        if (t.Contains("电缆") || t.Contains("传输线") || t.Equals("CBL", StringComparison.OrdinalIgnoreCase)) return StageKind.Cable;
        if (t.Contains("放大", StringComparison.Ordinal) || t.Contains("低噪放", StringComparison.Ordinal)
            || t.Contains("功放", StringComparison.Ordinal) || t.Contains("驱动", StringComparison.Ordinal)
            || t.Equals("AMP", StringComparison.OrdinalIgnoreCase) || t.Equals("LNA", StringComparison.OrdinalIgnoreCase)
            || t.Equals("PA", StringComparison.OrdinalIgnoreCase) || t.Equals("VGA", StringComparison.OrdinalIgnoreCase)
            || t.Equals("DVGA", StringComparison.OrdinalIgnoreCase) || t.Contains("Amplifier", StringComparison.OrdinalIgnoreCase))
            return StageKind.Amplifier;
        return null;
    }
}
