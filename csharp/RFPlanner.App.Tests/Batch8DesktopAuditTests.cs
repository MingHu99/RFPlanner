using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using RFPlanner.App;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Tests;

/// <summary>
/// 100% silent headless WPF + AppController Batch 8 regression suite (ZERO Window.Show() popups).
/// </summary>
internal static class Batch8DesktopAuditTests
{
    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_app_b8_{tag}_{Guid.NewGuid():N}");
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
        check("b8_app_coupler_inline_gain_bypassed_att_and_custom_lib_s2p", app =>
        {
            // 1. Coupler Coupled-port inline gain edit in State 0 (floor clamp) and State 1 (no double -20 dB!)
            app.InsertStageAt(StageKind.Coupler, 0);
            var cpl = app.Project.Stages[0];
            cpl.CouplerIsCoupledPort = true;
            cpl.CouplerCouplingDb = 20.0;
            cpl.GainDb = -24.0;
            app.Notify();

            // Nominal state floor clamp: typing -5 dB on a 20 dB coupled port must clamp to -20 dB (not -5 dB!)
            app.SelectState(0);
            app.SetStageGainInline(0, -5.0);
            assert(Math.Abs(cpl.GainDb - (-20.0)) < 1e-6, $"Nominal Coupled Coupler inline gain must clamp to -20 dB, got {cpl.GainDb}");

            // State 1 delta: setting -22 dB on a -20 dB coupled port must store delta = -2 dB (NOT -21.3 dB!)
            app.SelectState(1);
            app.SetStageGainInline(0, -22.0);
            double storedDelta = app.Project.States[1].StageGainDeltas[cpl.Id];
            assert(Math.Abs(storedDelta - (-2.0)) < 1e-6,
                $"State 1 Coupled Coupler inline gain delta expected -2.0 dB, got {storedDelta:F2} dB");

            // 2. Bypassed attenuator StepAttenuationAt / SetAttenuationAt must be strict no-ops
            int attIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Attenuator);
            assert(attIdx >= 0, "Expected attenuator in default project");
            app.SelectState(0);
            double origGain = app.Project.Stages[attIdx].GainDb;
            app.ToggleBypassAt(attIdx);
            assert(app.Project.Stages[attIdx].Bypassed, "Attenuator should be bypassed");
            app.StepAttenuationAt(attIdx, 2.0);
            app.SetAttenuationAt(attIdx, 12.0);
            assert(Math.Abs(app.Project.Stages[attIdx].GainDb - origGain) < 1e-6,
                $"Bypassed attenuator GainDb must not be overwritten (expected {origGain}, got {app.Project.Stages[attIdx].GainDb})");

            // 3. InsertStageFromLibrary & ReplaceStageFromLibrary load S2P from custom SQLite library root on G:
            string dir = CreateWorkTempDir("custom_lib_s2p");
            try
            {
                string dbPath = Path.Combine(dir, "rfplanner_library.db");
                var customLib = ComponentLibrary.OpenDatabase(dbPath, dir, migrateLegacyJson: false, seedBuiltins: false);
                var entry = new LibraryEntry
                {
                    Id = "cust_s2p_amp",
                    Vendor = "TestVendor",
                    Stage = new Stage { Name = "CustomLNA", PartNumber = "CLNA-1", Kind = StageKind.Amplifier, GainDb = 19.0, NfDb = 1.4 }
                };
                customLib.UpsertEntry(entry);
                string s2pSrc = Path.Combine(dir, "sample.s2p");
                File.WriteAllText(s2pSrc, "! Sample\n# GHZ S DB R 50\n1.0 -15 0 19.0 0 -30 0 -15 0\n20.0 -15 0 18.0 0 -30 0 -15 0\n");
                customLib.AttachAssetFile(entry.Id, LibraryAssetKind.S2p, s2pSrc);

                string prefsPath = Path.Combine(dir, "prefs.json");
                var customApp = new AppController(customLib, UserPreferences.LoadOrDefault(prefsPath));
                var loadedEntry = customLib.GetById(entry.Id)!;
                customApp.InsertStageFromLibrary(loadedEntry, 0);
                string insId = customApp.Project.Stages[0].Id;
                assert(customApp.S2pMap.ContainsKey(insId), "InsertStageFromLibrary must load S2P from custom library root");

                customApp.ReplaceStageFromLibrary(1, loadedEntry);
                string repId = customApp.Project.Stages[1].Id;
                assert(customApp.S2pMap.ContainsKey(repId), "ReplaceStageFromLibrary must load S2P from custom library root");
            }
            finally
            {
                TryCleanupDir(dir);
            }
        });

        check("b8_app_sfb_auto_select_state_isolation_callouts_and_spur_restore", app =>
        {
            // 1. ToggleSfbAutoSelect isolates State 1 via StageChannelOverrides & syncs State 0 ActiveChannel
            app.InsertStageAt(StageKind.SwitchFilterBank, 0);
            var sfb = app.Project.Stages[0];
            var fb = sfb.FilterBank!;
            fb.AutoSelectByFreq = true;
            fb.ActiveChannel = 0;

            app.SelectState(1);
            app.ToggleSfbAutoSelect(0, false);
            assert(fb.AutoSelectByFreq, "State 1 ToggleSfbAutoSelect must NOT mutate nominal AutoSelectByFreq flag");
            assert(app.Project.States[1].StageChannelOverrides.ContainsKey(sfb.Id),
                "State 1 ToggleSfbAutoSelect must record an isolated StageChannelOverrides entry");

            app.SelectState(0);
            app.ToggleSfbAutoSelect(0, false);
            assert(!fb.AutoSelectByFreq, "State 0 ToggleSfbAutoSelect must toggle nominal AutoSelectByFreq to false");
            assert(fb.ActiveChannel >= 0 && fb.ActiveChannel < fb.Channels.Count, "State 0 ActiveChannel must be synced");

            // 2. CollectPinnedCallouts preserves unregistered ChartKeys
            app.Project.AnalysisSettings ??= new ProjectAnalysisSettings();
            app.Project.AnalysisSettings.PinnedCallouts =
            [
                new PinnedCalloutRecord { ChartKey = "unmounted_view_key", ContextKey = "ctx1" }
            ];
            app.CaptureProjectAnalysisSettings();
            assert(app.Project.AnalysisSettings.PinnedCallouts.Any(c => c.ChartKey == "unmounted_view_key"),
                "CollectPinnedCallouts must preserve saved callouts for unregistered/unmounted chart keys");

            // 3. RestoreProjectAnalysisSettings rejects invalid manual Spur values & re-calibrates WhatIF range
            app.Project.AnalysisSettings.SpurManualRangeOverride = true;
            app.Project.AnalysisSettings.SpurRfStartMhz = double.NaN;
            app.Project.AnalysisSettings.SpurRfStopMhz = -50.0;
            app.Project.AnalysisSettings.SpurIfBwMhz = 0.0;
            app.Project.AnalysisSettings.SpurManualPowerOverride = true;
            app.Project.AnalysisSettings.SpurRfInputDbm = double.PositiveInfinity;
            app.RestoreProjectAnalysisSettings();
            assert(double.IsFinite(app.SpurRfStartMhz) && app.SpurRfStartMhz > 0 && app.SpurRfStopMhz >= app.SpurRfStartMhz,
                "Invalid NaN/negative Spur RF bounds must be sanitized on restore");
            assert(double.IsFinite(app.SpurIfBwMhz) && app.SpurIfBwMhz >= 0.01,
                "Invalid Spur IF BW must be sanitized on restore");
            assert(double.IsFinite(app.SpurRfInputDbm),
                "Invalid Infinity Spur RF power must be sanitized on restore");
        });

        check("b8_spur_view_mixer2_split_lock_oob_and_matrix_cancel", app =>
        {
            var view = new FreqWorkbenchView(app);
            LayoutHeadless(view, 1040, 720);

            var leftCol = FindNamed<ColumnDefinition>(view, "SpurLeftCol")!;
            var rightCol = FindNamed<ColumnDefinition>(view, "SpurRightCol")!;
            var oobCheck = FindNamed<CheckBox>(view, "ShowOobSpursCheck")!;
            var spurTable = FindNamed<DataGrid>(view, "SpurTable")!;
            var spurMatrix = FindNamed<SpurMatrixControl>(view, "SpurMatrix")!;
            var overrideChips = FindNamed<WrapPanel>(view, "OverrideChipsPanel")!;

            // 1. Left pane locked against right pane encroachment
            assert(leftCol.MinWidth >= 380.0, $"SpurLeftCol.MinWidth should lock left pane (>=380), got {leftCol.MinWidth}");
            double avail = Math.Max(view.ActualWidth - 36.0, 560.0);
            assert(rightCol.MaxWidth <= avail - leftCol.MinWidth + 1.0,
                $"SpurRightCol.MaxWidth ({rightCol.MaxWidth}) must prevent squeezing left pane below {leftCol.MinWidth}");
            assert(overrideChips.Parent is DockPanel, "OverrideChipsPanel must sit inside DockPanel (not horizontal StackPanel) so chips wrap");

            // 2. Switch to Mixer 2 (S16): selection cleared, right tab hides OOB checkbox on Matrix tab
            app.SelectedMixerListIdx = 1;
            view.Refresh();
            LayoutHeadless(view, 1040, 720);
            assert(spurTable.SelectedIndex == -1, "Switching to Mixer 2 must clear SpurTable.SelectedIndex");
            assert(leftCol.ActualWidth >= leftCol.MinWidth - 1.0,
                $"On Mixer 2, left pane width ({leftCol.ActualWidth}) must remain locked >= {leftCol.MinWidth}");

            // Switch right tab to m×n Matrix -> OOB checkbox hidden
            app.SpurRightShowMatrix = true;
            view.Refresh();
            assert(oobCheck.Visibility == Visibility.Collapsed, "ShowOobSpursCheck must hide on m×n Matrix tab");
            app.SpurRightShowMatrix = false;
            view.Refresh();
            assert(oobCheck.Visibility == Visibility.Visible, "ShowOobSpursCheck must reappear on Spur List tab");

            // 3. Implicit mixer switch (bypassing Mixer 1 while Mixer 1 had manual RF override) resets Mixer 2 to chain RF!
            app.SelectedMixerListIdx = 0;
            app.SyncSpurFromActiveMixer();
            app.SpurManualRangeOverride = true;
            app.SpurRfStartMhz = 9100.0;
            app.SpurRfStopMhz = 9500.0;
            view.Refresh();

            int mix1Idx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Mixer);
            app.ToggleBypassAt(mix1Idx); // Mixer 2 becomes active index 0 implicitly!
            view.Refresh();
            assert(!app.SpurManualRangeOverride && Math.Abs(app.SpurRfStartMhz - 9100.0) > 100.0,
                $"Implicit switch to Mixer 2 must clear Mixer 1 manual override (9100 MHz) and sync Mixer 2 chain RF (got ov={app.SpurManualRangeOverride}, rfStart={app.SpurRfStartMhz})");

            // 4. SpurMatrixControl.Bind cancels pending edit when table reference changes
            var tblA = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            var tblB = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level7DoubleBalanced);
            spurMatrix.Bind(tblA, 5, -20.0, 13.0, editBaseline: true);
            var editField = typeof(SpurMatrixControl).GetField("_editingCell", BindingFlags.NonPublic | BindingFlags.Instance)!;
            editField.SetValue(spurMatrix, ((int, int)?)(2, 1));
            spurMatrix.Bind(tblB, 5, -20.0, 7.0, editBaseline: true);
            assert(editField.GetValue(spurMatrix) == null,
                "SpurMatrixControl.Bind must cancel active inline edit when bound to a different MixerSpurTable");
        });

        check("b8_freqplan_split_lock_and_cascaded_bypass_filter_reset", app =>
        {
            var fp = new FreqWorkbenchView(app);
            LayoutHeadless(fp, 1100, 760);

            // Switch right panel to CascadedImages tab & left panel to FreqMap view
            app.FreqRightTab = FreqWorkbenchRightTab.CascadedImages;
            app.SpurChartViewMode = SpurChartMode.FreqMap;
            fp.Refresh();
            LayoutHeadless(fp, 1100, 760);

            var leftCol = FindNamed<ColumnDefinition>(fp, "SpurLeftCol")!;
            var rightCol = FindNamed<ColumnDefinition>(fp, "SpurRightCol")!;
            var mixerScroll = FindNamed<ScrollViewer>(fp, "MixerTableScroll")!;
            var subPage = FindNamed<CascadedImagePage>(fp, "CascadedSubPage")!;
            var detailGrid = FindNamed<DataGrid>(subPage, "FormulaDetailGrid")!;

            assert(leftCol.MinWidth >= 380.0, $"FreqWorkbench SpurLeftCol.MinWidth should lock left pane (>=380), got {leftCol.MinWidth}");
            assert(leftCol.ActualWidth >= 380.0, $"FreqWorkbench left pane actual width ({leftCol.ActualWidth}) must remain >= 380");
            assert(rightCol.MaxWidth <= (fp.ActualWidth - 36.0) - leftCol.MinWidth + 1.0,
                $"FreqWorkbench SpurRightCol.MaxWidth ({rightCol.MaxWidth}) must prevent crushing left pane below {leftCol.MinWidth}");
            assert(mixerScroll.ScrollableWidth < 1.0,
                $"At 1100px width, unified mixer table must fit without horizontal clipping (scrollableWidth={mixerScroll.ScrollableWidth:F1})");
            assert(ScrollViewer.GetHorizontalScrollBarVisibility(detailGrid) == ScrollBarVisibility.Auto,
                "CascadedImagePage FormulaDetailGrid must allow Auto horizontal scrollbar");

            // Also verify Unified Global Frequency Axis mode renders cleanly without crash on tightly packed S16 bands
            var mapCanvas = FindNamed<FreqPlanMapCanvas>(fp, "PlanMapCanvas")!;
            mapCanvas.PerStageAutoScale = false;
            LayoutHeadless(fp, 1100, 760);
            assert(mapCanvas.ActualHeight >= 150.0, $"FreqPlanMapCanvas global axis height should accommodate spacious 2-lane layout, got {mapCanvas.ActualHeight}");

            // Switch CascadedImagePage to "仅级联" filter, then bypass Mixer 2 -> must auto-reset to All so rows aren't trapped empty!
            var extraClick = typeof(CascadedImagePage).GetMethod("FilterExtra_Click", BindingFlags.NonPublic | BindingFlags.Instance)!;
            extraClick.Invoke(subPage, [subPage, new RoutedEventArgs()]);

            var mixers = app.Project.Stages.Select((s, i) => (s, i)).Where(x => x.s.Kind == StageKind.Mixer).ToList();
            assert(mixers.Count >= 2, "Default RX template should have 2 mixers");
            app.ToggleBypassAt(mixers[1].i);
            fp.Refresh();

            assert(detailGrid.Items.Count > 0,
                "Bypassing Mixer 2 while '仅级联' filter was active must reset to All so single-stage image rows stay visible");
            assert(subPage.DrawerTopBar.Visibility == Visibility.Collapsed &&
                ScrollViewer.GetVerticalScrollBarVisibility(detailGrid) == ScrollBarVisibility.Auto,
                "Single mixer should have no empty toolbar or reserved scrollbar");
            app.ToggleBypassAt(mixers[1].i);
            fp.Refresh();
            assert(subPage.DrawerTopBar.Visibility == Visibility.Visible, "Cascade toolbar must return for two mixers");
        });

        check("b8_phasenoise_sparam_dark_mode_and_narrow_layout", app =>
        {
            var pn = new PhaseNoiseView(app);
            LayoutHeadless(pn, 1020, 720);

            var pnHeaders = findTextBlocks(pn).Where(t => t.Text is "积分与倒易混频" or "SSB 相噪模板 L(f) · dBc/Hz").ToList();
            assert(pnHeaders.Count == 2, $"Expected 2 PhaseNoise rail section headers, got {pnHeaders.Count}");
            foreach (var h in pnHeaders)
                assert(h.ReadLocalValue(TextBlock.ForegroundProperty) != DependencyProperty.UnsetValue,
                    $"PhaseNoise header '{h.Text}' must bind Foreground to TextPrimaryBrush for Dark Mode");

            var ssbHdr = pnHeaders.First(t => t.Text.Contains("SSB 相噪模板"));
            assert(ssbHdr.Parent is StackPanel, "SSB template header must sit above OCXO/PLL/YIG row, not share a narrow DockPanel");

            // Narrow width auto-collapses PhaseNoise rail
            LayoutHeadless(pn, 780, 700);
            var pnRailCard = FindNamed<Border>(pn, "PnRailCard")!;
            assert(pnRailCard.Visibility == Visibility.Collapsed, "PhaseNoise rail should auto-collapse below 860px");

            var sp = new SParamView(app);
            LayoutHeadless(sp, 1020, 720);
            var s2pHdr = findTextBlocks(sp).FirstOrDefault(t => t.Text == "关联 S2P");
            assert(s2pHdr != null && s2pHdr.ReadLocalValue(TextBlock.ForegroundProperty) != DependencyProperty.UnsetValue,
                "SParam '关联 S2P' header must bind Foreground to TextPrimaryBrush for Dark Mode");
            var smithOpts = FindNamed<StackPanel>(sp, "SmithTraceOptions")!;
            assert(smithOpts.Parent is WrapPanel, "SParam SmithTraceOptions must sit inside WrapPanel to prevent tab clipping");

            LayoutHeadless(sp, 780, 700);
            var spRail = FindNamed<ScrollViewer>(sp, "SParamRailScroller")!;
            assert(spRail.Visibility == Visibility.Collapsed, "SParam rail should auto-collapse below 860px");
        });

        check("b8_library_fastvirtualtable_hscroll_and_chips_row", app =>
        {
            var libView = new LibraryToolsView(app);
            LayoutHeadless(libView, 750, 680);

            var tbl = FindNamed<FastVirtualTable>(libView, "LibraryTable")!;
            assert(tbl.HorizontalScrollMaximum > 100.0,
                $"At 750px drawer width, FastVirtualTable must expose horizontal scroll for 994px columns (got max={tbl.HorizontalScrollMaximum:F1})");

            // Activate a filter -> ActiveChipsBar appears in its dedicated Grid.Row=1 with spacious width
            var gainClick = typeof(LibraryToolsView).GetMethod("GainGe15_Click", BindingFlags.NonPublic | BindingFlags.Instance)!;
            gainClick.Invoke(libView, [libView, new RoutedEventArgs()]);
            LayoutHeadless(libView, 750, 680);

            var chipsBar = FindNamed<Border>(libView, "ActiveChipsBar")!;
            assert(chipsBar.Visibility == Visibility.Visible, "ActiveChipsBar should become visible when Gain >= 15 filter is active");
            assert(Grid.GetRow(chipsBar) == 1, "ActiveChipsBar must reside in dedicated Grid.Row=1, not inside cramped Row 0 toolbar");
            assert(chipsBar.ActualWidth >= 600.0, $"ActiveChipsBar should span full drawer width (>=600), got {chipsBar.ActualWidth:F1}");
        });

        check("b8_mainwindow_dirty_badge_plots_diagram_and_cascade_trimming", app =>
        {
            // 1. PlotsView 5 KPI value TextBlocks have CharacterEllipsis
            var plots = new PlotsView(app);
            foreach (string name in new[] { "PlotKpiGain", "PlotKpiNf", "PlotKpiBackoff", "PlotKpiIp1", "PlotKpiIp3" })
            {
                var tb = FindNamed<TextBlock>(plots, name)!;
                assert(tb.TextTrimming == TextTrimming.CharacterEllipsis, $"PlotsView {name} must set TextTrimming=CharacterEllipsis");
            }

            // 2. DiagramView CustomActionStrip is a WrapPanel
            var diag = new DiagramView(app);
            var actionStrip = FindNamed<WrapPanel>(diag, "CustomActionStrip");
            assert(actionStrip != null, "DiagramView CustomActionStrip must be a WrapPanel");

            // 3. CascadeView TopKpiRibbon labels have CharacterEllipsis
            var cascade = new CascadeView(app);
            LayoutHeadless(cascade, 1180, 760);
            var ribbon = FindNamed<UniformGrid>(cascade, "TopKpiRibbon")!;
            var labelTbs = findTextBlocks(ribbon).Where(t => t.FontSize >= 12.0 && t.FontWeight == FontWeights.Normal).ToList();
            assert(labelTbs.Count > 0 && labelTbs.All(t => t.TextTrimming == TextTrimming.CharacterEllipsis),
                "CascadeView TopKpiRibbon labels must all use CharacterEllipsis");

            // 4. MainWindow DirtyBadge stays visible inside 2-column Grid even with ultra-long project name (silent — measure root Content without Show()!)
            var win = new MainWindow(app);
            app.Project.Config.Name = new string('超', 80) + "长宽带多级变频射频接收机工程名称验证";
            app.MarkAnalysisSettingsChanged(fullNotify: true);
            var rootContent = win.Content as FrameworkElement;
            assert(rootContent != null, "MainWindow root Content missing");
            LayoutHeadless(rootContent!, 980, 720);

            var titleTb = FindNamed<TextBlock>(win, "HeaderProjectTitle")!;
            var dirtyBadge = FindNamed<TextBlock>(win, "DirtyBadge")!;
            assert(dirtyBadge.Visibility == Visibility.Visible && dirtyBadge.ActualWidth > 0,
                $"MainWindow DirtyBadge must remain visible at 980px with long title (vis={dirtyBadge.Visibility}, w={dirtyBadge.ActualWidth:F1})");
            assert(double.IsPositiveInfinity(titleTb.MaxWidth),
                "HeaderProjectTitle should rely on Grid column constraint instead of hardcoded MaxWidth=420");
        });
    }
}
