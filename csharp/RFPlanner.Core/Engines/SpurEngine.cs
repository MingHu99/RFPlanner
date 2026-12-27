using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public enum SpurSeverity
{
    Critical,
    Warning,
    Minor
}

public sealed class SpurAnalysisConfig
{
    public double RfStartMhz { get; set; }
    public double RfStopMhz { get; set; }
    public double IfCenterMhz { get; set; }
    public double IfBwMhz { get; set; }
    public double LoFreqMhz { get; set; }
    public double LoDriveDbm { get; set; } = 13.0;
    public double RfInputDbm { get; set; } = -30.0;
    public double ConversionGainDb { get; set; } = -8.0;
    public MixerMode Mode { get; set; } = MixerMode.HighSideDown;
    /// <summary>When true, models a swept/tracked-LO superheterodyne where fLO(fRF) tunes continuously across [RfStartMhz, RfStopMhz] to keep IfCenterMhz constant.</summary>
    public bool AutoTrackLo { get; set; }
    public int MaxM { get; set; } = 7;
    public int MaxN { get; set; } = 7;
    public double MinDbcThreshold { get; set; } = -110.0;
    public double RfFilterRejectionDb { get; set; }
    public MixerSpurTable SpurTable { get; set; } = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
    /// <summary>Optional display-viewport overrides for interactive wheel zoom/pan (never alter InBandSpurs or RF/IF config).</summary>
    public double? SpectrumMinOverrideMhz { get; set; }
    public double? SpectrumMaxOverrideMhz { get; set; }
    public double? ChartRfMinOverrideMhz { get; set; }
    public double? ChartRfMaxOverrideMhz { get; set; }
    public double? ChartIfMinOverrideMhz { get; set; }
    public double? ChartIfMaxOverrideMhz { get; set; }

