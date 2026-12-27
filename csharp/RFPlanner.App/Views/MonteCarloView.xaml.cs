using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class MonteCarloView : UserControl
{
    private readonly AppController _app;
    private bool _syncing = true;
    private int _mcViewTab; // 0=Hist+Tornado, 1=CDF, 2=Tornado Full

    public MonteCarloView(AppController app, bool initialRefresh = true)
    {
        _app = app;
        InitializeComponent();
        _app.RegisterChartCalloutSync("mc_hist", () => HistChart.ExportPinnedCallouts("mc_hist"), HistChart.ImportPinnedCallouts);
        HistChart.PinnedCalloutsChanged += _app.NotifyChartCalloutsMutated;
        _app.RegisterChartCalloutSync("mc_tornado", () => TornadoChart.ExportPinnedCallouts("mc_tornado"), TornadoChart.ImportPinnedCallouts);
        TornadoChart.PinnedCalloutsChanged += _app.NotifyChartCalloutsMutated;
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        _syncing = false;
        if (initialRefresh) Refresh();
    }

    private void OnThemeChanged(AppThemeMode _)
    {
        if (IsVisible) Refresh();
    }

    private void UpdateStalePill()
    {
        bool hasResult = _app.McResult != null;
        McStaleChipBtn.Visibility = hasResult && _app.McDirty ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Refresh()
    {
        bool isTx = _app.Project.Config.Direction == ChainDirection.Transmit;
        // P0-09: When not using temporary override, mirror global project targets strictly read-only!
        bool useTemp = _app.McUseTempTargets;
        if (!useTemp)
        {
            _app.McConfig.TargetMinGainDb = _app.Project.Config.TargetMinGainDb;
            _app.McConfig.TargetMaxNfDb = _app.Project.Config.TargetMaxNfDb;
            _app.McConfig.TargetMinIip3Dbm = _app.Project.Config.TargetMinIip3Dbm;
            _app.McConfig.TargetMinOip3Dbm = _app.Project.Config.TargetMinOip3Dbm;
            _app.McConfig.TargetMinPoutDbm = _app.Project.Config.TargetMinPoutDbm;
            _app.McConfig.TargetMinOp1dbDbm = _app.Project.Config.TargetMinOp1dbDbm;
        }

        UpdateStalePill();
        var segAct = (Style)FindResource("SegmentedBtnActive");
        var segNorm = (Style)FindResource("SegmentedBtn");
        BtnGauss.Style = _app.McConfig.Distribution == McDistribution.Gaussian ? segAct : segNorm;
        BtnUnif.Style = _app.McConfig.Distribution == McDistribution.Uniform ? segAct : segNorm;
        Btn1k.Style = _app.McConfig.Iterations == 1000 ? segAct : segNorm;
        Btn3k.Style = _app.McConfig.Iterations == 3000 ? segAct : segNorm;
        Btn5k.Style = _app.McConfig.Iterations == 5000 ? segAct : segNorm;
        BtnMcG.Style = _app.ActiveMcMetric == McMetric.Gain ? segAct : segNorm;
        BtnMcNf.Style = _app.ActiveMcMetric == McMetric.Nf ? segAct : segNorm;
        BtnMcI3.Style = _app.ActiveMcMetric == McMetric.Iip3 ? segAct : segNorm;
        BtnMcI3.Content = isTx ? "OIP3" : "IIP3";
        TgtIp3Lbl.Text = isTx ? "OIP3 ≥" : "IIP3 ≥";
        TgtPoutPanel.Visibility = isTx ? Visibility.Visible : Visibility.Collapsed;

        _syncing = true;
        McTempTargetCheck.IsChecked = useTemp;
        McTempTargetStrip.Visibility = useTemp ? Visibility.Visible : Visibility.Collapsed;

        SetIfDiff(TgtGainBox, _app.McConfig.TargetMinGainDb?.ToString("0.###", CultureInfo.InvariantCulture) ?? "");
        SetIfDiff(TgtNfBox, _app.McConfig.TargetMaxNfDb?.ToString("0.###", CultureInfo.InvariantCulture) ?? "");
        double? ip3CfgTarget = isTx ? _app.McConfig.TargetMinOip3Dbm : _app.McConfig.TargetMinIip3Dbm;
        SetIfDiff(TgtIip3Box, ip3CfgTarget?.ToString("0.###", CultureInfo.InvariantCulture) ?? "");
        SetIfDiff(TgtPoutBox, _app.McConfig.TargetMinPoutDbm?.ToString("0.###", CultureInfo.InvariantCulture) ?? "");
        SetIfDiff(TgtOp1Box, _app.McConfig.TargetMinOp1dbDbm?.ToString("0.###", CultureInfo.InvariantCulture) ?? "");
        SetIfDiff(McSeedBox, _app.McConfig.Seed.ToString(CultureInfo.InvariantCulture));
        _syncing = false;

        var mc = _app.McResult;
        if (mc == null)
        {
            // R2-P1-19: Collapse KPI strip when McResult == null so Empty State stands clean without 5 empty dashes
            McKpiBar.Visibility = Visibility.Collapsed;
            McChartsGrid.Visibility = Visibility.Collapsed;
            McEmptyPanel.Visibility = Visibility.Visible;
            return;
        }

        McKpiBar.Visibility = Visibility.Visible;
        McEmptyPanel.Visibility = Visibility.Collapsed;
        McChartsGrid.Visibility = Visibility.Visible;

        var stats = _app.ActiveMcMetric switch
        {
            McMetric.Gain => mc.Gain,
            McMetric.Nf => mc.Nf,
            _ => isTx ? mc.Oip3 : mc.Iip3
        };
        string unit = _app.ActiveMcMetric == McMetric.Iip3 ? "dBm" : "dB";
        double? snapMinGain = mc.TargetMinGainDb;
        double? snapMaxNf = mc.TargetMaxNfDb;
        double? snapMinIp3 = isTx ? mc.TargetMinOip3Dbm : mc.TargetMinIip3Dbm;
        double ip3YieldPct = isTx ? mc.Oip3YieldPct : mc.Iip3YieldPct;
        string ip3Name = isTx ? "OIP3" : "IIP3";
        double? tgt = _app.ActiveMcMetric switch
        {
            McMetric.Gain => snapMinGain,
            McMetric.Nf => snapMaxNf,
            _ => snapMinIp3
        };

        McYieldVal.Text = $"{mc.YieldPct:F1} %";
        McYieldVal.SetResourceReference(TextBlock.ForegroundProperty, mc.YieldPct >= 95 ? "SuccessTextBrush" : mc.YieldPct >= 80 ? "WarningTextBrush" : "DangerTextBrush");
        var subParts = new List<string> { $"{mc.PassCount}/{mc.Iterations}" };
        if (snapMinGain.HasValue) subParts.Add($"G {mc.GainYieldPct:F0}%");
        if (snapMaxNf.HasValue) subParts.Add($"NF {mc.NfYieldPct:F0}%");
        bool isConfirmedLinearPassive = mc.IsConfirmedLinearPassive;
        bool isEmptyChain = mc.IsEmptyChain;
        if (snapMinIp3.HasValue)
            subParts.Add(mc.HasIncompleteOip3
                ? Pick($"{ip3Name} {ip3YieldPct:F0}% (缺OIP3)", $"{ip3Name} {ip3YieldPct:F0}% (No OIP3)")
                : mc.Iip3Available
                    ? $"{ip3Name} {ip3YieldPct:F0}%"
                    : isConfirmedLinearPassive
                        ? Pick($"{ip3Name} {ip3YieldPct:F0}% (无源)", $"{ip3Name} {ip3YieldPct:F0}% (Passive)")
                        : Pick($"{ip3Name} 空链路", $"{ip3Name} Empty"));
        if (mc.TargetMinPoutDbm.HasValue)
            subParts.Add($"Pout {mc.PoutYieldPct:F0}%");
        if (mc.TargetMinOp1dbDbm.HasValue)
            subParts.Add(mc.HasIncompleteOp1db
                ? Pick($"OP1dB {mc.Op1dbYieldPct:F0}% (缺OP1dB)", $"OP1dB {mc.Op1dbYieldPct:F0}% (No OP1dB)")
                : $"OP1dB {mc.Op1dbYieldPct:F0}%");
        McYieldSub.Text = string.Join(" · ", subParts);
        string gainTipText = snapMinGain.HasValue ? $"{mc.GainYieldPct:F1}%" : Pick("不限（未设门限）", "No limit");
        string nfTipText = snapMaxNf.HasValue ? $"{mc.NfYieldPct:F1}%" : Pick("不限（未设门限）", "No limit");
        string ip3TipText = !snapMinIp3.HasValue
            ? (mc.HasIncompleteOip3 ? Pick("不限（未设门限，含缺 OIP3 级）", "No limit (missing OIP3)") : Pick("不限（未设门限）", "No limit"))
            : mc.HasIncompleteOip3
                ? Pick($"{ip3YieldPct:F1}%（存在未填 OIP3 的有源/限幅级）", $"{ip3YieldPct:F1}% (some active/limiter stages missing OIP3)")
                : mc.Iip3Available
                    ? $"{ip3YieldPct:F1}%"
                    : isConfirmedLinearPassive
                        ? Pick($"{ip3YieldPct:F1}%（纯无源/直通线性达标）", $"{ip3YieldPct:F1}% (linear passive pass)")
                        : Pick("不适用（空链路）", "N/A (empty chain)");
        string poutTipLine = mc.TargetMinPoutDbm.HasValue
            ? Pick($"\n• 输出功率达标率：{mc.PoutYieldPct:F1}%", $"\n• Pout Yield: {mc.PoutYieldPct:F1}%")
            : "";
        string op1TipLine = mc.TargetMinOp1dbDbm.HasValue
            ? (mc.HasIncompleteOp1db
                ? Pick($"\n• OP1dB 达标率：{mc.Op1dbYieldPct:F1}%（存在未填 OP1dB 的有源/限幅级）", $"\n• OP1dB Yield: {mc.Op1dbYieldPct:F1}% (some active/limiter stages missing OP1dB)")
                : Pick($"\n• OP1dB 达标率：{mc.Op1dbYieldPct:F1}%", $"\n• OP1dB Yield: {mc.Op1dbYieldPct:F1}%"))
            : "";
        string yieldTip = Pick(
            $"联合良率 {mc.YieldPct:F2}%（{mc.PassCount}/{mc.Iterations} 次达标，耗时 {mc.ElapsedMs:F0} ms）\n• 增益达标率：{gainTipText}\n• 噪声系数达标率：{nfTipText}\n• {ip3Name} 达标率：{ip3TipText}{poutTipLine}{op1TipLine}",
            $"Joint Yield {mc.YieldPct:F2}% ({mc.PassCount}/{mc.Iterations} passed in {mc.ElapsedMs:F0} ms)\n• Gain Yield: {gainTipText}\n• NF Yield: {nfTipText}\n• {ip3Name} Yield: {ip3TipText}{poutTipLine}{op1TipLine}");
        McYieldVal.ToolTip = yieldTip;
        McYieldSub.ToolTip = yieldTip;

        bool isIip3Metric = _app.ActiveMcMetric == McMetric.Iip3;
        bool showDash = isIip3Metric && !mc.Iip3Available;
        bool incompleteIip3View = isIip3Metric && mc.HasIncompleteOip3;
        McMeanVal.Text = showDash
            ? (mc.HasIncompleteOip3 ? Pick("未知（缺 OIP3）", "Unknown (No OIP3)") : isEmptyChain ? Pick("—（空链路）", "— (Empty)") : Pick("—（理想线性）", "— (Linear)"))
            : (incompleteIip3View ? $"{stats.Mean:F2} ± {stats.StdDev:F2} {unit}*" : $"{stats.Mean:F2} ± {stats.StdDev:F2} {unit}");
        McMeanSub.Text = showDash
            ? (mc.HasIncompleteOip3 ? Pick("有源/限幅级未填 OIP3", "Active/limiter missing OIP3") : isEmptyChain ? Pick("当前链路无器件", "No stages in chain") : Pick("纯无源/直通线性链路", "Pure passive/thru linear chain"))
            : (incompleteIip3View ? Pick($"局部标称 {stats.Nominal:F2} {unit}（缺 OIP3）", $"Partial Nom {stats.Nominal:F2} {unit} (No OIP3)") : Pick($"标称 {stats.Nominal:F2} {unit}", $"Nom {stats.Nominal:F2} {unit}"));

        // Process capability Cpk from MonteCarloEngine (single source of truth)
        if (!showDash && stats.Cpk is double cpk)
        {
            McCpkVal.Text = $"{cpk:F2}";
            McCpkVal.SetResourceReference(TextBlock.ForegroundProperty, cpk >= 1.33 ? "SuccessTextBrush" : cpk >= 1.0 ? "WarningTextBrush" : "DangerTextBrush");
            McCpkSub.Text = cpk >= 1.33 ? Pick("≥1.33 达标", "≥1.33 Capable") : cpk >= 1.0 ? Pick("1.0~1.33 临界", "1.0–1.33 Marginal") : Pick("<1.0 不足", "<1.0 Low");
        }
        else
        {
            McCpkVal.Text = "—";
            McCpkVal.SetResourceReference(TextBlock.ForegroundProperty, incompleteIip3View ? "WarningTextBrush" : "TextMutedBrush");
            McCpkSub.Text = incompleteIip3View
                ? Pick("缺 OIP3", "No OIP3")
                : showDash
                    ? Pick("线性链路", "Linear")
                    : (tgt.HasValue ? Pick("方差为 0", "Zero Variance") : Pick("未设门限", "No Limit"));
        }

        McP5Val.Text = showDash ? "—" : $"{stats.P5:F2} ~ {stats.P95:F2} {unit}";
        McP50Sub.Text = showDash ? "" : $"P50 {stats.P50:F2} {unit}";
        McWcVal.Text = showDash ? "—" : $"{stats.WorstCaseLow:F2} ~ {stats.WorstCaseHigh:F2} {unit}";

        McTabHistBtn.Style = _mcViewTab == 0 ? segAct : segNorm;
        McTabCdfBtn.Style = _mcViewTab == 1 ? segAct : segNorm;

        McLeftCol.Width = _mcViewTab == 1 ? new GridLength(1, GridUnitType.Star) : new GridLength(1.25, GridUnitType.Star);
        McGapCol.Width = _mcViewTab == 0 ? new GridLength(10) : new GridLength(0);
        McRightCol.Width = _mcViewTab == 1 ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        McLeftCard.Visibility = Visibility.Visible;
        McRightCard.Visibility = _mcViewTab == 1 ? Visibility.Collapsed : Visibility.Visible;

        string metricTitle = _app.ActiveMcMetric switch
        {
            McMetric.Gain => Pick("总增益 (dB)", "Total Gain (dB)"),
            McMetric.Nf => Pick("级联 NF (dB)", "Cascade NF (dB)"),
            _ => isTx ? Pick("输出 OIP3 (dBm)", "Output OIP3 (dBm)") : Pick("系统 IIP3 (dBm)", "System IIP3 (dBm)")
        };

        HistChart.CalloutContextKey = $"{(_mcViewTab == 1 ? "cdf" : "hist")}:{_app.ActiveMcMetric}";
        TornadoChart.CalloutContextKey = _app.ActiveMcMetric.ToString();
        if (showDash)
        {
            HistChart.SetEmptyState(
                _mcViewTab == 1
                    ? Pick($"蒙特卡洛累积分布曲线 (CDF) — {metricTitle}", $"Monte Carlo CDF — {metricTitle}")
                    : Pick($"蒙特卡洛分布直方图 — {metricTitle}", $"Monte Carlo Histogram — {metricTitle}"),
                Pick($"当前链路无有效 OIP3 参数，无法统计 {ip3Name} 分布", $"No valid OIP3 data in chain to compute {ip3Name} distribution."));
            TornadoChart.SetEmptyState(
                Pick($"Tornado 关键敏感器件 Top 8（{metricTitle} 方差占比）", $"Top 8 Sensitivity Tornado ({metricTitle} Variance Share)"),
                Pick($"当前链路无有效 OIP3 参数，无法分解 {ip3Name} 敏感度", $"No valid OIP3 data in chain to compute {ip3Name} sensitivity."));
            return;
        }

        if (_mcViewTab == 1 && stats.CdfPoints.Count >= 2)
        {
            List<(double Value, double Pct)> cdfPts = stats.CdfPoints;
            bool zeroVariance = Math.Abs(stats.Max - stats.Min) <= 1e-9;
            if (zeroVariance)
            {
                // B-P2-03: Zero-variance empirical CDF is a strict vertical step at Nominal (sigma = 0), not a sloped triangle
                double pad = Math.Max(Math.Abs(stats.Nominal) * 0.005, 0.05);
                cdfPts =
                [
                    (stats.Nominal - pad, 0.0),
                    (stats.Nominal, 0.0),
                    (stats.Nominal, 100.0),
                    (stats.Nominal + pad, 100.0)
                ];
            }
            var cdfLabels = cdfPts.Select(p => p.Value.ToString("F2", CultureInfo.InvariantCulture)).ToList();
            var cdfTips = cdfPts.Select(p => Pick($"{p.Value:F2} {unit} (累积 {p.Pct:F0}%{(zeroVariance ? " · σ=0" : "")})", $"{p.Value:F2} {unit} (CDF {p.Pct:F0}%{(zeroVariance ? " · σ=0" : "")})")).ToList();
            var cdfSeries = new List<ChartSeries>
            {
                new()
                {
                    Name = Pick($"CDF 累积概率 ({metricTitle}{(zeroVariance ? " · σ=0" : "")})", $"Cumulative Probability ({metricTitle}{(zeroVariance ? " · σ=0" : "")})"),
                    Unit = "%",
                    Color = Color.FromRgb(0x02, 0x84, 0xC7),
                    StrokeWidth = 2.4,
                    FillArea = true,
                    Values = cdfPts.Select(p => (double?)p.Pct).ToList()
                }
            };
            var cdfRefs = new List<ChartReferenceLine>
            {
                new() { Label = Pick($"P50 中位数 ({stats.P50:F2} {unit})", $"P50 Median ({stats.P50:F2} {unit})"), Value = 50.0, Color = Color.FromRgb(0x64, 0x74, 0x8B) },
                new() { Label = $"P95 ({stats.P95:F2} {unit})", Value = 95.0, Color = Color.FromRgb(0x05, 0x96, 0x69) },
                new() { Label = $"P5 ({stats.P5:F2} {unit})", Value = 5.0, Color = Color.FromRgb(0xD9, 0x77, 0x06) }
            };
            HistChart.SetLineChart(Pick($"蒙特卡洛累积分布曲线 (CDF) — {metricTitle}", $"Monte Carlo CDF — {metricTitle}"), "%", cdfLabels, cdfSeries, cdfRefs,
                xAxisTitle: $"{metricTitle}", xTooltipLabels: cdfTips,
                yMinOverride: 0.0, yMaxOverride: 100.0, yStepOverride: 25.0);
        }
        else
        {
            HistChart.SetHistogram(Pick($"蒙特卡洛分布直方图 — {metricTitle}", $"Monte Carlo Histogram — {metricTitle}"), new HistogramData
            {
                Bins = stats.HistBins,
                Nominal = stats.Nominal,
                P5 = stats.P5,
                P95 = stats.P95,
                TargetLine = tgt,
                TargetIsUpperBound = _app.ActiveMcMetric == McMetric.Nf,
                Unit = unit
            });
        }

        var topSens = mc.Sensitivities
            .Select(s => (
                Label: $"S{s.StageIndex} {RFPlanner.Core.Localization.PresetTextLocalizer.Localize(s.StageName)}",
                Share: _app.ActiveMcMetric switch
                {
                    McMetric.Gain => s.GainSharePct,
                    McMetric.Nf => s.NfSharePct,
                    _ => isTx ? s.Oip3SharePct : s.Iip3SharePct
                }))
            .OrderByDescending(x => x.Share)
            .Take(8)
            .Select(x => new BarCategoryItem { Label = x.Label, ValueA = x.Share })
            .ToList();

        bool hasNonZeroSens = topSens.Any(x => x.ValueA > 1e-6);
        string tornadoTitle = Pick($"Tornado 敏感器件 Top 8（{metricTitle} 单因素敏感度估算占比）", $"Top 8 Sensitivity Tornado ({metricTitle} Single-Factor Est.)");
        if (topSens.Count == 0 || !hasNonZeroSens)
            TornadoChart.SetEmptyState(
                tornadoTitle,
                Pick("当前链路无有效容差贡献（全零容差或全部器件已旁路）", "No active tolerance contribution (zero tolerances or all stages bypassed)."));
        else
            TornadoChart.SetHorizontalBarChart(
                tornadoTitle,
                "%",
                topSens, _app.ActiveMcMetric == McMetric.Nf ? Color.FromRgb(0x05, 0x96, 0x69) : Color.FromRgb(0x02, 0x84, 0xC7));
    }

    private static void SetIfDiff(TextBox b, string v)
    {
        if (!b.IsKeyboardFocused)
        {
            if (b.Text != v) b.Text = v;
            b.Tag = null;
        }
    }

    private void McTempTarget_Click(object s, RoutedEventArgs e)
    {
        _app.McUseTempTargets = McTempTargetCheck.IsChecked == true;
        if (!_app.McUseTempTargets)
        {
            _app.McConfig.TargetMinGainDb = _app.Project.Config.TargetMinGainDb;
            _app.McConfig.TargetMaxNfDb = _app.Project.Config.TargetMaxNfDb;
            _app.McConfig.TargetMinIip3Dbm = _app.Project.Config.TargetMinIip3Dbm;
            _app.McConfig.TargetMinOip3Dbm = _app.Project.Config.TargetMinOip3Dbm;
            _app.McConfig.TargetMinPoutDbm = _app.Project.Config.TargetMinPoutDbm;
            _app.McConfig.TargetMinOp1dbDbm = _app.Project.Config.TargetMinOp1dbDbm;
            _app.McDirty = true;
        }
        _app.MarkAnalysisSettingsChanged();
        Refresh();
    }

    private void McTarget_Changed(object s, TextChangedEventArgs e)
    {
        if (_syncing || !_app.McUseTempTargets) return;
        static (bool Valid, double? Val) ParseOpt(TextBox b, double minVal, double maxVal)
        {
            if (string.IsNullOrWhiteSpace(b.Text)) { b.Tag = null; return (true, null); }
            if (double.TryParse(b.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                && double.IsFinite(v) && v >= minVal && v <= maxVal)
            {
                b.Tag = null;
                return (true, v);
            }
            b.Tag = "Invalid";
            return (false, null);
        }

        var (okG, gVal) = ParseOpt(TgtGainBox, -200.0, 200.0);
        var (okN, nVal) = ParseOpt(TgtNfBox, 0.0, 100.0);
        var (okI, iVal) = ParseOpt(TgtIip3Box, -150.0, 150.0);
        bool isTx = _app.Project.Config.Direction == ChainDirection.Transmit;
        var (okP, pVal) = isTx ? ParseOpt(TgtPoutBox, -150.0, 150.0) : (true, (double?)null);
        var (okOp1, op1Val) = ParseOpt(TgtOp1Box, -150.0, 150.0);
        if (!isTx) TgtPoutBox.Tag = null;

        // P0-09: Only update temporary MC targets; NEVER silently overwrite global Project.Config.Target*!
        // Commit each valid target independently so one malformed field does not discard edits in the other boxes.
        bool changed = false;
        if (okG && _app.McConfig.TargetMinGainDb != gVal) { _app.McConfig.TargetMinGainDb = gVal; changed = true; }
        if (okN && _app.McConfig.TargetMaxNfDb != nVal) { _app.McConfig.TargetMaxNfDb = nVal; changed = true; }
        if (okI)
        {
            if (isTx && _app.McConfig.TargetMinOip3Dbm != iVal) { _app.McConfig.TargetMinOip3Dbm = iVal; changed = true; }
            else if (!isTx && _app.McConfig.TargetMinIip3Dbm != iVal) { _app.McConfig.TargetMinIip3Dbm = iVal; changed = true; }
        }
        if (isTx && okP && _app.McConfig.TargetMinPoutDbm != pVal) { _app.McConfig.TargetMinPoutDbm = pVal; changed = true; }
        if (okOp1 && _app.McConfig.TargetMinOp1dbDbm != op1Val) { _app.McConfig.TargetMinOp1dbDbm = op1Val; changed = true; }
        if (changed)
        {
            _app.McDirty = true;
            _app.MarkAnalysisSettingsChanged();
            UpdateStalePill();
        }
    }

    private void SetMcDistribution(McDistribution dist)
    {
        if (_app.McConfig.Distribution != dist)
        {
            _app.McConfig.Distribution = dist;
            _app.McDirty = true;
            _app.MarkAnalysisSettingsChanged();
            Refresh();
        }
    }

    private void SetMcIterations(int iterations)
    {
        if (_app.McConfig.Iterations != iterations)
        {
            _app.McConfig.Iterations = iterations;
            _app.McDirty = true;
            _app.MarkAnalysisSettingsChanged();
            Refresh();
        }
    }

    private void McSeed_Changed(object s, TextChangedEventArgs e)
    {
        if (_syncing) return;
        if (ulong.TryParse((McSeedBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong seed) && seed > 0)
        {
            McSeedBox.Tag = null;
            if (_app.McConfig.Seed != seed)
            {
                _app.McConfig.Seed = seed;
                _app.McDirty = true;
                _app.MarkAnalysisSettingsChanged();
                UpdateStalePill();
            }
        }
        else McSeedBox.Tag = "Invalid";
    }

    private void ExportMc_Click(object s, RoutedEventArgs e)
    {
        if (s is not FrameworkElement fe) return;
        if (_mcViewTab == 1)
        {
            HistChart.OpenExportMenu(fe);
            return;
        }
        var menu = new ContextMenu { PlacementTarget = fe, Placement = PlacementMode.Bottom };
        var miHist = new MenuItem { Header = Pick("导出分布直方图…", "Export Distribution Histogram…") };
        miHist.Click += (_, _) => HistChart.OpenExportMenu(fe);
        var miTornado = new MenuItem { Header = Pick("导出敏感度 Tornado 图…", "Export Sensitivity Tornado…") };
        miTornado.Click += (_, _) => TornadoChart.OpenExportMenu(fe);
        menu.Items.Add(miHist);
        menu.Items.Add(miTornado);
        menu.IsOpen = true;
    }

    private void McTabHist_Click(object s, RoutedEventArgs e) { _mcViewTab = 0; Refresh(); }
    private void McTabCdf_Click(object s, RoutedEventArgs e) { _mcViewTab = 1; Refresh(); }
    private async void RunMc_Click(object s, RoutedEventArgs e)
    {
        bool isTx = _app.Project.Config.Direction == ChainDirection.Transmit;
        bool invalid = McSeedBox.Tag != null
            || (_app.McUseTempTargets && (TgtGainBox.Tag != null || TgtNfBox.Tag != null || TgtIip3Box.Tag != null || TgtOp1Box.Tag != null || (isTx && TgtPoutBox.Tag != null)));
        if (invalid)
        {
            _app.SetStatus(Pick("蒙特卡洛参数存在无效输入，请先修正标红字段后再运行仿真", "Invalid Monte Carlo input; fix highlighted fields before running."), StatusSeverity.Warning);
            _app.NotifyShellMeta();
            return;
        }
        RunMcBtn.IsEnabled = false;
        try { await _app.RunMonteCarloAsync(); }
        finally { RunMcBtn.IsEnabled = true; }
    }
    private void DistGauss_Click(object s, RoutedEventArgs e) => SetMcDistribution(McDistribution.Gaussian);
    private void DistUnif_Click(object s, RoutedEventArgs e) => SetMcDistribution(McDistribution.Uniform);
    private void Iter1k_Click(object s, RoutedEventArgs e) => SetMcIterations(1000);
    private void Iter3k_Click(object s, RoutedEventArgs e) => SetMcIterations(3000);
    private void Iter5k_Click(object s, RoutedEventArgs e) => SetMcIterations(5000);
    private void McG_Click(object s, RoutedEventArgs e) { _app.ActiveMcMetric = McMetric.Gain; Refresh(); }
    private void McNf_Click(object s, RoutedEventArgs e) { _app.ActiveMcMetric = McMetric.Nf; Refresh(); }
    private void McI3_Click(object s, RoutedEventArgs e) { _app.ActiveMcMetric = McMetric.Iip3; Refresh(); }
}
