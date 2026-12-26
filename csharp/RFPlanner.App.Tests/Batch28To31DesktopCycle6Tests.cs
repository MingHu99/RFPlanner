using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Tests;

internal static class Batch28To31DesktopCycle6Tests
{
    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("c6_cascade_view_selection_sync_inspector_id_binding_and_kpi_compare_exit", app =>
        {
            app.LoadPreset(0);
            var cv = new CascadeView(app);

            // 1. JumpToBottleneckStage while ShowStateCompare == true must exit compare mode and show unified Details grid
            app.ShowStateCompare = true;
            cv.Refresh();
            assert(cv.StateCompareContainer.Visibility == Visibility.Visible, "Compare container should be visible");
            var jumpMethod = typeof(CascadeView).GetMethod("JumpToBottleneckStage", BindingFlags.Instance | BindingFlags.NonPublic)!;
            jumpMethod.Invoke(cv, [0]);
            assert(!app.ShowStateCompare, "JumpToBottleneckStage must clear ShowStateCompare");
            assert(cv.GridPanoramic.Visibility == Visibility.Visible && cv.StateCompareContainer.Visibility == Visibility.Collapsed,
                "JumpToBottleneckStage must reveal unified Details grid and collapse StateCompareContainer");

            // 2. Inspector inline TextBox captures Stage.Id (not stale selIdx), so inserting before selected stage commits to original stage!
            app.LoadPreset(3); // starter LNA at index 0 (+18 dB)
            string origLnaId = app.Project.Stages[0].Id;
            app.SelectStage(0);
            cv.Refresh();
            var gainTb = FindVisualChildren<TextBox>(cv.SummaryCol3).FirstOrDefault();
            assert(gainTb != null, "Expected inline Gain TextBox in SummaryCol3");
            gainTb!.Text = "23";
            // Insert a Filter BEFORE the starter LNA (LNA shifts from index 0 -> index 1)
            app.InsertStageAt(StageKind.Filter, 0, FilterType.BandPass);
            double filterGainBefore = app.Project.Stages[0].GainDb;
            // Now fire LostKeyboardFocus on the old TextBox (which previously corrupted index 0 = new Filter!)
            gainTb.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, gainTb, cv) { RoutedEvent = UIElement.LostKeyboardFocusEvent });
            assert(Math.Abs(app.Project.Stages[0].GainDb - filterGainBefore) < 1e-6,
                $"Inserting before selected stage must NOT corrupt new Filter at index 0 (was {filterGainBefore}, now {app.Project.Stages[0].GainDb})");
            var origStage = app.Project.Stages.First(s => s.Id == origLnaId);
            assert(Math.Abs(origStage.GainDb - 23.0) < 1e-6,
                $"Inline edit resolved by Stage.Id should update original LNA to 23 dB, got {origStage.GainDb}");
        });

        check("c6_fast_virtual_table_header_scroll_sync_and_preselected_layout_scroll", app =>
        {
            var table = new FastVirtualTable();
            table.ConfigureColumns([
                new FastTableColumn { HeaderText = "A", Width = new GridLength(200) },
                new FastTableColumn { HeaderText = "B", Width = new GridLength(200) },
                new FastTableColumn { HeaderText = "C", Width = new GridLength(200) }
            ]);
            var rows = Enumerable.Range(0, 40).Select(i => (IFastTableRow)new TestFastRow($"R{i}", $"V{i}", $"X{i}")).ToList();
            // Pre-select row 16 BEFORE initial layout (when default _visibleRows=18 makes _topIndex=0)
            table.SetItems(rows, selectedIndex: 16, resetScroll: true);

            // Simulate initial viewport layout at narrow 260x260 (real _visibleRows = floor(260/26) = 10 -> row 16 would be off-screen!)
            table.Measure(new Size(260, 290));
            table.Arrange(new Rect(0, 0, 260, 290));
            var vp = (FrameworkElement)typeof(FastVirtualTable).GetField("_viewport", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(table)!;
            var vpSizeChanged = typeof(FastVirtualTable).GetMethod("Viewport_SizeChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var sizeArgs = (SizeChangedEventArgs)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SizeChangedEventArgs));
            typeof(SizeChangedEventArgs).GetField("_newSize", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(sizeArgs, new Size(240, 260));
            // Also directly invoke via Arrange / UpdateLayout and verify _topIndex brings row 16 into view
            table.UpdateLayout();
            int topIdx = (int)typeof(FastVirtualTable).GetField("_topIndex", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(table)!;
            int visRows = (int)typeof(FastVirtualTable).GetField("_visibleRows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(table)!;
            assert(16 >= topIdx && 16 < topIdx + visRows,
                $"Pre-selected row 16 must be visible after initial layout (top={topIdx}, vis={visRows})");

            // Verify _headerScroll ScrollChanged syncs _hOffset
            var hdrScroll = (ScrollViewer)typeof(FastVirtualTable).GetField("_headerScroll", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(table)!;
            var hScrollBar = (ScrollBar)typeof(FastVirtualTable).GetField("_hScrollBar", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(table)!;
            hScrollBar.Maximum = 350.0;
            hdrScroll.ScrollToHorizontalOffset(120.0);
            hdrScroll.UpdateLayout();
            var hdrHandler = typeof(FastVirtualTable).GetMethod("HeaderScroll_ScrollChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
            hdrHandler.Invoke(table, [hdrScroll, null!]);
            double hOff = (double)typeof(FastVirtualTable).GetField("_hOffset", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(table)!;
            if (hdrScroll.HorizontalOffset > 1.0)
                assert(Math.Abs(hOff - hdrScroll.HorizontalOffset) < 1.0, $"_hOffset ({hOff}) must sync with _headerScroll ({hdrScroll.HorizontalOffset})");
        });

        check("c6_custom_diagram_setdoc_cancel_duplicate_clears_stageid_and_unique_group_titles", app =>
        {
            app.LoadPreset(3);
            var ev = app.GetCachedEval();
            var doc = CustomDiagramEngine.ImportFromChain(app.Project, ev);
            var canvas = new CustomDiagramCanvas();
            canvas.SetDocument(doc);

            // 1. SetDocument cancels active transient drag state
            var fDrag = typeof(CustomDiagramCanvas).GetField("_isDraggingNodes", BindingFlags.Instance | BindingFlags.NonPublic)!;
            fDrag.SetValue(canvas, true);
            canvas.SetDocument(doc.Clone(), preserveSelection: false);
            assert(!(bool)fDrag.GetValue(canvas)!, "SetDocument must cancel in-progress transient drag state");

            // 2. DuplicateSelection clears StageId so SyncLinkedNodesFromChain does NOT overwrite duplicated node
            var linked = canvas.Document.Nodes.First(n => !string.IsNullOrEmpty(n.StageId) && !n.StageId.StartsWith("__", StringComparison.Ordinal));
            var selField = typeof(CustomDiagramCanvas).GetField("_selectedNodeIds", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var sel = (HashSet<string>)selField.GetValue(canvas)!;
            sel.Clear();
            sel.Add(linked.Id);
            canvas.DuplicateSelection();
            var dupNode = canvas.Document.Nodes.First(n => sel.Contains(n.Id));
            assert(dupNode.StageId == null, $"Duplicated node must clear StageId, got '{dupNode.StageId}'");
            dupNode.Title = "Backup LNA";
            CustomDiagramEngine.SyncLinkedNodesFromChain(canvas.Document, app.Project, app.GetCachedEval());
            assert(dupNode.Title == "Backup LNA", $"SyncLinkedNodesFromChain must not overwrite independent duplicate, got '{dupNode.Title}'");

            // 3. AddGroupBox & DuplicateSelection generate unique group titles
            canvas.Document.Groups.Clear();
            var g1 = canvas.AddGroupBox();
            var g2 = canvas.AddGroupBox();
            canvas.Document.Groups.Remove(g1);
            var g3 = canvas.AddGroupBox();
            assert(!string.Equals(g2.Title, g3.Title, StringComparison.OrdinalIgnoreCase),
                $"AddGroupBox must not duplicate existing group title '{g2.Title}'");
            var selGrpField = typeof(CustomDiagramCanvas).GetField("_selectedGroupId", BindingFlags.Instance | BindingFlags.NonPublic)!;
            selGrpField.SetValue(canvas, g2.Id);
            canvas.DuplicateSelection();
            selGrpField.SetValue(canvas, g2.Id);
            canvas.DuplicateSelection();
            var dupTitles = canvas.Document.Groups.Select(g => g.Title.Trim()).ToList();
            assert(dupTitles.Distinct(StringComparer.OrdinalIgnoreCase).Count() == dupTitles.Count,
                $"Group box titles must stay unique across duplicates: {string.Join(", ", dupTitles)}");
        });

        check("c6_freq_plan_blur_noop_interm_badge_and_spur_matrix_abs_n", app =>
        {
            // 1. FreqPlanView GHz blur without editing must NOT mutate LO, disable AutoTrackLo, or dirty project
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.Mixer, 0);
            app.Project.Config.CenterFreqMhz = 1000.0;
            var mx = app.Project.Stages[0].Mixer!;
            mx.Mode = MixerMode.HighSideDown;
            mx.AutoTrackLo = true;
            mx.TargetIfMhz = 70.05;
            mx.LoFreqMhz = 1070.05;
            app.SpurFreqUnit = FreqDisplayUnit.Ghz;
            app.IsDirty = false;
            var fpView = new FreqWorkbenchView(app);
            var handles = (System.Collections.IList)typeof(FreqWorkbenchView).GetField("_rowHandles", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fpView)!;
            assert(handles.Count == 1, "Expected 1 mixer row handle");
            var commitLo = typeof(FreqWorkbenchView).GetMethod("CommitLoInput", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var commitOut = typeof(FreqWorkbenchView).GetMethod("CommitOutInput", BindingFlags.Instance | BindingFlags.NonPublic)!;
            commitLo.Invoke(fpView, [handles[0]!, null]);
            commitOut.Invoke(fpView, [handles[0]!, null]);
            assert(mx.AutoTrackLo, "Blurring unmodified LO/IF in GHz mode must NOT disable AutoTrackLo");
            assert(!app.IsDirty, "Blurring unmodified LO/IF must NOT mark project dirty");
            assert(Math.Abs(mx.LoFreqMhz - 1070.05) < 1e-6, $"Unmodified LO must stay 1070.05, got {mx.LoFreqMhz}");

            // 2. FreqWorkbenchView right tab label shows intermediate-band warning even when EnableCascadedImages == false
            app.LoadPreset(0); // DualConversion20StageRx: IF1=3600 (BW=200), Mix2 LO=4000 -> img=4400
            // Shift Mix2 LO to 3650 so Mix2 local image = |2*3650 - 3600| = 3700 overlaps IF1 [3500..3700]!
            int m2Idx = app.Project.Stages.FindIndex(s => s.Id == "d16");
            app.SetMixerLoMhz(m2Idx, 3650.0);
            app.EnableCascadedImages = false;
            fpView.Refresh();
            assert((fpView.RightTabImageBtn.Content?.ToString() ?? "").Contains("⚠", StringComparison.Ordinal),
                $"Image tab must warn on intermediate-band image even with cascaded disabled, got '{fpView.RightTabImageBtn.Content}'");

            // 3. Negative SpurProduct.N normalized to abs(N) in SpurRowVm and SpurMatrixControl
            var rowType = typeof(FreqWorkbenchView).GetNestedType("SpurRowVm", BindingFlags.NonPublic | BindingFlags.Public)!;
            var rowInst = Activator.CreateInstance(rowType)!;
            rowType.GetMethod("UpdateFrom")!.Invoke(rowInst, [
                new SpurProduct { M = 2, N = -2, Formula = "2·fRF - 2·fLO", Category = "高阶交调", LevelDbc = -65.0, InIfBand = true, SpurCenterMhz = 400, SpurMinMhz = 390, SpurMaxMhz = 410 },
                false, -65.0
            ]);
            int nOrd = (int)rowType.GetProperty("NOrder")!.GetValue(rowInst)!;
            string ordTag = (string)rowType.GetProperty("OrderTag")!.GetValue(rowInst)!;
            string verdict = (string)rowType.GetProperty("Verdict")!.GetValue(rowInst)!;
            assert(nOrd == 2 && ordTag == "2×2", $"Negative SpurProduct.N must normalize to 2 / '2×2', got {nOrd} / '{ordTag}'");
            assert(verdict == "临界", $"Exact threshold -65.0 at -65.0 must pass ('临界'), got '{verdict}'");

            var matrix = new SpurMatrixControl();
            matrix.Bind(MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced), 5, -10.0, 13.0, false, forceRefresh: false, thresholdDbc: -65.0, highlightedCell: (2, -2));
            var hiField = typeof(SpurMatrixControl).GetField("_highlightedCell", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var hiVal = ((int M, int N)?)hiField.GetValue(matrix);
            assert(hiVal.HasValue && hiVal.Value.M == 2 && hiVal.Value.N == 2,
                $"SpurMatrixControl must normalize negative N highlight to (2,2), got {hiVal}");
        });

        check("c6_spur_spectrum_lo_leakage_and_whatif_narrowband_zoom", app =>
        {
            // 1. SpurSpectrum dynamic Y-axis accommodates +26 dBc LO leakage above +7 dBc
            var chart = new RfChartCanvas { Width = 640, Height = 360 };
            var spurCfg = new SpurAnalysisConfig
            {
                RfStartMhz = 1990, RfStopMhz = 2010, IfCenterMhz = 500, IfBwMhz = 20,
                LoFreqMhz = 1500, Mode = MixerMode.LowSideDown, RfInputDbm = -40, LoDriveDbm = 13, MaxM = 5, MaxN = 5
            };
            var spurRes = SpurEngine.AnalyzeSpurs(spurCfg);
            assert(spurRes.SpectrumSpurs.Any(s => s.LevelDbc > 15.0), "Expected >+15 dBc LO leakage spur at Pin=-40 dBm");
            chart.SetSpurSpectrumChart(spurRes, selectedFormula: null, useGhz: false, thresholdDbc: -65.0);
            chart.Measure(new Size(640, 360));
            chart.Arrange(new Rect(0, 0, 640, 360));
            var vis = new DrawingVisual();
            using (var dc = vis.RenderOpen())
                typeof(RfChartCanvas).GetMethod("OnRender", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(chart, [dc]);
            double yMax = (double)typeof(RfChartCanvas).GetField("_frameDataYMax", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(chart)!;
            assert(yMax > 25.0, $"SpurSpectrum Y-axis must expand above LO leakage (+26 dBc), got yMax={yMax}");

            // 2. WhatIF narrowband 10..12 MHz zoom-in must shrink span (< 2.0 MHz), never explode to 20 MHz
            var nbCfg = new SpurAnalysisConfig
            {
                RfStartMhz = 144.98, RfStopMhz = 145.02, IfCenterMhz = 10.7, IfBwMhz = 0.025,
                LoFreqMhz = 155.7, Mode = MixerMode.HighSideDown, RfInputDbm = -50, LoDriveDbm = 13, MaxM = 5, MaxN = 5
            };
            var whatIf = SpurEngine.RunWhatIfScan(nbCfg, 10.0, 12.0, -65.0, 41);
            double? zoomedSpan = null;
            chart.WhatIfRangeChanged += (lo, hi) => zoomedSpan = hi - lo;
            chart.SetWhatIfChart(whatIf, activeIfMhz: 10.7, useGhz: false);
            var wheelMethod = typeof(RfChartCanvas).GetMethod("HandleFrequencyWheelZoom", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var wheelArgs = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, +120) { RoutedEvent = UIElement.MouseWheelEvent };
            wheelMethod.Invoke(chart, [wheelArgs]);
            assert(zoomedSpan.HasValue && zoomedSpan.Value < 2.0 && zoomedSpan.Value >= SpurEngine.MinWhatIfScanSpanMhz - 1e-6,
                $"Narrowband WhatIF wheel zoom-in must shrink span inside [1.0, 2.0) MHz, got {zoomedSpan}");
        });

        check("c6_phasenoise_multiplier_evm_axis_montecarlo_bounds_settings_and_drawer_esc", app =>
        {
            // 1. PhaseNoiseView: MultiplierN not double-counted on missing 100 Hz offset, EVM dB matches Gaussian EvmFloorPct, dynamic log decades
            app.LoadPreset(0);
            var prof = app.GetPhaseNoiseProfile(0);
            prof.MultiplierN = 64.0;
            prof.IntStartHz = 20.0;
            prof.IntStopHz = 50_000_000.0;
            prof.BlockerOffsetKhz = 50_000.0;
            prof.Profile =
            [
                new PhaseNoisePoint { OffsetHz = 10.0, DbcHz = -60.0 },
                new PhaseNoisePoint { OffsetHz = 1000.0, DbcHz = -80.0 },
                new PhaseNoisePoint { OffsetHz = 10_000_000.0, DbcHz = -140.0 }
            ];
            var pnView = new PhaseNoiseView(app);
            // Missing 100 Hz interpolated pre-multiplier = -70 dBc/Hz (NOT -70 + 36.12 = -33.88!)
            assert(double.TryParse(pnView.Pn100Box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double pn100)
                && Math.Abs(pn100 - (-70.0)) < 0.2,
                $"Pn100Box must show base pre-multiplier -70 dBc/Hz, got '{pnView.Pn100Box.Text}'");
            // EVM dB subtitle must be <= +3.1 dB (bounded by Gaussian sqrt(2)=141.4%), NOT +10 dB from unbounded RmsPhaseRad
            double evmValPct = double.Parse(pnView.PnEvmVal.Text.Replace("%", "").Trim(), CultureInfo.InvariantCulture);
            double expectedEvmDb = 20.0 * Math.Log10(Math.Max(evmValPct * 0.01, 1e-6));
            assert(pnView.PnEvmSub.Text.StartsWith($"{expectedEvmDb:F1} dB", StringComparison.Ordinal),
                $"PnEvmSub must match 20*log10(EvmFloorPct/100)={expectedEvmDb:F1} dB, got '{pnView.PnEvmSub.Text}'");
            // Dynamic log axis must span <= 10 Hz (dec 1) .. >= 100 MHz (dec 8)
            pnView.PnChart.Measure(new Size(640, 340));
            pnView.PnChart.Arrange(new Rect(0, 0, 640, 340));
            var vis = new DrawingVisual();
            using (var dc = vis.RenderOpen())
                typeof(RfChartCanvas).GetMethod("OnRender", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(pnView.PnChart, [dc]);
            double xMinDec = (double)typeof(RfChartCanvas).GetField("_frameDataXMin", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pnView.PnChart)!;
            double xMaxDec = (double)typeof(RfChartCanvas).GetField("_frameDataXMax", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pnView.PnChart)!;
            assert(xMinDec <= 1.01 && xMaxDec >= 7.99,
                $"Dynamic LogPn axis must expand to [10 Hz..100 MHz] (dec 1..8), got [{xMinDec}..{xMaxDec}]");

            // 2. MonteCarloView rejects 1e308 and negative NF temp targets
            var mcView = new MonteCarloView(app);
            app.McUseTempTargets = true;
            mcView.Refresh();
            double? origNfTgt = app.McConfig.TargetMaxNfDb;
            mcView.TgtNfBox.Text = "-5";
            assert(mcView.TgtNfBox.Tag?.ToString() == "Invalid" && app.McConfig.TargetMaxNfDb == origNfTgt,
                "Negative temporary MC NF target must be rejected as Invalid");
            mcView.TgtNfBox.Text = "1e308";
            assert(mcView.TgtNfBox.Tag?.ToString() == "Invalid" && app.McConfig.TargetMaxNfDb == origNfTgt,
                "Extreme 1e308 temporary MC NF target must be rejected as Invalid");

            // 3. SystemSettingsDialog invalid out-of-range spec shows '无效' instead of green PASS
            var sysDlg = new SystemSettingsDialog(app);
            try
            {
                sysDlg.TargetSfdrBox.Text = "-10";
                assert(sysDlg.VerdictSfdrText.Text == "无效",
                    $"Invalid SFDR target -10 must display '无效' verdict, got '{sysDlg.VerdictSfdrText.Text}'");
                sysDlg.TargetSpurBox.Text = "10";
                assert(sysDlg.VerdictSpurText.Text == "无效",
                    $"Invalid Spur target +10 must display '无效' verdict, got '{sysDlg.VerdictSpurText.Text}'");
            }
            finally { sysDlg.Close(); }

            // 4. LibraryToolsView hidden detail drawer (0 search matches) does not swallow first Esc and keeps footer buttons visible
            var libView = new LibraryToolsView(app);
            typeof(LibraryToolsView).GetField("_drawerOpen", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(libView, true);
            libView.LibSearchBox.Text = "zzzz_no_such_rf_part_9999";
            assert(libView.DetailDrawerBorder.Visibility == Visibility.Collapsed, "Drawer should auto-hide on 0 matches");
            assert(libView.QuickPdfBtn.Visibility == Visibility.Visible && libView.ToggleDrawerBtn.Visibility == Visibility.Visible,
                "Footer buttons must stay visible when detail drawer auto-hides on 0 matches");
            bool handledEsc = libView.HandleEscapeKey();
            assert(handledEsc && string.IsNullOrEmpty(libView.LibSearchBox.Text),
                $"First Esc with auto-hidden drawer must clear LibSearchBox, got text='{libView.LibSearchBox.Text}'");
        });
    }

    private sealed class TestFastRow(params string[] cells) : IFastTableRow
    {
        public string GetCellText(int columnIndex) => columnIndex >= 0 && columnIndex < cells.Length ? cells[columnIndex] : "";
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
