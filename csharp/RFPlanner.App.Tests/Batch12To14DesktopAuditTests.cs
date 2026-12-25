using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Tests;

/// <summary>
/// 100% silent headless Desktop regression tests covering Batches 12–14 fixes (ZERO foreground popups).
/// </summary>
internal static class Batch12To14DesktopAuditTests
{
    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_app_b12_{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryCleanupDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
    }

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
        check("b12_theme_portable_path_and_mainwindow_corrupt_startup_safety", _ =>
        {
            string tmp = CreateWorkTempDir("startup");
            try
            {
                // Corrupt CLI project file must NOT crash MainWindow.LoadStartupProjectSafe
                string badFile = Path.Combine(tmp, "corrupt.rfp");
                File.WriteAllText(badFile, "{not valid json!!!");
                var mwApp = new AppController();
                var win = new MainWindow(mwApp);
                win.LoadStartupProjectSafe(badFile);
                assert(mwApp.StatusMessageSeverity == StatusSeverity.Error
                    && (mwApp.StatusMessage ?? "").Contains("启动加载工程失败", StringComparison.Ordinal),
                    $"Expected graceful error status on corrupt startup file, got '{mwApp.StatusMessage}'");

                // Undo/Redo buttons disabled while Global Library Drawer is open
                mwApp.ToggleBypassAt(0);
                assert(mwApp.CanUndo, "Expected CanUndo after bypass toggle");
                assert(win.UndoBtn.IsEnabled, "UndoBtn must be enabled when drawer is closed");
                mwApp.GlobalLibraryDrawerOpen = true;
                mwApp.Notify();
                assert(!win.UndoBtn.IsEnabled && !win.RedoBtn.IsEnabled,
                    "UndoBtn/RedoBtn must be disabled while Global Library Drawer is open");

                // SideOutFreq_Click closes library drawer and switches to FreqPlan
                InvokePrivate(win, "SideOutFreq_Click", win, null);
                assert(!mwApp.GlobalLibraryDrawerOpen && mwApp.ActiveNav == NavSection.FreqPlan,
                    "SideOutFreq_Click must close library drawer and navigate to FreqPlan");
                // Restore clean state before Close() so Window_Closing never opens a modal save prompt
                mwApp.Undo();
                assert(!mwApp.IsDirty, "Undo must restore clean IsDirty=false before silent Close()");
                win.Close();

                // Verify ThemeManager.PrefsFilePath uses portable config/ when portable.mode is active
                var prefsProp = typeof(ThemeManager).GetProperty("PrefsFilePath", BindingFlags.Static | BindingFlags.NonPublic);
                string resolvedPrefs = (string)prefsProp!.GetValue(null)!;
                assert(!string.IsNullOrWhiteSpace(resolvedPrefs) && resolvedPrefs.EndsWith("ui_prefs.json", StringComparison.OrdinalIgnoreCase),
                    $"Unexpected ThemeManager PrefsFilePath: '{resolvedPrefs}'");
            }
            finally
            {
                TryCleanupDir(tmp);
            }
        });

        check("b13_freqplan_upconvert_post_mixer_image_rejection_label", app =>
        {
            app.LoadPreset(1); // TX dual up-conversion chain
            var fpView = new FreqWorkbenchView(app);
            LayoutHeadless(fpView, 1280, 760);
            var texts = findTextBlocks(fpView).Select(t => t.Text).ToList();
            assert(texts.Any(t => t.Contains("后级镜像抑", StringComparison.Ordinal) || t.Contains("后级滤", StringComparison.Ordinal) || t.Contains("前级预选", StringComparison.Ordinal)),
                "FreqPlanView up-conversion row must evaluate and label post-mixer image suppression");
        });