    public SpurAnalysisConfig Clone() => new()
    {
        RfStartMhz = RfStartMhz,
        RfStopMhz = RfStopMhz,
        IfCenterMhz = IfCenterMhz,
        IfBwMhz = IfBwMhz,
        LoFreqMhz = LoFreqMhz,
        LoDriveDbm = LoDriveDbm,
        RfInputDbm = RfInputDbm,
        ConversionGainDb = ConversionGainDb,
        Mode = Mode,
        AutoTrackLo = AutoTrackLo,
        MaxM = MaxM,
        MaxN = MaxN,
        MinDbcThreshold = MinDbcThreshold,
        RfFilterRejectionDb = RfFilterRejectionDb,
        SpurTable = SpurTable?.Clone() ?? MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced),
        SpectrumMinOverrideMhz = SpectrumMinOverrideMhz,
        SpectrumMaxOverrideMhz = SpectrumMaxOverrideMhz,
        ChartRfMinOverrideMhz = ChartRfMinOverrideMhz,
        ChartRfMaxOverrideMhz = ChartRfMaxOverrideMhz,
        ChartIfMinOverrideMhz = ChartIfMinOverrideMhz,
        ChartIfMaxOverrideMhz = ChartIfMaxOverrideMhz
    };

    public static SpurAnalysisConfig? FromChainMixer(ChainProject project, EvaluationResult eval, int mixerStageIdx)
    {
        if (mixerStageIdx < 0 || mixerStageIdx >= project.Stages.Count || mixerStageIdx >= eval.Stages.Count)
            return null;
        var stage = project.Stages[mixerStageIdx];
        if (stage.Mixer == null) return null;
        var res = eval.Stages[mixerStageIdx];
        if (res.Bypassed) return null;
        double effBw = Math.Max(eval.Summary.EffectiveBandwidthMhz, 1e-5);
        double halfBw = effBw * 0.5;
        double rfBandLo = Math.Max(res.FreqInMhz - halfBw, 1e-5);
        double rfBandHi = Math.Max(res.FreqInMhz + halfBw, rfBandLo + 1e-5);
        OperatingState? activeState = CascadeEngine.ResolveEvalOperatingState(project, eval);
        double preFilterRej = EvaluateMixerImageBandRejection(project, eval, mixerStageIdx, effBw).TotalRejectionDb;

        bool hasStateLoOverride = activeState != null
            && activeState.StageLoOverrides.TryGetValue(stage.Id, out double ovLo)
            && ovLo > 0.0;

        return new SpurAnalysisConfig
        {
            RfStartMhz = rfBandLo,
            RfStopMhz = rfBandHi,
            IfCenterMhz = res.FreqOutMhz,
            IfBwMhz = effBw,
            LoFreqMhz = res.EffectiveLoFreqMhz ?? stage.Mixer.LoFreqMhz,
            LoDriveDbm = stage.Mixer.LoDriveDbm,
            RfInputDbm = res.PinDbm,
            ConversionGainDb = res.StageGainDb,
            Mode = stage.Mixer.Mode,
            AutoTrackLo = stage.Mixer.AutoTrackLo && !hasStateLoOverride,
            MaxM = 7,
            MaxN = 7,
            MinDbcThreshold = -110.0,
            RfFilterRejectionDb = preFilterRej,
            SpurTable = (stage.Mixer.SpurTable ?? MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced)).Clone()
        };
    }

    /// <summary>
    /// Evaluates the worst-case (minimum) image-band filter rejection across the full signal bandwidth
    /// for a mixer stage (upstream pre-mixer filters for downconverters; downstream post-mixer filters
    /// for upconverter output lower sideband). Shared by SpurEngine, LoInjectionAdvisor, and FreqWorkbenchView so all views agree.
    /// Optional <paramref name="modeOverride"/> and <paramref name="loOverrideMhz"/> allow side-effect-free candidate LO evaluation.
    /// </summary>
    public static (double TotalRejectionDb, int DominantFilterStageIdx) EvaluateMixerImageBandRejection(
        ChainProject project, EvaluationResult eval, int mixerStageIdx, double bandwidthMhz,
        MixerMode? modeOverride = null, double? loOverrideMhz = null)
    {
        if (mixerStageIdx < 0 || mixerStageIdx >= project.Stages.Count || mixerStageIdx >= eval.Stages.Count)
            return (0.0, -1);
        var stage = project.Stages[mixerStageIdx];
        var res = eval.Stages[mixerStageIdx];
        if (stage.Mixer == null || res.Bypassed) return (0.0, -1);

        double effBw = Math.Max(bandwidthMhz, 1e-5);
        double halfBw = effBw * 0.5;
        MixerMode effMode = modeOverride ?? stage.Mixer.Mode;
        double effLo = loOverrideMhz ?? res.EffectiveLoFreqMhz ?? stage.Mixer.LoFreqMhz;
        OperatingState? activeState = CascadeEngine.ResolveEvalOperatingState(project, eval);
        double rfBandLo = Math.Max(res.FreqInMhz - halfBw, 1e-5);
        double rfBandHi = Math.Max(res.FreqInMhz + halfBw, rfBandLo + 1e-5);

        int startIdx, endIdx;
        double raw1, raw2;
        if (effMode.IsUpConversion())
        {
            int nextActiveMixer = project.Stages.Count;
            for (int i = mixerStageIdx + 1; i < project.Stages.Count && i < eval.Stages.Count; i++)
            {
                if (!eval.Stages[i].Bypassed && project.Stages[i].Mixer != null)
                {
                    nextActiveMixer = i;
                    break;
                }
            }
            startIdx = mixerStageIdx + 1;
            endIdx = nextActiveMixer;
            raw1 = effMode == MixerMode.UpConvertDiff ? effLo + rfBandLo : effLo - rfBandLo;
            raw2 = effMode == MixerMode.UpConvertDiff ? effLo + rfBandHi : effLo - rfBandHi;
        }
        else
        {
            int lastActiveMixer = -1;
            for (int i = mixerStageIdx - 1; i >= 0; i--)
            {
                if (!eval.Stages[i].Bypassed && project.Stages[i].Mixer != null)
                {
                    lastActiveMixer = i;
                    break;
                }
            }
            startIdx = lastActiveMixer + 1;
            endIdx = mixerStageIdx;
            raw1 = 2.0 * effLo - rfBandLo;
            raw2 = 2.0 * effLo - rfBandHi;
        }

        bool crossesDc = (raw1 < 0.0 && raw2 > 0.0) || (raw1 > 0.0 && raw2 < 0.0);
        double bLo = crossesDc ? 0.0 : Math.Min(Math.Abs(raw1), Math.Abs(raw2));
        double bHi = Math.Max(Math.Abs(raw1), Math.Abs(raw2));
        var breakPts = new List<double> { bLo, bHi };
        void AddBreak(double? f)
        {
            if (f.HasValue && double.IsFinite(f.Value) && f.Value > bLo + 1e-6 && f.Value < bHi - 1e-6)
                breakPts.Add(f.Value);
        }
        for (int i = startIdx; i < endIdx && i < eval.Stages.Count; i++)
        {
            if (eval.Stages[i].Bypassed) continue;
            var fSt = project.Stages[i];
            if (fSt.Kind == StageKind.Filter)
            {
                if (!fSt.FilterPassbandStartMhz.HasValue && !fSt.FilterPassbandStopMhz.HasValue)
                {
                    double sigF = eval.Stages[i].FreqInMhz;
                    double nearHalf = Math.Max(Math.Abs(sigF) * 0.1, 10.0);
                    AddBreak(sigF - nearHalf);
                    AddBreak(sigF + nearHalf);
                }
                else
                {
                    AddBreak(fSt.FilterPassbandStartMhz);
                    AddBreak(fSt.FilterPassbandStopMhz);
                }
                AddBreak(fSt.FilterBsfPassLowMhz);
                AddBreak(fSt.FilterBsfPassHighMhz);
                foreach (var sb in fSt.FilterStopbandBands) { AddBreak(sb.FreqStartMhz); AddBreak(sb.FreqStopMhz); }
            }
            else if (fSt.Kind == StageKind.SwitchFilterBank)
            {
                var fb = fSt.FilterBank ?? FilterBankSpec.DefaultBroadband4Band();
                int? chOv = activeState != null && activeState.StageChannelOverrides.TryGetValue(fSt.Id, out int ov) ? ov : null;
                var (_, ch, _, allDisabled) = fb.Resolve(eval.Stages[i].FreqInMhz, chOv);
                if (!allDisabled && ch != null && !ch.IsThru)
                {
                    AddBreak(ch.FreqStartMhz); AddBreak(ch.FreqStopMhz);
                    AddBreak(ch.BsfPassLowMhz); AddBreak(ch.BsfPassHighMhz);
                    foreach (var sb in ch.StopbandBands) { AddBreak(sb.FreqStartMhz); AddBreak(sb.FreqStopMhz); }
                }
            }
        }
        breakPts.Sort();
        var probes = new List<double>(breakPts.Count * 2 + 8) { breakPts[0] };
        for (int k = 1; k < breakPts.Count; k++)
        {
            if (breakPts[k] - probes[^1] > 1e-6)
            {
                probes.Add(0.5 * (probes[^1] + breakPts[k]));
                probes.Add(breakPts[k]);
            }
        }
        double worstTotal = double.PositiveInfinity;
        int dominantFilterIdx = -1;
        foreach (double probeMhz in probes)
        {
            double sumRej = 0.0;
            double bestSingle = -1.0;
            int bestIdx = -1;
            for (int i = startIdx; i < endIdx && i < eval.Stages.Count; i++)
            {
                if (eval.Stages[i].Bypassed) continue;
                var fSt = project.Stages[i];
                if (fSt.Kind is StageKind.SwitchFilterBank or StageKind.Filter)
                {
                    int? chOv = activeState != null && activeState.StageChannelOverrides.TryGetValue(fSt.Id, out int ov)
                        ? ov
                        : null;
                    double fRej = SParamEngine.EvaluatePreselectorRejectionAt(fSt, eval.Stages[i].FreqInMhz, probeMhz, chOv);
                    sumRej = Math.Min(sumRej + fRej, 120.0);
                    if (fRej >= bestSingle)
                    {
                        bestSingle = fRej;
                        bestIdx = i;
                    }
                }
            }
            if (sumRej < worstTotal)
            {
                worstTotal = sumRej;
                dominantFilterIdx = bestIdx;
            }
        }
        return (double.IsFinite(worstTotal) ? worstTotal : 0.0, dominantFilterIdx);
    }
}

