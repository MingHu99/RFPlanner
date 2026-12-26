using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public enum LoInjectionRecommendation
{
    None,
    Equal,
    HighSide,
    LowSide
}

public enum MixerSpurHealth
{
    Bypassed,
    Clean,
    Pass,
    Warning,
    Fail
}

public sealed class MixerSpurSummary
{
    public MixerSpurHealth Health { get; init; }
    public double? WorstInBandDbc { get; init; }
    public string? WorstOrder { get; init; }
    public string? WorstFormula { get; init; }
    public int InBandCount { get; init; }
    public double? MarginDb { get; init; }
}

public sealed class LoInjectionOption
{
    public MixerMode Mode { get; init; }
    public bool IsCurrent { get; init; }
    public bool IsFeasible { get; init; }
    public string? InfeasibleReason { get; init; }
    public double? LoFreqMhz { get; init; }
    public double? LoMinMhz { get; init; }
    public double? LoMaxMhz { get; init; }
    public bool IsSweptLo => LoMinMhz.HasValue && LoMaxMhz.HasValue && (LoMaxMhz.Value - LoMinMhz.Value) > 0.1;
    public double? ImageFreqMhz { get; init; }
    public double? ImageLowMhz { get; init; }
    public double? ImageHighMhz { get; init; }
    public double PreselectorRejDb { get; init; }
    public double ImageMarginDb { get; init; }
    public bool ImageOverlapsRfBand { get; init; }
    public double? WorstInBandSpurDbc { get; init; }
    public string? WorstSpurOrder { get; init; }
    public string? WorstSpurFormula { get; init; }
    public int InBandSpurCount { get; init; }
    public bool SpurPasses { get; init; }
    public double? SpurMarginDb { get; init; }
    public bool IsRecommended { get; set; }
}

public sealed class LoInjectionComparison
{
    public bool IsApplicable { get; init; }
    public bool IsUpConvert { get; init; }
    public int StageIndex { get; init; }
    public string StageLabel { get; init; } = "";
    public double FreqInMhz { get; init; }
    public double FreqOutMhz { get; init; }
    public double IfBandwidthMhz { get; init; }
    public double IfLowMhz { get; init; }
    public double IfHighMhz { get; init; }
    public bool AutoTrackLo { get; init; }
    public double ActiveLoMhz { get; init; }
    public double ActiveLoMinMhz { get; init; }
    public double ActiveLoMaxMhz { get; init; }
    public bool ActiveIsSweptLo => (ActiveLoMaxMhz - ActiveLoMinMhz) > 0.1;
    public double ActiveImageMhz { get; init; }
    public double ActiveFilterRejDb { get; init; }
    public double ThresholdDbc { get; init; }
    public LoInjectionOption? HighSide { get; init; }
    public LoInjectionOption? LowSide { get; init; }
    public LoInjectionRecommendation Recommendation { get; init; }
    public string SummaryReason { get; init; } = "";
}

