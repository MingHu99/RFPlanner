using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Tests;

internal static class UnifiedFreqWorkbenchDesktopTests
{
    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("unified_workbench_row_selection_links_lo_compare_spectrum_and_matrix", app =>
        {
            app.LoadPreset(0); // Dual-conversion RX: S8 (Mix1, IF=3600) + S16 (Mix2, IF=400)
            var view = new FreqWorkbenchView(app);
            LayoutHeadless(view, 1280, 720);

            var rows = GetRowHandles(view);
            assert(rows.Count == 2, $"Default dual-conversion RX should render 2 mixer rows, got {rows.Count}");

            // Resize with the 228 DIP sidebar open, then restore the original workbench width.
            var chart = view.SpurChart;
            var table = view.SpurTable;
            foreach (int windowWidth in new[] { 1280, 1040, 1600, 1040, 1280 })
            {
                LayoutHeadless(view, windowWidth - 228, 600);
                var chartOrigin = chart.TranslatePoint(new Point(), view);
                var tableOrigin = table.TranslatePoint(new Point(), view);
                assert(chart.Visibility == Visibility.Visible && chart.ActualWidth >= 340 && chart.ActualHeight >= 120 &&
                    chartOrigin.Y >= 0 && chartOrigin.Y + chart.ActualHeight <= view.ActualHeight + 1,
                    $"Output spectrum missing or clipped at {windowWidth}: {chart.RenderSize}");
                assert(table.Visibility == Visibility.Visible && table.ActualHeight >= 120 &&
                    chartOrigin.X + chart.ActualWidth <= tableOrigin.X && tableOrigin.X + table.ActualWidth <= view.ActualWidth + 1 &&
                    table.Columns.Sum(column => column.ActualWidth) <= table.ActualWidth + 1,
                    $"Spur details clipped or overlapping spectrum at {windowWidth}");
            }

            double CenterX(FrameworkElement element) =>
                element.TranslatePoint(new Point(element.ActualWidth / 2, 0), view.MixerTableGrid).X;
            var header = (Grid)view.ImageColHeader.Parent;
            var titles = header.Children.OfType<TextBlock>().ToDictionary(Grid.GetColumn);
            foreach (int width in new[] { 960, 1280 })
            {
                LayoutHeadless(view, width, 720);
                foreach (var row in GetRowHandles(view))
                {
                    var track = GetRowProp<CheckBox>(row, "AutoTrackCheck");
                    var square = (Border)track.Template.FindName("CheckBd", track);
                    var menu = ((Grid)track.Parent).Children.OfType<Button>().Single(b => Grid.GetColumn(b) == 8);
                    assert(square.ActualWidth > 0 && Math.Abs(CenterX(square) - CenterX(titles[7])) <= 1,
                        $"Tracking checkbox misaligned at width {width}");
                    assert(menu.ActualWidth > 0 && Math.Abs(CenterX(menu) - CenterX(titles[8])) <= 1,
                        $"Action button misaligned at width {width}");
                }
            }

            // Every mixer row must populate the live "带内杂散" status badge
            var badge0 = GetRowProp<TextBlock>(rows[0], "SpurBadgeText");
            var badge1 = GetRowProp<TextBlock>(rows[1], "SpurBadgeText");
            assert(!string.IsNullOrWhiteSpace(badge0.Text) && !string.IsNullOrWhiteSpace(badge1.Text),
                $"Every mixer row must render an in-band spur status badge, got '{badge0.Text}' / '{badge1.Text}'");

            // Default focus is Mixer 1
            int m1Num = app.Project.Stages.FindIndex(s => s.Mixer != null) + 1;
            int m2Num = app.Project.Stages.FindLastIndex(s => s.Mixer != null) + 1;
            var loStageLbl = FindNamed<TextBlock>(view, "LoCompareStageLbl")!;
            assert(app.SelectedMixerListIdx == 0 && loStageLbl.Text.Contains($"S{m1Num}", StringComparison.Ordinal),
                $"Initial focus should be Mixer 1 (S{m1Num}), got idx={app.SelectedMixerListIdx}, lbl='{loStageLbl.Text}'");

            // Click Row 1 (Mixer 2) -> switches active focus & refreshes LO Compare + Spectrum + Matrix
            var row1Border = GetRowProp<Border>(rows[1], "RowBorder");
            app.StateChanged += view.Refresh;
            try
            {
                row1Border.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
                });
            }
            finally
            {
                app.StateChanged -= view.Refresh;
            }

