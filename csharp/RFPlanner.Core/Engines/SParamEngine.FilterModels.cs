using System.Globalization;
using System.Numerics;
using RFPlanner.Core.Models;

namespace RFPlanner.Core.Engines;

public static partial class SParamEngine
{
    /// <summary>
    /// Unified behavioral frequency response delta (<= 0 dB relative to nominal center insertion loss)
    /// for standalone Filter stages, incorporating filter topology (LPF/HPF/BPF/BSF), filter order N,
    /// in-band ripple, band-edge roll-off, explicit BSF outer passband shoulders, and custom multi-band
    /// stopband rejection specifications.
    /// </summary>
    public static double ComputeStageFilterDeltaDb(
        double freqMhz,
        Stage stage,
        double fallbackCenterMhz = 10000.0,
        double fallbackBwMhz = 500.0)
    {
        var ft = stage.EffectiveFilterType();
        bool hasStart = stage.FilterPassbandStartMhz.HasValue;
        bool hasStop = stage.FilterPassbandStopMhz.HasValue;
        if (!hasStart && !hasStop)
        {
            return stage.FilterStopbandBands is { Count: > 0 }
                ? -(stage.TryGetStopbandSpecRejectionAt(freqMhz) ?? 0.0)
                : 0.0;
        }
        // Align partial-bound handling with CascadeEngine and EvaluatePreselectorRejectionAt:
        // partial BandStop (or LPF without Stop / HPF without Start) is unconfigured except explicit custom stopbands;
        // single-bound BandPass behaves cleanly as an open-ended HighPass (>= start) or LowPass (<= stop).
        if ((ft == FilterType.BandStop && (!hasStart || !hasStop))
            || (ft == FilterType.LowPass && !hasStop)
            || (ft == FilterType.HighPass && !hasStart))
        {
            return -(stage.TryGetStopbandSpecRejectionAt(freqMhz) ?? 0.0);
        }
        if (ft == FilterType.BandPass)
        {
            if (hasStart && !hasStop) ft = FilterType.HighPass;
            else if (!hasStart && hasStop) ft = FilterType.LowPass;
        }
        double startMhz = stage.FilterPassbandStartMhz ?? 0.0;
        double stopMhz = stage.FilterPassbandStopMhz
            ?? (ft == FilterType.HighPass
                ? Math.Max(startMhz * 10.0, Math.Max(fallbackCenterMhz + fallbackBwMhz, 100.0))
                : Math.Max(fallbackCenterMhz + fallbackBwMhz, 100.0));
        var ch = new FilterBankChannel
        {
            FilterType = ft,
            FreqStartMhz = startMhz,
            FreqStopMhz = stopMhz,
            RejectionDb = stage.FilterRejectionDb ?? 50.0,
            PassbandRippleDb = Math.Max(stage.FilterPassbandRippleDb, 0.0),
            BandEdgeLossDb = Math.Max(stage.FilterBandEdgeLossDb, 0.0),
            FilterOrder = Math.Clamp(stage.FilterOrder, 2, 15),
            BsfPassLowMhz = stage.FilterBsfPassLowMhz,
            BsfPassHighMhz = stage.FilterBsfPassHighMhz,
            StopbandBands = stage.FilterStopbandBands ?? new List<FilterStopbandSpec>()
        };
        return ComputeChannelFilterSlope(freqMhz, ch);
    }