/// <summary>
/// Side-effect-free RF systems engineering advisor that compares High-Side (LO - RF) vs Low-Side (RF - LO)
/// down-conversion injection schemes for a chain mixer at fixed target IF, evaluating exact LO frequency,
/// image band, upstream preselector rejection, and m×n in-band mixer spurs.
/// </summary>
public static class LoInjectionAdvisor
{
    /// <summary>
    /// Fast per-mixer in-band spur summary for the multi-stage frequency plan table's "带内杂散" column.
    /// </summary>
    public static MixerSpurSummary EvaluateMixerSpurSummary(
        ChainProject project,
        EvaluationResult eval,
        int mixerStageIdx,
        double thresholdDbc,
        int maxOrder,
        SpurAnalysisConfig? activeOverrideCfg = null)
    {
        if (mixerStageIdx < 0 || mixerStageIdx >= project.Stages.Count || mixerStageIdx >= eval.Stages.Count)
            return new MixerSpurSummary { Health = MixerSpurHealth.Bypassed };
        var stage = project.Stages[mixerStageIdx];
        var res = eval.Stages[mixerStageIdx];
        if (stage.Mixer == null || res.Bypassed)
            return new MixerSpurSummary { Health = MixerSpurHealth.Bypassed };

        SpurAnalysisConfig cfg;
        if (activeOverrideCfg != null)
        {
            cfg = activeOverrideCfg.Clone();
        }
        else
        {
            var baseCfg = SpurAnalysisConfig.FromChainMixer(project, eval, mixerStageIdx);
            if (baseCfg == null)
                return new MixerSpurSummary { Health = MixerSpurHealth.Bypassed };
            cfg = baseCfg;
            cfg.MaxM = Math.Clamp(maxOrder, 2, 9);
            cfg.MaxN = Math.Clamp(maxOrder, 2, 9);
            cfg.MinDbcThreshold = SpurEngine.ComputeEvaluationMinDbcFloor(cfg.MinDbcThreshold, thresholdDbc);
        }

        cfg.SpectrumMinOverrideMhz = null;
        cfg.SpectrumMaxOverrideMhz = null;
        cfg.ChartRfMinOverrideMhz = null;
        cfg.ChartRfMaxOverrideMhz = null;
        cfg.ChartIfMinOverrideMhz = null;
        cfg.ChartIfMaxOverrideMhz = null;

        var spurRes = SpurEngine.AnalyzeSpurs(cfg, includeCleanWindows: false);
        if (!spurRes.WorstInBandDbc.HasValue || spurRes.InBandSpurs.Count == 0)
        {
            return new MixerSpurSummary
            {
                Health = MixerSpurHealth.Clean,
                InBandCount = 0
            };
        }

        var worst = spurRes.InBandSpurs[0];
        double worstDbc = worst.LevelDbc;
        double margin = thresholdDbc - worstDbc;
        MixerSpurHealth health = !SpurEngine.IsSpurPassing(worstDbc, thresholdDbc)
            ? MixerSpurHealth.Fail
            : worstDbc >= thresholdDbc - 10.0
                ? MixerSpurHealth.Warning
                : MixerSpurHealth.Pass;

        return new MixerSpurSummary
        {
            Health = health,
            WorstInBandDbc = worstDbc,
            WorstOrder = $"{worst.M}×{Math.Abs(worst.N)}",
            WorstFormula = worst.Formula,
            InBandCount = spurRes.InBandSpurs.Count,
            MarginDb = margin
        };
    }

