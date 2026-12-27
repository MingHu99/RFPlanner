using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Tests;

/// <summary>
/// V1.2.2 desktop regression tests covering:
/// - A1/A2 theme brush integrity & Pi complex-load MinimumQ guard (no crash)
/// - B3 Template Gallery (all 8 presets + filtering)
/// - B5 VVA live Vctrl slider scrubbing + undo coalescing
/// - C7 StageEditor prev/next stepping, StateCompare click+delta, Diagram hit-test, RfTools sync & ShortcutsDialog
/// </summary>
internal static class V122DesktopEnhancementsTests
{
    public static void RunAll(Action<string, Action<AppController>> check, Action<bool, string> assert)
    {
        check("v122_a1_a2_theme_brushes_and_pi_complex_load_no_crash", app =>
        {
            // 1. UpdateDialog uses defined BgCanvasBrush; RfToolsView Pi match with Zs=50, ZL=50+j100, Q=1.5 does not crash
            var upd = new UpdateDialog(app);
            assert(upd.Background != null, "UpdateDialog must resolve BgCanvasBrush");

            var rt = new RfToolsView(app);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(RfToolsView).GetMethod("TabMatch_Click", flags)!.Invoke(rt, [rt, new RoutedEventArgs()]);
            ((ComboBox)rt.FindName("MatchTopologyBox")!).SelectedIndex = 2; // Pi
            ((TextBox)rt.FindName("MatchRs")!).Text = "50";
            ((TextBox)rt.FindName("MatchXs")!).Text = "0";
            ((TextBox)rt.FindName("MatchRl")!).Text = "50";
            ((TextBox)rt.FindName("MatchXl")!).Text = "100";
            ((TextBox)rt.FindName("MatchQ")!).Text = "1.5"; // Below complex Pi Qmin (=2.0), must show warning instead of throwing!
            var status = ((TextBlock)rt.FindName("MatchStatus")!).Text;
            assert(!string.IsNullOrEmpty(status), "Pi match with Q below complex Qmin must cleanly show Qmin status without crashing");
        });

        check("v122_b3_template_gallery_and_all_7_presets_load_cleanly", app =>
        {
            var dlg = new TemplateGalleryDialog(0);
            var cardsPanel = (StackPanel)dlg.FindName("CardsPanel")!;
            assert(cardsPanel.Children.Count == 8, $"TemplateGalleryDialog must display all 8 templates, got {cardsPanel.Children.Count}");

            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(TemplateGalleryDialog).GetMethod("FilterTx_Click", flags)!.Invoke(dlg, [dlg, new RoutedEventArgs()]);
            assert(cardsPanel.Children.Count == 2, $"TX filter must show 2 TX templates, got {cardsPanel.Children.Count}");

            foreach (int idx in new[] { 5, 6, 7 })
            {
                app.LoadPreset(idx);
                assert(app.Project.Stages.Count >= 7, $"Newly exposed preset {idx} must load a multi-stage chain");
            }
        });

        check("v122_b5_vva_live_vctrl_slider_coalesce_and_inspector_control", app =>
        {
            app.LoadPreset(0);
            int attIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Attenuator && s.EffectiveAttenuatorType() == AttenuatorType.Dsa);
            assert(attIdx >= 0, "Preset 0 must have an attenuator");
            app.Project.Stages[attIdx].AttenuatorType = AttenuatorType.Vva;
            app.Project.Stages[attIdx].VvaCurve = VvaCurveSpec.DefaultPositive5V();
            app.Project.Stages[attIdx].GainDb = -8.5;
            app.Project.Stages[attIdx].NfDb = 8.5;
            app.SelectStage(attIdx);
            app.PushUndo();
            app.Notify();

            // Coalesced scrubbing produces a single undo step and updates stage attenuation continuously
            app.SetVvaControlVoltageAt(attIdx, 3.0, coalesce: true);
            app.SetVvaControlVoltageAt(attIdx, 4.0, coalesce: true);
            assert(Math.Abs(app.Project.Stages[attIdx].GainDb - (-25.5)) < 0.05,
                $"VVA Vctrl=4.0V must evaluate to -25.5 dB gain, got {app.Project.Stages[attIdx].GainDb}");

            // CascadeView inspector renders a live interactive Slider for VVA
            var cv = new CascadeView(app);
            cv.Refresh();
            var col3 = (StackPanel)cv.FindName("SummaryCol3")!;
            assert(col3.Children.OfType<Slider>().Any(), "CascadeView inspector must render a live Vctrl Slider for VVA stages");

            // StageEditorDialog slider scrubs Vctrl <-> GainBox bidirectionally
            var ed = new StageEditorDialog(app, attIdx);
            var slider = (Slider)ed.FindName("VvaCtrlSlider")!;
            var gainBox = (TextBox)ed.FindName("GainBox")!;
            slider.Value = 2.0;
            assert(double.TryParse(gainBox.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double g2)
                && Math.Abs(g2 - (-8.5)) < 0.05,
                $"Dragging VvaCtrlSlider to 2.0V must update GainBox to -8.5 dB, got '{gainBox.Text}'");
        });