    /// <summary>
    /// Evaluates the effective out-of-band relative rejection (dB &gt;= 0) provided by a Filter or SwitchFilterBank
    /// at a target spurious/image frequency using the unified continuous filter roll-off model
    /// (<see cref="ComputeChannelFilterSlope"/> / <see cref="ComputeStageFilterDeltaDb"/>), returning 0 dB
    /// when the target frequency lies inside the passband (unless hit by an explicit custom stopband).
    /// </summary>
    private static double EvaluateContinuousRelativeRejection(
        FilterBankChannel ch,
        bool hasStart,
        bool hasStop,
        double signalFreqMhz,
        double targetFreqMhz)
    {
        var ft = ch.FilterType;
        double f1 = hasStart && hasStop ? Math.Min(ch.FreqStartMhz, ch.FreqStopMhz) : ch.FreqStartMhz;
        double f2 = hasStart && hasStop ? Math.Max(ch.FreqStartMhz, ch.FreqStopMhz) : ch.FreqStopMhz;

        bool hasCustomHit = ch.TryGetStopbandSpecRejectionAt(targetFreqMhz) is > 0.0;
        if (!hasCustomHit)
        {
            if (ft == FilterType.BandStop)
            {
                if (!hasStart || !hasStop) return 0.0;
                bool outsideLow = ch.BsfPassLowMhz is double pl && pl > 0.0 && pl < f1 && targetFreqMhz <= pl;
                bool outsideHigh = ch.BsfPassHighMhz is double ph && ph > f2 && targetFreqMhz >= ph;
                if (outsideLow || outsideHigh) return 0.0;
            }
            else
            {
                bool inPassband = ft switch
                {
                    FilterType.LowPass => !hasStop || targetFreqMhz <= f2,
                    FilterType.HighPass => !hasStart || targetFreqMhz >= f1,
                    _ => (!hasStart || targetFreqMhz >= f1) && (!hasStop || targetFreqMhz <= f2)
                };
                if (inPassband) return 0.0;
            }
        }

        // Suppress in-band ripple term when computing pure relative stopband rejection so far-out
        // passband points on BSF or shallow ripple dips never fabricate artificial rejection.
        FilterBankChannel evalCh = ch.PassbandRippleDb > 0.0
            ? new FilterBankChannel
            {
                FilterType = ch.FilterType,
                FreqStartMhz = ch.FreqStartMhz,
                FreqStopMhz = ch.FreqStopMhz,
                RejectionDb = ch.RejectionDb,
                PassbandRippleDb = 0.0,
                BandEdgeLossDb = ch.BandEdgeLossDb,
                FilterOrder = ch.FilterOrder,
                BsfPassLowMhz = ch.BsfPassLowMhz,
                BsfPassHighMhz = ch.BsfPassHighMhz,
                StopbandBands = ch.StopbandBands
            }
            : ch;

        double sigDelta = ComputeChannelFilterSlope(signalFreqMhz, evalCh);
        double tgtDelta = ComputeChannelFilterSlope(targetFreqMhz, evalCh);
        return Math.Max(0.0, sigDelta - tgtDelta);
    }