public sealed class SpurProduct
{
    public int M { get; init; }
    public int N { get; init; }
    public string Formula { get; init; } = "";
    public string Category { get; init; } = "";
    public double SpurMinMhz { get; init; }
    public double SpurMaxMhz { get; init; }
    public double SpurCenterMhz { get; init; }
    public bool InIfBand { get; init; }
    public double LevelDbc { get; init; }
    public double LevelDbm { get; init; }
    public SpurSeverity Severity { get; init; }
}

public sealed class SpurChartLine
{
    public int M { get; init; }
    public int N { get; init; }
    public string Formula { get; init; } = "";
    public double FIfAtRfStart { get; init; }
    public double FIfAtRfStop { get; init; }
    /// <summary>Exact RF frequency inside (RfStart, RfStop) where |m*fRF + n*fLO(fRF)| folds across 0 MHz (if any).</summary>
    public double? ZeroCrossRfMhz { get; init; }
    public double LevelDbc { get; init; }
    public bool InIfBand { get; init; }
    public bool IsDesired { get; init; }
    public SpurSeverity Severity { get; init; }
}

public sealed class CleanWindow
{
    public double IfStartMhz { get; set; }
    public double IfStopMhz { get; set; }
    public double WidthMhz { get; set; }
    public double CenterMhz { get; set; }
    public double WorstSpurDbc { get; set; }
    public double? RequiredLoMhz { get; set; }
}

public sealed class WhatIfBin
{
    public double IfCenterMhz { get; init; }
    public double? RequiredLoMhz { get; init; }
    public double WorstSpurDbc { get; init; } = -140.0;
    public string WorstFormula { get; init; } = "";
    public int InBandSpurCount { get; init; }
    public bool IsAchievable { get; init; }
    public bool IsSpurFree { get; init; }
    /// <summary>Exact spur level at the bin center frequency (null when center has no in-band spur).</summary>
    public double? CenterWorstSpurDbc { get; init; }
    public int CenterInBandSpurCount { get; init; }
    public bool CenterIsSpurFree { get; init; } = true;
    /// <summary>True when WorstSpurDbc was elevated by a narrowband spur inside the bin interval away from the exact center.</summary>
    public bool HasBinEnvelopeSpur { get; init; }
}

public sealed class WhatIfScanResult
{
    public double RfStartMhz { get; init; }
    public double RfStopMhz { get; init; }
    public double IfBwMhz { get; init; }
    public double ScanStartMhz { get; init; }
    public double ScanStopMhz { get; init; }
    public double ThresholdDbc { get; init; } = -65.0;
    public MixerMode Mode { get; init; }
    public bool UsedSweptLo { get; init; }
    public List<WhatIfBin> Bins { get; init; } = new();
    public List<CleanWindow> SpurFreeWindows { get; init; } = new();
    public int HighSideCleanWindowCount { get; init; }
    public int LowSideCleanWindowCount { get; init; }
    public double HighSideTotalCleanMhz { get; init; }
    public double LowSideTotalCleanMhz { get; init; }
}

public sealed class SpurAnalysisResult
{
    public SpurAnalysisConfig Config { get; init; } = new();
    public double IfLowMhz { get; init; }
    public double IfHighMhz { get; init; }
    public double ImageLowMhz { get; init; }
    public double ImageHighMhz { get; init; }
    /// <summary>Effective upstream preselector rejection (dB >= 0) at the mixer input-port image frequency.</summary>
    public double ImageRejectionDb { get; init; }
    public double DesiredIfDbm { get; init; }
    public string DesiredFormula { get; init; } = "1·fLO - 1·fRF";
    public double SpectrumMinMhz { get; init; }
    public double SpectrumMaxMhz { get; init; }
    public double ChartRfMinMhz { get; init; }
    public double ChartRfMaxMhz { get; init; }
    public double ChartIfMinMhz { get; init; }
    public double ChartIfMaxMhz { get; init; }
    public List<SpurProduct> InBandSpurs { get; init; } = new();
    public List<SpurProduct> SpectrumSpurs { get; init; } = new();
    public List<SpurChartLine> ChartLines { get; init; } = new();
    public double? WorstInBandDbc { get; init; }
    public List<CleanWindow> CleanWindows { get; init; } = new();
}

public static partial class SpurEngine
{
    public static double HendersonSpurDbc(int mAbs, int nAbs, double rfInputDbm, double loDriveDbm, double conversionGainDb = -8.0)
    {
        if (mAbs == 1 && nAbs == 1) return 0.0;
        double deltaP = Math.Clamp(rfInputDbm - loDriveDbm, -60.0, 0.0);

        if (mAbs == 0)
        {
            double baseIso = nAbs switch
            {
                1 => -35.0,
                2 => -45.0,
                3 => -55.0,
                _ => -65.0 - 8.0 * (nAbs - 3)
            };
            double desiredIfDbm = rfInputDbm + conversionGainDb;
            return Math.Clamp(loDriveDbm + baseIso - desiredIfDbm, -130.0, 80.0);
        }

        if (nAbs == 0)
        {
            double val = mAbs switch
            {
                1 => -28.0,
                2 => -55.0 + Math.Min(deltaP + 20.0, 0.0) * 0.5,
                _ => -65.0 + (mAbs - 1) * (deltaP * 0.65)
            };
            return Math.Clamp(val, -140.0, -10.0);
        }

        double baseAtNeg20 = (mAbs, nAbs) switch
        {
            (1, 2) => -42.0,
            (1, 3) => -20.0,
            (1, 4) => -52.0,
            (1, 5) => -34.0,
            (1, _) => -40.0 - 7.0 * (nAbs - 5),
            (2, 1) => -56.0,
            (2, 2) => -68.0,
            (2, 3) => -62.0,
            (2, 4) => -76.0,
            (2, _) => -72.0 - 6.0 * (nAbs - 4),
            (3, 1) => -64.0,
            (3, 2) => -74.0,
            (3, 3) => -66.0,
            (3, _) => -76.0 - 6.0 * (nAbs - 3),
            _ => -52.0 - 7.0 * mAbs - 4.5 * nAbs + ((mAbs % 2 == 0 || nAbs % 2 == 0) ? -8.0 : 0.0)
        };

        double driveScale = (mAbs - 1) * (deltaP - (-20.0));
        return Math.Clamp(baseAtNeg20 + driveScale, -145.0, -5.0);
    }

