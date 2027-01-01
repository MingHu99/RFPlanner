using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Tests;

internal static class Batch47To49UiAuditDesktopTests
{
    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        // ─── Slice 1: Shell, Cascade, FreqPlan & FreqSpur ─────────────────────────────────────────
        check("ui44_s1_cascade_status_labels_tx_bypass_oip3_sort_isolation_and_minwidth", app =>
        {
            // S-05: Status labels distinguish 断路 / 带外 / 阻带 / 过载
            var sfbCut = new StageResult { SfbAllDisabled = true, Status = LevelStatus.Overloaded };
            assert(CascadeView.ResolveStageStatusLabel(sfbCut, true) == "断路", "Expected 断路 for SfbAllDisabled");

            var fltBpfOob = new StageResult { Kind = StageKind.Filter, EffectiveFilterType = FilterType.BandPass, Status = LevelStatus.NearCompression, StatusReason = "处于阻带衰减区" };
            assert(CascadeView.ResolveStageStatusLabel(fltBpfOob, true) == "带外", "Expected 带外 for BPF out-of-band warning");
            var fltBsfOob = new StageResult { Kind = StageKind.Filter, EffectiveFilterType = FilterType.BandStop, Status = LevelStatus.NearCompression, StatusReason = "落入陷波阻带" };
            assert(CascadeView.ResolveStageStatusLabel(fltBsfOob, false) == "阻带", "Expected 阻带 for BSF stopband warning");

            var compOver = new StageResult { Kind = StageKind.Amplifier, Status = LevelStatus.Overloaded, StatusReason = "超过 OP1dB 压缩" };
            assert(CascadeView.ResolveStageStatusLabel(compOver, true) == "过载", "Expected 过载 for compression overload");

            // S-11 & S-14: StateCompareGrid MinWidth >= 86 & independent ListCollectionViews across tables
            var cascade = new CascadeView(app);
            cascade.Refresh();
            var colSens = (DataGridColumn)cascade.FindName("ColStateSensOrPae")!;
            assert(colSens.MinWidth >= 86.0, $"Expected ColStateSensOrPae MinWidth >= 86, got {colSens.MinWidth}");

            var gPan = (DataGrid)cascade.FindName("GridPanoramic")!;
            assert(gPan.ItemsSource is ListCollectionView,
                "Expected unified Cascade Details DataGrid to bind a ListCollectionView");
            // Unified 2-tab Details grid: default shows #, Stage/Part, G, NF, NF%, OP1dB, OIP3, IP3%, Pout, Status (10 cols)
            app.Preferences.CascadeDetailColumns = null;
            var cascadeFresh = new CascadeView(app);
            cascadeFresh.Refresh();
            var gFresh = (DataGrid)cascadeFresh.FindName("GridPanoramic")!;
            int defaultVisibleCount = gFresh.Columns.Count(c => c.Visibility == Visibility.Visible);
            assert(defaultVisibleCount == 10, $"Expected 10 default visible Details columns, got {defaultVisibleCount}");
            assert(((DataGridColumn)cascadeFresh.FindName("ColPanGain")!).Visibility == Visibility.Visible
                && ((DataGridColumn)cascadeFresh.FindName("ColPanNf")!).Visibility == Visibility.Visible
                && ((DataGridColumn)cascadeFresh.FindName("ColDetNfPct")!).Visibility == Visibility.Visible
                && ((DataGridColumn)cascadeFresh.FindName("ColPanStageOp1")!).Visibility == Visibility.Visible
                && ((DataGridColumn)cascadeFresh.FindName("ColPanOip3")!).Visibility == Visibility.Visible
                && ((DataGridColumn)cascadeFresh.FindName("ColDetIp3Pct")!).Visibility == Visibility.Visible
                && ((DataGridColumn)cascadeFresh.FindName("ColDetPout")!).Visibility == Visibility.Visible
                && ((DataGridColumn)cascadeFresh.FindName("ColDetStatus")!).Visibility == Visibility.Visible,
                "Default Details table must show G, NF, NF%, OP1dB, OIP3, IP3%, Pout, and Status");
            assert(((DataGridColumn)cascadeFresh.FindName("ColDetCumGain")!).Visibility == Visibility.Collapsed
                && ((DataGridColumn)cascadeFresh.FindName("ColDetFreqIn")!).Visibility == Visibility.Collapsed
                && ((DataGridColumn)cascadeFresh.FindName("ColDetReason")!).Visibility == Visibility.Collapsed,
                "Optional columns must default to collapsed in Details table");

            cascadeFresh.SetDetailColumnVisible("freq_in", true, persist: false);
            assert(((DataGridColumn)cascadeFresh.FindName("ColDetFreqIn")!).Visibility == Visibility.Visible,
                "Column chooser must toggle optional column visibility on");
            cascadeFresh.SetDetailColumnVisible("freq_in", false, persist: false);
            assert(((DataGridColumn)cascadeFresh.FindName("ColDetFreqIn")!).Visibility == Visibility.Collapsed,
                "Column chooser must toggle optional column visibility off");

            // S-06: TX bypass preview shows OIP3 instead of IIP3
            app.LoadPreset(1); // DualConversionTx
            int ampIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Amplifier && s.Oip3Dbm.HasValue);
            assert(ampIdx >= 0, "Expected amplifier with OIP3 in TX preset");
            var eval = app.GetCachedEval();
            var deltaMethod = typeof(CascadeView).GetMethod("ComputeBypassDeltaSummary", BindingFlags.Instance | BindingFlags.NonPublic)!;
            string deltaTxt = (string)deltaMethod.Invoke(cascade, new object[] { eval, ampIdx })!;
            assert(deltaTxt.Contains("OIP3", StringComparison.Ordinal) && !deltaTxt.Contains("IIP3", StringComparison.Ordinal),
                $"TX bypass delta should report OIP3, got: {deltaTxt}");
        });

        check("ui44_s1_freqspur_start_no_swap_granular_override_table_sync_and_matrix_minwidth", app =>
        {
            // S-08: PreRej override does not lock RF Band or IF BW auto-sync
            var spurView = new FreqWorkbenchView(app);
            spurView.Refresh();
            app.SpurManualPreRejOverride = true;
            app.SpurPreRejDb = 42.0;
            assert(app.SpurManualRangeOverride, "Umbrella SpurManualRangeOverride should reflect PreRej override");
            assert(!app.SpurManualBandOverride && !app.SpurManualBwOverride, "Band/BW overrides should stay independent");

            double origRfStart = app.SpurRfStartMhz;
            app.Project.Config.CenterFreqMhz = 11000.0;
            app.MarkChanged();
            app.Notify();
            spurView.Refresh();
            assert(Math.Abs(app.SpurRfStartMhz - origRfStart) > 10.0,
                $"RF band should still track chain center frequency when only PreRej is overridden (start={app.SpurRfStartMhz})");
            assert(Math.Abs(app.SpurPreRejDb - 42.0) < 1e-6, "Manual PreRej must remain 42 dB");

            // S-03: Entering RfStart > current RfStop without editing RfStop pushes Stop up instead of swapping
            var rfStartBox = (TextBox)spurView.FindName("RfStartBox")!;
            rfStartBox.Text = "15000";
            var commitMethod = typeof(FreqWorkbenchView).GetMethod("CommitFreqParams", BindingFlags.Instance | BindingFlags.NonPublic)!;
            commitMethod.Invoke(spurView, new object?[] { rfStartBox });
            assert(Math.Abs(app.SpurRfStartMhz - 15000.0) < 1e-6, $"Expected SpurRfStartMhz=15000, got {app.SpurRfStartMhz}");
            assert(app.SpurRfStopMhz > 15000.0, $"Expected SpurRfStopMhz pushed > 15000, got {app.SpurRfStopMhz}");

            // S-07: SelectedSpurFormula reconciles SpurTable.SelectedIndex on Refresh
            var spurTable = (DataGrid)spurView.FindName("SpurTable")!;
            app.SelectedSpurFormula = "NON_EXISTENT_FORMULA";
            spurView.Refresh();
            assert(spurTable.SelectedIndex == -1, $"Expected SpurTable.SelectedIndex == -1 for absent formula, got {spurTable.SelectedIndex}");

            // S-09: SpurMatrixControl 9x9 sets MinWidth >= 40 on visible columns
            var matrix = new SpurMatrixControl();
            matrix.Bind(MixerSpurTable.FromPreset(default), 9, -30.0, 13.0, editBaseline: true, forceRefresh: true);
            var colDefsField = typeof(SpurMatrixControl).GetField("_colDefs", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var colDefs = (ColumnDefinition[])colDefsField.GetValue(matrix)!;
            for (int c = 1; c <= 10; c++)
                assert(colDefs[c].MinWidth >= 40.0, $"SpurMatrixControl col {c} MinWidth should be >= 40, got {colDefs[c].MinWidth}");
        });

        check("ui44_s1_freqplan_toolbar_wrap_and_table_minwidth", app =>
        {
            var fp = new FreqWorkbenchView(app);
            fp.Refresh();
            var mixerTable = (Grid)fp.FindName("MixerTableGrid")!;
            assert(mixerTable.MinWidth >= 660.0, $"Expected MixerTableGrid MinWidth >= 660, got {mixerTable.MinWidth}");
        });

        // ─── Slice 2: Charts, Plots, SParam, PhaseNoise & MonteCarlo ──────────────────────────────
        check("ui44_s2_chart_export_menu_cleanup_smith_open_circuit_and_line_bounds", app =>
        {
            var chart = new RfChartCanvas { Width = 640, Height = 360 };
            chart.SetLineChart("测试曲线", "dB", ["6000", "9000", "12000"],
            [
                new ChartSeries { Name = "Gain", Values = [10.0, 12.0, 11.0], Color = Color.FromRgb(0x02, 0x84, 0xC7) }
            ]);
            // Render interactively via OnRender (RenderToBitmap restores bounds in finally) to verify C-14 data bounds
            chart.Measure(new Size(640, 360));
            chart.Arrange(new Rect(0, 0, 640, 360));
            var onRender = typeof(RfChartCanvas).GetMethod("OnRender", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
                onRender.Invoke(chart, [dc]);
            var hasDataField = typeof(RfChartCanvas).GetField("_frameHasDataBounds", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var xMinField = typeof(RfChartCanvas).GetField("_frameDataXMin", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var xMaxField = typeof(RfChartCanvas).GetField("_frameDataXMax", BindingFlags.Instance | BindingFlags.NonPublic)!;
            assert((bool)hasDataField.GetValue(chart)!, "LineChart must populate _frameHasDataBounds for callout data tracking");
            assert(Math.Abs((double)xMinField.GetValue(chart)! - 6000.0) < 1e-6 && Math.Abs((double)xMaxField.GetValue(chart)! - 12000.0) < 1e-6,
                "LineChart must track numeric X axis [6000, 12000]");

            // C-01: OpenExportMenu sets _openedFromExportButton and hides callout items; CaptureRightClickContext clears placement
            var btn = new Button { Content = "导出" };
            var cm = chart.ContextMenu!;
            var flagField = typeof(RfChartCanvas).GetField("_openedFromExportButton", BindingFlags.Instance | BindingFlags.NonPublic)!;
            flagField.SetValue(chart, true);
            cm.PlacementTarget = btn;
            cm.Placement = PlacementMode.Bottom;
            var capMethod = typeof(RfChartCanvas).GetMethod("CaptureRightClickContext", BindingFlags.Instance | BindingFlags.NonPublic)!;
            capMethod.Invoke(chart, new object[] { new Point(120, 120) });
            assert(!(bool)flagField.GetValue(chart)!, "Right-click capture must clear _openedFromExportButton");
            assert(cm.ReadLocalValue(ContextMenu.PlacementTargetProperty) == DependencyProperty.UnsetValue,
                "Right-click capture must clear PlacementTarget so menu opens at cursor");
            assert(cm.ReadLocalValue(ContextMenu.PlacementProperty) == DependencyProperty.UnsetValue,
                "Right-click capture must clear Placement so menu opens at cursor");

            // C-15: Smith open-circuit point (Gamma = 1 + j0) renders without throwing & displays ∞ Ω
            var openSweep = new SParamSweepResult
            {
                Points = [new SweepPoint { FreqMhz = 10000.0, S11Re = 1.0, S11Im = 0.0, S22Re = 0.0, S22Im = 0.0, S11Db = 0.0, S21Db = -1.0, S22Db = -40.0, VswrIn = 999.0, VswrOut = 1.02 }]
            };
            chart.SetSmithChart("Smith Open", openSweep, useGhz: true, showS11: true, showS22: true);
            var hoverField = typeof(RfChartCanvas).GetField("_hoverPt", BindingFlags.Instance | BindingFlags.NonPublic)!;
            hoverField.SetValue(chart, new Point(450, 180));
            var smithBmp = chart.RenderToBitmap(640, 360, scale: 1.0);
            assert(smithBmp.PixelWidth == 640, "Smith chart open-circuit hover render failed");
        });

        check("ui44_s2_mc_snapshot_sparam_empty_rail_pn_readonly_and_empty_states", app =>
        {
            // C-02: MonteCarloView displays snapshot target line from run result even after editing config
            var mcView = new MonteCarloView(app);
            app.McUseTempTargets = true;
            app.McConfig.Iterations = 80;
            app.McConfig.TargetMinGainDb = 20.0;
            app.RunMonteCarloNow();
            app.McConfig.TargetMinGainDb = 85.0; // Mutate live config without re-running!
            mcView.Refresh();
            var yieldSub = (TextBlock)mcView.FindName("McYieldSub")!;
            assert(yieldSub.Text.Contains("G ", StringComparison.Ordinal), "Snapshot gain target must remain reflected");
            assert(Math.Abs((app.McResult!.TargetMinGainDb ?? 0) - 20.0) < 1e-6, "McResult must hold snapshot target 20 dB");

            // C-06 & C-11: PhaseNoiseView combined mode disables preset buttons and updates subtitle
            var pnView = new PhaseNoiseView(app);
            app.PnLoMode = PhaseNoiseLoMode.CombinedDual;
            pnView.Refresh();
            var ocxoBtn = (Button)pnView.FindName("PresetOcxoBtn")!;
            var pllBtn = (Button)pnView.FindName("PresetPllBtn")!;
            var yigBtn = (Button)pnView.FindName("PresetYigBtn")!;
            assert(!ocxoBtn.IsEnabled && !pllBtn.IsEnabled && !yigBtn.IsEnabled,
                "PhaseNoise preset buttons must be disabled in CombinedDual read-only mode");
            var pnIntSub = (TextBlock)pnView.FindName("PnIntSub")!;
            assert(pnIntSub.Text.Contains("RSS", StringComparison.Ordinal),
                $"CombinedDual PnIntSub should indicate RSS synthesis, got: {pnIntSub.Text}");

            // C-04: SParamView rail toggle & tabs remain responsive when chain has 0 non-mixer stages
            app.Project.Stages.Clear();
            app.Notify();
            var spView = new SParamView(app);
            spView.Refresh();
            var railCol = (ColumnDefinition)spView.FindName("SParamRailCol")!;
            double beforeW = railCol.Width.Value;
            var toggleMethod = typeof(SParamView).GetMethod("ToggleSParamRail_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            toggleMethod.Invoke(spView, new object?[] { spView, new RoutedEventArgs() });
            double afterW = railCol.Width.Value;
            assert(Math.Abs(afterW - beforeW) > 10.0, $"Empty-chain SParam rail toggle must change width ({beforeW} -> {afterW})");

            // C-12: PlotsView AGC empty chain uses SetEmptyState cleanly
            var plotsView = new PlotsView(app);
            app.ActiveChartMetric = ChartMetric.AgcSweep;
            plotsView.Refresh();
            var plotsCanvas = (RfChartCanvas)plotsView.FindName("ChartCanvas")!;
            var agcEmptyBmp = plotsCanvas.RenderToBitmap(640, 360, scale: 1.0);
            assert(agcEmptyBmp.PixelWidth == 640, "PlotsView empty AGC render failed");

            // C-13: PlotsView PinRange rejects > 100 dBm
            var pinStopBox = (TextBox)plotsView.FindName("PinStopBox")!;
            pinStopBox.Text = "2000";
            assert(Equals(pinStopBox.Tag, "Invalid"), "PinStopBox=2000 dBm must be flagged Invalid");
        });

        check("ui44_s2_renderers_bar_spur_whatif_logpn_narrow_and_dark_smoke", app =>
        {
            var chart = new RfChartCanvas { Width = 460, Height = 280 };

            // C-03: Grouped bars with showPointValues at 100% height + many stages
            var bars = Enumerable.Range(1, 19).Select(i => new BarCategoryItem
            {
                Label = $"S{i}",
                ValueA = i == 7 ? 100.0 : (i % 4) * 18.0,
                ValueB = i == 12 ? 96.0 : (i % 3) * 22.0
            }).ToList();
            chart.SetGroupedBarChart("噪声与失真贡献", "%", bars,
                "噪声", Color.FromRgb(0x02, 0x84, 0xC7),
                "失真", Color.FromRgb(0xD9, 0x77, 0x06), showPointValues: true);
            assert(chart.RenderToBitmap(460, 280, 1.0).PixelWidth == 460, "GroupedBar render failed");

            // C-07, C-09, C-10, C-16: SpurSpectrum, SpurChart, WhatIF (deep -140 dBc threshold & UpConvert)
            var spurCfg = new SpurAnalysisConfig
            {
                RfStartMhz = 1000, RfStopMhz = 1200, LoFreqMhz = 10000, IfCenterMhz = 11100, IfBwMhz = 200,
                Mode = MixerMode.UpConvert, MaxM = 5, MaxN = 5
            };
            var spurRes = SpurEngine.AnalyzeSpurs(spurCfg);
            chart.SetSpurSpectrumChart(spurRes, null, useGhz: true, thresholdDbc: -70.0);
            assert(chart.RenderToBitmap(460, 280, 1.0).PixelWidth == 460, "SpurSpectrum narrow render failed");

            chart.SetSpurChart(spurRes, null, useGhz: false, thresholdDbc: -70.0);
            assert(chart.RenderToBitmap(460, 280, 1.0).PixelWidth == 460, "SpurChart narrow render failed");

            var whatIf = SpurEngine.RunWhatIfScan(spurCfg, 9000, 13000, -140.0, 25);
            chart.SetWhatIfChart(whatIf, 11100.0, useGhz: true);
            assert(chart.RenderToBitmap(460, 280, 1.0).PixelWidth == 460, "WhatIf deep-threshold UpConvert render failed");

            // C-07, C-09, C-17: LogPhaseNoise wide span 10 Hz..1 GHz at narrow width
            var logSeries = new List<RfChartCanvas.LogPnSeries>
            {
                new() { Name = "合成相噪 (3 路 LO)", Color = Color.FromRgb(0x02, 0x84, 0xC7), Points = [(10, -70), (1e9, -165)] },
                new() { Name = "LO1 (13.6 GHz)", Color = Color.FromRgb(0x05, 0x96, 0x69), Dashed = true, Points = [(10, -75), (1e9, -168)] },
                new() { Name = "LO2 (4.0 GHz)", Color = Color.FromRgb(0xD9, 0x77, 0x06), Dashed = true, Points = [(10, -78), (1e9, -170)] }
            };
            chart.SetLogPhaseNoiseChart("本振单边带相位噪声曲线 L(f)（dBc/Hz · 对数频偏轴）", logSeries, 1e3, 1e7, 1e5, -120);
            assert(chart.RenderToBitmap(460, 280, 1.0).PixelWidth == 460, "LogPN narrow wide-span render failed");
        });

        // ─── Slice 3: Diagram, Library, Dialogs & Theme ───────────────────────────────────────────
        check("ui44_s3_diagram_canvas_kpi_width_and_zero_stage_tx_labels", app =>
        {
            // D-01: Brief & Detailed logical size expands for long incomplete KPI banner
            app.LoadPreset(1); // TX preset
            var evalTx = app.GetCachedEval();
            var briefSz = DiagramCanvas.ComputeLogicalSize(evalTx, detailed: false);
            var detSz = DiagramCanvas.ComputeLogicalSize(evalTx, detailed: true);
            assert(briefSz.Width >= 1240.0 && detSz.Width >= 1140.0, "DiagramCanvas sizes below minimum");
            assert(DiagramCanvas.RenderToBitmap(app.Project, evalTx, detailed: false, scale: 1.0).PixelWidth >= 1240, "Brief render failed");
            assert(DiagramCanvas.RenderToBitmap(app.Project, evalTx, detailed: true, scale: 1.0).PixelWidth >= 1140, "Detailed render failed");

            // 0-stage TX chain renders cleanly without throwing
            app.Project.Stages.Clear();
            var emptyTxEval = CascadeEngine.EvaluateChain(app.Project);
            var emptyBmp = DiagramCanvas.RenderToBitmap(app.Project, emptyTxEval, detailed: true, scale: 1.0);
            assert(emptyBmp.PixelWidth == 840 && emptyBmp.PixelHeight == 240, "0-stage TX Detailed render failed");
        });

        check("ui44_s3_empty_state_clearance_datagrid_grippers_and_focus_triggers", app =>
        {
            // D-02 & D-12: Empty state overlays keep 31px header strip uncovered; scrollbars enabled on match notes
            var libView = new LibraryToolsView(app);
            var libEmpty = (Border)libView.FindName("LibEmptyStatePanel")!;
            assert(Math.Abs(libEmpty.Margin.Top - 31.0) < 1e-6, $"LibEmptyStatePanel top margin should be 31, got {libEmpty.Margin.Top}");
            var drawerNotes = (TextBox)libView.FindName("DrawerMatchNotesBox")!;
            assert(drawerNotes.VerticalScrollBarVisibility == ScrollBarVisibility.Auto, "DrawerMatchNotesBox needs VerticalScrollBarVisibility=Auto");
            assert(libView.FindName("QuickActionsDivider") is Border, "QuickActionsDivider must be named for visibility sync");

            var picker = new ComponentPickerDialog(app);
            var pickerEmpty = (Border)picker.FindName("PickerEmptyStatePanel")!;
            assert(Math.Abs(pickerEmpty.Margin.Top - 31.0) < 1e-6, $"PickerEmptyStatePanel top margin should be 31, got {pickerEmpty.Margin.Top}");

            // D-03: DataGridColumnHeader template includes PART_LeftHeaderGripper & PART_RightHeaderGripper
            var hdrStyle = (Style)Application.Current.FindResource(typeof(DataGridColumnHeader));
            var hdr = new DataGridColumnHeader { Style = hdrStyle, Content = "增益" };
            hdr.ApplyTemplate();
            assert(hdr.Template.FindName("PART_LeftHeaderGripper", hdr) is Thumb, "DataGridColumnHeader missing PART_LeftHeaderGripper");
            assert(hdr.Template.FindName("PART_RightHeaderGripper", hdr) is Thumb, "DataGridColumnHeader missing PART_RightHeaderGripper");
            assert(hdr.Template.FindName("SortArrow", hdr) is System.Windows.Shapes.Path, "DataGridColumnHeader missing SortArrow");

            // D-13: CheckBox & primary button styles include IsKeyboardFocused triggers
            foreach (object key in new object[] { typeof(CheckBox), "GlassButton", "AccentButton", "DangerButton", "CompactPillButton" })
            {
                var st = (Style)Application.Current.FindResource(key);
                var tplSetter = st.Setters.OfType<Setter>().First(s => s.Property == Control.TemplateProperty);
                var tpl = (ControlTemplate)tplSetter.Value;
                bool hasFocusTrigger = tpl.Triggers.OfType<Trigger>().Any(t => t.Property == UIElement.IsKeyboardFocusedProperty && Equals(t.Value, true));
                assert(hasFocusTrigger, $"Style {key} missing IsKeyboardFocused visual trigger");
            }
        });

        check("ui44_s3_custom_diagram_drop_clamp_palette_width_and_symbol_min_height", app =>
        {
            // D-08: Collapsed palette column width is 72
            var diagView = new DiagramView(app);
            var palCol = (ColumnDefinition)diagView.FindName("PaletteCol")!;
            assert(Math.Abs(palCol.Width.Value - 72.0) < 1e-6, $"Expected collapsed PaletteCol width 72, got {palCol.Width.Value}");

            // D-10: Symbol-aware min height
            assert(Math.Abs(DiagramView.MinNodeHeightForSymbol(DiagramSymbolKind.Lna) - 64.0) < 1e-6, "Standard symbol min height should be 64");
            assert(Math.Abs(DiagramView.MinNodeHeightForSymbol(DiagramSymbolKind.RfPort) - 52.0) < 1e-6, "RfPort min height should be 52");
            assert(Math.Abs(DiagramView.MinNodeHeightForSymbol(DiagramSymbolKind.Note) - 32.0) < 1e-6, "Note min height should be 32");

            // D-11: Drop clamp works even when SnapToGrid == false
            var canvas = new CustomDiagramCanvas();
            canvas.Document.SnapToGrid = false;
            var dropped = canvas.AddSymbolNode(DiagramSymbolKind.Lna, -100, -50);
            assert(dropped.X >= 20.0 && dropped.Y >= 80.0, $"Drop without snap must clamp to (>=20, >=80), got ({dropped.X}, {dropped.Y})");

            // D-10 render smoke: compact legacy node height renders cleanly with clipping
            dropped.Height = 36.0;
            var bmp = CustomDiagramCanvas.RenderToBitmap(canvas.Document, scale: 1.0);
            assert(bmp.PixelWidth > 0 && bmp.PixelHeight > 0, "Compact-height custom node render failed");

            // D-04: Multi-select arrow nudge against left wall preserves exact relative horizontal spacing
            canvas.Document.Nodes.Clear();
            canvas.Document.Groups.Clear();
            var n1 = new DiagramNode { Id = "n1", Symbol = DiagramSymbolKind.Lna, Title = "N1", X = 30, Y = 120, Width = 100, Height = 72 };
            var n2 = new DiagramNode { Id = "n2", Symbol = DiagramSymbolKind.Bpf, Title = "N2", X = 180, Y = 120, Width = 100, Height = 72 };
            canvas.Document.Nodes.Add(n1);
            canvas.Document.Nodes.Add(n2);
            canvas.SelectAllNodes();
            var keyDownMethod = typeof(CustomDiagramCanvas).GetMethod("OnCanvasKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var leftArgs = new KeyEventArgs(Keyboard.PrimaryDevice, new HeadlessPresentationSource(canvas), 0, Key.Left)
            {
                RoutedEvent = UIElement.KeyDownEvent
            };
            keyDownMethod.Invoke(canvas, new object[] { canvas, leftArgs });
            keyDownMethod.Invoke(canvas, new object[] { canvas, leftArgs });
            assert(Math.Abs(n1.X - 20.0) < 1e-6, $"Leftmost node should clamp at 20, got {n1.X}");
            assert(Math.Abs((n2.X - n1.X) - 150.0) < 1e-6, $"Multi-select nudge must preserve 150px spacing, got {n2.X - n1.X}");

            // D-04: Upward nudge of an AutoFit-grouped node stops at Y >= 108 so AutoFit header box stays at Y >= 76 below title
            canvas.Document.Groups.Add(new DiagramGroupBox { Id = "gaf", Title = "AutoFront", AutoFit = true, X = 10, Y = 88, Width = 280, Height = 120 });
            n1.Group = "AutoFront";
            var upArgs = new KeyEventArgs(Keyboard.PrimaryDevice, new HeadlessPresentationSource(canvas), 0, Key.Up)
            {
                RoutedEvent = UIElement.KeyDownEvent
            };
            keyDownMethod.Invoke(canvas, new object[] { canvas, upArgs });
            keyDownMethod.Invoke(canvas, new object[] { canvas, upArgs });
            assert(n1.Y >= 108.0, $"AutoFit-grouped node must clamp at Y >= 108, got {n1.Y}");
            assert(canvas.Document.Groups[0].Y >= 76.0, $"AutoFit group top must stay >= 76 below title, got {canvas.Document.Groups[0].Y}");

            // D-05: NodeGroupBox_LostFocus creates/refits explicit group box cleanly
            app.DiagramMode = DiagramViewMode.CustomEditor;
            diagView.Refresh();
            var customCanvas = (CustomDiagramCanvas)diagView.FindName("CustomCanvas")!;
            assert(customCanvas.Document.Nodes.Count > 0, "Expected nodes in custom diagram");
            var firstNode = customCanvas.Document.Nodes[0];
            var selIdsField = typeof(CustomDiagramCanvas).GetField("_selectedNodeIds", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var selIds = (HashSet<string>)selIdsField.GetValue(customCanvas)!;
            selIds.Clear();
            selIds.Add(firstNode.Id);
            var syncInsp = typeof(DiagramView).GetMethod("SyncInspector", BindingFlags.Instance | BindingFlags.NonPublic)!;
            syncInsp.Invoke(diagView, null);
            var grpBox = (TextBox)diagView.FindName("NodeGroupBox")!;
            grpBox.Text = "Batch49新建分组";
            var grpLost = typeof(DiagramView).GetMethod("NodeGroupBox_LostFocus", BindingFlags.Instance | BindingFlags.NonPublic)!;
            grpLost.Invoke(diagView, new object?[] { grpBox, new RoutedEventArgs() });
            assert(customCanvas.Document.Groups.Any(g => g.Title == "Batch49新建分组"),
                "NodeGroupBox_LostFocus must auto-create/refit explicit group box for newly typed group name");
        });

        check("ui44_s3_stage_editor_clears_stale_tags_and_lib_editor_single_freq_bpf", app =>
        {
            // D-06: Stale Invalid tag on NfBox clears when switching from Amplifier to Passive Attenuator via Library entry
            int ampIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Amplifier);
            assert(ampIdx >= 0, "Expected amplifier stage");
            var dlg = new StageEditorDialog(app, ampIdx);
            var nfBox = (TextBox)dlg.FindName("NfBox")!;
            nfBox.Text = "abc";
            assert(Equals(nfBox.Tag, "Invalid"), "Invalid NF text should flag NfBox.Tag");

            var applyLib = typeof(StageEditorDialog).GetMethod("ApplyLibraryEntry", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var passiveEntry = new RFPlanner.Core.Storage.LibraryEntry
            {
                Id = "test-att",
                Stage = new Stage { Name = "测试衰减器", PartNumber = "ATT-3", Kind = StageKind.Attenuator, GainDb = -3.0, NfDb = 3.0 }
            };
            applyLib.Invoke(dlg, [passiveEntry]);
            assert(nfBox.Tag == null, "Switching to passive stage must clear stale Invalid Tag on NfBox");

            // Cable estimator Invalid tag clears when user edits box
            int cblIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Cable);
            assert(cblIdx >= 0, "Expected cable stage in default preset");
            var cblDlg = new StageEditorDialog(app, cblIdx);
            var cableLen = (TextBox)cblDlg.FindName("CableLenBox")!;
            cableLen.Text = "bad";
            var applyCalc = typeof(StageEditorDialog).GetMethod("CableApplyCalc_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            applyCalc.Invoke(cblDlg, new object?[] { cblDlg, new RoutedEventArgs() });
            assert(Equals(cableLen.Tag, "Invalid"), "Invalid cable length should flag CableLenBox.Tag");
            cableLen.Text = "1.2";
            assert(cableLen.Tag == null, "Editing CableLenBox must clear stale Invalid Tag");

            // D-07: LibraryEntryEditorDialog allows single-frequency "140 MHz" BPF with blank optional passband bounds
            var libDlg = new LibraryEntryEditorDialog(null);
            var libKindCombo = (ComboBox)libDlg.FindName("KindCombo")!;
            libKindCombo.SelectedIndex = Array.IndexOf(Enum.GetValues<StageKind>(), StageKind.Filter);
            var nameBox = (TextBox)libDlg.FindName("NameBox")!;
            var partBox = (TextBox)libDlg.FindName("PartBox")!;
            var freqBox = (TextBox)libDlg.FindName("FreqBox")!;
            var matchNotes = (TextBox)libDlg.FindName("MatchingNotesBox")!;
            assert(matchNotes.VerticalScrollBarVisibility == ScrollBarVisibility.Auto, "MatchingNotesBox needs VerticalScrollBarVisibility=Auto");

            nameBox.Text = "140 MHz SAW";
            partBox.Text = "SAW-140M";
            freqBox.Text = "140 MHz";
            var validate = typeof(LibraryEntryEditorDialog).GetMethod("ValidateInputs", BindingFlags.Instance | BindingFlags.NonPublic)!;
            bool okSingle = (bool)validate.Invoke(libDlg, null)!;
            assert(okSingle, "Single-frequency '140 MHz' BPF with blank optional passband fields must validate cleanly");

            // Explicit reversed passband still fails
            ((TextBox)libDlg.FindName("LibFltStartBox")!).Text = "200";
            ((TextBox)libDlg.FindName("LibFltStopBox")!).Text = "100";
            bool okReversed = (bool)validate.Invoke(libDlg, null)!;
            assert(!okReversed, "Explicit reversed passband (200..100) must still fail validation");
        });

        check("b50_system_settings_spec_table_order_labels_and_dimensionless_vswr", app =>
        {
            var dlg = new SystemSettingsDialog(app);
            var rowPout = (Grid?)dlg.FindName("RowPoutGrid");
            assert(rowPout == null || rowPout.Visibility == Visibility.Collapsed, "Output power Pout requirement row must be hidden in RX mode");
            var unitVswr = (TextBlock)dlg.FindName("UnitVswrText")!;
            assert(unitVswr.Text == "—", $"VSWR unit must be dimensionless '—', got '{unitVswr.Text}'");

            var specPanel = (Border)dlg.FindName("SpecTabPanel")!;
            var allTexts = findTextBlocks(specPanel).Select(t => t.Text).ToList();
            assert(allTexts.Contains("目标") && !allTexts.Contains("目标门限"), "Column header must be '目标' instead of '目标门限'");
            assert(!allTexts.Any(t => t.Contains("端口驻波比", StringComparison.Ordinal)), "Label must use '端口驻波 VSWR' without '比'");

            string[] expectedOrder =
            [
                "链路总增益",
                "级联噪声系数 NF",
                "输出压缩点 OP1dB",
                "系统三阶截点 IIP3",
                "端口驻波 VSWR",
                "最大杂散电平",
                "无杂散动态范围 SFDR",
                "整机直流功耗 DC"
            ];
            int prevIdx = -1;
            foreach (string lbl in expectedOrder)
            {
                int idx = allTexts.IndexOf(lbl);
                assert(idx > prevIdx, $"Expected spec row '{lbl}' after index {prevIdx}, found at {idx}");
                assert(!lbl.Contains('≥') && !lbl.Contains('≤'), $"Spec row '{lbl}' must not contain ≥/≤");
                prevIdx = idx;
            }

            // EvaluateSpecCompliance matches exact 8-item order & dimensionless VSWR
            app.Project.Config.TargetMinGainDb = 10;
            app.Project.Config.TargetMaxNfDb = 15;
            app.Project.Config.TargetMinOp1dbDbm = 5;
            app.Project.Config.TargetMinIip3Dbm = -20;
            app.Project.Config.TargetMaxVswr = 2.0;
            app.Project.Config.TargetMaxSpurDbc = -50;
            app.Project.Config.TargetMinSfdrDb = 40;
            app.Project.Config.TargetMaxDcPowerW = 20;
            var checks = CascadeEngine.EvaluateSpecCompliance(app.Project, app.GetCachedEval(), measuredMaxVswr: 1.58);
            string[] expectedCoreOrder = ["链路总增益", "级联噪声系数 NF", "输出压缩点 OP1dB", "系统 IIP3", "端口驻波 VSWR", "混频带内杂散", "无杂散动态范围 SFDR", "整机直流功耗 DC"];
            assert(checks.Select(c => c.Name).SequenceEqual(expectedCoreOrder),
                "EvaluateSpecCompliance order mismatch: " + string.Join(", ", checks.Select(c => c.Name)));
            var vswrChk = checks.First(c => c.Name == "端口驻波 VSWR");
            assert(!vswrChk.ActualText.Contains(":1", StringComparison.Ordinal) && !vswrChk.RequirementText.Contains(":1", StringComparison.Ordinal),
                $"VSWR compliance text must not contain ':1', got req='{vswrChk.RequirementText}', act='{vswrChk.ActualText}'");
        });

        check("b50_freqplan_single_row_aligned_toolbar_and_no_jump_on_drawer_drag", app =>
        {
            var fp = new FreqWorkbenchView(app);
            app.FreqRightTab = FreqWorkbenchRightTab.CascadedImages;
            fp.Refresh();
            fp.Measure(new Size(1100, 760));
            fp.Arrange(new Rect(0, 0, 1100, 760));
            fp.UpdateLayout();

            var topBar = (Border)fp.FindName("FreqWorkbenchTopBar")!;
            var leftCol = (ColumnDefinition)fp.FindName("SpurLeftCol")!;
            var rightCol = (ColumnDefinition)fp.FindName("SpurRightCol")!;
            var mixerScroll = (ScrollViewer)fp.FindName("MixerTableScroll")!;

            assert(Math.Abs(topBar.ActualHeight - 46.0) < 0.5,
                $"Unified top control bar must stay fixed 46px single-row (got {topBar.ActualHeight})");
            assert(fp.FindName("FreqFlowRibbonText") == null, "Redundant wrapping FreqFlowRibbonText must not exist in toolbar");

            // Simulate dragging lower splitter to max allowed width -> left pane must stay >= 380px and top bar must stay 46px!
            rightCol.Width = new GridLength(rightCol.MaxWidth, GridUnitType.Pixel);
            fp.Measure(new Size(1100, 760));
            fp.Arrange(new Rect(0, 0, 1100, 760));
            fp.UpdateLayout();
            assert(Math.Abs(topBar.ActualHeight - 46.0) < 0.5, $"Top toolbar must never wrap/grow on splitter drag, got {topBar.ActualHeight}");
            assert(leftCol.ActualWidth >= 380.0 - 0.5, $"Left analysis pane must stay >= 380px on max splitter drag, got {leftCol.ActualWidth}");
            assert(mixerScroll.ScrollableWidth < 1.0, $"Upper mixer table must not clip/scroll at 1100px width, got {mixerScroll.ScrollableWidth}");
        });

        check("b50_plots_out_of_band_filter_never_flagged_as_near_compression", app =>
        {
            // Shift Mixer 1 IF from 3600 MHz to 4352.2 MHz so S13 (BPF-3600M, 3350-3850 MHz) triggers out-of-band warning while 50 dB below OP1dB
            int mix1Idx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Mixer);
            assert(mix1Idx >= 0, "Expected Mixer 1 in default RX preset");
            double refIn = app.GetCachedEval().Stages[mix1Idx].FreqInMhz;
            app.SetMixerTargetIfMhz(mix1Idx, 4352.2, refIn);

            var eval = app.GetCachedEval();
            int bpfIdx = app.Project.Stages.FindIndex(s => s.PartNumber == "BPF-3600M");
            assert(bpfIdx >= 0, "Expected BPF-3600M in default RX preset");
            assert(eval.Stages[bpfIdx].Status == LevelStatus.NearCompression && (eval.Stages[bpfIdx].StatusReason?.Contains("通带") == true),
                "Expected BPF-3600M to carry frequency out-of-band warning");

            var plots = new PlotsView(app);
            app.ActiveChartMetric = ChartMetric.CascadeCurves;
            plots.Refresh();

            var chart = (RfChartCanvas)plots.FindName("ChartCanvas")!;
            var annField = typeof(RfChartCanvas).GetField("_pointAnnotations", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var anns = (List<ChartPointAnnotation>)annField.GetValue(chart)!;
            assert(!anns.Any(a => a.XIndex == bpfIdx && a.Icon == ChartAnnotationIcon.WarningTriangle),
                "Out-of-band BPF-3600M (50 dB below OP1dB) must NEVER be flagged with ▲ 临近压缩");

            var axisField = typeof(RfChartCanvas).GetField("_stageAxisItems", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var axisItems = (List<ChartStageAxisItem>)axisField.GetValue(chart)!;
            assert(axisItems[bpfIdx].Status == LevelStatus.Normal && !axisItems[bpfIdx].Compressed,
                "Out-of-band BPF-3600M stage icon on Pout/OP1dB compression view must not show compression warning status");
        });

        check("b51_scheme1_crisp_typography_and_cleartype_shadows", app =>
        {
            // 1. Segoe UI first + Display + ClearType + ClearTypeHint.Enabled on MainWindow & SystemSettingsDialog
            var mainWin = new MainWindow(app);
            var settingsDlg = new SystemSettingsDialog(app);
            foreach (Window w in new Window[] { mainWin, settingsDlg })
            {
                assert(w.FontFamily.Source.StartsWith("Segoe UI", StringComparison.OrdinalIgnoreCase),
                    $"{w.GetType().Name} must list Segoe UI first, got '{w.FontFamily.Source}'");
                assert(TextOptions.GetTextFormattingMode(w) == TextFormattingMode.Display,
                    $"{w.GetType().Name} must use Display formatting mode");
                assert(TextOptions.GetTextRenderingMode(w) == TextRenderingMode.ClearType,
                    $"{w.GetType().Name} must use ClearType rendering mode");
                assert(RenderOptions.GetClearTypeHint(w) == ClearTypeHint.Enabled,
                    $"{w.GetType().Name} must enable ClearTypeHint");
            }

            // 2. Daylight High-Contrast Text Palette (#000000 / #1E293B / #475569 — all >= 7.5:1 WCAG AAA) & crisp integer type ramp
            var pBrush = (SolidColorBrush)Application.Current.FindResource("TextPrimaryBrush");
            var sBrush = (SolidColorBrush)Application.Current.FindResource("TextSecondaryBrush");
            var mBrush = (SolidColorBrush)Application.Current.FindResource("TextMutedBrush");
            assert(pBrush.Color == Colors.Black, $"Daylight TextPrimaryColor should be #000000, got {pBrush.Color}");
            assert(sBrush.Color == Color.FromRgb(0x1E, 0x29, 0x3B), $"Daylight TextSecondaryColor should be #1E293B, got {sBrush.Color}");
            assert(mBrush.Color == Color.FromRgb(0x47, 0x55, 0x69), $"Daylight TextMutedColor should be #475569, got {mBrush.Color}");

            double lblSz = (double)Application.Current.FindResource("TypeLabelSize");
            double bodySz = (double)Application.Current.FindResource("TypeBodySize");
            double capSz = (double)Application.Current.FindResource("TypeCaptionSize");
            assert(lblSz == 13.0 && bodySz == 12.0 && capSz == 12.0,
                $"Type ramp tokens must be crisp integers 13/12/12, got {lblSz}/{bodySz}/{capSz}");

            // 3. ModernMessageDialog separates DropShadowEffect onto a sibling background border (never on the text subtree)
            var msgDlg = (ModernMessageDialog)Activator.CreateInstance(
                typeof(ModernMessageDialog),
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                ["正文测试", "标题", MessageBoxButton.OK, MessageBoxImage.Information, null, null, null, false],
                null)!;
            var outerGrid = msgDlg.Content as Grid;
            assert(outerGrid != null && outerGrid.Children.Count == 2,
                "ModernMessageDialog root Grid must separate shadow sibling border from content border");
            var shadowBd = (Border)outerGrid!.Children[0];
            var contentBd = (Border)outerGrid.Children[1];
            assert(shadowBd.Effect is System.Windows.Media.Effects.DropShadowEffect, "Shadow sibling border must hold DropShadowEffect");
            assert(contentBd.Effect == null && RenderOptions.GetClearTypeHint(contentBd) == ClearTypeHint.Enabled,
                "Content border hosting text must have Effect=null and ClearTypeHint=Enabled");
        });

        check("b51_spur_matrix_bidirectional_chart_linkage_and_locate", app =>
        {
            var view = new FreqWorkbenchView(app);
            app.SpurRightShowMatrix = true;
            app.SpurChartViewMode = SpurChartMode.Spectrum;
            view.Refresh();

            var matrix = (SpurMatrixControl)view.FindName("SpurMatrix")!;
            var linkText = (TextBlock)view.FindName("SpurMatrixLinkText")!;
            var locateBtn = (Button)view.FindName("LocateMatrixCellBtn")!;
            var chart = (RfChartCanvas)view.FindName("SpurChart")!;

            // 1. Click visible out-of-band cell (2, 1) -> 6400 MHz -> immediately highlights on left chart
            var onCellSel = typeof(FreqWorkbenchView).GetMethod("OnSpurMatrixCellSelected", BindingFlags.Instance | BindingFlags.NonPublic)!;
            onCellSel.Invoke(view, [2, 1]);
            assert(app.SelectedSpurFormula == "2·fRF - 1·fLO",
                $"Selecting matrix cell (2,1) must highlight '2·fRF - 1·fLO' on left chart, got '{app.SelectedSpurFormula}'");
            assert(linkText.Text.Contains("已在左图高亮"),
                $"Link banner should confirm left-chart highlight for (2,1), got '{linkText.Text}'");
            assert(locateBtn.Visibility == Visibility.Collapsed,
                "Locate button should stay collapsed when cell is already visible on left chart");

            // 2. Click out-of-viewport cell (2, 0) -> 20000 MHz -> banner explains why & reveals Locate button
            onCellSel.Invoke(view, [2, 0]);
            assert(linkText.Text.Contains("超出左图视口") && linkText.Text.Contains("20000"),
                $"Selecting out-of-viewport (2,0) must explain 20000 MHz exceeds viewport, got '{linkText.Text}'");
            assert(locateBtn.Visibility == Visibility.Visible,
                "Locate button must appear for out-of-viewport cell (2,0)");

            // 3. Click Locate button -> left spectrum viewport expands to include 20000 MHz and highlights 2·fRF
            var onLocate = typeof(FreqWorkbenchView).GetMethod("LocateMatrixCellBtn_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            onLocate.Invoke(view, new object?[] { locateBtn, new RoutedEventArgs() });
            assert(app.SpurSpectrumMaxMhz.HasValue && app.SpurSpectrumMaxMhz.Value > 20000.0,
                $"Locate button must expand left spectrum max > 20000 MHz, got {app.SpurSpectrumMaxMhz}");
            assert(app.SelectedSpurFormula == "2·fRF",
                $"After locating (2,0), left chart must highlight '2·fRF', got '{app.SelectedSpurFormula}'");
            assert(linkText.Text.Contains("已在左图高亮") && locateBtn.Visibility == Visibility.Collapsed,
                $"After locating (2,0), banner must confirm left highlight, got '{linkText.Text}'");

            // 4. Editing (2, 1) in matrix immediately updates left chart spur level & keeps it highlighted
            app.StateChanged += view.Refresh;
            try
            {
                matrix.EditAndCommitCell(2, 1, "-20");
                var resField = typeof(FreqWorkbenchView).GetField("_lastSpurResult", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var lastRes = (SpurAnalysisResult)resField.GetValue(view)!;
                var sp21 = lastRes.SpectrumSpurs.FirstOrDefault(s => s.M == 2 && Math.Abs(s.N) == 1);
                assert(sp21 != null && sp21.LevelDbc > -50.0,
                    $"Editing (2,1) to -20 dBc must raise left spectrum 2×1 spur above -50 dBc (got {sp21?.LevelDbc:F1})");
                assert(app.SelectedSpurFormula == sp21!.Formula,
                    $"After editing (2,1), left chart must highlight '{sp21.Formula}', got '{app.SelectedSpurFormula}'");
            }
            finally
            {
                app.StateChanged -= view.Refresh;
            }

            // 5. Reverse linkage: clicking spur (1, 0, "1·fRF") on left chart highlights (1, 0) in right matrix
            var onChartClick = typeof(FreqWorkbenchView).GetMethod("OnChartSpurClicked", BindingFlags.Instance | BindingFlags.NonPublic)!;
            onChartClick.Invoke(view, [1, 0, "1·fRF"]);
            var hiField = typeof(SpurMatrixControl).GetField("_highlightedCell", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var hiVal = ((int M, int N)?)hiField.GetValue(matrix);
            assert(hiVal == (1, 0) && app.SelectedSpurFormula == "1·fRF",
                $"Clicking '1·fRF' on left chart must highlight (1,0) in SpurMatrix, got {hiVal}");
        });

        check("b52_decluttered_engineer_ui_hides_redundant_copy", app =>
        {
            // 1. PlotsView collapses duplicate InsightBannerBorder on linear CascadeCurves & removed AxisSummaryText
            var plots = new PlotsView(app);
            app.ActiveChartMetric = ChartMetric.CascadeCurves;
            plots.Refresh();
            var insightBd = (Border)plots.FindName("InsightBannerBorder")!;
            assert(insightBd.Visibility == Visibility.Collapsed,
                "Linear CascadeCurves must collapse redundant InsightBannerBorder");
            assert(plots.FindName("AxisSummaryText") == null, "Redundant PlotsView AxisSummaryText must be removed");

            // 2. SParamView removed redundant SParamAxisSummaryText
            var sp = new SParamView(app);
            assert(sp.FindName("SParamAxisSummaryText") == null, "Redundant SParamView SParamAxisSummaryText must be removed");

            // 3. FreqWorkbenchView collapses idle SpurMatrixLinkBar until a cell is selected
            var spur = new FreqWorkbenchView(app);
            app.SpurRightShowMatrix = true;
            spur.Refresh();
            var linkBar = (Border)spur.FindName("SpurMatrixLinkBar")!;
            assert(linkBar.Visibility == Visibility.Collapsed,
                "FreqWorkbenchView SpurMatrixLinkBar must stay collapsed when no matrix cell is selected");

            // 4. CascadedImagePage removed textbook KpiVerdictSub & DetailAdviceText
            var imgPage = new CascadedImagePage();
            assert(imgPage.FindName("KpiVerdictSub") == null && imgPage.FindName("DetailAdviceText") == null,
                "CascadedImagePage must remove redundant KpiVerdictSub and DetailAdviceText");

            // 5. PhaseNoiseView removed duplicate chart title above PnChart
            var pn = new PhaseNoiseView(app);
            assert(!findTextBlocks(pn).Any(t => t.Text == "SSB 单边带相位噪声谱密度 L(f)"),
                "PhaseNoiseView must not duplicate PnChart title above the chart");
        });

        check("b53_passive_stage_nf_consistent_across_editor_card_inspector_and_grid", app =>
        {
            int bpfIdx = app.Project.Stages.FindIndex(s => s.PartNumber == "BPF-3600M");
            assert(bpfIdx >= 0, "Default RX preset must include BPF-3600M (IL = 2.4 dB)");
            string expected25 = CascadeEngine.ComputePassiveEffectiveNfDb(2.4, CascadeEngine.DefaultAmbientTempK)
                .ToString("F2", CultureInfo.InvariantCulture);
            assert(expected25 == "2.45", $"Expected 2.4 dB passive loss at 25°C to yield 2.45 dB NF, got {expected25}");

            app.Preferences.CascadeCardDetailed = true;
            app.SelectStage(bpfIdx);
            var view = new CascadeView(app);
            view.Refresh();

            // 1. StageEditorDialog shows temperature-adjusted passive NF (2.45) + explicit temperature label
            var dlg = new StageEditorDialog(app, bpfIdx);
            var nfLbl = (TextBlock)dlg.FindName("NfLbl")!;
            var nfBox = (TextBox)dlg.FindName("NfBox")!;
            var gainBox = (TextBox)dlg.FindName("GainBox")!;
            assert(nfLbl.Text.Contains("25°C"), $"Passive NF label must show 25°C, got '{nfLbl.Text}'");
            assert(nfBox.Text == expected25, $"StageEditorDialog passive NF must equal {expected25}, got '{nfBox.Text}'");

            // Live edit IL -> NF recalculates at physical temperature
            gainBox.Text = "3.0";
            string expected30 = CascadeEngine.ComputePassiveEffectiveNfDb(3.0, CascadeEngine.DefaultAmbientTempK)
                .ToString("F2", CultureInfo.InvariantCulture);
            assert(nfBox.Text == expected30, $"Live edit IL=3.0 dB at 25°C must update NfBox to {expected30}, got '{nfBox.Text}'");

            // 2. CascadeView stage card shows 2.45 dB (not rounded 2.5 dB)
            var handlesField = typeof(CascadeView).GetField("_cardHandles", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var handles = (System.Collections.IList)handlesField.GetValue(view)!;
            var cardHandle = handles[bpfIdx]!;
            var cardNfText = (TextBlock)cardHandle.GetType().GetProperty("NfValText")!.GetValue(cardHandle)!;
            assert(cardNfText.Text == $"{expected25} dB",
                $"CascadeView detailed card must show '{expected25} dB', got '{cardNfText.Text}'");

            // 3. CascadeView DataGrid row shows 2.45
            var rowsField = typeof(CascadeView).GetField("_gridRows", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var rows = (System.Collections.IList)rowsField.GetValue(view)!;
            var rowNf = (string)rows[bpfIdx]!.GetType().GetProperty("Nf")!.GetValue(rows[bpfIdx])!;
            assert(rowNf == expected25, $"CascadeView DataGrid row must show '{expected25}', got '{rowNf}'");

            // 4. CascadeView right Inspector shows 2.45 for passive NF row
            var sumCol3 = (Panel)view.FindName("SummaryCol3")!;
            string? inspectorNfVal = null;
            foreach (var child in sumCol3.Children.OfType<Border>())
            {
                if (child.Child is DockPanel dp)
                {
                    var tbs = dp.Children.OfType<TextBlock>().ToList();
                    if (tbs.Any(t => t.Text == "噪声系数 NF (dB)"))
                        inspectorNfVal = tbs.FirstOrDefault(t => t.Text != "噪声系数 NF (dB)")?.Text;
                }
            }
            assert(inspectorNfVal == expected25,
                $"CascadeView Inspector passive NF must show '{expected25}', got '{inspectorNfVal}'");

            // 5. CustomDiagramEngine node ParamText also shows NF 2.45
            var diagDoc = CustomDiagramEngine.ImportFromChain(app.Project, app.GetCachedEval());
            var bpfNode = diagDoc.Nodes.FirstOrDefault(n => n.StageId == app.Project.Stages[bpfIdx].Id);
            assert(bpfNode != null && bpfNode.ParamText.Contains($"NF {expected25}"),
                $"CustomDiagramEngine passive node ParamText must include 'NF {expected25}', got '{bpfNode?.ParamText}'");

            // 6. Switching physical temperature to IEEE T0 (290 K = 16.85°C) aligns all surfaces to 2.40
            app.Project.Config.TemperatureK = CascadeEngine.T0Kelvin;
            if (app.Project.States.Count > 0) app.Project.States[0].TemperatureK = null;
            app.MarkChanged();
            app.Notify();
            view.Refresh();
            var dlgT0 = new StageEditorDialog(app, bpfIdx);
            var nfLblT0 = (TextBlock)dlgT0.FindName("NfLbl")!;
            var nfBoxT0 = (TextBox)dlgT0.FindName("NfBox")!;
            assert(nfLblT0.Text.Contains("290K"), $"At T0=290K label must mention 290K, got '{nfLblT0.Text}'");
            assert(nfBoxT0.Text == "2.40", $"At T0=290K StageEditorDialog passive NF must be 2.40, got '{nfBoxT0.Text}'");
            var handlesT0 = (System.Collections.IList)handlesField.GetValue(view)!;
            var cardNfT0 = (TextBlock)handlesT0[bpfIdx]!.GetType().GetProperty("NfValText")!.GetValue(handlesT0[bpfIdx])!;
            assert(cardNfT0.Text == "2.40 dB", $"At T0=290K CascadeView card must show '2.40 dB', got '{cardNfT0.Text}'");
            var rowsT0 = (System.Collections.IList)rowsField.GetValue(view)!;
            var rowNfT0 = (string)rowsT0[bpfIdx]!.GetType().GetProperty("Nf")!.GetValue(rowsT0[bpfIdx])!;
            assert(rowNfT0 == "2.40", $"At T0=290K DataGrid row must show '2.40', got '{rowNfT0}'");

            // 7. State-level temperature override (85°C = 358.15K) also stays 100% consistent across Editor/Card/Grid
            if (app.Project.States.Count > 0) app.Project.States[0].TemperatureK = 358.15;
            app.MarkChanged();
            app.Notify();
            view.Refresh();
            string expected85 = CascadeEngine.ComputePassiveEffectiveNfDb(2.4, 358.15)
                .ToString("F2", CultureInfo.InvariantCulture);
            var dlg85 = new StageEditorDialog(app, bpfIdx);
            var nfLbl85 = (TextBlock)dlg85.FindName("NfLbl")!;
            var nfBox85 = (TextBox)dlg85.FindName("NfBox")!;
            assert(nfLbl85.Text.Contains("85°C"), $"At 85°C label must mention 85°C, got '{nfLbl85.Text}'");
            assert(nfBox85.Text == expected85, $"At 85°C StageEditorDialog passive NF must be {expected85}, got '{nfBox85.Text}'");
            var cardNf85 = (TextBlock)handlesT0[bpfIdx]!.GetType().GetProperty("NfValText")!.GetValue(handlesT0[bpfIdx])!;
            assert(cardNf85.Text == $"{expected85} dB", $"At 85°C CascadeView card must show '{expected85} dB', got '{cardNf85.Text}'");
        });

        check("b54_cascade_freqplan_spur_and_shell_ui_fixes", app =>
        {
            // 1. CascadeEngine.FormatFreq keeps 10.00 GHz AND preserves finer MHz digits (10125 -> 10.125 GHz)
            assert(CascadeEngine.FormatFreq(10000.0) == "10.00 GHz", "10000 MHz must stay '10.00 GHz'");
            assert(CascadeEngine.FormatFreq(10125.0) == "10.125 GHz", $"10125 MHz must preserve MHz precision, got '{CascadeEngine.FormatFreq(10125.0)}'");

            // 2. CascadeView TX mode IP3 spec fallback + PAE kept on bypassed powered stage + compact KPI 'P1裕量' + non-clipping ColCumIip3
            app.LoadPreset(1);
            app.Project.Config.TargetMinIip3Dbm = -5.0;
            app.MarkChanged();
            var cascade = new CascadeView(app);
            cascade.Refresh();
            var colCumIip3 = (DataGridColumn)cascade.FindName("ColCumIip3")!;
            assert(Equals(colCumIip3.Header, "∑OIP3"), $"TX ColCumIip3 header must be '∑OIP3', got '{colCumIip3.Header}'");
            var ribbon = (UniformGrid)cascade.FindName("TopKpiRibbon")!;
            string ribbonTexts = string.Join(" | ", findTextBlocks(ribbon).Select(t => t.Text));
            assert(ribbonTexts.Contains("∑OIP3") && !ribbonTexts.Contains("IIP3 门限") && !ribbonTexts.Contains("-5.00"),
                $"TX OIP3 KPI card must show TX OIP3 card without leaking RX IIP3 spec, got: {ribbonTexts}");

            // Bypass a powered stage and confirm TX PAE remains visible in SummaryCol2
            int poweredIdx = app.Project.Stages.FindIndex(s => s.DcVoltageV > 0 && s.DcCurrentMa > 0);
            assert(poweredIdx >= 0, "TX preset must have at least one DC-powered stage");
            app.ToggleBypassAt(poweredIdx);
            cascade.Refresh();
            var sumCol2 = (Panel)cascade.FindName("SummaryCol2")!;
            string col2Texts = string.Join(" | ", findTextBlocks(sumCol2).Select(t => t.Text));
            assert(col2Texts.Contains("PAE"), $"TX SummaryCol2 must keep PAE even when a powered stage is bypassed: {col2Texts}");

            // Compact KPI ribbon must display 'P1裕量', never truncated '最小'
            typeof(CascadeView).GetField("_compactKpiRibbon", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cascade, true);
            typeof(CascadeView).GetField("_lastRibbonRev", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cascade, 0UL);
            cascade.Refresh();
            var compactLabels = findTextBlocks(ribbon).Select(t => t.Text).ToList();
            assert(compactLabels.Contains("P1裕量") && !compactLabels.Contains("最小"),
                $"Compact KPI ribbon must label 5th card 'P1裕量' (never '最小'), got: {string.Join(", ", compactLabels)}");

            // 3. UpConverter local-only image drawer matches FreqPlanView LSB image (2800 MHz for TX S3: 400 + 3200 -> 3600)
            app.LoadPreset(1);
            var txEval = app.GetCachedEval();
            var txMixers = new List<ActiveMixerNode>();
            for (int i = 0; i < app.Project.Stages.Count; i++)
            {
                if (app.Project.Stages[i].Mixer is { } mx && !txEval.Stages[i].Bypassed)
                {
                    double fIn = txEval.Stages[i].FreqInMhz;
                    double fLo = txEval.Stages[i].EffectiveLoFreqMhz ?? mx.LoFreqMhz;
                    txMixers.Add(new ActiveMixerNode
                    {
                        StageIndex = i, StageNumber = i + 1, StageName = app.Project.Stages[i].Name,
                        Mode = mx.Mode, FreqInMhz = fIn, LoFreqMhz = fLo, FreqOutMhz = txEval.Stages[i].FreqOutMhz,
                        LocalImageMhz = FreqPlanEngine.ComputeLocalImageMhz(fIn, fLo, mx.Mode)
                    });
                }
            }
            var txLocalPlan = FreqPlanEngine.Analyze(txMixers, txEval.Summary.EffectiveFreqMhz, txEval.Summary.EffectiveBandwidthMhz, includeCascaded: false);
            assert(txLocalPlan.Responses.Any(r => Math.Abs(r.InputFreqMhz - 2800.0) < 0.1),
                $"TX local image analysis must include output LSB 2800 MHz, got: {string.Join(", ", txLocalPlan.Responses.Select(r => $"{r.ShortTag}={r.InputFreqMhz}"))}");

            // 4. Shared band-worst preselector image rejection agrees between FreqPlanView and SpurEngine (LO=11020 MHz -> 0 dB)
            app.LoadPreset(0);
            int m1Idx = app.Project.Stages.FindIndex(s => s.Mixer != null);
            app.SetMixerLoMhz(m1Idx, 11020.0);
            var rxEval = app.GetCachedEval();
            var spurCfg = SpurAnalysisConfig.FromChainMixer(app.Project, rxEval, m1Idx)!;
            var sharedRej = SpurAnalysisConfig.EvaluateMixerImageBandRejection(app.Project, rxEval, m1Idx, rxEval.Summary.EffectiveBandwidthMhz);
            assert(Math.Abs(spurCfg.RfFilterRejectionDb - sharedRej.TotalRejectionDb) < 1e-6 && sharedRej.TotalRejectionDb < 0.1,
                $"Shared band-worst rejection must match SpurEngine (expected 0 dB, got spur={spurCfg.RfFilterRejectionDb:F1}, shared={sharedRej.TotalRejectionDb:F1})");

            // 5. SpurMatrixControl highlights clicked cell immediately & SpurLines mode refreshes active visibility
            var spurView = new FreqWorkbenchView(app);
            app.SpurRightShowMatrix = true;
            app.SpurChartViewMode = SpurChartMode.SpurLines;
            spurView.Refresh();
            var matrix = (SpurMatrixControl)spurView.FindName("SpurMatrix")!;
            matrix.SetHighlightedCell((2, 1));
            var hiField = typeof(SpurMatrixControl).GetField("_highlightedCell", BindingFlags.Instance | BindingFlags.NonPublic)!;
            assert(((int M, int N)?)hiField.GetValue(matrix) == (2, 1),
                "SpurMatrixControl.SetHighlightedCell must immediately highlight (2,1)");
        });

        check("b55_plots_sparam_mc_and_chart_canvas_ui_fixes", app =>
        {
            // 1. PlotsView PinRange_Changed preserves dirty Start when Stop is cleared then typed
            var plots = new PlotsView(app);
            app.ActiveChartMetric = ChartMetric.PinSweep;
            plots.Refresh();
            var pinStart = (TextBox)plots.FindName("PinStartBox")!;
            var pinStop = (TextBox)plots.FindName("PinStopBox")!;
            pinStart.Text = "10";
            pinStop.Text = "";
            pinStop.Text = "3";
            assert(pinStart.Text == "10", $"PinStartBox must not revert to -80 while editing Stop, got '{pinStart.Text}'");
            pinStop.Text = "30";
            assert(Math.Abs(app.PinSweepStartDbm - 10.0) < 1e-6 && Math.Abs(app.PinSweepStopDbm - 30.0) < 1e-6,
                $"PinSweep range should commit 10..30 dBm, got {app.PinSweepStartDbm}..{app.PinSweepStopDbm}");

            // 2. SParamView resyncs sweep window when bypassing Mixer 1 shifts Segment 1 to Mixer 2's new 6000 MHz output band
            app.LoadPreset(0);
            var spView = new SParamView(app);
            app.SyncSParamSegmentDefaults(1); // IF1 3.6 GHz (2700..4500 MHz)
            spView.Refresh();
            double oldStop = app.SweepStopMhz;
            int m1Idx = app.Project.Stages.FindIndex(s => s.Mixer != null);
            app.ToggleBypassAt(m1Idx);
            spView.Refresh();
            assert(app.SweepStartMhz <= 6000.0 && app.SweepStopMhz >= 6000.0 && Math.Abs(app.SweepStopMhz - oldStop) > 500.0,
                $"Bypassing Mixer 1 must resync Segment 1 sweep window around 6000 MHz, got {app.SweepStartMhz}..{app.SweepStopMhz}");

            // 3. SParamView step-accurate GHz sweep labels avoid duplicate adjacent frequencies
            app.LoadPreset(0);
            app.SParamFreqUnit = FreqDisplayUnit.Ghz;
            app.SweepStartMhz = 8000.0;
            app.SweepStopMhz = 12000.0;
            spView.Refresh();
            var spChart = (RfChartCanvas)spView.FindName("SParamChart")!;
            var xLabelsField = typeof(RfChartCanvas).GetField("_xLabels", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var spLabels = (List<string>)xLabelsField.GetValue(spChart)!;
            assert(spLabels.Count > 10 && spLabels[0] != spLabels[1],
                $"Adjacent GHz sweep labels must not duplicate: '{spLabels.ElementAtOrDefault(0)}' vs '{spLabels.ElementAtOrDefault(1)}'");

            // 4. RfChartCanvas.FormatTick emits distinct scientific ticks for tight linear ranges
            var fmtTick = typeof(RfChartCanvas).GetMethod("FormatTick", BindingFlags.Static | BindingFlags.NonPublic)!;
            string t1 = (string)fmtTick.Invoke(null, [1.00e-3, 1e-5])!;
            string t2 = (string)fmtTick.Invoke(null, [1.01e-3, 1e-5])!;
            assert(t1 != t2, $"FormatTick must distinguish 1.00e-3 and 1.01e-3, got '{t1}' vs '{t2}'");

            // 5. MonteCarlo CDF Y-axis clamps cleanly to [0, 100] and Histogram keeps bars wide when TargetLine is far
            app.LoadPreset(0);
            app.McConfig.Iterations = 400;
            app.RunMonteCarloNow();
            var mcView = new MonteCarloView(app);
            mcView.Refresh();
            var histChart = (RfChartCanvas)mcView.FindName("HistChart")!;
            histChart.Measure(new Size(640, 320));
            histChart.Arrange(new Rect(0, 0, 640, 320));
            var rtbHist = new System.Windows.Media.Imaging.RenderTargetBitmap(640, 320, 96, 96, PixelFormats.Pbgra32);
            rtbHist.Render(histChart);
            var xMinF = (double)typeof(RfChartCanvas).GetField("_frameDataXMin", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(histChart)!;
            var xMaxF = (double)typeof(RfChartCanvas).GetField("_frameDataXMax", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(histChart)!;
            assert(xMinF > 20.0 && xMaxF < 35.0,
                $"Default Gain histogram must not stretch down to Target=15 dB, got [{xMinF:F2}, {xMaxF:F2}]");

            // Switch to CDF tab -> Y-axis must stay [0, 100] (no -25% or 125%)
            typeof(MonteCarloView).GetField("_mcViewTab", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mcView, 1);
            mcView.Refresh();
            histChart.Measure(new Size(641, 320));
            histChart.Arrange(new Rect(0, 0, 641, 320));
            var rtbCdf = new System.Windows.Media.Imaging.RenderTargetBitmap(641, 320, 96, 96, PixelFormats.Pbgra32);
            rtbCdf.Render(histChart);
            var yMinF = (double)typeof(RfChartCanvas).GetField("_frameDataYMin", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(histChart)!;
            var yMaxF = (double)typeof(RfChartCanvas).GetField("_frameDataYMax", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(histChart)!;
            assert(Math.Abs(yMinF - 0.0) < 1e-6 && Math.Abs(yMaxF - 100.0) < 1e-6, $"CDF Y-axis must be [0, 100], got [{yMinF}, {yMaxF}]");

            // 6. Empty-state ExportCsv refuses to write a blank file
            var emptyChart = new RfChartCanvas();
            emptyChart.SetEmptyState("无数据", "测试空状态");
            bool threwEmpty = false;
            try { emptyChart.ExportCsv(System.IO.Path.Combine(AppContext.BaseDirectory, "should_not_exist_b55.csv")); }
            catch (InvalidOperationException) { threwEmpty = true; }
            assert(threwEmpty, "ExportCsv on Mode.None empty state must throw instead of writing blank file");
        });

        check("b56_dialogs_diagram_and_library_ui_fixes", app =>
        {
            // 1. SpurTableEditorDialog is resizable/scrollable, flags Clamped refs, and preserves Invalid ref on cell commit
            var tbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            var spurDlg = new SpurTableEditorDialog("S12 一级混频", tbl, 7);
            assert(spurDlg.ResizeMode == ResizeMode.CanResizeWithGrip && spurDlg.MinHeight <= 400.0,
                $"SpurTableEditorDialog must be resizable with MinHeight <= 400, got {spurDlg.ResizeMode} / {spurDlg.MinHeight}");
            var refRfBox = (TextBox)spurDlg.FindName("RefRfBox")!;
            var okBtn = (Button)spurDlg.FindName("OkBtn")!;
            var noticeBd = (Border)spurDlg.FindName("RefNoticeBorder")!;
            var spurMatrix = (SpurMatrixControl)spurDlg.FindName("SpurMatrix")!;
            refRfBox.Text = "50"; // out of [-60, 20] range
            assert(Equals(refRfBox.Tag, "Clamped") && noticeBd.Visibility == Visibility.Visible && okBtn.IsEnabled,
                "Out-of-range RefRfBox must show Clamped tag + visible notice while allowing OK");
            refRfBox.Text = "abc";
            assert(Equals(refRfBox.Tag, "Invalid") && !okBtn.IsEnabled && noticeBd.Visibility == Visibility.Visible,
                "Invalid RefRfBox must disable OK and show validation notice");
            spurMatrix.EditAndCommitCell(2, 1, "-55");
            assert(refRfBox.Text == "abc" && !okBtn.IsEnabled,
                $"Committing a matrix cell must not silently wipe invalid RefRfBox text, got '{refRfBox.Text}' (Ok={okBtn.IsEnabled})");

            // 2. DiagramView CustomEditor live-updates LinkedStageSyncBadge, accepts RfPort 48px height, and raises Note height on symbol change
            app.LoadPreset(0);
            app.DiagramMode = DiagramViewMode.CustomEditor;
            var diagView = new DiagramView(app);
            diagView.Refresh();
            var doc = app.EnsureCustomDiagram();
            var canvas = (CustomDiagramCanvas)diagView.FindName("CustomCanvas")!;
            var selIds = (HashSet<string>)typeof(CustomDiagramCanvas).GetField("_selectedNodeIds", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas)!;
            var linkedNode = doc.Nodes.First(n => !string.IsNullOrEmpty(n.StageId) && !n.StageId.StartsWith("__", StringComparison.Ordinal));
            selIds.Clear(); selIds.Add(linkedNode.Id);
            diagView.Refresh();
            var badge = (TextBlock)diagView.FindName("LinkedStageSyncBadge")!;
            var titleBox = (TextBox)diagView.FindName("NodeTitleBox")!;
            assert(badge.Text.Contains("已同步"), $"Linked node must start synced, got '{badge.Text}'");
            titleBox.Text = linkedNode.Title + " (改)";
            assert(badge.Text == "待刷新", $"Editing linked node title must immediately update LinkedStageSyncBadge to '待刷新', got '{badge.Text}'");

            assert(DiagramSymbolCatalog.Get(DiagramSymbolKind.RfPort).DefaultHeight >= DiagramView.MinNodeHeightForSymbol(DiagramSymbolKind.RfPort),
                "RfPort catalog DefaultHeight must satisfy Inspector MinNodeHeightForSymbol");
            var noteNode = new DiagramNode { Id = "b56_note", Symbol = DiagramSymbolKind.Note, Title = "标注", X = 40, Y = 40, Width = 100, Height = 40 };
            doc.Nodes.Add(noteNode);
            selIds.Clear(); selIds.Add(noteNode.Id);
            diagView.Refresh();
            var symCombo = (ComboBox)diagView.FindName("NodeSymbolCombo")!;
            int lnaIdx = DiagramSymbolCatalog.All.ToList().FindIndex(s => s.Kind == DiagramSymbolKind.Lna);
            symCombo.SelectedIndex = lnaIdx;
            assert(noteNode.Height >= 64.0, $"Switching Note (40px) to LNA must auto-raise height >= 64px, got {noteNode.Height}");

            // 3. StageEditorDialog BSF shoulder ordering check rejects inverted passband shoulder
            app.LoadPreset(0);
            int bpfIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Filter);
            var stDlg = new StageEditorDialog(app, bpfIdx);
            var bsfBtn = (Button)stDlg.FindName("FtBsfBtn")!;
            bsfBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((TextBox)stDlg.FindName("FilterStartBox")!).Text = "2400";
            ((TextBox)stDlg.FindName("FilterStopBox")!).Text = "2500";
            var bsfLowBox = (TextBox)stDlg.FindName("FilterBsfPassLowBox")!;
            bsfLowBox.Text = "2500"; // inverted: >= stopband start 2400
            assert(Equals(bsfLowBox.Tag, "Invalid") && !((Button)stDlg.FindName("SaveBtn")!).IsEnabled,
                "Inverted BSF lower passband shoulder (>= stopband start) must flag Invalid and block Save");
        });

        check("b57_cascade_bypass_label_and_spur_matrix_pastel_styling", app =>
        {
            // 1. Bypass toggle uses concise 2-char '旁路' / '恢复' so Inspector quick-action row never wraps/jumps
            app.LoadPreset(0);
            var cascade = new CascadeView(app);
            cascade.Refresh();
            var sumCol3 = (Panel)cascade.FindName("SummaryCol3")!;
            var actRow0 = sumCol3.Children.OfType<WrapPanel>().Last();
            var btns0 = actRow0.Children.OfType<Button>().ToList();
            assert(btns0.Count == 3 && Equals(btns0[0].Content, "旁路"),
                $"Unbypassed Inspector button must be '旁路', got '{btns0.FirstOrDefault()?.Content}'");
            app.ToggleBypassAt(app.SelectedStageIndex);
            cascade.Refresh();
            var actRow1 = sumCol3.Children.OfType<WrapPanel>().Last();
            var btns1 = actRow1.Children.OfType<Button>().ToList();
            assert(btns1.Count == 3 && Equals(btns1[0].Content, "恢复"),
                $"Bypassed Inspector button must use concise '恢复' (not '恢复直通'), got '{btns1.FirstOrDefault()?.Content}'");
            actRow1.Measure(new Size(193, double.PositiveInfinity));
            actRow1.Arrange(new Rect(0, 0, 193, actRow1.DesiredSize.Height));
            assert(actRow1.DesiredSize.Height <= 34.0,
                $"Inspector action row with '恢复' must stay single-line (<=34px) at 193px width, got {actRow1.DesiredSize.Height:F1}px");

            // 2. SpurMatrixControl: gentle pastel color coding in baseline mode, no stray blue box on 1×1 or custom-edited cells
            ThemeManager.Apply(AppThemeMode.Light, persist: false);
            var spurView = new FreqWorkbenchView(app);
            app.SpurRightShowMatrix = true;
            spurView.Refresh();
            var matrix = (SpurMatrixControl)spurView.FindName("SpurMatrix")!;
            var borders = (Border[,])typeof(SpurMatrixControl).GetField("_cellBorders", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(matrix)!;
            var marks = (System.Windows.Shapes.Polygon[,])typeof(SpurMatrixControl).GetField("_cellCustomMarks", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(matrix)!;

            // 1×1 main signal must NOT wear a blue AccentBrush selection border
            var accentColor = ((SolidColorBrush)Application.Current.Resources["AccentBrush"]).Color;
            var dangerSoftColor = ((SolidColorBrush)Application.Current.Resources["DangerSoftBrush"]).Color;
            var successSoftColor = ((SolidColorBrush)Application.Current.Resources["SuccessSoftBrush"]).Color;
            var mainBorderColor = ((SolidColorBrush)borders[1, 1].BorderBrush).Color;
            assert(mainBorderColor != accentColor,
                $"1×1 main signal cell must not wear blue selection border ({mainBorderColor})");

            // Quiet Heatmap baseline: pastel DangerSoft on failing spurs (0×1 = -4 dBc) and calm transparent on passing spurs (7×7)
            var bg01 = ((SolidColorBrush)borders[0, 1].Background).Color;
            var bg77 = ((SolidColorBrush)borders[7, 7].Background).Color;
            assert(bg01 == dangerSoftColor && bg77.A == 0,
                $"Quiet heatmap baseline must tint failing spurs and leave passing spurs neutral (got 0×1={bg01}, 7×7={bg77})");

            // Editing (2,0) to a new custom value then selecting (5,1): (2,0) shows top-left corner triangle WITHOUT blue border; ONLY (5,1) has blue focus border
            app.StateChanged += spurView.Refresh;
            try
            {
                matrix.EditAndCommitCell(2, 0, "-45");
            }
            finally
            {
                app.StateChanged -= spurView.Refresh;
            }
            matrix.SetHighlightedCell((5, 1));
            assert(marks[2, 0].Visibility == Visibility.Visible && marks[5, 1].Visibility == Visibility.Collapsed,
                "Custom-edited (2,0) must show discreet corner triangle marker");
            assert(((SolidColorBrush)borders[2, 0].BorderBrush).Color != accentColor,
                "Custom-edited (2,0) must NOT retain a fake blue selection border when (5,1) is focused");
            assert(((SolidColorBrush)borders[5, 1].BorderBrush).Color == accentColor && borders[5, 1].BorderThickness.Left >= 1.5,
                "Only the active highlighted cell (5,1) should wear the crisp blue focus border");

            // 3. FreqWorkbenchView mixer subtitle keeps ONLY clean part number (no clipped conversion-loss/LO suffix)
            app.LoadPreset(0);
            var fpView = new FreqWorkbenchView(app);
            fpView.Refresh();
            var rowsField = typeof(FreqWorkbenchView).GetField("_rowHandles", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var fpRows = (System.Collections.IList)rowsField.GetValue(fpView)!;
            assert(fpRows.Count >= 2, "Preset 0 must render at least 2 mixer rows");
            var subTb0 = (TextBlock)fpRows[0]!.GetType().GetProperty("SubText")!.GetValue(fpRows[0])!;
            assert(subTb0.Text == "MM1-0220HSM" && !subTb0.Text.Contains("变频损耗"),
                $"FreqWorkbenchView mixer subtitle must show only clean part number, got '{subTb0.Text}'");
        });
    }

    private sealed class HeadlessPresentationSource(Visual root) : PresentationSource
    {
        public override Visual RootVisual { get => root; set { } }
        public override bool IsDisposed => false;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
    }
}
