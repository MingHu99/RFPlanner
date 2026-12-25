using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Tests;

/// <summary>
/// 100% silent headless Desktop regression tests covering Cycle 4 (Batches 22-24).
/// ZERO foreground windows; zero C: temp files.
/// </summary>
internal static class Batch22To24DesktopCycle4Tests
{
    private static T? FindNamed<T>(FrameworkElement root, string name) where T : class =>
        root.FindName(name) as T;

    private static void LayoutHeadless(FrameworkElement fe, double width, double height)
    {
        fe.Width = width;
        fe.Height = height;
        fe.Measure(new Size(width, height));
        fe.Arrange(new Rect(0, 0, width, height));
        fe.UpdateLayout();
    }

    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("c4_p102_inline_filter_gain_edit_does_not_double_apply_stopband_rejection", app =>
        {
            app.LoadPreset(3);
            app.Project.Config.CenterFreqMhz = 5000.0;
            app.Project.Stages = new List<Stage>
            {
                new()
                {
                    Id = "flt-oob", Group = "FE", Name = "阻带滤", PartNumber = "FLT-40",
                    Kind = StageKind.Filter, FilterType = FilterType.BandPass,
                    GainDb = -2.0, NfDb = 2.0,
                    FilterApplyOutOfBandRejection = true,
                    FilterStopbandBands = new List<FilterStopbandSpec>
                    {
                        new() { FreqStartMhz = 4000.0, FreqStopMhz = 6000.0, RejectionDb = 40.0 }
                    }
                }
            };
            app.MarkChanged();

            var evBefore = app.GetCachedEval();
            assert(Math.Abs(evBefore.Stages[0].StageGainDb - (-42.0)) < 1e-4,
                $"Expected initial effective gain -42 dB, got {evBefore.Stages[0].StageGainDb}");

            // Nominal state inline edit from -42 dB -> -43 dB must result in effective -43 dB (NOT -83 dB!)
            assert(app.SetStageGainInline(0, -43.0), "Inline filter gain edit should succeed");
            var evAfter = app.GetCachedEval();
            assert(Math.Abs(evAfter.Stages[0].StageGainDb - (-43.0)) < 1e-4,
                $"Expected effective gain -43.0 dB after nominal inline edit, got {evAfter.Stages[0].StageGainDb} dB");
            assert(Math.Abs(app.Project.Stages[0].GainDb - (-3.0)) < 1e-4,
                $"Expected nominal insertion loss -3.0 dB, got {app.Project.Stages[0].GainDb} dB");

            // Non-nominal state inline edit from -43 dB -> -45 dB must also result in effective -45 dB
            app.AddOperatingState();
            assert(app.SetStageGainInline(0, -45.0), "Non-nominal inline filter gain edit should succeed");
            var evState = app.GetCachedEval();
            assert(Math.Abs(evState.Stages[0].StageGainDb - (-45.0)) < 1e-4,
                $"Expected effective gain -45.0 dB in non-nominal state, got {evState.Stages[0].StageGainDb} dB");
        });

        check("c4_p103_phasenoise_view_edits_by_offset_frequency_not_list_index", app =>
        {
            var prof = app.GetPhaseNoiseProfile(0);
            prof.Profile = new List<PhaseNoisePoint>
            {
                new(1_000.0, -94.0),
                new(100.0, -78.0),
                new(10_000.0, -110.0),
                new(100_000.0, -125.0),
                new(1_000_000.0, -140.0),
                new(10_000_000.0, -150.0)
            };
            app.MarkChanged();

            var view = new PhaseNoiseView(app);
            LayoutHeadless(view, 1280, 760);
            view.Refresh();

            var pn100Box = FindNamed<TextBox>(view, "Pn100Box")!;
            var pn1kBox = FindNamed<TextBox>(view, "Pn1kBox")!;
            assert(pn100Box.Text == "-78", $"Expected Pn100Box to show 100 Hz value '-78', got '{pn100Box.Text}'");
            assert(pn1kBox.Text == "-94", $"Expected Pn1kBox to show 1 kHz value '-94', got '{pn1kBox.Text}'");

            // Edit 100 Hz box to -85 -> must update 100 Hz point, leaving 1 kHz untouched at -94
            pn100Box.Text = "-85";
            var updatedProf = app.GetPhaseNoiseProfile(0).Profile;
            double v100 = updatedProf.First(p => Math.Abs(p.OffsetHz - 100.0) < 1.0).DbcHz;
            double v1k = updatedProf.First(p => Math.Abs(p.OffsetHz - 1_000.0) < 1.0).DbcHz;
            assert(Math.Abs(v100 - (-85.0)) < 1e-6, $"100 Hz point should be -85, got {v100}");
            assert(Math.Abs(v1k - (-94.0)) < 1e-6, $"1 kHz point must stay -94, got {v1k}");
        });