    /// <summary>
    /// Evaluates the signed relative filter gain H(targetFreqMhz) - H(signalFreqMhz) in dB,
    /// preserving in-band passband ripple and band-edge loss for accurate blocker &amp; IM3 propagation.
    /// </summary>
    public static double EvaluateRelativeFilterGainDb(
        Stage stage,
        double signalFreqMhz,
        double targetFreqMhz,
        int? stateChannelOverride = null)
    {
        if (stage.Kind == StageKind.SwitchFilterBank)
        {
            var fb = stage.FilterBank ?? FilterBankSpec.DefaultBroadband4Band();
            var (_, ch, _, allDisabled) = fb.Resolve(signalFreqMhz, stateChannelOverride);
            if (allDisabled || ch == null || ch.IsThru) return 0.0;
            return ComputeChannelFilterSlope(targetFreqMhz, ch) - ComputeChannelFilterSlope(signalFreqMhz, ch);
        }

        if (stage.Kind == StageKind.Filter)
        {
            bool hasStart = stage.FilterPassbandStartMhz.HasValue;
            bool hasStop = stage.FilterPassbandStopMhz.HasValue;
            if (!hasStart && !hasStop)
                return -EvaluatePreselectorRejectionAt(stage, signalFreqMhz, targetFreqMhz, stateChannelOverride);

            var ft = stage.EffectiveFilterType();
            if ((ft == FilterType.BandStop && (!hasStart || !hasStop))
                || (ft == FilterType.LowPass && !hasStop)
                || (ft == FilterType.HighPass && !hasStart))
                return -EvaluatePreselectorRejectionAt(stage, signalFreqMhz, targetFreqMhz, stateChannelOverride);

            if (ft == FilterType.BandPass)
            {
                if (hasStart && !hasStop) ft = FilterType.HighPass;
                else if (!hasStart && hasStop) ft = FilterType.LowPass;
            }
            double startMhz = stage.FilterPassbandStartMhz ?? 0.0;
            double stopMhz = stage.FilterPassbandStopMhz
                ?? (ft == FilterType.HighPass
                    ? Math.Max(startMhz * 10.0, Math.Max(signalFreqMhz + 100.0, 100.0))
                    : Math.Max(signalFreqMhz + 100.0, 100.0));
            var synthCh = new FilterBankChannel
            {
                FilterType = ft,
                FreqStartMhz = startMhz,
                FreqStopMhz = stopMhz,
                RejectionDb = stage.FilterRejectionDb ?? 35.0,
                PassbandRippleDb = Math.Max(stage.FilterPassbandRippleDb, 0.0),
                BandEdgeLossDb = Math.Max(stage.FilterBandEdgeLossDb, 0.0),
                FilterOrder = Math.Clamp(stage.FilterOrder, 2, 15),
                BsfPassLowMhz = stage.FilterBsfPassLowMhz,
                BsfPassHighMhz = stage.FilterBsfPassHighMhz,
                StopbandBands = stage.FilterStopbandBands ?? new List<FilterStopbandSpec>()
            };
            return ComputeChannelFilterSlope(targetFreqMhz, synthCh) - ComputeChannelFilterSlope(signalFreqMhz, synthCh);
        }

        return 0.0;
    }

    public static double EvaluatePreselectorRejectionAt(
        Stage stage,
        double signalFreqMhz,
        double targetFreqMhz,
        int? stateChannelOverride = null)
    {
        if (stage.Kind == StageKind.SwitchFilterBank)
        {
            var fb = stage.FilterBank ?? FilterBankSpec.DefaultBroadband4Band();
            var (_, ch, _, allDisabled) = fb.Resolve(signalFreqMhz, stateChannelOverride);
            if (allDisabled || ch == null || ch.IsThru) return 0.0;
            bool hasS = ch.FilterType == FilterType.HighPass ? ch.FreqStartMhz > 0.0 : (ch.FilterType != FilterType.LowPass && ch.FreqStopMhz > 0.0);
            bool hasE = ch.FilterType == FilterType.LowPass ? ch.FreqStopMhz > 0.0 : (ch.FilterType != FilterType.HighPass && ch.FreqStopMhz > 0.0);
            return EvaluateContinuousRelativeRejection(ch, hasS, hasE, signalFreqMhz, targetFreqMhz);
        }

        if (stage.Kind == StageKind.Filter)
        {
            bool hasStart = stage.FilterPassbandStartMhz.HasValue;
            bool hasStop = stage.FilterPassbandStopMhz.HasValue;
            if (!hasStart && !hasStop)
            {
                if (stage.TryGetStopbandSpecRejectionAt(targetFreqMhz) is double customAtImg)
                    return Math.Max(customAtImg, 0.0);
                // Generic filter with no explicit passband bounds passes signals near signalFreqMhz (0 dB rejection)
                // and applies FilterRejectionDb only to clearly out-of-band image/spurious frequencies.
                double nearBandHalf = Math.Max(Math.Abs(signalFreqMhz) * 0.1, 10.0);
                return Math.Abs(targetFreqMhz - signalFreqMhz) <= nearBandHalf
                    ? 0.0
                    : Math.Max(stage.FilterRejectionDb ?? 35.0, 0.0);
            }

            var ft = stage.EffectiveFilterType();
            if ((ft == FilterType.BandStop && (!hasStart || !hasStop))
                || (ft == FilterType.LowPass && !hasStop)
                || (ft == FilterType.HighPass && !hasStart))
            {
                return Math.Max(stage.TryGetStopbandSpecRejectionAt(targetFreqMhz) ?? 0.0, 0.0);
            }
            if (ft == FilterType.BandPass)
            {
                if (hasStart && !hasStop) ft = FilterType.HighPass;
                else if (!hasStart && hasStop) ft = FilterType.LowPass;
            }
            double startMhz = stage.FilterPassbandStartMhz ?? 0.0;
            double stopMhz = stage.FilterPassbandStopMhz
                ?? (ft == FilterType.HighPass
                    ? Math.Max(startMhz * 10.0, Math.Max(signalFreqMhz + 100.0, 100.0))
                    : Math.Max(signalFreqMhz + 100.0, 100.0));
            var synthCh = new FilterBankChannel
            {
                FilterType = ft,
                FreqStartMhz = startMhz,
                FreqStopMhz = stopMhz,
                RejectionDb = stage.FilterRejectionDb ?? 35.0,
                PassbandRippleDb = 0.0,
                BandEdgeLossDb = Math.Max(stage.FilterBandEdgeLossDb, 0.0),
                FilterOrder = Math.Clamp(stage.FilterOrder, 2, 15),
                BsfPassLowMhz = stage.FilterBsfPassLowMhz,
                BsfPassHighMhz = stage.FilterBsfPassHighMhz,
                StopbandBands = stage.FilterStopbandBands ?? new List<FilterStopbandSpec>()
            };
            return EvaluateContinuousRelativeRejection(synthCh, hasStart, hasStop, signalFreqMhz, targetFreqMhz);
        }

        return 0.0;
    }