    public static double? ComputeLoForTargetIf(double rfCenterMhz, double targetIfMhz, MixerMode mode)
    {
        double lo = mode switch
        {
            MixerMode.HighSideDown => rfCenterMhz + targetIfMhz,
            MixerMode.LowSideDown => rfCenterMhz - targetIfMhz,
            MixerMode.UpConvert => targetIfMhz - rfCenterMhz,
            MixerMode.UpConvertDiff => rfCenterMhz + targetIfMhz,
            _ => rfCenterMhz + targetIfMhz
        };
        return lo >= 10.0 ? lo : null;
    }

    public static double? ComputeRfForLoAndIf(double loMhz, double targetIfMhz, MixerMode mode)
    {
        double rf = mode switch
        {
            MixerMode.HighSideDown => loMhz - targetIfMhz,
            MixerMode.LowSideDown => loMhz + targetIfMhz,
            MixerMode.UpConvert => targetIfMhz - loMhz,
            MixerMode.UpConvertDiff => loMhz - targetIfMhz,
            _ => loMhz - targetIfMhz
        };
        return rf >= 1.0 ? rf : null;
    }

    public static double ComputeOutputFreq(double inputFreqMhz, double loMhz, MixerMode mode) => mode switch
    {
        MixerMode.HighSideDown => Math.Abs(loMhz - inputFreqMhz),
        MixerMode.LowSideDown => Math.Abs(inputFreqMhz - loMhz),
        MixerMode.UpConvert => inputFreqMhz + loMhz,
        MixerMode.UpConvertDiff => Math.Abs(loMhz - inputFreqMhz),
        _ => Math.Abs(loMhz - inputFreqMhz)
    };

    public sealed record LoCandidate(double LoFreqMhz, MixerMode Mode, string ModeTag);

    /// <summary>
    /// Computes all physically achievable (LO, MixerMode) combinations that map inputFreqMhz to outputFreqMhz
    /// with LO >= 10 MHz (supports both downconversion High/Low-Side LO and upconversion sum/difference LO).
    /// </summary>
    public static List<LoCandidate> ComputeLoCandidates(double inputFreqMhz, double outputFreqMhz)
    {
        var list = new List<LoCandidate>(3);
        if (inputFreqMhz <= 0.0 || outputFreqMhz <= 0.0) return list;

        if (outputFreqMhz >= inputFreqMhz + 10.0 - 1e-9)
        {
            double? upLo = ComputeLoForTargetIf(inputFreqMhz, outputFreqMhz, MixerMode.UpConvert);
            if (upLo.HasValue)
                list.Add(new LoCandidate(Math.Round(upLo.Value, 6), MixerMode.UpConvert, Pick("低本振上变频 (IF+LO)", "Low-LO Up-Conv (IF+LO)")));

            double? hiDiffLo = ComputeLoForTargetIf(inputFreqMhz, outputFreqMhz, MixerMode.UpConvertDiff);
            if (hiDiffLo.HasValue)
                list.Add(new LoCandidate(Math.Round(hiDiffLo.Value, 6), MixerMode.UpConvertDiff, Pick("高本振上变频 (LO−IF)", "High-LO Up-Conv (LO−IF)")));
        }
        else
        {
            double? hiLo = ComputeLoForTargetIf(inputFreqMhz, outputFreqMhz, MixerMode.HighSideDown);
            if (hiLo.HasValue)
                list.Add(new LoCandidate(Math.Round(hiLo.Value, 6), MixerMode.HighSideDown, Pick("高本振 (LO−RF)", "High-Side LO (LO−RF)")));

            double? loLo = ComputeLoForTargetIf(inputFreqMhz, outputFreqMhz, MixerMode.LowSideDown);
            if (loLo.HasValue)
                list.Add(new LoCandidate(Math.Round(loLo.Value, 6), MixerMode.LowSideDown, Pick("低本振 (RF−LO)", "Low-Side LO (RF−LO)")));
        }

        return list;
    }

    /// <summary>
    /// Shared Swept-LO predicate across AnalyzeSpurs, FindCleanIfWindows, and RunWhatIfScan:
    /// requires AutoTrackLo enabled AND RF span wider than a single instantaneous IF channel.
    /// </summary>
    internal static bool ShouldUseSweptLo(SpurAnalysisConfig cfg, double rfSpanMhz, double ifBwMhz) =>
        ShouldUseSweptLo(cfg.AutoTrackLo, rfSpanMhz, ifBwMhz);

    public static bool ShouldUseSweptLo(bool tracking, double rfSpanMhz, double ifBwMhz) =>
        tracking && rfSpanMhz > Math.Max(ifBwMhz * 1.05, 1e-4);

    public static string? CheckMixerPassband(int stageNumber, double inputMhz, double loMhz,
        MixerMode mode, double bandwidthMhz)
    {
        if (!double.IsFinite(loMhz) || loMhz < 10)
            return Pick($"S{stageNumber} 本振不可用，请设置至少 10 MHz 的本振", $"S{stageNumber} invalid LO; set LO ≥ 10 MHz");

        // At each tuning point the actual LO is fixed across the instantaneous channel.
        // A manual LO can lie on the opposite side of the input from the nominal mode.
        var physicalMode = mode.IsUpConversion() ? mode
            : loMhz >= inputMhz ? MixerMode.HighSideDown : MixerMode.LowSideDown;
        double output = ComputeOutputFreq(inputMhz, loMhz, physicalMode);
        double half = bandwidthMhz / 2;
        if (IsIfAchievableAcrossSpan(inputMhz, inputMhz, output, physicalMode, half, sweptLo: false))
            return null;
        if (output < 0.1 && half < 0.1)
            return Pick($"S{stageNumber} 输出低于规划下限，请将输出设为至少 0.1 MHz", $"S{stageNumber} output below planning limit; set ≥ 0.1 MHz");
        return Pick($"S{stageNumber} 输出 {output:0.######} MHz 通带跨越或触及直流，带宽 {bandwidthMhz:0.######} MHz 时输出中心需高于 {half:0.######} MHz",
            $"S{stageNumber} output {output:0.######} MHz crosses DC; for {bandwidthMhz:0.######} MHz BW, output center must exceed {half:0.######} MHz");
    }