        check("c4_p206_montecarlo_and_cascade_views_flag_incomplete_oip3_and_op1db", app =>
        {
            app.LoadPreset(3);
            app.Project.Stages = new List<Stage>
            {
                new()
                {
                    Id = "amp-missing", Group = "RF", Name = "缺参放大", PartNumber = "AMP-M",
                    Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 2.5,
                    Oip3Dbm = null, Op1dbDbm = null, GainTolDb = 0.5, NfTolDb = 0.2
                }
            };
            app.Project.Config.TargetMinIip3Dbm = -10.0;
            app.MarkChanged();

            // 1. MonteCarloView must NOT display "理想线性" when HasIncompleteOip3 is true
            app.McConfig.Iterations = 200;
            app.ActiveMcMetric = McMetric.Iip3;
            app.RunMonteCarloNow();
            var mcView = new MonteCarloView(app);
            LayoutHeadless(mcView, 1280, 760);
            mcView.Refresh();

            var mcMeanVal = FindNamed<TextBlock>(mcView, "McMeanVal")!;
            var mcYieldSub = FindNamed<TextBlock>(mcView, "McYieldSub")!;
            assert(mcMeanVal.Text.Contains("缺 OIP3", StringComparison.Ordinal) && !mcMeanVal.Text.Contains("理想线性", StringComparison.Ordinal),
                $"MonteCarloView must report missing OIP3, got '{mcMeanVal.Text}'");
            assert(mcYieldSub.Text.Contains("IP3", StringComparison.Ordinal) && mcYieldSub.Text.Contains("缺OIP3", StringComparison.Ordinal),
                $"MonteCarloView yield breakdown must expose failed IIP3, got '{mcYieldSub.Text}'");

            // 2. CascadeView Top KPI Ribbon & Summary must NOT claim "全级理想线性" or "全级线性无压缩"
            var casView = new CascadeView(app);
            LayoutHeadless(casView, 1280, 760);
            casView.Refresh();
            var allTexts = findTextBlocks(casView).Select(tb => tb.Text).ToList();
            assert(!allTexts.Any(t => t.Contains("全级理想线性", StringComparison.Ordinal) || t.Contains("全级线性无压缩", StringComparison.Ordinal)),
                "CascadeView must NOT claim ideal linearity/no-compression when active stages lack OIP3/OP1dB");
            assert(allTexts.Any(t => t.Contains("缺 OIP3", StringComparison.Ordinal)) && allTexts.Any(t => t.Contains("缺 OP1dB", StringComparison.Ordinal)),
                "CascadeView must flag missing OIP3 and OP1dB in Summary & KPI Ribbon");
        });

        check("c4_custom_diagram_cancel_restores_group_and_middle_node_wire_hittest", _ =>
        {
            var doc = CustomDiagramEngine.CreateBlank("CancelTest");
            doc.Groups.Add(new DiagramGroupBox { Id = "g1", Title = "前端", X = 40, Y = 80, Width = 240, Height = 160, AutoFit = true });
            doc.Nodes.Add(new DiagramNode { Id = "n1", Symbol = DiagramSymbolKind.Lna, Title = "N1", Group = "前端", X = 80, Y = 110, Width = 100, Height = 60 });
            doc.Nodes.Add(new DiagramNode { Id = "n2", Symbol = DiagramSymbolKind.Bpf, Title = "N2", X = 260, Y = 110, Width = 100, Height = 60 });
            doc.Nodes.Add(new DiagramNode { Id = "n3", Symbol = DiagramSymbolKind.Pa, Title = "N3", X = 440, Y = 110, Width = 100, Height = 60 });
            doc.Wires.Add(new DiagramWire { Id = "w1", FromNodeId = "n2", FromPort = DiagramPortSide.Right, ToNodeId = "n3", ToPort = DiagramPortSide.Left });

            var canvas = new CustomDiagramCanvas();
            canvas.SetDocument(doc);
            LayoutHeadless(canvas, 900, 500);

            // Replace middle node n2 with n2_new (same count, same first & last) -> HitTestWire must still resolve fresh lookup
            var hitWireMi = typeof(CustomDiagramCanvas).GetMethod("HitTestWire", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var hitBefore = (DiagramWire?)hitWireMi.Invoke(canvas, [new Point(400, 140), 10.0]);
            assert(hitBefore != null && hitBefore.Id == "w1", "Initial wire hit test should match w1");

            doc.Nodes[1] = new DiagramNode { Id = "n2b", Symbol = DiagramSymbolKind.Bpf, Title = "N2B", X = 260, Y = 110, Width = 100, Height = 60 };
            doc.Wires[0].FromNodeId = "n2b";
            var hitAfter = (DiagramWire?)hitWireMi.Invoke(canvas, [new Point(400, 140), 10.0]);
            assert(hitAfter != null && hitAfter.Id == "w1", "Wire hit test must resolve replaced middle node without stale lookup cache");
        });
    }
}