    public static double ComputeChannelFilterSlope(double freqMhz, FilterBankChannel ch)
    {
        double baseDelta = ComputeChannelFilterBaseSlope(freqMhz, ch);
        var bands = ch.StopbandBands;
        if (bands == null || bands.Count == 0)
            return baseDelta;

        var ft = ch.FilterType;
        double f1 = ft == FilterType.HighPass
            ? Math.Max(ch.FreqStartMhz, 0.0)
            : Math.Max(Math.Min(ch.FreqStartMhz, ch.FreqStopMhz), 0.0);
        double f2 = ft == FilterType.LowPass
            ? Math.Max(ch.FreqStopMhz, 1e-4)
            : Math.Max(Math.Max(ch.FreqStartMhz, ch.FreqStopMhz), f1 + 1e-4);
        double edgeLoss = Math.Clamp(ch.BandEdgeLossDb, 0.0, 15.0);
        double ripple = Math.Clamp(ch.PassbandRippleDb, 0.0, 10.0);
        int order = Math.Clamp(ch.FilterOrder <= 0 ? 5 : ch.FilterOrder, 2, 15);
        double edgeAtCutoff = edgeLoss + (ripple > 1e-6 && (order & 1) == 1 ? ripple : 0.0);

        // Direct hit inside any configured stopband band [lo, hi]
        double? directRej = null;
        foreach (var b in bands)
        {
            double lo = Math.Min(b.FreqStartMhz, b.FreqStopMhz);
            double hi = Math.Max(b.FreqStartMhz, b.FreqStopMhz);
            if (hi <= lo) continue;
            if (freqMhz >= lo && freqMhz <= hi)
            {
                double rej = Math.Max(b.RejectionDb, 0.0);
                directRej = directRej.HasValue ? Math.Max(directRej.Value, rej) : rej;
            }
        }
        if (directRej.HasValue)
            return Math.Min(baseDelta, -Math.Max(directRej.Value, 0.0));

        if (ft != FilterType.BandStop)
        {
            bool isBelowPass = (ft == FilterType.BandPass || ft == FilterType.HighPass) && freqMhz < f1;
            bool isAbovePass = (ft == FilterType.BandPass || ft == FilterType.LowPass) && freqMhz > f2;

            if (isBelowPass)
            {
                double rightEdge = f1;
                double rightAtt = edgeAtCutoff;
                double leftEdge = double.NegativeInfinity;
                double leftAtt = Math.Max(ch.RejectionDb, 0.0);

                foreach (var b in bands)
                {
                    double lo = Math.Min(b.FreqStartMhz, b.FreqStopMhz);
                    double hi = Math.Max(b.FreqStartMhz, b.FreqStopMhz);
                    if (hi <= lo || lo >= f1) continue;
                    double rej = Math.Max(b.RejectionDb, 0.0);
                    if (hi <= freqMhz && hi > leftEdge) { leftEdge = hi; leftAtt = rej; }
                    if (lo >= freqMhz && lo < rightEdge) { rightEdge = lo; rightAtt = rej; }
                }

                if (double.IsFinite(leftEdge) && rightEdge > leftEdge)
                {
                    double t = Math.Clamp((rightEdge - freqMhz) / (rightEdge - leftEdge), 0.0, 1.0);
                    double shaped = Math.Pow(t, Math.Clamp(order * 0.35, 1.0, 3.5));
                    return Math.Min(baseDelta, -Math.Max(rightAtt + (leftAtt - rightAtt) * shaped, 0.0));
                }
                if (!double.IsFinite(leftEdge) && rightEdge < f1)
                {
                    // Deeper into stopband past outermost low-side custom stopband: never jump back up above its rejection
                    return Math.Min(baseDelta, -Math.Max(rightAtt, 0.0));
                }
            }
            else if (isAbovePass)
            {
                double leftEdge = f2;
                double leftAtt = edgeAtCutoff;
                double rightEdge = double.PositiveInfinity;
                double rightAtt = Math.Max(ch.RejectionDb, 0.0);

                foreach (var b in bands)
                {
                    double lo = Math.Min(b.FreqStartMhz, b.FreqStopMhz);
                    double hi = Math.Max(b.FreqStartMhz, b.FreqStopMhz);
                    if (hi <= lo || hi <= f2) continue;
                    double rej = Math.Max(b.RejectionDb, 0.0);
                    if (lo >= freqMhz && lo < rightEdge) { rightEdge = lo; rightAtt = rej; }
                    if (hi <= freqMhz && hi > leftEdge) { leftEdge = hi; leftAtt = rej; }
                }

                if (double.IsFinite(rightEdge) && rightEdge > leftEdge)
                {
                    double t = Math.Clamp((freqMhz - leftEdge) / (rightEdge - leftEdge), 0.0, 1.0);
                    double shaped = Math.Pow(t, Math.Clamp(order * 0.35, 1.0, 3.5));
                    return Math.Min(baseDelta, -Math.Max(leftAtt + (rightAtt - leftAtt) * shaped, 0.0));
                }
                if (!double.IsFinite(rightEdge) && leftEdge > f2)
                {
                    // Deeper into stopband past outermost high-side custom stopband: never jump back up above its rejection
                    return Math.Min(baseDelta, -Math.Max(leftAtt, 0.0));
                }
            }
        }

        return baseDelta;
    }

