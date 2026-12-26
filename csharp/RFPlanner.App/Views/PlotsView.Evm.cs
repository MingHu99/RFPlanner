using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class PlotsView
{
    private static readonly ModulationPreset[] EvmPresetsOrder =
    [
        ModulationPreset.QpskSc,
        ModulationPreset.Qam16Sc,
        ModulationPreset.Qam64Ofdm,
        ModulationPreset.Qam256Ofdm,
        ModulationPreset.Qam1024Ofdm,
        ModulationPreset.Qam4096Ofdm,
        ModulationPreset.Custom
    ];

    private bool _evmUiSyncing;
    private UiLanguage _evmPresetLang = UiLanguage.ZhHans;
    private bool _evmPresetInit;

    private void ModeEvm_Click(object s, RoutedEventArgs e)
    {
        if (_app.ActiveChartMetric != ChartMetric.ModulationEvm)
        {
            _app.ActiveChartMetric = ChartMetric.ModulationEvm;
            Refresh();
        }
    }

    private void EvmSubBathtub_Click(object s, RoutedEventArgs e) { _app.EvmSubViewMode = 0; Refresh(); }
    private void EvmSubStage_Click(object s, RoutedEventArgs e) { _app.EvmSubViewMode = 1; Refresh(); }
    private void EvmSubBreakdown_Click(object s, RoutedEventArgs e) { _app.EvmSubViewMode = 2; Refresh(); }
    private void EvmSubConstellation_Click(object s, RoutedEventArgs e) { _app.EvmSubViewMode = 3; Refresh(); }

    private void EvmIdealToggle_Click(object s, RoutedEventArgs e)
    {
        _app.EvmShowIdealPoints = !_app.EvmShowIdealPoints;
        Refresh();
    }

    private void EvmUnitToggle_Click(object s, RoutedEventArgs e)
    {
        _app.EvmUseDbUnit = !_app.EvmUseDbUnit;
        Refresh();
    }

    private void EvmReset_Click(object s, RoutedEventArgs e)
    {
        _app.EvmConfig = ModulationEvmConfig.FromPreset(
            ModulationPreset.Qam256Ofdm,
            _app.Project.Config.Direction == ChainDirection.Transmit);
        _app.MarkAnalysisSettingsChanged();
        Refresh();
    }

    private void EvmPreset_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_evmUiSyncing || EvmPresetCombo.SelectedIndex < 0 || EvmPresetCombo.SelectedIndex >= EvmPresetsOrder.Length) return;
        var chosen = EvmPresetsOrder[EvmPresetCombo.SelectedIndex];
        if (chosen == ModulationPreset.Custom)
            _app.EvmConfig.Preset = ModulationPreset.Custom;
        else
            _app.EvmConfig.ApplyPreset(chosen);
        _app.MarkAnalysisSettingsChanged();
        Refresh();
    }

    private void EvmOptionCheck_Click(object s, RoutedEventArgs e)
    {
        if (_evmUiSyncing) return;
        _app.EvmConfig.EqualizerEnabled = EvmEqCheck.IsChecked == true;
        _app.EvmConfig.IncludeBlockerDesense = EvmBlockerCheck.IsChecked == true;
        _app.MarkAnalysisSettingsChanged();
        Refresh();
    }

    private void EvmParam_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitEvmParams();
            e.Handled = true;
        }
    }

    private void EvmParam_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_evmUiSyncing) CommitEvmParams();
    }

    private void CommitEvmParams()
    {
        var inv = CultureInfo.InvariantCulture;
        var cfg = _app.EvmConfig;
        bool changed = false;

        static bool TryRead(TextBox tb, double min, double max, out double val)
        {
            if (double.TryParse((tb.Text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val)
                && double.IsFinite(val) && val >= min && val <= max)
            {
                tb.Tag = null;
                return true;
            }
            tb.Tag = "Invalid";
            val = 0.0;
            return false;
        }

        if (TryRead(EvmPaprBox, 0.0, 18.0, out double papr) && Math.Abs(papr - cfg.PaprDb) > 1e-6)
        {
            cfg.PaprDb = papr;
            cfg.Preset = ModulationPreset.Custom;
            changed = true;
        }
        if (TryRead(EvmTargetBox, 0.05, 50.0, out double tgt) && Math.Abs(tgt - cfg.TargetEvmPct) > 1e-6)
        {
            cfg.TargetEvmPct = tgt;
            cfg.Preset = ModulationPreset.Custom;
            changed = true;
        }
        if (TryRead(EvmSourceBox, 0.0, 30.0, out double src) && Math.Abs(src - cfg.SourceEvmPct) > 1e-6)
        {
            cfg.SourceEvmPct = src;
            changed = true;
        }
        if (TryRead(EvmAmPmBox, 0.0, 15.0, out double ampm) && Math.Abs(ampm - cfg.AmPmDegPerDb) > 1e-6)
        {
            cfg.AmPmDegPerDb = ampm;
            changed = true;
        }
        if (TryRead(EvmPnLowBox, 0.01, 10000.0, out double pnLo) && Math.Abs(pnLo - cfg.PnLowOffsetKhz) > 1e-6)
        {
            cfg.PnLowOffsetKhz = pnLo;
            cfg.Preset = ModulationPreset.Custom;
            changed = true;
        }

        if (changed)
        {
            _app.MarkAnalysisSettingsChanged();
            Refresh();
        }
        else
        {
            _evmUiSyncing = true;
            EvmPaprBox.Text = cfg.PaprDb.ToString("0.##", inv); EvmPaprBox.Tag = null;
            EvmTargetBox.Text = cfg.TargetEvmPct.ToString("0.##", inv); EvmTargetBox.Tag = null;
            EvmSourceBox.Text = cfg.SourceEvmPct.ToString("0.##", inv); EvmSourceBox.Tag = null;
            EvmAmPmBox.Text = cfg.AmPmDegPerDb.ToString("0.##", inv); EvmAmPmBox.Tag = null;
            EvmPnLowBox.Text = cfg.PnLowOffsetKhz.ToString("0.###", inv); EvmPnLowBox.Tag = null;
            _evmUiSyncing = false;
        }
    }

    private void SyncEvmRightRailControls(LinkEvmResult res)
    {
        _evmUiSyncing = true;
        var inv = CultureInfo.InvariantCulture;
        if (!_evmPresetInit || _evmPresetLang != AppLanguage.Current)
        {
            _evmPresetInit = true;
            _evmPresetLang = AppLanguage.Current;
            EvmPresetCombo.Items.Clear();
            foreach (var p in EvmPresetsOrder)
                EvmPresetCombo.Items.Add(EvmEngine.PresetDisplayName(p));
        }

        int pIdx = Array.IndexOf(EvmPresetsOrder, res.Config.Preset);
        if (pIdx < 0) pIdx = EvmPresetsOrder.Length - 1;
        if (EvmPresetCombo.SelectedIndex != pIdx) EvmPresetCombo.SelectedIndex = pIdx;

        if (!EvmPaprBox.IsKeyboardFocused) { EvmPaprBox.Text = res.Config.PaprDb.ToString("0.##", inv); EvmPaprBox.Tag = null; }
        if (!EvmTargetBox.IsKeyboardFocused) { EvmTargetBox.Text = res.Config.TargetEvmPct.ToString("0.##", inv); EvmTargetBox.Tag = null; }
        if (!EvmSourceBox.IsKeyboardFocused) { EvmSourceBox.Text = res.Config.SourceEvmPct.ToString("0.##", inv); EvmSourceBox.Tag = null; }
        if (!EvmAmPmBox.IsKeyboardFocused) { EvmAmPmBox.Text = res.Config.AmPmDegPerDb.ToString("0.##", inv); EvmAmPmBox.Tag = null; }
        if (!EvmPnLowBox.IsKeyboardFocused) { EvmPnLowBox.Text = res.Config.PnLowOffsetKhz.ToString("0.###", inv); EvmPnLowBox.Tag = null; }
        EvmEqCheck.IsChecked = res.Config.EqualizerEnabled;
        EvmBlockerCheck.IsChecked = res.Config.IncludeBlockerDesense;
        _evmUiSyncing = false;

        // Compact aligned 6-row error breakdown list
        EvmBreakdownList.Children.Clear();
        bool useDb = _app.EvmUseDbUnit;
        foreach (var item in res.Breakdown.OrderByDescending(b => b.PowerSharePct))
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2), ToolTip = item.Detail };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "EvmVal" });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "EvmPct" });

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new Ellipse
            {
                Width = 7, Height = 7,
                Fill = new SolidColorBrush(EvmSourceColor(item.Key)),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            var nameTb = new TextBlock
            {
                Text = ShortEvmSourceLabel(item.Key),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            nameTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            left.Children.Add(nameTb);
            Grid.SetColumn(left, 0);
            row.Children.Add(left);

            var valTb = new TextBlock
            {
                Text = useDb ? $"{item.EvmDb:F1} dB" : $"{item.EvmPct:F2}%",
                FontSize = 11.5,
                FontWeight = item.PowerSharePct >= 35.0 ? FontWeights.Bold : FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            Typography.SetNumeralAlignment(valTb, FontNumeralAlignment.Tabular);
            valTb.SetResourceReference(TextBlock.ForegroundProperty, item.PowerSharePct >= 50.0 ? "AccentTextBrush" : "TextPrimaryBrush");
            Grid.SetColumn(valTb, 1);
            row.Children.Add(valTb);

            var shareTb = new TextBlock
            {
                Text = $"{item.PowerSharePct:F0}%",
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                MinWidth = 30
            };
            Typography.SetNumeralAlignment(shareTb, FontNumeralAlignment.Tabular);
            shareTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Grid.SetColumn(shareTb, 2);
            row.Children.Add(shareTb);

            EvmBreakdownList.Children.Add(row);
        }
    }

    private static string ShortEvmSourceLabel(string key) => key switch
    {
        "thermal" => Pick("热噪声 (NF)", "Thermal (NF)"),
        "nonlinear" => Pick("非线性 (IM3/削波)", "Nonlinear (IM3/Clip)"),
        "phasenoise" => Pick("本振相噪", "LO Phase Noise"),
        "spur" => Pick("带内杂散", "In-Band Spurs"),
        "ripple" => Pick("带内幅相纹波", "Ripple & GD"),
        _ => Pick("输入源本底", "Source Floor")
    };

    private static Color EvmSourceColor(string key) => key switch
    {
        "thermal" => Color.FromRgb(0x02, 0x84, 0xC7),
        "nonlinear" => Color.FromRgb(0xD9, 0x77, 0x06),
        "phasenoise" => Color.FromRgb(0x7C, 0x3A, 0xED),
        "spur" => Color.FromRgb(0xDC, 0x26, 0x26),
        "ripple" => Color.FromRgb(0x0D, 0x94, 0x88),
        _ => Color.FromRgb(0x64, 0x74, 0x8B)
    };

    private void RenderModulationEvm(
        EvaluationResult eval,
        List<string> stageLabels,
        bool showVals,
        Color redSpec,
        Color greenSpec,
        Color warnAmber,
        Func<HashSet<int>?, HashSet<int>?, List<ChartStageAxisItem>> buildStageAxisItems)
    {
        var activeStyle = (Style)FindResource("SegmentedBtnActive");
        var normStyle = (Style)FindResource("SegmentedBtn");
        EvmSubBathtubBtn.Style = _app.EvmSubViewMode == 0 ? activeStyle : normStyle;
        EvmSubStageBtn.Style = _app.EvmSubViewMode == 1 ? activeStyle : normStyle;
        EvmSubBreakdownBtn.Style = _app.EvmSubViewMode == 2 ? activeStyle : normStyle;
        EvmSubConstellationBtn.Style = _app.EvmSubViewMode == 3 ? activeStyle : normStyle;
        EvmUnitToggleBtn.Content = _app.EvmUseDbUnit ? "dB" : "%";
        EvmIdealToggleBtn.Visibility = _app.EvmSubViewMode == 3 ? Visibility.Visible : Visibility.Collapsed;
        EvmIdealToggleBtn.Style = (Style)FindResource(_app.EvmShowIdealPoints ? "CompactActivePillButton" : "CompactPillButton");

        var res = _app.AnalyzeModulationEvm(eval);
        var bathtub = _app.SweepModulationEvmBathtub(eval);
        SyncEvmRightRailControls(res);

        bool useDb = _app.EvmUseDbUnit;
        string unit = useDb ? "dB" : "%";
        double FmtY(double pct) => useDb ? EvmEngine.PctToDb(pct) : Math.Min(pct, 50.0);

        // 1. Populate top 5-column KPI strip cleanly for Modulation EVM
        PlotKpiGainLbl.Text = Pick("链路总 EVM", "Total Link EVM");
        PlotKpiGain.Text = useDb ? $"{res.TotalEvmDb:F2} dB" : $"{res.TotalEvmPct:F2} %";
        PlotKpiGain.SetResourceReference(TextBlock.ForegroundProperty, res.Passed ? "SuccessTextBrush" : "DangerTextBrush");
        PlotKpiGainSub.Text = res.Passed
            ? Pick($"{(useDb ? $"{res.TotalEvmPct:F2}%" : $"{res.TotalEvmDb:F1} dB")} · 通过 (+{res.MarginDb:F1} dB)",
                   $"{(useDb ? $"{res.TotalEvmPct:F2}%" : $"{res.TotalEvmDb:F1} dB")} · Pass (+{res.MarginDb:F1} dB)")
            : Pick($"{(useDb ? $"{res.TotalEvmPct:F2}%" : $"{res.TotalEvmDb:F1} dB")} · 超标 ({res.MarginDb:F1} dB)",
                   $"{(useDb ? $"{res.TotalEvmPct:F2}%" : $"{res.TotalEvmDb:F1} dB")} · Fail ({res.MarginDb:F1} dB)");
        PlotKpiGainSub.SetResourceReference(TextBlock.ForegroundProperty, res.Passed ? "SuccessTextBrush" : "DangerTextBrush");

        PlotKpiNfLbl.Text = Pick("链路净恶化 ΔEVM", "Link Added ΔEVM");
        PlotKpiNf.Text = useDb ? $"{res.LinkAddedEvmDb:F2} dB" : $"{res.LinkAddedEvmPct:F2} %";
        PlotKpiNf.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        PlotKpiNfSub.Text = Pick($"源本底 {res.SourceEvmPct:F2}% · PAPR {res.Config.PaprDb:0.#} dB",
                                 $"Source {res.SourceEvmPct:F2}% · PAPR {res.Config.PaprDb:0.#} dB");
        PlotKpiNfSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        PlotKpiBackoffLbl.Text = Pick("最高可支持阶数", "Max Modulation");
        PlotKpiBackoff.Text = res.HighestModulation;
        PlotKpiBackoff.SetResourceReference(TextBlock.ForegroundProperty, res.Passed ? "AccentTextBrush" : "WarningTextBrush");
        PlotKpiBackoffSub.Text = Pick($"门限 ≤ {res.TargetEvmPct:0.##}% ({res.TargetEvmDb:F1} dB)",
                                      $"Limit ≤ {res.TargetEvmPct:0.##}% ({res.TargetEvmDb:F1} dB)");
        PlotKpiBackoffSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        PlotKpiIp1Lbl.Text = Pick("主导恶化源", "Dominant Source");
        PlotKpiIp1.Text = ShortEvmSourceLabel(res.DominantSourceKey);
        PlotKpiIp1.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        double domShare = res.Breakdown.FirstOrDefault(b => b.Key == res.DominantSourceKey)?.PowerSharePct ?? 0.0;
        PlotKpiOp1Sub.Text = res.DominantStageNumber > 0
            ? Pick($"占比 {domShare:F0}% · 主导级 S{res.DominantStageNumber}", $"Share {domShare:F0}% · Top S{res.DominantStageNumber}")
            : Pick($"占比 {domShare:F0}%", $"Share {domShare:F0}%");
        PlotKpiOp1Sub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        PlotKpiIp3Lbl.Text = Pick("达标动态窗口", "Pass Pin Window");
        if (bathtub.PassMinPinDbm.HasValue && bathtub.PassMaxPinDbm.HasValue)
        {
            PlotKpiIp3.Text = $"{bathtub.PassWindowDb:F1} dB";
            PlotKpiIp3.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
            PlotKpiIp3Sub.Text = Pick($"最佳 Pin {bathtub.BestPinDbm:+0.#;-0.#;0} dBm ({bathtub.MinEvmPct:F2}%)",
                                      $"Opt Pin {bathtub.BestPinDbm:+0.#;-0.#;0} dBm ({bathtub.MinEvmPct:F2}%)");
            PlotKpiIp3Sub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        }
        else
        {
            PlotKpiIp3.Text = Pick("无达标区", "No Pass");
            PlotKpiIp3.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
            PlotKpiIp3Sub.Text = Pick($"最低 EVM {bathtub.MinEvmPct:F2}% > {res.TargetEvmPct:0.##}%",
                                      $"Min EVM {bathtub.MinEvmPct:F2}% > {res.TargetEvmPct:0.##}%");
            PlotKpiIp3Sub.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
        }

        // 2. Render selected EVM sub-chart
        var refLines = new List<ChartReferenceLine>
        {
            new()
            {
                Label = Pick($"门限 ≤ {(useDb ? $"{res.TargetEvmDb:F1} dB" : $"{res.TargetEvmPct:0.##}%")}",
                             $"Limit ≤ {(useDb ? $"{res.TargetEvmDb:F1} dB" : $"{res.TargetEvmPct:0.##}%")}"),
                Value = FmtY(res.TargetEvmPct),
                Color = redSpec
            }
        };

        if (_app.EvmSubViewMode == 0)
        {
            // View 0: Classic EVM Bathtub Curve vs Pin (with Pout in tooltips)
            var pts = bathtub.Points;
            var xLabels = pts.Select(p => $"{p.PinDbm:0.#}").ToList();
            var xTips = pts.Select(p => $"Pin {p.PinDbm:+0.0;-0.0;0.0} dBm → Pout {p.PoutDbm:+0.0;-0.0;0.0} dBm").ToList();
            var series = new List<ChartSeries>
            {
                new()
                {
                    Name = Pick("总 EVM", "Total EVM"),
                    Unit = unit,
                    Color = Color.FromRgb(0x02, 0x84, 0xC7),
                    LineStyle = ChartLineStyle.Solid,
                    Marker = ChartMarkerShape.Circle,
                    StrokeWidth = 2.4,
                    ShowValues = showVals,
                    Values = pts.Select(p => (double?)FmtY(p.TotalEvmPct)).ToList()
                },
                new()
                {
                    Name = Pick("热噪声 (NF)", "Thermal (NF)"),
                    Unit = unit,
                    Color = Color.FromRgb(0x0D, 0x94, 0x88),
                    LineStyle = ChartLineStyle.Dash,
                    StrokeWidth = 1.5,
                    Values = pts.Select(p => (double?)FmtY(p.ThermalEvmPct)).ToList()
                },
                new()
                {
                    Name = Pick("非线性 (IM3/削波)", "Nonlinear (IM3/Clip)"),
                    Unit = unit,
                    Color = warnAmber,
                    LineStyle = ChartLineStyle.Dash,
                    StrokeWidth = 1.5,
                    Values = pts.Select(p => (double?)FmtY(p.NonlinearEvmPct)).ToList()
                },
                new()
                {
                    Name = Pick("基底 (相噪+杂散+纹波+源)", "Floor (PN+Spur+Ripple+Src)"),
                    Unit = unit,
                    Color = Color.FromRgb(0x7C, 0x3A, 0xED),
                    LineStyle = ChartLineStyle.Dot,
                    StrokeWidth = 1.4,
                    Values = pts.Select(p => (double?)FmtY(p.FloorEvmPct)).ToList()
                }
            };

            var anns = new List<ChartPointAnnotation>();
            int bestIdx = pts.FindIndex(p => Math.Abs(p.PinDbm - bathtub.BestPinDbm) < 1e-6);
            if (bestIdx >= 0)
            {
                anns.Add(new ChartPointAnnotation
                {
                    XIndex = bestIdx,
                    YValue = FmtY(bathtub.MinEvmPct),
                    Badge = Pick($"★ 最佳 {bathtub.BestPinDbm:+0.#;-0.#;0} dBm", $"★ Opt {bathtub.BestPinDbm:+0.#;-0.#;0} dBm"),
                    TooltipDetail = Pick(
                        $"★ 最佳工作点：Pin = {bathtub.BestPinDbm:+0.0;-0.0;0.0} dBm (Pout = {bathtub.BestPoutDbm:+0.0;-0.0;0.0} dBm) · 最低 EVM = {bathtub.MinEvmPct:F2}% ({EvmEngine.PctToDb(bathtub.MinEvmPct):F1} dB)",
                        $"★ Optimal Operating Point: Pin = {bathtub.BestPinDbm:+0.0;-0.0;0.0} dBm (Pout = {bathtub.BestPoutDbm:+0.0;-0.0;0.0} dBm) · Min EVM = {bathtub.MinEvmPct:F2}% ({EvmEngine.PctToDb(bathtub.MinEvmPct):F1} dB)"),
                    Color = greenSpec,
                    ShadeColumn = true
                });
            }

            // Mark active operating point Pin if inside sweep window
            double nomPin = eval.Summary.EffectivePinDbm;
            if (pts.Count > 1 && nomPin >= pts[0].PinDbm - 0.5 && nomPin <= pts[^1].PinDbm + 0.5)
            {
                int curIdx = Enumerable.Range(0, pts.Count).MinBy(i => Math.Abs(pts[i].PinDbm - nomPin));
                if (curIdx != bestIdx)
                {
                    anns.Add(new ChartPointAnnotation
                    {
                        XIndex = curIdx,
                        YValue = FmtY(res.TotalEvmPct),
                        Badge = Pick("当前 Pin", "Active Pin"),
                        TooltipDetail = Pick(
                            $"当前工况 Pin = {nomPin:+0.0;-0.0;0.0} dBm · 总 EVM = {res.TotalEvmPct:F2}% ({res.TotalEvmDb:F1} dB)",
                            $"Active Pin = {nomPin:+0.0;-0.0;0.0} dBm · Total EVM = {res.TotalEvmPct:F2}% ({res.TotalEvmDb:F1} dB)"),
                        Color = Color.FromRgb(0x02, 0x84, 0xC7)
                    });
                }
            }

            ChartCanvas.SetLineChart(
                Pick($"调制 EVM 浴盆曲线 — {EvmEngine.PresetDisplayName(res.Config.Preset)}", $"Modulation EVM Bathtub — {EvmEngine.PresetDisplayName(res.Config.Preset)}"),
                unit, xLabels, series, refLines, anns,
                showPointValues: showVals,
                xAxisTitle: Pick("输入功率 Pin (dBm)", "Input Power Pin (dBm)"),
                xTooltipLabels: xTips);
        }
        else if (_app.EvmSubViewMode == 1)
        {
            // View 1: Per-Stage Cumulative EVM Progression (S1 -> SN)
            var prog = res.StageProgression;
            var series = new List<ChartSeries>
            {
                new()
                {
                    Name = Pick("累计总 EVM", "Cumulative EVM"),
                    Unit = unit,
                    Color = Color.FromRgb(0x02, 0x84, 0xC7),
                    LineStyle = ChartLineStyle.Solid,
                    Marker = ChartMarkerShape.Circle,
                    StrokeWidth = 2.4,
                    ShowValues = showVals,
                    Values = prog.Select(p => (double?)FmtY(p.CumTotalEvmPct)).ToList()
                },
                new()
                {
                    Name = Pick("累计热噪声", "Cum. Thermal"),
                    Unit = unit,
                    Color = Color.FromRgb(0x0D, 0x94, 0x88),
                    LineStyle = ChartLineStyle.Dash,
                    StrokeWidth = 1.5,
                    Values = prog.Select(p => (double?)FmtY(p.CumThermalEvmPct)).ToList()
                },
                new()
                {
                    Name = Pick("累计非线性", "Cum. Nonlinear"),
                    Unit = unit,
                    Color = warnAmber,
                    LineStyle = ChartLineStyle.Dash,
                    StrokeWidth = 1.5,
                    Values = prog.Select(p => (double?)FmtY(p.CumNonlinearEvmPct)).ToList()
                }
            };

            var anns = new List<ChartPointAnnotation>();
            var topStage = prog.OrderByDescending(p => p.DeltaPowerSharePct).FirstOrDefault();
            if (topStage != null && topStage.DeltaPowerSharePct >= 15.0)
            {
                anns.Add(new ChartPointAnnotation
                {
                    XIndex = topStage.StageIndex,
                    YValue = FmtY(topStage.CumTotalEvmPct),
                    Badge = Pick($"主恶化 S{topStage.StageNumber} ({topStage.DeltaPowerSharePct:F0}%)", $"Top S{topStage.StageNumber} ({topStage.DeltaPowerSharePct:F0}%)"),
                    TooltipDetail = Pick(
                        $"S{topStage.StageNumber} {topStage.StageName}：贡献 {topStage.DeltaPowerSharePct:F1}% 链路 EVM 恶化功率，该级后累计 EVM = {topStage.CumTotalEvmPct:F2}%",
                        $"S{topStage.StageNumber} {topStage.StageName}: contributes {topStage.DeltaPowerSharePct:F1}% of link EVM² degradation (cum. {topStage.CumTotalEvmPct:F2}%)"),
                    Color = warnAmber,
                    ShadeColumn = true
                });
            }

            ChartCanvas.SetLineChart(
                Pick($"逐级累计 EVM 恶化轨迹 — {EvmEngine.PresetDisplayName(res.Config.Preset)}", $"Cumulative Stage EVM Progression — {EvmEngine.PresetDisplayName(res.Config.Preset)}"),
                unit, stageLabels, series, refLines, anns,
                showPointValues: showVals,
                stageAxisItems: buildStageAxisItems(null, null));
        }
        else if (_app.EvmSubViewMode == 2)
        {
            // View 2: 6-Source EVM Error Contribution Breakdown (Grouped Bar Chart)
            var ordered = res.Breakdown.OrderByDescending(b => b.PowerSharePct).ToList();
            var items = ordered.Select(b => new BarCategoryItem
            {
                Label = ShortEvmSourceLabel(b.Key),
                SubLabel = b.Detail,
                ValueA = b.PowerSharePct,
                ValueB = b.EvmPct
            }).ToList();

            ChartCanvas.SetGroupedBarChart(
                Pick($"当前工作点 EVM 误差来源分解（总 EVM {res.TotalEvmPct:F2}% / {res.TotalEvmDb:F1} dB）",
                     $"Operating Point EVM Breakdown (Total {res.TotalEvmPct:F2}% / {res.TotalEvmDb:F1} dB)"),
                "%",
                items,
                Pick("误差功率占比 (%)", "Power Share (%)"), Color.FromRgb(0x02, 0x84, 0xC7),
                Pick("单项 EVM (%)", "Component EVM (%)"), warnAmber,
                showPointValues: showVals);
        }
        else
        {
            // View 3: Physics-Consistent Vector I/Q Constellation Diagram
            var constel = _app.AnalyzeModulationConstellation(eval, res);
            ChartCanvas.SetConstellationChart(
                Pick($"矢量 I/Q 星座图 — {constel.OrderLabel} ({(constel.IsSingleCarrier ? "单载波" : "OFDM")})",
                     $"Vector I/Q Constellation — {constel.OrderLabel} ({(constel.IsSingleCarrier ? "SC" : "OFDM")})"),
                constel,
                showIdealMarkers: _app.EvmShowIdealPoints,
                useDbUnit: useDb);

            string serInfo = EvmEngine.FormatSerDisplay(constel, includeCount: true);
            InsightText.Text = Pick(
                $"{constel.OrderLabel} ({constel.ModelTag})  |  EVM {res.TotalEvmPct:F2}% ({res.TotalEvmDb:F1} dB) · MER {constel.MerDb:F1} dB · {serInfo}  |  主导形态：{constel.DominantDistortionLabel}",
                $"{constel.OrderLabel} ({constel.ModelTag})  |  EVM {res.TotalEvmPct:F2}% ({res.TotalEvmDb:F1} dB) · MER {constel.MerDb:F1} dB · {serInfo}  |  Dominant: {constel.DominantDistortionLabel}");
            InsightBannerBorder.Visibility = Visibility.Visible;
            return;
        }

        string passRangeTxt = bathtub.PassMinPinDbm.HasValue && bathtub.PassMaxPinDbm.HasValue
            ? Pick($"达标 Pin 范围 {bathtub.PassMinPinDbm.Value:+0.#;-0.#;0} ~ {bathtub.PassMaxPinDbm.Value:+0.#;-0.#;0} dBm（窗宽 {bathtub.PassWindowDb:F1} dB）",
                   $"Pass Pin {bathtub.PassMinPinDbm.Value:+0.#;-0.#;0} to {bathtub.PassMaxPinDbm.Value:+0.#;-0.#;0} dBm (Window {bathtub.PassWindowDb:F1} dB)")
            : Pick("当前扫描区间内无满足门限的工作点", "No operating point within sweep meets target EVM");
        InsightText.Text = Pick(
            $"{EvmEngine.PresetDisplayName(res.Config.Preset)} · 实测预计总 EVM {res.TotalEvmPct:F2}% ({res.TotalEvmDb:F1} dB)  |  主导源：{res.DominantSourceLabel}  |  {passRangeTxt}",
            $"{EvmEngine.PresetDisplayName(res.Config.Preset)} · Est. Total EVM {res.TotalEvmPct:F2}% ({res.TotalEvmDb:F1} dB)  |  Dominant: {res.DominantSourceLabel}  |  {passRangeTxt}");
        InsightBannerBorder.Visibility = Visibility.Visible;
    }
}
