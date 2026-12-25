using System.IO.Compression;
using System.Numerics;
using System.Xml.Linq;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class CorePhysicsTests
{
    public static void RunAll()
    {
        RunTest("golden_friis_and_coherent_iip3_match_matlab_adisimrf", () =>
        {
            var res = CascadeEngine.EvaluateChain(TwoStageGolden(Iip3Method.CoherentVoltage));
            AssertNear(res.Summary.TotalGainDb, 30.0, 1e-6, "Gain");
            AssertNear(res.Summary.TotalNfDb, 3.191607, 1e-4, "NF");
            AssertNear(res.Summary.TotalIip3Dbm!.Value, -1.19331, 1e-3, "IIP3");
        });

        RunTest("golden_noncoherent_rss_iip3_is_less_conservative_than_coherent", () =>
        {
            var coh = CascadeEngine.EvaluateChain(TwoStageGolden(Iip3Method.CoherentVoltage));
            var rss = CascadeEngine.EvaluateChain(TwoStageGolden(Iip3Method.NonCoherentPower));
            AssertNear(rss.Summary.TotalIip3Dbm!.Value, -0.20696, 1e-3, "RSS IIP3");
            Assert(rss.Summary.TotalIip3Dbm.Value > coh.Summary.TotalIip3Dbm!.Value);
        });

        RunTest("golden_iip2_coherent_vs_noncoherent_equal_contributors", () =>
        {
            var p = TwoStageGolden(Iip3Method.CoherentVoltage);
            p.Stages[0].GainDb = 10.0; p.Stages[0].Oip2Dbm = 40.0;
            p.Stages[1].GainDb = 0.0; p.Stages[1].Oip2Dbm = 40.0;

            var rCoh = CascadeEngine.EvaluateChain(p);
            AssertNear(rCoh.Summary.TotalIip2Dbm!.Value, 23.9794, 1e-3, "Coherent IIP2");

            p.Config.Iip3Method = Iip3Method.NonCoherentPower;
            var rNon = CascadeEngine.EvaluateChain(p);
            AssertNear(rNon.Summary.TotalIip2Dbm!.Value, 26.9897, 1e-3, "NonCoherent IIP2");
        });

        RunTest("golden_mixer_dsb_to_ssb_adds_3db_image_noise", () =>
        {
            var p = Presets.Broadband2To18GHzRx();
            p.Stages.RemoveAll(s => s.Kind != StageKind.Mixer);
            p.Stages[0].Mixer!.NfMode = MixerNfMode.Ssb;
            var rSsb = CascadeEngine.EvaluateChain(p);
            p.Stages[0].Mixer!.NfMode = MixerNfMode.DsbToSsb;
            var rDsb = CascadeEngine.EvaluateChain(p);
            AssertNear(rDsb.Summary.TotalNfDb - rSsb.Summary.TotalNfDb, 3.0103, 1e-3, "DSB->SSB delta");
        });

        RunTest("golden_passive_loss_scales_with_physical_temperature", () =>
        {
            var p = TwoStageGolden(Iip3Method.CoherentVoltage);
            var att = Stage.DefaultForKind(StageKind.Attenuator, "a1");
            att.GainDb = -10.0; att.NfDb = 10.0;
            p.Stages = new List<Stage> { att };
            p.Config.TemperatureK = CascadeEngine.T0Kelvin;
            AssertNear(CascadeEngine.EvaluateChain(p).Summary.TotalNfDb, 10.0, 1e-4, "290K NF");

            p.Config.TemperatureK = 2.0 * CascadeEngine.T0Kelvin;
            AssertNear(CascadeEngine.EvaluateChain(p).Summary.TotalNfDb, 12.7875, 1e-3, "580K NF");
        });

        RunTest("multi_state_override_changes_gain_and_frequency", () =>
        {
            var p = Presets.Broadband2To18GHzRx();
            var nom = CascadeEngine.EvaluateChain(p);
            AssertNear(nom.Summary.FinalFreqMhz, 1200.0, 1e-6, "IF1");
            p.ActiveState = 1;
            var hg = CascadeEngine.EvaluateChain(p);
            AssertNear(hg.Summary.TotalGainDb - nom.Summary.TotalGainDb, 4.0, 1e-6, "HG delta");
        });

        RunTest("golden_19_stage_dual_conversion_tracks_two_ifs", () =>
        {
            var p = Presets.DualConversion20StageRx();
            Assert(p.Stages.Count == 19 && p.States.Count == 4);
            var nom = CascadeEngine.EvaluateChain(p);
            AssertNear(nom.Stages[11].FreqOutMhz, 3600.0, 1e-6, "IF1");
            AssertNear(nom.Stages[15].FreqOutMhz, 400.0, 1e-6, "IF2");
            AssertNear(nom.Summary.FinalFreqMhz, 400.0, 1e-6, "Final IF");
            AssertNear(nom.Summary.TotalGainDb, 26.4, 1e-4, "19-stage Gain");

            var hg = CascadeEngine.EvaluateState(p, 1);
            AssertNear(hg.Summary.TotalGainDb - nom.Summary.TotalGainDb, 10.0, 1e-4, "HG +10dB");
            Assert(hg.Summary.TotalNfDb < nom.Summary.TotalNfDb);

            var strong = CascadeEngine.EvaluateState(p, 2);
            AssertNear(strong.Summary.TotalGainDb - nom.Summary.TotalGainDb, -34.0, 1e-4, "Strong -34dB");
            Assert(strong.Summary.TotalIip3Dbm!.Value > nom.Summary.TotalIip3Dbm!.Value);

            var hot = CascadeEngine.EvaluateState(p, 3);
            AssertNear(hot.Summary.TotalGainDb - nom.Summary.TotalGainDb, -4.7, 1e-4, "Hot -4.7dB");
            Assert(hot.Summary.TotalNfDb > nom.Summary.TotalNfDb + 0.5);
        });

        RunTest("bottleneck_contributions_sum_to_100_and_pin_sweep_compresses_at_ip1db", () =>
        {
            var p = Presets.DualConversion20StageRx();
            var nom = CascadeEngine.EvaluateChain(p);
            AssertNear(nom.Stages.Sum(s => s.NfContributionPct), 100.0, 1e-4, "NF% sum");
            AssertNear(nom.Stages.Sum(s => s.Iip3ContributionPct), 100.0, 1e-4, "IIP3% sum");
            Assert(CascadeEngine.EvaluateAllStates(p).Count == p.States.Count);

            double ip1 = nom.Summary.TotalIp1dbDbm!.Value;
            var pts = CascadeEngine.SweepInputPower(p, ip1 - 20.0, ip1 + 20.0, 41);
            AssertNear(pts[20].PinDbm, ip1, 1e-6, "mid pin");
            AssertNear(pts[20].PoutLinearDbm - pts[20].PoutCompressedDbm, 1.0, 0.02, "1dB compression at IP1dB");

            // Equal start/stop check
            var eqPts = CascadeEngine.SweepInputPower(p, -30.0, -30.0, 5);
            Assert(eqPts.All(pt => Math.Abs(pt.PinDbm - (-30.0)) < 1e-9), "equal start/stop must not widen");
        });

        RunTest("drag_reorder_target_matches_half_card_semantics_without_oscillation", () =>
        {
            Assert(CascadeEngine.NormalizeDragReorderTarget(0, 1, true, 4) == 0);
            Assert(CascadeEngine.NormalizeDragReorderTarget(0, 1, false, 4) == 1);
            Assert(CascadeEngine.NormalizeDragReorderTarget(1, 1, true, 4) == 1);
            Assert(CascadeEngine.NormalizeDragReorderTarget(1, 1, false, 4) == 1);
            Assert(CascadeEngine.NormalizeDragReorderTarget(0, 3, true, 4) == 2);
            Assert(CascadeEngine.NormalizeDragReorderTarget(0, 3, false, 4) == 3);
            Assert(CascadeEngine.NormalizeDragReorderTarget(3, 2, false, 4) == 3);
            Assert(CascadeEngine.NormalizeDragReorderTarget(3, 2, true, 4) == 2);
            Assert(CascadeEngine.NormalizeDragReorderTarget(3, 0, false, 4) == 1);
            Assert(CascadeEngine.NormalizeDragReorderTarget(3, 0, true, 4) == 0);
            Assert(CascadeEngine.NormalizeDragReorderTarget(0, 0, true, 0) == 0);
        });

        RunTest("spur_detects_2x2_half_if_and_rejects_impossible_lo_targets", () =>
        {
            var cfg = new SpurAnalysisConfig
            {
                RfStartMhz = 9800.0, RfStopMhz = 10800.0, IfCenterMhz = 1200.0, IfBwMhz = 500.0,
                LoFreqMhz = 11200.0, LoDriveDbm = 13.0, RfInputDbm = -30.0, ConversionGainDb = -8.0,
                Mode = MixerMode.HighSideDown, MaxM = 5, MaxN = 5, MinDbcThreshold = -110.0, RfFilterRejectionDb = 0.0
            };
            var res = SpurEngine.AnalyzeSpurs(cfg);
            Assert(res.InBandSpurs.Any(s => s.M == 2 && s.N == -2), "missing 2*fRF - 2*fLO half-IF spur");

            Assert(SpurEngine.ComputeLoForTargetIf(10000.0, 1200.0, MixerMode.HighSideDown) == 11200.0);
            Assert(SpurEngine.ComputeLoForTargetIf(10000.0, 1200.0, MixerMode.LowSideDown) == 8800.0);
            Assert(SpurEngine.ComputeLoForTargetIf(10000.0, 12000.0, MixerMode.LowSideDown) == null);
            Assert(SpurEngine.ComputeLoForTargetIf(10000.0, 1200.0, MixerMode.UpConvert) == null);
            Assert(SpurEngine.ComputeLoForTargetIf(1000.0, 3500.0, MixerMode.UpConvert) == 2500.0);
        });

        RunTest("sparam_touchstone_parser_and_t_matrix_cascade_and_active_state_s2p_delta", () =>
        {
            string s2pDir = WorkspacePaths.EnsureSampleS2pFiles();
            var ts = ProjectStorage.LoadTouchstoneFile(Path.Combine(s2pDir, "LNA_2_18GHz_sample.s2p"));
            Assert(ts.Points.Count == 9);
            AssertNear(S2pPoint.ComplexDb(ts.SampleAt(10000.0).S21), 19.1, 0.05, "LNA S21 @ 10GHz");

            var att = new S2pPoint(1000.0, Complex.Zero, new Complex(Math.Pow(10.0, -3.0 / 20.0), 0.0), new Complex(Math.Pow(10.0, -3.0 / 20.0), 0.0), Complex.Zero);
            var cas = SParamEngine.CascadeTwoS2p(att, att);
            AssertNear(S2pPoint.ComplexDb(cas.S21), -6.0, 1e-6, "Two 3dB attenuators");

            var p20 = Presets.DualConversion20StageRx();
            var ev20 = CascadeEngine.EvaluateChain(p20);
            var segs = SParamEngine.DetectSegments(p20, ev20);
            Assert(segs.Count == 3, $"expected 3 segments, got {segs.Count}");

            // Verify active-state gain delta scales imported .s2p!
            var p = Presets.Broadband2To18GHzRx();
            var map = new Dictionary<string, Touchstone2Port> { ["s3"] = ts };
            var evNom = CascadeEngine.EvaluateChain(p);
            var segNom = SParamEngine.DetectSegments(p, evNom)[0];
            var swNom = SParamEngine.SweepSParameters(p, evNom, map, segNom, 9500.0, 10500.0, 21);

            p.ActiveState = 3; // Hot corner: s3 has -1.5 dB gain delta
            var evHot = CascadeEngine.EvaluateChain(p);
            var segHot = SParamEngine.DetectSegments(p, evHot)[0];
            var swHot = SParamEngine.SweepSParameters(p, evHot, map, segHot, 9500.0, 10500.0, 21);
            AssertNear(swHot.Points[10].S21Db - swNom.Points[10].S21Db, -1.5, 0.25, "Hot S2P gain droop");
        });

        RunTest("phase_noise_analytical_integral_multiplier_and_dual_lo", () =>
        {
            var cfg = new PhaseNoiseConfig
            {
                CarrierFreqMhz = 1000.0, MultiplierN = 1.0, IntStartHz = 1_000.0, IntStopHz = 101_000.0,
                BlockerPowerDbm = -30.0, BlockerOffsetKhz = 100.0, BlockerRejectionDb = 0.0,
                SignalBwMhz = 1.0, ThermalMdsDbm = -110.0,
                Profile = new List<PhaseNoisePoint> { new(100.0, -100.0), new(10_000_000.0, -100.0) }
            };
            var res = PhaseNoiseEngine.Evaluate(cfg);
            AssertNear(res.IntegratedDbc, -46.9897, 0.05, "Integrated DBC");
            AssertNear(res.RmsPhaseDeg, 0.2562, 0.01, "RMS phase deg");
            AssertNear(res.DesensitizationDb, 40.0, 0.01, "Desense");

            var lo = PhaseNoiseConfig.DefaultBroadbandLo(13600.0, 200.0, -84.0);
            var single = PhaseNoiseEngine.Evaluate(lo);
            var dual = PhaseNoiseEngine.EvaluateCombined(lo, lo);
            AssertNear(dual.IntegratedDbc - single.IntegratedDbc, 3.0103, 0.05, "Dual LO +3dB");

            lo.MultiplierN = 2.0;
            var mult2 = PhaseNoiseEngine.Evaluate(lo);
            AssertNear(mult2.IntegratedDbc - single.IntegratedDbc, 6.0206, 0.05, "2x Multiplier +6dB");
        });

        RunTest("monte_carlo_parallel_stats_and_tornado_sum_to_100", () =>
        {
            var proj = Presets.Broadband2To18GHzRx();
            var res = MonteCarloEngine.Run(proj, new MonteCarloConfig { Iterations = 2000 });
            Assert(res.Iterations == 2000);
            Assert(res.Gain.StdDev > 0.0);
            Assert(res.Gain.Min >= res.Gain.WorstCaseLow - 1.5);
            Assert(res.Gain.Max <= res.Gain.WorstCaseHigh + 1.5);
            AssertNear(res.Gain.Mean, res.Gain.Nominal, 0.5, "MC Mean vs Nom");
            AssertNear(res.Sensitivities.Sum(s => s.NfSharePct), 100.0, 1e-3, "Tornado NF% sum");
        });

        RunTest("json_schema_compatible_with_existing_library_and_project_roundtrip", () =>
        {
            var lib = ComponentLibrary.LoadOrInit();
            Assert(lib.Entries.Count >= 28, $"expected >= 28 entries covering all 11 RF kinds, got {lib.Entries.Count}");
            Assert(lib.Entries.Any(e => e.Stage.PartNumber == "HMC902LP3E"));
            foreach (StageKind kind in Enum.GetValues<StageKind>())
            {
                Assert(lib.Entries.Any(e => e.Stage.Kind == kind), $"Library missing built-in entries for {kind}");
            }

            var p = Presets.DualConversion20StageRx();
            string tmp = Path.Combine(WorkspacePaths.ExportsDir(), ".test_roundtrip.rfp.json");
            try
            {
                ProjectStorage.SaveProject(tmp, p);
                var loaded = ProjectStorage.LoadProject(tmp);
                Assert(loaded.Stages.Count == 19 && loaded.States.Count == 4);
                AssertNear(CascadeEngine.EvaluateChain(loaded).Summary.TotalGainDb, 26.4, 1e-4, "Roundtrip gain");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        });

        RunTest("svg_drawio_and_html_report_boundary_stage_counts", () =>
        {
            var baseProj = Presets.DualConversion20StageRx();
            foreach (int count in new[] { 0, 1, 7, 8, 14, 15, 20, 21, 22 })
            {
                var proj = baseProj.Clone();
                if (count <= proj.Stages.Count) proj.Stages.RemoveRange(count, proj.Stages.Count - count);
                else while (proj.Stages.Count < count) proj.Stages.Add(Stage.DefaultForKind(StageKind.Amplifier, $"extra-{proj.Stages.Count + 1}"));

                var eval = CascadeEngine.EvaluateChain(proj);
                string svg = DiagramExporter.RenderDetailedDiagramSvg(proj, eval);
                Assert(svg.StartsWith("<svg"), $"svg start failed for {count}");
                if (count == 0) Assert(svg.Contains("0 级空链路"));
                else if (count <= 8) Assert(!svg.Contains("自动分"));
                else
                {
                    int expectedRows = (count + 6) / 7;
                    int expectedHeight = 154 + expectedRows * 294;
                    Assert(!svg.Contains("自动分"), "Detailed SVG must not show internal layout wrap text");
                    Assert(svg.Contains($"height=\"{expectedHeight}\""), $"wrong multi-row SVG height for {count}");
                    Assert(svg.Contains("至 S8") && svg.Contains("接 S7"));
                }

                string drawio = DiagramExporter.RenderDrawioXml(proj, eval, true);
                Assert(drawio.Contains("<mxfile"), $"drawio failed for {count}");
                if (count >= 22) Assert(drawio.Contains("pageHeight=\"884\""), "22-stage drawio height mismatch");
            }

            // Verify HTML report export with dynamic section numbering & no broken "— dBm"
            string reportPath = Path.Combine(WorkspacePaths.ExportsDir(), "csharp_test_report.html");
            try
            {
                var matrix = Presets.RfFrontendMatrix();
                ReportExporter.ExportReviewReportHtml(reportPath, matrix, CascadeEngine.EvaluateChain(matrix));
                string html = File.ReadAllText(reportPath);
                Assert(html.Contains("统计容差、蒙特卡洛良率与敏感度分析"), "Matrix report should contain Monte Carlo section");
                Assert(!html.Contains("频率规划与带内杂散分析"), "Matrix report without mixer should omit spur section");
                Assert(html.Contains("聚合 BOM 物料与 SWaP-C"), "Report should include BOM & SWaP-C section");
                Assert(!html.Contains("— dBm"), "Report must not render '— dBm'");
            }
            finally
            {
                if (File.Exists(reportPath)) File.Delete(reportPath);
            }
        });
    }
}
