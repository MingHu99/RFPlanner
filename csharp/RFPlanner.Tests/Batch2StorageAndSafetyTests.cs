using System.IO.Compression;
using System.Text;
using System.Text.Json;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class Batch2StorageAndSafetyTests
{
    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryCleanupDir(string dir)
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch { }
    }

    public static void RunAll()
    {
        RunTest("b2_rflib_prevents_cross_component_asset_overwrite_and_sanitizes_manifest", () =>
        {
            string tmpDir = CreateWorkTempDir("rflib");
            try
            {
                string dbPath = Path.Combine(tmpDir, "lib.db");
                var db = new LibraryDatabase(dbPath, tmpDir);

                var victim = new LibraryEntry
                {
                    Id = "lib-victim",
                    Vendor = "ADI",
                    FreqRange = "2-18 GHz",
                    Stage = new Stage
                    {
                        Id = "lib-victim",
                        Name = "Victim LNA",
                        PartNumber = "HMC8410",
                        Vendor = "ADI",
                        Kind = StageKind.Amplifier,
                        GainDb = 19.0,
                        NfDb = 1.2
                    }
                };
                db.UpsertEntry(victim);

                string srcS2p = Path.Combine(tmpDir, "victim_orig.s2p");
                const string victimPayload = "# MHz S DB R 50\n10000 -20 0 19 0 -45 0 -20 0\n";
                File.WriteAllText(srcS2p, victimPayload, Encoding.UTF8);
                var victimAsset = db.AttachAssetFile("lib-victim", LibraryAssetKind.S2p, srcS2p, "Nominal", makeDefault: true);
                string victimAbs = db.ResolveSafePath(victimAsset.RelativePath)!;
                Assert(File.Exists(victimAbs), "Victim S2P must exist in vault");

                // Craft hostile .rflib with uppercase Manifest.json, null entry, Adc entry, victim-colliding asset path, and dangling asset
                string rflibPath = Path.Combine(tmpDir, "hostile.rflib");
                const string attackerPayload = "# MHz S DB R 50\n10000 -5 0 -40 0 -5 0 -5 0\n";
                string victimRelZip = victimAsset.RelativePath.Replace('\\', '/');

                var attacker = new LibraryEntry
                {
                    Id = "lib-attacker",
                    Vendor = "Evil",
                    FreqRange = "1-10 GHz",
                    Stage = new Stage
                    {
                        Id = "lib-attacker",
                        Name = "Spoofed Amp",
                        PartNumber = "SPOOF-1",
                        Vendor = "Evil",
                        Kind = StageKind.Amplifier,
                        GainDb = 10.0,
                        NfDb = 3.0
                    },
                    Assets = new List<LibraryAsset>
                    {
                        new() { Id = "ast-col", Kind = LibraryAssetKind.S2p, RelativePath = victimRelZip, IsDefault = true },
                        new() { Id = "ast-miss", Kind = LibraryAssetKind.S2p, RelativePath = "assets/s2p/Evil/SPOOF-1/missing.s2p", IsDefault = false }
                    }
                };
                // Legacy ADC manifest JSON ("kind": "Adc") must still be skipped safely on .rflib import
                const string legacyAdcJson = """{"id":"lib-adc-skip","vendor":"TI","freq_range":"DC-6 GHz","stage":{"id":"lib-adc-skip","name":"Bad ADC","part_number":"ADC99","kind":"Adc"}}""";

                string manifestJson = "["
                    + "null,"
                    + legacyAdcJson + ","
                    + JsonSerializer.Serialize(attacker, ProjectStorage.JsonOptions)
                    + "]";

                using (var zip = ZipFile.Open(rflibPath, ZipArchiveMode.Create))
                {
                    var mEntry = zip.CreateEntry("Manifest.json");
                    using (var sw = new StreamWriter(mEntry.Open(), new UTF8Encoding(false)))
                        sw.Write(manifestJson);

                    var aEntry = zip.CreateEntry(victimRelZip);
                    using (var sw = new StreamWriter(aEntry.Open(), new UTF8Encoding(false)))
                        sw.Write(attackerPayload);
                }

                var (added, updated) = db.ImportRflibPackage(rflibPath);
                Assert(added == 1 && updated == 0, $"Expected 1 valid entry added (Adc & null skipped), got added={added}, updated={updated}");
                Assert(db.GetById("lib-adc-skip") == null, "Adc entry must not be imported");

                // Victim file must remain completely untouched
                Assert(File.ReadAllText(victimAbs, Encoding.UTF8) == victimPayload,
                    "Malicious .rflib overwrote another component's vault asset!");

                var imported = db.GetById("lib-attacker");
                Assert(imported != null && imported.Assets.Count == 1,
                    $"Attacker should have 1 valid asset (dangling stripped), got {imported?.Assets.Count}");
                Assert(!string.Equals(imported!.Assets[0].RelativePath, victimAsset.RelativePath, StringComparison.OrdinalIgnoreCase),
                    "Imported colliding asset must be isolated to its own canonical vault path");
                string attackerAbs = db.ResolveSafePath(imported.Assets[0].RelativePath)!;
                Assert(File.Exists(attackerAbs) && File.ReadAllText(attackerAbs, Encoding.UTF8) == attackerPayload,
                    "Attacker's own isolated asset content mismatch");
            }
            finally
            {
                TryCleanupDir(tmpDir);
            }
        });

        RunTest("b2_project_storage_blocks_cwd_traversal_unc_and_prefers_embedded_s2p", () =>
        {
            string tmpDir = CreateWorkTempDir("s2psec");
            try
            {
                string projDir = Path.Combine(tmpDir, "proj");
                Directory.CreateDirectory(projDir);
                string projFile = Path.Combine(projDir, "demo.rfp.json");

                string siblingPath = Path.Combine(projDir, "shared.s2p");
                File.WriteAllText(siblingPath, "# MHz S DB R 50\n10000 -25 0 30 0 -50 0 -25 0\n", Encoding.UTF8);

                // Block UNC / SMB paths and CWD-relative parent traversal when projectFilePath is null
                Assert(ProjectStorage.ResolveStageS2pPath(@"\\evil-host\share\leak.s2p", projFile) == null,
                    "UNC path must be rejected by ResolveStageS2pPath");
                Assert(ProjectStorage.ResolveStageS2pPath(@"..\secret.s2p", null) == null,
                    "Relative parent traversal without project path must be rejected");

                // Embedded Touchstone must take precedence over unrelated sibling file sharing only basename
                var proj = Presets.BlankChain();
                proj.Stages[0].S2pPath = @"missing_folder\shared.s2p";
                proj.Stages[0].S2pEmbeddedText = "# MHz S DB R 50\n10000 -25 0 12 0 -50 0 -25 0\n";

                var (map, embeddedCount, warnings) = ProjectStorage.ResolveProjectS2pMap(proj, projDir);
                Assert(warnings.Count == 0 && embeddedCount == 1, $"Expected 0 warnings & 1 embedded fallback, got warnings={warnings.Count}, embedded={embeddedCount}");
                Assert(map.TryGetValue(proj.Stages[0].Id, out var ts), "Embedded S2P must resolve");
                double s21Db = 20.0 * Math.Log10(Math.Max(ts!.Points[0].S21.Magnitude, 1e-12));
                AssertNear(s21Db, 12.0, 0.05, "Embedded S2P (+12 dB) must not be hijacked by loose sibling (+30 dB)");
            }
            finally
            {
                TryCleanupDir(tmpDir);
            }
        });

        RunTest("b2_project_sanitize_and_clone_survive_nulls_invalid_enums_and_dup_diagram_ids", () =>
        {
            string tmpDir = CreateWorkTempDir("sanitize");
            try
            {
                string hostileJson = """
                {
                  "schema_version": 2,
                  "config": {
                    "name": null,
                    "direction": 99,
                    "iip3_method": 77,
                    "center_freq_mhz": -50,
                    "bandwidth_mhz": 0,
                    "temperature_k": -5
                  },
                  "stages": [
                    null,
                    {
                      "id": "dup",
                      "name": null,
                      "kind": 99,
                      "gain_db": 12.0,
                      "nf_db": -3.0,
                      "vswr_in": 0.4,
                      "adc": { "full_scale_vpp": 0, "sample_rate_msps": -10, "enob": 99 },
                      "mixer": { "mode": 88, "lo_freq_mhz": -20 }
                    },
                    {
                      "id": "dup",
                      "name": "BadFilter",
                      "kind": "Filter",
                      "filter_type": 99,
                      "filter_stopband_bands": [null]
                    },
                    {
                      "id": "sfb1",
                      "name": "SFB",
                      "kind": "SwitchFilterBank",
                      "filter_bank": { "channels": [null] }
                    }
                  ],
                  "states": [
                    null,
                    {
                      "id": "st1",
                      "name": null,
                      "center_freq_mhz": -10,
                      "bandwidth_mhz": 0,
                      "temperature_k": 0,
                      "stage_gain_deltas": null,
                      "stage_nf_deltas": null,
                      "stage_bypass_overrides": null,
                      "stage_channel_overrides": null,
                      "stage_lo_overrides": null
                    }
                  ],
                  "custom_diagram": {
                    "nodes": [
                      null,
                      { "id": "n1", "label": "Node A", "x": 100, "y": 100 },
                      { "id": "n1", "label": "Node B", "x": 200, "y": 100 }
                    ],
                    "wires": [null],
                    "groups": [null]
                  }
                }
                """;
                string path = Path.Combine(tmpDir, "hostile.rfp.json");
                File.WriteAllText(path, hostileJson, Encoding.UTF8);

                var proj = ProjectStorage.LoadProject(path);
                Assert(proj.Config.Direction == ChainDirection.Receive, "Invalid Direction enum must default to Receive");
                Assert(proj.Config.Iip3Method == Iip3Method.CoherentVoltage, "Invalid Iip3Method must default to CoherentVoltage");
                AssertNear(proj.Config.CenterFreqMhz, 10000.0, 1e-6, "Negative CenterFreqMhz fallback");
                Assert(proj.Stages.Count == 3, $"Null stage must be stripped, got {proj.Stages.Count}");
                Assert(proj.Stages[0].Id != proj.Stages[1].Id, "Duplicate Stage IDs must be deduplicated");
                Assert(proj.Stages[0].Kind == StageKind.Amplifier, "Invalid StageKind 99 must default to Amplifier");
                Assert(proj.Stages[0].Mixer == null, "Non-Mixer stage should drop mismatched Mixer sub-model");
                Assert(proj.Stages[1].FilterType == null, "Invalid FilterType 99 must clear to null");
                Assert(proj.States.Count == 1 && proj.States[0].StageGainDeltas != null, "State dictionaries must be coalesced");
                Assert(proj.States[0].CenterFreqMhz == null && proj.States[0].BandwidthMhz == null && proj.States[0].TemperatureK == null,
                    "Non-positive state overrides must be cleared to null");
                Assert(proj.CustomDiagram != null && proj.CustomDiagram.Nodes.Count == 2
                    && proj.CustomDiagram.Nodes[0].Id != proj.CustomDiagram.Nodes[1].Id,
                    "Duplicate CustomDiagram node IDs must be deduplicated");

                // Clone, CascadeEngine evaluation, and CustomDiagramEngine layout must all succeed without throwing
                var cloned = proj.Clone();
                var eval = CascadeEngine.EvaluateChain(cloned);
                Assert(eval.Stages.Count == 3 && double.IsFinite(eval.Summary.TotalGainDb), "Sanitized chain evaluation must be finite");
                CustomDiagramEngine.AutoArrange(cloned.CustomDiagram!);
                CustomDiagramEngine.RefitAutoFitGroups(cloned.CustomDiagram!);
            }
            finally
            {
                TryCleanupDir(tmpDir);
            }
        });

        RunTest("b2_workspace_sanitize_filename_blocks_reserved_dots_and_long_names", () =>
        {
            string s1 = WorkspacePaths.SanitizeFileName("CON .");
            string s2 = WorkspacePaths.SanitizeFileName("CON.a.s2p");
            string s3 = WorkspacePaths.SanitizeFileName("NUL.tar.gz");
            string s4 = WorkspacePaths.SanitizeFileName("aux .txt");
            string longRaw = new string('x', 150) + ".s2p";
            string s5 = WorkspacePaths.SanitizeFileName(longRaw);

            Assert(s1.StartsWith("_", StringComparison.Ordinal) && !s1.EndsWith('.'), $"Expected neutralized 'CON .', got '{s1}'");
            Assert(s2.StartsWith("_", StringComparison.Ordinal) && s2.EndsWith(".s2p", StringComparison.OrdinalIgnoreCase), $"Expected neutralized 'CON.a.s2p', got '{s2}'");
            Assert(s3.StartsWith("_", StringComparison.Ordinal), $"Expected neutralized 'NUL.tar.gz', got '{s3}'");
            Assert(s4.StartsWith("_", StringComparison.Ordinal), $"Expected neutralized 'aux .txt', got '{s4}'");
            Assert(s5.Length <= 100 && s5.EndsWith(".s2p", StringComparison.OrdinalIgnoreCase), $"Long filename must cap <=100 preserving ext, got len={s5.Length} '{s5}'");
        });

        RunTest("b2_sqlite_set_default_asset_query_and_normalize_entry", () =>
        {
            string tmpDir = CreateWorkTempDir("sqldb");
            try
            {
                var db = new LibraryDatabase(Path.Combine(tmpDir, "lib.db"), tmpDir);

                // NormalizeEntry clamps passive positive gain, negative NF, invalid VSWR, non-finite OIP3
                var att = new LibraryEntry
                {
                    Id = "lib-att-norm",
                    Vendor = "Mini-Circuits",
                    FreqRange = "DC-18 GHz",
                    Stage = new Stage
                    {
                        Id = "lib-att-norm",
                        Name = "10dB Pad",
                        PartNumber = "VAT-10",
                        Kind = StageKind.Attenuator,
                        GainDb = 10.0, // invalid positive gain for passive
                        NfDb = -4.0,
                        VswrIn = 0.2,
                        VswrOut = double.NaN,
                        Oip3Dbm = double.PositiveInfinity
                    }
                };
                db.UpsertEntry(att);
                var savedAtt = db.GetById("lib-att-norm")!;
                Assert(savedAtt.Stage.GainDb <= 0.0 && Math.Abs(savedAtt.Stage.GainDb) < 1e-6, $"Passive positive gain must clamp to <=0, got {savedAtt.Stage.GainDb}");
                AssertNear(savedAtt.Stage.NfDb, 0.0, 1e-6, "Passive NF must match clamped loss");
                Assert(savedAtt.Stage.VswrIn >= 1.0 && savedAtt.Stage.VswrOut >= 1.0, "VSWR must normalize >= 1.0");
                Assert(savedAtt.Stage.Oip3Dbm == null, "Non-finite OIP3 must normalize to null");

                // SetDefaultAsset must reject cross-kind or nonexistent asset IDs without clearing current default
                string s2pFile = Path.Combine(tmpDir, "a.s2p");
                string pdfFile = Path.Combine(tmpDir, "a.pdf");
                File.WriteAllText(s2pFile, "# MHz S DB R 50\n1000 -20 0 -10 0 -10 0 -20 0\n");
                File.WriteAllText(pdfFile, "%PDF-1.4\n");
                var s2pAsset = db.AttachAssetFile("lib-att-norm", LibraryAssetKind.S2p, s2pFile, "S2P", makeDefault: true);
                var pdfAsset = db.AttachAssetFile("lib-att-norm", LibraryAssetKind.DatasheetPdf, pdfFile, "PDF", makeDefault: true);

                db.SetDefaultAsset("lib-att-norm", pdfAsset.Id, LibraryAssetKind.S2p); // cross-kind!
                db.SetDefaultAsset("lib-att-norm", "nonexistent-id", LibraryAssetKind.S2p);
                var afterBadDefault = db.GetById("lib-att-norm")!;
                Assert(afterBadDefault.Assets.Any(a => a.Id == s2pAsset.Id && a.IsDefault),
                    "Invalid/cross-kind SetDefaultAsset must not wipe existing S2P default");

                // Query must combine OnlyWithS2pScope AND AssetFilter=HasPdf
                var s2pOnly = new LibraryEntry
                {
                    Id = "lib-s2p-only",
                    Vendor = "ADI",
                    FreqRange = "2-18 GHz",
                    Stage = new Stage { Id = "lib-s2p-only", Name = "LNA", PartNumber = "LNA-S2P", Kind = StageKind.Amplifier, GainDb = 18, NfDb = 1.8 }
                };
                db.UpsertEntry(s2pOnly);
                db.AttachAssetFile("lib-s2p-only", LibraryAssetKind.S2p, s2pFile, "S2P", makeDefault: true);

                var bothRes = db.Query(new LibraryQuery { OnlyWithS2pScope = true, AssetFilter = LibraryAssetFilter.HasPdf });
                Assert(bothRes.Items.Count == 1 && bothRes.Items[0].Id == "lib-att-norm",
                    $"OnlyWithS2pScope + HasPdf must intersect (AND), got {bothRes.Items.Count} items");
            }
            finally
            {
                TryCleanupDir(tmpDir);
            }
        });

        RunTest("b2_csv_import_comments_vendor_name_adc_skip_passive_loss_and_add_stage_clean", () =>
        {
            string tmpDir = CreateWorkTempDir("csvimp");
            try
            {
                string csvPath = Path.Combine(tmpDir, "vendors.csv");
                string csv = string.Join("\r\n", new[]
                {
                    "# Note: 3\" coax bench data, 厂商样例",
                    "Vendor,PartNumber,Name,Kind,FreqRange,GainDb,NfDb,Oip3Dbm,Oip2Dbm,Op1dbDbm,VswrIn,VswrOut",
                    "微波厂商,ATT-10,10dB衰减器,Attenuator,DC-18 GHz,10,10,,,24,1.3,1.3",
                    "TI,ADC12DJ3200,高速ADC,Adc,DC-6 GHz,0,25,,,,,",
                    "ADI,BAD-ENUM,未知类型,999,2-18 GHz,15,2,30,,18,1.5,1.5"
                });
                File.WriteAllText(csvPath, csv, Encoding.UTF8);

                var lib = ComponentLibrary.OpenDatabase(Path.Combine(tmpDir, "lib.db"), tmpDir, migrateLegacyJson: false, seedBuiltins: false);
                var (added, updated) = lib.ImportFromFile(csvPath, persist: true);
                Assert(added == 1 && updated == 0, $"Expected exactly 1 valid row imported, got added={added}, updated={updated}");
                var entry = lib.Entries.Single();
                Assert(entry.Vendor == "微波厂商", $"Vendor containing '厂商' must not be dropped as header, got '{entry.Vendor}'");
                AssertNear(entry.Stage.GainDb, -10.0, 1e-6, "Positive passive insertion loss in CSV must become negative GainDb");

                // AddStageAsEntry must set Stage.Vendor and strip transient Bypassed / S2P fields
                var dirtyStage = new Stage
                {
                    Id = "st-1",
                    Name = "Custom LNA",
                    PartNumber = "CUST-1",
                    Kind = StageKind.Amplifier,
                    GainDb = 20.0,
                    NfDb = 1.5,
                    Bypassed = true,
                    S2pPath = "temp.s2p",
                    S2pEmbeddedText = "# MHz S DB R 50\n1000 0 0 20 0 -40 0 0 0\n"
                };
                lib.AddStageAsEntry(dirtyStage, vendor: "MyLab", freqRange: "2-6 GHz");
                var custom = lib.Entries.First(e => e.Vendor == "MyLab");
                Assert(custom.Stage.Vendor == "MyLab" && !custom.Stage.Bypassed
                    && custom.Stage.S2pPath == null && custom.Stage.S2pEmbeddedText == null,
                    "AddStageAsEntry must clean Bypassed/S2P fields and assign Stage.Vendor");
            }
            finally
            {
                TryCleanupDir(tmpDir);
            }
        });
    }
}
