using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;

namespace RFPlanner.Tests;

internal static class Batch47To49UiCoreTests
{
    public static void RunAll()
    {
        TestHarness.RunTest("ui44_core_mc_result_snapshots_targets", () =>
        {
            var proj = TestHarness.TwoStageGolden(Iip3Method.NonCoherentPower);
            var mcCfg = new MonteCarloConfig
            {
                Iterations = 60,
                Seed = 7,
                TargetMinGainDb = 25.0,
                TargetMaxNfDb = 6.0,
                TargetMinIip3Dbm = 0.0
            };
            var res = MonteCarloEngine.Run(proj, mcCfg);
            mcCfg.TargetMinGainDb = 99.0;
            mcCfg.TargetMaxNfDb = 0.1;
            mcCfg.TargetMinIip3Dbm = 50.0;

            TestHarness.AssertNear(res.TargetMinGainDb ?? double.NaN, 25.0, 1e-9, "TargetMinGainDb snapshot");
            TestHarness.AssertNear(res.TargetMaxNfDb ?? double.NaN, 6.0, 1e-9, "TargetMaxNfDb snapshot");
            TestHarness.AssertNear(res.TargetMinIip3Dbm ?? double.NaN, 0.0, 1e-9, "TargetMinIip3Dbm snapshot");
        });

        TestHarness.RunTest("ui44_core_pin_sweep_extreme_overdrive_stays_finite", () =>
        {
            var proj = new ChainProject
            {
                Config = new SystemConfig { Name = "Limiter Overdrive", CenterFreqMhz = 10000.0, BandwidthMhz = 100.0 },
                Stages = new List<Stage>
                {
                    new() { Id = "lim1", Name = "PIN Limiter", Kind = StageKind.Limiter, GainDb = -1.0, NfDb = 1.0, Op1dbDbm = 10.0, Oip3Dbm = 25.0 },
                    new() { Id = "lna1", Name = "LNA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 2.0, Op1dbDbm = 15.0, Oip3Dbm = 28.0 }
                }
            };
            var pts = CascadeEngine.SweepInputPower(proj, -40.0, 2000.0, 25);
            TestHarness.Assert(pts.Count == 25, "Expected 25 sweep points");
            foreach (var p in pts)
            {
                TestHarness.Assert(double.IsFinite(p.PoutCompressedDbm), $"PoutCompressedDbm non-finite at Pin={p.PinDbm}");
                TestHarness.Assert(p.Im3OutDbm.HasValue && double.IsFinite(p.Im3OutDbm.Value), $"Im3OutDbm non-finite at Pin={p.PinDbm}");
            }
        });

        TestHarness.RunTest("ui44_core_autofit_group_preserves_geometry_and_positive_clearance", () =>
        {
            var doc = new CustomDiagramDocument();
            doc.Groups.Add(new DiagramGroupBox { Id = "g1", Title = "RF Front", AutoFit = true, X = 40, Y = 100, Width = 200, Height = 120 });
            doc.Nodes.Add(new DiagramNode { Id = "n1", Symbol = DiagramSymbolKind.Lna, Title = "LNA", Group = "RF Front", X = 40, Y = 108, Width = 110, Height = 76 });
            CustomDiagramEngine.RefitAutoFitGroups(doc);
            TestHarness.AssertNear(doc.Groups[0].X, 20.0, 1e-6, "AutoFit X");
            TestHarness.AssertNear(doc.Groups[0].Y, 76.0, 1e-6, "AutoFit Y at UI floor 108 clears title >= 76");
        });

        TestHarness.RunTest("ui44_core_custom_diagram_exporter_pa_vga_trunc_and_drawio_rfout", () =>
        {
            var doc = new CustomDiagramDocument { Title = "TX Custom", Subtitle = "Parity Check" };
            doc.Nodes.Add(new DiagramNode { Id = "in1", Symbol = DiagramSymbolKind.RfPort, Title = "RF IN", X = 40, Y = 140, Width = 86, Height = 56 });
            doc.Nodes.Add(new DiagramNode { Id = "pa1", Symbol = DiagramSymbolKind.Pa, Title = "VeryLongPowerAmplifierModuleNameExceedingCardWidth123456", X = 180, Y = 140, Width = 104, Height = 76, FlipHorizontal = true });
            doc.Nodes.Add(new DiagramNode { Id = "vga1", Symbol = DiagramSymbolKind.Vga, Title = "VGA1", X = 320, Y = 140, Width = 104, Height = 76 });
            doc.Nodes.Add(new DiagramNode { Id = "out1", Symbol = DiagramSymbolKind.RfPort, Title = "RF OUT", X = 460, Y = 140, Width = 86, Height = 56 });

            string svg = CustomDiagramExporter.RenderSvg(doc);
            TestHarness.Assert(svg.Contains(">PA</text>", StringComparison.Ordinal), "SVG PA symbol should include PA text");
            TestHarness.Assert(svg.Contains("fill=\"#0284C7\"/>", StringComparison.Ordinal), "SVG VGA symbol should include diagonal arrowhead polygon");
            TestHarness.Assert(svg.Contains("…", StringComparison.Ordinal), "SVG long node title should truncate with ellipsis");
            TestHarness.Assert(!svg.Contains("ExceedingCardWidth123456", StringComparison.Ordinal), "SVG long node title should not overflow untruncated");

            string drawio = CustomDiagramExporter.RenderDrawioXml(doc);
            TestHarness.Assert(drawio.Contains("value=\"RF IN\"") && drawio.Contains("fillColor=#EFF6FF;strokeColor=#3B82F6;fontColor=#1D4ED8;"),
                "Draw.io RF IN port should use input blue styling");
            TestHarness.Assert(drawio.Contains("value=\"RF OUT\"") && drawio.Contains("fillColor=#F0FDF4;strokeColor=#16A34A;fontColor=#15803D;"),
                "Draw.io RF OUT port should use output green styling");
        });
    }
}
