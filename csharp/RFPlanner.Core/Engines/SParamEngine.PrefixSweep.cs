using System.Numerics;
using RFPlanner.Core.Models;

namespace RFPlanner.Core.Engines;

public static partial class SParamEngine
{
    /// <summary>
    /// Single-pass per-stage prefix complex S21 sweep over one contiguous RF/IF segment,
    /// optionally locking SwitchFilterBank stages to their nominal active channel (physical single-signal passband)
    /// so EVM passband ripple attribution never smears downstream filter ripple onto upstream ideal stages.
    /// </summary>
    internal static (List<int> ActiveStageIndices, Complex[][] PrefixS21ByActiveIdx, List<string> OutOfRangeWarnings) SweepSegmentPrefixS21(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyDictionary<string, Touchstone2Port> s2pMap,
        SParamSegment segment,
        double fStartMhz,
        double fStopMhz,
        int numPoints,
        bool lockSfbToNominal = true)
    {
        int n = Math.Max(numPoints, 5);
        double fLo = Math.Max(Math.Min(fStartMhz, fStopMhz), 1e-6);
        double fHi = Math.Max(Math.Max(fStartMhz, fStopMhz), fLo + Math.Max(fLo * 1e-11, 1e-6));
        double dfMhz = (fHi - fLo) / (n - 1);
        double bw = Math.Max(eval.Summary.EffectiveBandwidthMhz, 1e-6);

        var outOfRangeWarnings = new List<string>();
        OperatingState? activeState = ResolveEvalOperatingState(project, eval);

        var activeStages = new List<(int StageIdx, Stage Stage, StageResult? Res, double EffGainDb, double StageCenterMhz, int? StateChOv, double StateGainDelta, Touchstone2Port? Ts, bool IsPassive, bool ApplyS2pScale, double S2pScale)>(segment.StageIndices.Count);
        foreach (int si in segment.StageIndices)
        {
            if (si < 0 || si >= project.Stages.Count) continue;
            var stage = project.Stages[si];
            var res = si < eval.Stages.Count ? eval.Stages[si] : null;
            bool bypassed = res?.Bypassed ?? stage.Bypassed;
            if (bypassed || stage.Mixer != null) continue;

            double effGainDb = res?.StageGainDb ?? (stage.Kind == StageKind.Coupler ? stage.EffectiveCouplerBaseGainDb() : stage.GainDb);
            double stageCenterMhz = res?.FreqInMhz ?? project.Config.CenterFreqMhz;
            int? stateChOv = activeState != null && activeState.StageChannelOverrides.TryGetValue(stage.Id, out int chOv)
                ? chOv
                : null;
            if (lockSfbToNominal && stage.Kind == StageKind.SwitchFilterBank && !stateChOv.HasValue
                && res != null && !res.SfbAllDisabled && res.ActiveSfbChannelIndex >= 0)
            {
                stateChOv = res.ActiveSfbChannelIndex;
            }
            double stateGainDelta = (activeState != null && activeState.StageGainDeltas.TryGetValue(stage.Id, out double gd)
                ? gd
                : 0.0) + (res?.TempDriftAppliedGainDb ?? 0.0);
            Touchstone2Port? ts = stage.Kind != StageKind.SwitchFilterBank && s2pMap.TryGetValue(stage.Id, out var foundTs) && foundTs.Points.Count > 0
                ? foundTs
                : null;
            if (ts != null)
            {
                double tsMin = ts.Points[0].FreqMhz;
                double tsMax = ts.Points[^1].FreqMhz;
                if (fLo < tsMin - 1e-3 || fHi > tsMax + 1e-3)
                    outOfRangeWarnings.Add($"S{si + 1} {stage.Name} ({ts.Name}: {CascadeEngine.FormatFreq(tsMin)}~{CascadeEngine.FormatFreq(tsMax)})");
            }
            bool applyScale = ts != null && Math.Abs(stateGainDelta) > 1e-12;
            double scale = applyScale ? CascadeEngine.DbToLin(stateGainDelta * 0.5) : 1.0;
            activeStages.Add((si, stage, res, effGainDb, stageCenterMhz, stateChOv, stateGainDelta, ts, stage.Kind.IsPassive(), applyScale, scale));
        }

        int m = activeStages.Count;
        var activeIndices = new List<int>(m);
        var prefixS21 = new Complex[m][];
        for (int k = 0; k < m; k++)
        {
            activeIndices.Add(activeStages[k].StageIdx);
            prefixS21[k] = new Complex[n];
        }
        if (m == 0) return (activeIndices, prefixS21, outOfRangeWarnings);

        for (int i = 0; i < n; i++)
        {
            double freqMhz = fLo + i * dfMhz;
            var sTotal = new S2pPoint(freqMhz, Complex.Zero, Complex.One, Complex.One, Complex.Zero);
            for (int k = 0; k < m; k++)
            {
                var st = activeStages[k];
                S2pPoint sStage;
                if (st.Ts != null)
                {
                    sStage = st.Ts.SampleAt(freqMhz);
                    Complex scaledS21 = st.ApplyS2pScale ? sStage.S21 * st.S2pScale : sStage.S21;
                    Complex scaledS12 = (st.IsPassive && st.ApplyS2pScale) ? sStage.S12 * st.S2pScale : sStage.S12;
                    if (scaledS21 != sStage.S21 || scaledS12 != sStage.S12)
                        sStage = sStage with { S21 = scaledS21, S12 = scaledS12 };
                    if (st.IsPassive)
                    {
                        sStage = Touchstone2Port.EnforcePassiveSchur(sStage);
                        if (st.Stage.Kind == StageKind.Coupler)
                        {
                            double maxMag = CascadeEngine.DbToLin(st.Stage.CouplerMaxGainDb() * 0.5);
                            Complex cS21 = sStage.S21.Magnitude > maxMag && sStage.S21.Magnitude > 1e-18
                                ? sStage.S21 * (maxMag / sStage.S21.Magnitude) : sStage.S21;
                            Complex cS12 = sStage.S12.Magnitude > maxMag && sStage.S12.Magnitude > 1e-18
                                ? sStage.S12 * (maxMag / sStage.S12.Magnitude) : sStage.S12;
                            if (cS21 != sStage.S21 || cS12 != sStage.S12)
                                sStage = sStage with { S21 = cS21, S12 = cS12 };
                        }
                    }
                }
                else
                {
                    sStage = StageBehavioralS(st.Stage, st.Res, st.EffGainDb, freqMhz, st.StageCenterMhz, bw, st.StateChOv, st.StateGainDelta);
                }
                sTotal = CascadeTwoS2p(sTotal, sStage);
                prefixS21[k][i] = sTotal.S21;
            }
        }

        return (activeIndices, prefixS21, outOfRangeWarnings);
    }
}
