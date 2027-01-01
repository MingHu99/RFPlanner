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

        // A-P1-06: Preserve active modulation order & SC/OFDM waveform before switching Preset to Custom
        void LockSchemeBeforeCustom()
        {
            var (curOrd, curSc) = EvmEngine.ResolveConstellationScheme(cfg);
            cfg.ExplicitModulationOrder ??= curOrd;
            cfg.ExplicitSingleCarrier ??= curSc;
            cfg.Preset = ModulationPreset.Custom;
        }

        if (TryRead(EvmPaprBox, 0.0, 18.0, out double papr) && Math.Abs(papr - cfg.PaprDb) > 1e-6)
        {
            LockSchemeBeforeCustom();
            cfg.PaprDb = papr;
            changed = true;
        }
        if (TryRead(EvmTargetBox, 0.05, 50.0, out double tgt) && Math.Abs(tgt - cfg.TargetEvmPct) > 1e-6)
        {
            LockSchemeBeforeCustom();
            cfg.TargetEvmPct = tgt;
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
            LockSchemeBeforeCustom();
            cfg.PnLowOffsetKhz = pnLo;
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

        // Compact aligned 6-row error breakdown list with inline proportional power-share bars
        EvmBreakdownList.Children.Clear();
        bool useDb = _app.EvmUseDbUnit;
        foreach (var item in res.Breakdown.OrderByDescending(b => b.PowerSharePct))
        {
            string shareText = FormatPowerSharePct(item.PowerSharePct, item.EvmPct);
            string rowTip = string.IsNullOrWhiteSpace(item.Detail)
                ? Pick($"EVM² 功率占比（RSS 平方比）：{item.PowerSharePct:F2}%", $"EVM² power share (RSS): {item.PowerSharePct:F2}%")
                : Pick($"{item.Detail}\nEVM² 功率占比（RSS 平方比）：{item.PowerSharePct:F2}%",
                    $"{item.Detail}\nEVM² power share (RSS): {item.PowerSharePct:F2}%");
            var srcBrush = new SolidColorBrush(EvmSourceColor(item.Key));
            srcBrush.Freeze();

            var row = new Grid { Margin = new Thickness(0, 3, 0, 3), ToolTip = rowTip };
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "EvmVal" });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "EvmPct" });

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new Ellipse
            {
                Width = 7, Height = 7,
                Fill = srcBrush,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            var nameTb = new TextBlock
            {
                Text = ShortEvmSourceLabel(item.Key),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            nameTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            left.Children.Add(nameTb);
            Grid.SetRow(left, 0); Grid.SetColumn(left, 0);
            row.Children.Add(left);

            var valTb = new TextBlock
            {
                Text = useDb ? $"{item.EvmDb:F1} dB" : $"{item.EvmPct:F2}%",
                FontSize = 12,
                FontWeight = item.PowerSharePct >= 35.0 ? FontWeights.Bold : FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            Typography.SetNumeralAlignment(valTb, FontNumeralAlignment.Tabular);
            valTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            Grid.SetRow(valTb, 0); Grid.SetColumn(valTb, 1);
            row.Children.Add(valTb);

            var shareTb = new TextBlock
            {
                Text = shareText,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                MinWidth = 42
            };
            Typography.SetNumeralAlignment(shareTb, FontNumeralAlignment.Tabular);
            shareTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Grid.SetRow(shareTb, 0); Grid.SetColumn(shareTb, 2);
            row.Children.Add(shareTb);

            double frac = double.IsFinite(item.PowerSharePct) ? Math.Clamp(item.PowerSharePct / 100.0, 0.0, 1.0) : 0.0;
            var barGrid = new Grid { Height = 3, Margin = new Thickness(13, 3, 0, 0) };
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(frac, 0.001), GridUnitType.Star) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1.0 - frac, 0.001), GridUnitType.Star) });
            var barBg = new Border { CornerRadius = new CornerRadius(1.5) };
            barBg.SetResourceReference(Border.BackgroundProperty, "TrackBgBrush");
            Grid.SetColumnSpan(barBg, 2);
            barGrid.Children.Add(barBg);
            if (frac >= 0.005)
            {
                var barFill = new Border { CornerRadius = new CornerRadius(1.5), Background = srcBrush };
                Grid.SetColumn(barFill, 0);
                barGrid.Children.Add(barFill);
            }
            Grid.SetRow(barGrid, 1); Grid.SetColumnSpan(barGrid, 3);
            row.Children.Add(barGrid);

            EvmBreakdownList.Children.Add(row);
        }
    }

    private static string FormatPowerSharePct(double sharePct, double evmPct = double.PositiveInfinity)
    {
        if (!double.IsFinite(sharePct) || sharePct <= 1e-4 || (double.IsFinite(evmPct) && evmPct < 0.005)) return "0%";
        if (sharePct < 0.1) return "<0.1%";
        if (sharePct >= 99.95 && sharePct < 99.9999) return ">99.9%";
        if (sharePct >= 99.9999) return "100%";
        return $"{sharePct:F1}%";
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

    private static Color EvmSourceColor(string key)
    {
        bool dark = Helpers.ThemeManager.IsDark;
        return key switch
        {
            "thermal" => dark ? Color.FromRgb(0x38, 0xBD, 0xF8) : Color.FromRgb(0x02, 0x84, 0xC7),
            "nonlinear" => dark ? Color.FromRgb(0xFB, 0xBF, 0x24) : Color.FromRgb(0xD9, 0x77, 0x06),
            "phasenoise" => dark ? Color.FromRgb(0xC0, 0x84, 0xFC) : Color.FromRgb(0x7C, 0x3A, 0xED),
            "spur" => dark ? Color.FromRgb(0xF8, 0x71, 0x71) : Color.FromRgb(0xDC, 0x26, 0x26),
            "ripple" => dark ? Color.FromRgb(0x2D, 0xD4, 0xBF) : Color.FromRgb(0x0D, 0x94, 0x88),
            _ => dark ? Color.FromRgb(0x94, 0xA3, 0xB8) : Color.FromRgb(0x64, 0x74, 0x8B)
        };
    }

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
        // A-P1-01: NEVER truncate underlying percentage data at 50%; use viewport Y-range override instead so tooltips & CSV remain exact!
        double FmtY(double pct) => useDb ? EvmEngine.PctToDb(pct) : pct;
        var (schemeOrder, _) = EvmEngine.ResolveConstellationScheme(res.Config);
        ChartCanvas.CalloutContextKey = $"ModulationEvm:sub{_app.EvmSubViewMode}:M{schemeOrder}:{(useDb ? "dB" : "pct")}";

        // 1. Populate top 5-column KPI strip cleanly for Modulation EVM
        PlotKpiGainLbl.Text = Pick("链路总 EVM", "Total Link EVM");
        if (res.ValidityStatus == EvmValidityStatus.NoSignalPath)
        {
            PlotKpiGain.Text = "—";
            PlotKpiGain.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
            PlotKpiGainSub.Text = Pick("无有效信号通路", "No active signal path");
            PlotKpiGainSub.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
        }
        else if (res.ValidityStatus != EvmValidityStatus.Valid)
        {
            string valStr = useDb ? $"{res.TotalEvmDb:F2} dB" : $"{res.TotalEvmPct:F2} %";
            PlotKpiGain.Text = res.ValidityStatus == EvmValidityStatus.Incomplete ? $"≥ {valStr}" : valStr;
            string brushKey = res.ValidityStatus == EvmValidityStatus.Incomplete ? "WarningTextBrush" : "DangerTextBrush";
            PlotKpiGain.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            PlotKpiGainSub.Text = res.ValidityStatus switch
            {
                EvmValidityStatus.Incomplete => Pick("数据不完整 · 已知下界", "Incomplete · Lower bound"),
                EvmValidityStatus.Overdrive => Pick("超额定输入 / 深压缩", "Overdrive / Deep Comp."),
                _ => Pick("变频架构异常 · 需核查", "Invalid Freq Plan")
            };
            PlotKpiGainSub.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        }
        else
        {
            PlotKpiGain.Text = useDb ? $"{res.TotalEvmDb:F2} dB" : $"{res.TotalEvmPct:F2} %";
            PlotKpiGain.SetResourceReference(TextBlock.ForegroundProperty, res.Passed ? "TextPrimaryBrush" : "DangerTextBrush");
            PlotKpiGainSub.Text = res.Passed
                ? Pick($"{(useDb ? $"{res.TotalEvmPct:F2}%" : $"{res.TotalEvmDb:F1} dB")} · ✓ +{res.MarginDb:F1} dB",
                       $"{(useDb ? $"{res.TotalEvmPct:F2}%" : $"{res.TotalEvmDb:F1} dB")} · ✓ +{res.MarginDb:F1} dB")
                : Pick($"{(useDb ? $"{res.TotalEvmPct:F2}%" : $"{res.TotalEvmDb:F1} dB")} · ✕ {res.MarginDb:F1} dB",
                       $"{(useDb ? $"{res.TotalEvmPct:F2}%" : $"{res.TotalEvmDb:F1} dB")} · ✕ {res.MarginDb:F1} dB");
            PlotKpiGainSub.SetResourceReference(TextBlock.ForegroundProperty, res.Passed ? "SuccessTextBrush" : "DangerTextBrush");
        }

        PlotKpiNfLbl.Text = Pick("链路净恶化 ΔEVM", "Chain Net ΔEVM");
        PlotKpiNf.Text = useDb ? $"{res.LinkNetAddedEvmDb:F2} dB" : $"{res.LinkNetAddedEvmPct:F2} %";
        PlotKpiNf.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        PlotKpiNfSub.Text = Pick($"源 {res.SourceEvmPct:F2}% · 输入底噪 {res.InputThermalEvmPct:F2}% · PAPR {res.Config.PaprDb:0.#} dB",
                                 $"Src {res.SourceEvmPct:F2}% · In kTB {res.InputThermalEvmPct:F2}% · PAPR {res.Config.PaprDb:0.#} dB");
        PlotKpiNfSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        PlotKpiBackoffLbl.Text = Pick("最高可支持阶数", "Max Modulation");
        PlotKpiBackoff.Text = res.ValidityStatus == EvmValidityStatus.Valid
            ? res.HighestModulation
            : (res.ValidityStatus == EvmValidityStatus.Incomplete ? $"≤ {res.HighestModulation}" : "—");
        PlotKpiBackoff.SetResourceReference(TextBlock.ForegroundProperty, res.Passed ? "TextPrimaryBrush" : "WarningTextBrush");
        PlotKpiBackoffSub.Text = !string.IsNullOrEmpty(res.ValidityNote)
            ? res.ValidityNote
            : Pick($"门限 ≤ {res.TargetEvmPct:0.##}% ({res.TargetEvmDb:F1} dB)",
                   $"Limit ≤ {res.TargetEvmPct:0.##}% ({res.TargetEvmDb:F1} dB)");
        PlotKpiBackoffSub.SetResourceReference(TextBlock.ForegroundProperty,
            !string.IsNullOrEmpty(res.ValidityNote) ? "WarningTextBrush" : "TextMutedBrush");

        PlotKpiIp1Lbl.Text = Pick("主导恶化源", "Dominant Source");
        PlotKpiIp1.Text = ShortEvmSourceLabel(res.DominantSourceKey);
        PlotKpiIp1.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        double domShare = res.Breakdown.FirstOrDefault(b => b.Key == res.DominantSourceKey)?.PowerSharePct ?? 0.0;
        PlotKpiOp1Sub.Text = res.DominantStageNumber > 0
            ? Pick($"功率占比 {FormatPowerSharePct(domShare)} · 主导级 S{res.DominantStageNumber}", $"Power {FormatPowerSharePct(domShare)} · Top S{res.DominantStageNumber}")
            : Pick($"功率占比 {FormatPowerSharePct(domShare)}", $"Power {FormatPowerSharePct(domShare)}");
        PlotKpiOp1Sub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        bool isTx = eval.Summary.Direction == ChainDirection.Transmit;
        PlotKpiIp3Lbl.Text = isTx ? Pick("达标最大输出 / 窗宽", "Max Pass Pout / Win") : Pick("达标动态窗口", "Pass Pin Window");
        if (bathtub.PassMinPinDbm.HasValue && bathtub.PassMaxPinDbm.HasValue)
        {
            string truncTag = (bathtub.PassWindowTruncatedLow || bathtub.PassWindowTruncatedHigh) ? "≥ " : "";
            PlotKpiIp3.Text = isTx && bathtub.PassMaxPoutDbm.HasValue
                ? $"{bathtub.PassMaxPoutDbm.Value:+0.0;-0.0;0.0} dBm"
                : $"{truncTag}{bathtub.PassWindowDb:F1} dB";
            PlotKpiIp3.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            PlotKpiIp3Sub.Text = isTx
                ? Pick($"达标窗 {truncTag}{bathtub.PassWindowDb:F1} dB · 最佳 Pout {bathtub.BestPoutDbm:+0.#;-0.#;0} dBm ({bathtub.MinEvmPct:F2}%)",
                       $"Win {truncTag}{bathtub.PassWindowDb:F1} dB · Opt Pout {bathtub.BestPoutDbm:+0.#;-0.#;0} dBm ({bathtub.MinEvmPct:F2}%)")
                : Pick($"最佳 Pin {bathtub.BestPinDbm:+0.#;-0.#;0} dBm ({bathtub.MinEvmPct:F2}%){(bathtub.PassIntervals.Count > 1 ? $" · {bathtub.PassIntervals.Count}段" : "")}",
                       $"Opt Pin {bathtub.BestPinDbm:+0.#;-0.#;0} dBm ({bathtub.MinEvmPct:F2}%){(bathtub.PassIntervals.Count > 1 ? $" · {bathtub.PassIntervals.Count} seg" : "")}");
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
            // View 0: Classic EVM Bathtub Curve (TX uses actual compressed Pout on X-axis; RX uses Pin; both shown in tooltips)
            var pts = bathtub.Points;
            var xLabels = isTx
                ? pts.Select(p => $"{p.PoutDbm:0.#}").ToList()
                : pts.Select(p => $"{p.PinDbm:0.#}").ToList();
            var xTips = pts.Select(p => isTx
                ? $"Pout {p.PoutDbm:+0.0;-0.0;0.0} dBm (Pin {p.PinDbm:+0.0;-0.0;0.0} dBm)"
                : $"Pin {p.PinDbm:+0.0;-0.0;0.0} dBm → Pout {p.PoutDbm:+0.0;-0.0;0.0} dBm").ToList();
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
            int curIdx = bathtub.NominalPointIndex;
            double nomPin = eval.Summary.EffectivePinDbm;
            if (curIdx < 0 && pts.Count > 1 && nomPin >= pts[0].PinDbm - 0.5 && nomPin <= pts[^1].PinDbm + 0.5)
                curIdx = Enumerable.Range(0, pts.Count).MinBy(i => Math.Abs(pts[i].PinDbm - nomPin));

            if (bestIdx >= 0)
            {
                bool sameAsActive = curIdx == bestIdx;
                string bestAnchorTxt = isTx
                    ? $"{bathtub.BestPoutDbm:+0.#;-0.#;0} dBm"
                    : $"{bathtub.BestPinDbm:+0.#;-0.#;0} dBm";
                anns.Add(new ChartPointAnnotation
                {
                    XIndex = bestIdx,
                    YValue = FmtY(pts[bestIdx].TotalEvmPct),
                    Badge = sameAsActive
                        ? Pick($"★ 最佳/当前 {bestAnchorTxt}", $"★ Opt/Cur {bestAnchorTxt}")
                        : Pick($"★ 最佳 {bestAnchorTxt}", $"★ Opt {bestAnchorTxt}"),
                    TooltipDetail = Pick(
                        $"★ {(sameAsActive ? "最佳兼当前工作点" : "最佳工作点")}：Pin = {bathtub.BestPinDbm:+0.0;-0.0;0.0} dBm · Pout = {bathtub.BestPoutDbm:+0.0;-0.0;0.0} dBm · EVM = {bathtub.MinEvmPct:F2}% ({EvmEngine.PctToDb(bathtub.MinEvmPct):F1} dB)",
                        $"★ {(sameAsActive ? "Optimal & Active Point" : "Optimal Operating Point")}: Pin = {bathtub.BestPinDbm:+0.0;-0.0;0.0} dBm · Pout = {bathtub.BestPoutDbm:+0.0;-0.0;0.0} dBm · EVM = {bathtub.MinEvmPct:F2}% ({EvmEngine.PctToDb(bathtub.MinEvmPct):F1} dB)"),
                    Color = greenSpec,
                    ShadeColumn = true
                });
            }

            // A-P1-05: Nominal point is injected directly into the bathtub sweep grid so its marker sits strictly on the curve
            if (curIdx >= 0 && curIdx != bestIdx && curIdx < pts.Count)
            {
                anns.Add(new ChartPointAnnotation
                {
                    XIndex = curIdx,
                    YValue = FmtY(pts[curIdx].TotalEvmPct),
                    Badge = isTx ? Pick("当前 Pout", "Active Pout") : Pick("当前 Pin", "Active Pin"),
                    TooltipDetail = Pick(
                        $"当前工况 Pin = {nomPin:+0.0;-0.0;0.0} dBm (Pout = {res.EffectivePoutDbm:+0.0;-0.0;0.0} dBm) · 总 EVM = {res.TotalEvmPct:F2}% ({res.TotalEvmDb:F1} dB)",
                        $"Active Pin = {nomPin:+0.0;-0.0;0.0} dBm (Pout = {res.EffectivePoutDbm:+0.0;-0.0;0.0} dBm) · Total EVM = {res.TotalEvmPct:F2}% ({res.TotalEvmDb:F1} dB)"),
                    Color = Color.FromRgb(0x02, 0x84, 0xC7)
                });
            }

            // A-P1-01: Viewport-only Y cap in % mode when extreme SNR/overdrive ends spike above 50%, keeping raw values intact
            double? yMinOv = null, yMaxOv = null;
            if (!useDb && pts.Count > 0)
            {
                double maxTot = pts.Max(p => p.TotalEvmPct);
                double minTot = pts.Min(p => p.TotalEvmPct);
                if (maxTot > 50.0 && minTot < 40.0)
                {
                    yMinOv = 0.0;
                    yMaxOv = Math.Max(50.0, Math.Ceiling(Math.Max(res.TargetEvmPct * 2.5, minTot * 2.0) / 10.0) * 10.0);
                }
            }

            ChartCanvas.SetLineChart(
                Pick($"调制 EVM 浴盆曲线 — {EvmEngine.PresetDisplayName(res.Config.Preset)}", $"Modulation EVM Bathtub — {EvmEngine.PresetDisplayName(res.Config.Preset)}"),
                unit, xLabels, series, refLines, anns,
                showPointValues: showVals,
                xAxisTitle: isTx ? Pick("实际输出功率 Pout (dBm)", "Actual Output Power Pout (dBm)") : Pick("输入功率 Pin (dBm)", "Input Power Pin (dBm)"),
                xTooltipLabels: xTips,
                yMinOverride: yMinOv,
                yMaxOverride: yMaxOv);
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

            double? yMinStg = null, yMaxStg = null;
            if (!useDb && prog.Count > 0)
            {
                double maxStg = prog.Max(p => p.CumTotalEvmPct);
                double minStg = prog.Min(p => p.CumTotalEvmPct);
                if (maxStg > 50.0 && minStg < 40.0)
                {
                    yMinStg = 0.0;
                    yMaxStg = Math.Max(50.0, Math.Ceiling(res.TargetEvmPct * 2.5 / 10.0) * 10.0);
                }
            }

            ChartCanvas.SetLineChart(
                Pick($"逐级累计 EVM 恶化轨迹 — {EvmEngine.PresetDisplayName(res.Config.Preset)}", $"Cumulative Stage EVM Progression — {EvmEngine.PresetDisplayName(res.Config.Preset)}"),
                unit, stageLabels, series, refLines, anns,
                showPointValues: showVals,
                stageAxisItems: buildStageAxisItems(null, null),
                yMinOverride: yMinStg,
                yMaxOverride: yMaxStg);
        }
        else if (_app.EvmSubViewMode == 2)
        {
            // A-P1-02: Separate power-share (%) vs component EVM (dB, floor -80 dB upward toward 0 dB) cleanly;
            // never mix 0-100% power share with 0-5% component EVM on one Y-axis or zero out negative dB bars.
            var ordered = res.Breakdown.OrderByDescending(b => b.PowerSharePct).ToList();
            if (useDb)
            {
                var itemsDb = ordered.Select(b => new BarCategoryItem
                {
                    Label = ShortEvmSourceLabel(b.Key),
                    SubLabel = $"{FormatPowerSharePct(b.PowerSharePct, b.EvmPct)} · {b.Detail}",
                    ValueA = Math.Max(b.EvmDb, -80.0)
                }).ToList();
                ChartCanvas.SetHorizontalBarChart(
                    Pick($"单项 EVM 分解 (dB，基准 −80 dB 向上 · 总 EVM {res.TotalEvmDb:F1} dB)",
                         $"Component EVM Breakdown (dB from −80 dB floor · Total {res.TotalEvmDb:F1} dB)"),
                    "dB",
                    itemsDb,
                    warnAmber,
                    baselineMin: -80.0,
                    axisMax: 0.0,
                    tooltipLabel: Pick("单项 EVM", "Component EVM"));
            }
            else
            {
                var itemsPct = ordered.Select(b => new BarCategoryItem
                {
                    Label = $"{ShortEvmSourceLabel(b.Key)} ({b.EvmPct:F2}%)",
                    SubLabel = b.Detail,
                    ValueA = b.PowerSharePct
                }).ToList();
                ChartCanvas.SetHorizontalBarChart(
                    Pick($"当前工作点 EVM 误差功率占比（总 EVM {res.TotalEvmPct:F2}% / {res.TotalEvmDb:F1} dB）",
                         $"Operating Point EVM Power Share (Total {res.TotalEvmPct:F2}% / {res.TotalEvmDb:F1} dB)"),
                    "%",
                    itemsPct,
                    Color.FromRgb(0x02, 0x84, 0xC7),
                    baselineMin: 0.0,
                    axisMax: 100.0,
                    tooltipLabel: Pick("误差功率占比", "Error Power Share"));
            }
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
