using System.Globalization;
using System.Numerics;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public static partial class SParamEngine
{
    /// <summary>
    /// Exact Redheffer Star Product for 2-port S-matrix cascade (C-1).
    /// Avoids T-matrix 1/S21 division and catastrophic cancellation in deep stopbands (e.g., two 80 dB filters).
    /// </summary>
    /// <summary>Unified reflection-to-VSWR conversion: exact (1+|Γ|)/(1-|Γ|) for |Γ| &lt; 1, +∞ for |Γ| ≥ 1.</summary>
    public static double GammaToVswr(double gammaMag)
    {
        if (!double.IsFinite(gammaMag) || gammaMag < 0.0) return double.PositiveInfinity;
        if (gammaMag >= 1.0 - 1e-9) return double.PositiveInfinity;
        return (1.0 + gammaMag) / (1.0 - gammaMag);
    }

    public static S2pPoint CascadeTwoS2p(S2pPoint a, S2pPoint b)
    {
        Complex prod = a.S22 * b.S11;
        Complex denom = Complex.One - prod;
        double scale = Math.Max(1.0, prod.Magnitude);
        if (denom.Magnitude < 1e-12 * scale)
        {
            // Phase-preserving regularization on numerical pole (prevents arbitrary real-axis phase jump)
            double eps = 1e-12 * scale;
            denom = denom.Magnitude > 1e-30 ? denom * (eps / denom.Magnitude) : new Complex(eps, 0.0);
        }
        Complex invD = Complex.One / denom;
        Complex s11 = a.S11 + a.S12 * b.S11 * a.S21 * invD;
        Complex s21 = b.S21 * a.S21 * invD;
        Complex s12 = a.S12 * b.S12 * invD;
        Complex s22 = b.S22 + b.S21 * a.S22 * b.S12 * invD;
        return new S2pPoint(a.FreqMhz, s11, s21, s12, s22);
    }

    public static List<SParamSegment> DetectSegments(ChainProject project, EvaluationResult eval)
    {
        var segments = new List<SParamSegment>();
        var segmentMixersBefore = new List<int>();
        var cur = new List<int>();
        int segIdx = 0;
        int mixersSeen = 0;
        double bw = Math.Max(eval.Summary.EffectiveBandwidthMhz, 1e-4);
        bool hasActiveMixer = false;

        void Flush()
        {
            if (cur.Count == 0) return;
            int firstI = cur[0];
            double center = (firstI < eval.Stages.Count ? eval.Stages[firstI].FreqInMhz : project.Config.CenterFreqMhz);
            center = Math.Max(center, 0.001);

            double fStart, fStop;
            if (mixersSeen == 0 && project.Config.Direction != ChainDirection.Transmit && center >= 2000.0 && center <= 18000.0)
            {
                fStart = 2000.0;
                fStop = 18000.0;
            }
            else
            {
                double minHalf = center >= 100.0 ? 50.0 : Math.Max(center * 0.25, 1e-3);
                double half = Math.Max(Math.Max(bw * 1.6, center * 0.25), minHalf);
                fStart = Math.Max(center - half, 0.001);
                fStop = Math.Max(center + half, fStart + 1e-3);
            }

            segments.Add(new SParamSegment
            {
                Index = segIdx,
                Label = mixersSeen == 0 ? Pick("RF 射频段", "RF Section") : Pick($"IF{mixersSeen} 中频段", $"IF{mixersSeen} Section"),
                StageIndices = new List<int>(cur),
                CenterFreqMhz = center,
                DefaultFStartMhz = fStart,
                DefaultFStopMhz = fStop
            });
            segmentMixersBefore.Add(mixersSeen);
            cur.Clear();
            segIdx++;
        }

        for (int i = 0; i < project.Stages.Count; i++)
        {
            var st = project.Stages[i];
            bool bypassed = i < eval.Stages.Count && eval.Stages[i].Bypassed;
            if (bypassed) continue;
            if (st.Mixer != null)
            {
                hasActiveMixer = true;
                Flush();
                mixersSeen++;
                continue;
            }
            cur.Add(i);
        }
        Flush();

        if (segments.Count == 1 && !hasActiveMixer)
        {
            segments[0].Label = Pick("全链路射频段", "Full RF Chain");
        }
        else if (segments.Count > 0 && hasActiveMixer && project.Config.Direction == ChainDirection.Transmit)
        {
            int ifCount = 0;
            for (int k = 0; k < segments.Count; k++)
                if (segmentMixersBefore[k] < mixersSeen) ifCount++;
            int ifOrd = 0;
            for (int k = 0; k < segments.Count; k++)
            {
                if (segmentMixersBefore[k] >= mixersSeen)
                {
                    var oldSeg = segments[k];
                    double c = oldSeg.CenterFreqMhz;
                    double fLo = oldSeg.DefaultFStartMhz, fHi = oldSeg.DefaultFStopMhz;
                    if (project.Config.WorkFrequencyStartMhz is double wLo && project.Config.WorkFrequencyStopMhz is double wHi
                        && wHi > wLo + 1.0 && c >= wLo && c <= wHi)
                    {
                        fLo = wLo;
                        fHi = wHi;
                    }
                    else if (c >= 2000.0 && c <= 18000.0)
                    {
                        fLo = 2000.0;
                        fHi = 18000.0;
                    }
                    segments[k] = new SParamSegment
                    {
                        Index = oldSeg.Index,
                        Label = Pick("RF 发射输出段", "TX RF Output"),
                        StageIndices = oldSeg.StageIndices,
                        CenterFreqMhz = c,
                        DefaultFStartMhz = fLo,
                        DefaultFStopMhz = fHi
                    };
                }
                else
                {
                    ifOrd++;
                    segments[k].Label = ifCount == 1
                        ? Pick("IF 中频输入段", "TX IF Input")
                        : Pick($"IF{ifOrd} 中频段", $"IF{ifOrd} Section");
                }
            }
        }

        return segments;
    }

    private static S2pPoint StageBehavioralS(
        Stage stage,
        StageResult? res,
        double effGainDb,
        double freqMhz,
        double stageCenterMhz,
        double stageBwMhz,
        int? stateChannelOverride,
        double stateGainDelta)
    {
        double baseGainDb = effGainDb;
        double vswrIn = stage.VswrIn;
        double vswrOut = stage.VswrOut;
        double slopeDb;
        double delayNs = stage.Kind switch
        {
            StageKind.Filter or StageKind.SwitchFilterBank => 0.45,
            StageKind.Cable => 0.35,
            StageKind.Amplifier => 0.12,
            _ => 0.06
        };

        if (stage.Kind == StageKind.SwitchFilterBank)
        {
            var fb = stage.FilterBank ?? FilterBankSpec.DefaultBroadband4Band();
            FilterBankChannel? ch = null;
            bool allDisabled = res?.SfbAllDisabled == true;

            bool hasValidOverride = stateChannelOverride is int ov
                && ov >= 0 && ov < fb.Channels.Count && fb.Channels[ov].Enabled;

            if (fb.AutoSelectByFreq && !hasValidOverride)
            {
                var resolved = fb.Resolve(freqMhz, null);
                allDisabled = resolved.AllDisabled;
                ch = resolved.Channel;
                if (ch != null)
                    baseGainDb = -Math.Max(ch.InsertionLossDb, 0.0) + stateGainDelta;
            }
            else if (!allDisabled && res != null && res.ActiveSfbChannelIndex >= 0 && res.ActiveSfbChannelIndex < fb.Channels.Count)
            {
                ch = fb.Channels[res.ActiveSfbChannelIndex];
                // Start from passband IL + state gain delta so ComputeChannelFilterSlope is applied before passive clamping
                baseGainDb = -Math.Max(ch.InsertionLossDb, 0.0) + stateGainDelta;
            }

            if (allDisabled || ch == null)
            {
                baseGainDb = fb.ComputeAllDisabledGainDb(stateGainDelta);
                slopeDb = 0.0;
                delayNs = 0.12;
            }
            else
            {
                vswrIn = ch.VswrIn;
                vswrOut = ch.VswrOut;
                if (ch.IsThru)
                {
                    slopeDb = 0.0;
                    delayNs = 0.15;
                }
                else
                {
                    slopeDb = ComputeChannelFilterSlope(freqMhz, ch);
                }
            }
        }
        else
        {
            bool usedFreqTable = stage.TrySampleFreqParamTable(freqMhz, out double ftGainDb, out _, out _, out _);
            if (usedFreqTable)
            {
                // Honor datasheet multi-frequency gain table directly in S21 sweeps & EVM ripple
                baseGainDb = ftGainDb + stateGainDelta;
                slopeDb = 0.0;
            }
            else
            {
                // Avoid baking single-frequency live Filter OOB rejection into broadband S-parameter passband baseline
                if (stage.Kind == StageKind.Filter && stage.FilterApplyOutOfBandRejection)
                    baseGainDb = stage.GainDb + stateGainDelta;
                else if (stage.Kind == StageKind.Coupler)
                    baseGainDb = stage.ClampCouplerGainDb(stage.EffectiveCouplerBaseGainDb() + stateGainDelta);

                double refSpan = Math.Max(Math.Max(stageCenterMhz * 1.4, stageBwMhz * 4.0), 1000.0);
                double norm = Math.Clamp((freqMhz - stageCenterMhz) / refSpan, -1.0, 1.0);
                slopeDb = stage.Kind switch
                {
                    StageKind.Amplifier => -0.9 * norm,
                    StageKind.Equalizer => stage.EqualizerSlopeDb * norm,
                    StageKind.Cable => -Math.Max(-baseGainDb, 0.0) * Math.Clamp(Math.Sqrt(freqMhz / Math.Max(stageCenterMhz, 1e-4)) - 1.0, -0.8, 1.5),
                    StageKind.Filter => (stage.FilterPassbandStartMhz.HasValue || stage.FilterPassbandStopMhz.HasValue || stage.FilterStopbandBands.Count > 0)
                        ? ComputeStageFilterDeltaDb(freqMhz, stage, stageCenterMhz, stageBwMhz)
                        : ComputeFilterSlope(freqMhz, stageCenterMhz, stageBwMhz, stage.EffectiveFilterType()),
                    _ => 0.0
                };
            }
        }

        double effectiveS21Db = stage.Kind == StageKind.Coupler
            ? stage.ClampCouplerGainDb(baseGainDb + slopeDb)
            : (stage.Kind.IsPassive() ? Math.Min(baseGainDb + slopeDb, 0.0) : (baseGainDb + slopeDb));
        double s21Mag = CascadeEngine.DbToLin(effectiveS21Db * 0.5);
        double phaseRad = -2.0 * Math.PI * (freqMhz * 1e6) * (delayNs * 1e-9);

        double gIn = CascadeEngine.VswrToGamma(vswrIn);
        double gOut = CascadeEngine.VswrToGamma(vswrOut);
        double phi11 = phaseRad * 0.6;
        double phi22;
        double s12Mag;
        if (stage.Kind.IsPassive())
        {
            // Enforce exact 2-port Schur passivity (I - S^H S >= 0) with reciprocal anti-phase port reflections:
            // phi11 + phi22 = 2*phaseRad + pi  =>  |S21|_max^2 = (1 - max(gIn,gOut))*(1 + min(gIn,gOut)).
            double maxG = Math.Max(gIn, gOut);
            double minG = Math.Min(gIn, gOut);
            double maxPassiveS21 = Math.Sqrt(Math.Max((1.0 - maxG) * (1.0 + minG), 0.0));
            s21Mag = Math.Min(s21Mag, maxPassiveS21);
            s12Mag = s21Mag;
            phi22 = 2.0 * phaseRad - phi11 + Math.PI;
        }
        else
        {
            double isoDb = stage.Kind switch
            {
                StageKind.Amplifier => -35.0,
                StageKind.Mixer => -28.0,
                _ => effectiveS21Db
            };
            s12Mag = CascadeEngine.DbToLin(isoDb * 0.5);
            phi22 = phaseRad * 0.8 + 0.5;
        }

        return new S2pPoint(
            freqMhz,
            Complex.FromPolarCoordinates(gIn, phi11),
            Complex.FromPolarCoordinates(s21Mag, phaseRad),
            Complex.FromPolarCoordinates(s12Mag, phaseRad),
            Complex.FromPolarCoordinates(gOut, phi22));
    }

    private static OperatingState? ResolveEvalOperatingState(ChainProject project, EvaluationResult eval) =>
        CascadeEngine.ResolveEvalOperatingState(project, eval);

    public static MismatchSummary ComputeVswrMismatch(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyList<int>? stageIndices = null,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        double? evalFreqMhz = null)
    {
        var active = new List<(Stage Stage, StageResult Result, double GainDb)>();
        if (stageIndices != null)
        {
            foreach (int i in stageIndices)
            {
                if (i < 0 || i >= project.Stages.Count || i >= eval.Stages.Count) continue;
                var s = project.Stages[i];
                var r = eval.Stages[i];
                if (!r.Bypassed) active.Add((s, r, r.StageGainDb));
            }
        }
        else
        {
            for (int i = 0; i < project.Stages.Count && i < eval.Stages.Count; i++)
            {
                var s = project.Stages[i];
                var r = eval.Stages[i];
                if (!r.Bypassed) active.Add((s, r, r.StageGainDb));
            }
        }

        OperatingState? activeState = ResolveEvalOperatingState(project, eval);

        (double GammaIn, double GammaOut, double TransProduct) EffectiveStageScatter(Stage st, StageResult r)
        {
            double freqMhz = evalFreqMhz ?? r.FreqInMhz;
            if (st.Kind != StageKind.SwitchFilterBank
                && s2pMap != null
                && s2pMap.TryGetValue(st.Id, out var ts)
                && ts.Points.Count > 0)
            {
                var pt = ts.SampleAt(freqMhz);
                return (Math.Min(pt.S11.Magnitude, 0.999999), Math.Min(pt.S22.Magnitude, 0.999999),
                    Math.Min(pt.S21.Magnitude * pt.S12.Magnitude, 1.0));
            }

            double gIn, gOut;
            if (st.Kind == StageKind.SwitchFilterBank && st.FilterBank != null)
            {
                int? chOv = activeState != null && activeState.StageChannelOverrides.TryGetValue(st.Id, out int ov)
                    ? ov
                    : null;
                bool hasValidChOv = chOv is int ovIdx && ovIdx >= 0 && ovIdx < st.FilterBank.Channels.Count && st.FilterBank.Channels[ovIdx].Enabled;
                if (evalFreqMhz.HasValue && st.FilterBank.AutoSelectByFreq && !hasValidChOv)
                {
                    var (_, autoCh, _, allDis) = st.FilterBank.Resolve(freqMhz, null);
                    if (!allDis && autoCh != null)
                    {
                        gIn = CascadeEngine.VswrToGamma(autoCh.VswrIn);
                        gOut = CascadeEngine.VswrToGamma(autoCh.VswrOut);
                        double linGain = Math.Pow(10.0, r.StageGainDb / 10.0);
                        return (gIn, gOut, Math.Clamp(linGain, 0.0, 1.0));
                    }
                }
                else if (!r.SfbAllDisabled && r.ActiveSfbChannelIndex >= 0 && r.ActiveSfbChannelIndex < st.FilterBank.Channels.Count)
                {
                    var ch = st.FilterBank.Channels[r.ActiveSfbChannelIndex];
                    gIn = CascadeEngine.VswrToGamma(ch.VswrIn);
                    gOut = CascadeEngine.VswrToGamma(ch.VswrOut);
                    double linGain = Math.Pow(10.0, r.StageGainDb / 10.0);
                    return (gIn, gOut, Math.Clamp(linGain, 0.0, 1.0));
                }
            }
            gIn = CascadeEngine.VswrToGamma(st.VswrIn);
            gOut = CascadeEngine.VswrToGamma(st.VswrOut);
            // Reciprocal passive stage: |S21*S12| = |S21|^2 = 10^(G/10); unilateral active stage uses nominal reverse isolation (~25 dB)
            double s21Mag = Math.Pow(10.0, r.StageGainDb / 20.0);
            double s12Mag = st.Kind.IsPassive()
                ? Math.Min(s21Mag, 1.0)
                : Math.Pow(10.0, -25.0 / 20.0);
            return (gIn, gOut, Math.Clamp(s21Mag * s12Mag, 0.0, 1.0));
        }

        double nomGain = active.Sum(x => x.GainDb);
        double minDelta = 0.0, maxDelta = 0.0;
        string worstLabel = Pick("无明显失配", "No significant mismatch");
        double worstRipple = 0.0;

        // Recursive worst-case equivalent source reflection |Gamma_eq,out| propagates cross-stage reflections
        // through matched lossless/low-loss intervening stages (fixes zero-mismatch illusion on A -> matched line -> C).
        double gammaEqOut = active.Count > 0 ? EffectiveStageScatter(active[0].Stage, active[0].Result).GammaOut : 0.0;
        for (int i = 0; i + 1 < active.Count; i++)
        {
            var a = active[i];
            var b = active[i + 1];
            var (gInB, gOutB, transB) = EffectiveStageScatter(b.Stage, b.Result);
            double prod = Math.Min(gammaEqOut * gInB, 0.999);

            // Datasheet 50-ohm insertion gain |S21|^2 already includes port return loss (1 - |Gamma|^2);
            // interstage cascade mismatch uncertainty is 1 / |1 - Gamma_eq,out * Gamma_in,B|^2.
            double hi = -20.0 * Math.Log10(1.0 - prod);
            double lo = -20.0 * Math.Log10(1.0 + prod);
            double ripple = 0.5 * (hi - lo);

            maxDelta += hi;
            minDelta += lo;

            if (ripple > worstRipple)
            {
                worstRipple = ripple;
                worstLabel = $"{a.Stage.Name} → {b.Stage.Name}";
            }

            // Update worst-case equivalent output reflection looking back from output of stage B
            double denom = Math.Max(1.0 - gammaEqOut * gInB, 1e-6);
            gammaEqOut = Math.Min(0.999, gOutB + (transB * gammaEqOut) / denom);
        }

        return new MismatchSummary
        {
            NominalGainDb = nomGain,
            MinGainDb = nomGain + minDelta,
            MaxGainDb = nomGain + maxDelta,
            RipplePlusMinusDb = 0.5 * (maxDelta - minDelta),
            WorstInterfaceLabel = worstLabel,
            WorstInterfaceRippleDb = worstRipple
        };
    }

    public enum StabilityStatus { Unstable, Marginal, UnconditionallyStable }

    /// <summary>
    /// Classifies Edwards-Sinsky mu_1 using strict mu_1 &gt; 1 unconditional stability criterion:
    /// mu &lt; 1 - 1e-6 => Unstable/Conditional, |mu - 1| &lt;= 1e-6 => Marginal boundary, mu &gt; 1 + 1e-6 => Unconditionally stable.
    /// </summary>
    public static StabilityStatus ClassifyStabilityMu(double mu)
    {
        if (!double.IsFinite(mu) || mu < 1.0 - 1e-6) return StabilityStatus.Unstable;
        if (mu <= 1.0 + 1e-6) return StabilityStatus.Marginal;
        return StabilityStatus.UnconditionallyStable;
    }

    /// <summary>
    /// Edwards-Sinsky unconditional stability factor mu_1 (Keysight ADS Mu1 / AWR VSS MU1):
    /// mu_1 = (1 - |S11|^2) / (|S22 - Delta * conj(S11)| + |S12 * S21|), Delta = S11*S22 - S12*S21.
    /// mu_1 &gt; 1 is both necessary and sufficient for unconditional 2-port stability.
    /// </summary>
    public static double ComputeStabilityMu(S2pPoint pt)
    {
        double s11Mag = pt.S11.Magnitude;
        double s22Mag = pt.S22.Magnitude;
        double num = 1.0 - s11Mag * s11Mag;
        Complex delta = pt.S11 * pt.S22 - pt.S12 * pt.S21;
        double denom = (pt.S22 - delta * Complex.Conjugate(pt.S11)).Magnitude + (pt.S12 * pt.S21).Magnitude;
        if (denom < 1e-12)
        {
            if (s11Mag > 1.0 + 1e-12) return -10.0;
            if (s22Mag > 1.0 + 1e-12) return s11Mag >= 1.0 - 1e-12 ? Math.Clamp(1.0 / s22Mag, -10.0, 20.0) : -10.0;
            if (s11Mag >= 1.0 - 1e-12 || s22Mag >= 1.0 - 1e-12) return 1.0;
            return 20.0;
        }
        return Math.Clamp(num / denom, -10.0, 20.0);
    }

    /// <summary>Classic Rollett stability factor K = (1 - |S11|^2 - |S22|^2 + |Delta|^2) / (2 * |S12 * S21|).</summary>
    public static double ComputeRollettK(S2pPoint pt)
    {
        double s11Sq = pt.S11.Magnitude * pt.S11.Magnitude;
        double s22Sq = pt.S22.Magnitude * pt.S22.Magnitude;
        Complex delta = pt.S11 * pt.S22 - pt.S12 * pt.S21;
        double num = 1.0 - s11Sq - s22Sq + delta.Magnitude * delta.Magnitude;
        double denom = 2.0 * (pt.S12 * pt.S21).Magnitude;
        if (denom < 1e-12)
        {
            if (s11Sq > 1.0 + 1e-12 || s22Sq > 1.0 + 1e-12) return -10.0;
            if (s11Sq >= 1.0 - 1e-12 || s22Sq >= 1.0 - 1e-12) return 1.0;
            return 20.0;
        }
        return Math.Clamp(num / denom, -10.0, 20.0);
    }

    public static SParamSweepResult SweepSParameters(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyDictionary<string, Touchstone2Port> s2pMap,
        SParamSegment? segment,
        double fStartMhz,
        double fStopMhz,
        int numPoints = 121,
        bool mergeMeasuredExtrema = false)
    {
        int n = Math.Max(numPoints, 5);
        double fLo = Math.Max(Math.Min(fStartMhz, fStopMhz), 1e-6);
        // Binary64 ULP at 100 GHz is ~1.5e-11 MHz; a 1e-11 relative guard avoids expanding narrowband kHz channels at microwave frequencies.
        double fHi = Math.Max(Math.Max(fStartMhz, fStopMhz), fLo + Math.Max(fLo * 1e-11, 1e-6));
        double dfMhz = (fHi - fLo) / (n - 1);
        double bw = Math.Max(eval.Summary.EffectiveBandwidthMhz, 1e-6);

        IReadOnlyList<int> indices = segment != null
            ? segment.StageIndices
            : Enumerable.Range(0, project.Stages.Count).ToList();

        var outOfRangeWarnings = new List<string>();
        foreach (int si in indices)
        {
            if (si < 0 || si >= project.Stages.Count) continue;
            var st = project.Stages[si];
            bool byp = si < eval.Stages.Count ? eval.Stages[si].Bypassed : st.Bypassed;
            if (byp || st.Mixer != null || st.Kind == StageKind.SwitchFilterBank
                || !s2pMap.TryGetValue(st.Id, out var ts) || ts.Points.Count == 0) continue;
            double tsMin = ts.Points[0].FreqMhz;
            double tsMax = ts.Points[^1].FreqMhz;
            if (fLo < tsMin - 1e-3 || fHi > tsMax + 1e-3)
                outOfRangeWarnings.Add($"S{si + 1} {st.Name} ({ts.Name}: {CascadeEngine.FormatFreq(tsMin)}~{CascadeEngine.FormatFreq(tsMax)})");
        }

        OperatingState? activeState = ResolveEvalOperatingState(project, eval);

        // Pre-resolve stage lookup metadata once outside the N-point frequency sweep loop.
        var activeStages = new List<(Stage Stage, StageResult? Res, double EffGainDb, double StageCenterMhz, int? StateChOv, double StateGainDelta, Touchstone2Port? Ts, bool IsPassive, bool ApplyS2pScale, double S2pScale)>(indices.Count);
        foreach (int si in indices)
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
            double stateGainDelta = (activeState != null && activeState.StageGainDeltas.TryGetValue(stage.Id, out double gd)
                ? gd
                : 0.0) + (res?.TempDriftAppliedGainDb ?? 0.0);
            Touchstone2Port? ts = stage.Kind != StageKind.SwitchFilterBank && s2pMap.TryGetValue(stage.Id, out var foundTs) && foundTs.Points.Count > 0
                ? foundTs
                : null;
            bool applyScale = ts != null && Math.Abs(stateGainDelta) > 1e-12;
            double scale = applyScale ? CascadeEngine.DbToLin(stateGainDelta * 0.5) : 1.0;
            activeStages.Add((stage, res, effGainDb, stageCenterMhz, stateChOv, stateGainDelta, ts, stage.Kind.IsPassive(), applyScale, scale));
        }

        S2pPoint EvalCascadeAt(double freqMhz)
        {
            var sTotal = new S2pPoint(freqMhz, Complex.Zero, Complex.One, Complex.One, Complex.Zero);
            for (int k = 0; k < activeStages.Count; k++)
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
                                ? sStage.S21 * (maxMag / sStage.S21.Magnitude)
                                : sStage.S21;
                            Complex cS12 = sStage.S12.Magnitude > maxMag && sStage.S12.Magnitude > 1e-18
                                ? sStage.S12 * (maxMag / sStage.S12.Magnitude)
                                : sStage.S12;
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
            }
            return sTotal;
        }

        var rawPoints = new S2pPoint[n];
        for (int i = 0; i < n; i++)
            rawPoints[i] = EvalCascadeAt(fLo + i * dfMhz);

        // Unwrap S21 phase for phase display; use alias-free local +-df probe for exact group delay even on long-delay SAW/cable stages.
        var unwrappedPhase = new double[n];
        for (int i = 0; i < n; i++)
        {
            double raw = rawPoints[i].S21.Phase;
            if (i == 0) unwrappedPhase[0] = raw;
            else
            {
                double diff = raw - rawPoints[i - 1].S21.Phase;
                if (diff > Math.PI) diff -= 2.0 * Math.PI;
                else if (diff < -Math.PI) diff += 2.0 * Math.PI;
                unwrappedPhase[i] = unwrappedPhase[i - 1] + diff;
            }
        }
        // Keep probe half-step <= 0.01 MHz (and proportional on ultra-narrowband sweeps so GD stays strictly inside the channel).
        double probeDfMhz = Math.Min(Math.Max(dfMhz * 0.01, 1e-7), 0.01);
        bool hasAutoSfb = activeStages.Any(st =>
            st.Stage.Kind == StageKind.SwitchFilterBank
            && st.Stage.FilterBank is { AutoSelectByFreq: true } fb
            && !(st.StateChOv is int ov && ov >= 0 && ov < fb.Channels.Count && fb.Channels[ov].Enabled));

        string GetAutoSfbSignature(double freqMhz)
        {
            var sb = new System.Text.StringBuilder();
            for (int k = 0; k < activeStages.Count; k++)
            {
                if (activeStages[k].Stage.Kind == StageKind.SwitchFilterBank
                    && activeStages[k].Stage.FilterBank is { AutoSelectByFreq: true } fb)
                {
                    int? chOv = activeStages[k].StateChOv;
                    bool hasValidOverride = chOv is int ov && ov >= 0 && ov < fb.Channels.Count && fb.Channels[ov].Enabled;
                    if (!hasValidOverride)
                    {
                        var r = fb.Resolve(freqMhz, null);
                        sb.Append(k).Append(':').Append(r.AllDisabled ? -2 : r.Index).Append(';');
                    }
                }
            }
            return sb.ToString();
        }

        string[]? pointSfbSig = null;
        if (hasAutoSfb)
        {
            pointSfbSig = new string[n];
            for (int i = 0; i < n; i++)
                pointSfbSig[i] = GetAutoSfbSignature(rawPoints[i].FreqMhz);
        }

        double gainMin = double.PositiveInfinity;
        double gainMax = double.NegativeInfinity;
        // B-P1-11: Initialize worst S11/S22 to -infinity so ultra-well-matched chains (<-99 dB) report true return loss
        double worstS11 = double.NegativeInfinity;
        double worstS22 = double.NegativeInfinity;
        double maxVswrIn = 1.0;
        double maxVswrOut = 1.0;
        double minStabilityMu = double.PositiveInfinity;
        double minRollettK = double.PositiveInfinity;
        double gdMin = double.PositiveInfinity;
        double gdMax = double.NegativeInfinity;

        var sweepPoints = new List<SweepPoint>(n);
        for (int i = 0; i < n; i++)
        {
            var pt = rawPoints[i];
            double s21Db = S2pPoint.ComplexDb(pt.S21);
            double s11Db = S2pPoint.ComplexDb(pt.S11);
            double s22Db = S2pPoint.ComplexDb(pt.S22);
            double vswrIn = GammaToVswr(pt.S11.Magnitude);
            double vswrOut = GammaToVswr(pt.S22.Magnitude);
            double mu = ComputeStabilityMu(pt);
            double rk = ComputeRollettK(pt);

            double gdNs;
            bool gdDefined = true;
            double fMinus = Math.Max(pt.FreqMhz - probeDfMhz, 1e-6);
            double fPlus = pt.FreqMhz + probeDfMhz;
            // Clamp local GD probe inside each active Touchstone [fMin, fMax] domain AND inside SFB auto-switch
            // channel boundaries so boundary clamping or filter<->thru phase discontinuities never create GD spikes.
            for (int k = 0; k < activeStages.Count; k++)
            {
                var ts = activeStages[k].Ts;
                if (ts != null && ts.Points.Count >= 2)
                {
                    double tsMin = ts.Points[0].FreqMhz;
                    double tsMax = ts.Points[^1].FreqMhz;
                    if (pt.FreqMhz >= tsMin - 1e-9 && pt.FreqMhz < tsMax - 1e-9 && fMinus < tsMin)
                        fMinus = Math.Max(fMinus, tsMin);
                    if (pt.FreqMhz <= tsMax + 1e-9 && pt.FreqMhz > tsMin + 1e-9 && fPlus > tsMax)
                        fPlus = Math.Min(fPlus, tsMax);
                }
            }
            if (hasAutoSfb)
            {
                string midSig = pointSfbSig![i];
                if (!string.Equals(GetAutoSfbSignature(fMinus), midSig, StringComparison.Ordinal))
                    fMinus = Math.Max(fMinus, pt.FreqMhz);
                if (!string.Equals(GetAutoSfbSignature(fPlus), midSig, StringComparison.Ordinal))
                    fPlus = Math.Min(fPlus, pt.FreqMhz);
            }
            double spanHz = (fPlus - fMinus) * 1e6;
            Complex s21Minus = spanHz > 0.01 ? EvalCascadeAt(fMinus).S21 : Complex.Zero;
            Complex s21Plus = spanHz > 0.01 ? EvalCascadeAt(fPlus).S21 : Complex.Zero;
            if (spanHz > 0.01 && s21Minus.Magnitude > 1e-12 && s21Plus.Magnitude > 1e-12)
            {
                double localDPhi = (s21Plus * Complex.Conjugate(s21Minus)).Phase;
                gdNs = Math.Clamp(-(localDPhi / (2.0 * Math.PI * spanHz)) * 1e9, -5000.0, 10000.0);
            }
            else if (hasAutoSfb)
            {
                // Fallback neighbor difference MUST also remain strictly within the same multi-SFB channel combination!
                string midSig = pointSfbSig![i];
                bool prevSame = i > 0 && string.Equals(pointSfbSig[i - 1], midSig, StringComparison.Ordinal);
                bool nextSame = i < n - 1 && string.Equals(pointSfbSig[i + 1], midSig, StringComparison.Ordinal);
                if (prevSame && nextSame)
                {
                    double dPhi = 0.5 * (unwrappedPhase[i + 1] - unwrappedPhase[i - 1]);
                    gdNs = Math.Clamp(-(dPhi / (2.0 * Math.PI * (dfMhz * 1e6))) * 1e9, -5000.0, 10000.0);
                }
                else if (nextSame)
                {
                    double dPhi = unwrappedPhase[i + 1] - unwrappedPhase[i];
                    gdNs = Math.Clamp(-(dPhi / (2.0 * Math.PI * (dfMhz * 1e6))) * 1e9, -5000.0, 10000.0);
                }
                else if (prevSame)
                {
                    double dPhi = unwrappedPhase[i] - unwrappedPhase[i - 1];
                    gdNs = Math.Clamp(-(dPhi / (2.0 * Math.PI * (dfMhz * 1e6))) * 1e9, -5000.0, 10000.0);
                }
                else
                {
                    gdNs = 0.0;
                    gdDefined = false;
                }
            }
            else
            {
                double dPhi = i == 0
                    ? unwrappedPhase[1] - unwrappedPhase[0]
                    : i == n - 1
                        ? unwrappedPhase[^1] - unwrappedPhase[^2]
                        : 0.5 * (unwrappedPhase[i + 1] - unwrappedPhase[i - 1]);
                gdNs = Math.Clamp(-(dPhi / (2.0 * Math.PI * (dfMhz * 1e6))) * 1e9, -5000.0, 10000.0);
            }

            if (s21Db < gainMin) gainMin = s21Db;
            if (s21Db > gainMax) gainMax = s21Db;
            if (s11Db > worstS11) worstS11 = s11Db;
            if (s22Db > worstS22) worstS22 = s22Db;
            if (vswrIn > maxVswrIn) maxVswrIn = vswrIn;
            if (vswrOut > maxVswrOut) maxVswrOut = vswrOut;
            if (mu < minStabilityMu) minStabilityMu = mu;
            if (rk < minRollettK) minRollettK = rk;
            if (gdDefined)
            {
                if (gdNs < gdMin) gdMin = gdNs;
                if (gdNs > gdMax) gdMax = gdNs;
            }

            sweepPoints.Add(new SweepPoint
            {
                FreqMhz = pt.FreqMhz,
                S21Db = s21Db,
                S12Db = S2pPoint.ComplexDb(pt.S12),
                S11Db = s11Db,
                S22Db = s22Db,
                S11Re = pt.S11.Real,
                S11Im = pt.S11.Imaginary,
                S22Re = pt.S22.Real,
                S22Im = pt.S22.Imaginary,
                S11PhaseDeg = pt.S11.Phase * 180.0 / Math.PI,
                VswrIn = vswrIn,
                VswrOut = vswrOut,
                GroupDelayNs = gdNs,
                GroupDelayDefined = gdDefined,
                PhaseDeg = unwrappedPhase[i] * 180.0 / Math.PI,
                StabilityMu = mu
            });
        }

        // B-P1-10: Evaluate all measured Touchstone .s2p frequencies strictly inside (fLo, fHi) AND merge any
        // extremal measured resonance/dip/stability nodes into sweepPoints so chart, markers, CSV & KPIs stay 100% consistent.
        var measuredFreqs = new SortedSet<double>();
        for (int k = 0; k < activeStages.Count; k++)
        {
            var ts = activeStages[k].Ts;
            if (ts == null || ts.Points.Count == 0) continue;
            var tPts = ts.Points;
            int loIdx = 0, hiIdx = tPts.Count;
            double loLim = fLo + 1e-9, hiLim = fHi - 1e-9;
            while (loIdx < hiIdx)
            {
                int mid = loIdx + ((hiIdx - loIdx) >> 1);
                if (tPts[mid].FreqMhz <= loLim) loIdx = mid + 1;
                else hiIdx = mid;
            }
            for (int p = loIdx; p < tPts.Count; p++)
            {
                double fM = tPts[p].FreqMhz;
                if (fM >= hiLim) break;
                measuredFreqs.Add(fM);
            }
        }
        var extraExtremeFreqs = new SortedSet<double>();
        double gridGainMin = gainMin, gridGainMax = gainMax, gridWorstS11 = worstS11, gridWorstS22 = worstS22, gridMinMu = minStabilityMu;
        double? bestS21LoF = null, bestS21HiF = null, bestS11F = null, bestS22F = null, bestMuF = null;
        foreach (double fM in measuredFreqs)
        {
            var mPt = EvalCascadeAt(fM);
            double ms21 = S2pPoint.ComplexDb(mPt.S21);
            double ms11 = S2pPoint.ComplexDb(mPt.S11);
            double ms22 = S2pPoint.ComplexDb(mPt.S22);
            double mvIn = GammaToVswr(mPt.S11.Magnitude);
            double mvOut = GammaToVswr(mPt.S22.Magnitude);
            double mMu = ComputeStabilityMu(mPt);
            double mRk = ComputeRollettK(mPt);
            if (ms21 < gainMin) { gainMin = ms21; if (ms21 < gridGainMin - 0.05) bestS21LoF = fM; }
            if (ms21 > gainMax) { gainMax = ms21; if (ms21 > gridGainMax + 0.05) bestS21HiF = fM; }
            if (ms11 > worstS11) { worstS11 = ms11; if (ms11 > gridWorstS11 + 0.05) bestS11F = fM; }
            if (ms22 > worstS22) { worstS22 = ms22; if (ms22 > gridWorstS22 + 0.05) bestS22F = fM; }
            if (mvIn > maxVswrIn) maxVswrIn = mvIn;
            if (mvOut > maxVswrOut) maxVswrOut = mvOut;
            if (mMu < minStabilityMu) { minStabilityMu = mMu; if (mMu < gridMinMu - 1e-3) bestMuF = fM; }
            if (mRk < minRollettK) minRollettK = mRk;
        }
        if (bestS21LoF.HasValue) extraExtremeFreqs.Add(bestS21LoF.Value);
        if (bestS21HiF.HasValue) extraExtremeFreqs.Add(bestS21HiF.Value);
        if (bestS11F.HasValue) extraExtremeFreqs.Add(bestS11F.Value);
        if (bestS22F.HasValue) extraExtremeFreqs.Add(bestS22F.Value);
        if (bestMuF.HasValue) extraExtremeFreqs.Add(bestMuF.Value);

        if (mergeMeasuredExtrema && extraExtremeFreqs.Count > 0)
        {
            foreach (double fM in extraExtremeFreqs)
            {
                if (sweepPoints.Any(sp => Math.Abs(sp.FreqMhz - fM) < 1e-6)) continue;
                var mPt = EvalCascadeAt(fM);
                double fMinus = Math.Clamp(fM - probeDfMhz, fLo, fHi);
                double fPlus = Math.Clamp(fM + probeDfMhz, fLo, fHi);
                double mGd = 0.0;
                bool mGdDef = fPlus > fMinus + 1e-9;
                if (mGdDef)
                {
                    var pMinus = EvalCascadeAt(fMinus);
                    var pPlus = EvalCascadeAt(fPlus);
                    double dPhi = pPlus.S21.Phase - pMinus.S21.Phase;
                    if (dPhi > Math.PI) dPhi -= 2.0 * Math.PI;
                    else if (dPhi < -Math.PI) dPhi += 2.0 * Math.PI;
                    double dFreqHz = Math.Max((fPlus - fMinus) * 1e6, 1.0);
                    mGd = Math.Clamp(-dPhi / (2.0 * Math.PI * dFreqHz) * 1e9, -5000.0, 10000.0);
                }
                sweepPoints.Add(new SweepPoint
                {
                    FreqMhz = fM,
                    S21Db = S2pPoint.ComplexDb(mPt.S21),
                    S12Db = S2pPoint.ComplexDb(mPt.S12),
                    S11Db = S2pPoint.ComplexDb(mPt.S11),
                    S22Db = S2pPoint.ComplexDb(mPt.S22),
                    S11Re = mPt.S11.Real,
                    S11Im = mPt.S11.Imaginary,
                    S22Re = mPt.S22.Real,
                    S22Im = mPt.S22.Imaginary,
                    S11PhaseDeg = mPt.S11.Phase * 180.0 / Math.PI,
                    VswrIn = GammaToVswr(mPt.S11.Magnitude),
                    VswrOut = GammaToVswr(mPt.S22.Magnitude),
                    GroupDelayNs = mGd,
                    GroupDelayDefined = mGdDef,
                    PhaseDeg = mPt.S21.Phase * 180.0 / Math.PI,
                    StabilityMu = ComputeStabilityMu(mPt)
                });
            }
            sweepPoints.Sort((a, b) => a.FreqMhz.CompareTo(b.FreqMhz));
            // Re-unwrap phase monotonically across merged measured extrema so no +/-360 deg spikes appear
            for (int i = 1; i < sweepPoints.Count; i++)
            {
                double prev = sweepPoints[i - 1].PhaseDeg;
                double cur = sweepPoints[i].PhaseDeg;
                double diff = cur - prev;
                double wraps = Math.Round(diff / 360.0);
                if (Math.Abs(wraps) >= 1.0)
                {
                    double fixedPhase = cur - wraps * 360.0;
                    var sp = sweepPoints[i];
                    sweepPoints[i] = new SweepPoint
                    {
                        FreqMhz = sp.FreqMhz, S21Db = sp.S21Db, S12Db = sp.S12Db,
                        S11Db = sp.S11Db, S22Db = sp.S22Db,
                        S11Re = sp.S11Re, S11Im = sp.S11Im, S22Re = sp.S22Re, S22Im = sp.S22Im,
                        S11PhaseDeg = sp.S11PhaseDeg, VswrIn = sp.VswrIn, VswrOut = sp.VswrOut,
                        GroupDelayNs = sp.GroupDelayNs, GroupDelayDefined = sp.GroupDelayDefined,
                        PhaseDeg = fixedPhase, StabilityMu = sp.StabilityMu
                    };
                }
            }
        }

        double refCenter = segment?.CenterFreqMhz ?? eval.Summary.EffectiveFreqMhz;
        double mismatchFreq = (refCenter >= fLo && refCenter <= fHi) ? refCenter : 0.5 * (fLo + fHi);
        var mismatch = ComputeVswrMismatch(project, eval, segment?.StageIndices, s2pMap, mismatchFreq);
        return new SParamSweepResult
        {
            Points = sweepPoints,
            GainMinDb = gainMin,
            GainMaxDb = gainMax,
            GainFlatnessDb = gainMax - gainMin,
            WorstS11Db = double.IsFinite(worstS11) ? worstS11 : -99.0,
            WorstS22Db = double.IsFinite(worstS22) ? worstS22 : -99.0,
            MaxVswrIn = maxVswrIn,
            MaxVswrOut = maxVswrOut,
            MinStabilityMu = double.IsFinite(minStabilityMu) ? minStabilityMu : 1.0,
            MinRollettK = double.IsFinite(minRollettK) ? minRollettK : 1.0,
            GroupDelayRippleNs = (double.IsFinite(gdMin) && double.IsFinite(gdMax)) ? Math.Max(gdMax - gdMin, 0.0) : 0.0,
            Mismatch = mismatch,
            OutOfRangeWarnings = outOfRangeWarnings
        };
    }

    /// <summary>
    /// Single-source-of-truth broadband S-parameter segment evaluator &amp; worst port VSWR (both input &amp; output ports)
    /// shared across AppController spec checks and HTML / Excel / Word exporters (H-11).
    /// </summary>
    public static (List<(SParamSegment Seg, SParamSweepResult Res)> Segments, double? WorstVswr) EvaluateAllSegments(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap,
        int pointsPerSegment = 81)
    {
        var map = s2pMap ?? new Dictionary<string, Touchstone2Port>();
        var segs = DetectSegments(project, eval);
        var list = new List<(SParamSegment, SParamSweepResult)>(segs.Count);
        if (segs.Count == 0)
            return (list, null);

        double bw = Math.Max(eval.Summary.EffectiveBandwidthMhz, 1e-6);
        double worst = 1.0;
        foreach (var seg in segs)
        {
            // Evaluate compliance & in-band S-parameter metrics strictly over the active operating channel [center - BW/2, center + BW/2]
            // rather than invading reflective filter stopbands with a forced 25% fractional span.
            double halfBw = bw * 0.5;
            double f1 = Math.Max(seg.CenterFreqMhz - halfBw, 1e-6);
            double f2 = Math.Max(seg.CenterFreqMhz + halfBw, f1 + Math.Max(f1 * 1e-11, 1e-6));
            var sweep = SweepSParameters(project, eval, map, seg, f1, f2, pointsPerSegment);
            list.Add((seg, sweep));
            worst = Math.Max(worst, sweep.WorstPortVswr);
        }
        return (list, worst);
    }
}
