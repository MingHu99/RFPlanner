using System.Globalization;
using System.Text;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class Batch18To21Cycle3Tests
{
    public static void RunAll()
    {
        RunTest("b18_sqlite_atomic_tombstones_legacy_once_and_orphan_asset_gc", () =>
        {
            string root = Path.Combine(AppContext.BaseDirectory, $"_tmp_b18_{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                // 1. P1-06: Concurrent deletions of distinct built-in entries across separate handles must never lose tombstones
                string dbPath = Path.Combine(root, "lib_concurrent.db");
                var seedLib = ComponentLibrary.OpenDatabase(dbPath, root, migrateLegacyJson: false, seedBuiltins: true);
                var builtinIds = seedLib.Entries.Take(10).Select(e => e.Id).ToList();
                Assert(builtinIds.Count == 10, "Need at least 10 built-in entries");

                var t1 = Task.Run(() =>
                {
                    var dbA = new LibraryDatabase(dbPath, root);
                    for (int i = 0; i < 10; i += 2)
                        dbA.DeleteEntry(builtinIds[i], recordBuiltinTombstone: true);
                });
                var t2 = Task.Run(() =>
                {
                    var dbB = new LibraryDatabase(dbPath, root);
                    for (int i = 1; i < 10; i += 2)
                        dbB.DeleteEntry(builtinIds[i], recordBuiltinTombstone: true);
                });
                Task.WaitAll(t1, t2);

                var reopened = ComponentLibrary.OpenDatabase(dbPath, root, migrateLegacyJson: false, seedBuiltins: true);
                var aliveIds = new HashSet<string>(reopened.Entries.Select(e => e.Id), StringComparer.Ordinal);
                foreach (var id in builtinIds)
                    Assert(!aliveIds.Contains(id), $"Concurrent built-in deletion tombstone lost for '{id}'");

                // Re-upserting a deleted built-in must atomically clear its tombstone
                var resurrected = ComponentLibrary.BuiltinBroadbandCatalog().Entries.First(e => e.Id == builtinIds[0]);
                reopened.UpsertEntry(resurrected);
                var reopened2 = ComponentLibrary.OpenDatabase(dbPath, root, migrateLegacyJson: false, seedBuiltins: true);
                Assert(reopened2.Entries.Any(e => e.Id == builtinIds[0]), "Upserting deleted built-in must clear tombstone and persist");

                // 2. P1-07: Emptying library must NEVER re-import legacy components.json on next launch
                string migDir = Path.Combine(root, "legacy_once");
                Directory.CreateDirectory(migDir);
                var legacyPayload = new ComponentLibrary
                {
                    Entries = new List<LibraryEntry>
                    {
                        new()
                        {
                            Id = "legacy-ghost-1",
                            PackName = "旧库",
                            Stage = Stage.DefaultForKind(StageKind.Amplifier, "legacy-ghost-1")
                        }
                    }
                };
                File.WriteAllText(
                    Path.Combine(migDir, "components.json"),
                    System.Text.Json.JsonSerializer.Serialize(legacyPayload, ProjectStorage.JsonOptions),
                    Encoding.UTF8);

                string migDb = Path.Combine(migDir, "rfplanner_library.db");
                var lib1 = ComponentLibrary.OpenDatabase(migDb, migDir, migrateLegacyJson: true, seedBuiltins: true);
                Assert(lib1.Entries.Any(e => e.Id == "legacy-ghost-1"), "First launch should migrate legacy components.json");

                foreach (var id in lib1.Entries.Select(e => e.Id).ToList())
                    lib1.RemoveById(id);
                Assert(lib1.Entries.Count == 0, "All entries should be deleted");

                var lib2 = ComponentLibrary.OpenDatabase(migDb, migDir, migrateLegacyJson: true, seedBuiltins: true);
                Assert(lib2.Entries.Count == 0, $"Emptied library must stay empty on reopen, got {lib2.Entries.Count} entries");

                // 3. P1-08: Atomic orphan asset GC removes unreferenced asset & leaves zero .gc files while preserving shared assets
                string gcDir = Path.Combine(root, "asset_gc");
                Directory.CreateDirectory(gcDir);
                string gcDbPath = Path.Combine(gcDir, "gc.db");
                var gcDb = new LibraryDatabase(gcDbPath, gcDir);

                string srcS2pA = Path.Combine(root, "unique_a.s2p");
                string srcS2pShared = Path.Combine(root, "shared_b.s2p");
                string srcS2pRace = Path.Combine(root, "race_c.s2p");
                const string sampleS2p = "# MHZ S MA R 50\n1000 0.1 0 0.9 0 0.9 0 0.1 0\n";
                File.WriteAllText(srcS2pA, sampleS2p, Encoding.UTF8);
                File.WriteAllText(srcS2pShared, sampleS2p, Encoding.UTF8);
                File.WriteAllText(srcS2pRace, sampleS2p, Encoding.UTF8);

                var entryA = new LibraryEntry { Id = "gc-a", Stage = Stage.DefaultForKind(StageKind.Amplifier, "gc-a") };
                var entryB = new LibraryEntry { Id = "gc-b", Stage = Stage.DefaultForKind(StageKind.Amplifier, "gc-b") };
                gcDb.UpsertEntry(entryA);
                gcDb.UpsertEntry(entryB);

                var assetUnique = gcDb.AttachAssetFile(entryA.Id, LibraryAssetKind.S2p, srcS2pA, "Unique", makeDefault: true);
                var assetShared1 = gcDb.AttachAssetFile(entryA.Id, LibraryAssetKind.S2p, srcS2pShared, "Shared1", makeDefault: false);
                var assetOwnB = gcDb.AttachAssetFile(entryB.Id, LibraryAssetKind.S2p, srcS2pShared, "OwnB", makeDefault: true);

                // Add a second asset row (different kind) on entryA referencing the same managed path to verify reference-counted GC
                var reloadedA = gcDb.GetById(entryA.Id)!;
                reloadedA.Assets.Add(new LibraryAsset
                {
                    Id = "shared-ref-a2",
                    ComponentId = entryA.Id,
                    Kind = LibraryAssetKind.MatchingFile,
                    Label = "Shared2",
                    RelativePath = assetShared1.RelativePath,
                    IsDefault = false
                });
                gcDb.UpsertEntry(reloadedA, replaceAssets: true);

                string uniqueAbs = Path.Combine(gcDir, assetUnique.RelativePath);
                string sharedAbs = Path.Combine(gcDir, assetShared1.RelativePath);
                string ownBAbs = Path.Combine(gcDir, assetOwnB.RelativePath);
                Assert(File.Exists(uniqueAbs) && File.Exists(sharedAbs) && File.Exists(ownBAbs), "Imported vault files must exist");

                // Removing first reference to sharedAbs must preserve file while second reference remains
                gcDb.RemoveAsset(assetShared1.Id);
                Assert(File.Exists(sharedAbs), "File with remaining reference on same component must survive GC");

                // Concurrent attach+remove on entryA while entryB concurrently attaches same filename must never corrupt entryB's files
                // Use a dedicated filename (srcS2pRace) so raceT1's RemoveAsset does not release assetUnique's path for entryB to claim.
                var raceT1 = Task.Run(() =>
                {
                    var db1 = new LibraryDatabase(gcDbPath, gcDir);
                    for (int i = 0; i < 6; i++)
                    {
                        var a = db1.AttachAssetFile(entryA.Id, LibraryAssetKind.S2p, srcS2pRace, $"R{i}", makeDefault: false);
                        db1.RemoveAsset(a.Id);
                    }
                });
                var raceT2 = Task.Run(() =>
                {
                    var db2 = new LibraryDatabase(gcDbPath, gcDir);
                    for (int i = 0; i < 6; i++)
                    {
                        var b = db2.AttachAssetFile(entryB.Id, LibraryAssetKind.S2p, srcS2pRace, $"B{i}", makeDefault: false);
                        string absB = Path.Combine(gcDir, b.RelativePath);
                        Assert(File.Exists(absB), $"Concurrent GC deleted entryB's newly attached file {b.RelativePath}");
                    }
                });
                Task.WaitAll(raceT1, raceT2);

                // Deleting entryA removes both uniqueAbs and sharedAbs while preserving entryB's vault files
                gcDb.DeleteEntry(entryA.Id);
                Assert(!File.Exists(uniqueAbs), "Unreferenced asset must be garbage-collected on delete");
                Assert(!File.Exists(sharedAbs), "Now-unreferenced asset must be garbage-collected when last owner is deleted");
                Assert(File.Exists(ownBAbs), "Separate component's asset file must survive GC");
                foreach (var bAsset in gcDb.GetById(entryB.Id)!.Assets)
                    Assert(File.Exists(Path.Combine(gcDir, bAsset.RelativePath)), $"entryB asset missing on disk: {bAsset.RelativePath}");
                Assert(Directory.GetFiles(gcDir, "*.gc", SearchOption.AllDirectories).Length == 0, "No leftover .gc quarantine files");
            }
            finally
            {
                try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
            }
        });

        RunTest("b19_narrowband_sparam_spur_phase_noise_and_touchstone2_validation", () =>
        {
            // 1. P1-01: 1 kHz narrowband chain must NOT widen S-param compliance sweep 10x into out-of-band reflection
            const string nbS2p = """
                # MHZ S MA R 50
                99.990  0.75 0  0.50 0  0.50 0  0.75 0
                99.995  0.75 0  0.50 0  0.50 0  0.75 0
                99.998  0.04 0  0.95 0  0.95 0  0.04 0
                100.000 0.04 0  0.95 0  0.95 0  0.04 0
                100.002 0.04 0  0.95 0  0.95 0  0.04 0
                100.005 0.75 0  0.50 0  0.50 0  0.75 0
                100.010 0.75 0  0.50 0  0.50 0  0.75 0
                """;
            var ts = Touchstone2Port.Parse("nb.s2p", nbS2p);
            var pNb = Presets.BlankChain();
            pNb.Config.CenterFreqMhz = 100.0;
            pNb.Config.BandwidthMhz = 0.001; // 1 kHz
            pNb.Stages = new List<Stage>
            {
                new() { Id = "nb1", Group = "IF", Name = "窄带滤波", PartNumber = "XTAL-100M", Kind = StageKind.Filter, GainDb = -0.5, NfDb = 0.5, VswrIn = 1.1, VswrOut = 1.1 }
            };
            var s2pMap = new Dictionary<string, Touchstone2Port> { ["nb1"] = ts };
            var evNb = CascadeEngine.EvaluateChain(pNb, s2pMap);
            var seg = SParamEngine.DetectSegments(pNb, evNb)[0];
            var sweepNb = SParamEngine.SweepSParameters(pNb, evNb, s2pMap, seg, 99.9995, 100.0005, 11);
            AssertNear(sweepNb.Points[^1].FreqMhz - sweepNb.Points[0].FreqMhz, 0.001, 1e-6, "Narrowband 1 kHz sweep span must not inflate 10x");
            double maxSweepVswr = Math.Max(sweepNb.MaxVswrIn, sweepNb.MaxVswrOut);
            Assert(maxSweepVswr < 1.2, $"In-band narrowband VSWR should be < 1.2, got {maxSweepVswr:F3}");

            var (allSegs, worstVswr) = SParamEngine.EvaluateAllSegments(pNb, evNb, s2pMap);
            Assert(allSegs.Count == 1 && worstVswr.HasValue && worstVswr.Value < 1.2,
                $"EvaluateAllSegments narrowband VSWR should be < 1.2, got {worstVswr}");

            // 2. P1-02: 1 kHz narrowband downconverter must NOT treat 3 kHz-away LO leakage as in-band spur
            var pSpur = Presets.BlankChain();
            pSpur.Config.CenterFreqMhz = 200.003;
            pSpur.Config.BandwidthMhz = 0.001; // 1 kHz -> IF passband [100.0025, 100.0035] MHz
            pSpur.Stages = new List<Stage>
            {
                new()
                {
                    Id = "mxnb", Group = "变频", Name = "窄带混频", PartNumber = "MX-NB", Kind = StageKind.Mixer,
                    GainDb = -7.0, NfDb = 7.5, Oip3Dbm = 20.0, Op1dbDbm = 10.0,
                    Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 100.0, AutoTrackLo = false, TargetIfMhz = 100.003 }
                }
            };
            var evSpur = CascadeEngine.EvaluateChain(pSpur);
            var scfg = SpurAnalysisConfig.FromChainMixer(pSpur, evSpur, 0)!;
            AssertNear(scfg.IfBwMhz, 0.001, 1e-6, "FromChainMixer must preserve 1 kHz BW without 0.01 MHz inflation");
            var sres = SpurEngine.AnalyzeSpurs(scfg);
            Assert(!sres.InBandSpurs.Any(s => s.M == 0 && Math.Abs(s.N) == 1),
                "100.000 MHz LO leakage is 3 kHz outside 100.003 MHz ± 0.5 kHz IF passband and must NOT be flagged in-band");

            // 3. P2-01: Phase noise narrow integration window [1.000 MHz, 1.001 MHz] must NOT widen to 1.01 MHz (+10 dB error)
            var pnCfg = new PhaseNoiseConfig
            {
                CarrierFreqMhz = 1000.0,
                MultiplierN = 1.0,
                IntStartHz = 1_000_000.0,
                IntStopHz = 1_001_000.0,
                BlockerPowerDbm = -40.0,
                BlockerOffsetKhz = 100.0,
                BlockerRejectionDb = 0.0,
                SignalBwMhz = 0.001,
                ThermalMdsDbm = -140.0,
                Profile = new List<PhaseNoisePoint> { new(1_000.0, -120.0), new(10_000_000.0, -120.0) }
            };
            var pnRes = PhaseNoiseEngine.Evaluate(pnCfg);
            double expectedDsbDbc = -120.0 + 10.0 * Math.Log10(1000.0) + 10.0 * Math.Log10(2.0); // -86.9897 dBc
            AssertNear(pnRes.IntegratedDbc, expectedDsbDbc, 0.02, "Narrow 1.000-1.001 MHz phase noise integral");

            // 4. P2-02: Touchstone 2.0 header count enforcement & truncated noise block rejection
            static void AssertTouchstoneThrows(string label, string text)
            {
                bool threw = false;
                try { _ = Touchstone2Port.Parse($"{label}.s2p", text); }
                catch (FormatException) { threw = true; }
                Assert(threw, $"Expected FormatException for malformed Touchstone 2.0 '{label}'");
            }

            AssertTouchstoneThrows("mismatch_num_freq", """
                [Version] 2.0
                # MHZ S MA R 50
                [Number of Ports] 2
                [Number of Frequencies] 3
                [Network Data]
                1000 0.1 0 0.9 0 0.9 0 0.1 0
                2000 0.1 0 0.9 0 0.9 0 0.1 0
                [End]
                """);

            AssertTouchstoneThrows("mismatch_num_noise_freq", """
                [Version] 2.0
                # MHZ S MA R 50
                [Number of Ports] 2
                [Number of Frequencies] 1
                [Number of Noise Frequencies] 2
                [Network Data]
                1000 0.1 0 0.9 0 0.9 0 0.1 0
                [Noise Data]
                1000 1.2 0.2 30 0.1
                [End]
                """);

            AssertTouchstoneThrows("truncated_noise_tokens", """
                [Version] 2.0
                # MHZ S MA R 50
                [Number of Ports] 2
                [Network Data]
                1000 0.1 0 0.9 0 0.9 0 0.1 0
                [Noise Data]
                1000 1.2 0.2
                [End]
                """);

            // Valid Touchstone 2.0 with next-line count arguments must still parse cleanly
            var validV2 = Touchstone2Port.Parse("valid_v2.s2p", """
                [Version] 2.0
                # MHZ S MA R 50
                [Number of Ports] 2
                [Number of Frequencies]
                2
                [Number of Noise Frequencies]
                1
                [Network Data]
                1000 0.1 0 0.9 0 0.9 0 0.1 0
                2000 0.1 0 0.9 0 0.9 0 0.1 0
                [Noise Data]
                1000 1.2 0.2 30 0.1
                [End]
                """);
            Assert(validV2.Points.Count == 2, "Valid Touchstone 2.0 with next-line counts must parse cleanly");
        });

        RunTest("b20_compression_parity_dual_sfb_gd_all_disabled_delta_and_csv_precision", () =>
        {
            // 1. P1-03: EnableCompressionPropagation = true must match SweepInputPower vs EvaluateChain to 0.000 dB
            var pComp = Presets.BlankChain();
            pComp.Config.EnableCompressionPropagation = true;
            pComp.Config.EnableLimiterClamping = true;
            pComp.Stages = new List<Stage>
            {
                new() { Id = "a1", Group = "RF", Name = "A1", PartNumber = "A1", Kind = StageKind.Amplifier, GainDb = 0.0, NfDb = 3.0, Oip3Dbm = 10.0, Op1dbDbm = 0.0 },
                new() { Id = "a2", Group = "RF", Name = "A2", PartNumber = "A2", Kind = StageKind.Amplifier, GainDb = 0.0, NfDb = 3.0, Oip3Dbm = 10.0, Op1dbDbm = 0.0 }
            };
            var sw = CascadeEngine.SweepInputPower(pComp, -10.0, 10.0, 11);
            foreach (var pt in sw)
            {
                pComp.Config.InputPowerDbm = pt.PinDbm;
                var ev = CascadeEngine.EvaluateChain(pComp);
                AssertNear(pt.PoutCompressedDbm, ev.Summary.OutputPowerDbm, 1e-9,
                    $"EnableCompressionPropagation Pin={pt.PinDbm:F1} PinSweep vs EvaluateChain");
            }

            // Also verify mixed Limiter + 2 Amps with EnableCompressionPropagation = true
            var pMix = Presets.BlankChain();
            pMix.Config.EnableCompressionPropagation = true;
            pMix.Config.EnableLimiterClamping = true;
            pMix.Stages = new List<Stage>
            {
                new() { Id = "l1", Group = "FE", Name = "LIM", PartNumber = "LIM", Kind = StageKind.Limiter, GainDb = -1.0, NfDb = 1.0, Op1dbDbm = 10.0, Oip3Dbm = 25.0 },
                new() { Id = "g1", Group = "FE", Name = "LNA", PartNumber = "LNA", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 2.0, Op1dbDbm = 18.0, Oip3Dbm = 28.0 },
                new() { Id = "g2", Group = "FE", Name = "DRV", PartNumber = "DRV", Kind = StageKind.Amplifier, GainDb = 12.0, NfDb = 4.0, Op1dbDbm = 20.0, Oip3Dbm = 32.0 }
            };
            var swMix = CascadeEngine.SweepInputPower(pMix, -20.0, 20.0, 9);
            foreach (var pt in swMix)
            {
                pMix.Config.InputPowerDbm = pt.PinDbm;
                var ev = CascadeEngine.EvaluateChain(pMix);
                AssertNear(pt.PoutCompressedDbm, ev.Summary.OutputPowerDbm, 1e-9,
                    $"Mixed Limiter+Amps Pin={pt.PinDbm:F1} PinSweep vs EvaluateChain");
            }

            // 2. P2-03: Dual auto-selecting SFBs touching at 1000 MHz must produce zero artificial GD boundary spike
            static FilterBankSpec MakeTouchingSfb() => new()
            {
                AutoSelectByFreq = true,
                ApplyOutOfBandRejection = true,
                IsolationDb = 60.0,
                Channels = new List<FilterBankChannel>
                {
                    new() { Id = "c1", Name = "Low", Enabled = true, FilterType = FilterType.BandPass, FreqStartMhz = 500, FreqStopMhz = 1000, InsertionLossDb = 2.0, RejectionDb = 50, FilterOrder = 5 },
                    new() { Id = "c2", Name = "High", Enabled = true, FilterType = FilterType.BandPass, FreqStartMhz = 1000, FreqStopMhz = 1500, InsertionLossDb = 2.5, RejectionDb = 50, FilterOrder = 5 }
                }
            };
            var pSfb = Presets.BlankChain();
            pSfb.Config.CenterFreqMhz = 1000.0;
            pSfb.Config.BandwidthMhz = 20.0;
            pSfb.Stages = new List<Stage>
            {
                new() { Id = "sfb1", Group = "FE", Name = "SFB1", PartNumber = "SFB-A", Kind = StageKind.SwitchFilterBank, GainDb = -2.0, NfDb = 2.0, FilterBank = MakeTouchingSfb() },
                new() { Id = "sfb2", Group = "FE", Name = "SFB2", PartNumber = "SFB-B", Kind = StageKind.SwitchFilterBank, GainDb = -2.0, NfDb = 2.0, FilterBank = MakeTouchingSfb() }
            };
            var evSfb = CascadeEngine.EvaluateChain(pSfb);
            var segSfb = SParamEngine.DetectSegments(pSfb, evSfb)[0];
            var swSfb = SParamEngine.SweepSParameters(pSfb, evSfb, new Dictionary<string, Touchstone2Port>(), segSfb, 990.0, 1010.0, 41);
            Assert(double.IsFinite(swSfb.GroupDelayRippleNs) && swSfb.GroupDelayRippleNs < 50.0,
                $"Dual touching SFB boundary must not produce artificial GD spike, got {swSfb.GroupDelayRippleNs:F2} ns");

            // 3. P2-04: All-disabled SFB with state gain delta matches between CascadeEngine and SParamEngine
            var pDis = Presets.BlankChain();
            pDis.Config.CenterFreqMhz = 1000.0;
            pDis.Config.BandwidthMhz = 20.0;
            var disSpec = MakeTouchingSfb();
            foreach (var ch in disSpec.Channels) ch.Enabled = false;
            pDis.Stages = new List<Stage>
            {
                new() { Id = "sfbdis", Group = "FE", Name = "SFB-OFF", PartNumber = "SFB-OFF", Kind = StageKind.SwitchFilterBank, GainDb = -2.0, NfDb = 2.0, FilterBank = disSpec }
            };
            pDis.States[0].StageGainDeltas["sfbdis"] = -6.0;
            var evDis = CascadeEngine.EvaluateChain(pDis);
            AssertNear(evDis.Stages[0].StageGainDb, -66.0, 1e-6, "All-disabled SFB CascadeEngine gain with -6 dB state delta");
            var segDis = SParamEngine.DetectSegments(pDis, evDis)[0];
            var swDis = SParamEngine.SweepSParameters(pDis, evDis, new Dictionary<string, Touchstone2Port>(), segDis, 990.0, 1010.0, 5);
            AssertNear(swDis.Points[2].S21Db, -66.0, 0.05, "All-disabled SFB SParamEngine S21 with -6 dB state delta");

            // 4. P2-06 + P1-04 CSV: Narrowband frequency/BW lossless formatting & data completeness markers
            string csvPath = Path.Combine(AppContext.BaseDirectory, $"_tmp_b20_nb_{Guid.NewGuid():N}.csv");
            try
            {
                var pCsv = Presets.BlankChain();
                pCsv.Config.CenterFreqMhz = 100.00125;
                pCsv.Config.BandwidthMhz = 0.001;
                pCsv.Stages = new List<Stage>
                {
                    new() { Id = "amp-miss", Group = "RF", Name = "缺OP1dB放大", PartNumber = "AMP-X", Kind = StageKind.Amplifier, GainDb = 12.0, NfDb = 2.0, Oip3Dbm = 25.0, Op1dbDbm = null }
                };
                var evCsv = CascadeEngine.EvaluateChain(pCsv);
                ProjectStorage.ExportCascadeCsv(csvPath, pCsv, evCsv);
                string csv = File.ReadAllText(csvPath, Encoding.UTF8);
                Assert(csv.Contains("100.00125", StringComparison.Ordinal), "CSV must preserve narrowband center frequency 100.00125 MHz");
                Assert(csv.Contains(",0.001,", StringComparison.Ordinal), "CSV must preserve narrowband bandwidth 0.001 MHz");
                Assert(csv.Contains("OP1dB数据,不完整", StringComparison.Ordinal), "CSV must indicate incomplete OP1dB data");
                Assert(csv.Contains("OIP3数据,完整", StringComparison.Ordinal), "CSV must indicate complete OIP3 data");
            }
            finally
            {
                try { if (File.Exists(csvPath)) File.Delete(csvPath); } catch { }
            }
        });
    }
}
