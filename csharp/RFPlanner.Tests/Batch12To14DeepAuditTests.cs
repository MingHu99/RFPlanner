using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.Tests;

/// <summary>
/// Core physics, storage &amp; export regression suite for Batches 12–14 deep audits.
/// All temp directories stay inside AppContext.BaseDirectory (never C: drive).
/// </summary>
internal static class Batch12To14DeepAuditTests
{
    public static void RunAll()
    {
        TestHarness.RunTest("b13_narrowband_filter_rolloff_bsf_shoulders_and_stopband_gap", TestNarrowbandFilterAndBsfPreselector);
        TestHarness.RunTest("b13_analytical_clean_if_windows_match_whatif_exact_intervals", TestAnalyticalCleanIfWindows);
        TestHarness.RunTest("b13_multi_lo_cumulative_blocker_rejection_and_snapshot_parity", TestMultiLoCumulativeBlockerAndParity);
        TestHarness.RunTest("b13_sparam_skips_bypassed_segments_mixer_first_if_and_sfb_gd_clamp", TestSParamSegmentsAndSfbOutOfBand);
        TestHarness.RunTest("b13_low_power_rf_units_and_perfect_vswr_return_loss", TestLowPowerAndVswrConversions);
        TestHarness.RunTest("b12_library_plain_json_drops_missing_assets_and_samples_portable_s2p", TestStoragePortabilityAndJsonImport);
        TestHarness.RunTest("b14_exports_incomplete_oip3_coupler_formula_brief_svg_and_word_html_parity", TestExportParityAndCompleteness);
    }

    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_b12_{tag}_{Guid.NewGuid():N}");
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

    private static void TestNarrowbandFilterAndBsfPreselector()
    {
        // 1. Narrowband 70 MHz SAW BPF (BW = 1 MHz) must exhibit real stopband rejection at 75 MHz (+5 MHz away)
        // Previously hardcoded 20 MHz floor crippled narrowband IF/SAW filters!
        var saw = new Stage
        {
            Id = "saw-70",
            Name = "SAW-70M",
            Kind = StageKind.Filter,
            FilterType = FilterType.BandPass,
            FilterPassbandStartMhz = 69.5,
            FilterPassbandStopMhz = 70.5,
            FilterRejectionDb = 60.0,
            FilterOrder = 7,
            GainDb = -3.0,
            NfDb = 3.0
        };
        double rejAt75 = SParamEngine.EvaluatePreselectorRejectionAt(saw, 70.0, 75.0);
        double rejInBand = SParamEngine.EvaluatePreselectorRejectionAt(saw, 70.0, 70.0);
        TestHarness.Assert(rejInBand < 0.1, $"SAW in-band rejection should be ~0 dB, got {rejInBand}");
        TestHarness.Assert(rejAt75 > 40.0, $"70±0.5 MHz 7th-order SAW must reject 75 MHz by >40 dB, got {rejAt75:F2} dB");

        // 2. BSF with explicit outer passband shoulders must honor FilterBsfPassLowMhz / FilterBsfPassHighMhz in preselector evaluation
        var bsf = new Stage
        {
            Id = "bsf-notch",
            Name = "Notch-2.4G",
            Kind = StageKind.Filter,
            FilterType = FilterType.BandStop,
            FilterPassbandStartMhz = 2400.0,
            FilterPassbandStopMhz = 2500.0,
            FilterBsfPassLowMhz = 2200.0,
            FilterBsfPassHighMhz = 2700.0,
            FilterRejectionDb = 50.0,
            FilterOrder = 5,
            GainDb = -1.5,
            NfDb = 1.5
        };
        double rejNotchCenter = SParamEngine.EvaluatePreselectorRejectionAt(bsf, 2100.0, 2450.0);
        double rejOutsideLowShoulder = SParamEngine.EvaluatePreselectorRejectionAt(bsf, 2100.0, 2100.0);
        double rejInTransition = SParamEngine.EvaluatePreselectorRejectionAt(bsf, 2100.0, 2320.0);
        TestHarness.Assert(rejNotchCenter >= 48.0, $"BSF notch center expected ~50 dB, got {rejNotchCenter:F2}");
        TestHarness.Assert(rejOutsideLowShoulder < 0.1, $"BSF below BsfPassLowMhz must be passband (0 dB), got {rejOutsideLowShoulder:F2}");
        TestHarness.Assert(rejInTransition > 1.0 && rejInTransition < 50.0,
            $"BSF transition between pass shoulder and stopband should taper smoothly, got {rejInTransition:F2}");

        // 3. Custom stopband spec starting slightly away from passband edge must NOT drop below monotonic baseline in gap
        var bpfCustom = new Stage
        {
            Id = "bpf-custom",
            Name = "BPF-Custom",
            Kind = StageKind.Filter,
            FilterType = FilterType.BandPass,
            FilterPassbandStartMhz = 1000.0,
            FilterPassbandStopMhz = 1100.0,
            FilterRejectionDb = 60.0,
            FilterOrder = 5,
            GainDb = -2.0,
            NfDb = 2.0,
            FilterStopbandBands = [new FilterStopbandSpec { FreqStartMhz = 1300.0, FreqStopMhz = 2000.0, RejectionDb = 55.0 }]
        };
        double rejAt1200 = SParamEngine.EvaluatePreselectorRejectionAt(bpfCustom, 1050.0, 1200.0);
        double rejAt1250 = SParamEngine.EvaluatePreselectorRejectionAt(bpfCustom, 1050.0, 1250.0);
        TestHarness.Assert(rejAt1250 >= rejAt1200 - 1e-6 && rejAt1200 > 5.0,
            $"Transition gap before custom stopband must be monotonic and non-zero (1200={rejAt1200:F2}, 1250={rejAt1250:F2})");
    }