    /// <summary>
    /// Validates whether a candidate IF (or TX output RF for UpConvert) is physically achievable across the ENTIRE
    /// input frequency span [rfLo, rfHi] without zero-IF foldover (fIF &lt;= BW/2), sideband inversion, or LO &lt; 10 MHz.
    /// </summary>
    public const double MinWhatIfScanSpanMhz = 1.0;

    /// <summary>Unified spur spec pass predicate (level &lt;= threshold with floating-point tolerance).</summary>
    public static bool IsSpurPassing(double levelDbc, double thresholdDbc) =>
        (thresholdDbc - levelDbc) >= -1e-9;

    /// <summary>Ensures spur pruning floor stays at least 5 dB below the active specification threshold.</summary>
    public static double ComputeEvaluationMinDbcFloor(double baseFloorDbc, double? specThresholdDbc) =>
        specThresholdDbc.HasValue && double.IsFinite(specThresholdDbc.Value)
            ? Math.Min(baseFloorDbc, specThresholdDbc.Value - 5.0)
            : baseFloorDbc;

    /// <summary>Normalizes a WhatIF candidate-IF scan range consistently across UI, storage restore, and engine.</summary>
    public static (double StartMhz, double StopMhz) NormalizeWhatIfScanRange(double startMhz, double stopMhz)
    {
        double sLo = double.IsFinite(startMhz) ? Math.Max(startMhz, 1.0) : 1.0;
        double rawHi = double.IsFinite(stopMhz) ? Math.Max(stopMhz, 1.0) : sLo + MinWhatIfScanSpanMhz;
        if (rawHi < sLo) (sLo, rawHi) = (rawHi, sLo);
        double sHi = Math.Max(rawHi, sLo + MinWhatIfScanSpanMhz);
        return (sLo, sHi);
    }

    public static bool IsIfAchievableAcrossSpan(
        double rfLo,
        double rfHi,
        double targetIfMhz,
        MixerMode mode,
        double halfIfBwMhz = 0.0,
        bool sweptLo = true)
    {
        if (!double.IsFinite(targetIfMhz) || targetIfMhz < 0.1 || !double.IsFinite(halfIfBwMhz)
            || !double.IsFinite(rfLo) || !double.IsFinite(rfHi)) return false;
        double halfBw = Math.Max(halfIfBwMhz, 0.0);
        double loEdge = Math.Min(rfLo, rfHi);
        double hiEdge = Math.Max(rfLo, rfHi);
        double rfMid = 0.5 * (loEdge + hiEdge);
        if (!sweptLo)
        {
            // Fixed-LO mode: a single constant fLO maps rfMid -> targetIfMhz, so the entire output span
            // and instantaneous channel must clear DC without foldover (fOut > max(BW/2, span/2)).
            double fixedHalfSpan = Math.Max(halfBw, 0.5 * (hiEdge - loEdge));
            if (fixedHalfSpan > 0.0 && targetIfMhz <= fixedHalfSpan + 1e-6)
                return false;
            return mode switch
            {
                MixerMode.HighSideDown => rfMid + targetIfMhz >= 10.0,
                MixerMode.LowSideDown => rfMid - targetIfMhz >= 10.0,
                MixerMode.UpConvert => targetIfMhz - rfMid >= 10.0,
                _ => rfMid + targetIfMhz >= 10.0
            };
        }

        // Swept-LO mode: f_tune sweeps across [loEdge, hiEdge], and the output channel must clear DC (fOut > BW/2).
        if (halfBw > 0.0 && targetIfMhz <= halfBw + 1e-6)
            return false;
        return mode switch
        {
            MixerMode.HighSideDown => loEdge + targetIfMhz >= 10.0,
            // Low-side downconversion requires fLO = fRF - fIF >= 10 MHz even at the lowest RF band edge
            MixerMode.LowSideDown => loEdge - targetIfMhz >= 10.0,
            // Upconversion requires fLO = fOut - fIn >= 10 MHz even at the highest input IF edge
            MixerMode.UpConvert => targetIfMhz - hiEdge >= 10.0,
            _ => loEdge + targetIfMhz >= 10.0
        };
    }