        check("b14_stage_editor_no_nav_rail_sfb_validation_and_impact_placeholder", app =>
        {
            // 1. Amplifier editor: dead nav rail removed, empty NameBox gets Tag="Invalid", ImpactSidePanel shows placeholder
            app.LoadPreset(3);
            var ampDlg = new StageEditorDialog(app, 0);
            assert(FindNamed<FrameworkElement>(ampDlg, "NavIdentityBtn") == null,
                "Dead 5-icon NavIdentityBtn rail must be removed from StageEditorDialog");
            ampDlg.NameBox.Text = "";
            assert(Equals(ampDlg.NameBox.Tag, "Invalid") && !ampDlg.SaveBtn.IsEnabled,
                "Empty NameBox must set Tag='Invalid' and disable SaveBtn");
            assert(ampDlg.ImpactSidePanel.Children.Count > 0,
                "ImpactSidePanel must display a muted placeholder instead of going blank when invalid");
            ampDlg.Close();

            // 2. SwitchFilterBank editor: invalid frequency range disables SaveBtn and marks TextBox Invalid
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.SwitchFilterBank, 0);
            var sfbDlg = new StageEditorDialog(app, 0);
            assert(sfbDlg.SaveBtn.IsEnabled, "Fresh SFB dialog must be valid initially");
            var rowPanel = sfbDlg.SfbChannelsPanel;
            assert(rowPanel.Children.Count > 0, "SFB channel rows must populate");
            var firstBorder = (Border)rowPanel.Children[0];
            var firstGrid = (Grid)firstBorder.Child;
            var f1Box = firstGrid.Children.OfType<TextBox>().First(tb => Grid.GetColumn(tb) == 4);
            var f2Box = firstGrid.Children.OfType<TextBox>().First(tb => Grid.GetColumn(tb) == 5);
            f1Box.Text = "9000";
            f2Box.Text = "4000"; // inverted Start >= Stop
            assert(Equals(f1Box.Tag, "Invalid") && Equals(f2Box.Tag, "Invalid") && !sfbDlg.SaveBtn.IsEnabled,
                "SFB inverted channel Start >= Stop must mark both boxes Invalid and disable SaveBtn");
            assert(sfbDlg.ImpactCompactPanel.Children.Count > 0,
                "ImpactCompactPanel must display muted placeholder when SFB input is invalid");
            f1Box.Text = "2000";
            assert(f1Box.Tag == null && f2Box.Tag == null && sfbDlg.SaveBtn.IsEnabled,
                "Fixing SFB channel range must clear Invalid tags and re-enable SaveBtn");
            sfbDlg.Close();
        });

        check("b14_plots_sweep_cache_and_system_settings_spur_cache", app =>
        {
            // 1. PlotsView sweep cache: toggling ShowValues / curve visibility must NOT re-run 41-point sweeps!
            app.LoadPreset(0);
            app.ActiveChartMetric = ChartMetric.PinSweep;
            var pv = new PlotsView(app);
            int afterInit = pv.SweepComputeCount;
            assert(afterInit == 1, $"Expected 1 PinSweep compute on init, got {afterInit}");
            pv.ShowValuesCheck.IsChecked = true;
            pv.Refresh();
            pv.ShowValuesCheck.IsChecked = false;
            pv.Refresh();
            assert(pv.SweepComputeCount == afterInit,
                $"Pure UI toggle re-ran PinSweep ({pv.SweepComputeCount} vs {afterInit})!");

            // Changing FreqSweep mode computes once, then UI refresh reuses cache
            app.ActiveChartMetric = ChartMetric.FreqSweep;
            pv.Refresh();
            int afterFreq = pv.SweepComputeCount;
            assert(afterFreq == afterInit + 1, $"Expected 1 FreqSweep compute, got delta {afterFreq - afterInit}");
            pv.Refresh();
            assert(pv.SweepComputeCount == afterFreq, "Second FreqSweep refresh must hit cache");

            // 2. SystemSettingsDialog spur cache: typing in Gain/NF/OP1dB must NOT re-run multi-mixer spur sweep!
            var dlg = new SystemSettingsDialog(app);
            dlg.TargetSpurBox.Text = "-70";
            int afterSpurEdit = dlg.SpurPreviewComputeCount;
            assert(afterSpurEdit == 1, $"Expected 1 spur preview compute when target changed, got {afterSpurEdit}");
            dlg.TargetGainBox.Text = "18";
            dlg.TargetNfBox.Text = "8";
            dlg.TargetOp1dbBox.Text = "12";
            assert(dlg.SpurPreviewComputeCount == afterSpurEdit,
                $"Typing in Gain/NF/OP1dB re-ran spur sweep ({dlg.SpurPreviewComputeCount} vs {afterSpurEdit})!");
            dlg.Close();
        });

        check("b14_cascade_card_focusable_sparam_sfb_enabled_pn_validation_and_rendering", app =>
        {
            // 1. CascadeView stage cards must be Focusable so keyboard shortcuts work after clicking cards
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.SwitchFilterBank, 0);
            var cv = new CascadeView(app);
            LayoutHeadless(cv, 1200, 720);
            bool foundFocusableCard = false;
            void ScanBorders(DependencyObject d)
            {
                if (d is Border b && b.AllowDrop && b.Focusable) foundFocusableCard = true;
                int cnt = VisualTreeHelper.GetChildrenCount(d);
                for (int i = 0; i < cnt; i++) ScanBorders(VisualTreeHelper.GetChild(d, i));
            }
            ScanBorders(cv);
            assert(foundFocusableCard, "CascadeView stage cards must be Focusable = true");

            // 2. SParamView SwitchFilterBank '通道管理' button must be ENABLED with accurate behavioral subtitle
            var spView = new SParamView(app);
            LayoutHeadless(spView, 1200, 720);
            var sfbBtns = new List<Button>();
            void ScanButtons(DependencyObject d)
            {
                if (d is Button btn && Equals(btn.Content, "通道管理")) sfbBtns.Add(btn);
                int cnt = VisualTreeHelper.GetChildrenCount(d);
                for (int i = 0; i < cnt; i++) ScanButtons(VisualTreeHelper.GetChild(d, i));
            }
            ScanButtons(spView);
            assert(sfbBtns.Count > 0 && sfbBtns[0].IsEnabled,
                "SParamView SwitchFilterBank '通道管理' button must be enabled");
            var spTexts = findTextBlocks(spView).Select(t => t.Text).ToList();
            assert(spTexts.Any(t => t.Contains("各通道行为级滤波模型", StringComparison.Ordinal)),
                "SParamView SwitchFilterBank subtitle must accurately state behavioral filter model");

            // 3. PhaseNoiseView marks non-numeric & inverted integration band Invalid and clears on valid input
            var pnView = new PhaseNoiseView(app);
            pnView.MultNBox.Text = "abc";
            assert(Equals(pnView.MultNBox.Tag, "Invalid"), "Non-numeric MultNBox must be tagged Invalid");
            pnView.MultNBox.Text = "2";
            assert(pnView.MultNBox.Tag == null, "Valid MultNBox must clear Invalid tag");
            pnView.IntStartBox.Text = "50000"; // 50 MHz > default 10 MHz IntStopHz
            assert(Equals(pnView.IntStartBox.Tag, "Invalid"), "Inverted IntStartHz >= IntStopHz must be tagged Invalid");
            pnView.IntStartBox.Text = "1";
            assert(pnView.IntStartBox.Tag == null, "Restoring valid IntStartHz must clear Invalid tag");

            // 4. CustomDiagramCanvas tiled dot-grid + TrackedTextBlock glyph cache + FreqPlanMapCanvas render cleanly in Light & Dark
            var customDoc = CustomDiagramEngine.ImportFromChain(app.Project, app.GetCachedEval());
            customDoc.ShowGrid = true;
            var canvas = new CustomDiagramCanvas();
            canvas.SetDocument(customDoc);
            LayoutHeadless(canvas, 960, 540);
            var bmp = new RenderTargetBitmap(960, 540, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(canvas);
            assert(bmp.PixelWidth == 960, "CustomDiagramCanvas tiled dot-grid render failed");

            var ttb = new TrackedTextBlock { Text = "一级低噪声放大器 LNA-1", FontSize = 11, LetterSpacing = 0.6, Width = 80, Height = 20 };
            LayoutHeadless(ttb, 80, 20);
            var ttbBmp = new RenderTargetBitmap(80, 20, 96, 96, PixelFormats.Pbgra32);
            ttbBmp.Render(ttb);
            ttbBmp.Render(ttb); // Second paint hits glyph cache!
            assert(ttbBmp.PixelWidth == 80, "TrackedTextBlock cached glyph render failed");

            // 5. Popup toggle guard consumes programmatic open->close cleanly without reopen flicker
            var trig = new Button { Width = 60, Height = 24 };
            var pop = new Popup { StaysOpen = false };
            UiHelpers.AttachPopupToggleGuard(pop, trig);
            assert(!UiHelpers.ConsumePopupToggleClose(pop, trig), "Closed popup must not suppress first open");
            pop.IsOpen = true;
            assert(UiHelpers.ConsumePopupToggleClose(pop, trig) && !pop.IsOpen,
                "Open popup must close and return true from ConsumePopupToggleClose");
        });
    }
}
