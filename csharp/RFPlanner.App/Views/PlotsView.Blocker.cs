using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class PlotsView
{
    private static readonly Color[] BlockerPaletteLight =
    [
        Color.FromRgb(0x02, 0x84, 0xC7),
        Color.FromRgb(0x7C, 0x3A, 0xED),
        Color.FromRgb(0x0D, 0x94, 0x88),
        Color.FromRgb(0xDB, 0x27, 0x77)
    ];

    private static readonly Color[] BlockerPaletteDark =
    [
        Color.FromRgb(0x38, 0xBD, 0xF8),
        Color.FromRgb(0xC0, 0x84, 0xFC),
        Color.FromRgb(0x2D, 0xD4, 0xBF),
        Color.FromRgb(0xF4, 0x72, 0xB6)
    ];

    private static Color[] BlockerPalette => Helpers.ThemeManager.IsDark ? BlockerPaletteDark : BlockerPaletteLight;

    private bool _blockerUiSyncing;

    private void ModeBlocker_Click(object s, RoutedEventArgs e)
    {
        if (_app.ActiveChartMetric != ChartMetric.BlockerDesense)
        {
            _app.ActiveChartMetric = ChartMetric.BlockerDesense;
            Refresh();
        }
    }

    private void BlockerAdd_Click(object sender, RoutedEventArgs e)
    {
        _app.EnsureBlockersInitialized();
        if (_app.Blockers.Count >= 4) return;
        var eval = _app.GetCachedEval();
        double f0 = Math.Max(eval.Summary.EffectiveFreqMhz, 10.0);
        double bw = Math.Max(eval.Summary.EffectiveBandwidthMhz, 1.0);
        int idx = _app.Blockers.Count + 1;
        double delta = Math.Max(bw * 1.2, f0 >= 1000.0 ? 250.0 : Math.Max(f0 * 0.1, 10.0)) * idx;
        _app.Blockers.Add(new BlockerSource
        {
            Id = $"blk-{Guid.NewGuid().ToString("N")[..6]}",
            Name = Pick($"干扰源 B{idx}", $"Blocker B{idx}"),
            FreqMhz = Math.Round(f0 + delta, 3),
            PowerDbm = -10.0,
            Enabled = true
        });
        _app.BlockersCustomized = true;
        _app.MarkAnalysisSettingsChanged();
        Refresh();
    }

    private void BlockerReset_Click(object sender, RoutedEventArgs e)
    {
        _app.ResetBlockersToDefault();
        Refresh();
    }

    private void BlockerPresetTwoTone_Click(object sender, RoutedEventArgs e)
    {
        var eval = _app.GetCachedEval();
        double f0 = Math.Max(eval.Summary.EffectiveFreqMhz, 10.0);
        double bw = Math.Max(eval.Summary.EffectiveBandwidthMhz, 1.0);
        double delta = Math.Max(bw * 1.15, f0 >= 1000.0 ? 200.0 : Math.Max(f0 * 0.08, 10.0));
        _app.Blockers.Clear();
        _app.Blockers.Add(new BlockerSource { Id = "blk-1", Name = Pick("双音 B1", "Tone B1"), FreqMhz = Math.Round(f0 + delta, 3), PowerDbm = -15.0, Enabled = true });
        _app.Blockers.Add(new BlockerSource { Id = "blk-2", Name = Pick("双音 B2", "Tone B2"), FreqMhz = Math.Round(f0 + 2.0 * delta, 3), PowerDbm = -10.0, Enabled = true });
        _app.BlockersCustomized = true;
        _app.MarkAnalysisSettingsChanged();
        Refresh();
    }

    private void BlockerPresetOob_Click(object sender, RoutedEventArgs e)
    {
        var eval = _app.GetCachedEval();
        double f0 = Math.Max(eval.Summary.EffectiveFreqMhz, 10.0);
        double bw = Math.Max(eval.Summary.EffectiveBandwidthMhz, 1.0);
        double offset = Math.Max(bw * 3.0, f0 >= 1000.0 ? 1500.0 : Math.Max(f0 * 0.25, 25.0));
        _app.Blockers.Clear();
        _app.Blockers.Add(new BlockerSource { Id = "blk-oob", Name = Pick("带外强阻塞", "OOB Blocker"), FreqMhz = Math.Round(f0 + offset, 3), PowerDbm = 0.0, Enabled = true });
        _app.BlockersCustomized = true;
        _app.MarkAnalysisSettingsChanged();
        Refresh();
    }

    private void RenderBlockerAnalysis(
        EvaluationResult eval,
        List<string> stageLabels,
        bool showVals,
        Color redSpec,
        Color warnAmber,
        Func<HashSet<int>?, HashSet<int>?, List<ChartStageAxisItem>> buildStageAxisItems)
    {
        var res = _app.AnalyzeBlockers(eval);
        BlockerAddBtn.IsEnabled = _app.Blockers.Count < 4;

        // 1. Update 5-column KPI strip with blocker/desense metrics
        PlotKpiGainLbl.Text = Pick("总灵敏度恶化", "Total Desense");
        PlotKpiGain.Text = $"+{res.TotalDesenseDb:F2} dB";
        PlotKpiGain.SetResourceReference(TextBlock.ForegroundProperty,
            res.Severity == BlockerSeverity.Critical ? "DangerTextBrush"
            : res.Severity == BlockerSeverity.Warning ? "WarningTextBrush"
            : "TextPrimaryBrush");
        PlotKpiGainSub.Text = Pick($"有效灵敏度 {res.EffectiveSensitivityDbm:F1} dBm", $"Eff Sens {res.EffectiveSensitivityDbm:F1} dBm");
        PlotKpiGainSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        PlotKpiNfLbl.Text = Pick("最严峻 B1dB 裕量", "Min B1dB Margin");
        PlotKpiNf.Text = res.WorstMarginToB1Db.HasValue ? $"{res.WorstMarginToB1Db.Value:+0.0;-0.0;0.0} dB" : "—";
        PlotKpiNf.SetResourceReference(TextBlock.ForegroundProperty,
            res.WorstMarginToB1Db is double mb && mb <= 0.0 ? "DangerTextBrush"
            : res.WorstMarginToB1Db is double mb2 && mb2 <= 6.0 ? "WarningTextBrush"
            : "TextPrimaryBrush");
        PlotKpiNfSub.Text = res.WorstStageIdx > 0 ? $"S{res.WorstStageIdx} {res.WorstStageName}" : Pick("全级线性无阻塞", "All stages linear");
        PlotKpiNfSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        PlotKpiBackoffLbl.Text = Pick("压敏 NF 恶化", "Blocking ΔNF");
        PlotKpiBackoff.Text = $"+{res.BlockingDesenseDb:F2} dB";
        PlotKpiBackoffSub.Text = $"NF {res.NominalNfDb:F2} → {res.BlockedNfDb:F2} dB";
        PlotKpiBackoffSub.SetResourceReference(TextBlock.ForegroundProperty, res.BlockingDesenseDb >= 1.0 ? "DangerTextBrush" : "TextMutedBrush");

        PlotKpiIp1Lbl.Text = Pick("带内互调 IM3", "In-Band IM3");
        if (res.TotalInBandIm3InDbm.HasValue)
        {
            PlotKpiIp1.Text = $"{res.TotalInBandIm3InDbm.Value:F1} dBm";
            var topIm = res.Im3Products.FirstOrDefault();
            PlotKpiOp1Sub.Text = topIm != null
                ? Pick($"ΔSens +{res.Im3DesenseDb:F2} dB · S{topIm.DominantStageIdx}", $"ΔSens +{res.Im3DesenseDb:F2} dB · S{topIm.DominantStageIdx}")
                : $"+{res.Im3DesenseDb:F2} dB";
            PlotKpiOp1Sub.SetResourceReference(TextBlock.ForegroundProperty, res.Im3DesenseDb >= 1.0 ? "DangerTextBrush" : "WarningTextBrush");
        }
        else
        {
            PlotKpiIp1.Text = Pick("无落带内", "None In-Band");
            PlotKpiOp1Sub.Text = Pick("当前频点组合无带内 IM3", "No 2f1−f2 in passband");
            PlotKpiOp1Sub.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
        }

        PlotKpiIp3Lbl.Text = Pick("倒易混频恶化", "Recip. Mixing");
        PlotKpiIp3.Text = $"+{res.ReciprocalDesenseDb:F2} dB";
        var topRm = res.ReciprocalItems.FirstOrDefault();
        PlotKpiIp3Sub.Text = topRm != null
            ? $"S{topRm.MixerStageIdx} @ {CascadeEngine.FormatFreq(topRm.OffsetMhz)} ({topRm.LoPhaseNoiseDbcHz:F0} dBc/Hz)"
            : Pick("无有效混频倒易项", "No active mixer offset");
        PlotKpiIp3Sub.SetResourceReference(TextBlock.ForegroundProperty, res.ReciprocalDesenseDb >= 1.0 ? "DangerTextBrush" : "TextMutedBrush");

        // 2. Plot per-stage blocker residual levels vs stage B1dB & OP1dB limits
        var series = new List<ChartSeries>();
        var annotations = new List<ChartPointAnnotation>();
        var compressedStages = new HashSet<int>();
        var nearStages = new HashSet<int>();

        for (int i = 0; i < res.StageSummaries.Count; i++)
        {
            var ss = res.StageSummaries[i];
            if (ss.IsCompressing) compressedStages.Add(i);
            else if (ss.IsNearBlocking) nearStages.Add(i);
        }

        for (int ti = 0; ti < res.Traces.Count; ti++)
        {
            var tr = res.Traces[ti];
            var col = BlockerPalette[ti % BlockerPalette.Length];
            series.Add(new ChartSeries
            {
                Name = $"{tr.Source.Name} ({CascadeEngine.FormatFreq(tr.Source.FreqMhz)})",
                Unit = "dBm",
                Color = col,
                LineStyle = ChartLineStyle.Solid,
                Marker = ti == 0 ? ChartMarkerShape.Circle : ChartMarkerShape.Square,
                ShowValues = showVals && res.Traces.Count <= 2,
                StrokeWidth = 2.0,
                Values = tr.Stages.Select(p => (double?)p.PoutDbm).ToList()
            });
        }

        if (res.Traces.Count >= 2 && res.StageSummaries.Count > 0)
        {
            series.Add(new ChartSeries
            {
                Name = Pick("合成阻塞电平", "Composite Blocker"),
                Unit = "dBm",
                Color = Color.FromRgb(0x0F, 0x17, 0x2A),
                LineStyle = ChartLineStyle.DashDot,
                Marker = ChartMarkerShape.Diamond,
                ShowValues = showVals,
                StrokeWidth = 1.8,
                Values = res.StageSummaries.Select(ss => (double?)ss.CompositeBlockerPoutDbm).ToList()
            });
        }

        if (res.StageSummaries.Any(ss => ss.B1dbDbm.HasValue))
        {
            string nullOp1Tip = eval.Summary.HasIncompleteOp1dbData
                ? Pick("无源线性级 / 或该有源级未填写 OP1dB", "Linear passive or active stage missing OP1dB")
                : Pick("无源线性级", "Linear passive");
            series.Add(new ChartSeries
            {
                Name = Pick("阻塞压敏点 B1dB (OP1dB−3)", "Blocking B1dB (OP1dB−3)"),
                Unit = "dBm",
                Color = warnAmber,
                LineStyle = ChartLineStyle.Dash,
                Marker = ChartMarkerShape.TriangleDown,
                ShowValues = false,
                StrokeWidth = 1.8,
                NullTooltipText = nullOp1Tip,
                Values = res.StageSummaries.Select(ss => ss.B1dbDbm).ToList()
            });
            series.Add(new ChartSeries
            {
                Name = Pick("输出 1dB 压缩点 OP1dB", "Stage OP1dB"),
                Unit = "dBm",
                Color = redSpec,
                LineStyle = ChartLineStyle.Dot,
                Marker = ChartMarkerShape.None,
                ShowValues = false,
                StrokeWidth = 1.6,
                NullTooltipText = nullOp1Tip,
                Values = res.StageSummaries.Select(ss => ss.Op1dbDbm).ToList()
            });
        }

        for (int i = 0; i < res.StageSummaries.Count; i++)
        {
            var ss = res.StageSummaries[i];
            if (ss.IsCompressing)
            {
                annotations.Add(new ChartPointAnnotation
                {
                    XIndex = i,
                    YValue = ss.CompositeBlockerPoutDbm,
                    Color = redSpec,
                    Icon = ChartAnnotationIcon.CompressionDiamond,
                    ShadeColumn = true,
                    TooltipDetail = Pick(
                        $"◆ 阻塞压敏：合成阻塞 {ss.CompositeBlockerPoutDbm:F1} dBm · 小信号增益压缩 -{ss.SmallSignalGainDropDb:F2} dB",
                        $"◆ Blocking Compression: Composite {ss.CompositeBlockerPoutDbm:F1} dBm · Small-signal drop -{ss.SmallSignalGainDropDb:F2} dB")
                });
            }
            else if (ss.IsNearBlocking)
            {
                annotations.Add(new ChartPointAnnotation
                {
                    XIndex = i,
                    YValue = ss.CompositeBlockerPoutDbm,
                    Color = warnAmber,
                    Icon = ChartAnnotationIcon.WarningTriangle,
                    ShadeColumn = true,
                    TooltipDetail = Pick(
                        $"▲ 临近 B1dB 阻塞点：裕量 {ss.MarginToB1Db:F1} dB",
                        $"▲ Near B1dB Blocking: Margin {ss.MarginToB1Db:F1} dB")
                });
            }
        }

        if (series.Count == 0 || stageLabels.Count == 0)
        {
            ChartCanvas.SetEmptyState(
                Pick("未启用干扰源", "No Active Blockers"),
                Pick("在右侧启用或添加至少一个干扰源以评估前端压敏、互调与倒易混频。", "Enable or add at least one blocker on the right to evaluate desense, IM3, and reciprocal mixing."));
        }
        else
        {
            ChartCanvas.SetLineChart(
                Pick("带外强干扰逐级电平与 B1dB 阻塞裕量", "Per-Stage Blocker Level vs B1dB Blocking Ceiling"),
                "dBm",
                stageLabels,
                series,
                pointAnnotations: annotations,
                showPointValues: showVals,
                stageAxisItems: buildStageAxisItems(compressedStages, nearStages));
        }

        InsightText.Text = Pick(
            $"主恶化机制：{res.DominantMechanism}   |   标称灵敏度 {res.NominalSensitivityDbm:F1} → 阻塞后 {res.EffectiveSensitivityDbm:F1} dBm (总恶化 +{res.TotalDesenseDb:F2} dB)",
            $"Dominant: {res.DominantMechanism}   |   Sensitivity {res.NominalSensitivityDbm:F1} → {res.EffectiveSensitivityDbm:F1} dBm (+{res.TotalDesenseDb:F2} dB desense)");
        InsightBannerBorder.Visibility = Visibility.Visible;

        // 3. Populate right rail blocker editors & diagnostic breakdown
        PopulateBlockerRail(res);
    }

    private void PopulateBlockerRail(BlockerAnalysisResult res)
    {
        // Avoid tearing down TextBoxes while the user is actively typing inside BlockerEditorsPanel
        bool editorFocused = BlockerEditorsPanel.IsKeyboardFocusWithin;
        if (!editorFocused)
        {
            _blockerUiSyncing = true;
            BlockerEditorsPanel.Children.Clear();
            for (int i = 0; i < _app.Blockers.Count; i++)
            {
                int idx = i;
                var blk = _app.Blockers[i];
                bool isLastBlk = i == _app.Blockers.Count - 1;
                var card = new Border
                {
                    BorderThickness = isLastBlk ? new Thickness(0) : new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(0, 6, 0, 8),
                    Margin = new Thickness(0, 0, 0, 2),
                    Background = Brushes.Transparent
                };
                if (!isLastBlk) card.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");

                var stack = new StackPanel();
                var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                if (_app.Blockers.Count > 1)
                {
                    var delBtn = new Button
                    {
                        Content = "×",
                        Width = 20,
                        Height = 20,
                        Padding = new Thickness(0),
                        FontSize = 12,
                        Style = (Style)FindResource("MicroIconButton")
                    };
                    delBtn.SetResourceReference(Button.ForegroundProperty, "TextMutedBrush");
                    delBtn.Click += (_, _) =>
                    {
                        if (idx < _app.Blockers.Count)
                        {
                            _app.Blockers.RemoveAt(idx);
                            _app.BlockersCustomized = true;
                            _app.MarkAnalysisSettingsChanged();
                            Refresh();
                        }
                    };
                    DockPanel.SetDock(delBtn, Dock.Right);
                    hdr.Children.Add(delBtn);
                }

                var chk = new CheckBox { IsChecked = blk.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
                chk.Click += (_, _) =>
                {
                    blk.Enabled = chk.IsChecked == true;
                    _app.BlockersCustomized = true;
                    _app.MarkAnalysisSettingsChanged();
                    Refresh();
                };
                DockPanel.SetDock(chk, Dock.Left);
                hdr.Children.Add(chk);

                var nameBox = new TextBox
                {
                    Text = blk.Name,
                    Style = (Style)FindResource("CompactField"),
                    FontSize = 12
                };
                nameBox.LostKeyboardFocus += (_, _) =>
                {
                    if (_blockerUiSyncing) return;
                    string next = nameBox.Text.Trim();
                    if (!string.IsNullOrEmpty(next) && next != blk.Name)
                    {
                        blk.Name = next;
                        _app.BlockersCustomized = true;
                        _app.MarkAnalysisSettingsChanged();
                        Refresh();
                    }
                };
                hdr.Children.Add(nameBox);
                stack.Children.Add(hdr);

                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

                var fStack = new StackPanel();
                var fLbl = new TextBlock { Text = Pick("频点 (MHz)", "Freq (MHz)"), FontSize = 12 };
                fLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                var fBox = new TextBox { Text = blk.FreqMhz.ToString("0.###", CultureInfo.InvariantCulture), Style = (Style)FindResource("CompactField") };
                fBox.LostKeyboardFocus += (_, _) =>
                {
                    if (_blockerUiSyncing) return;
                    if (double.TryParse(fBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double fv) && double.IsFinite(fv) && fv > 0.0)
                    {
                        fBox.Tag = null;
                        if (Math.Abs(fv - blk.FreqMhz) > 1e-6)
                        {
                            blk.FreqMhz = fv;
                            _app.BlockersCustomized = true;
                            _app.MarkAnalysisSettingsChanged();
                            Refresh();
                        }
                    }
                    else fBox.Tag = "Invalid";
                };
                fStack.Children.Add(fLbl);
                fStack.Children.Add(fBox);
                Grid.SetColumn(fStack, 0);
                row.Children.Add(fStack);

                var pStack = new StackPanel();
                var pLbl = new TextBlock { Text = Pick("功率 (dBm)", "Power (dBm)"), FontSize = 12 };
                pLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                var pBox = new TextBox { Text = blk.PowerDbm.ToString("0.##", CultureInfo.InvariantCulture), Style = (Style)FindResource("CompactField") };
                pBox.LostKeyboardFocus += (_, _) =>
                {
                    if (_blockerUiSyncing) return;
                    if (double.TryParse(pBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double pv) && double.IsFinite(pv))
                    {
                        pBox.Tag = null;
                        pv = Math.Clamp(pv, -140.0, 60.0);
                        if (Math.Abs(pv - blk.PowerDbm) > 1e-6)
                        {
                            blk.PowerDbm = pv;
                            _app.BlockersCustomized = true;
                            _app.MarkAnalysisSettingsChanged();
                            Refresh();
                        }
                    }
                    else pBox.Tag = "Invalid";
                };
                pStack.Children.Add(pLbl);
                pStack.Children.Add(pBox);
                Grid.SetColumn(pStack, 2);
                row.Children.Add(pStack);
                stack.Children.Add(row);

                var trMatch = res.Traces.FirstOrDefault(t => t.Source.Id == blk.Id);
                if (trMatch != null)
                {
                    string meta = Pick(
                        $"预选抑制 {trMatch.TotalPreselectorRejDb:F1} dB · 峰值 {trMatch.PeakOutputDbm:+0.0;-0.0;0.0} dBm",
                        $"Pre-Rej {trMatch.TotalPreselectorRejDb:F1} dB · Peak {trMatch.PeakOutputDbm:+0.0;-0.0;0.0} dBm");
                    if (trMatch.HitsImageSomewhere) meta += Pick(" · ⚠ 命中镜像", " · ⚠ Image Hit");
                    var metaTb = new TextBlock { Text = meta, FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
                    Typography.SetNumeralAlignment(metaTb, FontNumeralAlignment.Tabular);
                    metaTb.SetResourceReference(TextBlock.ForegroundProperty, trMatch.HitsImageSomewhere ? "WarningTextBrush" : "TextSecondaryBrush");
                    stack.Children.Add(metaTb);
                }

                card.Child = stack;
                BlockerEditorsPanel.Children.Add(card);
            }
            _blockerUiSyncing = false;
        }

        // Diagnostic breakdown: IM3 & Reciprocal Mixing
        BlockerDiagPanel.Children.Clear();
        void AddDiagRow(string title, string detail, string valueBrushKey)
        {
            var b = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 5, 0, 5) };
            b.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
            var sp = new StackPanel();
            var t1 = new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            t1.SetResourceReference(TextBlock.ForegroundProperty, valueBrushKey);
            var t2 = new TextBlock { Text = detail, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) };
            Typography.SetNumeralAlignment(t2, FontNumeralAlignment.Tabular);
            t2.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            sp.Children.Add(t1);
            sp.Children.Add(t2);
            b.Child = sp;
            BlockerDiagPanel.Children.Add(b);
        }

        if (res.HasDirectInBandBlocker)
        {
            string inRef = res.TotalDirectInBandInDbm.HasValue ? $"{res.TotalDirectInBandInDbm.Value:F1} dBm" : "—";
            AddDiagRow(
                Pick("⚠ 带内直接 / 镜像穿透干扰", "⚠ Direct In-Band / Image Interference"),
                Pick($"等效输入干扰 {inRef} · 灵敏度恶化 +{res.DirectInBandDesenseDb:F2} dB（已落入最终通带）",
                     $"Input-ref {inRef} · Desense +{res.DirectInBandDesenseDb:F2} dB (lands in final passband)"),
                res.DirectInBandDesenseDb >= 1.0 ? "DangerTextBrush" : "WarningTextBrush");
        }

        if (res.Im3Products.Count > 0)
        {
            foreach (var im in res.Im3Products.Take(3))
            {
                AddDiagRow(
                    $"IM3: {im.Formula}",
                    Pick($"等效输入 {im.InputReferredIm3Dbm:F1} dBm · C/IM3 {im.CarrierToIm3Db:F1} dB · 主导 S{im.DominantStageIdx} {im.DominantStageName}",
                         $"Input-ref {im.InputReferredIm3Dbm:F1} dBm · C/IM3 {im.CarrierToIm3Db:F1} dB · Dom S{im.DominantStageIdx} {im.DominantStageName}"),
                    im.InputReferredIm3Dbm > res.NominalMdsDbm - 6.0 ? "DangerTextBrush" : "WarningTextBrush");
            }
        }
        else
        {
            AddDiagRow(Pick("双音三阶互调 (2f1−f2)", "Two-Tone IM3 (2f1−f2)"),
                Pick("当前干扰频点无互调产物落入通带", "No 2f1−f2 product falls inside passband"),
                "SuccessTextBrush");
        }

        if (res.ReciprocalItems.Count > 0)
        {
            foreach (var rm in res.ReciprocalItems.Take(3))
            {
                AddDiagRow(
                    Pick($"倒易混频: {rm.BlockerName} → S{rm.MixerStageIdx}", $"Recip Mix: {rm.BlockerName} → S{rm.MixerStageIdx}"),
                    Pick($"偏置 {CascadeEngine.FormatFreq(rm.OffsetMhz)} · L(Δf) {rm.LoPhaseNoiseDbcHz:F0} dBc/Hz · 预选 {rm.UpstreamRejectionDb:F1} dB · ΔSens +{rm.DesenseDb:F2} dB",
                         $"Δf {CascadeEngine.FormatFreq(rm.OffsetMhz)} · L(Δf) {rm.LoPhaseNoiseDbcHz:F0} dBc/Hz · Rej {rm.UpstreamRejectionDb:F1} dB · +{rm.DesenseDb:F2} dB"),
                    rm.DesenseDb >= 1.0 ? "DangerTextBrush" : rm.DesenseDb >= 0.2 ? "WarningTextBrush" : "TextPrimaryBrush");
            }
        }
    }
}