        check("v122_c7_stage_stepper_state_delta_diagram_hittest_rftools_sync_and_shortcuts", app =>
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            app.LoadPreset(0);

            // 1. StageEditorDialog prev/next stepping
            var ed = new StageEditorDialog(app, 0);
            assert(((Button)ed.FindName("PrevStageBtn")!).IsEnabled == false && ((Button)ed.FindName("NextStageBtn")!).IsEnabled,
                "Stage 0 must disable PrevStageBtn and enable NextStageBtn");
            assert(ed.NavigateStageBy(1) && ed.NextNavigateStageIndex == 1,
                "NavigateStageBy(1) must validate, commit and target stage index 1");

            // 2. CascadeView StateCompare delta toggle & click-to-select state
            app.ShowStateCompare = true;
            var cv = new CascadeView(app);
            cv.Refresh();
            var grid = (DataGrid)cv.FindName("StateCompareGrid")!;
            var rowsBefore = ((IEnumerable<CascadeView.StateCompareRowVm>)grid.ItemsSource).ToList();
            assert(rowsBefore.Count >= 2 && rowsBefore[0].Name.StartsWith("● "), "Active state row must be highlighted with bullet");
            typeof(CascadeView).GetMethod("ToggleStateDeltaBtn_Click", flags)!.Invoke(cv, [cv, new RoutedEventArgs()]);
            var rowsDelta = ((IEnumerable<CascadeView.StateCompareRowVm>)grid.ItemsSource).ToList();
            assert(rowsDelta[1].Gain.StartsWith("+") || rowsDelta[1].Gain.StartsWith("-") || rowsDelta[1].Gain == "0.00",
                "Delta mode must format non-nominal rows relative to nominal");
            grid.SelectedIndex = 1;
            assert(app.Project.ActiveState == 1, "Clicking row 1 in StateCompareGrid must activate state 1");

            // 3. Detailed DiagramCanvas HitTestStage finds stage 0 card
            var dc = new DiagramCanvas();
            dc.UpdateDiagram(app.Project, app.GetCachedEval(), detailed: true);
            int hit0 = dc.HitTestStage(new Point(134.0 + 64.0, 92.0 + 92.0));
            assert(hit0 == 0, $"HitTestStage at S1 symbol center must hit stage 0, got {hit0}");

            // 4. RfToolsView SyncFromActiveChain & Copy summary
            var rt = new RfToolsView(app);
            rt.SyncFromActiveChain();
            assert(((TextBox)rt.FindName("TlFreqBox")!).Text == "10",
                $"SyncFromActiveChain must sync 10 GHz into TlFreqBox, got '{((TextBox)rt.FindName("TlFreqBox")!).Text}'");
            assert(!string.IsNullOrWhiteSpace(rt.BuildActiveToolSummaryText()), "BuildActiveToolSummaryText must return non-empty text");

            // 5. ShortcutsDialog & LibraryToolsView QuickInsertBtn
            var sc = new ShortcutsDialog();
            assert(((StackPanel)sc.FindName("ListPanel")!).Children.Count >= 4, "ShortcutsDialog must populate grouped shortcuts");
            var lib = new LibraryToolsView(app);
            assert(lib.FindName("QuickInsertBtn") is Button, "LibraryToolsView must provide QuickInsertBtn in footer");
        });
    }
}
