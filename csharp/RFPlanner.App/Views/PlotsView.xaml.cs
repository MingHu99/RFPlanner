using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class PlotsView : UserControl
{
    private readonly AppController _app;
    private bool _syncing = true;
    private readonly List<int> _agcCandidateIndices = new();
    private string _lastAgcCandidateSig = "";
    private bool _curveRailOpen = true;
    private bool _pinStartDirty;
    private bool _pinStopDirty;
    private bool _freqStartDirty;
    private bool _freqStopDirty;
    private readonly System.Windows.Threading.DispatcherTimer _freqDebounceTimer;
    private (ulong PRev, ulong SRev, int? StIdx, EvaluationResult Eval)? _compProbeCache;

    public PlotsView(AppController app, bool initialRefresh = true)
    {
        _app = app;
        InitializeComponent();
        _freqDebounceTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _freqDebounceTimer.Tick += (_, _) =>
        {
            _freqDebounceTimer.Stop();
            if (IsLoaded) CommitFreqRangeRefresh();
        };
        Unloaded += (_, _) => _freqDebounceTimer.Stop();
        CurveSelector.SelectionChanged += () => Refresh();
        _app.RegisterChartCalloutSync("plots", () => ChartCanvas.ExportPinnedCallouts("plots"), ChartCanvas.ImportPinnedCallouts);
        ChartCanvas.PinnedCalloutsChanged += _app.NotifyChartCalloutsMutated;
        ChartCanvas.StageAxisClicked += idx =>
        {
            if (idx >= 0 && idx < _app.Project.Stages.Count)
                _app.SelectStage(idx);
        };
        PinStartBox.LostKeyboardFocus += PinRange_LostFocus;
        PinStopBox.LostKeyboardFocus += PinRange_LostFocus;
        FreqStartBox.LostKeyboardFocus += FreqRange_LostFocus;
        FreqStopBox.LostKeyboardFocus += FreqRange_LostFocus;
        AgcMaxBox.LostKeyboardFocus += AgcRange_LostFocus;
        _syncing = false;
        if (initialRefresh) Refresh();
    }

    private static string OptUnit(double? v, string u) =>
        v.HasValue && double.IsFinite(v.Value) ? string.Format(CultureInfo.InvariantCulture, "{0:+0.0;-0.0;0.0} {1}", v.Value, u) : "—";

    private static string OptUnsigned(double? v, string u) =>
        v.HasValue && double.IsFinite(v.Value) ? string.Format(CultureInfo.InvariantCulture, "{0:F1} {1}", v.Value, u) : "—";

    private static string FormatSweepFreqNum(double mhz, FreqDisplayUnit unit, double spanMhz, int pointCount = 61)
    {
        double val = unit == FreqDisplayUnit.Ghz ? mhz * 0.001 : mhz;
        double span = unit == FreqDisplayUnit.Ghz ? spanMhz * 0.001 : spanMhz;
        double step = span / Math.Max(pointCount - 1, 1);
        int dec = step > 1e-12
            ? Math.Clamp((int)Math.Ceiling(-Math.Log10(step)) + 1, 0, 6)
            : (unit == FreqDisplayUnit.Ghz ? 3 : 1);
        return val.ToString($"F{dec}", CultureInfo.InvariantCulture);
    }

    private static string FormatSweepFreq(double mhz, FreqDisplayUnit unit, double spanMhz, int pointCount = 61) =>
        $"{FormatSweepFreqNum(mhz, unit, spanMhz, pointCount)} {(unit == FreqDisplayUnit.Ghz ? "GHz" : "MHz")}";

    private static string FormatSweepStepVal(double val, double span, int pointCount)
    {
        double step = Math.Abs(span) / Math.Max(pointCount - 1, 1);
        int dec = step > 1e-12 ? Math.Clamp((int)Math.Ceiling(-Math.Log10(step)) + 1, 1, 4) : 1;
        return val.ToString($"F{dec}", CultureInfo.InvariantCulture);
    }

    private static string FormatFreqInput(double mhz, FreqDisplayUnit unit) =>
        unit == FreqDisplayUnit.Ghz
            ? (mhz * 0.001).ToString("0.######", CultureInfo.InvariantCulture)
            : mhz.ToString("0.######", CultureInfo.InvariantCulture);

    private static string FormatPinInput(double dbm, PowerPlotUnit unit, double z0) =>
        RfUnits.FromDbm(dbm, unit, z0).ToString("0.#", CultureInfo.InvariantCulture);

    private List<PlotCurveOption>? GetActiveCurveOptions() => _app.ActiveChartMetric switch
    {
        ChartMetric.CascadeCurves => _app.CascadeCurveOptions,
        ChartMetric.PinSweep => _app.PinSweepCurveOptions,
        ChartMetric.FreqSweep => _app.FreqSweepCurveOptions,
        ChartMetric.AgcSweep => _app.AgcSweepCurveOptions,
        _ => null
    };

    public void Refresh()
    {
        var eval = _app.GetCachedEval();
        var s = eval.Summary;
        var cfg = _app.Project.Config;
        double z0 = cfg.PlotImpedanceOhm();

        bool isTx = s.Direction == ChainDirection.Transmit;
        var worstBoStage = eval.Stages.Where(st => !st.Bypassed && st.BackoffToP1db.HasValue).OrderBy(st => st.BackoffToP1db!.Value).FirstOrDefault();
        double? minBo = worstBoStage?.BackoffToP1db;

        PlotKpiGainLbl.Text = "∑Gain";
        PlotKpiGain.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        PlotKpiNfLbl.Text = "∑NF";
        PlotKpiNf.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        PlotKpiBackoffLbl.Text = "∑OP1dB";
        PlotKpiBackoff.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        PlotKpiIp1Lbl.Text = "IP1dB";
        PlotKpiIp1.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        PlotKpiIp3.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

        PlotKpiGain.Text = $"{s.TotalGainDb:+0.00;-0.00;0.00} dB";
        if (cfg.TargetMinGainDb.HasValue)
        {
            double mg = s.TotalGainDb - cfg.TargetMinGainDb.Value;
            PlotKpiGainSub.Text = mg >= -1e-6 ? $"✓ +{mg:0.0} dB (≥{cfg.TargetMinGainDb.Value:0.#})" : $"✗ {mg:0.0} dB (≥{cfg.TargetMinGainDb.Value:0.#})";
            PlotKpiGainSub.SetResourceReference(TextBlock.ForegroundProperty, mg >= -1e-6 ? "SuccessTextBrush" : "DangerTextBrush");
        }
        else { PlotKpiGainSub.Text = $"Pout {s.OutputPowerDbm:+0.0;-0.0;0.0} dBm"; PlotKpiGainSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush"); }

        PlotKpiNf.Text = $"{s.TotalNfDb:F2} dB";
        if (cfg.TargetMaxNfDb.HasValue)
        {
            double mn = cfg.TargetMaxNfDb.Value - s.TotalNfDb;
            PlotKpiNfSub.Text = mn >= -1e-6 ? $"✓ +{mn:0.00} dB (≤{cfg.TargetMaxNfDb.Value:0.#})" : $"✗ {mn:0.00} dB (≤{cfg.TargetMaxNfDb.Value:0.#})";
            PlotKpiNfSub.SetResourceReference(TextBlock.ForegroundProperty, mn >= -1e-6 ? "SuccessTextBrush" : "DangerTextBrush");
        }
        else { PlotKpiNfSub.Text = isTx ? Pick($"噪底 {s.OutputNoiseFloorDbm:F1} dBm", $"Floor {s.OutputNoiseFloorDbm:F1} dBm") : Pick($"灵敏度 {s.SensitivityDbm:F1} dBm", $"Sens {s.SensitivityDbm:F1} dBm"); PlotKpiNfSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush"); }

        // D6 (R2-P1-16) & Cycle 3 P1-04: Display ∑OP1dB and honor HasIncompleteOp1dbData so missing stage data never renders as PASS or "全级线性无压缩".
        if (s.HasIncompleteOp1dbData)
        {
            PlotKpiBackoff.Text = s.TotalOp1dbDbm.HasValue ? $"{OptUnit(s.TotalOp1dbDbm, "dBm")}*" : Pick("未知", "Unknown");
            if (cfg.TargetMinOp1dbDbm.HasValue)
            {
                PlotKpiBackoffSub.Text = Pick($"✗ 缺 OP1dB (数据不全，目标 ≥{cfg.TargetMinOp1dbDbm.Value:0.#})", $"✗ No OP1dB (incomplete, ≥{cfg.TargetMinOp1dbDbm.Value:0.#})");
                PlotKpiBackoffSub.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
            }
            else
            {
                PlotKpiBackoffSub.Text = Pick("部分有源级缺 OP1dB", "Missing OP1dB data");
                PlotKpiBackoffSub.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
            }
        }
        else
        {
            PlotKpiBackoff.Text = OptUnit(s.TotalOp1dbDbm, "dBm");
            if (cfg.TargetMinOp1dbDbm.HasValue)
            {
                if (s.TotalOp1dbDbm.HasValue)
                {
                    double mp = s.TotalOp1dbDbm.Value - cfg.TargetMinOp1dbDbm.Value;
                    PlotKpiBackoffSub.Text = mp >= -1e-6 ? $"✓ +{mp:0.0} dB (≥{cfg.TargetMinOp1dbDbm.Value:0.#})" : $"✗ {mp:0.0} dB (≥{cfg.TargetMinOp1dbDbm.Value:0.#})";
                    PlotKpiBackoffSub.SetResourceReference(TextBlock.ForegroundProperty, mp >= -1e-6 ? "SuccessTextBrush" : "DangerTextBrush");
                }
                else if (eval.Stages.Count > 0)
                {
                    PlotKpiBackoffSub.Text = Pick($"✓ +∞ (无压缩，≥{cfg.TargetMinOp1dbDbm.Value:0.#})", $"✓ +∞ (Linear, ≥{cfg.TargetMinOp1dbDbm.Value:0.#})");
                    PlotKpiBackoffSub.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
                }
                else
                {
                    PlotKpiBackoffSub.Text = Pick("✗ 链路为空", "✗ Empty chain");
                    PlotKpiBackoffSub.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                }
            }
            else
            {
                PlotKpiBackoffSub.Text = worstBoStage != null ? Pick($"压缩主导级 S{worstBoStage.Index} {worstBoStage.Name}", $"Limiting S{worstBoStage.Index} {worstBoStage.Name}") : Pick("全级线性无压缩", "All stages linear");
                PlotKpiBackoffSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            }
        }

        PlotKpiIp1.Text = s.HasIncompleteOp1dbData
            ? (s.TotalIp1dbDbm.HasValue ? $"{OptUnit(s.TotalIp1dbDbm, "dBm")}*" : Pick("未知", "Unknown"))
            : OptUnit(s.TotalIp1dbDbm, "dBm");
        PlotKpiOp1Sub.Text = Pick($"输出 Pout {s.OutputPowerDbm:+0.0;-0.0;0.0} dBm", $"Pout {s.OutputPowerDbm:+0.0;-0.0;0.0} dBm");

        PlotKpiIp3Lbl.Text = isTx ? "∑OIP3" : "∑IIP3";
        double? ip3Val = isTx ? s.TotalOip3Dbm : s.TotalIip3Dbm;
        double? ip3Lim = isTx ? cfg.TargetMinOip3Dbm : cfg.TargetMinIip3Dbm;
        if (s.HasIncompleteOip3Data)
        {
            PlotKpiIp3.Text = ip3Val.HasValue ? $"{OptUnit(ip3Val, "dBm")}*" : Pick("未知", "Unknown");
            if (ip3Lim.HasValue)
            {
                PlotKpiIp3Sub.Text = Pick($"✗ 缺 OIP3 (数据不全，目标 ≥{ip3Lim.Value:0.#})", $"✗ No OIP3 (incomplete, ≥{ip3Lim.Value:0.#})");
                PlotKpiIp3Sub.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
            }
            else
            {
                PlotKpiIp3Sub.Text = Pick("部分有源级缺 OIP3", "Missing OIP3 data");
                PlotKpiIp3Sub.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
            }
        }
        else
        {
            PlotKpiIp3.Text = OptUnit(ip3Val, "dBm");
            if (ip3Lim.HasValue)
            {
                if (ip3Val.HasValue)
                {
                    double mi = ip3Val.Value - ip3Lim.Value;
                    PlotKpiIp3Sub.Text = mi >= -1e-6 ? $"✓ +{mi:0.0} dB (≥{ip3Lim.Value:0.#})" : $"✗ {mi:0.0} dB (≥{ip3Lim.Value:0.#})";
                    PlotKpiIp3Sub.SetResourceReference(TextBlock.ForegroundProperty, mi >= -1e-6 ? "SuccessTextBrush" : "DangerTextBrush");
                }
                else if (CascadeEngine.IsConfirmedLinearPassiveChain(eval))
                {
                    PlotKpiIp3Sub.Text = Pick($"✓ +∞ (线性，≥{ip3Lim.Value:0.#})", $"✓ +∞ (Linear, ≥{ip3Lim.Value:0.#})");
                    PlotKpiIp3Sub.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
                }
                else
                {
                    PlotKpiIp3Sub.Text = Pick("✗ 数据缺失", "✗ Missing data");
                    PlotKpiIp3Sub.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                }
            }
            else { PlotKpiIp3Sub.Text = $"SFDR3 {OptUnsigned(s.SfdrDb, "dB")}"; PlotKpiIp3Sub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush"); }
        }

        var active = (Style)FindResource("PageTabBtnActive");
        var mini = (Style)FindResource("PageTabBtn");
        BtnCascade.Style = _app.ActiveChartMetric == ChartMetric.CascadeCurves ? active : mini;
        BtnBottle.Style = _app.ActiveChartMetric == ChartMetric.BottleneckRank ? active : mini;
        BtnPinSweep.Style = _app.ActiveChartMetric == ChartMetric.PinSweep ? active : mini;
        BtnFreqSweep.Style = _app.ActiveChartMetric == ChartMetric.FreqSweep ? active : mini;
        BtnAgcSweep.Style = _app.ActiveChartMetric == ChartMetric.AgcSweep ? active : mini;
        BtnBlocker.Style = _app.ActiveChartMetric == ChartMetric.BlockerDesense ? active : mini;
        BtnEvm.Style = _app.ActiveChartMetric == ChartMetric.ModulationEvm ? active : mini;

        PinRangeBar.Visibility = _app.ActiveChartMetric == ChartMetric.PinSweep ? Visibility.Visible : Visibility.Collapsed;
        FreqRangeBar.Visibility = _app.ActiveChartMetric == ChartMetric.FreqSweep ? Visibility.Visible : Visibility.Collapsed;
        bool hasActiveTxUpMixer = cfg.Direction == ChainDirection.Transmit
            && eval.Stages.Any(st => !st.Bypassed && st.Kind == StageKind.Mixer
                && _app.Project.Stages.ElementAtOrDefault(st.Index - 1)?.Mixer?.Mode.IsUpConversion() == true);
        bool hasActiveSfb = eval.Stages.Any(st => !st.Bypassed && st.Kind == StageKind.SwitchFilterBank);
        FreqTxSweepModeBtn.Visibility = _app.ActiveChartMetric == ChartMetric.FreqSweep && hasActiveTxUpMixer
            ? Visibility.Visible : Visibility.Collapsed;
        FreqTxSweepModeBtn.Content = RFPlanner.Core.Localization.Loc.Get(_app.FreqSweepTxOutputBand ? "Plots.FreqTxOut" : "Plots.FreqTxIn");
        FreqTxSweepModeBtn.Style = (Style)FindResource(_app.FreqSweepTxOutputBand ? "CompactActivePillButton" : "CompactPillButton");
        FreqSfbTrackBtn.Visibility = _app.ActiveChartMetric == ChartMetric.FreqSweep && hasActiveSfb
            ? Visibility.Visible : Visibility.Collapsed;
        FreqSfbTrackBtn.Content = RFPlanner.Core.Localization.Loc.Get(_app.FreqSweepAutoTrackFilterBanks ? "Plots.FreqSfbAuto" : "Plots.FreqSfbLock");
        FreqSfbTrackBtn.Style = (Style)FindResource(_app.FreqSweepAutoTrackFilterBanks ? "CompactActivePillButton" : "CompactPillButton");
        bool rangeAvailable = _app.ActiveChartMetric switch
        {
            ChartMetric.FreqSweep => cfg.WorkFrequencyStartMhz >= 0.001 && cfg.WorkFrequencyStopMhz >= cfg.WorkFrequencyStartMhz + 0.001,
            ChartMetric.PinSweep => cfg.MinInputPowerDbm < cfg.MaxInputPowerDbm,
            _ => false
        };
        UseProjectRange.Visibility = rangeAvailable ? Visibility.Visible : Visibility.Collapsed;
        AgcRangeBar.Visibility = _app.ActiveChartMetric == ChartMetric.AgcSweep ? Visibility.Visible : Visibility.Collapsed;
        BlockerBar.Visibility = _app.ActiveChartMetric == ChartMetric.BlockerDesense ? Visibility.Visible : Visibility.Collapsed;
        EvmBar.Visibility = _app.ActiveChartMetric == ChartMetric.ModulationEvm ? Visibility.Visible : Visibility.Collapsed;

        bool isBlockerMode = _app.ActiveChartMetric == ChartMetric.BlockerDesense;
        bool isEvmMode = _app.ActiveChartMetric == ChartMetric.ModulationEvm;
        bool canShowRail = _app.ActiveChartMetric != ChartMetric.BottleneckRank;
        CurveRailToggleBtn.Visibility = canShowRail ? Visibility.Visible : Visibility.Collapsed;
        bool showCurvePanel = canShowRail && _curveRailOpen;
        CurvePanelCard.Visibility = showCurvePanel ? Visibility.Visible : Visibility.Collapsed;
        CurveRailContent.Visibility = (!isBlockerMode && !isEvmMode) ? Visibility.Visible : Visibility.Collapsed;
        BlockerRailPanel.Visibility = isBlockerMode ? Visibility.Visible : Visibility.Collapsed;
        EvmRailPanel.Visibility = isEvmMode ? Visibility.Visible : Visibility.Collapsed;
        CurvePanelCol.Width = showCurvePanel ? new GridLength(272) : new GridLength(0);
        CurvePanelGap.Width = showCurvePanel ? new GridLength(10) : new GridLength(0);
        CurveRailToggleBtn.Style = (Style)FindResource(_curveRailOpen ? "CompactActivePillButton" : "CompactPillButton");
        CascadePresetBar.Visibility = _app.ActiveChartMetric == ChartMetric.CascadeCurves ? Visibility.Visible : Visibility.Collapsed;

        _syncing = true;
        ShowValuesCheck.IsChecked = _app.PlotsShowPointValues;
        int pinUnitIdx = _app.PlotsPinUnit switch { PowerPlotUnit.Dbw => 1, PowerPlotUnit.Dbuv => 2, _ => 0 };
        if (PinUnitCombo.SelectedIndex != pinUnitIdx) PinUnitCombo.SelectedIndex = pinUnitIdx;
        FreqUnitTag.Text = _app.PlotsFreqUnit == FreqDisplayUnit.Ghz ? "GHz" : "MHz";

        if (!PinStartBox.IsKeyboardFocused) { PinStartBox.Text = FormatPinInput(_app.PinSweepStartDbm, _app.PlotsPinUnit, z0); PinStartBox.Tag = null; _pinStartDirty = false; }
        if (!PinStopBox.IsKeyboardFocused) { PinStopBox.Text = FormatPinInput(_app.PinSweepStopDbm, _app.PlotsPinUnit, z0); PinStopBox.Tag = null; _pinStopDirty = false; }
        if (!FreqStartBox.IsKeyboardFocused) { FreqStartBox.Text = FormatFreqInput(_app.FreqSweepStartMhz, _app.PlotsFreqUnit); FreqStartBox.Tag = null; _freqStartDirty = false; }
        if (!FreqStopBox.IsKeyboardFocused) { FreqStopBox.Text = FormatFreqInput(_app.FreqSweepStopMhz, _app.PlotsFreqUnit); FreqStopBox.Tag = null; _freqStopDirty = false; }
        if (!AgcMaxBox.IsKeyboardFocused) { AgcMaxBox.Text = _app.AgcMaxAttenDb.ToString("0.##", CultureInfo.InvariantCulture); AgcMaxBox.Tag = null; }
        _syncing = false;

        var stageLabels = eval.Stages.Select(st => $"S{st.Index} {st.Name}").ToList();
        var redSpec = Color.FromRgb(0xDC, 0x26, 0x26);
        var greenSpec = Color.FromRgb(0x05, 0x96, 0x69);
        var warnAmber = Color.FromRgb(0xD9, 0x77, 0x06);
        bool showVals = _app.PlotsShowPointValues;

        List<ChartStageAxisItem> BuildStageAxisItems(HashSet<int>? compressedSet = null, HashSet<int>? nearSet = null)
        {
            var items = new List<ChartStageAxisItem>(eval.Stages.Count);
            for (int i = 0; i < eval.Stages.Count; i++)
            {
                var st = eval.Stages[i];
                int sfbVisActive = (st.Kind == StageKind.SwitchFilterBank && !st.SfbAllDisabled && i < _app.Project.Stages.Count)
                    ? (_app.Project.Stages[i].FilterBank ?? FilterBankSpec.DefaultBroadband4Band())
                        .GetVisualSlotIndex(st.ActiveSfbChannelIndex, Math.Max(st.SfbEnabledChannels, 1))
                    : -1;
                bool isComp = compressedSet != null && compressedSet.Contains(i);
                var status = compressedSet != null
                    ? (isComp || st.SfbAllDisabled ? LevelStatus.Overloaded
                        : (nearSet != null && nearSet.Contains(i) ? LevelStatus.NearCompression : LevelStatus.Normal))
                    : st.Status;
                items.Add(new ChartStageAxisItem
                {
                    ShortLabel = $"S{st.Index}",
                    Kind = st.Kind,
                    FilterType = st.EffectiveFilterType,
                    SplitterType = st.EffectiveSplitterType,
                    SwitchType = st.EffectiveSwitchType,
                    AttenuatorType = st.EffectiveAttenuatorType,
                    SfbBranchCount = st.Kind == StageKind.SwitchFilterBank ? st.SfbEnabledChannels : 3,
                    SfbActiveBranch = st.Kind == StageKind.SwitchFilterBank ? sfbVisActive : 1,
                    Bypassed = st.Bypassed,
                    Status = status,
                    Compressed = isComp
                });
            }
            return items;
        }

        ChartCanvas.SelectedStageIndex = _app.SelectedStageIndex;
        ChartCanvas.CalloutContextKey = _app.ActiveChartMetric.ToString();
        switch (_app.ActiveChartMetric)
        {
            case ChartMetric.CascadeCurves:
                RenderCascadeCurves(eval, s, cfg, z0, stageLabels, showVals, redSpec, greenSpec, warnAmber, BuildStageAxisItems);
                break;

            case ChartMetric.BottleneckRank:
                ChartCanvas.SetGroupedBarChart(
                    isTx ? Pick("逐级 NF 与 OIP3 贡献度（归一化 100%）", "Stage NF & OIP3 Contributions (Normalized 100%)")
                         : Pick("逐级 NF 与 IIP3 贡献度（归一化 100%）", "Stage NF & IIP3 Contributions (Normalized 100%)"),
                    "%",
                    eval.Stages.Select(st => new BarCategoryItem
                    {
                        Label = $"S{st.Index}",
                        SubLabel = $"{st.Name} ({st.PartNumber})",
                        ValueA = st.NfContributionPct,
                        ValueB = st.Iip3ContributionPct
                    }).ToList(),
                    Pick("噪声系数贡献度 (%)", "NF Contribution (%)"), Color.FromRgb(0x02, 0x84, 0xC7),
                    Pick("三阶交调贡献度 (%)", "IMD3 Contribution (%)"), warnAmber,
                    showPointValues: showVals,
                    stageAxisItems: BuildStageAxisItems());
                var topNf = eval.Stages.OrderByDescending(x => x.NfContributionPct).FirstOrDefault();
                var topI3 = eval.Stages.OrderByDescending(x => x.Iip3ContributionPct).FirstOrDefault();
                InsightText.Text =
                    Pick($"主噪声级 {(topNf != null ? $"S{topNf.Index} {topNf.Name} ({topNf.NfContributionPct:F1}%)" : "—")}   |   主交调级 {(topI3 != null ? $"S{topI3.Index} {topI3.Name} ({topI3.Iip3ContributionPct:F1}%)" : "—")}",
                         $"Top NF {(topNf != null ? $"S{topNf.Index} {topNf.Name} ({topNf.NfContributionPct:F1}%)" : "—")}   |   Top IMD3 {(topI3 != null ? $"S{topI3.Index} {topI3.Name} ({topI3.Iip3ContributionPct:F1}%)" : "—")}");
                InsightBannerBorder.Visibility = Visibility.Visible;
                break;

            case ChartMetric.PinSweep:
                RenderPinSweep(s, cfg, z0, showVals, redSpec, greenSpec);
                break;

            case ChartMetric.FreqSweep:
                RenderFreqSweep(cfg, z0, showVals, redSpec);
                break;

            case ChartMetric.AgcSweep:
                RenderAgcSweep(eval, s, cfg, z0, showVals, redSpec);
                break;

            case ChartMetric.BlockerDesense:
                RenderBlockerAnalysis(eval, stageLabels, showVals, redSpec, warnAmber, BuildStageAxisItems);
                break;

            case ChartMetric.ModulationEvm:
                RenderModulationEvm(eval, stageLabels, showVals, redSpec, greenSpec, warnAmber, BuildStageAxisItems);
                break;
        }
        InsightText.ToolTip = InsightText.Text;
    }

    private void ApplyCascadePreset(params string[] keys)
    {
        var set = new HashSet<string>(keys);
        foreach (var opt in _app.CascadeCurveOptions)
        {
            opt.Enabled = set.Contains(opt.Key);
            if (opt.Enabled)
                opt.UnitIndex = 0;
        }
        Refresh();
    }

    private void PresetLevel_Click(object s, RoutedEventArgs e) => ApplyCascadePreset("pout", "cum_op1");
    private void PresetGainNf_Click(object s, RoutedEventArgs e) => ApplyCascadePreset("cum_gain", "cum_nf");
    private void PresetLinearity_Click(object s, RoutedEventArgs e) => ApplyCascadePreset("cum_oip3", "cum_iip3", "cum_op1");
    private void PresetOverview_Click(object s, RoutedEventArgs e) => ApplyCascadePreset("pout", "cum_op1", "cum_gain", "cum_nf");

    private void ResetCurves_Click(object sender, RoutedEventArgs e)
    {
        var activeList = GetActiveCurveOptions();
        if (activeList == null) return;
        var defaults = _app.ActiveChartMetric switch
        {
            ChartMetric.CascadeCurves => PlotAxisResolver.CreateDefaultCascadeCurves(),
            ChartMetric.PinSweep => PlotAxisResolver.CreateDefaultPinSweepCurves(),
            ChartMetric.FreqSweep => PlotAxisResolver.CreateDefaultFreqSweepCurves(),
            ChartMetric.AgcSweep => PlotAxisResolver.CreateDefaultAgcSweepCurves(),
            _ => null
        };
        if (defaults == null) return;
        for (int i = 0; i < Math.Min(activeList.Count, defaults.Count); i++)
        {
            activeList[i].Enabled = defaults[i].Enabled;
            activeList[i].UnitIndex = defaults[i].UnitIndex;
        }
        Refresh();
    }

    private void ShowValues_Click(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _app.PlotsShowPointValues = ShowValuesCheck.IsChecked == true;
        Refresh();
    }

    private void ModeCascade_Click(object s, RoutedEventArgs e) { if (_app.ActiveChartMetric != ChartMetric.CascadeCurves) { _app.ActiveChartMetric = ChartMetric.CascadeCurves; Refresh(); } }
    private void ModeBottle_Click(object s, RoutedEventArgs e) { if (_app.ActiveChartMetric != ChartMetric.BottleneckRank) { _app.ActiveChartMetric = ChartMetric.BottleneckRank; Refresh(); } }
    private void ModePinSweep_Click(object s, RoutedEventArgs e) { if (_app.ActiveChartMetric != ChartMetric.PinSweep) { _app.ActiveChartMetric = ChartMetric.PinSweep; Refresh(); } }
    private void ModeFreqSweep_Click(object s, RoutedEventArgs e) { if (_app.ActiveChartMetric != ChartMetric.FreqSweep) { _app.ActiveChartMetric = ChartMetric.FreqSweep; Refresh(); } }
    private void ModeAgcSweep_Click(object s, RoutedEventArgs e) { if (_app.ActiveChartMetric != ChartMetric.AgcSweep) { _app.ActiveChartMetric = ChartMetric.AgcSweep; Refresh(); } }

    private void PinUnit_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        var next = PinUnitCombo.SelectedIndex switch { 1 => PowerPlotUnit.Dbw, 2 => PowerPlotUnit.Dbuv, _ => PowerPlotUnit.Dbm };
        if (_app.PlotsPinUnit != next)
        {
            _app.PlotsPinUnit = next;
            double z0 = _app.Project.Config.PlotImpedanceOhm();
            _syncing = true;
            PinStartBox.Text = FormatPinInput(_app.PinSweepStartDbm, next, z0);
            PinStopBox.Text = FormatPinInput(_app.PinSweepStopDbm, next, z0);
            _syncing = false;
            Refresh();
        }
    }

    private void PinRange_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        if (ReferenceEquals(sender, PinStartBox)) _pinStartDirty = true;
        if (ReferenceEquals(sender, PinStopBox)) _pinStopDirty = true;
        double z0 = _app.Project.Config.PlotImpedanceOhm();
        bool ok1 = !_pinStartDirty || (double.TryParse(PinStartBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double raw1) && double.IsFinite(raw1));
        bool ok2 = !_pinStopDirty || (double.TryParse(PinStopBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double raw2) && double.IsFinite(raw2));
        double parsed1 = _pinStartDirty && double.TryParse(PinStartBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double r1) && double.IsFinite(r1)
            ? RfUnits.ToDbm(r1, _app.PlotsPinUnit, z0) : _app.PinSweepStartDbm;
        double parsed2 = _pinStopDirty && double.TryParse(PinStopBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double r2) && double.IsFinite(r2)
            ? RfUnits.ToDbm(r2, _app.PlotsPinUnit, z0) : _app.PinSweepStopDbm;
        bool inRange1 = ok1 && parsed1 >= -200.0 && parsed1 <= 100.0;
        bool inRange2 = ok2 && parsed2 >= -200.0 && parsed2 <= 100.0;
        bool orderOk = inRange1 && inRange2 && parsed1 < parsed2;
        PinStartBox.Tag = (!inRange1 || (inRange2 && parsed1 >= parsed2)) ? "Invalid" : null;
        PinStopBox.Tag = (!inRange2 || (inRange1 && parsed1 >= parsed2)) ? "Invalid" : null;
        if (!orderOk) return;

        bool changed = false;
        if (_pinStartDirty && Math.Abs(parsed1 - _app.PinSweepStartDbm) > 1e-6) { _app.PinSweepStartDbm = parsed1; changed = true; }
        if (_pinStopDirty && Math.Abs(parsed2 - _app.PinSweepStopDbm) > 1e-6) { _app.PinSweepStopDbm = parsed2; changed = true; }
        _pinStartDirty = false;
        _pinStopDirty = false;
        if (changed)
        {
            _app.MarkAnalysisSettingsChanged();
            bool interactiveTyping = (sender as TextBox)?.IsKeyboardFocused == true;
            if (interactiveTyping)
            {
                _freqDebounceTimer.Stop();
                _freqDebounceTimer.Start();
            }
            else
            {
                _freqDebounceTimer.Stop();
                Refresh();
            }
        }
    }

    private void PinRange_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        // Allow moving directly between Start and Stop boxes to finish entering a non-overlapping range
        if (ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, PinStartBox)
            || ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, PinStopBox))
            return;
        double z0 = _app.Project.Config.PlotImpedanceOhm();
        _syncing = true;
        PinStartBox.Text = FormatPinInput(_app.PinSweepStartDbm, _app.PlotsPinUnit, z0);
        PinStopBox.Text = FormatPinInput(_app.PinSweepStopDbm, _app.PlotsPinUnit, z0);
        PinStartBox.Tag = null;
        PinStopBox.Tag = null;
        _pinStartDirty = false;
        _pinStopDirty = false;
        _syncing = false;
    }

    private void FreqRange_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        if (ReferenceEquals(sender, FreqStartBox)) _freqStartDirty = true;
        if (ReferenceEquals(sender, FreqStopBox)) _freqStopDirty = true;
        bool defGhz = _app.PlotsFreqUnit == FreqDisplayUnit.Ghz;
        bool ok1 = !_freqStartDirty || (RFPlanner.Core.Storage.FreqRangeParser.TryParseSingleFreqMhz(FreqStartBox.Text.Trim(), out double f1Parsed, defGhz) && f1Parsed > 0 && double.IsFinite(f1Parsed));
        double f1 = _freqStartDirty && RFPlanner.Core.Storage.FreqRangeParser.TryParseSingleFreqMhz(FreqStartBox.Text.Trim(), out double f1Val, defGhz) ? f1Val : _app.FreqSweepStartMhz;
        bool ok2 = !_freqStopDirty || (RFPlanner.Core.Storage.FreqRangeParser.TryParseSingleFreqMhz(FreqStopBox.Text.Trim(), out double f2Parsed, defGhz) && f2Parsed > 0 && double.IsFinite(f2Parsed));
        double f2 = _freqStopDirty && RFPlanner.Core.Storage.FreqRangeParser.TryParseSingleFreqMhz(FreqStopBox.Text.Trim(), out double f2Val, defGhz) ? f2Val : _app.FreqSweepStopMhz;
        double eff1 = _freqStartDirty ? f1 : _app.FreqSweepStartMhz;
        double eff2 = _freqStopDirty ? f2 : _app.FreqSweepStopMhz;
        bool orderOk = ok1 && ok2 && eff1 < eff2;
        FreqStartBox.Tag = (!ok1 || (ok2 && eff1 >= eff2)) ? "Invalid" : null;
        FreqStopBox.Tag = (!ok2 || (ok1 && eff1 >= eff2)) ? "Invalid" : null;
        if (!orderOk) return;

        bool changed = false;
        if (_freqStartDirty)
        {
            if (Math.Abs(f1 - _app.FreqSweepStartMhz) > 1e-9) { _app.FreqSweepStartMhz = f1; changed = true; }
            _freqStartDirty = false;
        }
        if (_freqStopDirty)
        {
            if (Math.Abs(f2 - _app.FreqSweepStopMhz) > 1e-9) { _app.FreqSweepStopMhz = f2; changed = true; }
            _freqStopDirty = false;
        }
        if (changed)
        {
            _app.MarkAnalysisSettingsChanged();
            bool interactiveTyping = (sender as TextBox)?.IsKeyboardFocused == true;
            if (interactiveTyping)
            {
                _freqDebounceTimer.Stop();
                _freqDebounceTimer.Start();
            }
            else
            {
                _freqDebounceTimer.Stop();
                Refresh();
            }
        }
    }

    private void CommitFreqRangeRefresh()
    {
        _freqDebounceTimer.Stop();
        Refresh();
    }

    private void FreqRange_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            CommitFreqRangeRefresh();
            e.Handled = true;
        }
    }

    private void ToggleFreqTxMode_Click(object sender, RoutedEventArgs e)
    {
        _app.FreqSweepTxOutputBand = !_app.FreqSweepTxOutputBand;
        Refresh();
    }

    private void ToggleFreqSfbMode_Click(object sender, RoutedEventArgs e)
    {
        _app.FreqSweepAutoTrackFilterBanks = !_app.FreqSweepAutoTrackFilterBanks;
        Refresh();
    }

    private void UseProjectRange_Click(object sender, RoutedEventArgs e)
    {
        var cfg = _app.Project.Config;
        if (_app.ActiveChartMetric == ChartMetric.FreqSweep &&
            cfg.WorkFrequencyStartMhz is double start && cfg.WorkFrequencyStopMhz is double stop)
        {
            _app.FreqSweepStartMhz = start;
            _app.FreqSweepStopMhz = stop;
        }
        else if (_app.ActiveChartMetric == ChartMetric.PinSweep &&
            cfg.MinInputPowerDbm is double min && cfg.MaxInputPowerDbm is double max)
        {
            _app.PinSweepStartDbm = min;
            _app.PinSweepStopDbm = max;
        }
        else return;
        _app.MarkAnalysisSettingsChanged();
        Refresh();
    }

    private void FreqRange_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        if (ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, FreqStartBox)
            || ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, FreqStopBox))
            return;
        bool hadPending = _freqDebounceTimer.IsEnabled;
        _freqDebounceTimer.Stop();
        _freqStartDirty = false;
        _freqStopDirty = false;
        _syncing = true;
        FreqStartBox.Text = FormatFreqInput(_app.FreqSweepStartMhz, _app.PlotsFreqUnit);
        FreqStopBox.Text = FormatFreqInput(_app.FreqSweepStopMhz, _app.PlotsFreqUnit);
        FreqStartBox.Tag = null;
        FreqStopBox.Tag = null;
        _syncing = false;
        if (hadPending) Refresh();
    }

    private void AgcRange_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        bool ok = double.TryParse(AgcMaxBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double m) && double.IsFinite(m) && m >= 1.0 && m <= 90.0;
        AgcMaxBox.Tag = ok ? null : "Invalid";
        if (ok && Math.Abs(m - _app.AgcMaxAttenDb) > 1e-6)
        {
            _app.AgcMaxAttenDb = m;
            _app.MarkAnalysisSettingsChanged();
            Refresh();
        }
    }

    private void AgcRange_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        if (AgcMaxBox.Tag != null)
        {
            _syncing = true;
            AgcMaxBox.Text = _app.AgcMaxAttenDb.ToString("0.##", CultureInfo.InvariantCulture);
            AgcMaxBox.Tag = null;
            _syncing = false;
        }
    }

    private void ToggleCurveRail_Click(object s, RoutedEventArgs e)
    {
        _curveRailOpen = !_curveRailOpen;
        Refresh();
    }

    private void ExportChart_Click(object s, RoutedEventArgs e)
    {
        if (s is FrameworkElement fe) ChartCanvas.OpenExportMenu(fe);
    }

    private void AgcStage_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        int idx = AgcStageCombo.SelectedIndex;
        if (idx >= 0 && idx < _agcCandidateIndices.Count)
        {
            int targetStage = _agcCandidateIndices[idx];
            if (_app.AgcStageIdx != targetStage)
            {
                _app.AgcStageIdx = targetStage;
                _app.MarkAnalysisSettingsChanged();
                Refresh();
            }
        }
    }
}