    private static (double FStart, double FStop, double FMid, double FMin, double FMax, double? ZeroCrossRf)
        EvaluateProductRange(
            int mAbs,
            int nSigned,
            double rfLo,
            double rfHi,
            double rfMid,
            double fixedLoMhz,
            double targetIfMhz,
            MixerMode mode,
            bool sweptLo,
            double halfIfBwMhz = 0.0)
    {
        if (!sweptLo)
        {
            double fStart = Math.Abs(mAbs * rfLo + nSigned * fixedLoMhz);
            double fStop = Math.Abs(mAbs * rfHi + nSigned * fixedLoMhz);
            double fMid = Math.Abs(mAbs * rfMid + nSigned * fixedLoMhz);
            double fMin = Math.Min(fStart, fStop);
            double fMax = Math.Max(fStart, fStop);
            double? zc = null;
            if (mAbs > 0 && nSigned < 0)
            {
                double fZero = (-nSigned * fixedLoMhz) / mAbs;
                if (fZero > rfLo && fZero < rfHi)
                {
                    fMin = 0.0;
                    zc = fZero;
                }
                else if (fZero >= rfLo && fZero <= rfHi)
                {
                    fMin = 0.0;
                }
            }
            return (fStart, fStop, fMid, fMin, fMax, zc);
        }

        // Swept / Tracked-LO model with instantaneous passband spread (C-2):
        // When tuned to f_tune with fixed instantaneous fLO(f_tune), a tone at f_tune + delta (|delta| <= BW/2)
        // maps to m*(f_tune + delta) + n*fLO(f_tune) = slope*f_tune + intercept + m*delta.
        int slope = mode == MixerMode.UpConvert ? (mAbs - nSigned) : (mAbs + nSigned);
        double intercept = mode switch
        {
            MixerMode.HighSideDown => nSigned * targetIfMhz,
            MixerMode.LowSideDown => -nSigned * targetIfMhz,
            MixerMode.UpConvert => nSigned * targetIfMhz,
            _ => nSigned * targetIfMhz
        };

        double rawMid = slope * rfMid + intercept;
        double clampedHalfBw = Math.Max(halfIfBwMhz, 0.0);
        // Keep instantaneous passband [f_tune - BW/2, f_tune + BW/2] inside [rfLo, rfHi] without double-counting BW
        double tuneLo = Math.Min(rfLo + clampedHalfBw, rfMid);
        double tuneHi = Math.Max(rfHi - clampedHalfBw, rfMid);
        double rawTuneStart = slope * tuneLo + intercept;
        double rawTuneStop = slope * tuneHi + intercept;
        double instSpread = mAbs * clampedHalfBw;
        double rawLo = Math.Min(rawTuneStart, rawTuneStop) - instSpread;
        double rawHi = Math.Max(rawTuneStart, rawTuneStop) + instSpread;

        double fStartS = Math.Abs(rawTuneStart);
        double fStopS = Math.Abs(rawTuneStop);
        double fMidS = Math.Abs(rawMid);
        double fMinS = (rawLo <= 0.0 && rawHi >= 0.0) ? 0.0 : Math.Min(Math.Abs(rawLo), Math.Abs(rawHi));
        double fMaxS = Math.Max(Math.Abs(rawLo), Math.Abs(rawHi));
        double? zcS = null;
        if (slope != 0)
        {
            double fZero = -intercept / slope;
            if (fZero > tuneLo && fZero < tuneHi)
                zcS = fZero;
        }
        return (fStartS, fStopS, fMidS, fMinS, fMaxS, zcS);
    }

    private static bool IsDesiredConversion(int mAbs, int nAbs, int nSigned, MixerMode mode) =>
        mAbs == 1 && nAbs == 1 && (mode == MixerMode.UpConvert ? nSigned == 1 : nSigned == -1);

    private static string FormatSpurFormula(int m, int n, bool isUpConvert = false)
    {
        string inSym = isUpConvert ? "fIF" : "fRF";
        return (m, n) switch
        {
            (0, _) => $"{n}·fLO",
            (_, 0) => $"{m}·{inSym}",
            (_, > 0) => $"{m}·{inSym} + {n}·fLO",
            _ => $"{m}·{inSym} - {-n}·fLO"
        };
    }

    private static SpurSeverity ClassifySeverity(double dbc) =>
        dbc >= -50.0 ? SpurSeverity.Critical : dbc >= -75.0 ? SpurSeverity.Warning : SpurSeverity.Minor;

    private static double EvaluateSpurLevelDbc(
        SpurAnalysisConfig cfg,
        int mAbs,
        int nAbs)
    {
        // All products evaluated across fRF in [rfLo, rfHi] are self-intermodulation products driven by the
        // in-band RF signal itself, which passes through the pre-mixer RF filter unattenuated and generates
        // harmonics inside the nonlinear mixer element. Preselector rejection attenuates image/out-of-band
        // interferers, never the desired signal's own in-band-driven m*fRF +/- n*fLO mixer spurs.
        return cfg.SpurTable != null
            ? cfg.SpurTable.EvaluateOperatingDbc(mAbs, nAbs, cfg.RfInputDbm, cfg.LoDriveDbm, cfg.ConversionGainDb)
            : HendersonSpurDbc(mAbs, nAbs, cfg.RfInputDbm, cfg.LoDriveDbm, cfg.ConversionGainDb);
    }

