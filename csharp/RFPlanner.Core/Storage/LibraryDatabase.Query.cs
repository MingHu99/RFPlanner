using System.Text.Json;
using Microsoft.Data.Sqlite;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;

namespace RFPlanner.Core.Storage;

public sealed partial class LibraryDatabase
{
    /// <summary>
    /// Runs indexed SQLite filtering, vendor aggregation, and numeric sorting in milliseconds even at 100,000+ rows.
    /// </summary>
    public LibraryQueryResult Query(LibraryQuery q)
    {
        using var conn = OpenConnection();

        int totalAll = GetTotalCountInternal(conn);
        var whereParts = new List<string>();
        var baseParams = new List<(string Name, object Value)>();

        if (q.Kinds != null && q.Kinds.Count > 0)
        {
            var kindNames = new List<string>();
            int ki = 0;
            foreach (var k in q.Kinds)
            {
                if ((int)k == ProjectStorage.LegacyAdcStageKindValue) continue;
                string pName = $"@k{ki++}";
                kindNames.Add(pName);
                baseParams.Add((pName, (int)k));
            }
            if (kindNames.Count > 0)
            {
                whereParts.Add(kindNames.Count == 1
                    ? $"kind = {kindNames[0]}"
                    : $"kind IN ({string.Join(",", kindNames)})");
            }
            else
            {
                whereParts.Add("1 = 0");
            }
        }
        else
        {
            whereParts.Add("kind <> @adcKind");
            baseParams.Add(("@adcKind", ProjectStorage.LegacyAdcStageKindValue));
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

        if (q.CoverFreqMhz is double coverF && double.IsFinite(coverF) && coverF > 0.0)
        {
            whereParts.Add("((freq_min_mhz IS NOT NULL OR freq_max_mhz IS NOT NULL) AND (freq_min_mhz IS NULL OR freq_min_mhz <= @coverF) AND (freq_max_mhz IS NULL OR freq_max_mhz >= @coverF))");
            baseParams.Add(("@coverF", coverF));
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
