using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Tests;

internal static class Batch25To27DesktopCycle5Tests
{
    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("c5_sparam_and_plots_narrowband_sweep_and_mixer_only_empty_state", app =>
        {
            // 1. Mixer-only chain in SParamView shows empty state & zero S2P stage rows
            app.LoadPreset(3);
            app.Project.Stages.Clear();
            app.InsertStageAt(StageKind.Mixer, 0);
            var spView = new SParamView(app);
            assert(spView.SpKpiGainVal.Text == "—", $"Mixer-only SParam KPI should be '—', got '{spView.SpKpiGainVal.Text}'");
            assert(spView.SParamModelChipText.Text == "无线性级", $"Mixer-only chip should be '无线性级', got '{spView.SParamModelChipText.Text}'");
            assert(spView.S2pStageListPanel.Children.Count == 0,
                $"Mixer-only chain must not list mixers in S2P rail, got {spView.S2pStageListPanel.Children.Count}");

            // 2. Stale S2P entry on SwitchFilterBank must NOT inflate S2P chip or render '清除' button
            app.LoadPreset(3);
            app.Project.Stages.Clear();
            app.InsertStageAt(StageKind.SwitchFilterBank, 0);
            string sfbId = app.Project.Stages[0].Id;
            var dummyTs = Touchstone2Port.Parse("stale.s2p", "# MHZ S DB R 50\n1000 -20 0 -2 0 -2 0 -20 0\n2000 -20 0 -2 0 -2 0 -20 0\n");
            app.S2pMap[sfbId] = dummyTs;
            app.Notify();
            spView.Refresh();
            assert(spView.SParamModelChipText.Text == "行为模型",
                $"Stale S2P on SFB must not inflate chip, got '{spView.SParamModelChipText.Text}'");
            bool hasClearBtn = FindVisualChildren<Button>(spView.S2pStageListPanel).Any(b => b.Content?.ToString() == "清除");
            assert(!hasClearBtn, "SFB row must not render phantom '清除' button even if stale S2pMap entry exists");

            // 3. Narrowband sweep 10.706 .. 10.708 MHz in SParamView & PlotsView: no lockout, no start corruption, no collapsed X labels
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.Amplifier, 0);
            app.SParamFreqUnit = FreqDisplayUnit.Mhz;
            app.SweepStartMhz = 10.706;
            app.SweepStopMhz = 10.708;
            spView.Refresh();
            assert(spView.SweepStartBox.Text == "10.706", $"Expected lossless start '10.706', got '{spView.SweepStartBox.Text}'");
            assert(spView.SweepStopBox.Text == "10.708", $"Expected lossless stop '10.708', got '{spView.SweepStopBox.Text}'");
            // Simulate editing StopBox through intermediate "10.70" (invalid order) then "10.709" (valid)
            spView.SweepStopBox.Text = "10.70";
            spView.SweepStopBox.Text = "10.709";
            assert(spView.SweepStartBox.Tag == null && spView.SweepStopBox.Tag == null,
                "Valid narrowband stop 10.709 must not lock out after transient 10.70");
            assert(Math.Abs(app.SweepStartMhz - 10.706) < 1e-9,
                $"Untouched SweepStartMhz must stay 10.706, got {app.SweepStartMhz}");
            assert(Math.Abs(app.SweepStopMhz - 10.709) < 1e-9,
                $"Updated SweepStopMhz must be 10.709, got {app.SweepStopMhz}");

            // Same check on PlotsView FreqSweep + distinct X labels
            app.ActiveChartMetric = ChartMetric.FreqSweep;
            app.PlotsFreqUnit = FreqDisplayUnit.Mhz;
            app.FreqSweepStartMhz = 10.706;
            app.FreqSweepStopMhz = 10.708;
            var plotsView = new PlotsView(app);
            assert(plotsView.FreqStartBox.Text == "10.706", $"PlotsView start must be '10.706', got '{plotsView.FreqStartBox.Text}'");
            plotsView.FreqStopBox.Text = "10.70";
            plotsView.FreqStopBox.Text = "10.709";
            assert(plotsView.FreqStartBox.Tag == null && plotsView.FreqStopBox.Tag == null,
                "PlotsView narrowband stop 10.709 must not lock out");
            assert(Math.Abs(app.FreqSweepStartMhz - 10.706) < 1e-9 && Math.Abs(app.FreqSweepStopMhz - 10.709) < 1e-9,
                $"PlotsView sweep range corrupted: {app.FreqSweepStartMhz}..{app.FreqSweepStopMhz}");
            var fLabels = (List<string>)typeof(RfChartCanvas).GetField("_xLabels", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(plotsView.ChartCanvas)!;
            assert(fLabels.Distinct().Count() > 5, $"Narrowband X labels must not collapse to identical values, distinct={fLabels.Distinct().Count()}");
        });

