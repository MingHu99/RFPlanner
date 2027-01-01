using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class SParamView : UserControl
{
    private readonly AppController _app;
    private bool _syncing = true;
    private string _lastSegmentSig = "";
    private ulong _lastSegDocLoadSeq = ulong.MaxValue;
    private string _lastActiveSegIdentity = "";
    private double _lastSegCenterMhz = double.NaN;
    private readonly List<Button> _segmentButtons = new();
    private (ulong ProjRev, ulong S2pRev, int SegIdx, UiLanguage Lang)? _lastS2pPanelKey;
    private int _spViewTab; // 0=Mag, 1=Smith, 2=Phase, 3=GroupDelay
    private bool _railOpen = true;
    private bool _userRailOverride;
    private bool _sweepStartDirty;
    private bool _sweepStopDirty;
    private readonly System.Windows.Threading.DispatcherTimer _sweepDebounceTimer;

    public SParamView(AppController app, bool initialRefresh = true)
    {
        _app = app;
        InitializeComponent();
        _sweepDebounceTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _sweepDebounceTimer.Tick += (_, _) =>
        {
            _sweepDebounceTimer.Stop();
            if (IsLoaded) Refresh();
        };
        Unloaded += (_, _) => _sweepDebounceTimer.Stop();
        SParamCurveSelector.SelectionChanged += () => Refresh();
        _app.RegisterChartCalloutSync("sparam", () => SParamChart.ExportPinnedCallouts("sparam"), SParamChart.ImportPinnedCallouts);
        SParamChart.PinnedCalloutsChanged += _app.NotifyChartCalloutsMutated;
        SweepStartBox.LostKeyboardFocus += SweepRange_LostFocus;
        SweepStopBox.LostKeyboardFocus += SweepRange_LostFocus;
        SweepStartBox.PreviewKeyDown += SweepRange_KeyDown;
        SweepStopBox.PreviewKeyDown += SweepRange_KeyDown;
        SizeChanged += (_, _) => ApplyResponsiveRail();
        _syncing = false;
        if (initialRefresh) Refresh();
    }

    private void ApplyResponsiveRail()
    {
        if (_userRailOverride || ActualWidth <= 200.0) return;
        bool shouldOpen = ActualWidth >= 860.0;
        if (shouldOpen == _railOpen) return;
        _railOpen = shouldOpen;
        SParamRailCol.Width = _railOpen ? new GridLength(286) : new GridLength(0);
        SParamRailGap.Width = _railOpen ? new GridLength(10) : new GridLength(0);
        SParamRailScroller.Visibility = _railOpen ? Visibility.Visible : Visibility.Collapsed;
        SParamRailToggleBtn.Style = (Style)FindResource(_railOpen ? "CompactActivePillButton" : "CompactPillButton");
    }

    private static string FormatSweepFreqNum(double mhz, FreqDisplayUnit unit, double spanMhz, int pointCount = 121)
    {
        double val = unit == FreqDisplayUnit.Ghz ? mhz * 0.001 : mhz;
        double span = unit == FreqDisplayUnit.Ghz ? spanMhz * 0.001 : spanMhz;
        double step = span / Math.Max(pointCount - 1, 1);
        int dec = step > 1e-12
            ? Math.Clamp((int)Math.Ceiling(-Math.Log10(step)) + 1, 0, 6)
            : (unit == FreqDisplayUnit.Ghz ? 3 : 1);
        return val.ToString($"F{dec}", CultureInfo.InvariantCulture);
    }

    private static string FormatSweepFreq(double mhz, FreqDisplayUnit unit, double spanMhz, int pointCount = 121) =>
        $"{FormatSweepFreqNum(mhz, unit, spanMhz, pointCount)} {(unit == FreqDisplayUnit.Ghz ? "GHz" : "MHz")}";

    private static string FormatFreqInput(double mhz, FreqDisplayUnit unit) =>
        unit == FreqDisplayUnit.Ghz
            ? (mhz * 0.001).ToString("0.######", CultureInfo.InvariantCulture)
            : mhz.ToString("0.######", CultureInfo.InvariantCulture);

    public void Refresh()
    {
        var eval = _app.GetCachedEval();
        var segs = SParamEngine.DetectSegments(_app.Project, eval);
        int clampedSegIdx = segs.Count > 0 ? Math.Clamp(_app.SParamSegmentIdx, 0, segs.Count - 1) : 0;
        SParamSegment? activeSeg = segs.Count > 0 ? segs[clampedSegIdx] : null;
        if (activeSeg != null)
        {
            string segId = $"{clampedSegIdx}|{string.Join(",", activeSeg.StageIndices.Select(i => i < _app.Project.Stages.Count ? _app.Project.Stages[i].Id : ""))}";
            bool sameDoc = _lastSegDocLoadSeq == _app.DocumentLoadSeq;
            bool idxChanged = clampedSegIdx != _app.SParamSegmentIdx;
            bool membershipChanged = sameDoc && !string.IsNullOrEmpty(_lastActiveSegIdentity) && _lastActiveSegIdentity != segId;
            bool centerMovedOutOfWindow = sameDoc && double.IsFinite(_lastSegCenterMhz)
                && Math.Abs(activeSeg.CenterFreqMhz - _lastSegCenterMhz) > 1e-4
                && (activeSeg.CenterFreqMhz < _app.SweepStartMhz - 1e-6 || activeSeg.CenterFreqMhz > _app.SweepStopMhz + 1e-6);
            if (idxChanged || membershipChanged || centerMovedOutOfWindow)
                _app.SyncSParamSegmentDefaults(clampedSegIdx);
            _lastSegDocLoadSeq = _app.DocumentLoadSeq;
            _lastActiveSegIdentity = segId;
            _lastSegCenterMhz = activeSeg.CenterFreqMhz;
        }
        else
        {
            _lastSegDocLoadSeq = _app.DocumentLoadSeq;
            _lastActiveSegIdentity = "";
            _lastSegCenterMhz = double.NaN;
        }

        var activeStyle = (Style)FindResource("PageTabBtnActive");
        var miniStyle = (Style)FindResource("PageTabBtn");

        // Segment buttons: rebuild only when segment list actually changes; swap styles in-place!
        string segSig = string.Join("|", segs.Select(s => $"{s.Label}:{CascadeEngine.FormatFreq(s.CenterFreqMhz)}"));
        if (_lastSegmentSig != segSig)
        {
            _lastSegmentSig = segSig;
            _segmentButtons.Clear();
            SegmentPanel.Children.Clear();
            for (int i = 0; i < segs.Count; i++)
            {
                int idx = i;
                var seg = segs[i];
                var btn = new Button
                {
                    Content = $"{seg.Label} ({CascadeEngine.FormatFreq(seg.CenterFreqMhz)})",
                    Style = idx == clampedSegIdx ? activeStyle : miniStyle,
                    Margin = new Thickness(0, 0, 5, 0)
                };
                btn.Click += (_, _) =>
                {
                    var previous = (_app.SParamSegmentIdx, _app.SweepStartMhz, _app.SweepStopMhz);
                    _app.SyncSParamSegmentDefaults(idx);
                    if (previous != (_app.SParamSegmentIdx, _app.SweepStartMhz, _app.SweepStopMhz))
                        _app.MarkAnalysisSettingsChanged();
                    Refresh();
                };
                _segmentButtons.Add(btn);
                SegmentPanel.Children.Add(btn);
            }
        }
        else
        {
            for (int i = 0; i < _segmentButtons.Count; i++)
            {
                var target = i == clampedSegIdx ? activeStyle : miniStyle;
                if (!ReferenceEquals(_segmentButtons[i].Style, target))
                    _segmentButtons[i].Style = target;
            }
        }

        _syncing = true;
        SweepUnitTag.Text = _app.SParamFreqUnit == FreqDisplayUnit.Ghz ? "GHz" : "MHz";
        if (!SweepStartBox.IsKeyboardFocused)
        {
            SweepStartBox.Text = FormatFreqInput(_app.SweepStartMhz, _app.SParamFreqUnit);
            SweepStartBox.Tag = null;
            _sweepStartDirty = false;
        }
        if (!SweepStopBox.IsKeyboardFocused)
        {
            SweepStopBox.Text = FormatFreqInput(_app.SweepStopMhz, _app.SParamFreqUnit);
            SweepStopBox.Tag = null;
            _sweepStopDirty = false;
        }
        _syncing = false;

        var segAct = (Style)FindResource("SegmentedBtnActive");
        var segNorm = (Style)FindResource("SegmentedBtn");
        SpTabMagBtn.Style = _spViewTab == 0 ? segAct : segNorm;
        SpTabSmithBtn.Style = _spViewTab == 1 ? segAct : segNorm;
        SpTabPhaseBtn.Style = _spViewTab == 2 ? segAct : segNorm;
        SpTabGdBtn.Style = _spViewTab == 3 ? segAct : segNorm;
        SmithTraceOptions.Visibility = _spViewTab == 1 ? Visibility.Visible : Visibility.Collapsed;

        // R2-P2-12: Disable curve selector (including keyboard focus) with zero-jitter header badge on Smith / Phase / GD tabs or empty chain
        bool magMode = _spViewTab == 0 && activeSeg != null;
        SParamCurveControlsHost.IsEnabled = magMode;
        SParamCurveControlsHost.Opacity = magMode ? 1.0 : 0.45;
        SParamCurveControlsHost.IsHitTestVisible = magMode;
        SParamResetCurvesBtn.IsEnabled = magMode;
        SParamCurveHintBanner.Visibility = _spViewTab == 0 ? Visibility.Collapsed : Visibility.Visible;

        SParamRailCol.Width = _railOpen ? new GridLength(286) : new GridLength(0);
        SParamRailGap.Width = _railOpen ? new GridLength(10) : new GridLength(0);
        SParamRailScroller.Visibility = _railOpen ? Visibility.Visible : Visibility.Collapsed;
        SParamRailToggleBtn.Style = (Style)FindResource(_railOpen ? "CompactActivePillButton" : "CompactPillButton");

        if (activeSeg == null)
        {
            SpKpiGainVal.Text = "—";
            SpKpiGainSub.Text = Pick("当前链路不包含非混频线性级", "No non-mixer linear stages in chain");
            SpKpiS11Val.Text = "—";
            SpKpiS11Sub.Text = Pick("无同频段 2 端口级联段", "No same-band 2-port segment");
            SpKpiS11Sub.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            SpKpiS11Sub.ToolTip = null;
            SpKpiStabVal.Text = "—";
            SpKpiStabVal.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            SpKpiStabSub.Text = Pick("无线性段可评估稳定性", "No linear segment for stability");
            SpKpiGdVal.Text = "—";
            SpKpiGdSub.Text = Pick("无线性段可评估群时延", "No linear segment for group delay");
            SParamModelChipText.Text = Pick("无线性级", "No Linear Stages");
            SParamModelChip.SetResourceReference(Border.BackgroundProperty, "GlassSubtleBrush");
            SParamModelChip.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
            SParamModelChipText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            SParamChart.CalloutContextKey = $"seg-empty:tab{_spViewTab}";
            SParamChart.SetEmptyState(
                Pick("无同频段线性链路", "No Linear 2-Port Segment"),
                Pick("当前链路不包含非混频有源/无源级，无法执行 2 端口 S 参数扫频。", "Add non-mixer active or passive stages to run a 2-port S-parameter sweep."));
            var emptyPanelKey = (_app.ProjectRev, _app.S2pRev, -1, AppLanguage.Current);
            if (_lastS2pPanelKey != emptyPanelKey)
            {
                _lastS2pPanelKey = emptyPanelKey;
                RebuildS2pStageList(null);
            }
            return;
        }

        var res = _app.GetCachedSParam(activeSeg);
        SpKpiGainVal.Text = $"{res.GainMinDb:+0.0;-0.0;0.0} ~ {res.GainMaxDb:+0.0;-0.0;0.0} dB";
        SpKpiGainSub.Text = Pick($"平坦度 ±{res.GainFlatnessDb * 0.5:F2} dB", $"Flatness ±{res.GainFlatnessDb * 0.5:F2} dB");

        SpKpiS11Val.Text = $"{res.WorstS11Db:F1} dB · {res.MaxVswrIn:F2}:1";
        SpKpiS11Sub.Text = res.OutOfRangeWarnings.Count > 0
            ? Pick($"⚠ {res.OutOfRangeWarnings.Count} 级 S2P 超出实测频段", $"⚠ {res.OutOfRangeWarnings.Count} S2P out of measured band")
            : Pick($"最差接口 {res.Mismatch.WorstInterfaceLabel}", $"Worst interface {res.Mismatch.WorstInterfaceLabel}");
        SpKpiS11Sub.SetResourceReference(TextBlock.ForegroundProperty, res.OutOfRangeWarnings.Count > 0 ? "WarningTextBrush" : "TextSecondaryBrush");

        var stab = SParamEngine.ClassifyStabilityMu(res.MinStabilityMu);
        SpKpiStabVal.Text = stab switch
        {
            SParamEngine.StabilityStatus.Unstable => $"⚠ μ {res.MinStabilityMu:F2} · K {res.MinRollettK:F2}",
            SParamEngine.StabilityStatus.Marginal => $"μ {res.MinStabilityMu:F3} · K {res.MinRollettK:F2}",
            _ => $"μ {res.MinStabilityMu:F2} · K {res.MinRollettK:F2}"
        };
        SpKpiStabVal.SetResourceReference(TextBlock.ForegroundProperty, stab switch
        {
            SParamEngine.StabilityStatus.Unstable => "DangerTextBrush",
            SParamEngine.StabilityStatus.Marginal => "WarningTextBrush",
            _ => "TextPrimaryBrush"
        });
        SpKpiStabSub.Text = stab switch
        {
            SParamEngine.StabilityStatus.Unstable => Pick("条件稳定 / 自激风险", "Conditionally stable / risk"),
            SParamEngine.StabilityStatus.Marginal => Pick("临界稳定 (μ = 1)", "Marginally stable (μ = 1)"),
            _ => Pick("无条件稳定", "Unconditionally stable")
        };

        SpKpiGdVal.Text = $"{res.GroupDelayRippleNs:F2} ns";
        SpKpiGdSub.Text = Pick($"级间失配 ±{res.Mismatch.RipplePlusMinusDb:F2} dB", $"Mismatch ±{res.Mismatch.RipplePlusMinusDb:F2} dB");
        if (res.OutOfRangeWarnings.Count > 0)
            SpKpiS11Sub.ToolTip = Pick("以下器件实测 S2P 未完全覆盖当前扫频范围：\n• ", "Measured S2P files do not fully cover the active sweep span:\n• ") + string.Join("\n• ", res.OutOfRangeWarnings);
        else
            SpKpiS11Sub.ToolTip = null;

        var opts = _app.SParamCurveOptions;
        var assign = PlotAxisResolver.AssignAxes(opts);
        SParamCurveSelector.Bind(opts, assign);

        double spanMhz = Math.Abs(_app.SweepStopMhz - _app.SweepStartMhz);
        string freqUnitLbl = _app.SParamFreqUnit == FreqDisplayUnit.Ghz ? "GHz" : "MHz";
        int ptCount = res.Points.Count;
        var labels = res.Points.Select(p => FormatSweepFreqNum(p.FreqMhz, _app.SParamFreqUnit, spanMhz, ptCount)).ToList();
        var tipLabels = res.Points.Select(p => FormatSweepFreq(p.FreqMhz, _app.SParamFreqUnit, spanMhz, ptCount)).ToList();
        var enabledOpts = opts.Where(o => o.Enabled).ToList();
        var series = new List<ChartSeries>();
        var refLines = new List<ChartReferenceLine>();
        bool soleCurve = enabledOpts.Count == 1;

        foreach (var opt in enabledOpts)
        {
            bool useRight = assign.UseRightByKey.TryGetValue(opt.Key, out bool r) && r;
            string unitLbl = opt.ChartUnitLabel;
            bool adaptive = opt.IsAdaptivePrecision;

            switch (opt.Key)
            {
                case "s21":
                    series.Add(new ChartSeries
                    {
                        Name = "S21",
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        FillArea = soleCurve,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = res.Points.Select(p => (double?)RfUnits.FromSParamDb(p.S21Db, opt.SParamUnit)).ToList()
                    });
                    break;

                case "s11":
                    series.Add(new ChartSeries
                    {
                        Name = "S11",
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        FillArea = soleCurve,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = res.Points.Select(p => (double?)RfUnits.FromSParamDb(p.S11Db, opt.SParamUnit)).ToList()
                    });
                    break;

                case "s22":
                    series.Add(new ChartSeries
                    {
                        Name = "S22",
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        FillArea = soleCurve,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = res.Points.Select(p => (double?)RfUnits.FromSParamDb(p.S22Db, opt.SParamUnit)).ToList()
                    });
                    break;

                case "vswr_in":
                    series.Add(new ChartSeries
                    {
                        Name = "VSWR In",
                        Unit = ":1",
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        Values = res.Points.Select(p => (double?)p.VswrIn).ToList()
                    });
                    if (_app.Project.Config.TargetMaxVswr.HasValue)
                    {
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"VSWR ≤ {_app.Project.Config.TargetMaxVswr.Value:F2}:1",
                            Value = _app.Project.Config.TargetMaxVswr.Value,
                            Color = opt.Color,
                            UseRightAxis = useRight
                        });
                    }
                    break;

                case "vswr_out":
                    series.Add(new ChartSeries
                    {
                        Name = "VSWR Out",
                        Unit = ":1",
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        Values = res.Points.Select(p => (double?)p.VswrOut).ToList()
                    });
                    if (_app.Project.Config.TargetMaxVswr.HasValue
                        && !refLines.Any(rl => rl.Label.StartsWith("VSWR ≤", StringComparison.Ordinal) && rl.UseRightAxis == useRight))
                    {
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"VSWR ≤ {_app.Project.Config.TargetMaxVswr.Value:F2}:1",
                            Value = _app.Project.Config.TargetMaxVswr.Value,
                            Color = opt.Color,
                            UseRightAxis = useRight
                        });
                    }
                    break;

                case "gd":
                    series.Add(new ChartSeries
                    {
                        Name = Pick("群时延 GD", "Group Delay"),
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        FillArea = soleCurve,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        NullTooltipText = Pick("通道切换边界，群时延未定义", "Group delay undefined across SFB channel switch"),
                        Values = res.Points.Select(p => p.GroupDelayDefined ? (double?)RfUnits.FromGroupDelayNs(p.GroupDelayNs, opt.GdUnit) : null).ToList()
                    });
                    break;

                case "mu":
                    series.Add(new ChartSeries
                    {
                        Name = Pick("稳定因子 μ1", "Stability μ1"),
                        Unit = "",
                        Color = res.MinStabilityMu < 1.0 ? Color.FromRgb(0xDC, 0x26, 0x26) : opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        FillArea = soleCurve,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        AdaptivePrecision = true,
                        Values = res.Points.Select(p => (double?)p.StabilityMu).ToList()
                    });
                    refLines.Add(new ChartReferenceLine
                    {
                        Label = Pick("无条件稳定门限 μ = 1.00", "Unconditional Stability μ = 1.00"),
                        Value = 1.0,
                        Color = Color.FromRgb(0xDC, 0x26, 0x26),
                        UseRightAxis = useRight
                    });
                    break;
            }
        }

        // Model source indicator chip (R2-P1-17)
        var segIndices = activeSeg.StageIndices;
        int s2pAttached = segIndices.Count(i => i >= 0 && i < _app.Project.Stages.Count
            && _app.Project.Stages[i].Kind != StageKind.SwitchFilterBank
            && _app.S2pMap.ContainsKey(_app.Project.Stages[i].Id));
        SParamModelChipText.Text = s2pAttached > 0
            ? Pick($"实测 S2P {s2pAttached}/{segIndices.Count}", $"S2P {s2pAttached}/{segIndices.Count}")
            : Loc.Get("SParam.ModelBehavioral");
        SParamModelChip.SetResourceReference(Border.BackgroundProperty, s2pAttached > 0 ? "SuccessSoftBrush" : "GlassSubtleBrush");
        SParamModelChip.SetResourceReference(Border.BorderBrushProperty, s2pAttached > 0 ? "SuccessBorderBrush" : "HairlineBrush");
        SParamModelChipText.SetResourceReference(TextBlock.ForegroundProperty, s2pAttached > 0 ? "SuccessTextBrush" : "TextSecondaryBrush");

        string segTitle = activeSeg?.Label ?? Pick("全链路", "Full Chain");

        SParamChart.CalloutContextKey = $"seg{clampedSegIdx}:tab{_spViewTab}";
        if (_spViewTab == 1)
        {
            SParamChart.SetSmithChart(Pick($"级联端口阻抗 Smith 圆图 ({segTitle})", $"Cascaded Port Impedance Smith Chart ({segTitle})"), res,
                useGhz: _app.SParamFreqUnit == FreqDisplayUnit.Ghz,
                showS11: SmithS11Check.IsChecked != false,
                showS22: SmithS22Check.IsChecked != false);
        }
        else if (_spViewTab == 2)
        {
            var phaseSeries = new List<ChartSeries>
            {
                new()
                {
                    Name = Pick("传输相位 ∠S21", "Phase ∠S21"), Unit = "°",
                    Color = Color.FromRgb(0x02, 0x84, 0xC7), StrokeWidth = 2.2,
                    Values = res.Points.Select(p => (double?)p.PhaseDeg).ToList()
                },
                new()
                {
                    Name = Pick("输入反射相位 ∠S11", "Phase ∠S11"), Unit = "°",
                    Color = Color.FromRgb(0xD9, 0x77, 0x06), LineStyle = ChartLineStyle.Dash, StrokeWidth = 1.7,
                    Values = res.Points.Select(p => (double?)p.S11PhaseDeg).ToList()
                }
            };
            SParamChart.SetLineChart(Pick($"S 参数相位响应 ({segTitle})", $"S-Parameter Phase Response ({segTitle})"), "°", labels, phaseSeries,
                xAxisTitle: Pick($"频率 ({freqUnitLbl})", $"Frequency ({freqUnitLbl})"), xTooltipLabels: tipLabels);
        }
        else if (_spViewTab == 3)
        {
            var gdSeries = new List<ChartSeries>
            {
                new()
                {
                    Name = Pick("群时延 GD", "Group Delay"), Unit = "ns",
                    Color = Color.FromRgb(0x7C, 0x3A, 0xED), StrokeWidth = 2.2, FillArea = true, AdaptivePrecision = true,
                    NullTooltipText = Pick("通道切换边界，群时延未定义", "Group delay undefined across SFB channel switch"),
                    Values = res.Points.Select(p => p.GroupDelayDefined ? (double?)p.GroupDelayNs : null).ToList()
                }
            };
            SParamChart.SetLineChart(
                Pick($"级联群时延响应 ({segTitle} · 纹波 {res.GroupDelayRippleNs:F2} ns)", $"Cascaded Group Delay ({segTitle} · Ripple {res.GroupDelayRippleNs:F2} ns)"),
                "ns", labels, gdSeries,
                xAxisTitle: Pick($"频率 ({freqUnitLbl})", $"Frequency ({freqUnitLbl})"), xTooltipLabels: tipLabels);
        }
        else if (series.Count == 0)
        {
            SParamChart.SetEmptyState(
                Pick("未勾选显示曲线", "No Traces Selected"),
                Pick("请在右侧曲线选择面板勾选 S21 / S11 / VSWR 等曲线，或点击「重置」。", "Enable S21 / S11 / VSWR traces on the right or click Reset."));
        }
        else
        {
            string title = enabledOpts.Count == 0
                ? Pick($"级联 S 参数响应 ({segTitle})", $"Cascaded S-Parameters ({segTitle})")
                : enabledOpts.Count <= 3
                    ? Pick($"S 参数 ({segTitle})：{string.Join(" / ", enabledOpts.Select(o => o.DisplayName))}", $"S-Parameters ({segTitle}): {string.Join(" / ", enabledOpts.Select(o => o.DisplayName))}")
                    : Pick($"S 参数多曲线叠加 ({segTitle} · 已选 {enabledOpts.Count} 项)", $"S-Parameter Overlay ({segTitle} · {enabledOpts.Count} traces)");

            SParamChart.SetLineChart(title, assign.LeftUnit, labels, series, refLines,
                rightYUnit: assign.RightUnit, xAxisTitle: Pick($"频率 ({freqUnitLbl})", $"Frequency ({freqUnitLbl})"), xTooltipLabels: tipLabels);
        }

        // Per-stage S2P attachment rows: only rebuild when project, S2P map, active segment, or UI language changed!
        var panelKey = (_app.ProjectRev, _app.S2pRev, clampedSegIdx, AppLanguage.Current);
        if (_lastS2pPanelKey != panelKey)
        {
            _lastS2pPanelKey = panelKey;
            RebuildS2pStageList(activeSeg);
        }
    }

    private void ToggleSParamRail_Click(object s, RoutedEventArgs e)
    {
        _userRailOverride = true;
        _railOpen = !_railOpen;
        Refresh();
    }

    private void ExportSParam_Click(object s, RoutedEventArgs e) { if (s is FrameworkElement fe) SParamChart.OpenExportMenu(fe); }
    private void SpTabMag_Click(object s, RoutedEventArgs e) { _spViewTab = 0; Refresh(); }
    private void SpTabSmith_Click(object s, RoutedEventArgs e) { _spViewTab = 1; Refresh(); }
    private void SpTabPhase_Click(object s, RoutedEventArgs e) { _spViewTab = 2; Refresh(); }
    private void SpTabGd_Click(object s, RoutedEventArgs e) { _spViewTab = 3; Refresh(); }
    private void SmithOption_Click(object s, RoutedEventArgs e) => Refresh();

    private void RebuildS2pStageList(SParamSegment? activeSeg)
    {
        S2pStageListPanel.Children.Clear();
        var ghostStyle = (Style)FindResource("GhostButton");

        var indices = activeSeg != null ? activeSeg.StageIndices.ToList() : new List<int>();
        for (int pos = 0; pos < indices.Count; pos++)
        {
            int si = indices[pos];
            if (si < 0 || si >= _app.Project.Stages.Count) continue;
            int stageIdx = si;
            var st = _app.Project.Stages[si];
            bool isSfb = st.Kind == StageKind.SwitchFilterBank;
            bool isLast = pos == indices.Count - 1;
            Touchstone2Port? ts = null;
            bool hasS2p = !isSfb && _app.S2pMap.TryGetValue(st.Id, out ts);

            var rowHost = new Border
            {
                BorderThickness = isLast ? new Thickness(0) : new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 6, 0, 6),
                Background = Brushes.Transparent
            };
            if (!isLast) rowHost.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");

            var stack = new StackPanel();
            var topDock = new DockPanel();
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(btns, Dock.Right);

            var impBtn = new Button
            {
                Content = isSfb ? Pick("通道管理", "Channels") : (hasS2p ? Pick("更换", "Replace") : Pick("导入 .s2p", "Load .s2p")),
                Style = ghostStyle,
                Height = 24,
                Padding = new Thickness(6, 0, 6, 0),
                ToolTip = isSfb ? Pick("打开开关滤波组编辑窗口配置各通道频段与带外抑制", "Open Switched Filter Bank editor to configure channel bands and rejection") : null
            };
            impBtn.Click += (_, _) =>
            {
                if (isSfb)
                {
                    var dlg = new StageEditorDialog(_app, stageIdx) { Owner = Window.GetWindow(this) };
                    dlg.ShowDialog();
                }
                else
                {
                    ImportS2p(stageIdx);
                }
            };
            btns.Children.Add(impBtn);
            if (hasS2p)
            {
                var clrBtn = new Button { Content = Pick("清除", "Clear"), Style = ghostStyle, Height = 24, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(2, 0, 0, 0) };
                clrBtn.SetResourceReference(Button.ForegroundProperty, "DangerTextBrush");
                clrBtn.Click += (_, _) => _app.ClearS2p(stageIdx);
                btns.Children.Add(clrBtn);
            }
            topDock.Children.Add(btns);

            var nameTb = new TextBlock
            {
                Text = $"S{si + 1} · {st.Name}",
                FontSize = 12.0,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            nameTb.ToolTip = $"S{si + 1} {st.Name} ({st.PartNumber})";
            nameTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            topDock.Children.Add(nameTb);
            stack.Children.Add(topDock);

            string partPrefix = string.IsNullOrWhiteSpace(st.PartNumber) ? "" : $"{st.PartNumber} · ";
            var subTb = new TextBlock
            {
                Text = isSfb
                    ? Pick($"{partPrefix}各通道行为级滤波模型", $"{partPrefix}Behavioral channel filters")
                    : hasS2p
                        ? Pick(
                            $"实测 S2P：{ts!.Name} ({ts.Points.Count}点{(ts.NoisePoints.Count > 0 ? $" · {ts.NoisePoints.Count}噪" : "")})",
                            $"S2P: {ts!.Name} ({ts.Points.Count} pts{(ts.NoisePoints.Count > 0 ? $" · {ts.NoisePoints.Count} NF" : "")})")
                        : Pick($"{partPrefix}行为模型 · VSWR {st.VswrIn:F2}/{st.VswrOut:F2}", $"{partPrefix}Behavioral · VSWR {st.VswrIn:F2}/{st.VswrOut:F2}"),
                FontSize = 12,
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            subTb.ToolTip = subTb.Text;
            subTb.SetResourceReference(TextBlock.ForegroundProperty, !isSfb && hasS2p ? "SuccessTextBrush" : "TextMutedBrush");
            stack.Children.Add(subTb);

            rowHost.Child = stack;
            S2pStageListPanel.Children.Add(rowHost);
        }
    }

    private void ImportS2p(int stageIdx)
    {
        var dlg = new OpenFileDialog
        {
            InitialDirectory = WorkspacePaths.EnsureSampleS2pFiles(),
            Filter = Pick("Touchstone S2P 文件 (*.s2p)|*.s2p|所有文件 (*.*)|*.*", "Touchstone S2P Files (*.s2p)|*.s2p|All Files (*.*)|*.*"),
            Title = Pick($"为 S{stageIdx + 1} 选择实测 .s2p 文件", $"Select Measured .s2p File for S{stageIdx + 1}")
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                _app.AttachS2p(stageIdx, dlg.FileName);
            }
            catch (Exception ex)
            {
                _app.StatusMessage = Pick($"S2P 解析失败：{ex.Message}", $"S2P parse failed: {ex.Message}");
                _app.Notify();
            }
        }
    }

    private void ApplySParamPreset(params string[] keys)
    {
        var set = new HashSet<string>(keys);
        foreach (var opt in _app.SParamCurveOptions)
        {
            opt.Enabled = set.Contains(opt.Key);
            opt.UnitIndex = 0;
        }
        Refresh();
    }

    private void PresetS21Rl_Click(object s, RoutedEventArgs e) => ApplySParamPreset("s21", "s11", "s22");
    private void PresetVswr_Click(object s, RoutedEventArgs e) => ApplySParamPreset("vswr_in", "vswr_out");
    private void PresetS21Gd_Click(object s, RoutedEventArgs e) => ApplySParamPreset("s21", "gd");
    private void PresetMu_Click(object s, RoutedEventArgs e) => ApplySParamPreset("mu");

    private void ResetCurves_Click(object sender, RoutedEventArgs e)
    {
        var defaults = PlotAxisResolver.CreateDefaultSParamCurves();
        for (int i = 0; i < Math.Min(_app.SParamCurveOptions.Count, defaults.Count); i++)
        {
            _app.SParamCurveOptions[i].Enabled = defaults[i].Enabled;
            _app.SParamCurveOptions[i].UnitIndex = defaults[i].UnitIndex;
        }
        Refresh();
    }

    private void SweepRange_Changed(object s, TextChangedEventArgs e)
    {
        if (_syncing) return;
        if (ReferenceEquals(s, SweepStartBox)) _sweepStartDirty = true;
        if (ReferenceEquals(s, SweepStopBox)) _sweepStopDirty = true;
        bool defGhz = _app.SParamFreqUnit == FreqDisplayUnit.Ghz;
        bool ok1 = !_sweepStartDirty || (FreqRangeParser.TryParseSingleFreqMhz(SweepStartBox.Text.Trim(), out double f1Parsed, defGhz) && f1Parsed > 0 && double.IsFinite(f1Parsed));
        double f1 = _sweepStartDirty && FreqRangeParser.TryParseSingleFreqMhz(SweepStartBox.Text.Trim(), out double f1Val, defGhz) ? f1Val : _app.SweepStartMhz;
        bool ok2 = !_sweepStopDirty || (FreqRangeParser.TryParseSingleFreqMhz(SweepStopBox.Text.Trim(), out double f2Parsed, defGhz) && f2Parsed > 0 && double.IsFinite(f2Parsed));
        double f2 = _sweepStopDirty && FreqRangeParser.TryParseSingleFreqMhz(SweepStopBox.Text.Trim(), out double f2Val, defGhz) ? f2Val : _app.SweepStopMhz;
        double eff1 = _sweepStartDirty ? f1 : _app.SweepStartMhz;
        double eff2 = _sweepStopDirty ? f2 : _app.SweepStopMhz;
        bool orderOk = ok1 && ok2 && eff1 < eff2;
        SweepStartBox.Tag = (!ok1 || (ok2 && eff1 >= eff2)) ? "Invalid" : null;
        SweepStopBox.Tag = (!ok2 || (ok1 && eff1 >= eff2)) ? "Invalid" : null;
        if (!orderOk) return;

        bool changed = false;
        if (_sweepStartDirty)
        {
            if (Math.Abs(f1 - _app.SweepStartMhz) > 1e-9) { _app.SweepStartMhz = f1; changed = true; }
            _sweepStartDirty = false;
        }
        if (_sweepStopDirty)
        {
            if (Math.Abs(f2 - _app.SweepStopMhz) > 1e-9) { _app.SweepStopMhz = f2; changed = true; }
            _sweepStopDirty = false;
        }
        if (changed)
        {
            _app.MarkAnalysisSettingsChanged();
            if ((s as TextBox)?.IsKeyboardFocused == true)
            {
                _sweepDebounceTimer.Stop();
                _sweepDebounceTimer.Start();
            }
            else
            {
                _sweepDebounceTimer.Stop();
                Refresh();
            }
        }
    }

    private void SweepRange_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            _sweepDebounceTimer.Stop();
            Refresh();
            e.Handled = true;
        }
    }

    private void SweepRange_LostFocus(object s, RoutedEventArgs e)
    {
        if (_syncing) return;
        if (ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, SweepStartBox)
            || ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, SweepStopBox))
            return;
        bool hadPending = _sweepDebounceTimer.IsEnabled;
        _sweepDebounceTimer.Stop();
        _sweepStartDirty = false;
        _sweepStopDirty = false;
        _syncing = true;
        SweepStartBox.Text = FormatFreqInput(_app.SweepStartMhz, _app.SParamFreqUnit);
        SweepStopBox.Text = FormatFreqInput(_app.SweepStopMhz, _app.SParamFreqUnit);
        SweepStartBox.Tag = null;
        SweepStopBox.Tag = null;
        _syncing = false;
        if (hadPending) Refresh();
    }
}