    private static double ComputeChannelFilterBaseSlope(double freqMhz, FilterBankChannel ch)
    {
        double f1 = ch.FilterType == FilterType.HighPass
            ? Math.Max(ch.FreqStartMhz, 0.0)
            : Math.Max(Math.Min(ch.FreqStartMhz, ch.FreqStopMhz), 0.0);
        double f2 = ch.FilterType == FilterType.LowPass
            ? Math.Max(ch.FreqStopMhz, 1e-4)
            : Math.Max(Math.Max(ch.FreqStartMhz, ch.FreqStopMhz), f1 + 1e-4);
        double maxRej = Math.Max(ch.RejectionDb, 0.0);
        double ripple = Math.Clamp(ch.PassbandRippleDb, 0.0, 10.0);
        double edgeLoss = Math.Clamp(ch.BandEdgeLossDb, 0.0, 15.0);
        int order = Math.Clamp(ch.FilterOrder <= 0 ? 5 : ch.FilterOrder, 2, 15);
        double orderExp = 2.0 * order;
        double bw = Math.Max(f2 - f1, 1e-4);
        double trans = ch.FilterType switch
        {
            FilterType.LowPass => Math.Max(f2 * (0.60 / order), 1e-4),
            FilterType.HighPass => Math.Max(f1 * (0.60 / order), 1e-4),
            _ => Math.Max(bw * (0.60 / order), 1e-4)
        };

        double InBandLoss(double uNorm)
        {
            double u = Math.Clamp(uNorm, -1.0, 1.0);
            double edgeTerm = edgeLoss * Math.Pow(Math.Abs(u), 4.0);
            double rippleTerm = ripple > 1e-6
                ? ripple * 0.5 * (1.0 - Math.Cos(order * Math.PI * u))
                : 0.0;
            return -(edgeTerm + rippleTerm);
        }
        // Start stopband roll-off from exact passband-edge attenuation (-InBandLoss(1.0)) so odd-order
        // filters with PassbandRippleDb > 0 never jump UP when crossing outside cutoff.
        double edgeAttAtCutoff = Math.Min(-InBandLoss(1.0), maxRej);

        switch (ch.FilterType)
        {
            case FilterType.LowPass:
                if (freqMhz <= f2)
                {
                    double u = f2 > 1e-6 ? Math.Clamp(freqMhz / f2, 0.0, 1.0) : 0.0;
                    return InBandLoss(u);
                }
                {
                    double x = (freqMhz - f2) / trans;
                    double roll = edgeAttAtCutoff + 10.0 * Math.Log10(1.0 + Math.Pow(x, orderExp));
                    return -Math.Min(roll, maxRej);
                }
            case FilterType.HighPass:
                if (freqMhz >= f1)
                {
                    double u = freqMhz > 1e-6 ? Math.Clamp(f1 / freqMhz, 0.0, 1.0) : 0.0;
                    return InBandLoss(u);
                }
                {
                    double x = (f1 - freqMhz) / trans;
                    double roll = edgeAttAtCutoff + 10.0 * Math.Log10(1.0 + Math.Pow(x, orderExp));
                    return -Math.Min(roll, maxRej);
                }
            case FilterType.BandStop:
                {
                    if (freqMhz >= f1 && freqMhz <= f2) return -maxRej;
                    bool onLowSide = freqMhz < f1;
                    double dist = onLowSide ? (f1 - freqMhz) : (freqMhz - f2);

                    double? explicitPassEdge = onLowSide ? ch.BsfPassLowMhz : ch.BsfPassHighMhz;
                    bool hasExplicitShoulder = (onLowSide && explicitPassEdge is double plVal && plVal > 0 && plVal < f1)
                        || (!onLowSide && explicitPassEdge is double phVal && phVal > f2);
                    double shoulderSpan = hasExplicitShoulder
                        ? (onLowSide ? Math.Max(f1 - explicitPassEdge!.Value, 1e-4) : Math.Max(explicitPassEdge!.Value - f2, 1e-4))
                        : Math.Max(bw * (0.75 / order), 1e-4);

                    if (hasExplicitShoulder)
                    {
                        double effEdgeLoss = Math.Min(edgeLoss, maxRej);
                        if (dist <= shoulderSpan)
                        {
                            // Smooth steep notch skirt from -maxRej at notch edge to -effEdgeLoss at passband shoulder
                            double t = Math.Clamp(dist / shoulderSpan, 0.0, 1.0);
                            double att = effEdgeLoss + (maxRej - effEdgeLoss) * Math.Pow(1.0 - t, Math.Clamp(order * 0.65, 1.5, 6.0));
                            return -Math.Min(att, maxRej);
                        }
                        // Outer passband beyond shoulder: smooth edge decay + ripple
                        double excess = (dist - shoulderSpan) / Math.Max(shoulderSpan, 1e-4);
                        double tailEdge = effEdgeLoss / (1.0 + excess * excess * 4.0);
                        double rip = ripple > 1e-6 ? ripple * 0.5 * (1.0 - Math.Cos(order * Math.PI * Math.Min(excess, 4.0))) : 0.0;
                        return -Math.Min(tailEdge + rip, maxRej);
                    }

                    double x = dist / shoulderSpan;
                    double attDefault = maxRej / (1.0 + Math.Pow(x, Math.Max(order * 0.8, 3.5)) * 16.0);
                    double ripFade = Math.Clamp(1.0 - attDefault, 0.0, 1.0);
                    double ripDefault = ripple > 1e-6 && ripFade > 0.0
                        ? ripple * 0.5 * (1.0 - Math.Cos(order * Math.PI * Math.Min(x, 4.0))) * ripFade
                        : 0.0;
                    return -Math.Min(attDefault + ripDefault, maxRej);
                }
            default:
                if (freqMhz >= f1 && freqMhz <= f2)
                {
                    double fMid = 0.5 * (f1 + f2);
                    double halfBw = Math.Max(0.5 * (f2 - f1), 1e-6);
                    return InBandLoss((freqMhz - fMid) / halfBw);
                }
                {
                    double dist = freqMhz < f1 ? (f1 - freqMhz) : (freqMhz - f2);
                    double x = dist / trans;
                    double roll = edgeAttAtCutoff + 10.0 * Math.Log10(1.0 + Math.Pow(x, orderExp));
                    return -Math.Min(roll, maxRej);
                }
        }
    }