        check("c5_chart_line_null_axis_refline_isolation_and_smith_title_clip", app =>
        {
            // 1. Line chart with Left data in [-5, 0] dB, Right all-null (dBm), and Right refline at +40 dBm must NOT stretch Left Y-axis to +40!
            var chart = new RfChartCanvas { Width = 640, Height = 360 };
            chart.SetLineChart(
                "Null Right Axis Test",
                "dB",
                ["F1", "F2", "F3"],
                [
                    new ChartSeries { Name = "Gain", Unit = "dB", UseRightAxis = false, Color = Colors.Blue, Values = [-5.0, -3.0, -1.0] },
                    new ChartSeries { Name = "IIP3", Unit = "dBm", UseRightAxis = true, Color = Colors.Green, Values = [null, null, null] }
                ],
                referenceLines:
                [
                    new ChartReferenceLine { Label = "IIP3 >= +40 dBm", Value = 40.0, UseRightAxis = true, Color = Colors.Red }
                ],
                rightYUnit: "dBm");
            chart.Measure(new Size(640, 360));
            chart.Arrange(new Rect(0, 0, 640, 360));
            var vis = new DrawingVisual();
            using (var dc = vis.RenderOpen())
            {
                var onRender = typeof(RfChartCanvas).GetMethod("OnRender", BindingFlags.Instance | BindingFlags.NonPublic)!;
                onRender.Invoke(chart, [dc]);
            }
            var yMaxField = typeof(RfChartCanvas).GetField("_frameDataYMax", BindingFlags.Instance | BindingFlags.NonPublic)!;
            double yMax = (double)yMaxField.GetValue(chart)!;
            assert(yMax < 10.0, $"Right-axis refline (+40 dBm) bled into Left dB axis! _frameDataYMax={yMax}");

            // 2. Smith chart renders cleanly at narrow width (460x340) without exceptions
            app.LoadPreset(2);
            var ev = app.GetCachedEval();
            var segs = SParamEngine.DetectSegments(app.Project, ev);
            var spRes = app.GetCachedSParam(segs[0]);
            chart.Width = 460;
            chart.Height = 340;
            chart.SetSmithChart("级联端口阻抗 Smith 圆图 (全链路射频段 · 超长标题碰撞回归)", spRes, useGhz: true, showS11: true, showS22: true);
            chart.Measure(new Size(460, 340));
            chart.Arrange(new Rect(0, 0, 460, 340));
            var smithVis = new DrawingVisual();
            using (var dc = smithVis.RenderOpen())
            {
                var onRender = typeof(RfChartCanvas).GetMethod("OnRender", BindingFlags.Instance | BindingFlags.NonPublic)!;
                onRender.Invoke(chart, [dc]);
            }
        });

