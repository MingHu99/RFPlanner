using System.IO;
using System.IO.Compression;
using System.Text;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class Cycle5CoreAndFuzzTests
{
    public static void RunAll()
    {
        RunTest("c5_sparam_tx_single_segment_labels_and_mixer_only_skip", () =>
        {
            // Case A: TX [Mixer -> PA -> Filter] (single segment after mixer) => "RF 发射输出段"
            var txAfterMix = new ChainProject
            {
                Config = new SystemConfig { Direction = ChainDirection.Transmit, CenterFreqMhz = 400.0, BandwidthMhz = 20.0 },
                Stages =
                [
                    new Stage { Id = "m1", Name = "UpMix", Kind = StageKind.Mixer, GainDb = -8.0, NfDb = 8.0, Mixer = new MixerSpec { Mode = MixerMode.UpConvert, LoFreqMhz = 9600.0, TargetIfMhz = 10000.0 } },
                    new Stage { Id = "pa1", Name = "PA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 4.0, Oip3Dbm = 40.0, Op1dbDbm = 30.0 },
                    new Stage { Id = "f1", Name = "BPF", Kind = StageKind.Filter, FilterType = FilterType.BandPass, GainDb = -1.5, NfDb = 1.5, FilterPassbandStartMhz = 9500.0, FilterPassbandStopMhz = 10500.0 }
                ]
            };
            var evA = CascadeEngine.EvaluateChain(txAfterMix);
            var segsA = SParamEngine.DetectSegments(txAfterMix, evA);
            Assert(segsA.Count == 1, $"Expected 1 TX output segment, got {segsA.Count}");
            Assert(segsA[0].Label == "RF 发射输出段", $"Expected 'RF 发射输出段', got '{segsA[0].Label}'");

            // Case B: TX [IF Amp -> Mixer] (single segment before mixer) => "IF 中频输入段"
            var txBeforeMix = new ChainProject
            {
                Config = new SystemConfig { Direction = ChainDirection.Transmit, CenterFreqMhz = 400.0, BandwidthMhz = 20.0 },
                Stages =
                [
                    new Stage { Id = "if1", Name = "IF Amp", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 3.0, Oip3Dbm = 30.0, Op1dbDbm = 18.0 },
                    new Stage { Id = "m1", Name = "UpMix", Kind = StageKind.Mixer, GainDb = -8.0, NfDb = 8.0, Mixer = new MixerSpec { Mode = MixerMode.UpConvert, LoFreqMhz = 9600.0, TargetIfMhz = 10000.0 } }
                ]
            };
            var evB = CascadeEngine.EvaluateChain(txBeforeMix);
            var segsB = SParamEngine.DetectSegments(txBeforeMix, evB);
            Assert(segsB.Count == 1, $"Expected 1 TX input segment, got {segsB.Count}");
            Assert(segsB[0].Label == "IF 中频输入段", $"Expected 'IF 中频输入段', got '{segsB[0].Label}'");

            // Case C: TX dual-mixer with no post-mixer stage [IF1 -> M1 -> IF2 -> M2] => "IF1 中频段", "IF2 中频段"
            var txTwoIf = new ChainProject
            {
                Config = new SystemConfig { Direction = ChainDirection.Transmit, CenterFreqMhz = 400.0, BandwidthMhz = 20.0 },
                Stages =
                [
                    new Stage { Id = "if1", Name = "IF1", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 3.0 },
                    new Stage { Id = "m1", Name = "M1", Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.0, Mixer = new MixerSpec { Mode = MixerMode.UpConvert, LoFreqMhz = 1600.0, TargetIfMhz = 2000.0 } },
                    new Stage { Id = "if2", Name = "IF2", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 3.0 },
                    new Stage { Id = "m2", Name = "M2", Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.0, Mixer = new MixerSpec { Mode = MixerMode.UpConvert, LoFreqMhz = 8000.0, TargetIfMhz = 10000.0 } }
                ]
            };
            var evC = CascadeEngine.EvaluateChain(txTwoIf);
            var segsC = SParamEngine.DetectSegments(txTwoIf, evC);
            Assert(segsC.Count == 2 && segsC[0].Label == "IF1 中频段" && segsC[1].Label == "IF2 中频段",
                $"Unexpected TX dual-IF labels: {string.Join(", ", segsC.Select(s => s.Label))}");

            // Case D: Mixer-only chain => DetectSegments empty AND SweepSParameters(segment: null) skips mixers (0 dB ideal thru)
            var mixerOnly = new ChainProject
            {
                Config = new SystemConfig { Direction = ChainDirection.Receive, CenterFreqMhz = 10000.0, BandwidthMhz = 100.0 },
                Stages =
                [
                    new Stage { Id = "m1", Name = "MixOnly", Kind = StageKind.Mixer, GainDb = -9.5, NfDb = 9.5, Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 11000.0, TargetIfMhz = 1000.0 } }
                ]
            };
            var evM = CascadeEngine.EvaluateChain(mixerOnly);
            var segsM = SParamEngine.DetectSegments(mixerOnly, evM);
            Assert(segsM.Count == 0, $"Mixer-only chain must yield 0 segments, got {segsM.Count}");
            var spM = SParamEngine.SweepSParameters(mixerOnly, evM, new Dictionary<string, Touchstone2Port>(), null, 9500.0, 10500.0, 21);
            AssertNear(spM.GainMaxDb, 0.0, 1e-6, "Mixer-only fallback sweep must skip mixer instead of cascading -9.5 dB");
            AssertNear(spM.GainMinDb, 0.0, 1e-6, "Mixer-only fallback sweep min gain");
        });

        RunTest("c5_freq_parser_allow_zero_dc_and_fspl_sub_micron_consistency", () =>
        {
            Assert(!FreqRangeParser.TryParseSingleFreqMhz("0", out _, defaultUnitIsGhz: false, allowZero: false),
                "allowZero=false must still reject 0");
            Assert(!FreqRangeParser.TryParseSingleFreqMhz("DC", out _, defaultUnitIsGhz: false, allowZero: false),
                "allowZero=false must reject DC");
            Assert(FreqRangeParser.TryParseSingleFreqMhz("0", out double z1, defaultUnitIsGhz: false, allowZero: true) && z1 == 0.0,
                "allowZero=true must accept 0");
            Assert(FreqRangeParser.TryParseSingleFreqMhz("0 MHz", out double z2, defaultUnitIsGhz: false, allowZero: true) && z2 == 0.0,
                "allowZero=true must accept '0 MHz'");
            Assert(FreqRangeParser.TryParseSingleFreqMhz("DC", out double z3, defaultUnitIsGhz: false, allowZero: true) && z3 == 0.0,
                "allowZero=true must accept 'DC'");
            Assert(!FreqRangeParser.TryParseSingleFreqMhz("-0.1", out _, defaultUnitIsGhz: false, allowZero: true),
                "allowZero=true must still reject negative frequencies");

            // FSPL round-trip consistency at short distances (d < 1e-6 km = 1 mm)
            double d1 = CascadeEngine.FsplToDistanceKm(-20.0, 10.0);
            Assert(d1 < 1e-6 && d1 > 1e-12, $"Expected sub-mm distance, got {d1}");
            AssertNear(CascadeEngine.FsplDb(10.0, d1), -20.0, 1e-9, "FSPL round-trip at -20 dB / 10 GHz");

            double d2 = CascadeEngine.FsplToDistanceKm(10.0, 100.0);
            Assert(d2 < 1e-6 && d2 > 1e-12, $"Expected sub-mm distance at 100 GHz / 10 dB, got {d2}");
            AssertNear(CascadeEngine.FsplDb(100.0, d2), 10.0, 1e-9, "FSPL round-trip at 10 dB / 100 GHz");
        });

        RunTest("c5_custom_diagram_sync_updates_symbol_on_kind_and_filter_type_change", () =>
        {
            var proj = new ChainProject
            {
                Config = new SystemConfig { CenterFreqMhz = 1000.0, BandwidthMhz = 20.0 },
                Stages =
                [
                    new Stage { Id = "s1", Name = "Filter1", PartNumber = "LPF-1G", Kind = StageKind.Filter, FilterType = FilterType.LowPass, GainDb = -1.5, NfDb = 1.5 }
                ]
            };
            var ev1 = CascadeEngine.EvaluateChain(proj);
            var doc = CustomDiagramEngine.ImportFromChain(proj, ev1);
            var node = doc.Nodes.First(n => n.StageId == "s1");
            Assert(node.Symbol == DiagramSymbolKind.Lpf, $"Expected initial Lpf symbol, got {node.Symbol}");

            // Change FilterType to HighPass -> SyncLinkedNodesFromChain must update Symbol to Hpf
            proj.Stages[0].FilterType = FilterType.HighPass;
            proj.Stages[0].Name = "HPF-1G";
            var ev2 = CascadeEngine.EvaluateChain(proj);
            int updated = CustomDiagramEngine.SyncLinkedNodesFromChain(doc, proj, ev2);
            Assert(updated >= 1 && node.Symbol == DiagramSymbolKind.Hpf, $"Expected Hpf after sync (updated={updated}), got {node.Symbol}");

            // Replace stage kind with Amplifier (PA) keeping Id -> SyncLinkedNodesFromChain must update Symbol to Pa
            proj.Stages[0].Kind = StageKind.Amplifier;
            proj.Stages[0].Name = "输出功放 PA";
            proj.Stages[0].GainDb = 22.0;
            proj.Stages[0].NfDb = 4.5;
            var ev3 = CascadeEngine.EvaluateChain(proj);
            CustomDiagramEngine.SyncLinkedNodesFromChain(doc, proj, ev3);
            Assert(node.Symbol == DiagramSymbolKind.Pa, $"Expected Pa after kind change sync, got {node.Symbol}");
        });

        RunTest("c5_rflib_adversarial_malformed_zip_fuzz_suite", () =>
        {
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c5_rflib_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                string dbPath = Path.Combine(dir, "lib.db");
                var db = new LibraryDatabase(dbPath, dir);
                var seedEntry = new LibraryEntry
                {
                    Id = "seed-lna-1",
                    Vendor = "TestVendor",
                    FreqRange = "2-6 GHz",
                    FreqMinMhz = 2000,
                    FreqMaxMhz = 6000,
                    Stage = new Stage { Id = "seed-lna-1", Name = "Seed LNA", PartNumber = "SLNA-1", Kind = StageKind.Amplifier, GainDb = 18.0, NfDb = 1.4, Oip3Dbm = 32.0, Op1dbDbm = 18.0 }
                };
                db.UpsertEntry(seedEntry);
                int baselineCount = db.LoadAllEntries().Count;

                void ExpectImportFailure(string pkgName, Action<string> writeArchive)
                {
                    string pkgPath = Path.Combine(dir, pkgName);
                    writeArchive(pkgPath);
                    bool threw = false;
                    try { db.ImportRflibPackage(pkgPath); }
                    catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or FormatException or System.Text.Json.JsonException)
                    {
                        threw = true;
                    }
                    Assert(threw, $"Adversarial .rflib '{pkgName}' must be rejected");
                    Assert(db.LoadAllEntries().Count == baselineCount, $"Failed import '{pkgName}' mutated DB row count");
                }

                // 1. Corrupt non-ZIP bytes
                ExpectImportFailure("corrupt.rflib", p => File.WriteAllBytes(p, [0x50, 0x4B, 0x00, 0xFF, 0xDE, 0xAD]));

                // 2. Empty ZIP (missing manifest.json)
                ExpectImportFailure("empty.rflib", p => { using var z = ZipFile.Open(p, ZipArchiveMode.Create); });

                // 3. Invalid JSON manifest
                ExpectImportFailure("badjson.rflib", p =>
                {
                    using var z = ZipFile.Open(p, ZipArchiveMode.Create);
                    using var w = new StreamWriter(z.CreateEntry("manifest.json").Open(), Encoding.UTF8);
                    w.Write("{ not valid json !!!");
                });

                // 4. Path traversal asset in manifest + ZIP
                string escapeSentinel = Path.Combine(dir, "escaped.s2p");
                ExpectImportFailure("traversal.rflib", p =>
                {
                    using var z = ZipFile.Open(p, ZipArchiveMode.Create);
                    using (var w = new StreamWriter(z.CreateEntry("manifest.json").Open(), Encoding.UTF8))
                    {
                        w.Write("""
                        {
                          "FormatVersion": 1,
                          "Components": [
                            {
                              "Id": "evil-1",
                              "Vendor": "X",
                              "Stage": { "Id": "evil-1", "Name": "Evil", "PartNumber": "EV1", "Kind": "Amplifier", "GainDb": 10, "NfDb": 2 },
                              "Assets": [ { "Id": "a1", "Kind": "S2p", "DisplayName": "evil.s2p", "RelativePath": "../../escaped.s2p" } ]
                            }
                          ]
                        }
                        """);
                    }
                    using (var w = new StreamWriter(z.CreateEntry("../../escaped.s2p").Open(), Encoding.UTF8))
                        w.Write("# MHZ S DB R 50\n1000 -10 0 10 0 -20 0 -10 0\n");
                });
                Assert(!File.Exists(escapeSentinel), "Path traversal wrote outside library root!");

                // 5. Valid export + re-import round-trip preserves exact fields
                string validPkg = Path.Combine(dir, "valid.rflib");
                db.ExportRflibPackage(validPkg, db.LoadAllEntries());
                string db2Dir = Path.Combine(dir, "db2");
                Directory.CreateDirectory(db2Dir);
                string db2Path = Path.Combine(db2Dir, "lib2.db");
                var db2 = new LibraryDatabase(db2Path, db2Dir);
                var (added, updated) = db2.ImportRflibPackage(validPkg);
                Assert(added == 1 && updated == 0, $"Expected (1,0) on clean import, got ({added},{updated})");
                var loaded = db2.LoadAllEntries();
                Assert(loaded.Count == 1 && loaded[0].Id == "seed-lna-1" && Math.Abs(loaded[0].Stage.GainDb - 18.0) < 1e-9,
                    "Valid .rflib round-trip lost component parameters");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, true); } catch { }
            }
        });

        RunTest("c5_project_storage_save_load_fuzz_across_50_random_chains", () =>
        {
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c5_projfuzz_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                var rng = new Random(20261217);
                StageKind[] kinds =
                [
                    StageKind.Amplifier, StageKind.Attenuator, StageKind.Filter,
                    StageKind.SwitchFilterBank, StageKind.Coupler, StageKind.Limiter,
                    StageKind.Equalizer, StageKind.Splitter, StageKind.Switch, StageKind.Cable
                ];
                string sampleS2p = "# MHZ S DB R 50\n0.01 -15 0 -3.5 -20 -3.5 -20 -15 0\n40000 -15 0 -3.5 -20 -3.5 -20 -15 0\n";

                for (int trial = 0; trial < 50; trial++)
                {
                    double centerMhz = Math.Pow(10.0, -2.0 + rng.NextDouble() * 6.5); // 0.01 MHz .. 31.6 GHz
                    double bwMhz = Math.Max(centerMhz * (0.0005 + rng.NextDouble() * 0.05), 1e-5);
                    var proj = new ChainProject
                    {
                        Config = new SystemConfig
                        {
                            Name = $"Fuzz_{trial}",
                            Direction = (trial % 3 == 0) ? ChainDirection.Transmit : ChainDirection.Receive,
                            CenterFreqMhz = Math.Round(centerMhz, 6),
                            BandwidthMhz = Math.Round(bwMhz, 6),
                            InputPowerDbm = -90.0 + rng.NextDouble() * 80.0,
                            TemperatureK = 240.0 + rng.NextDouble() * 120.0,
                            EnableCompressionPropagation = (trial % 2 == 0),
                            FollowS2pInCascade = (trial % 4 == 0)
                        },
                        States =
                        [
                            new OperatingState { Name = "标称态" },
                            new OperatingState { Name = "大信号态", InputPowerDbm = -20.0 }
                        ],
                        ActiveState = trial % 2
                    };

                    int stageCount = 2 + rng.Next(8);
                    for (int k = 0; k < stageCount; k++)
                    {
                        var kind = kinds[rng.Next(kinds.Length)];
                        var st = Stage.DefaultForKind(kind, $"st_{trial}_{k}");
                        if (kind == StageKind.Amplifier)
                        {
                            st.GainDb = Math.Round(5.0 + rng.NextDouble() * 20.0, 2);
                            st.NfDb = Math.Round(0.8 + rng.NextDouble() * 5.0, 2);
                            st.Oip3Dbm = Math.Round(20.0 + rng.NextDouble() * 25.0, 2);
                            st.Op1dbDbm = Math.Round(st.Oip3Dbm.Value - 10.0, 2);
                        }
                        else if (kind == StageKind.Filter)
                        {
                            st.FilterType = (FilterType)(rng.Next(4));
                            st.FilterPassbandStartMhz = Math.Max(proj.Config.CenterFreqMhz * 0.8, 0.0);
                            st.FilterPassbandStopMhz = proj.Config.CenterFreqMhz * 1.2 + 0.01;
                            st.FilterApplyOutOfBandRejection = (rng.Next(2) == 0);
                        }
                        else if (kind == StageKind.Coupler)
                        {
                            st.CouplerCouplingDb = 10.0;
                            st.CouplerIsCoupledPort = (rng.Next(2) == 0);
                            st.GainDb = st.ClampCouplerGainDb(st.GainDb);
                            st.NfDb = Math.Max(-st.GainDb, 0.0);
                        }
                        if (k == 0 && kind == StageKind.Attenuator && trial % 4 == 0)
                            st.S2pEmbeddedText = sampleS2p;

                        proj.Stages.Add(st);
                        if (rng.Next(4) == 0)
                            proj.States[1].StageBypassOverrides[st.Id] = true;
                        if (kind == StageKind.Attenuator && rng.Next(3) == 0)
                            proj.States[1].StageGainDeltas[st.Id] = -Math.Round(rng.NextDouble() * 10.0, 2);
                    }

                    var (mapBefore, _, _) = ProjectStorage.ResolveProjectS2pMap(proj, dir);
                    var evBefore = CascadeEngine.EvaluateChain(proj, mapBefore);
                    Assert(double.IsFinite(evBefore.Summary.TotalGainDb) && double.IsFinite(evBefore.Summary.TotalNfDb)
                        && double.IsFinite(evBefore.Summary.FinalFreqMhz),
                        $"Trial {trial}: non-finite pre-save metrics");

                    string file = Path.Combine(dir, $"fuzz_{trial}.rfp.json");
                    ProjectStorage.SaveProject(file, proj);
                    var reloaded = ProjectStorage.LoadProject(file);
                    var (mapAfter, _, _) = ProjectStorage.ResolveProjectS2pMap(reloaded, dir);
                    var evAfter = CascadeEngine.EvaluateChain(reloaded, mapAfter);

                    AssertNear(evAfter.Summary.TotalGainDb, evBefore.Summary.TotalGainDb, 1e-4, $"Trial {trial} Gain round-trip");
                    AssertNear(evAfter.Summary.TotalNfDb, evBefore.Summary.TotalNfDb, 1e-4, $"Trial {trial} NF round-trip");
                    AssertNear(evAfter.Summary.FinalFreqMhz, evBefore.Summary.FinalFreqMhz, 1e-6, $"Trial {trial} FinalFreq round-trip");
                    if (evBefore.Summary.TotalIip3Dbm.HasValue)
                        AssertNear(evAfter.Summary.TotalIip3Dbm!.Value, evBefore.Summary.TotalIip3Dbm.Value, 1e-4, $"Trial {trial} IIP3 round-trip");
                    if (evBefore.Summary.TotalOp1dbDbm.HasValue)
                        AssertNear(evAfter.Summary.TotalOp1dbDbm!.Value, evBefore.Summary.TotalOp1dbDbm.Value, 1e-4, $"Trial {trial} OP1dB round-trip");
                }
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });
    }
}