    public static SpurAnalysisResult AnalyzeSpurs(SpurAnalysisConfig cfg, bool includeCleanWindows = true, double cleanWindowThresholdDbc = -65.0)
    {
        double rfLo = Math.Min(cfg.RfStartMhz, cfg.RfStopMhz);
        double rfHi = Math.Max(cfg.RfStartMhz, cfg.RfStopMhz);
        double rfMid = 0.5 * (rfLo + rfHi);
        double ifBw = Math.Max(cfg.IfBwMhz, 1e-5);
        double halfBw = ifBw * 0.5;
        bool effectiveSweptLo = ShouldUseSweptLo(cfg, rfHi - rfLo, ifBw);

        double ifLowMhz = Math.Max(cfg.IfCenterMhz - halfBw, 0.0);
        double ifHighMhz = cfg.IfCenterMhz + halfBw;

        (double imageLowMhz, double imageHighMhz) = ComputeImageBand(
            cfg.Mode, cfg.LoFreqMhz, cfg.IfCenterMhz, ifLowMhz, ifHighMhz, rfLo, rfHi, effectiveSweptLo);

        double desiredIfDbm = cfg.RfInputDbm + cfg.ConversionGainDb;
        double defaultChartIfMax = Math.Max(Math.Max(ifHighMhz * 2.2, cfg.IfCenterMhz + cfg.IfBwMhz * 2.0), 500.0);
        double defaultChartRfLo = rfLo;
        double defaultChartRfHi = Math.Abs(rfHi - rfLo) < 1.0 ? rfLo + 100.0 : rfHi;

        double chartRfLo = defaultChartRfLo;
        double chartRfHi = defaultChartRfHi;
        if (cfg.ChartRfMinOverrideMhz is double oRfMin && cfg.ChartRfMaxOverrideMhz is double oRfMax
            && double.IsFinite(oRfMin) && double.IsFinite(oRfMax) && oRfMax > oRfMin + 0.5)
        {
            chartRfLo = Math.Max(0.0, oRfMin);
            chartRfHi = Math.Max(chartRfLo + 1.0, oRfMax);
        }
        double chartRfMid = 0.5 * (chartRfLo + chartRfHi);

        double chartIfMin = 0.0;
        double chartIfMax = defaultChartIfMax;
        if (cfg.ChartIfMinOverrideMhz is double oIfMin && cfg.ChartIfMaxOverrideMhz is double oIfMax
            && double.IsFinite(oIfMin) && double.IsFinite(oIfMax) && oIfMax > oIfMin + 0.5)
        {
            chartIfMin = Math.Max(0.0, oIfMin);
            chartIfMax = Math.Max(chartIfMin + 1.0, oIfMax);
        }
        bool chartRfCustom = Math.Abs(chartRfLo - rfLo) > 1e-6 || Math.Abs(chartRfHi - rfHi) > 1e-6;

        // Output spectrum span: Genesys-style wide overview for downconversion (0..~3.5x IF) or centered around high-IF / upconversion
        bool isUp = cfg.Mode.IsUpConversion();
        double specMinMhz;
        double specMaxMhz;
        if (!isUp && cfg.IfCenterMhz <= 4000.0)
        {
            specMinMhz = 0.0;
            specMaxMhz = Math.Max(Math.Max(ifHighMhz * 2.8, cfg.IfCenterMhz + Math.Max(cfg.IfBwMhz * 3.0, 1800.0)), 2500.0);
        }
        else
        {
            double specHalfSpan = Math.Max(cfg.IfBwMhz * 2.5, Math.Min(Math.Max(cfg.IfCenterMhz * 0.45, 500.0), 3500.0));
            specMinMhz = Math.Max(0.0, cfg.IfCenterMhz - specHalfSpan);
            specMaxMhz = Math.Max(ifHighMhz + cfg.IfBwMhz * 0.5, cfg.IfCenterMhz + specHalfSpan);
        }
        if (cfg.SpectrumMinOverrideMhz is double oSpecMin && cfg.SpectrumMaxOverrideMhz is double oSpecMax
            && double.IsFinite(oSpecMin) && double.IsFinite(oSpecMax) && oSpecMax > oSpecMin + 0.5)
        {
            specMinMhz = Math.Max(0.0, oSpecMin);
            specMaxMhz = Math.Max(specMinMhz + 1.0, oSpecMax);
        }

        string desiredFormula = cfg.Mode switch
        {
            MixerMode.HighSideDown => "1·fLO - 1·fRF",
            MixerMode.LowSideDown => "1·fRF - 1·fLO",
            MixerMode.UpConvert => "1·fIF + 1·fLO",
            MixerMode.UpConvertDiff => "1·fLO - 1·fIF",
            _ => "1·fLO - 1·fRF"
        };

        var inBandSpurs = new List<SpurProduct>();
        var spectrumSpurs = new List<SpurProduct>();
        var chartLines = new List<SpurChartLine>();

        int[] singleSign = [1];
        int[] bothSigns = [1, -1];
        int maxM = Math.Clamp(cfg.MaxM, 1, 9);
        int maxN = Math.Clamp(cfg.MaxN, 1, 9);

        for (int mAbs = 0; mAbs <= maxM; mAbs++)
        {
            for (int nAbs = 0; nAbs <= maxN; nAbs++)
            {
                if (mAbs == 0 && nAbs == 0) continue;
                int[] signs = (mAbs == 0 || nAbs == 0) ? singleSign : bothSigns;
                foreach (int sgn in signs)
                {
                    int nSigned = mAbs == 0 ? nAbs : nAbs * sgn;
                    bool isDesired = IsDesiredConversion(mAbs, nAbs, nSigned, cfg.Mode);

                    var (fStart, fStop, fMid, fMin, fMax, zeroCrossRf) = EvaluateProductRange(
                        mAbs, nSigned, rfLo, rfHi, rfMid, cfg.LoFreqMhz, cfg.IfCenterMhz, cfg.Mode, effectiveSweptLo, halfBw);
                    // On the m×n Spur Chart, lines trace the center trajectory across [chartRfLo, chartRfHi] (halfIfBwMhz = 0)
                    // so endpoints match MapX(chartRfLo)/MapX(chartRfHi) and narrow custom RF zooms never collapse m=0 lines.
                    var (cStart, cStop, _, cMin, cMax, cZeroCross) = (effectiveSweptLo || chartRfCustom)
                        ? EvaluateProductRange(mAbs, nSigned, chartRfLo, chartRfHi, chartRfMid, cfg.LoFreqMhz, cfg.IfCenterMhz, cfg.Mode, effectiveSweptLo, 0.0)
                        : (fStart, fStop, fMid, fMin, fMax, zeroCrossRf);

                    if (isDesired)
                    {
                        // Always include the desired Main Signal trajectory on the m×n Spur Chart (never in InBandSpurs)
                        chartLines.Add(new SpurChartLine
                        {
                            M = mAbs,
                            N = nSigned,
                            Formula = $"{desiredFormula} ({Pick("主信号", "Desired")})",
                            FIfAtRfStart = cStart,
                            FIfAtRfStop = cStop,
                            ZeroCrossRfMhz = cZeroCross,
                            LevelDbc = 0.0,
                            InIfBand = true,
                            IsDesired = true,
                            Severity = SpurSeverity.Minor
                        });
                        continue;
                    }

                    bool inIfBand = fMax >= ifLowMhz && fMin <= ifHighMhz;
                    bool visibleOnChart = cMax >= chartIfMin && cMin <= chartIfMax;
                    bool visibleInSpectrum = fMax >= specMinMhz && fMin <= specMaxMhz;
                    if (!inIfBand && !visibleOnChart && !visibleInSpectrum) continue;

                    double levelDbc = EvaluateSpurLevelDbc(cfg, mAbs, nAbs);
                    if (levelDbc < cfg.MinDbcThreshold) continue;

                    var sev = ClassifySeverity(levelDbc);
                    string formula = FormatSpurFormula(mAbs, nSigned, isUp);
                    string category = mAbs == 0 ? Pick("本振泄漏", "LO Leakage")
                        : nAbs == 0 ? (isUp ? Pick("IF 直通/谐波", "IF Feedthru / Harmonic") : Pick("RF 直通/谐波", "RF Feedthru / Harmonic"))
                        : (mAbs + nAbs <= 4) ? Pick("低阶交调", "Low-Order IMD")
                        : Pick("高阶混频杂散", "High-Order Spur");

                    if (visibleOnChart)
                    {
                        chartLines.Add(new SpurChartLine
                        {
                            M = mAbs,
                            N = nSigned,
                            Formula = formula,
                            FIfAtRfStart = cStart,
                            FIfAtRfStop = cStop,
                            ZeroCrossRfMhz = cZeroCross,
                            LevelDbc = levelDbc,
                            InIfBand = inIfBand,
                            IsDesired = false,
                            Severity = sev
                        });
                    }

                    if (inIfBand || visibleInSpectrum)
                    {
                        var sp = new SpurProduct
                        {
                            M = mAbs,
                            N = nSigned,
                            Formula = formula,
                            Category = category,
                            SpurMinMhz = fMin,
                            SpurMaxMhz = fMax,
                            SpurCenterMhz = fMid,
                            InIfBand = inIfBand,
                            LevelDbc = levelDbc,
                            LevelDbm = desiredIfDbm + levelDbc,
                            Severity = sev
                        };
                        if (inIfBand) inBandSpurs.Add(sp);
                        if (visibleInSpectrum) spectrumSpurs.Add(sp);
                    }
                }
            }
        }

        inBandSpurs.Sort((a, b) => b.LevelDbc.CompareTo(a.LevelDbc));
        spectrumSpurs.Sort((a, b) => b.LevelDbc.CompareTo(a.LevelDbc));
        // Keep desired main signal at the end so it renders on top of all spur lines
        chartLines.Sort((a, b) => a.IsDesired != b.IsDesired ? (a.IsDesired ? 1 : -1) : a.LevelDbc.CompareTo(b.LevelDbc));

        double? worstInBand = inBandSpurs.Count > 0 ? inBandSpurs[0].LevelDbc : null;
        double cleanScanMin = Math.Min(100.0, Math.Max(halfBw * 1.1, 10.0));
        var cleanWindows = includeCleanWindows
            ? FindCleanIfWindows(cfg, cleanScanMin, Math.Max(defaultChartIfMax, cleanScanMin + 20.0), cleanWindowThresholdDbc)
            : new List<CleanWindow>();

        return new SpurAnalysisResult
        {
            Config = cfg.Clone(),
            IfLowMhz = ifLowMhz,
            IfHighMhz = ifHighMhz,
            ImageLowMhz = imageLowMhz,
            ImageHighMhz = imageHighMhz,
            ImageRejectionDb = Math.Max(cfg.RfFilterRejectionDb, 0.0),
            DesiredIfDbm = desiredIfDbm,
            DesiredFormula = desiredFormula,
            SpectrumMinMhz = specMinMhz,
            SpectrumMaxMhz = specMaxMhz,
            ChartRfMinMhz = chartRfLo,
            ChartRfMaxMhz = chartRfHi,
            ChartIfMinMhz = chartIfMin,
            ChartIfMaxMhz = chartIfMax,
            InBandSpurs = inBandSpurs,
            SpectrumSpurs = spectrumSpurs,
            ChartLines = chartLines,
            WorstInBandDbc = worstInBand,
            CleanWindows = cleanWindows
        };
    }