    /// <summary>
    /// Compares High-Side (LO - RF) vs Low-Side (RF - LO) injection for a chain mixer without mutating
    /// the project or evaluation state. Preserves the mixer's current target IF and input RF band.
    /// </summary>
    public static LoInjectionComparison CompareDownConversion(
        ChainProject project,
        EvaluationResult eval,
        int mixerStageIdx,
        double thresholdDbc = -65.0,
        int maxOrder = 7,
        SpurAnalysisConfig? activeOverrideCfg = null,
        bool manualPreRejOverride = false)
    {
        if (mixerStageIdx < 0 || mixerStageIdx >= project.Stages.Count || mixerStageIdx >= eval.Stages.Count)
            return new LoInjectionComparison { IsApplicable = false, StageIndex = mixerStageIdx, ThresholdDbc = thresholdDbc };

        var stage = project.Stages[mixerStageIdx];
        var stageRes = eval.Stages[mixerStageIdx];
        var mixer = stage.Mixer;
        if (mixer == null || stageRes.Bypassed)
            return new LoInjectionComparison { IsApplicable = false, StageIndex = mixerStageIdx, ThresholdDbc = thresholdDbc };

        string stageLabel = $"S{mixerStageIdx + 1} · {stage.Name}";
        double chainFreqIn = stageRes.FreqInMhz;
        double chainLo = stageRes.EffectiveLoFreqMhz ?? mixer.LoFreqMhz;
        double chainFreqOut = stageRes.FreqOutMhz;
        double effBw = activeOverrideCfg?.IfBwMhz ?? Math.Max(eval.Summary.EffectiveBandwidthMhz, 1e-5);
        double? sweepRfLo = activeOverrideCfg != null ? Math.Min(activeOverrideCfg.RfStartMhz, activeOverrideCfg.RfStopMhz) : null;
        double? sweepRfHi = activeOverrideCfg != null ? Math.Max(activeOverrideCfg.RfStartMhz, activeOverrideCfg.RfStopMhz) : null;
        double ifLowMhz = Math.Max(0.0, chainFreqOut - 0.5 * effBw);
        double ifHighMhz = chainFreqOut + 0.5 * effBw;

        bool isUp = mixer.Mode.IsUpConversion();
        var baseCfg = SpurAnalysisConfig.FromChainMixer(project, eval, mixerStageIdx);
        if (baseCfg == null)
            return new LoInjectionComparison { IsApplicable = false, StageIndex = mixerStageIdx, ThresholdDbc = thresholdDbc };

        // Inherit non-frequency analysis assumptions (BW, input/LO power, spur table, manual filter rejection)
        // while keeping input center and target output strictly anchored to the real main-chain operating point
        // so filter image rejection, spur analysis, and 1-click main-chain switching stay 100% aligned.
        if (activeOverrideCfg != null)
        {
            if (double.IsFinite(activeOverrideCfg.IfBwMhz) && activeOverrideCfg.IfBwMhz > 0.0)
                baseCfg.IfBwMhz = activeOverrideCfg.IfBwMhz;
            if (double.IsFinite(activeOverrideCfg.RfInputDbm))
                baseCfg.RfInputDbm = activeOverrideCfg.RfInputDbm;
            if (double.IsFinite(activeOverrideCfg.LoDriveDbm))
                baseCfg.LoDriveDbm = activeOverrideCfg.LoDriveDbm;
            if (activeOverrideCfg.SpurTable != null)
                baseCfg.SpurTable = activeOverrideCfg.SpurTable;
            if (manualPreRejOverride && double.IsFinite(activeOverrideCfg.RfFilterRejectionDb))
                baseCfg.RfFilterRejectionDb = activeOverrideCfg.RfFilterRejectionDb;
        }

        double refRf = chainFreqIn;
        double targetIf = Math.Max(chainFreqOut, 0.0);
        double cmpBw = Math.Max(baseCfg.IfBwMhz, 1e-5);
        baseCfg.RfStartMhz = Math.Max(0.001, refRf - 0.5 * cmpBw);
        baseCfg.RfStopMhz = refRf + 0.5 * cmpBw;
        baseCfg.IfCenterMhz = targetIf;
        baseCfg.LoFreqMhz = chainLo;

        int ord = Math.Clamp(maxOrder, 2, 9);
        baseCfg.MaxM = ord;
        baseCfg.MaxN = ord;
        baseCfg.MinDbcThreshold = SpurEngine.ComputeEvaluationMinDbcFloor(baseCfg.MinDbcThreshold, thresholdDbc);
        baseCfg.SpectrumMinOverrideMhz = null;
        baseCfg.SpectrumMaxOverrideMhz = null;
        baseCfg.ChartRfMinOverrideMhz = null;
        baseCfg.ChartRfMaxOverrideMhz = null;
        baseCfg.ChartIfMinOverrideMhz = null;
        baseCfg.ChartIfMaxOverrideMhz = null;

        if (targetIf < 0.1)
        {
            return new LoInjectionComparison
            {
                IsApplicable = false,
                IsUpConvert = isUp,
                StageIndex = mixerStageIdx,
                StageLabel = stageLabel,
                FreqInMhz = refRf,
                FreqOutMhz = targetIf,
                ActiveLoMhz = chainLo,
                ThresholdDbc = thresholdDbc,
                Recommendation = LoInjectionRecommendation.None,
                SummaryReason = isUp ? Pick("当前输出 RF 无效", "Invalid Output RF") : Pick("当前中频无效", "Invalid IF")
            };
        }

        MixerMode highCandMode = isUp ? MixerMode.UpConvertDiff : MixerMode.HighSideDown;
        MixerMode lowCandMode = isUp ? MixerMode.UpConvert : MixerMode.LowSideDown;

        var highOpt = EvaluateOption(
            project, eval, stage, mixerStageIdx, baseCfg, refRf, targetIf,
            highCandMode, mixer.Mode == highCandMode,
            thresholdDbc, manualPreRejOverride, sweepRfLo, sweepRfHi);

        var lowOpt = EvaluateOption(
            project, eval, stage, mixerStageIdx, baseCfg, refRf, targetIf,
            lowCandMode, mixer.Mode == lowCandMode,
            thresholdDbc, manualPreRejOverride, sweepRfLo, sweepRfHi);

        var (rec, reason) = DecideRecommendation(highOpt, lowOpt, isUp);
        highOpt.IsRecommended = rec == LoInjectionRecommendation.HighSide;
        lowOpt.IsRecommended = rec == LoInjectionRecommendation.LowSide;

        var (actLoMin, actLoMax) = ComputeLoCoverageMhz(
            project, stage, mixerStageIdx, baseCfg.LoFreqMhz, mixer.Mode, targetIf, baseCfg.AutoTrackLo, sweepRfLo, sweepRfHi, cmpBw);

        return new LoInjectionComparison
        {
            IsApplicable = true,
            IsUpConvert = isUp,
            StageIndex = mixerStageIdx,
            StageLabel = stageLabel,
            FreqInMhz = refRf,
            FreqOutMhz = targetIf,
            IfBandwidthMhz = cmpBw,
            IfLowMhz = Math.Max(0.0, targetIf - 0.5 * cmpBw),
            IfHighMhz = targetIf + 0.5 * cmpBw,
            AutoTrackLo = baseCfg.AutoTrackLo,
            ActiveLoMhz = baseCfg.LoFreqMhz,
            ActiveLoMinMhz = actLoMin,
            ActiveLoMaxMhz = actLoMax,
            ActiveImageMhz = FreqPlanEngine.ComputeLocalImageMhz(refRf, baseCfg.LoFreqMhz, mixer.Mode),
            ActiveFilterRejDb = baseCfg.RfFilterRejectionDb,
            ThresholdDbc = thresholdDbc,
            HighSide = highOpt,
            LowSide = lowOpt,
            Recommendation = rec,
            SummaryReason = reason
        };
    }