            assert(app.SelectedMixerListIdx == 1, $"Clicking row 1 must select Mixer 2 (idx=1), got {app.SelectedMixerListIdx}");
            assert(loStageLbl.Text.Contains($"S{m2Num}", StringComparison.Ordinal),
                $"LO Compare strip must update to S{m2Num} after row click, got '{loStageLbl.Text}'");
            var activeCfg = GetPrivateField<SpurAnalysisConfig?>(view, "_lastActiveSpurConfig");
            assert(activeCfg != null && Math.Abs(activeCfg.IfCenterMhz - 400.0) < 1.0,
                $"Spectrum analysis must update to Mixer 2 IF=400 MHz, got {activeCfg?.IfCenterMhz}");
        });

        check("unified_workbench_lo_compare_one_click_switch_undo_and_sync", app =>
        {
            app.LoadPreset(0);
            var view = new FreqWorkbenchView(app);
            LayoutHeadless(view, 1280, 720);

            int mix1Idx = app.Project.Stages.FindIndex(s => s.Mixer != null);
            assert(app.Project.Stages[mix1Idx].Mixer!.Mode == MixerMode.HighSideDown, "Mix1 starts in HighSideDown");

            var highBtn = FindNamed<Button>(view, "LoCompareHighBtn")!;
            var lowBtn = FindNamed<Button>(view, "LoCompareLowBtn")!;
            var highFreqText = FindNamed<TextBlock>(view, "LoHighFreqText")!;
            var lowFreqText = FindNamed<TextBlock>(view, "LoLowFreqText")!;
            var loStrip = FindNamed<Border>(view, "LoCompareStrip")!;
            var loRangeText = FindNamed<TextBlock>(view, "LoRangeSummaryText")!;
            var assumText = FindNamed<TextBlock>(view, "AssumptionsSummaryText")!;

            assert(Equals(highBtn.Tag, "Active") && Equals(lowBtn.Tag, "Inactive"),
                $"High-Side button should start Active and Low-Side Inactive, got {highBtn.Tag}/{lowBtn.Tag}");
            assert(lowFreqText.Text.Contains("6400", StringComparison.Ordinal),
                $"Low-Side button must show 6400 MHz (10000 - 3600), got '{lowFreqText.Text}'");
            assert(loRangeText.Text.Contains("中频带宽", StringComparison.Ordinal) && loRangeText.Text.Contains("200", StringComparison.Ordinal)
                && loRangeText.Text.Contains("3500~3700", StringComparison.Ordinal),
                $"Compact LO bar must display IF bandwidth & passband, got '{loRangeText.Text}'");
            assert(!assumText.Text.Contains("预选", StringComparison.Ordinal) && !assumText.Text.Contains("Pin", StringComparison.Ordinal),
                $"Assumptions summary must avoid duplicating preselector/Pin already shown elsewhere, got '{assumText.Text}'");

            // Click Low-Side button -> 1-click switch to LowSideDown (LO = 6400 MHz), keeping IF = 3600 MHz
            app.StateChanged += view.Refresh;
            try
            {
                lowBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally
            {
                app.StateChanged -= view.Refresh;
            }

            var evalAfter = app.GetCachedEval();
            assert(app.Project.Stages[mix1Idx].Mixer!.Mode == MixerMode.LowSideDown,
                "Clicking Low-Side compare button must switch Mixer 1 to LowSideDown");
            assert(Math.Abs(app.Project.Stages[mix1Idx].Mixer!.LoFreqMhz - 6400.0) < 0.5,
                $"Clicking Low-Side compare button must update LO to 6400 MHz, got {app.Project.Stages[mix1Idx].Mixer!.LoFreqMhz}");
            assert(Math.Abs(evalAfter.Stages[mix1Idx].FreqOutMhz - 3600.0) < 0.5,
                $"Switching LO injection must preserve IF1=3600 MHz, got {evalAfter.Stages[mix1Idx].FreqOutMhz}");
            assert(Math.Abs(evalAfter.Summary.FinalFreqMhz - 400.0) < 0.5,
                $"Downstream final IF must remain 400 MHz, got {evalAfter.Summary.FinalFreqMhz}");
            assert(Equals(lowBtn.Tag, "Active") && Equals(highBtn.Tag, "Inactive"),
                $"After switch, Low-Side button must be Active, got {highBtn.Tag}/{lowBtn.Tag}");

            var cfgAfter = GetPrivateField<SpurAnalysisConfig?>(view, "_lastActiveSpurConfig");
            assert(cfgAfter != null && Math.Abs(cfgAfter.LoFreqMhz - 6400.0) < 0.5,
                $"Lower spectrum chart must sync immediately to LO=6400 MHz, got {cfgAfter?.LoFreqMhz}");

            // Undo must restore HighSideDown and LO=13600 MHz cleanly
            assert(app.Undo(), "1-click LO switch must be Undo-able");
            view.Refresh();
            assert(app.Project.Stages[mix1Idx].Mixer!.Mode == MixerMode.HighSideDown
                && Math.Abs(app.Project.Stages[mix1Idx].Mixer!.LoFreqMhz - 13600.0) < 0.5,
                $"Undo must restore HighSideDown / 13600 MHz, got {app.Project.Stages[mix1Idx].Mixer!.Mode} / {app.Project.Stages[mix1Idx].Mixer!.LoFreqMhz}");
            assert(Equals(highBtn.Tag, "Active"), $"After Undo, High-Side button must return Active, got {highBtn.Tag}");

            // Zero-jitter compact 36px geometry lock: switching High<->Low and Mixer1<->Mixer2 must produce 0.0px shift!
            LayoutHeadless(view, 1280, 720);
            Point hiPos0 = highBtn.TranslatePoint(new Point(0, 0), view);
            double hiW0 = highBtn.ActualWidth, hiH0 = highBtn.ActualHeight, stripH0 = loStrip.ActualHeight;
            double bdr0 = highBtn.BorderThickness.Left;
            assert(stripH0 <= 38.0 && hiH0 <= 28.0, $"Compact LO strip must stay <= 38px tall (got strip={stripH0:F1}, btn={hiH0:F1})");
            app.StateChanged += view.Refresh;
            try { lowBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
            finally { app.StateChanged -= view.Refresh; }
            LayoutHeadless(view, 1280, 720);
            Point hiPos1 = highBtn.TranslatePoint(new Point(0, 0), view);
            assert(Math.Abs(hiPos1.X - hiPos0.X) < 0.1 && Math.Abs(hiPos1.Y - hiPos0.Y) < 0.1
                && Math.Abs(highBtn.ActualWidth - hiW0) < 0.1 && Math.Abs(highBtn.ActualHeight - hiH0) < 0.1
                && Math.Abs(loStrip.ActualHeight - stripH0) < 0.1
                && Math.Abs(highBtn.BorderThickness.Left - bdr0) < 0.01 && Math.Abs(lowBtn.BorderThickness.Left - bdr0) < 0.01,
                $"Switching High<->Low must keep 0px jitter (dX={hiPos1.X - hiPos0.X:F2}, dY={hiPos1.Y - hiPos0.Y:F2}, dW={highBtn.ActualWidth - hiW0:F2}, bdr={highBtn.BorderThickness.Left}/{lowBtn.BorderThickness.Left})");
            app.Undo();
            app.SelectedMixerListIdx = 1;
            view.Refresh();
            LayoutHeadless(view, 1280, 720);
            Point hiPos2 = highBtn.TranslatePoint(new Point(0, 0), view);
            assert(Math.Abs(hiPos2.X - hiPos0.X) < 0.1 && Math.Abs(hiPos2.Y - hiPos0.Y) < 0.1
                && Math.Abs(highBtn.ActualWidth - hiW0) < 0.1,
                $"Switching Mixer1<->Mixer2 must keep 0px horizontal/vertical jitter on compact LO buttons (dX={hiPos2.X - hiPos0.X:F2}, dW={highBtn.ActualWidth - hiW0:F2})");
            app.SelectedMixerListIdx = 0;
            view.Refresh();

            // Sideband-inverted correction: Mode=HighSideDown with manual LO=6400 -> HighSide shows 13600 (not 6400) and click corrects LO!
            app.SetMixerLoMhz(mix1Idx, 6400.0);
            view.Refresh();
            assert(highFreqText.Text.Contains("13600", StringComparison.Ordinal) && lowFreqText.Text.Contains("6400", StringComparison.Ordinal),
                $"Inverted HighSideDown must show distinct High(13600) vs Low(6400), got '{highFreqText.Text}' vs '{lowFreqText.Text}'");
            assert(!Equals(highBtn.Tag, "Active") && !Equals(lowBtn.Tag, "Active"),
                $"Inverted mixer must not mark either button Active, got high='{highBtn.Tag}', low='{lowBtn.Tag}'");

            app.StateChanged += view.Refresh;
            try
            {
                highBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally
            {
                app.StateChanged -= view.Refresh;
            }
            assert(app.Project.Stages[mix1Idx].Mixer!.Mode == MixerMode.HighSideDown
                && Math.Abs(app.Project.Stages[mix1Idx].Mixer!.LoFreqMhz - 13600.0) < 0.5
                && Equals(highBtn.Tag, "Active"),
                $"Clicking High-Side button on sideband-inverted mixer must correct LO to 13600 MHz (got {app.Project.Stages[mix1Idx].Mixer!.LoFreqMhz})");

            // Local RF sweep override (8000..8400 MHz) with AutoTrackLo displays LO tuning range (11600~12000 / 4400~4800) while 1-click switch keeps main-chain IF=3600!
            app.SetMixerAutoTrack(mix1Idx, true, 3600.0);
            app.SpurManualBandOverride = true;
            app.SpurRfStartMhz = 8000.0;
            app.SpurRfStopMhz = 8400.0;
            view.Refresh();
            assert(highFreqText.Text.Contains("11600~12000", StringComparison.Ordinal) && lowFreqText.Text.Contains("4400~4800", StringComparison.Ordinal)
                && loRangeText.Text.Contains("LO 范围 11600~12000", StringComparison.Ordinal),
                $"Wideband tracked RF sweep must surface exact LO coverage ranges, got hi='{highFreqText.Text}', lo='{lowFreqText.Text}', summary='{loRangeText.Text}'");
            app.StateChanged += view.Refresh;
            try
            {
                lowBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally
            {
                app.StateChanged -= view.Refresh;
            }
            var evalOvSwitch = app.GetCachedEval();
            assert(Math.Abs(evalOvSwitch.Stages[mix1Idx].FreqOutMhz - 3600.0) < 0.5
                && Math.Abs(app.Project.Stages[mix1Idx].Mixer!.LoFreqMhz - 6400.0) < 0.5,
                $"1-click LO switch under local RF override must preserve main-chain IF=3600 / LO=6400 (got IF={evalOvSwitch.Stages[mix1Idx].FreqOutMhz}, LO={app.Project.Stages[mix1Idx].Mixer!.LoFreqMhz})");
        });

        check("unified_workbench_4_left_views_3_right_views_and_upper_collapse", app =>
        {
            app.LoadPreset(0);
            var view = new FreqWorkbenchView(app);
            LayoutHeadless(view, 1280, 720);

            var spurChart = FindNamed<RfChartCanvas>(view, "SpurChart")!;
            var planMapPanel = FindNamed<Grid>(view, "FreqMapPanel")!;
            var whatIfBar = FindNamed<Border>(view, "WhatIfRangeBar")!;
            var mapScaleBar = FindNamed<Border>(view, "MapScaleHost")!;
            var mapCanvas = FindNamed<FreqPlanMapCanvas>(view, "PlanMapCanvas")!;

            // Switch through all 4 left views
            FindNamed<Button>(view, "TabSpurLinesBtn")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(app.SpurChartViewMode == SpurChartMode.SpurLines && spurChart.Visibility == Visibility.Visible && planMapPanel.Visibility == Visibility.Collapsed,
                "TabSpurLinesBtn must activate SpurLines mode");

            FindNamed<Button>(view, "TabWhatIfBtn")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(app.SpurChartViewMode == SpurChartMode.WhatIf && whatIfBar.Visibility == Visibility.Visible,
                "TabWhatIfBtn must activate WhatIf mode and reveal WhatIfRangeBar");

            FindNamed<Button>(view, "TabFreqMapBtn")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(app.SpurChartViewMode == SpurChartMode.FreqMap && planMapPanel.Visibility == Visibility.Visible
                && spurChart.Visibility == Visibility.Collapsed && mapScaleBar.Visibility == Visibility.Visible,
                "TabFreqMapBtn must show FreqPlanMapCanvas panel & scale toggle");

            FindNamed<Button>(view, "MapScaleGlobalBtn")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(!mapCanvas.PerStageAutoScale, "MapScaleGlobalBtn must switch FreqPlanMapCanvas to unified global frequency axis");
            FindNamed<Button>(view, "MapScaleAutoBtn")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(mapCanvas.PerStageAutoScale, "MapScaleAutoBtn must switch FreqPlanMapCanvas back to per-stage auto scale");

            FindNamed<Button>(view, "TabSpectrumBtn")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(app.SpurChartViewMode == SpurChartMode.Spectrum && spurChart.Visibility == Visibility.Visible,
                "TabSpectrumBtn must return to Spectrum view");

            // Switch through all 3 right panels
            var spurTable = FindNamed<DataGrid>(view, "SpurTable")!;
            var matrixPanel = FindNamed<Grid>(view, "SpurMatrixPanel")!;
            var cascadedPage = FindNamed<CascadedImagePage>(view, "CascadedSubPage")!;

            FindNamed<Button>(view, "RightTabMatrixBtn")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(app.FreqRightTab == FreqWorkbenchRightTab.SpurMatrix && matrixPanel.Visibility == Visibility.Visible && spurTable.Visibility == Visibility.Collapsed,
                "RightTabMatrixBtn must show SpurMatrix");

            FindNamed<Button>(view, "RightTabImageBtn")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(app.FreqRightTab == FreqWorkbenchRightTab.CascadedImages && cascadedPage.Visibility == Visibility.Visible && cascadedPage.EmbeddedMode,
                "RightTabImageBtn must show Embedded CascadedImagePage");
            var titleText = FindNamed<TextBlock>(cascadedPage, "DrawerTitleText")!;
            var closeBtn = FindNamed<Button>(cascadedPage, "DrawerCloseBtn")!;
            var cascCheck = FindNamed<CheckBox>(cascadedPage, "SubCascadedToggleCheck")!;
            assert(titleText.Visibility == Visibility.Collapsed && closeBtn.Visibility == Visibility.Collapsed
                && cascCheck.Visibility == Visibility.Visible,
                "Embedded CascadedImagePage must hide redundant title & close button while keeping '多级级联' toggle");

            FindNamed<Button>(view, "RightTabListBtn")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(app.FreqRightTab == FreqWorkbenchRightTab.SpurList && spurTable.Visibility == Visibility.Visible,
                "RightTabListBtn must return to SpurList table");

            // Collapse and expand upper mixer table + verify collapsed quick-switcher chips (no duplicate FocusMixerBadge)
            var collapseBtn = FindNamed<Button>(view, "ToggleUpperBtn")!;
            var mixerScroll = FindNamed<ScrollViewer>(view, "MixerTableScroll")!;
            var loStrip = FindNamed<Border>(view, "LoCompareStrip")!;
            var focusBadge = FindNamed<Border>(view, "FocusMixerBadge")!;
            var collapsedChips = FindNamed<WrapPanel>(view, "CollapsedMixerChipsPanel")!;

            collapseBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(mixerScroll.Visibility == Visibility.Collapsed && loStrip.Visibility == Visibility.Collapsed
                && focusBadge.Visibility == Visibility.Collapsed
                && collapsedChips.Visibility == Visibility.Visible && collapsedChips.Children.Count == 2,
                "Collapsing upper section must hide table/LO strip/FocusMixerBadge and show 2 quick-switcher chips");

            // Click 2nd collapsed chip -> switches to Mixer 2 while keeping FocusMixerBadge hidden
            var chip2 = collapsedChips.Children.OfType<Button>().ElementAt(1);
            app.StateChanged += view.Refresh;
            try
            {
                chip2.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally
            {
                app.StateChanged -= view.Refresh;
            }
            assert(app.SelectedMixerListIdx == 1 && focusBadge.Visibility == Visibility.Collapsed,
                "Clicking collapsed chip 2 must switch focus to Mixer 2 and keep FocusMixerBadge hidden");

            collapseBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(mixerScroll.Visibility == Visibility.Visible && focusBadge.Visibility == Visibility.Visible
                && collapsedChips.Visibility == Visibility.Collapsed,
                "Expanding upper section must restore mixer table & FocusMixerBadge and hide collapsed chip bar");
        });

        check("ux04_state_summary_and_diagnostic_navigation", app =>
        {
            app.LoadPreset(0);
            app.SidebarCollapsed = false;
            var previousTheme = ThemeManager.Current;
            var window = new MainWindow(app);
            try
            {
                var workbench = (FreqWorkbenchView)typeof(MainWindow)
                    .GetField("_freqWorkbenchView", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                var content = (FrameworkElement)window.Content;
                foreach (var theme in new[] { AppThemeMode.Light, AppThemeMode.Dark })
                {
                    ThemeManager.Apply(theme, persist: false);
                    foreach (int width in new[] { 1040, 1280, 1600 })
                    {
                        LayoutHeadless(content, width, 680);
                        assert(window.TopStateText.ActualWidth > 0 && window.ArchitectureButton.ActualHeight > 0 &&
                            window.TopSpecBtn.TranslatePoint(new Point(window.TopSpecBtn.ActualWidth, 0), content).X <= width,
                            $"Status header clipped at {width} in {theme}");
                    }
                }
                window.SideStateCombo.SelectedIndex = 1;
                assert(app.Project.ActiveState == 1 && window.TopStateText.Text.EndsWith(app.Project.States[1].Name, StringComparison.Ordinal),
                    "State switch must refresh header and evaluation");
                window.SideStateCombo.SelectedIndex = 0;
                app.ActiveNav = NavSection.FreqPlan;
                app.Notify();
                workbench.ToggleUpperBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                app.Project.Config.BandwidthMhz = 800;
                app.ActiveNav = NavSection.Plots;
                app.MarkChanged();
                app.Notify();
                window.ArchitectureButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                assert(app.ActiveNav == NavSection.FreqPlan && app.SelectedMixerListIdx == 1 &&
                    app.GetCachedEval().Stages[app.SelectedStageIndex].ArchitectureWarning != null &&
                    workbench.MixerTableScroll.Visibility == Visibility.Visible, "Foldover must reveal second mixer");
                app.LoadPreset(0);
                app.Project.Config.TargetMaxNfDb = 0;
                app.MarkChanged();
                var nf = app.EvaluateCurrentSpecs().Single(c => c.Metric == SpecMetric.NoiseFigure);
                window.RevealSpec(nf);
                var stages = app.GetCachedEval().Stages;
                assert(!nf.Passed && app.ActiveNav == NavSection.Cascade &&
                    stages[app.SelectedStageIndex].NfContributionPct == stages.Max(s => s.NfContributionPct),
                    "NF link must locate largest contributor");
                app.LoadPreset(AppController.RequirementsPreset);
                assert(workbench.NoMixerPanel.Visibility == Visibility.Visible &&
                    workbench.AppendMixerButton.Visibility == Visibility.Collapsed, "Duplicate mixer action in empty plan");
            }
            finally
            {
                app.IsDirty = false;
                window.Close();
                ThemeManager.Apply(previousTheme, persist: false);
            }
        });

        check("unified_workbench_mainwindow_nav_redirect_and_1280x720_themes", app =>
        {
            // 1. MainWindow navigation consolidation (7 items, Ctrl+1..7) & legacy FreqSpur redirect
            var mw = new MainWindow(app);
            try
            {
                assert(mw.FindName("NavSpurBtn") == null, "MainWindow must remove separate NavSpurBtn");
                var lblFreq = (TextBlock)mw.FindName("LblFreqPlan")!;
                assert(lblFreq.Text == "频率规划", $"Expected consolidated nav label '频率规划', got '{lblFreq.Text}'");
                assert(mw.FileContextMenu.Items.OfType<MenuItem>().Any(item => item.Header?.ToString() == "工程定义…"),
                    "Project definition must be available in File");
                assert(mw.FindName("DefinitionButton") == null && mw.FindName("KeyFreqPlan") == null,
                    "Sidebar should omit project settings and shortcut badges");

                // Navigating to legacy NavSection.FreqSpur redirects cleanly to FreqPlan + Spectrum mode
                app.SpurChartViewMode = SpurChartMode.FreqMap;
                app.ActiveNav = NavSection.FreqSpur;
                app.Notify();
                assert(app.ActiveNav == NavSection.FreqPlan, $"Legacy FreqSpur must redirect to FreqPlan, got {app.ActiveNav}");
                assert(app.SpurChartViewMode == SpurChartMode.Spectrum,
                    $"Legacy FreqSpur redirect must focus spur spectrum when coming from FreqMap, got {app.SpurChartViewMode}");
            }
            finally
            {
                app.IsDirty = false;
                mw.Close();
            }

            // 2. 1280x720 Light & Dark theme layout stability across RX, TX, and 0-mixer presets
            var origTheme = ThemeManager.Current;
            try
            {
                var view = new FreqWorkbenchView(app);
                foreach (var theme in new[] { AppThemeMode.Light, AppThemeMode.Dark })
                {
                    ThemeManager.Apply(theme, persist: false);
                    foreach (int preset in new[] { 0, 1, 3 })
                    {
                        app.LoadPreset(preset);
                        view.Refresh();
                        LayoutHeadless(view, 1280, 720);

                        var topBar = FindNamed<Border>(view, "FreqWorkbenchTopBar")!;
                        assert(Math.Abs(topBar.ActualHeight - 46.0) < 0.5,
                            $"[{theme}/P{preset}] TopBar height must remain 46px at 1280x720, got {topBar.ActualHeight}");

                        if (preset != 3)
                        {
                            var mixerScroll = FindNamed<ScrollViewer>(view, "MixerTableScroll")!;
                            var leftCol = FindNamed<ColumnDefinition>(view, "SpurLeftCol")!;
                            assert(mixerScroll.ScrollableWidth < 1.0,
                                $"[{theme}/P{preset}] Mixer table must not clip horizontally at 1280x720 (scrollW={mixerScroll.ScrollableWidth:F1})");
                            assert(leftCol.ActualWidth >= 380.0 - 0.5,
                                $"[{theme}/P{preset}] Left analysis pane must stay >= 380px at 1280x720 (got {leftCol.ActualWidth:F1})");
                        }
                    }
                }
            }
            finally
            {
                ThemeManager.Apply(origTheme, persist: false);
            }
        });
    }

    private static System.Collections.IList GetRowHandles(FreqWorkbenchView view) =>
        (System.Collections.IList)typeof(FreqWorkbenchView)
            .GetField("_rowHandles", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(view)!;

    private static T GetRowProp<T>(object? rowHandle, string propName) =>
        (T)rowHandle!.GetType().GetProperty(propName)!.GetValue(rowHandle)!;

    private static T GetPrivateField<T>(object instance, string fieldName) =>
        (T)instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private static void LayoutHeadless(FrameworkElement fe, double width, double height)
    {
        fe.Width = width;
        fe.Height = height;
        fe.Measure(new Size(width, height));
        fe.Arrange(new Rect(0, 0, width, height));
        fe.UpdateLayout();
    }

    private static T? FindNamed<T>(FrameworkElement root, string name) where T : class =>
        root.FindName(name) as T;
}
