using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

internal static class Batch7DesktopAuditTests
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
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_app_b7_{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryCleanupDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
    }

    private static IEnumerable<T> FindVisuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            foreach (var child in FindVisuals<T>(VisualTreeHelper.GetChild(root, i)))
                yield return child;
        }
    }

    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("b7_cascade_cards_no_vertical_clip_tracked_text_and_te_label", app =>
        {
            // Verify BOTH normal (no-SFB) chains and chains with an SFB in BOTH Detailed and Compact modes:
            // zero vertical clipping AND no bloated vertical whitespace.
            foreach (bool withSfb in new[] { false, true })
            {
                if (withSfb) app.InsertStageAt(StageKind.SwitchFilterBank, 2);
                foreach (bool detailed in new[] { true, false })
                {
                    app.Preferences.CascadeCardDetailed = detailed;
                    var view = new CascadeView(app);
                    view.Measure(new Size(1280, 820));
                    view.Arrange(new Rect(0, 0, 1280, 820));
                    view.UpdateLayout();

                    var cardsGrid = view.CardsScrollViewer.Content as Grid;
                    assert(cardsGrid != null, "CardsScrollViewer content Grid missing");
                    var wrap = cardsGrid!.Children.OfType<WrapPanel>().FirstOrDefault();
                    assert(wrap != null && wrap.Children.Count == app.Project.Stages.Count,
                        $"Expected {app.Project.Stages.Count} stage cards in detailed={detailed}, withSfb={withSfb}");

                    int cardIdx = 0;
                    foreach (Border card in wrap!.Children.OfType<Border>())
                    {
                        var stack = card.Child as StackPanel
                            ?? (card.Child as Grid)?.Children.OfType<StackPanel>().FirstOrDefault();
                        assert(stack != null, $"Card {cardIdx} child StackPanel missing");
                        double innerAvailH = card.Height
                            - card.BorderThickness.Top - card.BorderThickness.Bottom
                            - card.Padding.Top - card.Padding.Bottom;
                        stack!.Measure(new Size(card.Width - 10, double.PositiveInfinity));
                        assert(stack.DesiredSize.Height <= innerAvailH + 0.5,
                            $"Card #{cardIdx + 1} (detailed={detailed}, withSfb={withSfb}, kind={app.Project.Stages[cardIdx].Kind}) vertically overflows: content={stack.DesiredSize.Height:F1}px > innerAvail={innerAvailH:F1}px");
                        if (!withSfb && !detailed)
                        {
                            assert(innerAvailH - stack.DesiredSize.Height <= 14.0,
                                $"Compact normal card #{cardIdx + 1} has excessive vertical blank space: innerAvail={innerAvailH:F1}px vs content={stack.DesiredSize.Height:F1}px");
                        }

                        var nameBlock = stack.Children.OfType<TextBlock>()
                            .FirstOrDefault(tb => tb.Text == app.Project.Stages[cardIdx].Name);
                        assert(nameBlock != null && nameBlock.FontSize >= 12.0,
                            $"Card #{cardIdx + 1} stage name must render unmodified Text at >= 12px without artificial CJK tracking");
                        cardIdx++;
                    }

                    if (!withSfb && detailed)
                    {
                        // Verify Equivalent Noise Temperature row shows Te (Tsys) cleanly separate from physical ambient °C,
                        // and uses professional RF engineering terminology ("主导噪声贡献级" / "主导三阶交调级").
                        var summaryTexts = findTextBlocks(view.SummaryCol0).Select(t => t.Text).ToList();
                        string? teRowVal = summaryTexts.FirstOrDefault(t => t.Contains("K (Tsys ", StringComparison.Ordinal));
                        assert(teRowVal != null, $"Expected unambiguous Te/Tsys format 'XXXX K (Tsys YYYY K)', got: {string.Join(" | ", summaryTexts)}");
                        assert(summaryTexts.Contains("主导噪声贡献级") && !summaryTexts.Contains("首要噪声瓶颈"),
                            $"Expected professional label '主导噪声贡献级', got: {string.Join(" | ", summaryTexts)}");
                        var col1Texts = findTextBlocks(view.SummaryCol1).Select(t => t.Text).ToList();
                        assert(col1Texts.Contains("主导三阶交调级") && !col1Texts.Contains("首要交调受限级"),
                            $"Expected professional label '主导三阶交调级', got: {string.Join(" | ", col1Texts)}");
                        var teBorder = view.SummaryCol0.Children.OfType<Border>()
                            .FirstOrDefault(b => (b.ToolTip as string)?.Contains("Te = T₀", StringComparison.Ordinal) == true);
                        assert(teBorder != null, "Equivalent Noise Temperature row must include IEEE Te = T₀·(F − 1) tooltip");
                    }
                }
            }
        });

        check("b7_diagram_inspector_undo_disabled_and_cancel_drag_reverts", app =>
        {
            var view = new DiagramView(app);
            TextBox[] liveBoxes =
            [
                view.DocTitleBox, view.DocSubBox,
                view.NodeTitleBox, view.NodeSubBox, view.NodeParamBox, view.NodeGroupBox, view.NodeWidthBox, view.NodeHeightBox,
                view.WireLabelBox,
                view.GroupTitleBox, view.GroupWidthBox, view.GroupHeightBox
            ];
            foreach (var tb in liveBoxes)
                assert(!tb.IsUndoEnabled, $"DiagramView inspector TextBox '{tb.Name}' must have IsUndoEnabled=false");

            // Test CustomDiagramCanvas CancelMutate & geometry revert on Escape during drag
            app.DiagramMode = DiagramViewMode.CustomEditor;
            view.Refresh();
            var doc = app.Project.CustomDiagram!;
            assert(doc.Nodes.Count > 0, "Custom diagram should have imported nodes");
            var targetNode = doc.Nodes[0];
            double origX = targetNode.X, origY = targetNode.Y;

            // Simulate an in-progress node drag and verify Escape reverts coordinates and fires CancelMutate
            bool cancelFired = false;
            view.CustomCanvas.CancelMutate += () => cancelFired = true;
            var tCanvas = typeof(CustomDiagramCanvas);
            var fDragging = tCanvas.GetField("_isDraggingNodes", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var fDragMoved = tCanvas.GetField("_dragMoved", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var fDragStart = tCanvas.GetField("_dragStartPos", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var fCancel = tCanvas.GetMethod("CancelTransientOps", BindingFlags.Instance | BindingFlags.NonPublic)!;

            var startDict = (Dictionary<string, (double X, double Y, string Group)>)fDragStart.GetValue(view.CustomCanvas)!;
            startDict.Clear();
            startDict[targetNode.Id] = (origX, origY, targetNode.Group);
            fDragging.SetValue(view.CustomCanvas, true);
            fDragMoved.SetValue(view.CustomCanvas, true);
            targetNode.X = origX + 180.0;
            targetNode.Y = origY + 95.0;

            fCancel.Invoke(view.CustomCanvas, new object[] { true });
            assert(cancelFired, "Cancelling an active drag must invoke CancelMutate to pop pending undo");
            assert(Math.Abs(targetNode.X - origX) < 1e-6 && Math.Abs(targetNode.Y - origY) < 1e-6,
                $"Cancelling drag must revert node position to ({origX},{origY}), got ({targetNode.X},{targetNode.Y})");
        });

        check("b7_stage_editor_sfb_mixer_filter_stopband_and_coupler_fixes", app =>
        {
            // 1. SFB: toggling SfbOobRejCheck keeps AutoSelectByFreq independent; editing channel IL preserves shifted OIP3
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.SwitchFilterBank, 0);
            var sfb = app.Project.Stages[0];
            sfb.Oip3Dbm = 45.0;
            var dlg = new StageEditorDialog(app, 0);
            bool autoBefore = dlg.SfbAutoFreqCheck.IsChecked == true;
            dlg.SfbOobRejCheck.IsChecked = !(dlg.SfbOobRejCheck.IsChecked == true);
            assert((dlg.SfbAutoFreqCheck.IsChecked == true) == autoBefore,
                "Toggling SfbOobRejCheck must not overwrite SfbAutoFreqCheck");
            dlg.Close();

            // 2. Filter stopband row validation rejects inverted bounds & <= 0 dB rejection
            app.InsertStageAt(StageKind.Filter, 0, FilterType.BandPass);
            var fltStage = app.Project.Stages[0];
            fltStage.FilterStopbandBands.Add(new FilterStopbandSpec { FreqStartMhz = 5000, FreqStopMhz = 4000, RejectionDb = 40 });
            var fltDlg = new StageEditorDialog(app, 0);
            assert(!fltDlg.SaveBtn.IsEnabled, "Inverted stopband row (5000..4000) must disable SaveBtn");
            fltDlg.Close();

            fltStage.FilterStopbandBands[0].FreqStartMhz = 4000;
            fltStage.FilterStopbandBands[0].FreqStopMhz = 5000;
            fltStage.FilterStopbandBands[0].RejectionDb = 0.0;
            var fltDlg2 = new StageEditorDialog(app, 0);
            assert(!fltDlg2.SaveBtn.IsEnabled, "Zero-dB stopband rejection row must disable SaveBtn");
            fltDlg2.Close();

            // 3. Mixer mode switch unchecks AutoTrackLo when target IF is unachievable (e.g. LowSideDown with IF > RF)
            app.LoadPreset(3);
            app.Project.Config.CenterFreqMhz = 1000.0;
            app.InsertStageAt(StageKind.Mixer, 0);
            var mx = app.Project.Stages[0];
            mx.Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 2500.0, TargetIfMhz = 1500.0, AutoTrackLo = true };
            var mxDlg = new StageEditorDialog(app, 0);
            mxDlg.MixerModeCombo.SelectedIndex = 1; // LowSideDown: RF=1000, IF=1500 -> LO = RF - IF = -500 (unachievable!)
            assert(mxDlg.MixerAutoTrackCheck.IsChecked != true,
                "Switching to LowSideDown with unachievable IF > RF must uncheck MixerAutoTrackCheck");
            mxDlg.Close();

            // 4. Coupler preset updates output-referred OIP3 when coupling loss changes
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.Coupler, 0);
            var cpl = app.Project.Stages[0];
            cpl.CouplerCouplingDb = 10.0;
            cpl.CouplerIsCoupledPort = false;
            cpl.GainDb = -0.8;
            cpl.Oip3Dbm = 40.0;
            var cplDlg = new StageEditorDialog(app, 0);
            var cplCoupledClick = typeof(StageEditorDialog).GetMethod("CplCoupled_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            cplCoupledClick.Invoke(cplDlg, new object[] { cplDlg, new RoutedEventArgs() });
            assert(double.TryParse(cplDlg.Oip3Box.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double newOip3)
                && Math.Abs(newOip3 - (40.0 + (-10.0 - (-0.8)))) < 0.05,
                $"Switching to Coupled port should shift Oip3Box by -9.2 dB (-> 30.8), got '{cplDlg.Oip3Box.Text}'");
            cplDlg.Close();
        });

        check("b7_plots_sparam_montecarlo_and_phasenoise_state_fixes", app =>
        {
            // 1. PlotsView: 0-curve PinSweep sets RfChartCanvas to empty state (Mode.None)
            app.ActiveChartMetric = ChartMetric.PinSweep;
            foreach (var c in app.PinSweepCurveOptions)
                c.Enabled = false;
            var plots = new PlotsView(app);
            plots.Refresh();
            var modeField = typeof(RfChartCanvas).GetField("_mode", BindingFlags.Instance | BindingFlags.NonPublic)!;
            assert(modeField.GetValue(plots.ChartCanvas)!.ToString() == "None",
                $"0-curve PinSweep must switch chart to empty state (None), got {modeField.GetValue(plots.ChartCanvas)}");

            // 2. SParamView: ApplySParamPreset resets UnitIndex to 0 (MHz)
            var spView = new SParamView(app);
            var unitField = typeof(SParamView).GetField("_unitIdx", BindingFlags.Instance | BindingFlags.NonPublic);
            if (unitField != null)
            {
                unitField.SetValue(spView, 1); // GHz
                var presetMethod = typeof(SParamView).GetMethod("ApplySParamPreset", BindingFlags.Instance | BindingFlags.NonPublic);
                if (presetMethod != null)
                {
                    presetMethod.Invoke(spView, new object[] { 1000.0, 2000.0, 101 });
                    assert((int)unitField.GetValue(spView)! == 0, "ApplySParamPreset must reset unit index to MHz (0)");
                }
            }

            // 3. MonteCarloView: McUseTempTargets round-trips via Save/Load; invalid seed blocks RunMc_Click
            string dir = CreateWorkTempDir("mc_persist");
            try
            {
                string pFile = Path.Combine(dir, "mc.rfp.json");
                var mcView = new MonteCarloView(app);
                mcView.McTempTargetCheck.IsChecked = true;
                mcView.McTempTargetCheck.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                assert(app.McUseTempTargets, "Checking McTempTargetCheck must set app.McUseTempTargets");
                app.SaveToFile(pFile);
                app.LoadPreset(3);
                app.LoadFromFile(pFile);
                assert(app.McUseTempTargets, "McUseTempTargets was not persisted across Save/Load");

                app.McConfig.Iterations = 100;
                app.RunMonteCarloNow();
                var prevResult = app.McResult;
                mcView.McSeedBox.Text = "not-a-seed";
                var runClick = typeof(MonteCarloView).GetMethod("RunMc_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
                runClick.Invoke(mcView, new object[] { mcView, new RoutedEventArgs() });
                assert(ReferenceEquals(app.McResult, prevResult) && app.StatusMessageSeverity == StatusSeverity.Warning,
                    "Invalid seed must block RunMc_Click with Warning status without clobbering prior result");
            }
            finally
            {
                TryCleanupDir(dir);
            }

            // 4. PhaseNoiseView: switching LO mode marks IsDirty via MarkAnalysisSettingsChanged
            string pnDir = CreateWorkTempDir("pn_dirty");
            try
            {
                string pnFile = Path.Combine(pnDir, "pn.rfp.json");
                app.LoadPreset(0); // DualConversion20StageRx has 2 mixers
                app.SaveToFile(pnFile);
                assert(!app.IsDirty, "SaveToFile should clear IsDirty");
                var pnView = new PhaseNoiseView(app);
                var dualBtnField = typeof(PhaseNoiseView).GetField("_loDualButton", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var dualBtn = dualBtnField.GetValue(pnView) as Button;
                assert(dualBtn != null, "Expected dual-LO button on 2-mixer chain");
                dualBtn!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                assert(app.IsDirty && app.PnLoMode == PhaseNoiseLoMode.CombinedDual,
                    "Switching PhaseNoise LO mode must mark project dirty via MarkAnalysisSettingsChanged");
            }
            finally
            {
                TryCleanupDir(pnDir);
            }
        });

        check("b7_library_editor_drawer_system_settings_chart_and_mainwindow", app =>
        {
            // 1. LibraryEntryEditorDialog: null FilterRejectionDb preserved, BSF blank notch doesn't inherit FreqRange, even filter order & SFB active IL sync
            var nullRejFilter = new LibraryEntry
            {
                Id = "lib-flt-null",
                Vendor = "Custom",
                FreqRange = "2-18 GHz",
                Stage = new Stage
                {
                    Id = "lib-flt-null",
                    Name = "Notch",
                    PartNumber = "BSF-1",
                    Kind = StageKind.Filter,
                    FilterType = FilterType.BandStop,
                    FilterOrder = 4, // even order!
                    FilterRejectionDb = null,
                    GainDb = -1.2,
                    NfDb = 1.2
                }
            };
            var libDlg = new LibraryEntryEditorDialog(nullRejFilter);
            assert(libDlg.LibFltRejBox.Text == "", $"Null FilterRejectionDb should initialize blank, got '{libDlg.LibFltRejBox.Text}'");
            assert(libDlg.LibFltOrderCombo.SelectedIndex == 2, $"Even order 4 should select index 2 (2,3,4...), got {libDlg.LibFltOrderCombo.SelectedIndex}");
            var saveClick = typeof(LibraryEntryEditorDialog).GetMethod("Save_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            // Save_Click sets DialogResult=true which throws if not ShowDialog(), so catch only InvalidOperationException from DialogResult
            try { saveClick.Invoke(libDlg, new object[] { libDlg, new RoutedEventArgs() }); }
            catch (TargetInvocationException tie) when (tie.InnerException is InvalidOperationException) { }
            var savedLib = libDlg.ResultEntry;
            assert(savedLib != null, "LibraryEntryEditorDialog should build ResultEntry");
            assert(savedLib!.Stage.FilterRejectionDb == null, $"Null FilterRejectionDb was overwritten with {savedLib.Stage.FilterRejectionDb}");
            assert(savedLib.Stage.FilterPassbandStartMhz == null && savedLib.Stage.FilterPassbandStopMhz == null,
                "BandStop with blank notch boxes must NOT inherit full FreqRange as notch stopband");
            assert(savedLib.Stage.FilterOrder == 4, $"Even filter order 4 not preserved: {savedLib.Stage.FilterOrder}");
            libDlg.Close();

            // SFB IL sync in LibraryEntryEditorDialog
            var sfbEntry = new LibraryEntry
            {
                Id = "lib-sfb-sync",
                Vendor = "Custom",
                FreqRange = "2-18 GHz",
                Stage = Stage.DefaultForKind(StageKind.SwitchFilterBank, "lib-sfb-sync")
            };
            sfbEntry.Stage.PartNumber = "SFB-1";
            var sfbLibDlg = new LibraryEntryEditorDialog(sfbEntry);
            sfbLibDlg.GainBox.Text = "6.5";
            try { saveClick.Invoke(sfbLibDlg, new object[] { sfbLibDlg, new RoutedEventArgs() }); }
            catch (TargetInvocationException tie) when (tie.InnerException is InvalidOperationException) { }
            var savedSfb = sfbLibDlg.ResultEntry!;
            var resolvedCh = savedSfb.Stage.FilterBank!.Resolve(10000.0, null).Channel!;
            assert(Math.Abs(resolvedCh.InsertionLossDb - 6.5) < 1e-6,
                $"Edited SFB IL (6.5 dB) must sync to active FilterBank channel, got {resolvedCh.InsertionLossDb}");
            sfbLibDlg.Close();

            // 2. LibraryToolsView.Drawer: external update to MatchingNotes refreshes DrawerMatchNotesBox when not focused
            var lib = ComponentLibrary.BuiltinBroadbandCatalog();
            var libApp = new AppController(lib, new UserPreferences());
            var libView = new LibraryToolsView(libApp);
            var firstEntry = lib.Entries[0];
            var populateDrawer = typeof(LibraryToolsView).GetMethod("PopulateDrawer", BindingFlags.Instance | BindingFlags.NonPublic)!;
            populateDrawer.Invoke(libView, new object[] { firstEntry });
            libView.DrawerMatchNotesBox.Text = "stale-local-draft";
            firstEntry.MatchingNotes = "External updated matching note B7";
            populateDrawer.Invoke(libView, new object[] { firstEntry });
            assert(libView.DrawerMatchNotesBox.Text == "External updated matching note B7",
                $"DrawerMatchNotesBox stayed stale after external note edit: '{libView.DrawerMatchNotesBox.Text}'");

            // 3. SystemSettingsDialog: live spur preview uses newly typed TargetSpurBox threshold
            // Construct a 1-mixer chain with an intentional high-order in-band spur (RF=1000±200, LO=850, IF=150: 2*RF-2*LO = 300 in [50..250]? 3*RF-3*LO=450; 2*LO-RF=700; 3*LO-2*RF=550; try RF=1000±150, LO=600, IF=400 -> 2*LO-RF=200 vs 2*RF-3*LO=200..500 IN-BAND!)
            app.LoadPreset(3);
            app.Project.Config.CenterFreqMhz = 1000.0;
            app.Project.Config.BandwidthMhz = 300.0;
            app.Project.Config.InputPowerDbm = -20.0;
            app.Project.Config.TargetMaxSpurDbc = -40.0; // loose initial target
            app.Project.Stages.Clear();
            app.Project.Stages.Add(new Stage
            {
                Id = "mx-spur",
                Name = "SpurMix",
                Kind = StageKind.Mixer,
                GainDb = -7.0,
                NfDb = 7.0,
                Mixer = new MixerSpec
                {
                    Mode = MixerMode.LowSideDown,
                    LoFreqMhz = 600.0,
                    LoDriveDbm = 13.0,
                    SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced)
                }
            });
            app.SpurMaxOrder = 7;
            app.MarkChanged();
            var sysDlg = new SystemSettingsDialog(app);
            sysDlg.TargetSpurBox.Text = "-125";
            assert(sysDlg.VerdictSpurText.Text == "FAIL"
                && sysDlg.MarSpurText.Text.EndsWith(" dB", StringComparison.Ordinal)
                && sysDlg.UnitSpurText.Text == "dBc"
                && !string.IsNullOrWhiteSpace(sysDlg.ActSpurText.Text) && !sysDlg.ActSpurText.Text.Contains("无带内杂散", StringComparison.Ordinal),
                $"Tightening TargetSpurBox to -125 dBc should re-evaluate live spur floor and report FAIL with dB margin & separate dBc unit, got act='{sysDlg.ActSpurText.Text}' mar='{sysDlg.MarSpurText.Text}' verdict='{sysDlg.VerdictSpurText.Text}'");
            // Verify missing OP1dB flags incomplete data (never false PASS!)
            sysDlg.TargetOp1dbBox.Text = "10";
            assert(sysDlg.VerdictOp1dbText.Text == "FAIL" && sysDlg.MarOp1dbText.Text == "数据不全",
                $"Missing OP1dB on active Mixer must flag FAIL/数据不全, got act='{sysDlg.ActOp1dbText.Text}' mar='{sysDlg.MarOp1dbText.Text}' verdict='{sysDlg.VerdictOp1dbText.Text}'");
            sysDlg.Close();

            // Verify populated OP1dB & IIP3 evaluate PASS with strict dB margin units (NOT dBm!) and "链路预计" header
            app.Project.Stages[0].Oip3Dbm = 20.0;
            app.Project.Stages[0].Op1dbDbm = 14.0;
            app.MarkChanged();
            var sysDlg2 = new SystemSettingsDialog(app);
            sysDlg2.TargetOp1dbBox.Text = "10";
            assert(sysDlg2.VerdictOp1dbText.Text == "PASS"
                && sysDlg2.UnitOp1dbText.Text == "dBm"
                && sysDlg2.MarOp1dbText.Text.EndsWith(" dB", StringComparison.Ordinal)
                && !sysDlg2.MarOp1dbText.Text.Contains("dBm", StringComparison.Ordinal),
                $"OP1dB spec row must evaluate PASS with dB margin (not dBm!), got act='{sysDlg2.ActOp1dbText.Text}' mar='{sysDlg2.MarOp1dbText.Text}' verdict='{sysDlg2.VerdictOp1dbText.Text}'");
            assert(sysDlg2.MarIip3Text.Text.EndsWith(" dB", StringComparison.Ordinal) && !sysDlg2.MarIip3Text.Text.Contains("dBm", StringComparison.Ordinal),
                $"IIP3 margin must use dB (not dBm!), got '{sysDlg2.MarIip3Text.Text}'");
            var specTexts = findTextBlocks(sysDlg2.SpecTabPanel).Select(t => t.Text).ToList();
            assert(specTexts.Contains("链路预计") && !specTexts.Contains("当前实测"),
                "SystemSettingsDialog must label predicted column '链路预计' instead of '当前实测'");
            sysDlg2.Close();

            // 4. RfChartCanvas: LogPnRenderer normalizes swapped start/stop & ContextKey mismatch blocks stale pin
            var chart = new RfChartCanvas();
            chart.SetLogPhaseNoiseChart("PN", new List<RfChartCanvas.LogPnSeries>(), 1_000_000.0, 1_000.0);
            double logLo = (double)typeof(RfChartCanvas).GetField("_logPnIntStartHz", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(chart)!;
            double logHi = (double)typeof(RfChartCanvas).GetField("_logPnIntStopHz", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(chart)!;
            assert(logLo < logHi && Math.Abs(logLo - 1000.0) < 1e-3 && Math.Abs(logHi - 1_000_000.0) < 1e-3,
                $"LogPnRenderer did not normalize swapped integration bounds: lo={logLo}, hi={logHi}");

            // 5. MainWindow: Nav_Click closes drawer; Undo blocked when drawer open; SideSystemInput_Changed no-op does not push undo
            string mwDir = CreateWorkTempDir("mw_b7");
            try
            {
                var mwApp = new AppController(new ComponentLibrary(), UserPreferences.LoadOrDefault(Path.Combine(mwDir, "prefs.json")));
                var win = new MainWindow(mwApp);
                try
                {
                    mwApp.GlobalLibraryDrawerOpen = true;
                    mwApp.SetStageNameInline(0, "BeforeDrawerUndo");
                    var undoClick = typeof(MainWindow).GetMethod("Undo_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    undoClick.Invoke(win, new object[] { win, new RoutedEventArgs() });
                    assert(mwApp.Project.Stages[0].Name == "BeforeDrawerUndo",
                        "Undo_Click must be blocked while GlobalLibraryDrawerOpen is true");

                    var navClick = typeof(MainWindow).GetMethod("Nav_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var dummyBtn = new Button { Tag = nameof(NavSection.Plots) };
                    navClick.Invoke(win, new object[] { dummyBtn, new RoutedEventArgs() });
                    assert(!mwApp.GlobalLibraryDrawerOpen && mwApp.ActiveNav == NavSection.Plots,
                        "Nav_Click must close GlobalLibraryDrawerOpen when navigating");

                    // SideSystemInput_Changed: no-op re-entry of same value must NOT push spurious undo
                    mwApp.AddOperatingState();
                    mwApp.SelectState(1);
                    int undoBefore = ((System.Collections.ICollection)typeof(AppController).GetField("_undoStack", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(mwApp)!).Count;
                    string origFreqText = win.SideFreqBox.Text;
                    win.SideFreqBox.Text = origFreqText + " ";
                    win.FinishSideEdit(win.SideFreqBox);
                    int undoAfterNoop = ((System.Collections.ICollection)typeof(AppController).GetField("_undoStack", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(mwApp)!).Count;
                    assert(undoAfterNoop == undoBefore,
                        $"No-op SideSystemInput_Changed pushed spurious undo ({undoBefore} -> {undoAfterNoop})");

                    // Entering a different value creates state override; entering back nominal clears override to null
                    double original = mwApp.Project.EffectiveConfig(1).CenterFreqMhz;
                    win.SideFreqBox.Text = "12";
                    win.SideFreqBox.Text = "12GX";
                    win.FinishSideEdit(win.SideFreqBox);
                    assert(mwApp.Project.EffectiveConfig(1).CenterFreqMhz == original &&
                        win.SideInputErrText.Visibility == Visibility.Visible, "Invalid suffix committed a partial value");
                    win.FinishSideEdit(win.SideFreqBox, cancel: true);
                    assert(win.SideFreqBox.Text == origFreqText, "Cancel must restore the original value");
                    win.SideFreqBox.Text = "12G";
                    win.FinishSideEdit(win.SideFreqBox);
                    assert(mwApp.Project.EffectiveConfig(1).CenterFreqMhz == 12000, "12G must commit as 12000 MHz");
                    win.SideFreqBox.Text = "12345";
                    win.FinishSideEdit(win.SideFreqBox);
                    assert(mwApp.Project.States[1].CenterFreqMhz.HasValue && Math.Abs(mwApp.Project.States[1].CenterFreqMhz!.Value - 12345.0) < 1e-6,
                        "Override state should store edited CenterFreqMhz");
                    win.SideFreqBox.Text = mwApp.Project.Config.CenterFreqMhz.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    win.FinishSideEdit(win.SideFreqBox);
                    assert(mwApp.Project.States[1].CenterFreqMhz == null,
                        "Entering nominal value in override state should clear redundant CenterFreqMhz override to null");
                }
                finally
                {
                    mwApp.IsDirty = false;
                    win.Close();
                }
            }
            finally
            {
                TryCleanupDir(mwDir);
            }
        });
    }
}