    private static (double LoMinMhz, double LoMaxMhz) ComputeLoCoverageMhz(
        ChainProject project,
        Stage stage,
        int mixerStageIdx,
        double pointLoMhz,
        MixerMode mode,
        double targetIfMhz,
        bool autoTrackLo,
        double? sweepRfLoMhz,
        double? sweepRfHiMhz,
        double ifBwMhz)
    {
        double minLo = pointLoMhz;
        double maxLo = pointLoMhz;
        bool hasSpan = false;

        if (autoTrackLo && sweepRfLoMhz.HasValue && sweepRfHiMhz.HasValue)
        {
            double rfLo = Math.Min(sweepRfLoMhz.Value, sweepRfHiMhz.Value);
            double rfHi = Math.Max(sweepRfLoMhz.Value, sweepRfHiMhz.Value);
            if (rfHi - rfLo > Math.Max(ifBwMhz * 1.05, 1e-4))
            {
                double loA = mode switch
                {
                    MixerMode.HighSideDown or MixerMode.UpConvertDiff => rfLo + targetIfMhz,
                    MixerMode.LowSideDown => Math.Max(0.0, rfLo - targetIfMhz),
                    MixerMode.UpConvert => Math.Max(0.0, targetIfMhz - rfHi),
                    _ => pointLoMhz
                };
                double loB = mode switch
                {
                    MixerMode.HighSideDown or MixerMode.UpConvertDiff => rfHi + targetIfMhz,
                    MixerMode.LowSideDown => Math.Max(0.0, rfHi - targetIfMhz),
                    MixerMode.UpConvert => Math.Max(0.0, targetIfMhz - rfLo),
                    _ => pointLoMhz
                };
                minLo = Math.Min(loA, loB);
                maxLo = Math.Max(loA, loB);
                hasSpan = maxLo - minLo > 0.1;
            }
        }

        if (!hasSpan && project.States.Count > 1
            && project.States.Any(s => s.CenterFreqMhz.HasValue || s.StageLoOverrides.ContainsKey(stage.Id)))
        {
            double envMin = double.PositiveInfinity;
            double envMax = double.NegativeInfinity;
            for (int si = 0; si < project.States.Count; si++)
            {
                var stEval = CascadeEngine.EvaluateState(project, si);
                if (mixerStageIdx >= stEval.Stages.Count || stEval.Stages[mixerStageIdx].Bypassed) continue;
                double stRf = stEval.Stages[mixerStageIdx].FreqInMhz;
                double stIf = stEval.Stages[mixerStageIdx].FreqOutMhz;
                double stLo = mode == stage.Mixer?.Mode
                    ? (stEval.Stages[mixerStageIdx].EffectiveLoFreqMhz ?? pointLoMhz)
                    : (SpurEngine.ComputeLoForTargetIf(stRf, stIf, mode) ?? pointLoMhz);
                if (stLo > 0.0)
                {
                    envMin = Math.Min(envMin, stLo);
                    envMax = Math.Max(envMax, stLo);
                }
            }
            if (double.IsFinite(envMin) && double.IsFinite(envMax) && envMax - envMin > 0.1)
            {
                minLo = envMin;
                maxLo = envMax;
            }
        }

        return (minLo, maxLo);
    }