    private static void TestAnalyticalCleanIfWindows()
    {
        // Narrow IF bandwidth (2 MHz) over a wide search span: previously 80-bin midpoint scan could miss spurs
        // sitting between bin midpoints or report false clean windows!
        const double thresholdDbc = -65.0;
        var cfg = new SpurAnalysisConfig
        {
            RfStartMhz = 995.0,
            RfStopMhz = 1005.0,
            IfCenterMhz = 150.0,
            IfBwMhz = 2.0,
            LoFreqMhz = 1150.0,
            Mode = MixerMode.HighSideDown,
            AutoTrackLo = true,
            MaxM = 5,
            MaxN = 5,
            RfInputDbm = -20.0,
            LoDriveDbm = 13.0,
            MinDbcThreshold = -110.0
        };
        var res = SpurEngine.AnalyzeSpurs(cfg, includeCleanWindows: true);
        TestHarness.Assert(res.CleanWindows.Count > 0, "Expected at least one analytical clean IF window");
        foreach (var win in res.CleanWindows)
        {
            double midIf = 0.5 * (win.IfStartMhz + win.IfStopMhz);
            var probeCfg = cfg.Clone();
            probeCfg.IfCenterMhz = midIf;
            probeCfg.LoFreqMhz = SpurEngine.ComputeLoForTargetIf(0.5 * (cfg.RfStartMhz + cfg.RfStopMhz), midIf, cfg.Mode)!.Value;
            var verify = SpurEngine.AnalyzeSpurs(probeCfg, includeCleanWindows: false);
            bool anyExceeding = verify.InBandSpurs.Any(s => !SpurEngine.IsSpurPassing(s.LevelDbc, thresholdDbc));
            TestHarness.Assert(!anyExceeding,
                $"Analytical clean window {win.IfStartMhz:F2}~{win.IfStopMhz:F2} MHz had failing spur at midpoint {midIf:F2} MHz!");
        }
    }

