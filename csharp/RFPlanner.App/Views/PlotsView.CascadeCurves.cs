using System.Windows;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class PlotsView
{
    private void RenderCascadeCurves(
        EvaluationResult eval,
        ChainSummary s,
        SystemConfig cfg,
        double z0,
        List<string> stageLabels,
        bool showVals,
        Color redSpec,
        Color greenSpec,
        Color warnAmber,
        Func<HashSet<int>?, HashSet<int>?, List<ChartStageAxisItem>> buildStageAxisItems)
    {
        var opts = _app.CascadeCurveOptions;
        var keysWithData = new HashSet<string>(StringComparer.Ordinal);
        if (eval.Stages.Count > 0)
        {
            keysWithData.Add("pout");
            keysWithData.Add("cum_gain");
            keysWithData.Add("cum_nf");
            keysWithData.Add("noise_out");
            if (eval.Stages.Any(st => st.CumOp1dbDbm.HasValue && double.IsFinite(st.CumOp1dbDbm.Value))) keysWithData.Add("cum_op1");
            if (eval.Stages.Any(st => st.CumOip3Dbm.HasValue && double.IsFinite(st.CumOip3Dbm.Value))) keysWithData.Add("cum_oip3");
            if (eval.Stages.Any(st => st.CumIip3Dbm.HasValue && double.IsFinite(st.CumIip3Dbm.Value))) keysWithData.Add("cum_iip3");
        }
        var assign = PlotAxisResolver.AssignAxes(opts, keysWithData);
        CurveSelector.Bind(opts, assign);

        // Always inspect physical Rapp compression so compressed stages are clearly marked with icons
        // even when global EnableCompressionPropagation is off in System Settings (zero Project.Clone!).
        EvaluationResult compEval = eval;
        if (!cfg.EnableCompressionPropagation)
        {
            bool maybeNonLinear = eval.Stages.Any(st =>
                !st.Bypassed && (st.LimiterClamped
                    || st.Status != LevelStatus.Normal
                    || (st.BackoffToP1db is double b && b <= 6.0)));
            if (maybeNonLinear)
            {
                int? stIdx = _app.Project.States.Count == 0
                    ? null
                    : Math.Clamp(_app.Project.ActiveState, 0, _app.Project.States.Count - 1);
                if (_compProbeCache is { } cp && cp.PRev == _app.ProjectRev && cp.SRev == _app.S2pRev && cp.StIdx == stIdx)
                    compEval = cp.Eval;
                else
                {
                    compEval = CascadeEngine.EvaluateState(_app.Project, stIdx, compressionOverride: true, s2pMap: _app.S2pMap);
                    _compProbeCache = (_app.ProjectRev, _app.S2pRev, stIdx, compEval);
                }
            }
        }

        var compressedStages = new HashSet<int>();
        var nearStages = new HashSet<int>();
        var idealLinearDbm = new List<double>(eval.Stages.Count);
        var actualPoutDbm = new List<double>(eval.Stages.Count);
        var stageCompList = new List<double>(eval.Stages.Count);
        var cumCompList = new List<double>(eval.Stages.Count);
        bool anyCompressed = false;
        StageResult? firstCompressedStage = null;
        double firstCompressedStageDb = 0.0;
        double maxCumCompDb = 0.0;

        var maxPinStages = new HashSet<int>();
        for (int i = 0; i < eval.Stages.Count; i++)
        {
            var st = eval.Stages[i];
            var cSt = i < compEval.Stages.Count ? compEval.Stages[i] : st;
            double idealLin = s.EffectivePinDbm + st.CumGainDb;
            idealLinearDbm.Add(idealLin);
            actualPoutDbm.Add(cSt.PoutDbm);

            double stageComp = Math.Max(0.0, cSt.PoutLinearDbm - cSt.PoutDbm);
            double cumComp = Math.Max(0.0, idealLin - cSt.PoutDbm);
            stageCompList.Add(stageComp);
            cumCompList.Add(cumComp);
            if (!st.Bypassed && cumComp > maxCumCompDb) maxCumCompDb = cumComp;

            // B-P1-01: Keep input-rating overdrive (Pin > MaxPin) strictly distinct from nonlinear gain compression;
            // never infer physical states by matching localized StatusReason text.
            bool isOverOp1 = !st.Bypassed && st.BackoffToP1db.HasValue && st.BackoffToP1db.Value <= 0.0;
            bool isMaxPin = !st.Bypassed && i < _app.Project.Stages.Count
                && _app.Project.Stages[i].MaxPinDbm is double mp && st.PinDbm > mp + 1e-6;
            bool isComp = !st.Bypassed && (st.LimiterClamped || stageComp >= 0.25 || isOverOp1);
            bool isNear = !st.Bypassed && !isComp && !st.SfbAllDisabled
                && ((st.BackoffToP1db is double bo && bo <= CascadeEngine.NearCompressionMarginDb) || stageComp >= 0.10);
            if (isMaxPin) maxPinStages.Add(i);
            if (isComp || cumComp >= 0.20) anyCompressed = true;

            if (isComp)
            {
                compressedStages.Add(i);
                if (firstCompressedStage == null)
                {
                    firstCompressedStage = st;
                    firstCompressedStageDb = stageComp;
                }
            }
            else if (isNear)
            {
                nearStages.Add(i);
            }
        }

        double bwHz = Math.Max(s.EffectiveBandwidthMhz * 1e6, 1.0);
        double tSourceK = Math.Max(s.EffectiveTempK, 1.0);
        double StageNoiseOutDbm(StageResult st)
        {
            double fLin = CascadeEngine.DbToLin(st.CumNfDb);
            double effSysTempK = tSourceK + Math.Max(fLin - 1.0, 0.0) * CascadeEngine.T0Kelvin;
            return 10.0 * Math.Log10(CascadeEngine.KBoltzmann * effSysTempK * 1000.0)
                + 10.0 * Math.Log10(bwHz)
                + st.CumGainDb;
        }

        var enabledOpts = opts.Where(o => o.Enabled).ToList();
        var series = new List<ChartSeries>();
        var refLines = new List<ChartReferenceLine>();
        var annotations = new List<ChartPointAnnotation>();
        bool allowFill = enabledOpts.Count <= 3;

        foreach (var opt in enabledOpts)
        {
            bool useRight = assign.UseRightByKey.TryGetValue(opt.Key, out bool r) && r;
            string unitLbl = opt.ChartUnitLabel;
            bool adaptive = opt.IsAdaptivePrecision;

            switch (opt.Key)
            {
                case "pout":
                    var pu = opt.PowerUnit;
                    series.Add(new ChartSeries
                    {
                        // B-P1-02: Distinguish live compressed Pout vs compression-prediction overlay when propagation toggle is off
                        Name = anyCompressed
                            ? (cfg.EnableCompressionPropagation
                                ? Pick("压缩输出 Pout", "Compressed Pout")
                                : Pick("压缩预测 Pout", "Comp. Predicted Pout"))
                            : Pick("输出电平 Pout", "Output Pout"),
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        FillArea = allowFill,
                        ShowValues = opt.ShowValues,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = eval.Stages.Select((st, idx) =>
                            (double?)RfUnits.FromDbm(anyCompressed ? actualPoutDbm[idx] : st.PoutDbm, pu, z0)).ToList()
                    });
                    if (anyCompressed)
                    {
                        series.Add(new ChartSeries
                        {
                            Name = cfg.EnableCompressionPropagation
                                ? Pick("理想线性输出", "Ideal Linear Pout")
                                : Pick("当前线性输出 (未开压缩传播)", "Current Linear Pout (Comp. Off)"),
                            Unit = unitLbl,
                            Color = Color.FromRgb(0x94, 0xA3, 0xB8),
                            LineStyle = ChartLineStyle.Dot,
                            Marker = ChartMarkerShape.None,
                            ShowValues = false,
                            StrokeWidth = 1.7,
                            UseRightAxis = useRight,
                            AdaptivePrecision = adaptive,
                            Values = idealLinearDbm.Select(v => (double?)RfUnits.FromDbm(v, pu, z0)).ToList()
                        });
                    }
                    for (int i = 0; i < eval.Stages.Count; i++)
                    {
                        var st = eval.Stages[i];
                        bool overMaxPin = maxPinStages.Contains(i);
                        if (compressedStages.Contains(i))
                        {
                            string boStr = st.BackoffToP1db.HasValue ? Pick($" · 距OP1dB {st.BackoffToP1db.Value:+0.0;-0.0;0.0} dB", $" · OP1dB Margin {st.BackoffToP1db.Value:+0.0;-0.0;0.0} dB") : "";
                            string mpStr = overMaxPin ? Pick(" · ⚠ 超最大输入额定值", " · ⚠ Exceeds Max Pin") : "";
                            annotations.Add(new ChartPointAnnotation
                            {
                                XIndex = i,
                                YValue = RfUnits.FromDbm(actualPoutDbm[i], pu, z0),
                                SecondaryYValue = RfUnits.FromDbm(idealLinearDbm[i], pu, z0),
                                Badge = "",
                                TooltipDetail = Pick(
                                    $"◆ {(st.LimiterClamped ? "限幅器钳位" : "非线性压缩")}：本级 -{stageCompList[i]:F2} dB · 累计 -{cumCompList[i]:F2} dB{boStr}{mpStr}",
                                    $"◆ {(st.LimiterClamped ? "Limiter Clamped" : "Compression")}: Stage -{stageCompList[i]:F2} dB · Cum -{cumCompList[i]:F2} dB{boStr}{mpStr}"),
                                Color = redSpec,
                                Icon = ChartAnnotationIcon.CompressionDiamond,
                                ShadeColumn = true,
                                UseRightAxis = useRight
                            });
                        }
                        else if (overMaxPin)
                        {
                            double mpLim = _app.Project.Stages[i].MaxPinDbm!.Value;
                            double excess = st.PinDbm - mpLim;
                            annotations.Add(new ChartPointAnnotation
                            {
                                XIndex = i,
                                YValue = RfUnits.FromDbm(anyCompressed ? actualPoutDbm[i] : st.PoutDbm, pu, z0),
                                Badge = "",
                                TooltipDetail = Pick(
                                    $"▲ 超最大输入额定值：Pin {st.PinDbm:+0.0;-0.0;0.0} dBm > MaxPin {mpLim:+0.0;-0.0;0.0} dBm (+{excess:F1} dB，无增益压缩)",
                                    $"▲ Input Rating Exceeded: Pin {st.PinDbm:+0.0;-0.0;0.0} dBm > MaxPin {mpLim:+0.0;-0.0;0.0} dBm (+{excess:F1} dB, no gain compression)"),
                                Color = redSpec,
                                Icon = ChartAnnotationIcon.WarningTriangle,
                                ShadeColumn = true,
                                UseRightAxis = useRight
                            });
                        }
                        else if (nearStages.Contains(i))
                        {
                            string boTxt = st.BackoffToP1db.HasValue ? $"{st.BackoffToP1db.Value:F1} dB" : Pick("低裕量", "Low margin");
                            annotations.Add(new ChartPointAnnotation
                            {
                                XIndex = i,
                                YValue = RfUnits.FromDbm(actualPoutDbm[i], pu, z0),
                                SecondaryYValue = cumCompList[i] >= 0.15 ? RfUnits.FromDbm(idealLinearDbm[i], pu, z0) : null,
                                Badge = "",
                                TooltipDetail = Pick(
                                    $"▲ 临近 1 dB 压缩点：距 OP1dB 裕量 {boTxt}{(stageCompList[i] >= 0.05 ? $" · 本级压缩 -{stageCompList[i]:F2} dB" : "")}",
                                    $"▲ Near 1 dB Compression: Margin {boTxt}{(stageCompList[i] >= 0.05 ? $" · Stage Comp -{stageCompList[i]:F2} dB" : "")}"),
                                Color = warnAmber,
                                Icon = ChartAnnotationIcon.WarningTriangle,
                                ShadeColumn = true,
                                UseRightAxis = useRight
                            });
                        }
                    }
                    // B-P1-07: Only plot TX Pout spec reference line in Transmit direction
                    if (s.Direction == ChainDirection.Transmit && cfg.TargetMinPoutDbm.HasValue)
                    {
                        double tgt = RfUnits.FromDbm(cfg.TargetMinPoutDbm.Value, pu, z0);
                        refLines.Add(new ChartReferenceLine
                        {
                            Label = $"Pout ≥ {RfUnits.FormatPointValue(tgt, adaptive)} {unitLbl}",
                            Value = tgt,
                            Color = opt.Color,
                            UseRightAxis = useRight
                        });
                    }
                    break;

                case "cum_op1":
                    series.Add(new ChartSeries
                    {
                        Name = eval.Summary.HasIncompleteOp1dbData
                            ? $"{opt.DisplayName} ({Pick("缺参", "Inc.")})"
                            : opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        ShowValues = opt.ShowValues,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        NullTooltipText = eval.Summary.HasIncompleteOp1dbData
                            ? Pick($"有源器件缺少 OP1dB（{string.Join("、", eval.Stages.Where(st => eval.Summary.MissingOp1dbStageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))}）",
                                   $"Active stage(s) missing OP1dB ({string.Join(", ", eval.Stages.Where(st => eval.Summary.MissingOp1dbStageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))})")
                            : Pick("尚未引入非线性器件", "No nonlinear stage yet"),
                        Values = eval.Stages.Select(st => RfUnits.FromDbm(st.CumOp1dbDbm, opt.PowerUnit, z0)).ToList()
                    });
                    break;

                case "cum_gain":
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        FillArea = allowFill && enabledOpts.Count == 1,
                        ShowValues = opt.ShowValues,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = eval.Stages.Select(st => (double?)RfUnits.FromGainDb(st.CumGainDb, opt.GainUnit)).ToList()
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

                case "cum_nf":
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        FillArea = allowFill && enabledOpts.Count == 1,
                        ShowValues = opt.ShowValues,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = eval.Stages.Select(st => (double?)RfUnits.FromNfDb(st.CumNfDb, opt.NfUnit)).ToList()
                    });
                    // B-P1-07: Only plot RX NF spec line in Receive direction
                    if (s.Direction == ChainDirection.Receive && cfg.TargetMaxNfDb.HasValue)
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

                case "cum_oip3":
                    series.Add(new ChartSeries
                    {
                        Name = eval.Summary.HasIncompleteOip3Data
                            ? $"{opt.DisplayName} ({Pick("缺参", "Inc.")})"
                            : opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        ShowValues = opt.ShowValues,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        NullTooltipText = eval.Summary.HasIncompleteOip3Data
                            ? Pick($"有源器件缺少 OIP3（{string.Join("、", eval.Stages.Where(st => eval.Summary.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))}）",
                                   $"Active stage(s) missing OIP3 ({string.Join(", ", eval.Stages.Where(st => eval.Summary.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))})")
                            : Pick("前级均为线性无源", "All prior stages linear passive"),
                        Values = eval.Stages.Select(st => RfUnits.FromDbm(st.CumOip3Dbm, opt.PowerUnit, z0)).ToList()
                    });
                    // B-P1-07: Only plot TX OIP3 spec line in Transmit direction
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

                case "cum_iip3":
                    series.Add(new ChartSeries
                    {
                        Name = eval.Summary.HasIncompleteOip3Data
                            ? $"{opt.DisplayName} ({Pick("缺参", "Inc.")})"
                            : opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        ShowValues = opt.ShowValues,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        NullTooltipText = eval.Summary.HasIncompleteOip3Data
                            ? Pick($"有源器件缺少 OIP3（{string.Join("、", eval.Stages.Where(st => eval.Summary.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))}）",
                                   $"Active stage(s) missing OIP3 ({string.Join(", ", eval.Stages.Where(st => eval.Summary.MissingOip3StageIds.Contains(st.Id)).Select(st => $"S{st.Index}").Take(3))})")
                            : Pick("前级均为线性无源", "All prior stages linear passive"),
                        Values = eval.Stages.Select(st => RfUnits.FromDbm(st.CumIip3Dbm, opt.PowerUnit, z0)).ToList()
                    });
                    // B-P1-07: Only plot RX IIP3 spec line in Receive direction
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

                case "noise_out":
                    series.Add(new ChartSeries
                    {
                        Name = opt.DisplayName,
                        Unit = unitLbl,
                        Color = opt.Color,
                        LineStyle = opt.EffectiveLineStyle,
                        Marker = opt.Marker,
                        ShowValues = opt.ShowValues,
                        StrokeWidth = opt.StrokeWidth,
                        UseRightAxis = useRight,
                        AdaptivePrecision = adaptive,
                        Values = eval.Stages.Select(st => (double?)RfUnits.FromDbm(StageNoiseOutDbm(st), opt.PowerUnit, z0)).ToList()
                    });
                    break;
            }
        }

        string title = enabledOpts.Count == 0
            ? Pick("逐级级联曲线", "Stage-by-Stage Cascade")
            : enabledOpts.Count <= 3
                ? Pick($"逐级级联：{string.Join(" / ", enabledOpts.Select(o => o.DisplayName))}", $"Cascade: {string.Join(" / ", enabledOpts.Select(o => o.DisplayName))}")
                : Pick($"逐级级联多曲线叠加（已选 {enabledOpts.Count} 项）", $"Cascade Overlay ({enabledOpts.Count} traces)");

        if (series.Count == 0)
        {
            ChartCanvas.SetEmptyState(
                Pick("未勾选显示曲线", "No Traces Selected"),
                Pick("请在右侧曲线面板勾选至少一条曲线，或点击「重置」恢复默认叠加视图。", "Enable at least one trace in the right panel or click Reset."));
        }
        else
        {
            ChartCanvas.SetLineChart(
                title,
                assign.LeftUnit,
                stageLabels,
                series,
                referenceLines: refLines,
                pointAnnotations: annotations,
                showPointValues: showVals,
                stageAxisItems: buildStageAxisItems(compressedStages, nearStages),
                rightYUnit: assign.RightUnit);
        }

        if (firstCompressedStage != null)
        {
            double endPoutComp = compEval.Summary.OutputPowerDbm;
            string compModeNote = cfg.EnableCompressionPropagation
                ? ""
                : Pick("（压缩预测参考，顶部 KPI 为线性模型）", " (predicted; top KPI is linear)");
            InsightText.Text = Pick(
                $"压缩告警：首压缩级 S{firstCompressedStage.Index} {firstCompressedStage.Name} (-{firstCompressedStageDb:F1} dB) · 末端累计压缩 -{maxCumCompDb:F1} dB ({s.EffectivePinDbm + s.TotalGainDb:+0.0;-0.0;0.0} → {endPoutComp:+0.0;-0.0;0.0} dBm){compModeNote}",
                $"Compression Alert: First S{firstCompressedStage.Index} {firstCompressedStage.Name} (-{firstCompressedStageDb:F1} dB) · Total -{maxCumCompDb:F1} dB ({s.EffectivePinDbm + s.TotalGainDb:+0.0;-0.0;0.0} → {endPoutComp:+0.0;-0.0;0.0} dBm){compModeNote}");
            InsightBannerBorder.Visibility = Visibility.Visible;
        }
        else if (maxPinStages.Count > 0)
        {
            int mpIdx = maxPinStages.Min();
            var mpSt = eval.Stages[mpIdx];
            InsightText.Text = Pick(
                $"输入额定告警：S{mpSt.Index} {mpSt.Name} 输入 {mpSt.PinDbm:+0.0;-0.0;0.0} dBm 超过 MaxPin 额定值（未触发增益压缩）",
                $"Input Rating Alert: S{mpSt.Index} {mpSt.Name} Pin {mpSt.PinDbm:+0.0;-0.0;0.0} dBm exceeds MaxPin rating (no gain compression)");
            InsightBannerBorder.Visibility = Visibility.Visible;
        }
        else
        {
            InsightText.Text = "";
            InsightBannerBorder.Visibility = Visibility.Collapsed;
        }
    }
}