    private static double ComputeFilterSlope(double freqMhz, double stageCenterMhz, double stageBwMhz, FilterType filterType)
    {
        double halfPass = (stageCenterMhz >= 3000.0 && stageBwMhz < 1500.0)
            ? Math.Max(stageCenterMhz * 0.35, stageBwMhz * 1.5)
            : Math.Max(stageBwMhz * 0.65, 25.0);

        switch (filterType)
        {
            case FilterType.LowPass:
                {
                    double fCut = stageCenterMhz + halfPass;
                    double ratio = freqMhz / Math.Max(fCut, 1e-4);
                    if (ratio > 1.0)
                    {
                        double x = (ratio - 1.0) * 3.0;
                        return Math.Max(-10.0 * Math.Log10(1.0 + x * x * x * x), -65.0);
                    }
                    return 0.0;
                }
            case FilterType.HighPass:
                {
                    double fCut = Math.Max(stageCenterMhz - halfPass, 1e-4);
                    double ratio = fCut / Math.Max(freqMhz, 1e-4);
                    if (ratio > 1.0)
                    {
                        double x = (ratio - 1.0) * 3.0;
                        return Math.Max(-10.0 * Math.Log10(1.0 + x * x * x * x), -65.0);
                    }
                    return 0.0;
                }
            case FilterType.BandStop:
                {
                    double notchHalf = Math.Max(halfPass * 0.25, 1e-4);
                    double rel = Math.Abs(freqMhz - stageCenterMhz) / notchHalf;
                    if (rel < 1.5)
                    {
                        double depth = 40.0 / (1.0 + rel * rel * rel * rel);
                        return -depth;
                    }
                    return 0.0;
                }
            default:
                {
                    double rel = Math.Abs(freqMhz - stageCenterMhz) / Math.Max(halfPass, 1e-4);
                    if (rel > 0.85)
                    {
                        double x = (rel - 0.85) * 2.4;
                        return Math.Max(-10.0 * Math.Log10(1.0 + x * x * x * x), -65.0);
                    }
                    return 0.0;
                }
        }
    }
}