    private static void TestMultiLoCumulativeBlockerAndParity()
    {
        // Dual-conversion chain with a strong IF filter between Mixer 1 and Mixer 2:
        // LO2 must see cumulative blocker rejection (RF preselector + IF filter), NOT zero or inflated L(f_blocker)!
        var proj = new ChainProject
        {
            Config = new SystemConfig
            {
                Name = "Dual-LO Blocker Test",
                CenterFreqMhz = 10000.0,
                BandwidthMhz = 20.0,
                InputPowerDbm = -60.0,
                TemperatureK = CascadeEngine.DefaultAmbientTempK
            },
            Stages =
            [
                new Stage
                {
                    Id = "rf-bpf", Name = "RF BPF", Kind = StageKind.Filter, FilterType = FilterType.BandPass,
                    FilterPassbandStartMhz = 9900, FilterPassbandStopMhz = 10100, FilterRejectionDb = 30.0, FilterOrder = 5,
                    GainDb = -2.0, NfDb = 2.0
                },
                new Stage
                {
                    Id = "mx1", Name = "MX1", Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.5, Oip3Dbm = 20.0, Op1dbDbm = 10.0,
                    Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 12000.0, TargetIfMhz = 2000.0, AutoTrackLo = true }
                },
                new Stage
                {
                    Id = "if-bpf", Name = "IF BPF", Kind = StageKind.Filter, FilterType = FilterType.BandPass,
                    FilterPassbandStartMhz = 1990, FilterPassbandStopMhz = 2010, FilterRejectionDb = 50.0, FilterOrder = 7,
                    GainDb = -2.5, NfDb = 2.5
                },
                new Stage
                {
                    Id = "mx2", Name = "MX2", Kind = StageKind.Mixer, GainDb = -6.5, NfDb = 7.0, Oip3Dbm = 20.0, Op1dbDbm = 10.0,
                    Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 2140.0, TargetIfMhz = 140.0, AutoTrackLo = true }
                }
            ]
        };
        var eval = CascadeEngine.EvaluateChain(proj);
        var p1 = new PhaseNoiseConfig { StageId = "mx1", BlockerPowerDbm = -10.0, BlockerOffsetKhz = 50000.0, BlockerRejectionDb = 20.0, Profile = PhaseNoiseConfig.PresetBroadbandFracNPll() };
        var p2 = new PhaseNoiseConfig { StageId = "mx2", BlockerPowerDbm = -40.0, BlockerOffsetKhz = 1000.0, BlockerRejectionDb = 40.0, Profile = PhaseNoiseConfig.PresetBroadbandFracNPll() };
        var snap = EngineeringReportSnapshot.Build(proj, eval, s2pMap: null, mcConfig: null, pnProfiles: [p1, p2], includeHeavyAnalytics: true);
        TestHarness.Assert(snap.PhaseNoiseRows.Count == 2 && snap.CombinedPhaseNoise != null, "Expected 2 LO rows and combined PN");

        // EvaluateAll with same configs must produce identical combined result as snapshot AND must NOT inflate LoPnAtBlockerDbcHz!
        var combined = PhaseNoiseEngine.EvaluateAll(snap.PhaseNoiseRows.Select(r => r.Config).ToList());
        TestHarness.AssertNear(combined.ReciprocalNoiseDbm, snap.CombinedPhaseNoise!.ReciprocalNoiseDbm, 1e-9, "Snapshot vs EvaluateAll ReciprocalNoiseDbm parity");
        TestHarness.AssertNear(combined.DesensitizationDb, snap.CombinedPhaseNoise.DesensitizationDb, 1e-9, "Snapshot vs EvaluateAll DesensitizationDb parity");
        // Verify LoPnAtBlockerDbcHz stays physically close to LO phase noise (not +40 dB higher than worst individual LO!)
        double maxSingleLoPn = snap.PhaseNoiseRows.Max(r => r.Result.LoPnAtBlockerDbcHz);
        TestHarness.Assert(combined.LoPnAtBlockerDbcHz <= maxSingleLoPn + 3.5,
            $"Combined LoPnAtBlockerDbcHz ({combined.LoPnAtBlockerDbcHz:F2}) inflated beyond physical power sum of LOs (max single {maxSingleLoPn:F2})!");

        // Verify LO2 rejection accumulated upstream rejection (so LO2 BlockerRejectionDb >= LO1 BlockerRejectionDb)
        TestHarness.Assert(snap.PhaseNoiseRows[1].Config.BlockerRejectionDb >= snap.PhaseNoiseRows[0].Config.BlockerRejectionDb - 1e-6,
            $"LO2 should accumulate upstream blocker rejection: LO1={snap.PhaseNoiseRows[0].Config.BlockerRejectionDb:F1}, LO2={snap.PhaseNoiseRows[1].Config.BlockerRejectionDb:F1}");
    }

    private static void TestSParamSegmentsAndSfbOutOfBand()
    {
        // 1. All-bypassed stages before Mixer must NOT create a phantom 1.00:1 segment,
        //    and a mixer-first chain's downstream segment must be labeled IF (not RF)!
        var mixerFirstProj = new ChainProject
        {
            Config = new SystemConfig { Name = "Mixer-First Test", CenterFreqMhz = 10000.0, BandwidthMhz = 100.0 },
            Stages =
            [
                new Stage { Id = "byp-amp", Name = "Bypassed LNA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 1.5, Bypassed = true },
                new Stage
                {
                    Id = "mx1", Name = "First Mixer", Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.5,
                    Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 11000.0, TargetIfMhz = 1000.0, AutoTrackLo = true }
                },
                new Stage { Id = "if-amp", Name = "IF Amp", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 3.0, VswrIn = 1.5, VswrOut = 1.5 }
            ]
        };
        var ev = CascadeEngine.EvaluateChain(mixerFirstProj);
        var segs = SParamEngine.DetectSegments(mixerFirstProj, ev);
        TestHarness.Assert(segs.Count == 1, $"Expected exactly 1 active S-Param segment (bypassed pre-mixer skipped), got {segs.Count}");
        TestHarness.Assert(segs[0].Label.Contains("IF", StringComparison.Ordinal),
            $"Post-mixer segment in mixer-first chain must be labeled IF, got '{segs[0].Label}'");

        // 2. Out-of-band AutoSelectByFreq SFB must pick nearest enabled band-edge channel instead of stale ActiveChannel
        var sfb = FilterBankSpec.DefaultBroadband4Band();
        sfb.AutoSelectByFreq = true;
        sfb.ActiveChannel = 0; // stale CH1 (2-4 GHz)
        var resolvedHigh = sfb.Resolve(19500.0); // 1.5 GHz above CH4 (12-18 GHz), 15.5 GHz above CH1!
        TestHarness.Assert(resolvedHigh.Index == 3 && resolvedHigh.OutOfBand,
            $"Out-of-band 19.5 GHz should select nearest channel CH4 (idx 3), got idx={resolvedHigh.Index}");

        // 3. SFB GD sweep across band-switching edge (4000 MHz boundary between CH1 2-4G & CH2 4-8G) must NOT spike to thousands of ns
        var sfbProj = new ChainProject
        {
            Config = new SystemConfig { Name = "SFB GD Clamp", CenterFreqMhz = 5000.0, BandwidthMhz = 500.0 },
            Stages =
            [
                new Stage
                {
                    Id = "sfb1", Name = "Preselector", Kind = StageKind.SwitchFilterBank,
                    GainDb = -4.0, NfDb = 4.0, FilterBank = FilterBankSpec.DefaultBroadband4Band()
                }
            ]
        };
        var sfbEv = CascadeEngine.EvaluateChain(sfbProj);
        var swp = SParamEngine.SweepSParameters(sfbProj, sfbEv, new Dictionary<string, Touchstone2Port>(), segment: null, fStartMhz: 2500.0, fStopMhz: 7500.0, numPoints: 101);
        double maxAbsGd = swp.Points.Max(p => Math.Abs(p.GroupDelayNs));
        TestHarness.Assert(maxAbsGd < 50.0, $"SFB channel boundary caused artificial GD spike: max |GD| = {maxAbsGd:F1} ns");
    }

    private static void TestLowPowerAndVswrConversions()
    {
        // Thermal noise floor (-174 dBm/Hz) and ultra-low RF power (-190 dBm) roundtrip cleanly!
        double mw174 = CascadeEngine.DbmToMw(-174.0);
        TestHarness.AssertNear(CascadeEngine.MwToDbm(mw174), -174.0, 1e-6, "MwToDbm(-174 dBm) roundtrip");
        double w190 = CascadeEngine.DbmToWatts(-190.0);
        TestHarness.AssertNear(CascadeEngine.WattsToDbm(w190), -190.0, 1e-6, "WattsToDbm(-190 dBm) roundtrip");
        double v190 = CascadeEngine.DbmToVrms(-190.0, 50.0);
        TestHarness.AssertNear(CascadeEngine.VrmsToDbm(v190, 50.0), -190.0, 1e-5, "VrmsToDbm(-190 dBm) roundtrip");

        // Perfect VSWR = 1.0 -> 120 dB return loss (not capped at 60 dB)
        double rlPerfect = CascadeEngine.VswrToReturnLossDb(1.0);
        TestHarness.Assert(rlPerfect >= 119.9, $"Perfect VSWR=1.0 should return >=120 dB RL, got {rlPerfect}");
    }

    private static void TestStoragePortabilityAndJsonImport()
    {
        string tmp = CreateWorkTempDir("port");
        try
        {
            // 1. Plain JSON library import must drop dangling LibraryAsset entries whose files do not exist
            string dbPath = Path.Combine(tmp, "lib.sqlite");
            var lib = ComponentLibrary.OpenDatabase(dbPath, tmp, migrateLegacyJson: false, seedBuiltins: false);
            string plainJson = Path.Combine(tmp, "import_missing_asset.json");
            File.WriteAllText(plainJson, """
            [
              {
                "id": "custom-missing-asset",
                "vendor": "TestCorp",
                "freq_range": "2-18 GHz",
                "stage": {
                  "id": "st1",
                  "name": "TestAmp",
                  "part_number": "TA-999",
                  "vendor": "TestCorp",
                  "kind": "Amplifier",
                  "gain_db": 18.0,
                  "nf_db": 2.0,
                  "oip3_dbm": 32.0,
                  "op1db_dbm": 20.0
                },
                "assets": [
                  {
                    "id": "ghost-s2p",
                    "kind": "S2p",
                    "display_name": "ghost.s2p",
                    "relative_path": "nonexistent_dir/ghost.s2p",
                    "is_default": true
                  }
                ]
              }
            ]
            """, Encoding.UTF8);
            var (added, updated) = lib.ImportFromFile(plainJson);
            TestHarness.Assert(added == 1 && updated == 0, $"Expected 1 added, got added={added}, updated={updated}");
            var imported = lib.Entries.FirstOrDefault(e => e.Stage.PartNumber == "TA-999");
            TestHarness.Assert(imported != null, "Imported entry missing");
            TestHarness.Assert(imported!.Assets.Count == 0,
                $"Plain JSON import must drop missing-file assets, found {imported.Assets.Count}");

            // 2. ToPortableS2pPath relativizes workspace sample S2P paths AND ResolveStageS2pPath recovers moved samples/ paths
            string samplesDir = WorkspacePaths.EnsureSampleS2pFiles();
            string? anySample = Directory.GetFiles(samplesDir, "*.s2p").FirstOrDefault();
            TestHarness.Assert(anySample != null, "Expected at least one sample S2P file");
            string projDir = Path.Combine(tmp, "nested");
            string portable = ProjectStorage.ToPortableS2pPath(anySample!, projDir);
            TestHarness.Assert(!Path.IsPathRooted(portable),
                $"Sample S2P path must be stored portably (relative), got '{portable}'");
            TestHarness.Assert(portable.StartsWith("samples/", StringComparison.OrdinalIgnoreCase),
                $"Expected samples/ portable relative path, got '{portable}'");
            string? resolvedRel = ProjectStorage.ResolveStageS2pPath(portable, projDir);
            TestHarness.Assert(!string.IsNullOrEmpty(resolvedRel) && File.Exists(resolvedRel),
                $"Portable samples/ path failed to resolve: '{portable}'");
            string fakeMovedAbs = $"Z:\\MovedUsb\\RFPlanner\\samples\\{Path.GetFileName(anySample!)}";
            string? recoveredMoved = ProjectStorage.ResolveStageS2pPath(fakeMovedAbs, projDir);
            TestHarness.Assert(!string.IsNullOrEmpty(recoveredMoved) && File.Exists(recoveredMoved),
                $"Moved portable samples/ path failed recovery: '{fakeMovedAbs}'");
        }
        finally
        {
            TryCleanupDir(tmp);
        }
    }

    private static void TestExportParityAndCompleteness()
    {
        string tmp = CreateWorkTempDir("exp");
        try
        {
            // Chain with:
            // - Active Amp missing OIP3 -> HasIncompleteOip3Data == true
            // - Overloaded Amp -> StatusReason non-empty
            // - Coupled-port 20 dB Directional Coupler -> CouplerMaxGainDb == -20 dB
            // - CustomDiagram with 1 node
            var proj = new ChainProject
            {
                Config = new SystemConfig
                {
                    Name = "Export Parity Audit",
                    CenterFreqMhz = 10000.0,
                    BandwidthMhz = 100.0,
                    InputPowerDbm = -10.0,
                    TargetMinGainDb = 5.0,
                    TargetMinOp1dbDbm = 10.0,
                    TargetMinIip3Dbm = 0.0
                },
                Stages =
                [
                    new Stage
                    {
                        Id = "amp-missing-ip3", Group = "超级无敌超长射频前端分组名称", Name = "LNA-NoIP3", PartNumber = "LNA-X",
                        Kind = StageKind.Amplifier, GainDb = 25.0, NfDb = 2.0, Oip3Dbm = null, Op1dbDbm = 10.0, MaxPinDbm = -15.0
                    },
                    new Stage
                    {
                        Id = "cpl-20", Group = "耦合采样", Name = "Coupler-20", PartNumber = "CPL20",
                        Kind = StageKind.Coupler, CouplerCouplingDb = 20.0, CouplerIsCoupledPort = true, GainDb = -20.0, NfDb = 20.0
                    },
                    new Stage
                    {
                        Id = "mx1", Group = "变频", Name = "Mixer1", PartNumber = "MX-1",
                        Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.5, Oip3Dbm = 20.0, Op1dbDbm = 10.0,
                        Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 11200.0, TargetIfMhz = 1200.0, AutoTrackLo = true }
                    }
                ],
                CustomDiagram = new CustomDiagramDocument
                {
                    Title = "自定义架构验证图",
                    Nodes = [new DiagramNode { Id = "cn1", Title = "LNA", Symbol = DiagramSymbolKind.Lna, X = 120, Y = 140, Width = 100, Height = 56 }]
                }
            };
            var eval = CascadeEngine.EvaluateChain(proj);
            TestHarness.Assert(eval.Summary.HasIncompleteOip3Data, "Expected HasIncompleteOip3Data == true");
            TestHarness.Assert(eval.Stages[0].Status != LevelStatus.Normal && !string.IsNullOrEmpty(eval.Stages[0].StatusReason),
                "Expected stage 0 warning with non-empty StatusReason");

            // 1. Brief SVG width >= 1240 and truncated long group name
            string briefSvg = DiagramExporter.RenderBriefDiagramSvg(proj, eval);
            TestHarness.Assert(briefSvg.Contains("width=\"1240\"") || briefSvg.Contains("width=\"13") || briefSvg.Contains("width=\"14") || briefSvg.Contains("width=\"15"),
                "Brief SVG must have minimum width >= 1240 to prevent KPI clipping");
            TestHarness.Assert(!briefSvg.Contains("超级无敌超长射频前端分组名称", StringComparison.Ordinal)
                && briefSvg.Contains("超级无敌超长射频前…", StringComparison.Ordinal),
                "Brief SVG must truncate long GroupName so it doesn't overlap stage count badge");

            // 2. Excel: Overview annotates (缺 OIP3), Sheet 2 Coupler formula clamps to -20 dB
            string xlsxPath = Path.Combine(tmp, "parity.xlsx");
            ExcelExporter.ExportWorkbookXlsx(xlsxPath, proj, eval);
            using (var zip = ZipFile.OpenRead(xlsxPath))
            {
                using var sr1 = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(), Encoding.UTF8);
                string sheet1 = sr1.ReadToEnd();
                TestHarness.Assert(sheet1.Contains("(缺 OIP3)", StringComparison.Ordinal),
                    "Excel Overview sheet must annotate incomplete OIP3/SFDR KPIs with '(缺 OIP3)'");

                using var sr2 = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open(), Encoding.UTF8);
                string sheet2 = sr2.ReadToEnd();
                TestHarness.Assert(sheet2.Contains("MIN(G6,-20)", StringComparison.Ordinal),
                    "Excel Cascade sheet must clamp Coupled-port Coupler gain formula to MIN(G6,-20)");
            }

            // 3. Word: annotates (缺 OIP3), includes StatusReason, WorstInterfaceLabel, multi-state WarningCount, and CleanWindows
            string docxPath = Path.Combine(tmp, "parity.docx");
            WordReportExporter.ExportProposalDocx(docxPath, proj, eval);
            using (var zip = ZipFile.OpenRead(docxPath))
            {
                using var sr = new StreamReader(zip.GetEntry("word/document.xml")!.Open(), Encoding.UTF8);
                string docXml = sr.ReadToEnd();
                TestHarness.Assert(docXml.Contains("(缺 OIP3)", StringComparison.Ordinal), "Word KPI must annotate '(缺 OIP3)'");
                TestHarness.Assert(docXml.Contains($"告警: {eval.Stages[0].StatusReason}", StringComparison.Ordinal),
                    "Word Cascade stage table must display concrete StatusReason");
                TestHarness.Assert(docXml.Contains("推荐干净中频窗口", StringComparison.Ordinal) || docXml.Contains("当前搜索范围内无完全无杂散窗口", StringComparison.Ordinal),
                    "Word Spur section must include CleanWindows summary");
                TestHarness.Assert(docXml.Contains("1 项", StringComparison.Ordinal),
                    "Word multi-state table must include WarningCount column");
            }

            // 4. HTML: annotates (缺 OIP3), prints visible StatusReason text, and embeds CustomDiagram SVG
            string htmlPath = Path.Combine(tmp, "parity.html");
            ReportExporter.ExportReviewReportHtml(htmlPath, proj, eval);
            string html = File.ReadAllText(htmlPath, Encoding.UTF8);
            TestHarness.Assert(html.Contains("(缺 OIP3)", StringComparison.Ordinal), "HTML KPI must annotate '(缺 OIP3)'");
            string warnReason = eval.Stages[0].StatusReason!;
            TestHarness.Assert(html.Contains($"<span class=\"sub\">{warnReason}", StringComparison.Ordinal)
                || html.Contains(warnReason, StringComparison.Ordinal),
                "HTML stage table must render print-visible StatusReason");
            TestHarness.Assert(html.Contains("自定义架构验证图", StringComparison.Ordinal),
                "HTML report must embed CustomDiagram SVG when nodes are present");
        }
        finally
        {
            TryCleanupDir(tmp);
        }
    }
}
