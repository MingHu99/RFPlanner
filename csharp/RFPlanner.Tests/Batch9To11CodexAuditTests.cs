using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.Tests;

internal static class Batch9To11CodexAuditTests
{
    public static void RunAll()
    {
        TestHarness.RunTest("b9_incomplete_oip3_blocks_spec_and_montecarlo_false_pass", TestIncompleteOip3BlocksFalsePass);
        TestHarness.RunTest("b9_whatif_narrowband_exact_forbidden_interval_no_lo_leakage_center", TestWhatIfExactForbiddenIntervals);
        TestHarness.RunTest("b9_preselector_multiband_gap_worst_case_and_coupler_state_clamp", TestPreselectorGapAndCouplerStateClamp);
        TestHarness.RunTest("b9_duplicate_state_names_resolved_by_id_and_strict_spur_floor", TestDuplicateStateNamesAndStrictSpurFloor);
        TestHarness.RunTest("b10_library_canonical_path_overlay_rollback_missing_stage_id_collision_and_csv_mask", TestLibraryIntegritySuite);
        TestHarness.RunTest("b11_passive_s2p_schur_parity_bsf_shallow_narrow_pn_mixed_freqplan_dedup_bom_precision", TestModelsAndExportPrecisionSuite);
    }

    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_b9_{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryCleanupDir(string dir)
    {
        try
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch { }
    }

    private static void TestIncompleteOip3BlocksFalsePass()
    {
        var proj = new ChainProject
        {
            Config = new SystemConfig
            {
                CenterFreqMhz = 2000.0,
                BandwidthMhz = 10.0,
                InputPowerDbm = -50.0,
                TargetMinIip3Dbm = 10.0,
                TargetMinSfdrDb = 60.0
            },
            Stages = new List<Stage>
            {
                new() { Id = "a1", Name = "AmpA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 2.0, Oip3Dbm = 40.0 },
                new() { Id = "a2", Name = "AmpB", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 4.0, Oip3Dbm = null }
            }
        };

        var eval = CascadeEngine.EvaluateChain(proj);
        TestHarness.Assert(eval.Summary.HasIncompleteOip3Data && eval.Summary.MissingOip3StageIds.Contains("a2"),
            "ChainSummary must flag incomplete OIP3 data when active AmpB lacks OIP3");

        var checks = CascadeEngine.EvaluateSpecCompliance(proj, eval);
        var iip3Ck = checks.First(c => c.Name == "系统 IIP3");
        var sfdrCk = checks.First(c => c.Name.Contains("SFDR"));
        TestHarness.Assert(!iip3Ck.Passed && iip3Ck.MarginText == "数据不全",
            $"Incomplete OIP3 chain must NOT pass IIP3 spec (Passed={iip3Ck.Passed}, Margin={iip3Ck.MarginText})");
        TestHarness.Assert(!sfdrCk.Passed && sfdrCk.MarginText == "数据不全",
            $"Incomplete OIP3 chain must NOT pass SFDR spec (Passed={sfdrCk.Passed}, Margin={sfdrCk.MarginText})");

        var mc = MonteCarloEngine.Run(proj, new MonteCarloConfig
        {
            Iterations = 120,
            Seed = 42,
            TargetMinIip3Dbm = 10.0
        });
        TestHarness.AssertNear(mc.Iip3YieldPct, 0.0, 1e-9, "Monte Carlo IIP3 yield must be 0% when an active stage lacks OIP3");
        TestHarness.AssertNear(mc.YieldPct, 0.0, 1e-9, "Monte Carlo total yield must be 0% when IIP3 spec cannot be verified");
    }

    private static void TestWhatIfExactForbiddenIntervals()
    {
        // Edge-case verification: RF=1000 MHz, LowSideDown, IfBw=0.01 MHz, 490..510 MHz, 200 bins, MaxM=1, MaxN=1.
        // LO leakage lands right at fIF = 500 MHz (-4 dBc), falling between bin centers 499.95 & 500.05.
        var cfg = new SpurAnalysisConfig
        {
            RfStartMhz = 1000.0,
            RfStopMhz = 1000.0,
            IfCenterMhz = 495.0,
            IfBwMhz = 0.01,
            LoFreqMhz = 505.0,
            Mode = MixerMode.LowSideDown,
            RfInputDbm = -10.0,
            LoDriveDbm = 13.0,
            MaxM = 1,
            MaxN = 1,
            SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced)
        };

        var exact500 = SpurEngine.EvaluateWhatIfCandidate(cfg, 500.0, thresholdDbc: -65.0);
        TestHarness.Assert(exact500.IsAchievable && !exact500.IsSpurFree && exact500.WorstSpurDbc > -10.0,
            $"Exact evaluation at 500 MHz must expose LO leakage (> -10 dBc), got {exact500.WorstSpurDbc:F1} dBc");

        var res = SpurEngine.RunWhatIfScan(cfg, 490.0, 510.0, thresholdDbc: -65.0, numBins: 200, compareSidebands: false);
        TestHarness.Assert(res.SpurFreeWindows.Count >= 2,
            $"490..510 MHz must split around 500 MHz LO leakage into 2 clean windows, got {res.SpurFreeWindows.Count}");
        foreach (var w in res.SpurFreeWindows)
        {
            TestHarness.Assert(!(w.IfStartMhz <= 500.0 && w.IfStopMhz >= 500.0),
                $"Clean window [{w.IfStartMhz:F4}, {w.IfStopMhz:F4}] must NOT span across 500 MHz LO leakage!");
            var ver = SpurEngine.EvaluateWhatIfCandidate(cfg, w.CenterMhz, thresholdDbc: -65.0);
            TestHarness.Assert(ver.IsAchievable && ver.IsSpurFree,
                $"Recommended clean window center {w.CenterMhz:F4} MHz must be verified spur-free");
        }

        // B-09: 5 MHz scan range (100..105 MHz) must NOT be inflated to 100..110 MHz
        var narrowScan = SpurEngine.RunWhatIfScan(cfg, 100.0, 105.0, thresholdDbc: -65.0, numBins: 30, compareSidebands: false);
        TestHarness.AssertNear(narrowScan.ScanStartMhz, 100.0, 1e-6, "WhatIF scan start preserved");
        TestHarness.AssertNear(narrowScan.ScanStopMhz, 105.0, 1e-6, "WhatIF 5 MHz scan stop must not inflate to 110 MHz");

        // B-10: Exact equality at threshold passes everywhere
        TestHarness.Assert(SpurEngine.IsSpurPassing(-65.0, -65.0), "Exact -65.0 dBc at <= -65.0 dBc threshold must PASS");
        TestHarness.Assert(!SpurEngine.IsSpurPassing(-64.99, -65.0), "-64.99 dBc above -65.0 dBc threshold must FAIL");
    }

    private static void TestPreselectorGapAndCouplerStateClamp()
    {
        // 3-stopband gap edge case (image band 1150..1250 MHz with 3 stopbands leaving 0 dB gap at 1175 MHz)
        var rxProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 1000.0, BandwidthMhz = 100.0, InputPowerDbm = -40.0 },
            Stages = new List<Stage>
            {
                new()
                {
                    Id = "f1", Name = "MultiStopBPF", Kind = StageKind.Filter, GainDb = -1.0, NfDb = 1.0,
                    FilterType = FilterType.BandPass,
                    FilterPassbandStartMhz = 800.0,
                    FilterPassbandStopMhz = 1400.0,
                    FilterRejectionDb = 60.0,
                    FilterStopbandBands =
                    [
                        new FilterStopbandSpec { FreqStartMhz = 1140.0, FreqStopMhz = 1160.0, RejectionDb = 60.0 },
                        new FilterStopbandSpec { FreqStartMhz = 1190.0, FreqStopMhz = 1210.0, RejectionDb = 60.0 },
                        new FilterStopbandSpec { FreqStartMhz = 1240.0, FreqStopMhz = 1260.0, RejectionDb = 60.0 }
                    ]
                },
                new()
                {
                    Id = "m1", Name = "Mix1", Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.5,
                    Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 1100.0, AutoTrackLo = false }
                }
            }
        };
        var rxEval = CascadeEngine.EvaluateChain(rxProj);
        var spurCfg = SpurAnalysisConfig.FromChainMixer(rxProj, rxEval, 1)!;
        TestHarness.Assert(spurCfg.RfFilterRejectionDb < 1.0,
            $"Image band 1150..1250 MHz has unattenuated 0 dB gap at 1175 MHz; expected < 1 dB, got {spurCfg.RfFilterRejectionDb:F2} dB");

        // A-02: Non-nominal state positive gain delta cannot push 20 dB Coupled Coupler above -20 dB
        var cplProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 2000.0, BandwidthMhz = 100.0 },
            Stages = new List<Stage>
            {
                new() { Id = "cpl1", Name = "CPL", Kind = StageKind.Coupler, GainDb = -20.0, NfDb = 20.0, CouplerCouplingDb = 20.0, CouplerIsCoupledPort = true }
            },
            States = new List<OperatingState>
            {
                new() { Id = "st0", Name = "标称态" },
                new() { Id = "st1", Name = "偏移态", StageGainDeltas = new Dictionary<string, double> { ["cpl1"] = +15.0 } }
            },
            ActiveState = 1
        };
        var cplEval = CascadeEngine.EvaluateState(cplProj, 1);
        TestHarness.Assert(cplEval.Stages[0].StageGainDb <= -20.0 + 1e-6,
            $"CascadeEngine must clamp Coupled Coupler after +15 dB state delta to <= -20 dB, got {cplEval.Stages[0].StageGainDb:F2}");
        var cplSweep = SParamEngine.SweepSParameters(cplProj, cplEval, new Dictionary<string, Touchstone2Port>(), null, 1950.0, 2050.0, numPoints: 11);
        TestHarness.Assert(cplSweep.Points[5].S21Db <= -20.0 + 1e-6,
            $"SParamEngine must clamp Coupled Coupler after +15 dB state delta to <= -20 dB, got {cplSweep.Points[5].S21Db:F2}");
    }

    private static void TestDuplicateStateNamesAndStrictSpurFloor()
    {
        // A-05: Two states both named "高增益" must be distinguished by ActiveStateId
        var proj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 2000.0, BandwidthMhz = 100.0 },
            Stages = new List<Stage>
            {
                new() { Id = "att1", Name = "DSA", Kind = StageKind.Attenuator, GainDb = -2.0, NfDb = 2.0 }
            },
            States = new List<OperatingState>
            {
                new() { Id = "dup-a", Name = "高增益", StageGainDeltas = new Dictionary<string, double> { ["att1"] = 0.0 } },
                new() { Id = "dup-b", Name = "高增益", StageGainDeltas = new Dictionary<string, double> { ["att1"] = -10.0 } }
            },
            ActiveState = 0
        };
        var evalB = CascadeEngine.EvaluateState(proj, 1);
        TestHarness.Assert(evalB.Summary.ActiveStateId == "dup-b" && evalB.Summary.ActiveStateIndex == 1,
            "EvaluationSummary must capture ActiveStateId & ActiveStateIndex");
        var sweepB = SParamEngine.SweepSParameters(proj, evalB, new Dictionary<string, Touchstone2Port>(), null, 1950.0, 2050.0, numPoints: 11);
        TestHarness.Assert(sweepB.Points[5].S21Db < -10.0,
            $"SParamEngine must resolve dup-b (-12 dB) despite duplicate state name '高增益' and ActiveState=0; got {sweepB.Points[5].S21Db:F2} dB");

        // B-06: Strict spur threshold (-120 dBc) lowers evaluation floor below -120 dBc
        double floor = SpurEngine.ComputeEvaluationMinDbcFloor(-110.0, -120.0);
        TestHarness.Assert(floor <= -125.0 + 1e-9, $"Strict -120 dBc spec must lower pruning floor to <= -125 dBc, got {floor}");
    }

    private static void TestLibraryIntegritySuite()
    {
        string dir = CreateWorkTempDir("lib_b10");
        try
        {
            string dbPath = Path.Combine(dir, "rfplanner_library.db");
            var lib = ComponentLibrary.OpenDatabase(dbPath, dir, migrateLegacyJson: false, seedBuiltins: false);

            // A-07: Canonical managed asset path collapses duplicate slashes & protects shared file from GC
            TestHarness.Assert(LibraryDatabase.TryNormalizeManagedAssetRelPath("assets//s2p/v/p/x.s2p", out string canon)
                && canon == "assets/s2p/v/p/x.s2p", $"Expected canonical 'assets/s2p/v/p/x.s2p', got '{canon}'");

            var compA = new LibraryEntry { Id = "comp-a", Vendor = "V1", Stage = new Stage { Name = "AmpA", PartNumber = "P-A", Kind = StageKind.Amplifier, GainDb = 20, NfDb = 2, Oip3Dbm = 35, Op1dbDbm = 20, DcVoltageV = 5, DcCurrentMa = 120, UnitCost = 80 } };
            lib.UpsertEntry(compA);
            string s2pSrc = Path.Combine(dir, "shared.s2p");
            File.WriteAllText(s2pSrc, "# GHZ S DB R 50\n1 -15 0 20 0 -30 0 -15 0\n");
            var astA = lib.AttachAssetFile("comp-a", LibraryAssetKind.S2p, s2pSrc);
            string absAsset = lib.ResolveAssetFullPath(astA)!;
            TestHarness.Assert(File.Exists(absAsset), "Attached S2P should exist in vault");

            // Simulate a legacy alias row with double slash owned by comp-b, then delete comp-b -> comp-a's file MUST survive!
            var compB = new LibraryEntry { Id = "comp-b", Vendor = "V2", Stage = new Stage { Name = "AmpB", PartNumber = "P-B", Kind = StageKind.Amplifier, GainDb = 15, NfDb = 2 } };
            lib.UpsertEntry(compB);
            using (var conn = new SqliteConnection($"Data Source={dbPath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO component_assets (id, component_id, kind, label, relative_path, is_default, notes) VALUES ('ast-dup', 'comp-b', 0, 'dup', @p, 1, '');";
                cmd.Parameters.AddWithValue("@p", astA.RelativePath.Replace("assets/", "assets//"));
                cmd.ExecuteNonQuery();
            }
            lib.RemoveById("comp-b");
            TestHarness.Assert(File.Exists(absAsset), "Deleting legacy double-slash alias owner must NOT GC physical file still owned by comp-a");

            // A-12: JSON entry missing "stage" object must be rejected (NOT materialized as default Amplifier!)
            string noStageJson = Path.Combine(dir, "no_stage.json");
            File.WriteAllText(noStageJson, """[{"id":"incomplete-part","vendor":"Example"}]""", Encoding.UTF8);
            var (noStageAdd, noStageUpd) = lib.ImportFromFile(noStageJson);
            TestHarness.Assert(noStageAdd == 0 && noStageUpd == 0 && lib.GetById("incomplete-part") == null,
                "JSON entry missing 'stage' field must be rejected");

            // B-04: Cross-library import with colliding internal ID ("comp-a") for a DIFFERENT (vendor, part, kind) must NOT overwrite comp-a!
            string collideJson = Path.Combine(dir, "collide.json");
            File.WriteAllText(collideJson, """
            [
              {
                "id": "comp-a",
                "vendor": "OtherVendor",
                "stage": { "name": "OtherPart", "part_number": "OTHER-99", "kind": "Amplifier", "gain_db": 12, "nf_db": 3 }
              }
            ]
            """, Encoding.UTF8);
            var (colAdd, colUpd) = lib.ImportFromFile(collideJson);
            TestHarness.Assert(colAdd == 1 && colUpd == 0, $"Colliding ID for distinct business key should add 1, got ({colAdd},{colUpd})");
            var origA = lib.GetById("comp-a");
            TestHarness.Assert(origA != null && origA.Vendor == "V1" && origA.Stage.PartNumber == "P-A",
                "Original comp-a must NOT be overwritten by cross-library ID collision!");

            // B-05: 6-column CSV update preserves existing OIP3/OP1dB/Vdc/Idc/UnitCost; invalid numeric cell throws!
            string partialCsv = Path.Combine(dir, "partial_update.csv");
            File.WriteAllText(partialCsv, "Vendor,PartNumber,Name,Kind,FreqRange,GainDb\nV1,P-A,AmpA,Amplifier,2-18 GHz,22.5\n", Encoding.UTF8);
            var (_, csvUpd) = lib.ImportFromFile(partialCsv);
            TestHarness.Assert(csvUpd == 1, "6-column CSV should update matching V1/P-A");
            var afterCsv = lib.GetById("comp-a")!;
            TestHarness.AssertNear(afterCsv.Stage.GainDb, 22.5, 1e-6, "CSV updated GainDb");
            TestHarness.AssertNear(afterCsv.Stage.Oip3Dbm ?? 0.0, 35.0, 1e-6, "6-column CSV must preserve existing Oip3Dbm");
            TestHarness.AssertNear(afterCsv.Stage.Op1dbDbm ?? 0.0, 20.0, 1e-6, "6-column CSV must preserve existing Op1dbDbm");
            TestHarness.AssertNear(afterCsv.Stage.DcVoltageV, 5.0, 1e-6, "6-column CSV must preserve existing DcVoltageV");
            TestHarness.AssertNear(afterCsv.Stage.DcCurrentMa, 120.0, 1e-6, "6-column CSV must preserve existing DcCurrentMa");
            TestHarness.AssertNear(afterCsv.Stage.UnitCost, 80.0, 1e-6, "6-column CSV must preserve existing UnitCost");

            string badCsv = Path.Combine(dir, "bad_num.csv");
            File.WriteAllText(badCsv, "Vendor,PartNumber,Name,Kind,FreqRange,GainDb,NfDb,Oip3Dbm\nV1,P-A,AmpA,Amplifier,2-18 GHz,22.5,2.0,NOT_A_NUM\n", Encoding.UTF8);
            bool badThrew = false;
            try { lib.ImportFromFile(badCsv); } catch (InvalidDataException) { badThrew = true; }
            TestHarness.Assert(badThrew, "CSV with unparseable numeric cell must throw InvalidDataException instead of wiping field");

            // A-06: Failed .rflib import after persist:false memory overlay keeps Entries & Query() consistent!
            string memJson = Path.Combine(dir, "mem_only.json");
            File.WriteAllText(memJson, """[{"id":"mem-1","vendor":"MemV","stage":{"name":"MemAmp","part_number":"MEM-1","kind":"Amplifier","gain_db":10,"nf_db":2}}]""", Encoding.UTF8);
            lib.ImportFromFile(memJson, persist: false);
            string badRflib = Path.Combine(dir, "corrupt.rflib");
            File.WriteAllText(badRflib, "not a zip file");
            bool rflibThrew = false;
            try { lib.ImportFromFile(badRflib); } catch { rflibThrew = true; }
            TestHarness.Assert(rflibThrew, "Corrupt .rflib should throw");
            TestHarness.Assert(lib.GetById("mem-1") != null && lib.Entries.Any(e => e.Id == "mem-1"),
                "Failed SQLite .rflib import must preserve prior unpersisted overlay consistently across Entries & GetById");
        }
        finally
        {
            TryCleanupDir(dir);
        }
    }

    private static void TestModelsAndExportPrecisionSuite()
    {
        // 2-point unitary passive S2P edge case -> CascadeEngine & SParamEngine agree to < 1e-4 dB!
        double a = 1.0 / Math.Sqrt(2.0);
        static Complex PolarDeg(double mag, double deg) => Complex.FromPolarCoordinates(mag, deg * Math.PI / 180.0);
        var ts = new Touchstone2Port
        {
            Name = "unitary_test.s2p",
            Points =
            [
                new S2pPoint(1000.0, PolarDeg(a, 0), PolarDeg(a, 0), PolarDeg(a, 0), PolarDeg(a, 180)),
                new S2pPoint(2000.0, PolarDeg(a, 120), PolarDeg(a, -60), PolarDeg(a, -60), PolarDeg(a, -60))
            ]
        };
        var s2pProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 1500.0, BandwidthMhz = 100.0, FollowS2pInCascade = true },
            Stages = [new() { Id = "p1", Name = "PassiveNet", Kind = StageKind.Filter, GainDb = -1.0, NfDb = 1.0 }]
        };
        var s2pMap = new Dictionary<string, Touchstone2Port> { ["p1"] = ts };
        var s2pEval = CascadeEngine.EvaluateChain(s2pProj, s2pMap);
        var s2pSweep = SParamEngine.SweepSParameters(s2pProj, s2pEval, s2pMap, null, 1500.0, 1500.0, numPoints: 5);
        double casS21 = s2pEval.Stages[0].StageGainDb;
        double spS21 = s2pSweep.Points[0].S21Db;
        TestHarness.AssertNear(casS21, spS21, 1e-4,
            $"CascadeEngine ({casS21:F3} dB) and SParamEngine ({spS21:F3} dB) must match identically after passive Schur passivity enforcement");
        TestHarness.Assert(s2pSweep.MinStabilityMu >= 1.0 - 1e-6, "Passive interpolated S2P must remain strictly passive (mu >= 1)");

        // A-08 & A-09: Shallow 3 dB BandStop (not forced to 5 dB) & narrow 0.1 MHz explicit BSF shoulder (not forced to 1 MHz)
        var shallowBsf = new Stage
        {
            Id = "bsf_sh", Name = "Shallow3dB", Kind = StageKind.Filter, GainDb = -0.5, NfDb = 0.5,
            FilterType = FilterType.BandStop, FilterPassbandStartMhz = 100.0, FilterPassbandStopMhz = 110.0,
            FilterRejectionDb = 3.0, FilterBandEdgeLossDb = 8.0, FilterOrder = 4
        };
        double deltaCenter = SParamEngine.ComputeStageFilterDeltaDb(105.0, shallowBsf);
        TestHarness.AssertNear(deltaCenter, -3.0, 1e-6, "Shallow 3 dB stopband must NOT be elevated to 5 dB");

        var narrowShoulderBsf = new Stage
        {
            Id = "bsf_ns", Name = "NarrowShoulder", Kind = StageKind.Filter, GainDb = -0.5, NfDb = 0.5,
            FilterType = FilterType.BandStop, FilterPassbandStartMhz = 100.0, FilterPassbandStopMhz = 110.0,
            FilterBsfPassLowMhz = 99.9, FilterRejectionDb = 40.0, FilterBandEdgeLossDb = 1.0, FilterOrder = 4
        };
        double deltaShoulder = SParamEngine.ComputeStageFilterDeltaDb(99.9, narrowShoulderBsf);
        TestHarness.AssertNear(deltaShoulder, -1.0, 0.05, "Explicit 0.1 MHz BSF shoulder at 99.9 MHz must yield ~-1 dB, not -30.65 dB");

        // A-10: Mixed StageId-bound M1 + legacy unbound M2 override must apply legacy override to M2!
        var pnProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 10000.0, BandwidthMhz = 100.0 },
            Stages =
            [
                new() { Id = "m1", Name = "M1", Kind = StageKind.Mixer, GainDb = -8, NfDb = 8, Mixer = new MixerSpec { LoFreqMhz = 13600 } },
                new() { Id = "m2", Name = "M2", Kind = StageKind.Mixer, GainDb = -8, NfDb = 8, Mixer = new MixerSpec { LoFreqMhz = 4000 } }
            ]
        };
        var pnEval = CascadeEngine.EvaluateChain(pnProj);
        var ovM1 = new PhaseNoiseConfig { StageId = "m1", MultiplierN = 2.0, Profile = PhaseNoiseConfig.PresetUltraLowNoiseOcxoPll() };
        var ovLegacyM2 = new PhaseNoiseConfig { StageId = null, MultiplierN = 6.0, Profile = PhaseNoiseConfig.PresetBroadbandYig() };
        var resM2 = PhaseNoiseEngine.ResolveClonedMixerProfile(pnProj, pnEval, 1, 1, 4000.0, explicitOverrides: [ovM1, ovLegacyM2]);
        TestHarness.AssertNear(resM2.MultiplierN, 6.0, 1e-6, "Mixed StageId-bound + legacy unbound overrides must bind legacy[0] to unbound M2");

        // B-11: 3-stage narrowband FreqPlan preserves distinct 199.95 MHz & 200.05 MHz cascaded images (100 kHz apart)
        var fpProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 2500.05, BandwidthMhz = 0.01 },
            Stages =
            [
                new() { Id = "mx1", Name = "M1", Kind = StageKind.Mixer, GainDb = -7, NfDb = 7, Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 1000.05, AutoTrackLo = false } },
                new() { Id = "mx2", Name = "M2", Kind = StageKind.Mixer, GainDb = -7, NfDb = 7, Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 1000.0, AutoTrackLo = false } },
                new() { Id = "mx3", Name = "M3", Kind = StageKind.Mixer, GainDb = -7, NfDb = 7, Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 350.0, AutoTrackLo = false } }
            ]
        };
        var fpEval = CascadeEngine.EvaluateChain(fpProj);
        var fpNodes = new List<ActiveMixerNode>();
        for (int i = 0; i < fpProj.Stages.Count; i++)
        {
            var mx = fpProj.Stages[i].Mixer!;
            double fIn = fpEval.Stages[i].FreqInMhz;
            double fLo = fpEval.Stages[i].EffectiveLoFreqMhz ?? mx.LoFreqMhz;
            fpNodes.Add(new ActiveMixerNode
            {
                StageIndex = i,
                StageNumber = i + 1,
                StageName = fpProj.Stages[i].Name,
                Mode = mx.Mode,
                FreqInMhz = fIn,
                LoFreqMhz = fLo,
                FreqOutMhz = fpEval.Stages[i].FreqOutMhz,
                LocalImageMhz = FreqPlanEngine.ComputeOutputImageMhz(fIn, fLo, mx.Mode)
            });
        }
        var fp = FreqPlanEngine.Analyze(fpNodes, fpEval.Summary.EffectiveFreqMhz, fpEval.Summary.EffectiveBandwidthMhz, includeCascaded: true);
        bool has19995 = fp.Responses.Any(r => Math.Abs(r.InputFreqMhz - 199.95) < 0.01);
        bool has20005 = fp.Responses.Any(r => Math.Abs(r.InputFreqMhz - 200.05) < 0.01);
        TestHarness.Assert(has19995 && has20005,
            "Narrowband 3-stage FreqPlan must keep distinct 199.95 MHz and 200.05 MHz cascaded responses (not merge via 0.2 MHz tolerance)");

        // B-12: BOM cost & Excel subtotal match CascadeEngine exact total (1.001 + 1.004 = 2.005, not 2.002!)
        var bomProj = new ChainProject
        {
            Config = new SystemConfig { Name = "BomPrecision", CenterFreqMhz = 2000.0, BandwidthMhz = 10.0 },
            Stages =
            [
                new() { Id = "b1", Vendor = "V", PartNumber = "P", Name = "Part", Kind = StageKind.Cable, GainDb = -1, NfDb = 1, UnitCost = 1.001 },
                new() { Id = "b2", Vendor = "V", PartNumber = "P", Name = "Part", Kind = StageKind.Cable, GainDb = -1, NfDb = 1, UnitCost = 1.004 }
            ]
        };
        var bomEval = CascadeEngine.EvaluateChain(bomProj);
        var bomGroups = ReportExporter.BuildBomGroups(bomProj, bomEval);
        double excelBomSum = bomGroups.Sum(b => b.Qty * b.UnitCost);
        TestHarness.AssertNear(excelBomSum, 2.005, 1e-6, $"Excel BOM Qty*UnitCost ({excelBomSum:F4}) must equal exact CascadeEngine total 2.005");

        // Packaging modes: portable.mode pins data inside app dir; installed.mode isolates data under LocalAppData\RFPlanner
        string pkgTmp = CreateWorkTempDir("pkg_modes");
        try
        {
            string portDir = Path.Combine(pkgTmp, "portable_app");
            string instDir = Path.Combine(pkgTmp, "program_files_app");
            string localApp = Path.Combine(pkgTmp, "local_appdata");
            Directory.CreateDirectory(portDir);
            Directory.CreateDirectory(instDir);
            Directory.CreateDirectory(localApp);
            File.WriteAllText(Path.Combine(portDir, WorkspacePaths.PortableModeMarkerFile), "portable");
            File.WriteAllText(Path.Combine(instDir, WorkspacePaths.InstalledModeMarkerFile), "installed");

            string portRoot = WorkspacePaths.ResolveWorkspaceRootFor(portDir, localApp, localApp);
            string instRoot = WorkspacePaths.ResolveWorkspaceRootFor(instDir, instDir, localApp);
            TestHarness.Assert(string.Equals(Path.GetFullPath(portRoot), Path.GetFullPath(portDir), StringComparison.OrdinalIgnoreCase),
                $"portable.mode must resolve workspace root to app dir ({portDir}), got {portRoot}");
            TestHarness.Assert(string.Equals(Path.GetFullPath(instRoot), Path.GetFullPath(Path.Combine(localApp, "RFPlanner")), StringComparison.OrdinalIgnoreCase),
                $"installed.mode must resolve workspace root to LocalAppData\\RFPlanner, got {instRoot}");
        }
        finally { TryCleanupDir(pkgTmp); }
    }
}