    private static LoInjectionOption EvaluateOption(
        ChainProject project,
        EvaluationResult eval,
        Stage stage,
        int mixerStageIdx,
        SpurAnalysisConfig baseCfg,
        double refRfMhz,
        double targetIfMhz,
        MixerMode candidateMode,
        bool modeMatches,
        double thresholdDbc,
        bool manualPreRejOverride,
        double? sweepRfLoMhz,
        double? sweepRfHiMhz)
    {
        double rfLo = Math.Min(baseCfg.RfStartMhz, baseCfg.RfStopMhz);
        double rfHi = Math.Max(baseCfg.RfStartMhz, baseCfg.RfStopMhz);
        double ifBw = Math.Max(baseCfg.IfBwMhz, 1e-5);
        // Align feasibility domain with the actual tuning span used by ComputeLoCoverageMhz so swept-LO
        // schemes never report "Feasible" when one edge of the tuning span violates LO >= 10 MHz or DC foldover.
        double spanLo = rfLo;
        double spanHi = rfHi;
        if (sweepRfLoMhz is double sLo && sweepRfHiMhz is double sHi && Math.Abs(sHi - sLo) > 1e-4)
        {
            spanLo = Math.Min(sLo, sHi);
            spanHi = Math.Max(sLo, sHi);
        }
        bool sweptLo = SpurEngine.ShouldUseSweptLo(baseCfg, spanHi - spanLo, ifBw);

        // Always compute the candidate's true physical sideband LO:
        // Down: High = RF+IF, Low = RF-IF; Up: High(Diff) = RF+IF, Low(Sum) = RF-IF (i.e. targetOut - inputIf).
        // Mark IsCurrent ONLY when both Mode matches AND effective LO actually sits on that sideband.
        double rawCandLo = candidateMode switch
        {
            MixerMode.HighSideDown or MixerMode.UpConvertDiff => refRfMhz + targetIfMhz,
            MixerMode.UpConvert => targetIfMhz - refRfMhz,
            _ => refRfMhz - targetIfMhz
        };
        bool isCurrent = modeMatches
            && baseCfg.LoFreqMhz > 0.0
            && Math.Abs(baseCfg.LoFreqMhz - rawCandLo) < 0.5;
        double? solvedLo = isCurrent
            ? baseCfg.LoFreqMhz
            : SpurEngine.ComputeLoForTargetIf(refRfMhz, targetIfMhz, candidateMode);

        // Check physical feasibility for candidate mode
        if (!isCurrent)
        {
            if (candidateMode == MixerMode.LowSideDown)
            {
                double rawLo = refRfMhz - targetIfMhz;
                if (rawLo <= 0.0)
                {
                    return new LoInjectionOption
                    {
                        Mode = candidateMode,
                        IsCurrent = false,
                        IsFeasible = false,
                        InfeasibleReason = Pick("IF ≥ RF，低本振 LO ≤ 0", "IF ≥ RF (Low-Side LO ≤ 0)")
                    };
                }
                if (rawLo < 10.0)
                {
                    return new LoInjectionOption
                    {
                        Mode = candidateMode,
                        IsCurrent = false,
                        IsFeasible = false,
                        InfeasibleReason = $"LO = {rawLo:0.#} MHz < 10 MHz"
                    };
                }
                if (sweptLo && spanLo - targetIfMhz < 10.0)
                {
                    return new LoInjectionOption
                    {
                        Mode = candidateMode,
                        IsCurrent = false,
                        IsFeasible = false,
                        InfeasibleReason = Pick("低端 RF 扫频导致 LO < 10 MHz", "Low-end RF sweep drives LO < 10 MHz")
                    };
                }
            }
            else if (candidateMode == MixerMode.UpConvert)
            {
                double rawLo = targetIfMhz - refRfMhz;
                if (rawLo <= 0.0)
                {
                    return new LoInjectionOption
                    {
                        Mode = candidateMode,
                        IsCurrent = false,
                        IsFeasible = false,
                        InfeasibleReason = Pick("输出 RF ≤ 输入 IF，低本振上变频 LO ≤ 0", "RF Out ≤ IF In (Low-LO Up-Conv LO ≤ 0)")
                    };
                }
                if (rawLo < 10.0)
                {
                    return new LoInjectionOption
                    {
                        Mode = candidateMode,
                        IsCurrent = false,
                        IsFeasible = false,
                        InfeasibleReason = $"LO = {rawLo:0.#} MHz < 10 MHz"
                    };
                }
                if (sweptLo && targetIfMhz - spanHi < 10.0)
                {
                    return new LoInjectionOption
                    {
                        Mode = candidateMode,
                        IsCurrent = false,
                        IsFeasible = false,
                        InfeasibleReason = Pick("高端 IF 扫频导致 LO < 10 MHz", "High-end IF sweep drives LO < 10 MHz")
                    };
                }
            }
            else if (!solvedLo.HasValue)
            {
                return new LoInjectionOption
                {
                    Mode = candidateMode,
                    IsCurrent = false,
                    IsFeasible = false,
                    InfeasibleReason = Pick("本振频率低于 10 MHz", "LO frequency < 10 MHz")
                };
            }
        }

        if (!solvedLo.HasValue || solvedLo.Value <= 0.0)
        {
            return new LoInjectionOption
            {
                Mode = candidateMode,
                IsCurrent = isCurrent,
                IsFeasible = false,
                InfeasibleReason = Pick("不可实现", "Infeasible")
            };
        }

        if (!SpurEngine.IsIfAchievableAcrossSpan(spanLo, spanHi, targetIfMhz, candidateMode, ifBw / 2, sweptLo))
        {
            return new LoInjectionOption
            {
                Mode = candidateMode,
                IsCurrent = isCurrent,
                IsFeasible = false,
                InfeasibleReason = Pick("请调整输出频率，避免通带触及直流或本振越界", "Adjust output freq to avoid DC foldover or LO out of range")
            };
        }
        double candLo = solvedLo.Value;
        double fImg = FreqPlanEngine.ComputeLocalImageMhz(refRfMhz, candLo, candidateMode);

        // Evaluate actual upstream preselector rejection at THIS candidate's image band (unless manually overridden)
        double preRejDb = manualPreRejOverride
            ? baseCfg.RfFilterRejectionDb
            : SpurAnalysisConfig.EvaluateMixerImageBandRejection(
                project, eval, mixerStageIdx, ifBw,
                modeOverride: candidateMode, loOverrideMhz: candLo).TotalRejectionDb;

        var candCfg = baseCfg.Clone();
        candCfg.Mode = candidateMode;
        candCfg.LoFreqMhz = candLo;
        candCfg.IfCenterMhz = targetIfMhz;
        candCfg.RfFilterRejectionDb = preRejDb;

        var spurRes = SpurEngine.AnalyzeSpurs(candCfg, includeCleanWindows: false);

        double imgLo = spurRes.ImageLowMhz;
        double imgHi = spurRes.ImageHighMhz;
        bool imgOverlapsRf = candidateMode.IsUpConversion()
            ? (imgLo <= spurRes.IfHighMhz && imgHi >= spurRes.IfLowMhz)
            : (imgLo <= rfHi && imgHi >= rfLo);
        double reqImgRejDb = project.Config.RequiredImageFilterRejectionDb() ?? Math.Abs(thresholdDbc);
        double imgMarginDb = preRejDb - reqImgRejDb;

        SpurProduct? worstSpur = spurRes.InBandSpurs.Count > 0 ? spurRes.InBandSpurs[0] : null;
        double? worstDbc = spurRes.WorstInBandDbc;
        bool spurPasses = !worstDbc.HasValue || SpurEngine.IsSpurPassing(worstDbc.Value, thresholdDbc);
        double? spurMargin = worstDbc.HasValue ? thresholdDbc - worstDbc.Value : null;

        var (loMinMhz, loMaxMhz) = ComputeLoCoverageMhz(
            project, stage, mixerStageIdx, candLo, candidateMode, targetIfMhz, baseCfg.AutoTrackLo, sweepRfLoMhz, sweepRfHiMhz, ifBw);

        return new LoInjectionOption
        {
            Mode = candidateMode,
            IsCurrent = isCurrent,
            IsFeasible = true,
            LoFreqMhz = candLo,
            LoMinMhz = loMinMhz,
            LoMaxMhz = loMaxMhz,
            ImageFreqMhz = fImg,
            ImageLowMhz = imgLo,
            ImageHighMhz = imgHi,
            PreselectorRejDb = preRejDb,
            ImageMarginDb = imgMarginDb,
            ImageOverlapsRfBand = imgOverlapsRf,
            WorstInBandSpurDbc = worstDbc,
            WorstSpurOrder = worstSpur != null ? $"{worstSpur.M}×{Math.Abs(worstSpur.N)}" : null,
            WorstSpurFormula = worstSpur?.Formula,
            InBandSpurCount = spurRes.InBandSpurs.Count,
            SpurPasses = spurPasses,
            SpurMarginDb = spurMargin
        };
    }