        check("c5_custom_diagram_png_origin_sync_badge_and_custom_editor_sidebar_undo", app =>
        {
            // 1. CustomDiagramCanvas.RenderToBitmap respects ComputeContentRect MinX/MinY origin shift
            var doc = CustomDiagramEngine.CreateBlank("Origin Shift Test");
            doc.ShowGroups = true;
            doc.Nodes.Add(new DiagramNode { Id = "n1", Symbol = DiagramSymbolKind.Lna, Title = "LNA", Group = "FE", X = 20, Y = 80, Width = 120, Height = 64 });
            CustomDiagramEngine.EnsureExplicitGroups(doc);
            var (minX, minY, w, h) = CustomDiagramExporter.ComputeContentRect(doc);
            assert(minX < 0.0 || minY < 0.0, $"Expected negative ComputeContentRect origin for top-left grouped node, got ({minX}, {minY})");
            var bmp = CustomDiagramCanvas.RenderToBitmap(doc, scale: 1.0);
            assert(bmp.PixelWidth == (int)Math.Ceiling(w) && bmp.PixelHeight == (int)Math.Ceiling(h),
                $"Expected bitmap {(int)Math.Ceiling(w)}x{(int)Math.Ceiling(h)}, got {bmp.PixelWidth}x{bmp.PixelHeight}");

            // 2. LinkedStageSyncBadge accurate in BOTH directions (empty PartNumber & mutated Gain)
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.Amplifier, 0);
            app.Project.Stages[0].PartNumber = "";
            app.Project.Stages[0].Name = "CustomLNA";
            app.Project.Stages[0].GainDb = 18.0;
            app.Project.Stages[0].NfDb = 1.5;
            app.DiagramMode = DiagramViewMode.CustomEditor;
            app.Project.CustomDiagram = CustomDiagramEngine.ImportFromChain(app.Project, app.GetCachedEval());
            var diagView = new DiagramView(app);
            var linkedNode = app.Project.CustomDiagram.Nodes.First(n => n.StageId == app.Project.Stages[0].Id);
            var selIdsField = typeof(CustomDiagramCanvas).GetField("_selectedNodeIds", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var selIds = (HashSet<string>)selIdsField.GetValue(diagView.CustomCanvas)!;
            selIds.Clear();
            selIds.Add(linkedNode.Id);
            var syncInsp = typeof(DiagramView).GetMethod("SyncInspector", BindingFlags.Instance | BindingFlags.NonPublic)!;
            syncInsp.Invoke(diagView, null);
            assert(diagView.LinkedStageSyncBadge.Text == "已同步 ✓",
                $"Empty-PartNumber freshly imported node should show '已同步 ✓', got '{diagView.LinkedStageSyncBadge.Text}'");

            // Give it a PartNumber, sync, then mutate Gain in chain -> badge must turn "待刷新"!
            app.Project.Stages[0].PartNumber = "HMC637";
            app.PushUndo(); // invalidates cached evaluation so PartNumber is fresh in eval
            CustomDiagramEngine.SyncLinkedNodesFromChain(app.Project.CustomDiagram, app.Project, app.GetCachedEval());
            syncInsp.Invoke(diagView, null);
            assert(diagView.LinkedStageSyncBadge.Text == "已同步 ✓",
                $"Synced node with PartNumber should show '已同步 ✓', got '{diagView.LinkedStageSyncBadge.Text}'");
            app.SetStageGainInline(0, 22.0);
            syncInsp.Invoke(diagView, null);
            assert(diagView.LinkedStageSyncBadge.Text == "待刷新",
                $"Node with stale Gain after chain edit must show '待刷新', got '{diagView.LinkedStageSyncBadge.Text}'");

            // 3. Dual-stack timeline Undo/Redo in MainWindow CustomEditor mode
            string prefsDir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c5_mw_{Guid.NewGuid():N}");
            Directory.CreateDirectory(prefsDir);
            string prefsPath = Path.Combine(prefsDir, "prefs.json");
            try
            {
                var mwApp = new AppController(new ComponentLibrary(), UserPreferences.LoadOrDefault(prefsPath));
                var win = new MainWindow(mwApp);
                try
                {
                    mwApp.ActiveNav = NavSection.Diagram;
                    mwApp.DiagramMode = DiagramViewMode.CustomEditor;
                    mwApp.Notify();

                    // Step 1: mutate custom diagram (pushes custom undo seq 1)
                    var mwDiag = (DiagramView)typeof(MainWindow).GetField("_diagramView", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(win)!;
                    var pushCustom = typeof(DiagramView).GetMethod("PushCustomUndo", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var onCustomMut = typeof(DiagramView).GetMethod("OnCustomDocumentMutated", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    string origDocTitle = mwApp.Project.CustomDiagram!.Title;
                    pushCustom.Invoke(mwDiag, null);
                    mwApp.Project.CustomDiagram!.Title = "CustomEditTitle";
                    onCustomMut.Invoke(mwDiag, null);

                    // Step 2: edit sidebar center frequency (pushes chain undo seq 2)
                    double origFreq = mwApp.Project.Config.CenterFreqMhz;
                    mwApp.PushCoalescedUndo("side:0:SideFreqBox");
                    mwApp.Project.Config.CenterFreqMhz = 5000.0;
                    mwApp.Notify();

                    assert(win.UndoBtn.IsEnabled, "UndoBtn must be enabled in CustomEditor after edits");

                    var dispatchUndo = typeof(MainWindow).GetMethod("DispatchUndo", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var dispatchRedo = typeof(MainWindow).GetMethod("DispatchRedo", BindingFlags.Instance | BindingFlags.NonPublic)!;

                    // Undo #1 -> reverts Sidebar freq FIRST (most recent), leaving CustomEditTitle intact
                    dispatchUndo.Invoke(win, [false]);
                    assert(Math.Abs(mwApp.Project.Config.CenterFreqMhz - origFreq) < 1e-6,
                        $"First Undo in CustomEditor must revert recent sidebar freq to {origFreq}, got {mwApp.Project.Config.CenterFreqMhz}");
                    assert(mwApp.Project.CustomDiagram!.Title == "CustomEditTitle",
                        "First Undo must not prematurely undo earlier custom diagram edit");

                    // Undo #2 -> reverts custom diagram title
                    dispatchUndo.Invoke(win, [false]);
                    assert(mwApp.Project.CustomDiagram!.Title == origDocTitle,
                        $"Second Undo must revert custom diagram title to '{origDocTitle}', got '{mwApp.Project.CustomDiagram!.Title}'");

                    // Redo #1 -> restores custom diagram title (most recently undone)
                    dispatchRedo.Invoke(win, [false]);
                    assert(mwApp.Project.CustomDiagram!.Title == "CustomEditTitle",
                        $"First Redo must restore custom diagram title, got '{mwApp.Project.CustomDiagram!.Title}'");

                    // Redo #2 -> restores sidebar freq
                    dispatchRedo.Invoke(win, [false]);
                    assert(Math.Abs(mwApp.Project.Config.CenterFreqMhz - 5000.0) < 1e-6,
                        $"Second Redo must restore sidebar freq 5000, got {mwApp.Project.Config.CenterFreqMhz}");
                }
                finally
                {
                    mwApp.IsDirty = false;
                    win.Close();
                }
            }
            finally
            {
                try { Directory.Delete(prefsDir, true); } catch { }
            }
        });

        check("c5_stage_editor_dc_filter_sfb_vswr_ip_state_delta_coupler_and_mixer", app =>
        {
            // 1. DC-3 GHz BPF filter ("0" / "DC" start freq) validates and saves cleanly
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.Filter, 0, FilterType.BandPass);
            var fltDlg = new StageEditorDialog(app, 0);
            try
            {
                fltDlg.FilterStartBox.Text = "0";
                fltDlg.FilterStopBox.Text = "3000";
                assert(fltDlg.SaveBtn.IsEnabled, "DC (0 MHz) BPF start frequency must pass validation");
                bool ok = fltDlg.TryApplyEdits(out _);
                assert(ok && app.Project.Stages[0].FilterPassbandStartMhz == 0.0,
                    $"Expected saved FilterPassbandStartMhz=0.0, got {app.Project.Stages[0].FilterPassbandStartMhz}");
            }
            finally { fltDlg.Close(); }

            // 2. SFB: switching channel syncs VSWR, SwitchRef preserves invariant IIP3 across IL edit, negative ripple/edge clamps to 0
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.SwitchFilterBank, 0);
            var sfb = app.Project.Stages[0];
            sfb.Oip3Dbm = 45.0; // GainDb = -4.5 (CH3) -> IIP3 = 49.5 dBm
            double origIip3 = sfb.Oip3Dbm.Value - sfb.GainDb;
            var sfbDlg = new StageEditorDialog(app, 0);
            try
            {
                // Change CH3 IL from 4.5 -> 6.5 dB, then toggle Output -> Input IIP
                var sfbDraft = (FilterBankSpec)typeof(StageEditorDialog).GetField("_sfbDraft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(sfbDlg)!;
                sfbDraft.Channels[2].InsertionLossDb = 6.5;
                typeof(StageEditorDialog).GetMethod("SyncSfbSummaryFields", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(sfbDlg, null);
                typeof(StageEditorDialog).GetMethod("SwitchRef", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(sfbDlg, [true]);
                assert(double.TryParse(sfbDlg.Oip3Box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double shownIip3)
                    && Math.Abs(shownIip3 - origIip3) < 1e-4,
                    $"SFB SwitchRef(true) after IL edit must preserve IIP3={origIip3:F2}, got '{sfbDlg.Oip3Box.Text}'");

                // Select CH4 (VSWR 1.70) -> VswrInBox/VswrOutBox must sync to 1.7
                sfbDraft.AutoSelectByFreq = false;
                sfbDraft.ActiveChannel = 3;
                typeof(StageEditorDialog).GetMethod("SyncSfbSummaryFields", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(sfbDlg, null);
                assert(sfbDlg.VswrInBox.Text == "1.7" && sfbDlg.VswrOutBox.Text == "1.7",
                    $"Switching SFB to CH4 must sync VSWR to 1.7, got {sfbDlg.VswrInBox.Text}/{sfbDlg.VswrOutBox.Text}");

                // Negative edge loss must clamp to 0.0, NOT Math.Abs -> +3.0
                sfbDlg.SfbActiveEdgeBox.Text = "-3";
                assert(Math.Abs(sfbDraft.Channels[3].BandEdgeLossDb) < 1e-9,
                    $"Negative SFB BandEdgeLossDb must clamp to 0, got {sfbDraft.Channels[3].BandEdgeLossDb}");

                assert(sfbDlg.TryApplyEdits(out _), "SFB save must succeed");
                var savedSfb = app.Project.Stages[0];
                assert(Math.Abs(savedSfb.VswrIn - 1.7) < 1e-4 && Math.Abs(savedSfb.FilterBank!.Channels[3].VswrIn - 1.7) < 1e-4,
                    $"Saved SFB VSWR must stay 1.7, got stage={savedSfb.VswrIn}, ch4={savedSfb.FilterBank!.Channels[3].VswrIn}");
                double savedIip3 = savedSfb.Oip3Dbm!.Value - savedSfb.GainDb;
                assert(Math.Abs(savedIip3 - origIip3) < 1e-3,
                    $"Saved SFB IIP3 must stay {origIip3:F2}, got {savedIip3:F2}");
            }
            finally { sfbDlg.Close(); }

            // 3. Non-nominal State 1 passive S2P stage: no-op open+save must NOT clamp valid StageGainDeltas (+5 dB against -10 dB S2P)
            app.LoadPreset(3);
            app.Project.Config.FollowS2pInCascade = true;
            app.InsertStageAt(StageKind.Attenuator, 0);
            app.Project.Stages[0].GainDb = -2.0;
            app.Project.Stages[0].NfDb = 2.0;
            var ts10 = Touchstone2Port.Parse("att10.s2p", "# MHZ S DB R 50\n1000 -20 0 -10 0 -10 0 -20 0\n20000 -20 0 -10 0 -10 0 -20 0\n");
            app.ApplyStageS2p(app.Project.Stages[0], null, ts10);
            app.AddOperatingState();
            app.SelectState(1);
            app.SetAttenuationAt(0, 5.0); // stores StageGainDeltas = +5.0 against S2P -10 dB => effective -5 dB
            assert(Math.Abs(app.Project.States[1].StageGainDeltas[app.Project.Stages[0].Id] - 5.0) < 1e-4, "Setup delta should be +5 dB");
            var attDlg = new StageEditorDialog(app, 0);
            try
            {
                attDlg.NameBox.Text = "Renamed DSA";
                assert(attDlg.TryApplyEdits(out _), "DSA save in State 1 must succeed");
                double savedDelta = app.Project.States[1].StageGainDeltas[app.Project.Stages[0].Id];
                assert(Math.Abs(savedDelta - 5.0) < 1e-4,
                    $"No-op/rename save in State 1 corrupted S2P passive delta from +5.0 to {savedDelta}");
            }
            finally { attDlg.Close(); }

            // 4. Coupler physical minimum loss warning & clamp on save
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.Coupler, 0);
            app.Project.Stages[0].CouplerCouplingDb = 20.0;
            app.Project.Stages[0].CouplerIsCoupledPort = true;
            var cplDlg = new StageEditorDialog(app, 0);
            try
            {
                cplDlg.GainBox.Text = "1.0";
                assert(cplDlg.GainBox.Tag?.ToString() == "Clamped",
                    $"Coupler IL below physical minimum 20 dB must set Tag='Clamped', got '{cplDlg.GainBox.Tag}'");
                assert(cplDlg.TryApplyEdits(out _), "Coupler save must succeed with clamp");
                assert(Math.Abs(app.Project.Stages[0].GainDb - (-20.0)) < 1e-4 && Math.Abs(app.Project.Stages[0].NfDb - 20.0) < 1e-4,
                    $"Coupler must clamp to -20 dB / NF 20 dB on save, got G={app.Project.Stages[0].GainDb}, NF={app.Project.Stages[0].NfDb}");
            }
            finally { cplDlg.Close(); }

            // 5. DsbToSsb Mixer SetStageNfInline below 3.01 dB reports 3.01 dB and second call is a true no-op
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.Mixer, 0);
            app.Project.Stages[0].Mixer!.NfMode = MixerNfMode.DsbToSsb;
            app.Project.Stages[0].NfDb = 6.0;
            app.Notify();
            bool firstEdit = app.SetStageNfInline(0, 1.0);
            assert(firstEdit && Math.Abs(app.Project.Stages[0].NfDb) < 1e-6, "First edit should clamp base NF to 0.0");
            assert((app.StatusMessage ?? "").Contains("3.01", StringComparison.Ordinal),
                $"DsbToSsb clamped status must report 3.01 dB, got '{app.StatusMessage}'");
            int undoBefore = ((System.Collections.ICollection)typeof(AppController).GetField("_undoStack", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app)!).Count;
            bool secondEdit = app.SetStageNfInline(0, 1.0);
            int undoAfter = ((System.Collections.ICollection)typeof(AppController).GetField("_undoStack", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app)!).Count;
            assert(!secondEdit && undoAfter == undoBefore,
                $"Repeated clamped DsbToSsb SetStageNfInline must be a no-op (undo {undoBefore}->{undoAfter})");
        });

        check("c5_library_editor_sfb_all_channels_bpf_partial_order_and_calculators", app =>
        {
            var saveClick = typeof(LibraryEntryEditorDialog).GetMethod("Save_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;

            // 1. New SFB library entry populates ALL 4 channels with entered IL/VSWR
            var sfbLibDlg = new LibraryEntryEditorDialog();
            try
            {
                sfbLibDlg.PartBox.Text = "SFB-TEST-1";
                sfbLibDlg.NameBox.Text = "Custom SFB";
                sfbLibDlg.KindCombo.SelectedItem = StageKind.SwitchFilterBank.DisplayName();
                sfbLibDlg.FreqBox.Text = "2-18 GHz";
                sfbLibDlg.GainBox.Text = "2.0";
                sfbLibDlg.VswrInBox.Text = "1.25";
                sfbLibDlg.VswrOutBox.Text = "1.25";
                try { saveClick.Invoke(sfbLibDlg, [sfbLibDlg, new RoutedEventArgs()]); }
                catch (TargetInvocationException tie) when (tie.InnerException is InvalidOperationException) { /* Setting DialogResult on unshown Window throws AFTER ResultEntry is populated */ }
                var res = sfbLibDlg.ResultEntry;
                assert(res != null && res.Stage.FilterBank != null && res.Stage.FilterBank.Channels.Count == 4,
                    "New SFB library entry must produce 4 channels");
                foreach (var ch in res!.Stage.FilterBank!.Channels)
                    assert(Math.Abs(ch.InsertionLossDb - 2.0) < 1e-6 && Math.Abs(ch.VswrIn - 1.25) < 1e-6,
                        $"All 4 SFB channels must inherit IL=2.0/VSWR=1.25, channel {ch.Name} got IL={ch.InsertionLossDb}/VSWR={ch.VswrIn}");
            }
            finally { sfbLibDlg.Close(); }

            // 2. Partial BPF order check + DC-3 GHz round-trip in LibraryEntryEditorDialog
            var fltLibDlg = new LibraryEntryEditorDialog();
            try
            {
                fltLibDlg.PartBox.Text = "BPF-ORDER";
                fltLibDlg.NameBox.Text = "BPF Order";
                fltLibDlg.KindCombo.SelectedItem = StageKind.Filter.DisplayName();
                fltLibDlg.FreqBox.Text = "2-18 GHz";
                fltLibDlg.LibFltStartBox.Text = "";
                fltLibDlg.LibFltStopBox.Text = "1500"; // 2000 >= 1500 -> invalid!
                assert(!fltLibDlg.SaveBtn.IsEnabled, "Inverted partial BPF (2000 >= 1500) must disable SaveBtn");

                fltLibDlg.FreqBox.Text = "DC-3 GHz";
                fltLibDlg.LibFltStartBox.Text = "0";
                fltLibDlg.LibFltStopBox.Text = "3000";
                assert(fltLibDlg.SaveBtn.IsEnabled, "DC-3 GHz BPF with start '0' must enable SaveBtn");
            }
            finally { fltLibDlg.Close(); }

            // 3. LibraryToolsView RF Calculators fixes
            var toolsView = new LibraryToolsView(app);
            // 3a. CalcMlBox = 50 dB must be rejected as Invalid (not silently saturated)
            toolsView.CalcMlBox.Text = "50";
            assert(toolsView.CalcMlBox.Tag?.ToString() == "Invalid",
                $"ML=50 dB exceeds representable VSWR=20000 bound and must set Tag='Invalid', got '{toolsView.CalcMlBox.Tag}'");

            // 3b. FSPL: invalid Freq (-5) must NOT be clobbered when editing Dist (20)
            toolsView.CalcFreqGhzBox.Text = "-5";
            assert(toolsView.CalcFreqGhzBox.Tag?.ToString() == "Invalid", "Negative freq must be Invalid");
            toolsView.CalcDistKmBox.Text = "20";
            assert(toolsView.CalcFreqGhzBox.Text == "-5" && toolsView.CalcFreqGhzBox.Tag?.ToString() == "Invalid",
                $"Editing Dist must not clobber invalid Freq box, got text='{toolsView.CalcFreqGhzBox.Text}', tag='{toolsView.CalcFreqGhzBox.Tag}'");

            // 3c. FSPL: valid Freq=10 GHz + FSPL=-20 dB must display exact FSPL = -20.00 dB (no -7.55 dB contradiction!)
            toolsView.CalcFreqGhzBox.Text = "10";
            toolsView.CalcFsplBox.Text = "-20";
            assert(toolsView.CalcFsplResult.Text.Contains("FSPL = -20.00 dB", StringComparison.Ordinal),
                $"FSPL result must match entered -20.00 dB, got '{toolsView.CalcFsplResult.Text}'");

            // 3d. SetPowerImpedance clears stale Invalid border when CalcDbmBox is valid
            toolsView.CalcDbmBox.Text = "30";
            toolsView.CalcWattBox.Text = "-1";
            assert(toolsView.CalcWattBox.Tag?.ToString() == "Invalid", "Negative watts must be Invalid");
            var setZ = typeof(LibraryToolsView).GetMethod("SetPowerImpedance", BindingFlags.Instance | BindingFlags.NonPublic)!;
            setZ.Invoke(toolsView, [75.0]);
            assert(toolsView.CalcWattBox.Tag == null,
                $"SetPowerImpedance with valid CalcDbmBox must clear stale Invalid tag on CalcWattBox, got '{toolsView.CalcWattBox.Tag}'");
        });

        check("c5_app_controller_200_step_adversarial_state_undo_redo_fuzz", app =>
        {
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c5_ctrlfuzz_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                var rng = new Random(20261217);
                StageKind[] kinds =
                [
                    StageKind.Amplifier, StageKind.Attenuator, StageKind.Filter,
                    StageKind.SwitchFilterBank, StageKind.Coupler, StageKind.Limiter,
                    StageKind.Equalizer, StageKind.Mixer
                ];
                app.LoadPreset(0);

                void AssertInvariants(int step)
                {
                    assert(app.Project.States.Count >= 1, $"Step {step}: States cannot be empty");
                    assert(app.Project.ActiveState >= 0 && app.Project.ActiveState < app.Project.States.Count,
                        $"Step {step}: ActiveState {app.Project.ActiveState} out of bounds (count={app.Project.States.Count})");
                    if (app.Project.Stages.Count > 0)
                        assert(app.SelectedStageIndex >= 0 && app.SelectedStageIndex < app.Project.Stages.Count,
                            $"Step {step}: SelectedStageIndex {app.SelectedStageIndex} out of bounds (count={app.Project.Stages.Count})");
                    var ev = app.GetCachedEval();
                    assert(double.IsFinite(ev.Summary.TotalGainDb) && double.IsFinite(ev.Summary.TotalNfDb)
                        && double.IsFinite(ev.Summary.OutputPowerDbm) && double.IsFinite(ev.Summary.FinalFreqMhz),
                        $"Step {step}: Non-finite evaluation summary");
                }

                for (int step = 0; step < 200; step++)
                {
                    int op = rng.Next(13);
                    int n = app.Project.Stages.Count;
                    switch (op)
                    {
                        case 0 when n < 24:
                            app.InsertStageAt(kinds[rng.Next(kinds.Length)], rng.Next(n + 1));
                            break;
                        case 1 when n > 1:
                            app.DeleteStageAt(rng.Next(n));
                            break;
                        case 2 when n > 0 && n < 24:
                            app.SelectStage(rng.Next(n));
                            app.DuplicateSelectedStage();
                            break;
                        case 3 when n >= 2:
                            int a = rng.Next(n), b = rng.Next(n);
                            if (a != b) app.MoveStage(a, b);
                            break;
                        case 4 when n > 0:
                            app.SetStageGainInline(rng.Next(n), Math.Round(-15.0 + rng.NextDouble() * 35.0, 2));
                            break;
                        case 5 when n > 0:
                            app.SetStageNfInline(rng.Next(n), Math.Round(0.5 + rng.NextDouble() * 10.0, 2));
                            break;
                        case 6 when n > 0:
                            app.SetStageOip3Inline(rng.Next(n), rng.Next(4) == 0 ? null : Math.Round(15.0 + rng.NextDouble() * 30.0, 2));
                            break;
                        case 7 when n > 0:
                            app.SetStageOp1dbInline(rng.Next(n), rng.Next(4) == 0 ? null : Math.Round(5.0 + rng.NextDouble() * 25.0, 2));
                            break;
                        case 8 when n > 0:
                            app.ToggleBypassAt(rng.Next(n));
                            break;
                        case 9 when app.Project.States.Count < 5:
                            app.AddOperatingState();
                            break;
                        case 10 when app.Project.States.Count > 1:
                            app.SelectState(rng.Next(app.Project.States.Count));
                            break;
                        case 11 when app.Project.States.Count > 1 && app.Project.ActiveState > 0:
                            app.DeleteActiveState();
                            break;
                        case 12 when app.CanUndo:
                            double gBeforeUndo = app.GetCachedEval().Summary.TotalGainDb;
                            double nfBeforeUndo = app.GetCachedEval().Summary.TotalNfDb;
                            if (app.Undo())
                            {
                                AssertInvariants(step);
                                assert(app.Redo(), $"Step {step}: Redo immediately after Undo must succeed");
                                var evAfterRedo = app.GetCachedEval();
                                assert(Math.Abs(evAfterRedo.Summary.TotalGainDb - gBeforeUndo) < 1e-4
                                    && Math.Abs(evAfterRedo.Summary.TotalNfDb - nfBeforeUndo) < 1e-4,
                                    $"Step {step}: Undo+Redo drifted Gain/NF ({gBeforeUndo:F4}->{evAfterRedo.Summary.TotalGainDb:F4})");
                            }
                            break;
                    }
                    AssertInvariants(step);

                    // Periodically verify full SaveToFile -> LoadFromFile round-trip parity
                    if (step % 50 == 49)
                    {
                        var evPre = app.GetCachedEval();
                        string f = Path.Combine(dir, $"ctrl_{step}.rfp.json");
                        app.SaveToFile(f);
                        app.LoadFromFile(f);
                        var evPost = app.GetCachedEval();
                        assert(Math.Abs(evPost.Summary.TotalGainDb - evPre.Summary.TotalGainDb) < 1e-4
                            && Math.Abs(evPost.Summary.TotalNfDb - evPre.Summary.TotalNfDb) < 1e-4,
                            $"Step {step}: Save/Load round-trip mismatch");
                    }
                }
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        if (root is ContentControl cc && cc.Content is DependencyObject ccChild)
        {
            foreach (var c in FindVisualChildren<T>(ccChild)) yield return c;
        }
        else if (root is Decorator dec && dec.Child != null)
        {
            foreach (var c in FindVisualChildren<T>(dec.Child)) yield return c;
        }
        else if (root is Panel p)
        {
            foreach (UIElement child in p.Children)
                foreach (var c in FindVisualChildren<T>(child)) yield return c;
        }
    }
}
