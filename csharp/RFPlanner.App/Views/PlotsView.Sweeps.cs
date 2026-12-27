using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class PlotsView
{
    private ((ulong PRev, ulong SRev, double Start, double Stop) Key, List<PinSweepPoint> Pts)? _pinSweepCache;
    private ((ulong PRev, ulong SRev, double Start, double Stop, bool TxOut, bool AutoSfb) Key, List<FreqSweepPoint> Pts)? _freqSweepCache;
    private ((ulong PRev, ulong SRev, int? StageIdx, double MaxAtten, UiLanguage Lang) Key, (int AgcIdx, string Label, List<AgcSweepPoint> Pts) Res)? _agcSweepCache;
    private int _agcBestStageIdx = -1;
    private double _agcBestAttenDb;
    internal int SweepComputeCount { get; private set; }

    private List<PinSweepPoint> GetCachedPinSweep()
    {
        var key = (_app.ProjectRev, _app.S2pRev, _app.PinSweepStartDbm, _app.PinSweepStopDbm);
        if (_pinSweepCache is { } c && c.Key == key) return c.Pts;
        var pts = CascadeEngine.SweepInputPower(_app.Project, key.PinSweepStartDbm, key.PinSweepStopDbm, 41, _app.S2pMap, includeExactIp1db: true);
        SweepComputeCount++;
        _pinSweepCache = (key, pts);
        return pts;
    }

    private List<FreqSweepPoint> GetCachedFreqSweep()
    {
        bool? txOutOverride = _app.Project.Config.Direction == ChainDirection.Transmit ? _app.FreqSweepTxOutputBand : null;
        var key = (_app.ProjectRev, _app.S2pRev, _app.FreqSweepStartMhz, _app.FreqSweepStopMhz, _app.FreqSweepTxOutputBand, _app.FreqSweepAutoTrackFilterBanks);
        if (_freqSweepCache is { } c && c.Key == key) return c.Pts;
        var pts = CascadeEngine.SweepFrequency(
            _app.Project,
            key.FreqSweepStartMhz,
            key.FreqSweepStopMhz,
            41,
            _app.S2pMap,
            autoTrackFilterBanks: key.FreqSweepAutoTrackFilterBanks,
            includeBehavioralTilt: true,
            txSweepOutputBand: txOutOverride);
        SweepComputeCount++;
        _freqSweepCache = (key, pts);
        return pts;
    }

    private (int AgcIdx, string Label, List<AgcSweepPoint> Pts) GetCachedAgcSweep(int? reqAgcIdx)
    {
        var key = (_app.ProjectRev, _app.S2pRev, reqAgcIdx, _app.AgcMaxAttenDb, AppLanguage.Current);
        if (_agcSweepCache is { } c && c.Key == key) return c.Res;
        var res = CascadeEngine.SweepAttenuation(_app.Project, reqAgcIdx, key.AgcMaxAttenDb, 31, _app.S2pMap, useDiscreteDsaSteps: true);
        SweepComputeCount++;
        _agcSweepCache = (key, res);
        return res;
    }

    private void RenderPinSweep(ChainSummary s, SystemConfig cfg, double z0, bool showVals, Color redSpec, Color greenSpec)
    {
        var opts = _app.PinSweepCurveOptions;
        var pts = GetCachedPinSweep();
        var pinKeysWithData = new HashSet<string>(StringComparer.Ordinal) { "pout_comp", "pout_lin", "noise_out" };
        if (pts.Any(p => double.IsFinite(p.SnrOutDb))) pinKeysWithData.Add("snr_out");
        if (pts.Any(p => p.Im3OutDbm.HasValue && double.IsFinite(p.Im3OutDbm.Value))) pinKeysWithData.Add("im3_out");
        var assign = PlotAxisResolver.AssignAxes(opts, pinKeysWithData);
        CurveSelector.Bind(opts, assign);

        var xUnit = _app.PlotsPinUnit;
        string xUnitLbl = xUnit.Label();
        double xSpan = pts.Count >= 2 ? RfUnits.FromDbm(pts[^1].PinDbm, xUnit, z0) - RfUnits.FromDbm(pts[0].PinDbm, xUnit, z0) : 10.0;
        var xLabels = pts.Select(p => FormatSweepStepVal(RfUnits.FromDbm(p.PinDbm, xUnit, z0), xSpan, pts.Count)).ToList();
        var xTipLabels = pts.Select(p => $"Pin = {FormatSweepStepVal(RfUnits.FromDbm(p.PinDbm, xUnit, z0), xSpan, pts.Count)} {xUnitLbl}").ToList();

        var series = new List<ChartSeries>();
        var refLines = new List<ChartReferenceLine>();
        var anns = new List<ChartPointAnnotation>();

        foreach (var opt in opts.Where(o => o.Enabled))
        {
            bool useRight = assign.UseRightByKey.TryGetValue(opt.Key, out bool r) && r;
            string unitLbl = opt.ChartUnitLabel;
            bool adaptive = opt.IsAdaptivePrecision;

            switch (opt.Key)
            {
                case "pout_comp":
                    var pu = opt.PowerUnit;
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = pts.Select(p => (double?)RfUnits.FromDbm(p.PoutCompressedDbm, pu, z0)).ToList()
                    });
                    if (s.Direction == ChainDirection.Transmit && cfg.TargetMinPoutDbm.HasValue)
                    {
                        double tgt = RfUnits.FromDbm(cfg.TargetMinPoutDbm.Value, pu, z0);
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"Pout ≥ {RfUnits.FormatPointValue(tgt, adaptive)} {unitLbl}",
                            Value = tgt,
                            Color = greenSpec,
                            UseRightAxis = useRight
                        });
                    }
                    if (s.TotalIp1dbDbm is double ip1 && pts.Count > 1 && ip1 >= pts[0].PinDbm && ip1 <= pts[^1].PinDbm)
                    {
                        int p1Idx = 0;
                        double bestDiff = double.PositiveInfinity;
                        for (int pi = 0; pi < pts.Count; pi++)
                        {
                            double diff = Math.Abs(pts[pi].PinDbm - ip1);
                            if (diff < bestDiff) { bestDiff = diff; p1Idx = pi; }
                        }
                        var p1Pt = pts[p1Idx];
                        anns.Add(new ChartPointAnnotation
                        {
                            XIndex = p1Idx,
                            YValue = RfUnits.FromDbm(p1Pt.PoutCompressedDbm, pu, z0),
                            SecondaryYValue = RfUnits.FromDbm(p1Pt.PoutLinearDbm, pu, z0),
                            Badge = "",
                            TooltipDetail = Pick(
                                $"◆ 系统 1 dB 压缩点：IP1dB = {ip1:+0.0;-0.0;0.0} dBm · OP1dB = {OptUnit(s.TotalOp1dbDbm, "dBm")}",
                                $"◆ System 1 dB Compression: IP1dB = {ip1:+0.0;-0.0;0.0} dBm · OP1dB = {OptUnit(s.TotalOp1dbDbm, "dBm")}"),
                            Color = redSpec,
                            Icon = ChartAnnotationIcon.CompressionDiamond,
                            ShadeColumn = true,
                            UseRightAxis = useRight
                        });
                    }
                    break;

                case "pout_lin":
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = pts.Select(p => (double?)RfUnits.FromDbm(p.PoutLinearDbm, opt.PowerUnit, z0)).ToList()
                    });
                    break;

                case "im3_out":
                    series.Add(new ChartSeries
                    {
                        Name = s.HasIncompleteOip3Data ? $"{opt.DisplayName} ({Pick("缺参", "Inc.")})" : opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        NullTooltipText = s.HasIncompleteOip3Data
                            ? Pick($"有源器件缺少 OIP3（{string.Join("、", _app.GetCachedEval().Stages.Where(st => s.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))}），无法计算 IM3",
                                   $"Active stage(s) missing OIP3 ({string.Join(", ", _app.GetCachedEval().Stages.Where(st => s.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))})")
                            : Pick("当前链路无非线性器件", "No nonlinear stages in chain"),
                        Values = pts.Select(p => RfUnits.FromDbm(p.Im3OutDbm, opt.PowerUnit, z0)).ToList()
                    });
                    break;

                case "noise_out":
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = pts.Select(p => (double?)RfUnits.FromDbm(p.NoiseOutDbm, opt.PowerUnit, z0)).ToList()
                    });
                    break;

                case "snr_out":
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = "dB",
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        Values = pts.Select(p => (double?)p.SnrOutDb).ToList()
                    });
                    break;
            }
        }

        if (series.Count == 0)
            ChartCanvas.SetEmptyState(
                Pick("未勾选显示曲线", "No Traces Selected"),
                Pick("请在右侧曲线选择面板勾选需要绘制的曲线，或点击「重置」。", "Enable curves in the right selector panel or click Reset."));
        else
            ChartCanvas.SetLineChart(Pick("输入功率扫描特性", "Input Power Sweep"), assign.LeftUnit, xLabels, series, refLines, anns,
                showPointValues: showVals, rightYUnit: assign.RightUnit,
                xAxisTitle: Pick($"输入功率 Pin ({xUnitLbl})", $"Input Power Pin ({xUnitLbl})"), xTooltipLabels: xTipLabels);
        string tailMetric = s.Direction == ChainDirection.Transmit
            ? Pick($"输出噪底 {s.OutputNoiseFloorDbm:F1} dBm", $"Out Noise Floor {s.OutputNoiseFloorDbm:F1} dBm")
            : Pick($"灵敏度 {s.SensitivityDbm:F1} dBm", $"Sensitivity {s.SensitivityDbm:F1} dBm");
        InsightText.Text = $"SFDR {OptUnsigned(s.SfdrDb, "dB")}  ·  {tailMetric}";
        InsightBannerBorder.Visibility = Visibility.Visible;
    }

    private void RenderFreqSweep(SystemConfig cfg, double z0, bool showVals, Color redSpec)
    {
        var opts = _app.FreqSweepCurveOptions;
        var curEval = _app.GetCachedEval();
        var curSum = curEval.Summary;
        var fPts = GetCachedFreqSweep();
        var feasiblePts = fPts.Where(p => p.IsFeasible).ToList();
        int infeasibleCount = fPts.Count - feasiblePts.Count;

        var freqKeysWithData = new HashSet<string>(StringComparer.Ordinal);
        if (feasiblePts.Count > 0)
        {
            freqKeysWithData.Add("gain");
            freqKeysWithData.Add("nf");
            freqKeysWithData.Add("pout");
        }
        if (feasiblePts.Any(p => p.TotalIip3Dbm.HasValue && double.IsFinite(p.TotalIip3Dbm.Value))) freqKeysWithData.Add("iip3");
        if (feasiblePts.Any(p => p.TotalOip3Dbm.HasValue && double.IsFinite(p.TotalOip3Dbm.Value))) freqKeysWithData.Add("oip3");
        var assign = PlotAxisResolver.AssignAxes(opts, freqKeysWithData);
        CurveSelector.Bind(opts, assign);

        double spanMhz = Math.Abs(_app.FreqSweepStopMhz - _app.FreqSweepStartMhz);
        string freqUnitLbl = _app.PlotsFreqUnit == FreqDisplayUnit.Ghz ? "GHz" : "MHz";
        var xLabels = fPts.Select(p => FormatSweepFreqNum(p.FreqMhz, _app.PlotsFreqUnit, spanMhz, fPts.Count)).ToList();
        var xTipLabels = fPts.Select(p =>
        {
            string baseLbl = FormatSweepFreq(p.FreqMhz, _app.PlotsFreqUnit, spanMhz, fPts.Count);
            return p.IsFeasible ? baseLbl : $"{baseLbl} ({Pick("LO 不可实现", "LO infeasible")})";
        }).ToList();

        string missingOip3Tip = curSum.HasIncompleteOip3Data
            ? Pick($"有源器件缺少 OIP3（{string.Join("、", curEval.Stages.Where(st => curSum.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))}）",
                   $"Active stage(s) missing OIP3 ({string.Join(", ", curEval.Stages.Where(st => curSum.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))})")
            : Pick("当前链路无非线性器件", "No nonlinear stages in chain");
        string infeasibleTip = Pick("该频点当前混频架构 LO 不可实现", "Target frequency infeasible for mixer LO");

        var series = new List<ChartSeries>();
        var refLines = new List<ChartReferenceLine>();

        foreach (var opt in opts.Where(o => o.Enabled))
        {
            bool useRight = assign.UseRightByKey.TryGetValue(opt.Key, out bool r) && r;
            string unitLbl = opt.ChartUnitLabel;
            bool adaptive = opt.IsAdaptivePrecision;

            switch (opt.Key)
            {
                case "gain":
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        NullTooltipText = infeasibleTip,
                        Values = fPts.Select(p => p.IsFeasible ? (double?)RfUnits.FromGainDb(p.TotalGainDb, opt.GainUnit) : null).ToList()
                    });
                    if (cfg.TargetMinGainDb.HasValue)
                    {
                        double tgt = RfUnits.FromGainDb(cfg.TargetMinGainDb.Value, opt.GainUnit);
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"Gain ≥ {RfUnits.FormatPointValue(tgt, adaptive)} {unitLbl}",
                            Value = tgt,
                            Color = opt.Color,
                            UseRightAxis = useRight
                        });
                    }
                    break;

                case "nf":
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        NullTooltipText = infeasibleTip,
                        Values = fPts.Select(p => p.IsFeasible ? (double?)RfUnits.FromNfDb(p.TotalNfDb, opt.NfUnit) : null).ToList()
                    });
                    if (curSum.Direction == ChainDirection.Receive && cfg.TargetMaxNfDb.HasValue)
                    {
                        double tgt = RfUnits.FromNfDb(cfg.TargetMaxNfDb.Value, opt.NfUnit);
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"NF ≤ {RfUnits.FormatPointValue(tgt, adaptive)} {unitLbl}",
                            Value = tgt,
                            Color = opt.Color,
                            UseRightAxis = useRight
                        });
                    }
                    break;

                case "iip3":
                    series.Add(new ChartSeries
                    {
                        Name = curSum.HasIncompleteOip3Data ? $"{opt.DisplayName} ({Pick("缺参", "Inc.")})" : opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        NullTooltipText = infeasibleCount > 0 ? $"{infeasibleTip} / {missingOip3Tip}" : missingOip3Tip,
                        Values = fPts.Select(p => p.IsFeasible ? RfUnits.FromDbm(p.TotalIip3Dbm, opt.PowerUnit, z0) : null).ToList()
                    });
                    if (curSum.Direction == ChainDirection.Receive && cfg.TargetMinIip3Dbm.HasValue)
                    {
                        double tgt = RfUnits.FromDbm(cfg.TargetMinIip3Dbm.Value, opt.PowerUnit, z0);
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"IIP3 ≥ {RfUnits.FormatPointValue(tgt, adaptive)} {unitLbl}",
                            Value = tgt,
                            Color = opt.Color,
                            UseRightAxis = useRight
                        });
                    }
                    break;

                case "oip3":
                    series.Add(new ChartSeries
                    {
                        Name = curSum.HasIncompleteOip3Data ? $"{opt.DisplayName} ({Pick("缺参", "Inc.")})" : opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        NullTooltipText = infeasibleCount > 0 ? $"{infeasibleTip} / {missingOip3Tip}" : missingOip3Tip,
                        Values = fPts.Select(p => p.IsFeasible ? RfUnits.FromDbm(p.TotalOip3Dbm, opt.PowerUnit, z0) : null).ToList()
                    });
                    if (curSum.Direction == ChainDirection.Transmit && cfg.TargetMinOip3Dbm.HasValue)
                    {
                        double tgt = RfUnits.FromDbm(cfg.TargetMinOip3Dbm.Value, opt.PowerUnit, z0);
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"OIP3 ≥ {RfUnits.FormatPointValue(tgt, adaptive)} {unitLbl}",
                            Value = tgt,
                            Color = opt.Color,
                            UseRightAxis = useRight
                        });
                    }
                    break;

                case "pout":
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        NullTooltipText = infeasibleTip,
                        Values = fPts.Select(p => p.IsFeasible ? (double?)RfUnits.FromDbm(p.OutputPowerDbm, opt.PowerUnit, z0) : null).ToList()
                    });
                    if (curSum.Direction == ChainDirection.Transmit && cfg.TargetMinPoutDbm.HasValue)
                    {
                        double tgt = RfUnits.FromDbm(cfg.TargetMinPoutDbm.Value, opt.PowerUnit, z0);
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"Pout ≥ {RfUnits.FormatPointValue(tgt, adaptive)} {unitLbl}",
                            Value = tgt,
                            Color = opt.Color,
                            UseRightAxis = useRight
                        });
                    }
                    break;
            }
        }

        if (series.Count == 0)
            ChartCanvas.SetEmptyState(
                Pick("未勾选显示曲线", "No Traces Selected"),
                Pick("请在右侧曲线选择面板勾选需要绘制的曲线，或点击「重置」。", "Enable curves in the right selector panel or click Reset."));
        else if (feasiblePts.Count == 0)
            ChartCanvas.SetEmptyState(
                Pick("当前扫频范围内无有效 LO 解", "No Feasible LO in Sweep Span"),
                Pick("所有目标发射频点均超出当前上变频架构可实现范围，请调整扫频范围或混频边带模式。",
                     "All swept TX output frequencies are infeasible for the configured upconverter mode; adjust sweep span or mixer sideband."));
        else
            ChartCanvas.SetLineChart(Pick("宽带频率扫描特性", "Wideband Frequency Sweep"), assign.LeftUnit, xLabels, series, refLines,
                showPointValues: showVals, rightYUnit: assign.RightUnit,
                xAxisTitle: Pick($"频率 ({freqUnitLbl})", $"Frequency ({freqUnitLbl})"), xTooltipLabels: xTipLabels);

        if (feasiblePts.Count == 0)
        {
            InsightText.Text = Pick($"⚠ 全部 {fPts.Count} 个扫频点均无法由当前上变频混频架构实现", $"⚠ All {fPts.Count} swept points are infeasible for the configured upconverter");
            InsightBannerBorder.Visibility = Visibility.Visible;
            return;
        }
        double gMin = feasiblePts.Min(p => p.TotalGainDb), gMax = feasiblePts.Max(p => p.TotalGainDb);
        double nfMax = feasiblePts.Max(p => p.TotalNfDb), nfMin = feasiblePts.Min(p => p.TotalNfDb);
        int s2pCnt = 0, s2pNoiseCnt = 0;
        if (cfg.FollowS2pInCascade)
        {
            for (int i = 0; i < _app.Project.Stages.Count && i < curEval.Stages.Count; i++)
            {
                var st = _app.Project.Stages[i];
                if (curEval.Stages[i].Bypassed || st.Kind == StageKind.SwitchFilterBank) continue;
                if (_app.S2pMap.TryGetValue(st.Id, out var ts))
                {
                    s2pCnt++;
                    if (ts.NoisePoints.Count > 0) s2pNoiseCnt++;
                }
            }
        }
        string s2pNote = s2pCnt > 0
            ? (s2pNoiseCnt > 0
                ? Pick($" + {s2pCnt} 级实测 S2P ({s2pNoiseCnt} 级含噪声参数)", $" + {s2pCnt} Measured S2P ({s2pNoiseCnt} with noise)")
                : Pick($" + {s2pCnt} 级实测 S2P", $" + {s2pCnt} Measured S2P"))
            : "";
        string infeasNote = infeasibleCount > 0
            ? Pick($"   |   ⚠ {infeasibleCount} 点 LO 不可实现已断线排除", $"   |   ⚠ {infeasibleCount} infeasible LO point(s) excluded")
            : "";
        InsightText.Text = Pick(
            $"带内增益 {gMin:+0.0;-0.0;0.0} ~ {gMax:+0.0;-0.0;0.0} dB (波动 {gMax - gMin:F2} dB)   |   NF {nfMin:F2} ~ {nfMax:F2} dB{s2pNote}{infeasNote}",
            $"In-band Gain {gMin:+0.0;-0.0;0.0} ~ {gMax:+0.0;-0.0;0.0} dB (Ripple {gMax - gMin:F2} dB)   |   NF {nfMin:F2} ~ {nfMax:F2} dB{s2pNote}{infeasNote}");
        InsightBannerBorder.Visibility = Visibility.Visible;
    }

    private void RenderAgcSweep(EvaluationResult eval, ChainSummary s, SystemConfig cfg, double z0, bool showVals, Color redSpec)
    {
        var opts = _app.AgcSweepCurveOptions;

        int? reqAgcIdx = _app.AgcStageIdx;
        var attenCandidates = _app.Project.Stages
            .Select((st, idx) => (Idx: idx, Stage: st, Bypassed: idx < eval.Stages.Count && eval.Stages[idx].Bypassed))
            .Where(x => x.Stage.Kind == StageKind.Attenuator && (!x.Bypassed || x.Idx == reqAgcIdx))
            .ToList();
        string candSig = $"{CurrentTag}|" + string.Join("|", attenCandidates.Select(x => $"{x.Idx}:{x.Stage.Name}:{x.Bypassed}"));
        if (_lastAgcCandidateSig != candSig)
        {
            _lastAgcCandidateSig = candSig;
            _agcCandidateIndices.Clear();
            _syncing = true;
            AgcStageCombo.Items.Clear();
            foreach (var c in attenCandidates)
            {
                _agcCandidateIndices.Add(c.Idx);
                AgcStageCombo.Items.Add($"S{c.Idx + 1} {c.Stage.Name}" + (c.Bypassed ? Pick("（旁路）", " (Bypassed)") : ""));
            }
            _syncing = false;
        }
        AgcStageCombo.Visibility = attenCandidates.Count >= 2 ? Visibility.Visible : Visibility.Collapsed;
        var (agcIdx, agcLabel, agcPts) = GetCachedAgcSweep(reqAgcIdx);
        if (attenCandidates.Count >= 2)
        {
            int comboIdx = _agcCandidateIndices.IndexOf(reqAgcIdx ?? agcIdx);
            if (comboIdx >= 0 && AgcStageCombo.SelectedIndex != comboIdx)
            {
                _syncing = true;
                AgcStageCombo.SelectedIndex = comboIdx;
                _syncing = false;
            }
        }
        if (agcPts.Count == 0)
        {
            _agcBestStageIdx = -1;
            AgcApplyBestBtn.Visibility = Visibility.Collapsed;
            CurveSelector.Bind(opts, PlotAxisResolver.AssignAxes(opts));
            string reason = reqAgcIdx is int selected
                ? Pick($"所选衰减器 S{selected + 1} 已旁路，请恢复该级或选择其他衰减器。", $"Selected attenuator S{selected + 1} is bypassed. Restore it or select another attenuator.")
                : Pick("当前工况没有可用的衰减器，请插入衰减器或取消旁路。", "No active attenuator in current state. Insert an attenuator or restore a bypassed one.");
            ChartCanvas.SetEmptyState(Pick("AGC 衰减扫描不可用", "AGC Sweep Unavailable"), reason);
            InsightText.Text = reason;
            InsightBannerBorder.Visibility = Visibility.Visible;
            return;
        }

        var agcKeysWithData = new HashSet<string>(StringComparer.Ordinal) { "gain", "nf", "pout" };
        if (agcPts.Any(p => p.TotalIip3Dbm.HasValue && double.IsFinite(p.TotalIip3Dbm.Value))) agcKeysWithData.Add("iip3");
        if (agcPts.Any(p => p.TotalOip3Dbm.HasValue && double.IsFinite(p.TotalOip3Dbm.Value))) agcKeysWithData.Add("oip3");
        if (agcPts.Any(p => p.SfdrDb.HasValue && double.IsFinite(p.SfdrDb.Value))) agcKeysWithData.Add("sfdr");
        var assign = PlotAxisResolver.AssignAxes(opts, agcKeysWithData);
        CurveSelector.Bind(opts, assign);

        var xLabels = agcPts.Select(p => $"{p.AttenuationDb:0.#}").ToList();
        var xTipLabels = agcPts.Select(p => p.ControlVoltageV.HasValue
            ? Pick($"衰减 {p.AttenuationDb:0.##} dB (Vctrl {p.ControlVoltageV.Value:0.##} V)", $"Atten {p.AttenuationDb:0.##} dB (Vctrl {p.ControlVoltageV.Value:0.##} V)")
            : Pick($"衰减 {p.AttenuationDb:0.#} dB", $"Atten {p.AttenuationDb:0.#} dB")).ToList();
        var series = new List<ChartSeries>();
        var refLines = new List<ChartReferenceLine>();

        foreach (var opt in opts.Where(o => o.Enabled))
        {
            bool useRight = assign.UseRightByKey.TryGetValue(opt.Key, out bool r) && r;
            string unitLbl = opt.ChartUnitLabel;
            bool adaptive = opt.IsAdaptivePrecision;

            switch (opt.Key)
            {
                case "gain":
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = agcPts.Select(p => (double?)RfUnits.FromGainDb(p.TotalGainDb, opt.GainUnit)).ToList()
                    });
                    break;

                case "nf":
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = agcPts.Select(p => (double?)RfUnits.FromNfDb(p.TotalNfDb, opt.NfUnit)).ToList()
                    });
                    if (cfg.TargetMaxNfDb.HasValue)
                    {
                        double tgt = RfUnits.FromNfDb(cfg.TargetMaxNfDb.Value, opt.NfUnit);
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"NF ≤ {RfUnits.FormatPointValue(tgt, adaptive)} {unitLbl}",
                            Value = tgt,
                            Color = opt.Color,
                            UseRightAxis = useRight
                        });
                    }
                    break;

                case "iip3":
                    series.Add(new ChartSeries
                    {
                        Name = s.HasIncompleteOip3Data ? $"{opt.DisplayName} ({Pick("缺参", "Inc.")})" : opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        NullTooltipText = s.HasIncompleteOip3Data
                            ? Pick($"有源器件缺少 OIP3（{string.Join("、", eval.Stages.Where(st => s.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))}）",
                                   $"Active stage(s) missing OIP3 ({string.Join(", ", eval.Stages.Where(st => s.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))})")
                            : Pick("当前链路无非线性器件", "No nonlinear stages in chain"),
                        Values = agcPts.Select(p => RfUnits.FromDbm(p.TotalIip3Dbm, opt.PowerUnit, z0)).ToList()
                    });
                    if (s.Direction == ChainDirection.Receive && cfg.TargetMinIip3Dbm.HasValue)
                    {
                        double tgt = RfUnits.FromDbm(cfg.TargetMinIip3Dbm.Value, opt.PowerUnit, z0);
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"IIP3 ≥ {RfUnits.FormatPointValue(tgt, adaptive)} {unitLbl}",
                            Value = tgt,
                            Color = opt.Color,
                            UseRightAxis = useRight
                        });
                    }
                    break;

                case "oip3":
                    series.Add(new ChartSeries
                    {
                        Name = s.HasIncompleteOip3Data ? $"{opt.DisplayName} ({Pick("缺参", "Inc.")})" : opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        NullTooltipText = s.HasIncompleteOip3Data
                            ? Pick($"有源器件缺少 OIP3（{string.Join("、", eval.Stages.Where(st => s.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))}）",
                                   $"Active stage(s) missing OIP3 ({string.Join(", ", eval.Stages.Where(st => s.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))})")
                            : Pick("当前链路无非线性器件", "No nonlinear stages in chain"),
                        Values = agcPts.Select(p => RfUnits.FromDbm(p.TotalOip3Dbm, opt.PowerUnit, z0)).ToList()
                    });
                    if (s.Direction == ChainDirection.Transmit && cfg.TargetMinOip3Dbm.HasValue)
                    {
                        double tgt = RfUnits.FromDbm(cfg.TargetMinOip3Dbm.Value, opt.PowerUnit, z0);
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"OIP3 ≥ {RfUnits.FormatPointValue(tgt, adaptive)} {unitLbl}",
                            Value = tgt,
                            Color = opt.Color,
                            UseRightAxis = useRight
                        });
                    }
                    break;

                case "sfdr":
                    series.Add(new ChartSeries
                    {
                        Name = s.HasIncompleteOip3Data ? $"{opt.DisplayName} ({Pick("缺参", "Inc.")})" : opt.DisplayName,
                        Unit = "dB",
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        NullTooltipText = s.HasIncompleteOip3Data
                            ? Pick($"有源器件缺少 OIP3（{string.Join("、", eval.Stages.Where(st => s.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))}），无法计算 SFDR",
                                   $"Active stage(s) missing OIP3 ({string.Join(", ", eval.Stages.Where(st => s.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))})")
                            : Pick("当前链路无非线性器件", "No nonlinear stages in chain"),
                        Values = agcPts.Select(p => p.SfdrDb).ToList()
                    });
                    break;

                case "pout":
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        StrokeWidth = opt.StrokeWidth,
                        ShowValues = opt.ShowValues,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = agcPts.Select(p => (double?)RfUnits.FromDbm(p.OutputPowerDbm, opt.PowerUnit, z0)).ToList()
                    });
                    if (s.Direction == ChainDirection.Transmit && cfg.TargetMinPoutDbm.HasValue)
                    {
                        double tgt = RfUnits.FromDbm(cfg.TargetMinPoutDbm.Value, opt.PowerUnit, z0);
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"Pout ≥ {RfUnits.FormatPointValue(tgt, adaptive)} {unitLbl}",
                            Value = tgt,
                            Color = opt.Color,
                            UseRightAxis = useRight
                        });
                    }
                    break;
            }
        }

        var p0 = agcPts[0];
        var pEnd = agcPts[^1];
        var anns = new List<ChartPointAnnotation>();
        AgcSweepPoint? recommended = null;
        // B-P1-06: AGC recommendations honor ALL applicable project constraints (Gain, NF, IIP3/OIP3, Pout) before optimizing SFDR/OIP3
        if (s.Direction == ChainDirection.Transmit)
        {
            bool hasTxTarget = cfg.TargetMinPoutDbm.HasValue || cfg.TargetMinOip3Dbm.HasValue || cfg.TargetMinGainDb.HasValue;
            var txCandidates = agcPts.Where(p =>
                (!cfg.TargetMinGainDb.HasValue || p.TotalGainDb >= cfg.TargetMinGainDb.Value - 1e-6)
                && (!cfg.TargetMinPoutDbm.HasValue || p.OutputPowerDbm >= cfg.TargetMinPoutDbm.Value - 1e-6)
                && (!cfg.TargetMinOip3Dbm.HasValue || (!s.HasIncompleteOip3Data && p.TotalOip3Dbm.HasValue && p.TotalOip3Dbm.Value >= cfg.TargetMinOip3Dbm.Value - 1e-6))).ToList();
            if (hasTxTarget)
            {
                recommended = txCandidates
                    .OrderByDescending(p => p.TotalOip3Dbm ?? double.NegativeInfinity)
                    .ThenByDescending(p => p.OutputPowerDbm)
                    .FirstOrDefault();
            }
            string pae0 = p0.PaePct.HasValue ? $" / PAE {p0.PaePct.Value:F1}%" : "";
            string paeEnd = pEnd.PaePct.HasValue ? $" / PAE {pEnd.PaePct.Value:F1}%" : "";
            string recV = recommended?.ControlVoltageV.HasValue == true ? $" · Vctrl {recommended.ControlVoltageV.Value:0.##} V" : "";
            string txRecTxt = recommended != null
                ? Pick(
                    $"  |  达标档位 {txCandidates.Count}/{agcPts.Count} · 推荐 {recommended.AttenuationDb:0.##} dB{recV} (Pout {recommended.OutputPowerDbm:+0.0;-0.0;0.0} dBm)",
                    $"  |  Pass Steps {txCandidates.Count}/{agcPts.Count} · Best {recommended.AttenuationDb:0.##} dB{recV} (Pout {recommended.OutputPowerDbm:+0.0;-0.0;0.0} dBm)")
                : (hasTxTarget ? Pick("  |  无档位同时满足全部 TX 规格门限", "  |  No step meets all TX spec targets") : "");
            InsightText.Text = Pick(
                $"发射功控 S{agcIdx + 1}：{p0.AttenuationDb:0.##} dB (Pout {p0.OutputPowerDbm:+0.0;-0.0;0.0} dBm / OIP3 {OptUnit(p0.TotalOip3Dbm, "dBm")}{pae0}) → {pEnd.AttenuationDb:0.##} dB (Pout {pEnd.OutputPowerDbm:+0.0;-0.0;0.0} dBm / OIP3 {OptUnit(pEnd.TotalOip3Dbm, "dBm")}{paeEnd}){txRecTxt}",
                $"TX ALC S{agcIdx + 1}: {p0.AttenuationDb:0.##} dB (Pout {p0.OutputPowerDbm:+0.0;-0.0;0.0} dBm / OIP3 {OptUnit(p0.TotalOip3Dbm, "dBm")}{pae0}) → {pEnd.AttenuationDb:0.##} dB (Pout {pEnd.OutputPowerDbm:+0.0;-0.0;0.0} dBm / OIP3 {OptUnit(pEnd.TotalOip3Dbm, "dBm")}{paeEnd}){txRecTxt}");
            if (recommended != null)
            {
                int recIdx = agcPts.IndexOf(recommended);
                var poutOpt = opts.FirstOrDefault(o => o.Key == "pout" && o.Enabled);
                var oip3Opt = opts.FirstOrDefault(o => o.Key == "oip3" && o.Enabled);
                var anchorOpt = poutOpt ?? oip3Opt;
                if (recIdx >= 0 && anchorOpt != null)
                {
                    double anchorVal = anchorOpt.Key == "pout"
                        ? RfUnits.FromDbm(recommended.OutputPowerDbm, anchorOpt.PowerUnit, z0)
                        : RfUnits.FromDbm(recommended.TotalOip3Dbm ?? recommended.OutputPowerDbm, anchorOpt.PowerUnit, z0);
                    anns.Add(new ChartPointAnnotation
                    {
                        XIndex = recIdx,
                        YValue = anchorVal,
                        UseRightAxis = assign.UseRightByKey.TryGetValue(anchorOpt.Key, out bool ur) && ur,
                        Badge = recommended.ControlVoltageV.HasValue
                            ? $"★ {recommended.AttenuationDb:0.##} dB ({recommended.ControlVoltageV.Value:0.##}V)"
                            : $"★ {recommended.AttenuationDb:0.##} dB",
                        TooltipDetail = Pick($"★ TX 推荐 {recommended.AttenuationDb:0.##} dB{recV}（{txCandidates.Count}/{agcPts.Count} 档达标 · Pout {recommended.OutputPowerDbm:+0.0;-0.0;0.0} dBm · OIP3 {OptUnit(recommended.TotalOip3Dbm, "dBm")}）", $"★ TX Best {recommended.AttenuationDb:0.##} dB{recV} ({txCandidates.Count}/{agcPts.Count} pass · Pout {recommended.OutputPowerDbm:+0.0;-0.0;0.0} dBm · OIP3 {OptUnit(recommended.TotalOip3Dbm, "dBm")})"),
                        Color = Color.FromRgb(0x05, 0x96, 0x69),
                        ShadeColumn = true
                    });
                }
            }
        }
        else
        {
            bool hasRxTarget = cfg.TargetMaxNfDb.HasValue || cfg.TargetMinGainDb.HasValue || cfg.TargetMinIip3Dbm.HasValue;
            var rxCompliant = agcPts.Where(p =>
                (!cfg.TargetMinGainDb.HasValue || p.TotalGainDb >= cfg.TargetMinGainDb.Value - 1e-6)
                && (!cfg.TargetMaxNfDb.HasValue || p.TotalNfDb <= cfg.TargetMaxNfDb.Value + 1e-6)
                && (!cfg.TargetMinIip3Dbm.HasValue || (!s.HasIncompleteOip3Data && p.TotalIip3Dbm.HasValue && p.TotalIip3Dbm.Value >= cfg.TargetMinIip3Dbm.Value - 1e-6))).ToList();
            var pool = rxCompliant.Count > 0 ? rxCompliant : agcPts;
            recommended = pool.Where(p => p.SfdrDb.HasValue).OrderByDescending(p => p.SfdrDb!.Value).FirstOrDefault() ?? rxCompliant.FirstOrDefault();
            string recV = recommended?.ControlVoltageV.HasValue == true ? $" (Vctrl {recommended.ControlVoltageV.Value:0.##} V)" : "";
            string bestTxt = recommended != null && recommended.SfdrDb.HasValue
                ? (hasRxTarget && rxCompliant.Count == 0
                    ? Pick($"  |  ⚠ 无完全达标档位 · 峰值 SFDR = {recommended.SfdrDb.Value:F1} dB @ {recommended.AttenuationDb:0.##} dB{recV}", $"  |  ⚠ No fully compliant point · Peak SFDR = {recommended.SfdrDb.Value:F1} dB @ {recommended.AttenuationDb:0.##} dB{recV}")
                    : Pick($"  |  {(hasRxTarget ? $"合规({rxCompliant.Count}/{agcPts.Count}) " : "")}最佳 SFDR = {recommended.SfdrDb.Value:F1} dB @ {recommended.AttenuationDb:0.##} dB{recV}", $"  |  {(hasRxTarget ? $"Pass({rxCompliant.Count}/{agcPts.Count}) " : "")}Best SFDR = {recommended.SfdrDb.Value:F1} dB @ {recommended.AttenuationDb:0.##} dB{recV}"))
                : "";
            InsightText.Text = Pick(
                $"扫描对象 S{agcIdx + 1}：{p0.AttenuationDb:0.##} dB (NF {p0.TotalNfDb:F2} / IIP3 {OptUnit(p0.TotalIip3Dbm, "dBm")}) → {pEnd.AttenuationDb:0.##} dB (NF {pEnd.TotalNfDb:F2} / IIP3 {OptUnit(pEnd.TotalIip3Dbm, "dBm")}){bestTxt}",
                $"Stage S{agcIdx + 1}: {p0.AttenuationDb:0.##} dB (NF {p0.TotalNfDb:F2} / IIP3 {OptUnit(p0.TotalIip3Dbm, "dBm")}) → {pEnd.AttenuationDb:0.##} dB (NF {pEnd.TotalNfDb:F2} / IIP3 {OptUnit(pEnd.TotalIip3Dbm, "dBm")}){bestTxt}");
            if (recommended != null && opts.Any(o => o.Key == "sfdr" && o.Enabled))
            {
                int recIdx = agcPts.IndexOf(recommended);
                if (recIdx >= 0 && recommended.SfdrDb.HasValue)
                {
                    anns.Add(new ChartPointAnnotation
                    {
                        XIndex = recIdx,
                        YValue = recommended.SfdrDb.Value,
                        UseRightAxis = assign.UseRightByKey.TryGetValue("sfdr", out bool ur) && ur,
                        Badge = recommended.ControlVoltageV.HasValue
                            ? $"★ {recommended.AttenuationDb:0.##} dB ({recommended.ControlVoltageV.Value:0.##}V)"
                            : $"★ {recommended.AttenuationDb:0.##} dB",
                        TooltipDetail = Pick($"★ 最佳 SFDR {recommended.SfdrDb.Value:F1} dB @ 衰减 {recommended.AttenuationDb:0.##} dB{recV}", $"★ Best SFDR {recommended.SfdrDb.Value:F1} dB @ {recommended.AttenuationDb:0.##} dB{recV}"),
                        Color = Color.FromRgb(0x05, 0x96, 0x69),
                        ShadeColumn = true
                    });
                }
            }
        }

        if (series.Count == 0)
            ChartCanvas.SetEmptyState(
                Pick("未勾选显示曲线", "No Traces Selected"),
                Pick("请在右侧曲线选择面板勾选需要绘制的曲线，或点击「重置」。", "Enable curves in the right selector panel or click Reset."));
        else
            ChartCanvas.SetLineChart(Pick($"AGC 衰减扫描 — {agcLabel}", $"AGC Attenuation Sweep — {agcLabel}"), assign.LeftUnit, xLabels, series, refLines, anns,
                showPointValues: showVals, rightYUnit: assign.RightUnit,
                xAxisTitle: Pick("衰减量 (dB)", "Attenuation (dB)"), xTooltipLabels: xTipLabels);

        bool canApply = recommended != null && agcIdx >= 0 && agcIdx < _app.Project.Stages.Count && _app.Project.Stages[agcIdx].IsTunableAttenuator();
        if (canApply)
        {
            _agcBestStageIdx = agcIdx;
            _agcBestAttenDb = recommended!.AttenuationDb;
            AgcApplyBestBtn.Content = Pick($"应用 {recommended.AttenuationDb:0.##} dB", $"Apply {recommended.AttenuationDb:0.##} dB");
            AgcApplyBestBtn.ToolTip = Pick($"将 S{agcIdx + 1} 设为 {recommended.AttenuationDb:0.##} dB 衰减并写入当前工况（支持撤销）", $"Apply {recommended.AttenuationDb:0.##} dB attenuation to S{agcIdx + 1} in active state (undoable)");
            AgcApplyBestBtn.Visibility = Visibility.Visible;
        }
        else
        {
            _agcBestStageIdx = -1;
            AgcApplyBestBtn.Visibility = Visibility.Collapsed;
        }
        InsightBannerBorder.Visibility = Visibility.Visible;
    }

    private void AgcApplyBest_Click(object sender, RoutedEventArgs e)
    {
        if (_agcBestStageIdx >= 0 && _agcBestStageIdx < _app.Project.Stages.Count)
            _app.SetAttenuationAt(_agcBestStageIdx, _agcBestAttenDb);
    }
}
