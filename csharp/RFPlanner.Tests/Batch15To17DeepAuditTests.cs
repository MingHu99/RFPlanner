using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.Tests;

/// <summary>
/// Core physics, storage &amp; export regression suite for Cycle 2 (Batches 15–17).
/// All temp directories stay inside AppContext.BaseDirectory (never C: drive).
/// </summary>
internal static class Batch15To17DeepAuditTests
{
    public static void RunAll()
    {
        TestHarness.RunTest("b15_low_freq_455khz_sparam_cable_and_narrowband_swept_lo", TestLowFreqAndNarrowbandSweptLo);
        TestHarness.RunTest("b15_whatif_strict_threshold_sfb_gd_clamp_and_stopband_monotonic", TestWhatIfStrictThresholdSfbGdAndStopband);
        TestHarness.RunTest("b15_deep_loss_thermal_equilibrium_noncoherent_iip3_and_pn_underflow", TestDeepLossMcCouplerAndSpurOverrides);
        TestHarness.RunTest("b16_touchstone_csv_state_id_and_builtin_tombstone_integrity", TestTouchstoneCsvStateIdAndTombstones);
        TestHarness.RunTest("b16_incomplete_op1db_and_oip3_full_export_parity", TestIncompleteOp1dbAndOip3Exports);
    }

    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_b15_{tag}_{Guid.NewGuid():N}");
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

