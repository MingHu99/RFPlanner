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
    private const string BuiltinBackfillV2VvaMetaKey = "builtin_backfill_v2_vva";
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
                bool runVvaBackfill = !string.Equals(db.GetMeta(BuiltinBackfillV2VvaMetaKey), "1", StringComparison.Ordinal);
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
                    if (isCustomizedLegacy)
                        continue;
                    bool upgraded = false;
                    if (runOneTimeBackfill && ApplyLegacyBuiltinBackfill(cur, b))
                        upgraded = true;
                    if (runVvaBackfill && cur.Stage.Kind == StageKind.Attenuator
                        && cur.Stage.EffectiveAttenuatorType() == AttenuatorType.Vva
                        && cur.Stage.VvaCurve == null && b.Stage.VvaCurve != null)
                    {
                        cur.Stage.VvaCurve = b.Stage.VvaCurve.Clone();
                        upgraded = true;
                    }
                    if (upgraded)
                        upgrades.Add(cur);
                }
                if (upgrades.Count > 0)
                    db.UpsertBuiltinsRespectingTombstones(upgrades, onlyIfNotExists: false);
                if (runOneTimeBackfill)
                    db.SetMeta(BuiltinBackfillV1MetaKey, "1");
                if (runVvaBackfill)
                    db.SetMeta(BuiltinBackfillV2VvaMetaKey, "1");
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
        if (cur.Stage.Kind == StageKind.Attenuator && cur.Stage.EffectiveAttenuatorType() == AttenuatorType.Vva
            && cur.Stage.VvaCurve == null && b.Stage.VvaCurve != null)
        {
            cur.Stage.VvaCurve = b.Stage.VvaCurve.Clone();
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
        if (q.CoverFreqMhz is double coverF && double.IsFinite(coverF) && coverF > 0.0)
        {
            scoped = scoped.Where(e =>
            {
                e.EnsureParsedFreqBounds();
                return (e.FreqMinMhz.HasValue || e.FreqMaxMhz.HasValue)
                    && (!e.FreqMinMhz.HasValue || e.FreqMinMhz.Value <= coverF)
                    && (!e.FreqMaxMhz.HasValue || e.FreqMaxMhz.Value >= coverF);
            });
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
}
