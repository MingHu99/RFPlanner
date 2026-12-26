using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Tests;

/// <summary>
/// 100% silent headless Desktop regression tests covering Cycle 2 (Batches 15–17).
/// ZERO foreground windows; all temp files stay inside AppContext.BaseDirectory.
/// </summary>
internal static class Batch15To17DesktopAuditTests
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

    private static void InvokePrivate(object target, string methodName, params object?[] args)
    {
        var mi = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Private method '{methodName}' not found on {target.GetType().Name}");
        mi.Invoke(target, args);
    }

    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("b16_document_load_seq_mixer_failover_mc_undo_and_positive_lo_leakage", app =>
        {
            // 1. In-place edits must NOT bump DocumentLoadSeq (only loading a new project/preset bumps it)
            ulong seqBefore = app.DocumentLoadSeq;
            ulong revBefore = app.ProjectRev;
            app.SetStageGainInline(0, app.Project.Stages[0].GainDb - 0.5);
            assert(app.ProjectRev > revBefore, "In-place edit must bump ProjectRev");
            assert(app.DocumentLoadSeq == seqBefore, "In-place edit must NOT bump DocumentLoadSeq");

            // 2. MonteCarlo config survives chain Undo/Redo while marking McDirty
            app.Project.MonteCarlo = new MonteCarloConfig { Iterations = 777, Seed = 42, TargetMaxNfDb = 6.2 };
            app.McDirty = false;
            assert(app.Undo(), "Undo should succeed");
            assert(app.Project.MonteCarlo != null && app.Project.MonteCarlo.Iterations == 777 && app.Project.MonteCarlo.Seed == 42,
                "Undo must preserve live MonteCarlo config");
            assert(app.McDirty, "Undo must still mark McDirty = true");
            assert(app.Redo(), "Redo should succeed");
            assert(app.Project.MonteCarlo != null && app.Project.MonteCarlo.Iterations == 777,
                "Redo must preserve live MonteCarlo config");

            // 3. Bypassed Mixer 1 in FreqWorkbenchView triggers implicit switch to Mixer 2 and clears manual range override
            var spurView = new FreqWorkbenchView(app);
            LayoutHeadless(spurView, 1280, 760);
            spurView.Refresh();
            app.SpurManualRangeOverride = true;
            app.SpurRfStartMhz = 9100.0;
            app.SpurRfStopMhz = 9300.0;
            int firstMix = app.Project.Stages.FindIndex(s => s.Mixer != null);
            assert(firstMix >= 0, "Default preset must have Mixer 1");
            app.ToggleBypassAt(firstMix);
            spurView.Refresh();
            assert(!app.SpurManualRangeOverride, "Bypassing active Mixer 1 should trigger implicit switch to Mixer 2 and clear stale manual range override");

            // 4. Positive 0x1 LO leakage cell allowed up to +80 dBc while 2x1 stays <= 0 dBc
            int activeMix = app.Project.Stages.FindIndex(s => s.Mixer != null && !s.Bypassed);
            app.SetMixerSpurTableCell(activeMix, 0, 1, 5.5);
            double loLeak = app.Project.Stages[activeMix].Mixer!.SpurTable!.GetBaseDbc(0, 1);
            assert(Math.Abs(loLeak - 5.5) < 1e-4, $"Expected +5.5 dBc for 0x1 LO leakage, got {loLeak}");
            app.SetMixerSpurTableCell(activeMix, 2, 1, 25.0);
            double m21 = app.Project.Stages[activeMix].Mixer!.SpurTable!.GetBaseDbc(2, 1);
            assert(Math.Abs(m21 - (-25.0)) < 1e-4, $"Expected -25.0 dBc for 2x1 spur, got {m21}");
        });

        check("b17_diagram_canvas_dark_mode_and_custom_editor_undo_safety", app =>
        {
            // 1. DiagramCanvas dark-mode rendering vs print-light export
            var eval = app.GetCachedEval();
            var lightBmp = DiagramCanvas.RenderToBitmap(app.Project, eval, detailed: false, scale: 1.0, dark: false);
            var darkBmp = DiagramCanvas.RenderToBitmap(app.Project, eval, detailed: false, scale: 1.0, dark: true);
            byte[] lightPx = new byte[4], darkPx = new byte[4];
            lightBmp.CopyPixels(new Int32Rect(4, 4, 1, 1), lightPx, 4, 0);
            darkBmp.CopyPixels(new Int32Rect(4, 4, 1, 1), darkPx, 4, 0);
            assert(lightPx[0] > 230 && lightPx[1] > 230 && lightPx[2] > 230, "Light DiagramCanvas export must have light background");
            assert(darkPx[0] < 40 && darkPx[1] < 40 && darkPx[2] < 40, "Dark DiagramCanvas render must have dark background");

            // 2. DiagramView no-op SyncChainParams preserves _customRedo stack
            app.DiagramMode = DiagramViewMode.CustomEditor;
            app.Project.CustomDiagram = CustomDiagramEngine.CreateBlank();
            app.Project.CustomDiagram.Nodes.Add(new DiagramNode { Id = "n1", Title = "FreeAmp", X = 100, Y = 100, Width = 120, Height = 64, Group = "G1" });
            app.Project.CustomDiagram.Groups.Add(new DiagramGroupBox { Id = "g1", Title = "G1", X = 40, Y = 40, Width = 320, Height = 200, AutoFit = false });
            var diagView = new DiagramView(app);
            LayoutHeadless(diagView, 1280, 760);
            diagView.Refresh();

            // Create an undoable edit then undo so CanCustomRedo == true
            var canvas = FindNamed<CustomDiagramCanvas>(diagView, "CustomCanvas")!;
            canvas.AddSymbolNode(DiagramSymbolKind.Lna);
            assert(diagView.TryCustomUndo(), "Custom undo should succeed");
            assert(diagView.CanCustomRedo, "Custom redo stack should be populated");
            InvokePrivate(diagView, "SyncChainParams_Click", diagView, new RoutedEventArgs());
            assert(diagView.CanCustomRedo, "No-op SyncChainParams must NOT destroy _customRedo stack!");

            // 3. Focusing/blurring NodeGroupBox without changing text must NOT disturb manual AutoFit=false group box
            canvas.SelectAllNodes();
            double oldW = canvas.Document.Groups[0].Width;
            InvokePrivate(diagView, "NodeGroupBox_LostFocus", diagView, new RoutedEventArgs());
            assert(Math.Abs(canvas.Document.Groups[0].Width - oldW) < 1e-6,
                "Blurring NodeGroupBox must NOT shrink/refit manual AutoFit=false group boxes");
        });

        check("b17_zero_jitter_dialogs_filter_order_preservation_and_cable_validation", app =>
        {
            // 1. Standalone 6th-order filter preserved on rename + Save, and dialog uses fixed Manual sizing (no jump)
            var flt = new Stage
            {
                Id = "flt-ord6", Name = "BPF-6th", PartNumber = "BPF6", Kind = StageKind.Filter,
                FilterType = FilterType.BandPass, FilterPassbandStartMhz = 1000, FilterPassbandStopMhz = 2000,
                FilterRejectionDb = 50.0, FilterOrder = 6, GainDb = -2.0, NfDb = 2.0
            };
            app.Project.Stages.Insert(0, flt);
            var dlg = new StageEditorDialog(app, 0);
            assert(dlg.SizeToContent == SizeToContent.Manual, "StageEditorDialog must NOT use SizeToContent=Height (prevents height jump)");
            var nameBox = FindNamed<TextBox>(dlg, "NameBox")!;
            nameBox.Text = "BPF-6th-Renamed";
            var miBuild = typeof(StageEditorDialog).GetMethod("BuildDraftStage", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var savedDraft = (Stage)miBuild.Invoke(dlg, null)!;
            assert(savedDraft.FilterOrder == 6 && savedDraft.Name == "BPF-6th-Renamed",
                $"Expected preserved FilterOrder=6, got {savedDraft.FilterOrder}");

            // Also verify 12th-order SFB channel survives roundtrip through StageEditorDialog without truncation
            var sfb = new Stage
            {
                Id = "sfb-ord12", Name = "SFB-12", Kind = StageKind.SwitchFilterBank, GainDb = -2.0, NfDb = 2.0,
                FilterBank = new FilterBankSpec
                {
                    Channels = new List<FilterBankChannel>
                    {
                        new() { Name = "CH1", FreqStartMhz = 1000, FreqStopMhz = 2000, InsertionLossDb = 2.0, RejectionDb = 60.0, FilterOrder = 12 }
                    }
                }
            };
            app.Project.Stages.Insert(0, sfb);
            var sfbDlg = new StageEditorDialog(app, 0);
            var sfbDraft = (Stage)miBuild.Invoke(sfbDlg, null)!;
            assert(sfbDraft.FilterBank!.Channels[0].FilterOrder == 12,
                $"Expected preserved SFB FilterOrder=12, got {sfbDraft.FilterBank!.Channels[0].FilterOrder}");

            // 2. Cable calculator flags invalid input instead of silently ignoring
            var cbl = new Stage { Id = "cbl-1", Name = "Cable", Kind = StageKind.Cable, GainDb = -1.0, NfDb = 1.0 };
            app.Project.Stages.Insert(0, cbl);
            var cblDlg = new StageEditorDialog(app, 0);
            var lenBox = FindNamed<TextBox>(cblDlg, "CableLenBox")!;
            var attnBox = FindNamed<TextBox>(cblDlg, "CableAttnBox")!;
            lenBox.Text = "-5";
            attnBox.Text = "abc";
            InvokePrivate(cblDlg, "CableApplyCalc_Click", cblDlg, new RoutedEventArgs());
            assert(Equals(lenBox.Tag, "Invalid") && Equals(attnBox.Tag, "Invalid"),
                "CableApplyCalc_Click must mark invalid inputs with Tag=Invalid");

            // 3. ComponentPickerDialog fixed footer height & dBm unit on OIP3
            var picker = new ComponentPickerDialog(app, StageKind.Amplifier, "");
            LayoutHeadless(picker, 920, 620);
            var sumTxt = FindNamed<TextBlock>(picker, "SelectedSummaryText")!;
            assert(sumTxt.Height >= 30.0 && !double.IsNaN(sumTxt.Height), "ComponentPickerDialog SelectedSummaryText must have fixed height");
            if (sumTxt.Text.Contains("OIP3", StringComparison.Ordinal) && !sumTxt.Text.Contains("OIP3 —", StringComparison.Ordinal))
                assert(sumTxt.Text.Contains("dBm", StringComparison.Ordinal), $"Picker summary missing dBm unit: {sumTxt.Text}");
        });

        check("b17_charts_sparam_upconvert_plots_tx_and_calculators", app =>
        {
            // 1. Degenerate zero-variance MC histogram + 1-point Smith chart + export DPI override
            var chart = new RfChartCanvas();
            LayoutHeadless(chart, 640, 320);
            chart.SetHistogram("Zero-Var Gain", new HistogramData
            {
                Unit = "dB", Nominal = 20.0, P5 = 20.0, P95 = 20.0, TargetLine = 15.0,
                Bins = new List<(double, int)> { (20.0, 500) }
            });
            var histBmp = chart.RenderToBitmap(640, 320, scale: 2.0);
            assert(histBmp.PixelWidth == 1280 && histBmp.PixelHeight == 640, "Degenerate histogram export dimensions");

            var singleSmith = new SParamSweepResult
            {
                Points = new List<SweepPoint> { new() { FreqMhz = 1000.0, S11Re = 0.2, S11Im = -0.1, S22Re = -0.1, S22Im = 0.15, S11Db = -13.0, S21Db = 15.0, S22Db = -14.0 } }
            };
            chart.SetSmithChart("1-pt Smith", singleSmith);
            var smBmp = chart.RenderToBitmap(420, 360, scale: 1.5);
            assert(smBmp.PixelWidth == 630 && smBmp.PixelHeight == 540, "Single-point Smith chart rendered cleanly");

            // 2. SParamView disables SParamCurveControlsHost.IsEnabled on Smith tab without vertical rail shift
            var spView = new SParamView(app);
            LayoutHeadless(spView, 1280, 760);
            spView.Refresh();
            var host = FindNamed<StackPanel>(spView, "SParamCurveControlsHost")!;
            assert(host.IsEnabled, "Curve host enabled on |S| tab");
            InvokePrivate(spView, "SpTabSmith_Click", spView, new RoutedEventArgs());
            assert(!host.IsEnabled, "Curve host MUST be IsEnabled=false on Smith tab to block keyboard focus");

            // 3. PlotsView Pin sweep TX insight must show 输出噪底 (not 灵敏度)
            app.LoadPreset(1); // DualConversionTx preset
            var plotsView = new PlotsView(app);
            LayoutHeadless(plotsView, 1280, 760);
            InvokePrivate(plotsView, "ModePinSweep_Click", plotsView, new RoutedEventArgs());
            var insight = FindNamed<TextBlock>(plotsView, "InsightText")!;
            assert(insight.Text.Contains("输出噪底", StringComparison.Ordinal) && !insight.Text.Contains("灵敏度", StringComparison.Ordinal),
                $"TX Pin sweep insight should show 输出噪底, got: {insight.Text}");

            // 4. FreqWorkbenchView UpConvert uses post-filter terminology and interactive TX High-LO vs Low-LO switcher
            var upSpurView = new FreqWorkbenchView(app);
            LayoutHeadless(upSpurView, 1280, 760);
            upSpurView.Refresh();
            var preLbl = FindNamed<TextBlock>(upSpurView, "PreRejLbl")!;
            var hiBtn = FindNamed<Button>(upSpurView, "LoCompareHighBtn")!;
            var hiLbl = FindNamed<TextBlock>(upSpurView, "LoHighLabelText")!;
            var loLbl = FindNamed<TextBlock>(upSpurView, "LoLowLabelText")!;
            assert(preLbl.Text.Contains("后级", StringComparison.Ordinal)
                && hiBtn.Visibility == Visibility.Visible
                && hiLbl.Text.Contains("高本振", StringComparison.Ordinal)
                && loLbl.Text.Contains("低本振", StringComparison.Ordinal),
                $"UpConvert FreqWorkbenchView should show post-filter labels and TX High/Low LO switcher, got '{preLbl.Text}' / '{hiLbl.Text}' / '{loLbl.Text}'");

            // 5. RfToolsView calculators flag invalid input & handle RL = 0 full reflection
            var toolsView = new RfToolsView(app);
            LayoutHeadless(toolsView, 1200, 720);
            toolsView.Refresh();
            var rlBox = FindNamed<TextBox>(toolsView, "CalcRlBox")!;
            var vswrBox = FindNamed<TextBox>(toolsView, "CalcVswrBox")!;
            var vswrRes = FindNamed<TextBlock>(toolsView, "CalcVswrResult")!;
            rlBox.Text = "0";
            assert(rlBox.Tag == null && vswrBox.Text == "∞" && vswrRes.Text.Contains("全反射", StringComparison.Ordinal),
                $"RL=0 should compute full reflection, got VSWR='{vswrBox.Text}', res='{vswrRes.Text}'");
            rlBox.Text = "-5";
            assert(Equals(rlBox.Tag, "Invalid") && vswrRes.Text.Contains("—", StringComparison.Ordinal),
                $"Negative RL should flag Invalid and clear stale readout, got tag='{rlBox.Tag}', res='{vswrRes.Text}'");

            // 6. UiHelpers.AttachPopupToggleGuard re-attach idempotency
            var pop = new Popup();
            var btn = new Button();
            UiHelpers.AttachPopupToggleGuard(pop, btn);
            UiHelpers.AttachPopupToggleGuard(pop, btn);
            assert(!UiHelpers.ConsumePopupToggleClose(pop, btn), "Fresh closed popup should allow opening");
        });
    }
}