    private static (LoInjectionRecommendation Rec, string Reason) DecideRecommendation(
        LoInjectionOption high,
        LoInjectionOption low,
        bool isUp = false)
    {
        if (!high.IsFeasible && !low.IsFeasible)
            return (LoInjectionRecommendation.None, Pick("两方案均不可行", "Both infeasible"));
        if (high.IsFeasible && !low.IsFeasible)
            return (LoInjectionRecommendation.HighSide, Pick("低本振不可行", "Low-Side infeasible"));
        if (!high.IsFeasible && low.IsFeasible)
            return (LoInjectionRecommendation.LowSide, Pick("高本振不可行", "High-Side infeasible"));

        // 1. In-band spur compliance is primary RF planning criterion
        if (high.SpurPasses != low.SpurPasses)
            return high.SpurPasses
                ? (LoInjectionRecommendation.HighSide, Pick("带内杂散达标", "In-band spurs pass"))
                : (LoInjectionRecommendation.LowSide, Pick("带内杂散达标", "In-band spurs pass"));

        // 2. Completely spur-free beats having in-band spurs
        bool highClean = !high.WorstInBandSpurDbc.HasValue;
        bool lowClean = !low.WorstInBandSpurDbc.HasValue;
        if (highClean != lowClean)
            return highClean
                ? (LoInjectionRecommendation.HighSide, Pick("无带内杂散", "Spur-free"))
                : (LoInjectionRecommendation.LowSide, Pick("无带内杂散", "Spur-free"));

        // 3. Materially cleaner worst in-band spur (>= 3 dB better)
        if (high.WorstInBandSpurDbc.HasValue && low.WorstInBandSpurDbc.HasValue)
        {
            double diff = low.WorstInBandSpurDbc.Value - high.WorstInBandSpurDbc.Value;
            if (diff >= 3.0)
                return (LoInjectionRecommendation.HighSide, Pick($"杂散低 {diff:0.#} dB", $"Spurs {diff:0.#} dB lower"));
            if (diff <= -3.0)
                return (LoInjectionRecommendation.LowSide, Pick($"杂散低 {-diff:0.#} dB", $"Spurs {-diff:0.#} dB lower"));
        }

        // 4. Avoid image falling into desired passband
        if (high.ImageOverlapsRfBand != low.ImageOverlapsRfBand)
            return !high.ImageOverlapsRfBand
                ? (LoInjectionRecommendation.HighSide, isUp ? Pick("镜像避开输出带", "Image avoids RF out band") : Pick("镜像避开输入带", "Image avoids RF band"))
                : (LoInjectionRecommendation.LowSide, isUp ? Pick("镜像避开输出带", "Image avoids RF out band") : Pick("镜像避开输入带", "Image avoids RF band"));

        // 5. Materially better filter image rejection (>= 6 dB)
        double rejDiff = high.PreselectorRejDb - low.PreselectorRejDb;
        if (rejDiff >= 6.0)
            return (LoInjectionRecommendation.HighSide, isUp ? Pick($"后级抑高 {rejDiff:0.#} dB", $"Post-filter +{rejDiff:0.#} dB") : Pick($"预选抑高 {rejDiff:0.#} dB", $"Preselector +{rejDiff:0.#} dB"));
        if (rejDiff <= -6.0)
            return (LoInjectionRecommendation.LowSide, isUp ? Pick($"后级抑高 {-rejDiff:0.#} dB", $"Post-filter +{-rejDiff:0.#} dB") : Pick($"预选抑高 {-rejDiff:0.#} dB", $"Preselector +{-rejDiff:0.#} dB"));

        return (LoInjectionRecommendation.Equal, Pick("指标相当", "Comparable"));
    }
}