    private static void TestLowFreqAndNarrowbandSweptLo()
    {
        // 1. 455 kHz IF segment: SParam DetectSegments & Cable skin-effect self-center must NOT distort to 1 MHz!
        var proj = new ChainProject
        {
            Config = new SystemConfig
            {
                Name = "455kHz IF Chain",
                CenterFreqMhz = 0.455,
                BandwidthMhz = 0.01,
                InputPowerDbm = -70.0
            },
            Stages = new List<Stage>
            {
                new() { Id = "c1", Name = "IF Cable", Kind = StageKind.Cable, GainDb = -2.0, NfDb = 2.0, VswrIn = 1.2, VswrOut = 1.2 },
                new() { Id = "a1", Name = "IF Amp", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 2.5, Oip3Dbm = 25.0, Op1dbDbm = 12.0, VswrIn = 1.3, VswrOut = 1.3 }
            }
        };
        var eval = CascadeEngine.EvaluateChain(proj);
        var segs = SParamEngine.DetectSegments(proj, eval);
        TestHarness.Assert(segs.Count == 1, $"Expected 1 IF segment, got {segs.Count}");
        TestHarness.AssertNear(segs[0].CenterFreqMhz, 0.455, 1e-6, "455 kHz segment center preserved");
        TestHarness.Assert(segs[0].DefaultFStartMhz < 0.455 && segs[0].DefaultFStopMhz > 0.455,
            $"455 kHz default sweep [{segs[0].DefaultFStartMhz}, {segs[0].DefaultFStopMhz}] must straddle 0.455 MHz");

        var sp = SParamEngine.SweepSParameters(proj, eval, new Dictionary<string, Touchstone2Port>(), segs[0], 0.44, 0.47, 31);
        var centerPt = sp.Points[sp.Points.Count / 2];
        TestHarness.AssertNear(centerPt.FreqMhz, 0.455, 1e-4, "Center sweep frequency");
        // Cable gain at its own center 0.455 MHz must be -2.0 dB (total chain ~+18.0 dB), NOT inflated by 1 MHz floor!
        TestHarness.AssertNear(centerPt.S21Db, 18.0, 0.35, "455 kHz cable+amp S21 at center");

        // SweepFrequency below 0.1 MHz must work cleanly without clamping to 0.1 MHz
        var fSweep = CascadeEngine.SweepFrequency(proj, 0.05, 0.455, 11);
        TestHarness.AssertNear(fSweep[0].FreqMhz, 0.05, 1e-6, "Low-freq SweepFrequency start");
        TestHarness.AssertNear(fSweep[^1].TotalGainDb, 18.0, 0.1, "Cable self-center in SweepFrequency");

        // 2. VLF / baseband upconverter (IF = 0.02 MHz, BW = 0.01 MHz) must not invert RfStart > RfStop
        var vlfUp = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 0.02, BandwidthMhz = 0.01, Direction = ChainDirection.Transmit, InputPowerDbm = -20.0 },
            Stages = new List<Stage>
            {
                new()
                {
                    Id = "m1", Name = "VLF Up", Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.5, Oip3Dbm = 15.0, Op1dbDbm = 5.0,
                    Mixer = new MixerSpec { Mode = MixerMode.UpConvert, LoFreqMhz = 10.0, TargetIfMhz = 10.02, AutoTrackLo = true }
                }
            }
        };
        var vlfEval = CascadeEngine.EvaluateChain(vlfUp);
        var vlfSpurCfg = SpurAnalysisConfig.FromChainMixer(vlfUp, vlfEval, 0)!;
        TestHarness.Assert(vlfSpurCfg.RfStartMhz < vlfSpurCfg.RfStopMhz && vlfSpurCfg.RfStartMhz > 0.0,
            $"VLF upconverter RF band inverted: [{vlfSpurCfg.RfStartMhz}, {vlfSpurCfg.RfStopMhz}]");

        // 3. Narrowband VHF/LMR swept-LO (0.5 MHz span, 25 kHz IF BW) must engage swept-LO mode!
        var nbCfg = new SpurAnalysisConfig
        {
            RfStartMhz = 145.0,
            RfStopMhz = 145.5,
            LoFreqMhz = 134.55,
            IfCenterMhz = 10.7,
            IfBwMhz = 0.025,
            Mode = MixerMode.LowSideDown,
            AutoTrackLo = true
        };
        var nbRes = SpurEngine.AnalyzeSpurs(nbCfg);
        var desiredLine = nbRes.ChartLines.First(l => l.IsDesired);
        TestHarness.AssertNear(desiredLine.FIfAtRfStart, 10.7, 1e-4, "Swept-LO keeps IF flat at RfStart");
        TestHarness.AssertNear(desiredLine.FIfAtRfStop, 10.7, 1e-4, "Swept-LO keeps IF flat at RfStop");
    }

    private static void TestWhatIfStrictThresholdSfbGdAndStopband()
    {
        // 1. Strict WhatIF threshold < -140 dBc (e.g. -145 dBc): spur-free points must still register as IsSpurFree!
        var strictCfg = new SpurAnalysisConfig
        {
            RfStartMhz = 2400.0,
            RfStopMhz = 2420.0,
            LoFreqMhz = 3000.0,
            IfCenterMhz = 590.0,
            IfBwMhz = 20.0,
            Mode = MixerMode.HighSideDown,
            MaxM = 5,
            MaxN = 5,
            AutoTrackLo = false
        };
        var wi = SpurEngine.RunWhatIfScan(strictCfg, 500.0, 700.0, thresholdDbc: -145.0);
        TestHarness.Assert(wi.Bins.Any(b => b.IsAchievable && b.IsSpurFree),
            "Strict -145 dBc WhatIF grid must keep spur-free windows when no in-band spurs exist");
        TestHarness.Assert(wi.Bins.Where(b => b.IsSpurFree).All(b => b.WorstSpurDbc < -145.0),
            "Spur-free WhatIF bins must report WorstSpurDbc strictly below -145 dBc threshold");

        // 2. SFB auto-switch GD clamp across gap midpoint AND custom Stopband step
        var sfbStage = new Stage
        {
            Id = "sfb-gd", Name = "SFB", Kind = StageKind.SwitchFilterBank, GainDb = -2.0, NfDb = 2.0,
            FilterBank = new FilterBankSpec
            {
                AutoSelectByFreq = true,
                ApplyOutOfBandRejection = true,
                Channels = new List<FilterBankChannel>
                {
                    new() { Name = "CH1", FreqStartMhz = 1000, FreqStopMhz = 2000, InsertionLossDb = 2.0, RejectionDb = 50.0, FilterOrder = 5 },
                    new()
                    {
                        Name = "CH2", FreqStartMhz = 2400, FreqStopMhz = 4000, InsertionLossDb = 2.0, RejectionDb = 55.0, FilterOrder = 5,
                        StopbandBands = new List<FilterStopbandSpec> { new() { FreqStartMhz = 4500, FreqStopMhz = 5500, RejectionDb = 70.0 } }
                    }
                }
            }
        };
        var sfbProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 2200.0, BandwidthMhz = 200.0 },
            Stages = new List<Stage> { sfbStage }
        };
        var sfbEval = CascadeEngine.EvaluateChain(sfbProj);
        var sfbSp = SParamEngine.SweepSParameters(sfbProj, sfbEval, new Dictionary<string, Touchstone2Port>(), null, 1800.0, 2600.0, 161);
        double maxGd = sfbSp.Points.Max(p => Math.Abs(p.GroupDelayNs));
        TestHarness.Assert(maxGd < 50.0, $"SFB gap transition produced fake GD spike: max |GD| = {maxGd:F1} ns");

        // 3. Monotonic stopband interpolation between custom bands & outer hold
        var flt = new Stage
        {
            Id = "f-mono", Name = "BPF", Kind = StageKind.Filter, FilterType = FilterType.BandPass,
            FilterPassbandStartMhz = 1000, FilterPassbandStopMhz = 2000, FilterRejectionDb = 40.0, FilterOrder = 5,
            GainDb = -1.5, NfDb = 1.5,
            FilterStopbandBands = new List<FilterStopbandSpec>
            {
                new() { FreqStartMhz = 2200, FreqStopMhz = 2500, RejectionDb = 55.0 },
                new() { FreqStartMhz = 3000, FreqStopMhz = 3500, RejectionDb = 80.0 }
            }
        };
        double rejGap = -SParamEngine.ComputeStageFilterDeltaDb(2750.0, flt);
        double rejFar = -SParamEngine.ComputeStageFilterDeltaDb(5000.0, flt);
        TestHarness.Assert(rejGap >= 60.0 && rejGap <= 75.0, $"Expected interpolated gap rejection between 55 and 80 dB, got {rejGap:F2}");
        TestHarness.Assert(rejFar >= 79.9, $"Expected far stopband to hold >= 80 dB (not drop back to 40 dB), got {rejFar:F2}");
    }

    private static void TestDeepLossMcCouplerAndSpurOverrides()
    {
        // 1. 40-stage -400 dB passive chain: gain conservation + thermal equilibrium + NonCoherentPower IIP3 100% share
        var deepProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 1000.0, BandwidthMhz = 1.0, TemperatureK = CascadeEngine.T0Kelvin, Iip3Method = Iip3Method.NonCoherentPower },
            Stages = new List<Stage>()
        };
        for (int i = 0; i < 40; i++)
            deepProj.Stages.Add(new Stage { Id = $"att-{i}", Name = $"ATT{i}", Kind = StageKind.Attenuator, GainDb = -10.0, NfDb = 10.0 });
        deepProj.Stages.Add(new Stage { Id = "amp-end", Name = "TailAmp", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 3.0, Oip3Dbm = 20.0, Op1dbDbm = 10.0 });

        var deepEval = CascadeEngine.EvaluateChain(deepProj);
        TestHarness.AssertNear(deepEval.Summary.TotalGainDb, -390.0, 1e-6, "400 dB chain gain conserved");
        TestHarness.AssertNear(deepEval.Summary.TotalNfDb, 403.0, 0.01, "400 dB chain NF conserved");
        double iip3SumPct = deepEval.Stages.Sum(s => s.Iip3ContributionPct);
        TestHarness.AssertNear(iip3SumPct, 100.0, 1e-3, "NonCoherentPower IIP3 share sums to 100% even under -400 dB");

        // 2. Monte Carlo incomplete OIP3 must set HasIncompleteOip3 = true and Iip3.Cpk == null
        var mcProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 1000.0, BandwidthMhz = 10.0, TargetMinIip3Dbm = -20.0 },
            Stages = new List<Stage>
            {
                new() { Id = "a1", Name = "LNA", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 2.0, Oip3Dbm = 25.0, Op1dbDbm = 12.0 },
                new() { Id = "a2", Name = "NoOip3Amp", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 4.0, Oip3Dbm = null, Op1dbDbm = 15.0 }
            }
        };
        var mcRes = MonteCarloEngine.Run(mcProj, new MonteCarloConfig { Iterations = 80, Seed = 7, TargetMinIip3Dbm = -20.0 });
        TestHarness.Assert(mcRes.HasIncompleteOip3, "MC must report HasIncompleteOip3");
        TestHarness.Assert(mcRes.Iip3YieldPct == 0.0, $"Incomplete OIP3 must fail yield, got {mcRes.Iip3YieldPct}");
        TestHarness.Assert(mcRes.Iip3.Cpk == null, $"Incomplete OIP3 must emit null Cpk, got {mcRes.Iip3.Cpk}");

        // 3. S2P Coupler ceiling clamp parity in SParamEngine
        var cplProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 1000.0, BandwidthMhz = 100.0 },
            Stages = new List<Stage>
            {
                new() { Id = "cpl1", Name = "CPL-20", Kind = StageKind.Coupler, CouplerCouplingDb = 20.0, CouplerIsCoupledPort = true, GainDb = -20.0, NfDb = 20.0 }
            }
        };
        var flatS2p = Touchstone2Port.Parse("flat.s2p", "# MHz S DB R 50\n500 -20 0 -1 0 -1 0 -20 0\n1500 -20 0 -1 0 -1 0 -20 0\n");
        var s2pMap = new Dictionary<string, Touchstone2Port> { ["cpl1"] = flatS2p };
        var cplSp = SParamEngine.SweepSParameters(cplProj, CascadeEngine.EvaluateChain(cplProj, s2pMap), s2pMap, null, 900.0, 1100.0, 11);
        TestHarness.Assert(cplSp.Points.All(p => p.S21Db <= -19.99),
            $"Coupled-port coupler S21 must clamp to <= -20 dB even with -1 dB S2P, got {cplSp.Points.Max(p => p.S21Db):F2}");

        // 4. Multi-LO PhaseNoise weight underflow guard (-310 dBm effective blocker)
        var pn1 = new PhaseNoiseConfig { CarrierFreqMhz = 11000.0, BlockerPowerDbm = -180.0, BlockerRejectionDb = 130.0, BlockerOffsetKhz = 500000.0, SignalBwMhz = 10.0, ThermalMdsDbm = -100.0, Profile = PhaseNoiseConfig.PresetBroadbandFracNPll() };
        var pn2 = new PhaseNoiseConfig { CarrierFreqMhz = 1100.0, BlockerPowerDbm = -180.0, BlockerRejectionDb = 250.0, BlockerOffsetKhz = 500000.0, SignalBwMhz = 10.0, ThermalMdsDbm = -100.0, Profile = PhaseNoiseConfig.PresetBroadbandFracNPll() };
        var pnRes = PhaseNoiseEngine.EvaluateAll(new[] { pn1, pn2 });
        TestHarness.Assert(double.IsFinite(pnRes.ReciprocalNoiseDbm) && double.IsFinite(pnRes.EffectiveMdsDbm),
            "Multi-LO phase noise must remain finite under -310 dBm effective blocker levels");

        // 5. Custom mixer spur cell override preserves -3 dBc and -148 dBc without silently clamping to [-145, -5]
        var tbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
        tbl.SetCustomCellDbc(2, 1, -3.0);
        tbl.SetCustomCellDbc(3, 1, -148.0);
        TestHarness.AssertNear(tbl.EvaluateOperatingDbc(2, 1, tbl.RefRfPinDbm, tbl.RefLoDriveDbm), -3.0, 1e-6, "Custom -3 dBc preserved");
        TestHarness.AssertNear(tbl.EvaluateOperatingDbc(3, 1, tbl.RefRfPinDbm, tbl.RefLoDriveDbm), -148.0, 1e-6, "Custom -148 dBc preserved");

        // 6. All built-in CPL-20dB presets must have CouplerCouplingDb == 20.0
        ChainProject[] presetChains =
        [
            Presets.Broadband2To18GHzRx(),
            Presets.RfFrontendMatrix(),
            Presets.DualConversion20StageRx(),
            Presets.Broadband2To18GHzTx(),
            Presets.DualConversionTx(),
            Presets.LimiterLnaFrontEnd()
        ];
        foreach (var pc in presetChains)
        {
            foreach (var st in pc.Stages.Where(s => s.Kind == StageKind.Coupler && s.PartNumber.Contains("20dB", StringComparison.OrdinalIgnoreCase)))
                TestHarness.AssertNear(st.CouplerCouplingDb, 20.0, 1e-6, $"Preset {pc.Config.Name} {st.Id} CouplerCouplingDb");
        }
    }

    private static void TestTouchstoneCsvStateIdAndTombstones()
    {
        // 1. Touchstone parser rejects negative freq, extreme dB (>1000), negative MA, and negative Rn
        static void AssertTouchstoneFails(string s2p, string why)
        {
            bool threw = false;
            try { Touchstone2Port.Parse("bad.s2p", s2p); }
            catch (FormatException) { threw = true; }
            TestHarness.Assert(threw, $"Expected FormatException for {why}");
        }
        AssertTouchstoneFails("# MHz S DB R 50\n-100 -20 0 0 0 0 0 -20 0\n", "negative frequency");
        AssertTouchstoneFails("# MHz S DB R 50\n1000 -20 0 9999 0 0 0 -20 0\n", "extreme >1000 dB overflow");
        AssertTouchstoneFails("# MHz S MA R 50\n1000 -0.2 0 1 0 0 0 0.1 0\n", "negative MA magnitude");
        AssertTouchstoneFails("# MHz S MA R 50\n1000 0.1 0 1 0 0 0 0.1 0\n1000 1.5 0.2 30 -0.5\n", "negative noise Rn");

        string tmp = CreateWorkTempDir("storage");
        try
        {
            // 2. CSV unclosed quote must throw InvalidDataException
            string badCsv = Path.Combine(tmp, "unclosed.csv");
            File.WriteAllText(badCsv, "Vendor,Part,Name,Kind,Gain\nTest,P1,\"Unclosed,Amplifier,10\nTest,P2,Good,Amplifier,12\n", Encoding.UTF8);
            bool csvThrew = false;
            try { new ComponentLibrary().ImportFromFile(badCsv, persist: false); }
            catch (InvalidDataException) { csvThrew = true; }
            TestHarness.Assert(csvThrew, "Unclosed CSV quote must throw InvalidDataException");

            // 3. Duplicate / blank OperatingState.Id repaired on ProjectStorage load
            var proj = new ChainProject
            {
                Config = new SystemConfig { Name = "DupState" },
                Stages = new List<Stage> { new() { Id = "s1", Name = "Amp", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 2.0, Oip3Dbm = 25.0, Op1dbDbm = 12.0 } },
                States = new List<OperatingState>
                {
                    new() { Id = "dup", Name = "Nominal" },
                    new() { Id = "dup", Name = "HighGain", StageGainDeltas = new() { ["s1"] = 5.0 } },
                    new() { Id = "   ", Name = "LowGain", StageGainDeltas = new() { ["s1"] = -5.0 } }
                },
                ActiveState = 1
            };
            string projFile = Path.Combine(tmp, "dup_states.rfp.json");
            ProjectStorage.SaveProject(projFile, proj);
            var loaded = ProjectStorage.LoadProject(projFile);
            var ids = loaded.States.Select(s => s.Id).ToList();
            TestHarness.Assert(ids.All(id => !string.IsNullOrWhiteSpace(id)) && ids.Distinct(StringComparer.Ordinal).Count() == 3,
                $"Expected 3 unique non-blank state IDs, got [{string.Join(", ", ids)}]");
            var ev = CascadeEngine.EvaluateChain(loaded);
            var resolved = CascadeEngine.ResolveEvalOperatingState(loaded, ev);
            TestHarness.Assert(resolved != null && resolved.Name == "HighGain", "Resolved exact active operating state after dedup");

            // 4. Deleted built-in tombstone persists across OpenDatabase reopen and un-tombstones on re-import
            string libDir = Path.Combine(tmp, "lib");
            string dbPath = Path.Combine(libDir, "rfplanner_library.db");
            var lib1 = ComponentLibrary.OpenDatabase(dbPath, libDir, migrateLegacyJson: false, seedBuiltins: true);
            var builtinEntry = lib1.Entries.First(e => e.Id.StartsWith("lib-", StringComparison.Ordinal));
            string victimId = builtinEntry.Id;
            lib1.RemoveById(victimId);
            TestHarness.Assert(lib1.GetById(victimId) == null, "Deleted built-in immediately gone");

            var lib2 = ComponentLibrary.OpenDatabase(dbPath, libDir, migrateLegacyJson: false, seedBuiltins: true);
            TestHarness.Assert(lib2.GetById(victimId) == null, $"Deleted built-in '{victimId}' must NOT resurrect on reopen!");

            // Re-upserting the entry clears its tombstone so future reopens keep it
            lib2.UpsertEntry(builtinEntry);
            var lib3 = ComponentLibrary.OpenDatabase(dbPath, libDir, migrateLegacyJson: false, seedBuiltins: true);
            TestHarness.Assert(lib3.GetById(victimId) != null, "Re-added built-in must stay present after un-tombstoning");

            // 5. Custom library root migrates components.json from THAT root (not global workspace)
            string customRoot = Path.Combine(tmp, "custom_root");
            Directory.CreateDirectory(customRoot);
            var customLib = new ComponentLibrary();
            customLib.Entries.Clear();
            customLib.UpsertEntry(new LibraryEntry
            {
                Id = "lib-custom-migrated",
                Vendor = "CustomMigVendor",
                Stage = new Stage { Id = "lib-custom-migrated", Name = "CustomMigAmp", PartNumber = "CMIG-1", Kind = StageKind.Amplifier, GainDb = 17.5, NfDb = 1.9 }
            });
            customLib.SaveTo(Path.Combine(customRoot, "components.json"));
            var migrated = ComponentLibrary.OpenDatabase(Path.Combine(customRoot, "rfplanner_library.db"), customRoot, migrateLegacyJson: true, seedBuiltins: true);
            TestHarness.Assert(migrated.GetById("lib-custom-migrated") != null, "OpenDatabase must migrate components.json from its own libraryRootDir");
        }
        finally { TryCleanupDir(tmp); }
    }

    private static void TestIncompleteOp1dbAndOip3Exports()
    {
        var proj = new ChainProject
        {
            Config = new SystemConfig { Name = "IncompleteOP1Test", CenterFreqMhz = 1000.0, BandwidthMhz = 10.0, TargetMinOp1dbDbm = 5.0 },
            Stages = new List<Stage>
            {
                new() { Id = "a1", Name = "LNA", PartNumber = "LNA-1", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 1.5, Oip3Dbm = 25.0, Op1dbDbm = 12.0 },
                new() { Id = "a2", Name = "DRV", PartNumber = "DRV-NO-P1", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 4.0, Oip3Dbm = 28.0, Op1dbDbm = null }
            },
            States = new List<OperatingState> { new() { Id = "st-0", Name = "标称态" } }
        };
        var eval = CascadeEngine.EvaluateChain(proj);
        TestHarness.Assert(eval.Summary.HasIncompleteOp1dbData && !eval.Summary.HasIncompleteOip3Data,
            "ChainSummary must flag HasIncompleteOp1dbData accurately");

        string tmp = CreateWorkTempDir("exports");
        try
        {
            string xlsx = Path.Combine(tmp, "out.xlsx");
            string docx = Path.Combine(tmp, "out.docx");
            string html = Path.Combine(tmp, "out.html");
            ExcelExporter.ExportWorkbookXlsx(xlsx, proj, eval);
            WordReportExporter.ExportProposalDocx(docx, proj, eval);
            ReportExporter.ExportReviewReportHtml(html, proj, eval);

            string htmlText = File.ReadAllText(html, Encoding.UTF8);
            TestHarness.Assert(htmlText.Contains("缺 OP1dB", StringComparison.Ordinal), "HTML report missing (缺 OP1dB) annotation");

            string briefSvg = DiagramExporter.RenderBriefDiagramSvg(proj, eval);
            string detSvg = DiagramExporter.RenderDetailedDiagramSvg(proj, eval);
            TestHarness.Assert(briefSvg.Contains("缺 OP1dB", StringComparison.Ordinal), "Brief SVG missing (缺 OP1dB)");
            TestHarness.Assert(detSvg.Contains("缺 OP1dB", StringComparison.Ordinal), "Detailed SVG missing (缺 OP1dB)");

            using (var zip = ZipFile.OpenRead(xlsx))
            {
                string s1 = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ReadToEnd();
                string s2 = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open()).ReadToEnd();
                string s3 = new StreamReader(zip.GetEntry("xl/worksheets/sheet3.xml")!.Open()).ReadToEnd();
                TestHarness.Assert(s1.Contains("缺 OP1dB", StringComparison.Ordinal), "Excel Overview missing (缺 OP1dB)");
                TestHarness.Assert(s2.Contains("OP1dB", StringComparison.Ordinal) && s2.Contains("未填写", StringComparison.Ordinal), "Excel Sheet2 missing incomplete note");
                TestHarness.Assert(s3.Contains("缺 OP1dB", StringComparison.Ordinal), "Excel Multi-State missing (缺 OP1dB)");
            }
            using (var zip = ZipFile.OpenRead(docx))
            {
                string docXml = new StreamReader(zip.GetEntry("word/document.xml")!.Open()).ReadToEnd();
                TestHarness.Assert(docXml.Contains("缺 OP1dB", StringComparison.Ordinal) && docXml.Contains("缺OP1dB", StringComparison.Ordinal),
                    "Word DOCX KPI & Multi-State missing (缺 OP1dB)");
            }
        }
        finally { TryCleanupDir(tmp); }
    }
}
