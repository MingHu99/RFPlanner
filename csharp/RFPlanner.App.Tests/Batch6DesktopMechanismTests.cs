using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RFPlanner.App;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Tests;

internal static class Batch6DesktopMechanismTests
{
    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new DispatcherOperationCallback(_ =>
        {
            frame.Continue = false;
            return null;
        }), null);
        Dispatcher.PushFrame(frame);
    }

    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_app_b6_{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryCleanupDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
    }

    private static Window CreateSilentHostWindow(double w, double h, object content) => new()
    {
        Width = w,
        Height = h,
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -32000,
        Top = -32000,
        ShowInTaskbar = false,
        ShowActivated = false,
        WindowStyle = WindowStyle.None,
        AllowsTransparency = true,
        Background = Brushes.Transparent,
        Opacity = 0.0,
        Content = content
    };

    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("b6_cascade_inspector_reentrancy_no_duplicate_and_no_stale_grid", app =>
        {
            var view = new CascadeView(app);
            var host = CreateSilentHostWindow(1280, 820, view);
            app.StateChanged += view.Refresh;
            try
            {
                host.Show();
                PumpDispatcher();
                int ampIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Amplifier && !s.Bypassed);
                int otherIdx = ampIdx == 0 ? 1 : 0;
                assert(ampIdx >= 0, "Expected active Amplifier stage");
                app.SelectStage(ampIdx);
                PumpDispatcher();

                int normalChildCount = view.SummaryCol3.Children.Count;
                assert(normalChildCount > 0, "SummaryCol3 should be populated");

                // Focus the inline Gain TextBox inside SummaryCol3 and edit it without pressing Enter
                TextBox? gainBox = null;
                foreach (var child in view.SummaryCol3.Children.OfType<Border>())
                {
                    if (child.Child is DockPanel dp)
                    {
                        var tb = dp.Children.OfType<TextBox>().FirstOrDefault();
                        if (tb != null) { gainBox = tb; break; }
                    }
                }
                assert(gainBox != null, "Expected editable Gain TextBox in SummaryCol3");
                gainBox!.Focus();
                Keyboard.Focus(gainBox);
                gainBox.Text = "23.5";

                // Directly switch selected stage while inline Gain TextBox still holds keyboard focus:
                // SummaryCol3.Children.Clear() triggers synchronous LostKeyboardFocus -> TryCommit() -> Notify() -> nested Refresh()!
                app.SelectStage(otherIdx);
                PumpDispatcher();

                assert(Math.Abs(app.Project.Stages[ampIdx].GainDb - 23.5) < 1e-4,
                    $"Focused inline Gain edit must commit to S{ampIdx + 1} before switch, got {app.Project.Stages[ampIdx].GainDb}");
                assert(view.SummaryCol3.Children.Count <= normalChildCount + 2,
                    $"Re-entrant SummaryCol3 rebuild must NOT duplicate inspector rows (normal={normalChildCount}, got={view.SummaryCol3.Children.Count})");
                var rowAmp = view.GridPanoramic.Items.OfType<CascadeView.CascadeRowVm>().First(r => r.StageIndex == ampIdx);
                assert(rowAmp.Gain.Contains("23.5", StringComparison.Ordinal),
                    $"Outer Refresh must NOT overwrite DataGrid with stale pre-commit gain, got '{rowAmp.Gain}'");
            }
            finally
            {
                app.StateChanged -= view.Refresh;
                host.Close();
            }
        });

        check("b6_select_sfb_channel_does_not_poison_eval_cache_and_keeps_iip3", app =>
        {
            app.LoadPreset(3); // Blank chain
            app.InsertStageAt(StageKind.SwitchFilterBank, 0);
            var sfb = app.Project.Stages[0];
            var fb = sfb.EnsureFilterBank();
            fb.AutoSelectByFreq = false;
            fb.Channels[0].InsertionLossDb = 2.0;
            fb.Channels[1].InsertionLossDb = 7.5;
            fb.ActiveChannel = 0;
            sfb.GainDb = -2.0;
            sfb.NfDb = 2.0;
            sfb.Oip3Dbm = 45.0; // IIP3 = 47.0 dBm
            app.MarkChanged();

            var ev0 = app.GetCachedEval();
            double iip3Before = ev0.Stages[0].StageOip3Dbm!.Value - ev0.Stages[0].StageGainDb;

            // Switch to Channel 1 (IL = 7.5 dB) in State 0: _evalCache must reflect -7.5 dB AND constant IIP3 = 47.0 dBm!
            app.SelectSfbChannel(0, 1);
            var ev1 = app.GetCachedEval();
            assert(Math.Abs(ev1.Stages[0].StageGainDb - (-7.5)) < 1e-4,
                $"SelectSfbChannel must not poison _evalCache with old gain, got {ev1.Stages[0].StageGainDb:F2}");
            assert(Math.Abs(ev1.Stages[0].StageOip3Dbm!.Value - ev1.Stages[0].StageGainDb - iip3Before) < 1e-3,
                $"SelectSfbChannel must preserve IIP3={iip3Before:F2}, got OIP3={ev1.Stages[0].StageOip3Dbm:F2}, G={ev1.Stages[0].StageGainDb:F2}");
        });

        check("b6_cascade_datagrid_preserves_formatted_clamped_display_after_commit", app =>
        {
            var view = new CascadeView(app);
            var host = CreateSilentHostWindow(1280, 820, view);
            app.StateChanged += view.Refresh;
            try
            {
                host.Show();
                PumpDispatcher();

                // Passive stage S1 (index 0): begin editing Gain cell, type positive "6", commit via DataGrid
                int passiveIdx = app.Project.Stages.FindIndex(s => s.Kind.IsPassive() && s.Kind != StageKind.SwitchFilterBank);
                assert(passiveIdx >= 0, "Expected passive stage in preset");
                view.GridPanoramic.SelectedIndex = passiveIdx;
                view.GridPanoramic.CurrentCell = new DataGridCellInfo(view.GridPanoramic.Items[passiveIdx], view.ColPanGain);
                view.GridPanoramic.BeginEdit();
                PumpDispatcher();

                var cellContent = view.ColPanGain.GetCellContent(view.GridPanoramic.Items[passiveIdx]) as TextBox;
                if (cellContent != null)
                {
                    cellContent.Text = "6";
                    view.GridPanoramic.CommitEdit(DataGridEditingUnit.Cell, true);
                    view.GridPanoramic.CommitEdit(DataGridEditingUnit.Row, true);
                    PumpDispatcher();
                    var row = view.GridPanoramic.Items.OfType<CascadeView.CascadeRowVm>().First(r => r.StageIndex == passiveIdx);
                    assert(row.Gain.StartsWith("-", StringComparison.Ordinal) && row.Gain.Contains("6.0", StringComparison.Ordinal),
                        $"DataGrid must keep formatted clamped passive gain '-6.0' after commit, got '{row.Gain}'");
                }
            }
            finally
            {
                app.StateChanged -= view.Refresh;
                host.Close();
            }
        });

        check("b6_phase_noise_profiles_pruned_and_id_synced_across_delete_replace_reorder", app =>
        {
            // Initialize persistent PhaseNoise profiles for both active mixers in DualConversion20StageRx
            var pn0 = app.GetPhaseNoiseProfile(0);
            var pn1 = app.GetPhaseNoiseProfile(1);
            string id0 = pn0.StageId!;
            string id1 = pn1.StageId!;
            double lo0Orig = pn0.CarrierFreqMhz;
            double lo1Orig = pn1.CarrierFreqMhz;
            assert(!string.IsNullOrEmpty(id0) && !string.IsNullOrEmpty(id1) && id0 != id1, "Expected two distinct mixer StageIds");

            // Bypass mixer 0 and Save: SyncPhaseNoiseProfilesToChain must match by StageId (never overwrite pn0 with LO1!)
            int mix0Idx = app.Project.Stages.FindIndex(s => s.Id == id0);
            app.ToggleBypassAt(mix0Idx);
            string tmpDir = CreateWorkTempDir("pn_sync");
            try
            {
                string savePath = Path.Combine(tmpDir, "pn_test.rfp.json");
                app.SaveToFile(savePath);
                var savedPn0 = app.Project.PhaseNoiseProfiles!.First(p => p.StageId == id0);
                var savedPn1 = app.Project.PhaseNoiseProfiles!.First(p => p.StageId == id1);
                assert(Math.Abs(savedPn0.CarrierFreqMhz - lo0Orig) < 1.0,
                    $"Bypassed mixer 0's profile must keep its own LO ({lo0Orig:F0}), got {savedPn0.CarrierFreqMhz:F0}");
                assert(Math.Abs(savedPn1.CarrierFreqMhz - lo1Orig) < 1.0,
                    $"Mixer 1's profile must keep its own LO ({lo1Orig:F0}), got {savedPn1.CarrierFreqMhz:F0}");

                // Deleting mixer 0 must prune its orphan PhaseNoiseProfile
                app.DeleteStageAt(mix0Idx);
                assert(!app.Project.PhaseNoiseProfiles!.Any(p => p.StageId == id0),
                    "DeleteStageAt must prune the deleted mixer's PhaseNoiseProfile");

                // Replacing mixer 1 with an Amplifier must also prune mixer 1's PhaseNoiseProfile
                int mix1Idx = app.Project.Stages.FindIndex(s => s.Id == id1);
                var ampEntry = new LibraryEntry
                {
                    Id = "lib-amp-rep", Vendor = "Test",
                    Stage = Stage.DefaultForKind(StageKind.Amplifier, "lib-amp-rep")
                };
                app.ReplaceStageFromLibrary(mix1Idx, ampEntry);
                assert(!app.Project.PhaseNoiseProfiles!.Any(p => p.StageId == id1),
                    "ReplaceStageFromLibrary(Mixer -> Amplifier) must prune orphan PhaseNoiseProfile");
            }
            finally
            {
                TryCleanupDir(tmpDir);
            }
        });

        check("b6_chart_callouts_survive_chain_undo_redo_without_invalidating_mc", app =>
        {
            var fakeCallouts = new List<PinnedCalloutRecord>
            {
                new() { ChartKey = "plots", ContextKey = "cascade", DataX = 3.0, DataY = 20.0, NormX = 0.4, NormY = 0.3 }
            };
            app.RegisterChartCalloutSync("plots",
                () => fakeCallouts.Select(c => c.Clone()).ToList(),
                imported => { fakeCallouts = imported.Select(c => c.Clone()).ToList(); });

            // Run Monte Carlo so McDirty == false, record ProjectRev
            _ = app.EnsureMonteCarloResult();
            assert(!app.McDirty, "McDirty should be false after EnsureMonteCarloResult");
            ulong revBefore = app.ProjectRev;

            // Pinning a chart callout must mark IsDirty WITHOUT bumping ProjectRev or McDirty!
            app.NotifyChartCalloutsMutated();
            assert(app.IsDirty, "NotifyChartCalloutsMutated must mark IsDirty");
            assert(app.ProjectRev == revBefore, "NotifyChartCalloutsMutated must not invalidate ProjectRev/RF caches");
            assert(!app.McDirty, "NotifyChartCalloutsMutated must not invalidate MonteCarlo cache (McDirty)");

            // Edit chain, add another callout, then Undo chain edit: live callout must survive!
            app.SetStageGainInline(2, 22.0);
            fakeCallouts.Add(new PinnedCalloutRecord { ChartKey = "plots", ContextKey = "cascade", DataX = 5.0, DataY = 10.0, NormX = 0.6, NormY = 0.5 });
            app.NotifyChartCalloutsMutated();
            assert(app.Undo(), "Chain Undo should succeed");
            assert(fakeCallouts.Count == 2, $"Chain Undo must preserve live PinnedCallouts (expected 2, got {fakeCallouts.Count})");
            assert(app.Redo(), "Chain Redo should succeed");
            assert(fakeCallouts.Count == 2, $"Chain Redo must preserve live PinnedCallouts (expected 2, got {fakeCallouts.Count})");
        });

        check("b6_save_as_rebases_undo_stack_relative_s2p_paths", app =>
        {
            string tmpDir = CreateWorkTempDir("saveas_undo");
            try
            {
                string dirA = Path.Combine(tmpDir, "dirA");
                string dirB = Path.Combine(tmpDir, "dirB");
                Directory.CreateDirectory(dirA);
                Directory.CreateDirectory(dirB);

                // Create a >256 KB S2P file inside dirA so it is NOT embedded and relies on relative S2pPath
                string bigS2p = Path.Combine(dirA, "big_lna.s2p");
                var sb = new System.Text.StringBuilder(300_000);
                sb.AppendLine("# MHZ S MA R 50");
                for (int i = 0; i < 6500; i++)
                    sb.AppendLine($"{1000.0 + i:F1} 0.10 0.0 5.0 0.0 0.01 0.0 0.10 0.0");
                File.WriteAllText(bigS2p, sb.ToString());

                app.LoadPreset(3);
                app.ApplyStageS2p(app.Project.Stages[0], bigS2p, ProjectStorage.LoadTouchstoneFile(bigS2p));
                app.SaveToFile(Path.Combine(dirA, "projA.rfp.json"));
                assert(app.Project.Stages[0].S2pPath == "big_lna.s2p",
                    $"Expected relative S2pPath in dirA, got '{app.Project.Stages[0].S2pPath}'");

                // Edit gain (pushes snapshot containing relative "big_lna.s2p" onto _undoStack), then Save As to dirB!
                app.SetStageGainInline(0, 12.0);
                string projB = Path.Combine(dirB, "projB.rfp.json");
                app.SaveToFile(projB);

                // Now Undo back to the pre-edit snapshot and save again in dirB: S2pPath must still resolve to big_lna.s2p!
                assert(app.Undo(), "Undo after Save As should succeed");
                string? resolved = ProjectStorage.ResolveStageS2pPath(app.Project.Stages[0].S2pPath, dirB);
                assert(resolved != null && File.Exists(resolved),
                    $"Undo after Save As must rebase _undoStack relative S2pPath so it resolves from dirB (path='{app.Project.Stages[0].S2pPath}')");
            }
            finally
            {
                TryCleanupDir(tmpDir);
            }
        });

        check("b6_spur_max_order_refreshes_top_spec_bus_and_mixerless_resets_spur_zoom", app =>
        {
            // 1. Mixer-less project load must reset Spur viewport zoom
            app.SpurSpectrumMinMhz = 500.0;
            app.SpurSpectrumMaxMhz = 1500.0;
            app.WhatIfManualZoom = true;
            app.LoadPreset(3); // BlankChain (no mixer)
            assert(app.SpurSpectrumMinMhz == null && app.SpurSpectrumMaxMhz == null && !app.WhatIfManualZoom,
                "Loading a mixer-less project must clear previous project's Spur viewport zoom");

            // 2. Changing SpurMaxOrder in FreqSpurView must update MainWindow's Top Spec Bus
            app.LoadPreset(0);
            app.Project.Config.TargetMaxSpurDbc = -95.0; // sensitive to higher-order spurs
            app.SpurMaxOrder = 5;
            var mw = new MainWindow(app);
            try
            {
                app.ActiveNav = NavSection.FreqSpur;
                app.Notify();
                var checks5 = app.EvaluateCurrentSpecs();
                var spur5 = checks5.First(c => c.Name == "混频带内杂散");
                // Switch SpurOrderCombo from index 0 (5th order) to index 2 (9th order)
                app.SpurMaxOrder = 5;
                var spurView = (FreqWorkbenchView)typeof(MainWindow)
                    .GetField("_freqWorkbenchView", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .GetValue(mw)!;
                spurView.SpurOrderCombo.SelectedIndex = 2; // 9th order -> triggers MarkAnalysisSettingsChanged(fullNotify: true)
                assert(app.SpurMaxOrder == 9, "SpurOrderCombo should update SpurMaxOrder to 9");
                var checks9 = app.EvaluateCurrentSpecs();
                int pass9 = checks9.Count(c => c.Passed);
                string expectedPrefix = $"规格 {pass9}/{checks9.Count}";
                assert(mw.TopSpecText.Text.StartsWith(expectedPrefix, StringComparison.Ordinal),
                    $"Top Spec Bus must immediately reflect SpurMaxOrder=9 ('{expectedPrefix}'), got '{mw.TopSpecText.Text}'");
            }
            finally
            {
                app.IsDirty = false;
                mw.Close();
            }
        });

        check("b6_sfb_enabled_bitmask_rebuilds_card_and_hidden_theme_dirty", app =>
        {
            // 1. SFB card structure signature must change when enabled bitmask changes with identical enabled count
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.SwitchFilterBank, 0);
            var sfb = app.Project.Stages[0];
            var fb = sfb.EnsureFilterBank(); // 4 channels: 0,1,2,3
            fb.AutoSelectByFreq = false;
            fb.ActiveChannel = 2;
            fb.Channels[0].Enabled = true;
            fb.Channels[1].Enabled = true;
            fb.Channels[2].Enabled = true;
            fb.Channels[3].Enabled = false; // bitmask 1110 (count=3)

            var view = new CascadeView(app);
            var sigMethod = typeof(CascadeView).GetMethod("ComputeCardStructureSignature", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            string sig1 = (string)sigMethod.Invoke(view, [app.GetCachedEval()])!;

            fb.Channels[0].Enabled = false;
            fb.Channels[3].Enabled = true; // bitmask 0111 (STILL count=3!)
            app.MarkChanged();
            string sig2 = (string)sigMethod.Invoke(view, [app.GetCachedEval()])!;
            assert(sig1 != sig2, $"SFB card signature must detect enabled-channel bitmask change (count=3): sig1='{sig1}', sig2='{sig2}'");

            // 2. Hidden RfSymbolIcon & FastVirtualTable must mark _themeDirty on theme switch while collapsed
            var sym = new RfSymbolIcon { Kind = StageKind.Amplifier, Visibility = Visibility.Collapsed };
            var tbl = new FastVirtualTable { Visibility = Visibility.Collapsed };
            var host = CreateSilentHostWindow(300, 200, new StackPanel { Children = { sym, tbl } });
            var prevTheme = ThemeManager.Current;
            try
            {
                host.Show();
                PumpDispatcher();
                ThemeManager.Apply(prevTheme == AppThemeMode.Dark ? AppThemeMode.Light : AppThemeMode.Dark);
                bool symDirty = (bool)typeof(RfSymbolIcon).GetField("_themeDirty", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(sym)!;
                bool tblDirty = (bool)typeof(FastVirtualTable).GetField("_themeDirty", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(tbl)!;
                assert(symDirty && tblDirty, $"Hidden controls must set _themeDirty on theme toggle (sym={symDirty}, tbl={tblDirty})");
                sym.Visibility = Visibility.Visible;
                tbl.Visibility = Visibility.Visible;
                PumpDispatcher();
                bool symCleared = !(bool)typeof(RfSymbolIcon).GetField("_themeDirty", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(sym)!;
                bool tblCleared = !(bool)typeof(FastVirtualTable).GetField("_themeDirty", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(tbl)!;
                assert(symCleared && tblCleared, "Making controls visible must flush _themeDirty and repaint");
            }
            finally
            {
                ThemeManager.Apply(prevTheme);
                host.Close();
            }
        });

        check("b6_diagram_undo_sync_save_coalesce_group_rename_and_freqplan_enter_normalize", app =>
        {
            string tmpDir = CreateWorkTempDir("diag_fp");
            try
            {
                // 1. DiagramView: MainWindow UndoBtn updates on project switch + Save resets text undo coalesce + Group rename safety
                var mw = new MainWindow(app);
                try
                {
                    app.ActiveNav = NavSection.Diagram;
                    app.DiagramMode = DiagramViewMode.CustomEditor;
                    app.Notify();

                    var diagView = (DiagramView)typeof(MainWindow)
                        .GetField("_diagramView", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                        .GetValue(mw)!;
                    var doc = diagView.CustomCanvas.Document;
                    doc.Groups.Clear();
                    doc.Nodes.Clear();
                    var gA = new DiagramGroupBox { Id = "gA", Title = "前端", X = 100, Y = 100, Width = 140, Height = 120, AutoFit = true };
                    var gB = new DiagramGroupBox { Id = "gB", Title = "中频", X = 400, Y = 100, Width = 140, Height = 120, AutoFit = true };
                    var nInsideA = new DiagramNode { Id = "nA1", Title = "LNA", Group = "前端", X = 120, Y = 130, Width = 80, Height = 50 };
                    var nOutsideA = new DiagramNode { Id = "nA2", Title = "FLT", Group = "前端", X = 280, Y = 130, Width = 80, Height = 50 };
                    var nB = new DiagramNode { Id = "nB1", Title = "IF", Group = "中频", X = 420, Y = 130, Width = 80, Height = 50 };
                    doc.Groups.AddRange([gA, gB]);
                    doc.Nodes.AddRange([nInsideA, nOutsideA, nB]);
                    diagView.CustomCanvas.SetDocument(doc, preserveSelection: false);

                    // Select gA via backing field and rename through "" -> "中频" -> "射频前端"
                    typeof(CustomDiagramCanvas).GetField("_selectedGroupId", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(diagView.CustomCanvas, "gA");
                    typeof(DiagramView).GetMethod("SyncInspector", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(diagView, null);

                    diagView.GroupTitleBox.Text = "";
                    diagView.GroupTitleBox.Text = "中频";
                    diagView.GroupTitleBox.Text = "射频前端";
                    assert(nInsideA.Group == "射频前端" && nOutsideA.Group == "射频前端",
                        $"Both inside & outside members of gA must survive empty-text rename (nA1='{nInsideA.Group}', nA2='{nOutsideA.Group}')");
                    assert(nB.Group == "中频",
                        $"Unrelated group gB member must NOT be hijacked during intermediate collision (nB1='{nB.Group}')");
                    assert(diagView.CanCustomUndo, "Group rename should push a custom undo entry");

                    // SaveToFile must reset _textUndoCoalesceKey so further typing creates a NEW undo boundary after save
                    string saveFile = Path.Combine(tmpDir, "diag.rfp.json");
                    app.SaveToFile(saveFile);
                    diagView.GroupTitleBox.Text = "射频前端V2";
                    assert(diagView.TryCustomUndo(), "Undo after save should revert only post-save edit");
                    assert(diagView.CustomCanvas.Document.Groups.First(g => g.Id == "gA").Title == "射频前端",
                        $"Undo after Save must stop at saved title '射频前端', got '{diagView.CustomCanvas.Document.Groups.First(g => g.Id == "gA").Title}'");

                    // Loading a new preset while on DiagramView must immediately disable MainWindow UndoBtn!
                    app.LoadPreset(3);
                    assert(!diagView.CanCustomUndo && !mw.UndoBtn.IsEnabled,
                        $"MainWindow UndoBtn must disable after project switch in DiagramView (CanCustomUndo={diagView.CanCustomUndo}, UndoBtn.IsEnabled={mw.UndoBtn.IsEnabled})");
                }
                finally
                {
                    app.IsDirty = false;
                    mw.Close();
                }

                // 2. FreqWorkbenchView: pressing Enter on LO ComboBox with "12.5G" normalizes displayed text to "12500"
                app.LoadPreset(0);
                app.SpurFreqUnit = FreqDisplayUnit.Mhz;
                var fpView = new FreqWorkbenchView(app);
                var fpHost = CreateSilentHostWindow(1100, 700, fpView);
                app.StateChanged += fpView.Refresh;
                try
                {
                    fpHost.Show();
                    PumpDispatcher();
                    var rowsField = typeof(FreqWorkbenchView).GetField("_rowHandles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                    var rows = (System.Collections.IList)rowsField.GetValue(fpView)!;
                    assert(rows.Count > 0, "Expected mixer rows in FreqWorkbenchView");
                    var firstRow = rows[0]!;
                    var loCombo = (ComboBox)firstRow.GetType().GetProperty("LoCombo")!.GetValue(firstRow)!;
                    loCombo.Focus();
                    Keyboard.Focus(loCombo);
                    loCombo.Text = "12.5G";
                    var keyArgs = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(loCombo)!, 0, Key.Enter)
                    {
                        RoutedEvent = UIElement.PreviewKeyDownEvent
                    };
                    loCombo.RaiseEvent(keyArgs);
                    PumpDispatcher();
                    assert(loCombo.Text == "12500", $"FreqPlanView Enter on '12.5G' must normalize displayed LoCombo.Text to '12500', got '{loCombo.Text}'");
                }
                finally
                {
                    app.StateChanged -= fpView.Refresh;
                    fpHost.Close();
                }
            }
            finally
            {
                TryCleanupDir(tmpDir);
            }
        });
    }
}
