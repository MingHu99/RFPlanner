using System.IO;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class Cycle6CoreAndExporterTests
{
    public static void RunAll()
    {
        RunTest("c6_html_report_incomplete_oip3_mc_breakdown_parity_with_word", () =>
        {
            var proj = new ChainProject
            {
                Config = new SystemConfig
                {
                    Name = "Incomplete OIP3 Parity",
                    CenterFreqMhz = 2400.0,
                    BandwidthMhz = 20.0,
                    InputPowerDbm = -60.0,
                    TargetMinGainDb = 15.0,
                    TargetMaxNfDb = 6.5,
                    TargetMinIip3Dbm = -10.0
                },
                Stages =
                [
                    new Stage { Id = "a1", Name = "LNA", PartNumber = "LNA-X", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 2.0, Oip3Dbm = null, Op1dbDbm = 15.0 }
                ]
            };
            var ev = CascadeEngine.EvaluateChain(proj);
            var mcCfg = new MonteCarloConfig { Iterations = 100, Seed = 42, TargetMinGainDb = 15.0, TargetMaxNfDb = 6.5, TargetMinIip3Dbm = -10.0 };
            var mc = MonteCarloEngine.Run(proj, mcCfg);
            Assert(mc.HasIncompleteOip3 && !mc.Iip3Available, "Expected HasIncompleteOip3=true, Iip3Available=false");
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c6_html_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                string htmlPath = Path.Combine(dir, "report.html");
                ReportExporter.ExportReviewReportHtml(htmlPath, proj, ev, s2pMap: null, mcConfig: mcCfg);
                string html = File.ReadAllText(htmlPath);
                Assert(html.Contains("IIP3 0.0% (缺 OIP3)", StringComparison.Ordinal),
                    "HTML report MC breakdown must include 'IIP3 0.0% (缺 OIP3)' matching Word report");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });

        RunTest("c6_partial_bandstop_no_phantom_shoulder_rejection_and_touchstone_nonfinite_r", () =>
        {
            // Partial BandStop (missing Stop) must return 0.0 dB in EvaluatePreselectorRejectionAt
            var partialBsf = new Stage
            {
                Id = "bsf1", Name = "PartialBSF", Kind = StageKind.Filter, FilterType = FilterType.BandStop,
                GainDb = -1.5, NfDb = 1.5,
                FilterPassbandStartMhz = 11000.0, FilterPassbandStopMhz = null,
                FilterBsfPassLowMhz = 10000.0, FilterRejectionDb = 45.0
            };
            double rj = SParamEngine.EvaluatePreselectorRejectionAt(partialBsf, 10000.0, 10800.0);
            AssertNear(rj, 0.0, 1e-9, "Partial BandStop filter must not credit phantom shoulder rejection");

            // Touchstone option line 'R Infinity' must be rejected/ignored, preserving finite 50-ohm renormalization
            string s2pInfR = """
                # GHz S MA R Infinity
                1.0 0.1 0 0.8 0 0.8 0 0.1 0
                2.0 0.1 0 0.8 0 0.8 0 0.1 0
                """;
            var ts = Touchstone2Port.Parse("inf_r.s2p", s2pInfR);
            Assert(ts.Points.Count == 2, "Expected 2 S2P points");
            Assert(double.IsFinite(ts.Points[0].S21.Real) && double.IsFinite(ts.Points[0].S11.Real),
                "Non-finite option line R must not produce NaN S-parameters");
            AssertNear(ts.Points[0].S21.Magnitude, 0.8, 1e-6, "S21 magnitude should remain valid 50-ohm value");
        });

        RunTest("c6_diagram_exporter_sub_mhz_frequency_precision_and_conversion_label", () =>
        {
            var proj = new ChainProject
            {
                Config = new SystemConfig { Name = "455kHz IF", CenterFreqMhz = 0.855, BandwidthMhz = 0.01 },
                Stages =
                [
                    new Stage
                    {
                        Id = "m1", Group = "变频", Name = "Mixer", Kind = StageKind.Mixer,
                        GainDb = -7.0, NfDb = 7.0,
                        Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 1.310, TargetIfMhz = 0.455 }
                    }
                ]
            };
            var ev = CascadeEngine.EvaluateChain(proj);
            string briefSvg = DiagramExporter.RenderBriefDiagramSvg(proj, ev);
            string detSvg = DiagramExporter.RenderDetailedDiagramSvg(proj, ev);
            Assert(briefSvg.Contains("0.455 MHz", StringComparison.Ordinal) && briefSvg.Contains("0.855 MHz→0.455 MHz", StringComparison.Ordinal),
                "Brief SVG must preserve sub-MHz frequencies and <1 MHz conversion arrow");
            Assert(!briefSvg.Contains(">0 MHz<", StringComparison.Ordinal), "Brief SVG must never round sub-MHz freq to '0 MHz'");
            Assert(detSvg.Contains("0.455 MHz", StringComparison.Ordinal), "Detailed SVG must preserve 0.455 MHz");
        });

        RunTest("c6_phase_noise_sample_base_excludes_multiplier_and_mc_cpk_finite_guard", () =>
        {
            var pn = new PhaseNoiseConfig
            {
                MultiplierN = 4.0,
                Profile =
                [
                    new PhaseNoisePoint { OffsetHz = 10.0, DbcHz = -70.0 },
                    new PhaseNoisePoint { OffsetHz = 1000.0, DbcHz = -110.0 }
                ]
            };
            double base100 = pn.SampleBaseDbcHz(100.0);
            double mult100 = pn.SampleDbcHz(100.0);
            AssertNear(base100, -90.0, 1e-6, "SampleBaseDbcHz must interpolate pre-multiplier profile (-90 dBc/Hz)");
            AssertNear(mult100, -90.0 + 20.0 * Math.Log10(4.0), 1e-6, "SampleDbcHz must add +20*log10(N)");

            // Extreme target 1e308 must NOT overflow Cpk to Infinity
            var proj = TwoStageGolden(Iip3Method.CoherentVoltage);
            var mc = MonteCarloEngine.Run(proj, new MonteCarloConfig
            {
                Iterations = 80,
                Seed = 7,
                TargetMaxNfDb = 1e308,
                TargetMinGainDb = -1e308
            });
            Assert(!mc.Nf.Cpk.HasValue || double.IsFinite(mc.Nf.Cpk.Value), $"NF Cpk must never be Infinity, got {mc.Nf.Cpk}");
            Assert(!mc.Gain.Cpk.HasValue || double.IsFinite(mc.Gain.Cpk.Value), $"Gain Cpk must never be Infinity, got {mc.Gain.Cpk}");
        });

        RunTest("c6_commercial_seeds_and_presets_engineering_accuracy", () =>
        {
            var d20 = Presets.DualConversion20StageRx();
            var m1 = d20.Stages.First(s => s.Id == "d12").Mixer!;
            var m2 = d20.Stages.First(s => s.Id == "d16").Mixer!;
            AssertNear(m1.TargetIfMhz, 3600.0, 1e-6, "DualConversion20StageRx mix1 TargetIfMhz");
            AssertNear(m2.TargetIfMhz, 400.0, 1e-6, "DualConversion20StageRx mix2 TargetIfMhz");
            AssertNear(Presets.RfFrontendMatrix().Config.CenterFreqMhz, 10000.0, 1e-6, "RfFrontendMatrix CenterFreqMhz (2-18 GHz midpoint)");
            AssertNear(Presets.Broadband2To18GHzRx().Stages.First(s => s.Id == "s4").EqualizerSlopeDb, 4.0, 1e-6, "EQY-4-24+ slope");

            var seeds = ComponentLibrary.BuiltinBroadbandCatalog().Entries;
            Assert(!seeds.Any(e => e.Stage.PartNumber is "CMD297P34" or "QPA2212" or "HMC-C019"),
                "Mismatched commercial part numbers CMD297P34/QPA2212/HMC-C019 must be replaced in builtin catalog");
            var ltc5552 = seeds.First(e => e.Stage.PartNumber == "LTC5552");
            var ltc5548 = seeds.First(e => e.Stage.PartNumber == "LTC5548");
            AssertNear(ltc5552.Stage.Mixer!.LoDriveDbm, 0.0, 1e-9, "LTC5552 buffered LO drive must be 0 dBm");
            AssertNear(ltc5548.Stage.Mixer!.LoDriveDbm, 0.0, 1e-9, "LTC5548 buffered LO drive must be 0 dBm");
        });
    }
}