    private static (double Low, double High) ComputeImageBand(
        MixerMode mode,
        double loMhz,
        double ifCenterMhz,
        double ifLowMhz,
        double ifHighMhz,
        double rfLo,
        double rfHi,
        bool sweptLo)
    {
        if (sweptLo)
        {
            if (mode == MixerMode.UpConvert)
            {
                // Output LSB: |fLO(fIn) - fIn| = |(fOut - fIn) - fIn| = |fOut - 2*fIn|
                double rLo = ifCenterMhz - 2.0 * rfHi;
                double rHi = ifCenterMhz - 2.0 * rfLo;
                double lo = (rLo <= 0.0 && rHi >= 0.0) ? 0.0 : Math.Min(Math.Abs(rLo), Math.Abs(rHi));
                double hi = Math.Max(Math.Abs(rLo), Math.Abs(rHi));
                return (lo, hi);
            }
            if (mode == MixerMode.UpConvertDiff)
            {
                // fLO(fIn) = fOut + fIn => Output USB image fLO + fIn = fOut + 2*fIn
                return (ifCenterMhz + 2.0 * rfLo, ifCenterMhz + 2.0 * rfHi);
            }
            if (mode == MixerMode.HighSideDown)
            {
                // fLO(fRF) = fRF + fIF => fImg(fRF) = fRF + 2*fIF
                return (rfLo + 2.0 * ifCenterMhz, rfHi + 2.0 * ifCenterMhz);
            }
            else
            {
                // fLO(fRF) = fRF - fIF => fImg(fRF) = |fRF - 2*fIF|
                double rLo = rfLo - 2.0 * ifCenterMhz;
                double rHi = rfHi - 2.0 * ifCenterMhz;
                double lo = (rLo <= 0.0 && rHi >= 0.0) ? 0.0 : Math.Min(Math.Abs(rLo), Math.Abs(rHi));
                double hi = Math.Max(Math.Abs(rLo), Math.Abs(rHi));
                return (lo, hi);
            }
        }

        if (mode == MixerMode.UpConvert)
        {
            double a = Math.Abs(loMhz - rfLo);
            double b = Math.Abs(loMhz - rfHi);
            double lo = (loMhz >= rfLo && loMhz <= rfHi) ? 0.0 : Math.Min(a, b);
            double hi = Math.Max(a, b);
            return (lo, hi);
        }
        if (mode == MixerMode.UpConvertDiff)
            return (loMhz + rfLo, loMhz + rfHi);

        // For downconversion, the image band always lies on the opposite side of fLO from the RF band.
        // When fLO < fIF (folded low-LO regime, e.g. RF 22 GHz, LO 4 GHz, IF 18 GHz), fImage = |fLO - fIF|
        // rather than clamping negative (fLO - fIF) to 0 MHz.
        double rfMid = 0.5 * (rfLo + rfHi);
        if (loMhz >= rfMid)
            return (loMhz + ifLowMhz, loMhz + ifHighMhz);
        double imgA = Math.Abs(loMhz - ifLowMhz);
        double imgB = Math.Abs(loMhz - ifHighMhz);
        double imgLo = (loMhz >= ifLowMhz && loMhz <= ifHighMhz) ? 0.0 : Math.Min(imgA, imgB);
        double imgHi = Math.Max(imgA, imgB);
        return (imgLo, imgHi);
    }
}
