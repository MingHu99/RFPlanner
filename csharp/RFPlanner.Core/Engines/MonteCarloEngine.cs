using System.Diagnostics;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;

namespace RFPlanner.Core.Engines;

public enum McDistribution
{
    Gaussian,
    Uniform
}

public sealed class MonteCarloConfig
{
    public int Iterations { get; set; } = 3000;
    public McDistribution Distribution { get; set; } = McDistribution.Gaussian;
    public ulong Seed { get; set; } = 20261211;
    public double? TargetMinGainDb { get; set; } = 15.0;
    public double? TargetMaxNfDb { get; set; } = 6.5;
    public double? TargetMinIip3Dbm { get; set; } = -10.0;
    public double? TargetMinOip3Dbm { get; set; }
    public double? TargetMinPoutDbm { get; set; }
    public double? TargetMinOp1dbDbm { get; set; }

    public MonteCarloConfig Clone() => new()
    {
        Iterations = Iterations,
        Distribution = Distribution,
        Seed = Seed,
        TargetMinGainDb = TargetMinGainDb,
        TargetMaxNfDb = TargetMaxNfDb,
        TargetMinIip3Dbm = TargetMinIip3Dbm,
        TargetMinOip3Dbm = TargetMinOip3Dbm,
        TargetMinPoutDbm = TargetMinPoutDbm,
        TargetMinOp1dbDbm = TargetMinOp1dbDbm
    };
}

public sealed class MetricStats
{
    public double Nominal { get; init; }
    public double Mean { get; init; }
    public double StdDev { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public double P5 { get; init; }
    public double P50 { get; init; }
    public double P95 { get; init; }
    public double WorstCaseLow { get; init; }
    public double WorstCaseHigh { get; init; }
    /// <summary>Process capability index Cpk relative to configured spec limit(s), or null if unconstrained / zero variance.</summary>
    public double? Cpk { get; init; }
    public List<(double BinCenter, int Count)> HistBins { get; init; } = new();
    public List<(double Value, double Pct)> CdfPoints { get; init; } = new();
}

public sealed class StageSensitivity
{
    public int StageIndex { get; init; }
    public string StageName { get; init; } = "";
    public string PartNumber { get; init; } = "";
    public double GainSpanDb { get; init; }
    public double NfSpanDb { get; init; }
    public double Iip3SpanDb { get; init; }
    public double Oip3SpanDb { get; init; }
    public double GainSharePct { get; init; }
    public double NfSharePct { get; init; }
    public double Iip3SharePct { get; init; }
    public double Oip3SharePct { get; init; }
}

public sealed class MonteCarloResult
{
    public int Iterations { get; init; }
    public double ElapsedMs { get; init; }
    public double YieldPct { get; init; }
    public double GainYieldPct { get; init; } = 100.0;
    public double NfYieldPct { get; init; } = 100.0;
    public double Iip3YieldPct { get; init; } = 100.0;
    public double Oip3YieldPct { get; init; } = 100.0;
    public double PoutYieldPct { get; init; } = 100.0;
    public double Op1dbYieldPct { get; init; } = 100.0;
    public int PassCount { get; init; }
    public MetricStats Gain { get; init; } = new();
    public MetricStats Nf { get; init; } = new();
    public MetricStats Iip3 { get; init; } = new();
    public MetricStats Oip3 { get; init; } = new();
    public MetricStats Pout { get; init; } = new();
    public bool Iip3Available { get; init; } = true;
    public bool HasIncompleteOip3 { get; init; }
    public bool HasIncompleteOp1db { get; init; }
    public bool IsConfirmedLinearPassive { get; init; }
    public bool IsEmptyChain { get; init; }
    public double? TargetMinGainDb { get; init; }
    public double? TargetMaxNfDb { get; init; }
    public double? TargetMinIip3Dbm { get; init; }
    public double? TargetMinOip3Dbm { get; init; }
    public double? TargetMinPoutDbm { get; init; }
    public double? TargetMinOp1dbDbm { get; init; }
    public List<StageSensitivity> Sensitivities { get; init; } = new();
}

public static class MonteCarloEngine
{
    private struct FastRng
    {
        private ulong _state;

        public FastRng(ulong seed)
        {
            ulong z = seed + 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            _state = z ^ (z >> 31);
            if (_state == 0) _state = 0x9E3779B97F4A7C15UL;
        }

        private ulong NextU64()
        {
            ulong x = _state;
            x ^= x >> 12;
            x ^= x << 25;
            x ^= x >> 27;
            _state = x;
            return x * 0x2545F4914F6CDD1DUL;
        }

        private double NextF64() => (NextU64() >> 11) * (1.0 / (1UL << 53));

        public double SampleTol(double tol, McDistribution dist)
        {
            if (!double.IsFinite(tol) || tol <= 0.0) return 0.0;
            if (dist == McDistribution.Uniform)
                return (NextF64() * 2.0 - 1.0) * tol;

            // Strict truncated Gaussian on [-3σ, +3σ] via exact rejection sampling (acceptance 99.73%, zero boundary spike)
            for (int attempt = 0; attempt < 16; attempt++)
            {
                double u1 = Math.Max(NextF64(), 1e-12);
                double u2 = NextF64();
                double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
                if (Math.Abs(z) <= 3.0)
                    return z * (tol / 3.0);
            }
            return 0.0;
        }
    }

    private static MetricStats SummarizeSamples(double nominal, double[] vals, double wcLow, double wcHigh, double? lsl = null, double? usl = null)
    {
        if (vals.Length == 0)
        {
            return new MetricStats
            {
                Nominal = nominal, Mean = nominal, Min = nominal, Max = nominal,
                P5 = nominal, P50 = nominal, P95 = nominal, WorstCaseLow = wcLow, WorstCaseHigh = wcHigh
            };
        }

        Array.Sort(vals);
        double n = vals.Length;
        double min = vals[0];
        double max = vals[^1];
        double zeroSpanTol = Math.Max(1e-12, Math.Max(Math.Abs(min), Math.Abs(max)) * 1e-12);
        double mean, stdDev;
        double? cpk = null;
        if (max - min <= zeroSpanTol)
        {
            mean = min;
            stdDev = 0.0;
        }
        else
        {
            // Shifted summation prevents catastrophic rounding drift on narrow-spread or constant populations
            double sumDelta = 0.0;
            for (int i = 0; i < vals.Length; i++) sumDelta += vals[i] - min;
            mean = min + sumDelta / n;

            double varSum = 0.0;
            for (int i = 0; i < vals.Length; i++)
            {
                double d = vals[i] - mean;
                varSum += d * d;
            }
            stdDev = Math.Sqrt(varSum / n);
            double cpkStdFloor = Math.Max(1e-12, Math.Abs(mean) * 1e-11);
            if (stdDev > cpkStdFloor)
            {
                double? cpu = usl.HasValue && double.IsFinite(usl.Value) ? (usl.Value - mean) / (3.0 * stdDev) : null;
                double? cpl = lsl.HasValue && double.IsFinite(lsl.Value) ? (mean - lsl.Value) / (3.0 * stdDev) : null;
                if (cpu.HasValue && !double.IsFinite(cpu.Value)) cpu = null;
                if (cpl.HasValue && !double.IsFinite(cpl.Value)) cpl = null;
                cpk = (cpu, cpl) switch
                {
                    (double u, double l) => Math.Min(u, l),
                    (double u, null) => u,
                    (null, double l) => l,
                    _ => null
                };
            }
        }
        double p5 = vals[Math.Clamp((int)(vals.Length * 0.05), 0, vals.Length - 1)];
        double p50 = vals[Math.Clamp((int)(vals.Length * 0.50), 0, vals.Length - 1)];
        double p95 = vals[Math.Clamp((int)(vals.Length * 0.95), 0, vals.Length - 1)];

        const int bins = 18;
        double span = Math.Max(max - min, 1e-6);
        double binW = span / bins;
        var counts = new int[bins];
        for (int i = 0; i < vals.Length; i++)
        {
            int b = Math.Clamp((int)Math.Floor((vals[i] - min) / binW), 0, bins - 1);
            counts[b]++;
        }

        var histBins = new List<(double, int)>(bins);
        for (int i = 0; i < bins; i++)
            histBins.Add((min + (i + 0.5) * binW, counts[i]));

        const int cdfSteps = 50;
        var cdfPts = new List<(double, double)>(cdfSteps + 1);
        if (max - min <= 1e-12)
        {
            cdfPts.Add((min, 0.0));
            cdfPts.Add((max, 100.0));
        }
        else
        {
            // Sample on a uniformly spaced value grid [min, max] and compute empirical CDF via binary search
            // so uniform-X line plots render a true distribution S-curve rather than a 45° diagonal line.
            double xSpan = max - min;
            for (int i = 0; i <= cdfSteps; i++)
            {
                double x = min + xSpan * (i / (double)cdfSteps);
                double pct;
                if (i == cdfSteps)
                {
                    pct = 100.0;
                }
                else
                {
                    int lo = 0, hi = vals.Length;
                    while (lo < hi)
                    {
                        int mid = (lo + hi) >> 1;
                        if (vals[mid] <= x + 1e-12) lo = mid + 1;
                        else hi = mid;
                    }
                    // For continuous tails (<= 1% at exact min), anchor the plotted CDF curve at 0%;
                    // when a physical clamp creates a real point-mass at min (> 1%), expose its true empirical probability.
                    pct = (i == 0 && lo <= Math.Max(1, vals.Length / 100)) ? 0.0 : (lo / n) * 100.0;
                }
                cdfPts.Add((x, pct));
            }
        }

        return new MetricStats
        {
            Nominal = nominal,
            Mean = mean,
            StdDev = stdDev,
            Min = min,
            Max = max,
            P5 = p5,
            P50 = p50,
            P95 = p95,
            WorstCaseLow = wcLow,
            WorstCaseHigh = wcHigh,
            Cpk = cpk,
            HistBins = histBins,
            CdfPoints = cdfPts
        };
    }

    public static MonteCarloResult Run(
        ChainProject project,
        MonteCarloConfig cfg,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null)
    {
        var sw = Stopwatch.StartNew();
        int iters = Math.Clamp(cfg.Iterations, 100, 20_000);
        var nomEval = CascadeEngine.EvaluateChain(project, s2pMap);
        double nomG = nomEval.Summary.TotalGainDb;
        double nomNf = nomEval.Summary.TotalNfDb;
        double nomPout = nomEval.Summary.OutputPowerDbm;
        bool iip3Available = nomEval.Summary.TotalIip3Dbm.HasValue;
        bool isConfirmedLinearPassive = CascadeEngine.IsConfirmedLinearPassiveChain(nomEval);
        bool hasIncompleteOip3 = nomEval.Summary.HasIncompleteOip3Data || (nomEval.Stages.Any(s => !s.Bypassed) && !isConfirmedLinearPassive);
        double nomIip3 = nomEval.Summary.TotalIip3Dbm ?? 0.0;
        double nomOip3 = nomEval.Summary.TotalOip3Dbm ?? 0.0;

        int stageCount = project.Stages.Count;
        var bypassedFlags = new bool[stageCount];
        var baseGainDeltas = new double[stageCount];
        var baseNfDeltas = new double[stageCount];
        var baseOip3 = new double?[stageCount];

        OperatingState? srcActive = project.States.Count > 0
            ? project.States[Math.Clamp(project.ActiveState, 0, project.States.Count - 1)]
            : null;
        for (int i = 0; i < stageCount; i++)
        {
            var s = project.Stages[i];
            bypassedFlags[i] = i < nomEval.Stages.Count && nomEval.Stages[i].Bypassed;
            baseGainDeltas[i] = srcActive != null && srcActive.StageGainDeltas.TryGetValue(s.Id, out double gd) ? gd : 0.0;
            baseNfDeltas[i] = srcActive != null && srcActive.StageNfDeltas.TryGetValue(s.Id, out double nd) ? nd : 0.0;
            double? effectiveBaseOip3 = s.Oip3Dbm;
            if (i < nomEval.Stages.Count && s.Kind != StageKind.SwitchFilterBank
                && s.TrySampleFreqParamTable(nomEval.Stages[i].FreqInMhz, out _, out _, out double? ftO3, out _)
                && ftO3.HasValue)
            {
                effectiveBaseOip3 = ftO3;
            }
            baseOip3[i] = effectiveBaseOip3;
        }

        // Reuse a single lightweight workspace for all 6 worst-case corners + Tornado perturbations (zero full project.Clone() bloat)
        var work = CreateLightweightProject(project, baseOip3);
        var workState = work.States[0];

        void ResetWorkToNominal()
        {
            for (int i = 0; i < stageCount; i++)
            {
                var st = work.Stages[i];
                SetDeltaFromBase(workState.StageGainDeltas, st.Id, baseGainDeltas[i], 0.0);
                SetDeltaFromBase(workState.StageNfDeltas, st.Id, baseNfDeltas[i], 0.0);
                st.Oip3Dbm = baseOip3[i];
            }
        }

        ChainSummary EvalCornerSummary(double gainSign, double nfSign, double oip3Sign)
        {
            ResetWorkToNominal();
            for (int i = 0; i < stageCount; i++)
            {
                var st = work.Stages[i];
                if (bypassedFlags[i]) continue;
                double gTol = double.IsFinite(st.GainTolDb) ? Math.Max(st.GainTolDb, 0.0) : 0.0;
                double nfTol = double.IsFinite(st.NfTolDb) ? Math.Max(st.NfTolDb, 0.0) : 0.0;
                double oip3Tol = double.IsFinite(st.Oip3TolDb) ? Math.Max(st.Oip3TolDb, 0.0) : 0.0;
                if (gainSign != 0.0) SetDeltaFromBase(workState.StageGainDeltas, st.Id, baseGainDeltas[i], gainSign * gTol);
                if (nfSign != 0.0 && !st.Kind.IsPassive()) SetDeltaFromBase(workState.StageNfDeltas, st.Id, baseNfDeltas[i], nfSign * nfTol);
                if (oip3Sign != 0.0 && baseOip3[i].HasValue) st.Oip3Dbm = baseOip3[i]!.Value + oip3Sign * oip3Tol;
            }
            return CascadeEngine.EvaluateState(work, 0, compressionOverride: null, s2pMap: s2pMap, preResolvedConfig: work.Config).Summary;
        }

        var sumGLow = EvalCornerSummary(gainSign: -1.0, nfSign: 0.0, oip3Sign: 0.0);
        var sumGHigh = EvalCornerSummary(gainSign: +1.0, nfSign: 0.0, oip3Sign: 0.0);
        double wcGLow = sumGLow.TotalGainDb;
        double wcGHigh = sumGHigh.TotalGainDb;
        double wcNfLow = EvalCornerSummary(gainSign: +1.0, nfSign: -1.0, oip3Sign: 0.0).TotalNfDb;
        double wcNfHigh = EvalCornerSummary(gainSign: -1.0, nfSign: +1.0, oip3Sign: 0.0).TotalNfDb;
        var sumGPlusO3Minus = EvalCornerSummary(gainSign: +1.0, nfSign: 0.0, oip3Sign: -1.0);
        var sumGMinusO3Plus = EvalCornerSummary(gainSign: -1.0, nfSign: 0.0, oip3Sign: +1.0);
        var sumGMinusO3Minus = EvalCornerSummary(gainSign: -1.0, nfSign: 0.0, oip3Sign: -1.0);
        var sumGPlusO3Plus = EvalCornerSummary(gainSign: +1.0, nfSign: 0.0, oip3Sign: +1.0);
        double wcIip3Low = sumGPlusO3Minus.TotalIip3Dbm ?? nomIip3;
        double wcIip3High = sumGMinusO3Plus.TotalIip3Dbm ?? nomIip3;
        double wcOip3Low = Math.Min(sumGMinusO3Minus.TotalOip3Dbm ?? nomOip3, sumGPlusO3Minus.TotalOip3Dbm ?? nomOip3);
        double wcOip3High = Math.Max(sumGPlusO3Plus.TotalOip3Dbm ?? nomOip3, sumGMinusO3Plus.TotalOip3Dbm ?? nomOip3);
        double wcPoutLow = Math.Min(sumGLow.OutputPowerDbm, sumGHigh.OutputPowerDbm);
        double wcPoutHigh = Math.Max(sumGLow.OutputPowerDbm, sumGHigh.OutputPowerDbm);

        // One-at-a-time orthogonal Tornado sensitivity (independent Gain / NF / OIP3 perturbations combined via RSS,
        // matching independent Monte Carlo variance decomposition).
        ResetWorkToNominal();
        var rawSens = new List<(int Idx, string Name, string Pn, double GSpan, double NfSpan, double I3Span, double O3Span)>();
        for (int i = 0; i < stageCount; i++)
        {
            var s = work.Stages[i];
            if (bypassedFlags[i]) continue;

            double gTol = double.IsFinite(s.GainTolDb) ? s.GainTolDb : 0.0;
            double nfTol = double.IsFinite(s.NfTolDb) ? s.NfTolDb : 0.0;
            double oip3Tol = double.IsFinite(s.Oip3TolDb) ? s.Oip3TolDb : 0.0;

            double gSpan = 0.0, nfFromG = 0.0, i3FromG = 0.0, o3FromG = 0.0;
            if (gTol > 0.0)
            {
                SetDeltaFromBase(workState.StageGainDeltas, s.Id, baseGainDeltas[i], -gTol);
                var eLoG = CascadeEngine.EvaluateState(work, 0, compressionOverride: null, s2pMap: s2pMap, preResolvedConfig: work.Config).Summary;
                SetDeltaFromBase(workState.StageGainDeltas, s.Id, baseGainDeltas[i], +gTol);
                var eHiG = CascadeEngine.EvaluateState(work, 0, compressionOverride: null, s2pMap: s2pMap, preResolvedConfig: work.Config).Summary;
                SetDeltaFromBase(workState.StageGainDeltas, s.Id, baseGainDeltas[i], 0.0);
                gSpan = Math.Abs(eHiG.TotalGainDb - eLoG.TotalGainDb);
                nfFromG = Math.Abs(eLoG.TotalNfDb - eHiG.TotalNfDb);
                i3FromG = Math.Abs((eHiG.TotalIip3Dbm ?? nomIip3) - (eLoG.TotalIip3Dbm ?? nomIip3));
                o3FromG = Math.Abs((eHiG.TotalOip3Dbm ?? nomOip3) - (eLoG.TotalOip3Dbm ?? nomOip3));
            }

            double nfFromNf = 0.0;
            if (!s.Kind.IsPassive() && nfTol > 0.0)
            {
                SetDeltaFromBase(workState.StageNfDeltas, s.Id, baseNfDeltas[i], -nfTol);
                double nfLo = CascadeEngine.EvaluateState(work, 0, compressionOverride: null, s2pMap: s2pMap, preResolvedConfig: work.Config).Summary.TotalNfDb;
                SetDeltaFromBase(workState.StageNfDeltas, s.Id, baseNfDeltas[i], +nfTol);
                double nfHi = CascadeEngine.EvaluateState(work, 0, compressionOverride: null, s2pMap: s2pMap, preResolvedConfig: work.Config).Summary.TotalNfDb;
                SetDeltaFromBase(workState.StageNfDeltas, s.Id, baseNfDeltas[i], 0.0);
                nfFromNf = Math.Abs(nfHi - nfLo);
            }

            double i3FromOip3 = 0.0, o3FromOip3 = 0.0;
            if (baseOip3[i].HasValue && oip3Tol > 0.0)
            {
                s.Oip3Dbm = baseOip3[i]!.Value - oip3Tol;
                var eLoO = CascadeEngine.EvaluateState(work, 0, compressionOverride: null, s2pMap: s2pMap, preResolvedConfig: work.Config).Summary;
                s.Oip3Dbm = baseOip3[i]!.Value + oip3Tol;
                var eHiO = CascadeEngine.EvaluateState(work, 0, compressionOverride: null, s2pMap: s2pMap, preResolvedConfig: work.Config).Summary;
                s.Oip3Dbm = baseOip3[i];
                i3FromOip3 = Math.Abs((eHiO.TotalIip3Dbm ?? nomIip3) - (eLoO.TotalIip3Dbm ?? nomIip3));
                o3FromOip3 = Math.Abs((eHiO.TotalOip3Dbm ?? nomOip3) - (eLoO.TotalOip3Dbm ?? nomOip3));
            }

            double nfSpan = Math.Sqrt(nfFromG * nfFromG + nfFromNf * nfFromNf);
            double i3Span = Math.Sqrt(i3FromG * i3FromG + i3FromOip3 * i3FromOip3);
            double o3Span = Math.Sqrt(o3FromG * o3FromG + o3FromOip3 * o3FromOip3);
            rawSens.Add((i + 1, s.Name, s.PartNumber, gSpan, nfSpan, i3Span, o3Span));
        }

        double gSqSum = Math.Max(rawSens.Sum(x => x.GSpan * x.GSpan), 1e-12);
        double nfSqSum = Math.Max(rawSens.Sum(x => x.NfSpan * x.NfSpan), 1e-12);
        double i3SqSum = Math.Max(rawSens.Sum(x => x.I3Span * x.I3Span), 1e-12);
        double o3SqSum = Math.Max(rawSens.Sum(x => x.O3Span * x.O3Span), 1e-12);

        var sensitivities = rawSens.Select(x => new StageSensitivity
        {
            StageIndex = x.Idx,
            StageName = x.Name,
            PartNumber = x.Pn,
            GainSpanDb = x.GSpan,
            NfSpanDb = x.NfSpan,
            Iip3SpanDb = x.I3Span,
            Oip3SpanDb = x.O3Span,
            GainSharePct = (x.GSpan * x.GSpan / gSqSum) * 100.0,
            NfSharePct = (x.NfSpan * x.NfSpan / nfSqSum) * 100.0,
            Iip3SharePct = (x.I3Span * x.I3Span / i3SqSum) * 100.0,
            Oip3SharePct = (x.O3Span * x.O3Span / o3SqSum) * 100.0
        }).ToList();

        var gains = new double[iters];
        var nfs = new double[iters];
        var iip3s = new double[iters];
        var oip3s = new double[iters];
        var pouts = new double[iters];
        var passes = new bool[iters];
        var passGains = new bool[iters];
        var passNfs = new bool[iters];
        var passIip3s = new bool[iters];
        var passOip3s = new bool[iters];
        var passPouts = new bool[iters];
        var passOp1s = new bool[iters];

        var dist = cfg.Distribution;
        ulong seed = cfg.Seed;
        bool isTx = project.Config.Direction == ChainDirection.Transmit;
        bool hasIncompleteOp1db = nomEval.Summary.HasIncompleteOp1dbData;
        double? tMinG = cfg.TargetMinGainDb is double tg && double.IsFinite(tg) ? tg : null;
        double? tMaxNf = cfg.TargetMaxNfDb is double tn && double.IsFinite(tn) ? tn : null;
        double? tMinI3 = !isTx && cfg.TargetMinIip3Dbm is double ti && double.IsFinite(ti) ? ti : null;
        double? tMinO3 = isTx && cfg.TargetMinOip3Dbm is double to3 && double.IsFinite(to3) ? to3 : null;
        double? tMinPout = isTx && cfg.TargetMinPoutDbm is double tp && double.IsFinite(tp) ? tp : null;
        double? tMinOp1 = cfg.TargetMinOp1dbDbm is double top1 && double.IsFinite(top1) ? top1 : null;

        // Thread-local lightweight ChainProject eliminates 20,000 full project.Clone() allocations (M-3)
        Parallel.For(
            0,
            iters,
            () => CreateLightweightProject(project, baseOip3),
            (trial, _, p) =>
            {
                var rng = new FastRng(seed ^ ((ulong)trial * 0x517CC1B727220A95UL));
                var stActive = p.States[0];
                for (int idx = 0; idx < stageCount; idx++)
                {
                    var st = p.Stages[idx];
                    if (bypassedFlags[idx]) continue;
                    double dg = rng.SampleTol(st.GainTolDb, dist);
                    SetDeltaFromBase(stActive.StageGainDeltas, st.Id, baseGainDeltas[idx], dg);
                    if (!st.Kind.IsPassive())
                        SetDeltaFromBase(stActive.StageNfDeltas, st.Id, baseNfDeltas[idx], rng.SampleTol(st.NfTolDb, dist));
                    if (baseOip3[idx].HasValue)
                        st.Oip3Dbm = baseOip3[idx]!.Value + rng.SampleTol(st.Oip3TolDb, dist);
                }
                var r = CascadeEngine.EvaluateState(p, 0, compressionOverride: null, s2pMap: s2pMap, preResolvedConfig: p.Config);
                double g = r.Summary.TotalGainDb;
                double nf = r.Summary.TotalNfDb;
                double pout = r.Summary.OutputPowerDbm;
                double? i3Opt = r.Summary.TotalIip3Dbm;
                double? o3Opt = r.Summary.TotalOip3Dbm;
                double i3 = i3Opt ?? 0.0;
                double o3 = o3Opt ?? 0.0;
                bool okG = !tMinG.HasValue || g >= tMinG.Value - 1e-9;
                bool okNf = !tMaxNf.HasValue || nf <= tMaxNf.Value + 1e-9;
                bool okI3 = !tMinI3.HasValue || (!hasIncompleteOip3 && (i3Opt.HasValue
                    ? i3Opt.Value >= tMinI3.Value - 1e-9
                    : isConfirmedLinearPassive));
                bool okO3 = !tMinO3.HasValue || (!hasIncompleteOip3 && (o3Opt.HasValue
                    ? o3Opt.Value >= tMinO3.Value - 1e-9
                    : isConfirmedLinearPassive));
                double? op1Opt = r.Summary.TotalOp1dbDbm;
                bool okPout = !tMinPout.HasValue || pout >= tMinPout.Value - 1e-9;
                bool okOp1 = !tMinOp1.HasValue || (!hasIncompleteOp1db && (op1Opt.HasValue
                    ? op1Opt.Value >= tMinOp1.Value - 1e-9
                    : isConfirmedLinearPassive));

                gains[trial] = g;
                nfs[trial] = nf;
                iip3s[trial] = i3;
                oip3s[trial] = o3;
                pouts[trial] = pout;
                passGains[trial] = okG;
                passNfs[trial] = okNf;
                passIip3s[trial] = okI3;
                passOip3s[trial] = okO3;
                passPouts[trial] = okPout;
                passOp1s[trial] = okOp1;
                passes[trial] = okG && okNf && okI3 && okO3 && okPout && okOp1;
                return p;
            },
            _ => { });

        int passCount = 0, passGCount = 0, passNfCount = 0, passI3Count = 0, passO3Count = 0, passPoutCount = 0, passOp1Count = 0;
        for (int i = 0; i < iters; i++)
        {
            if (passes[i]) passCount++;
            if (passGains[i]) passGCount++;
            if (passNfs[i]) passNfCount++;
            if (passIip3s[i]) passI3Count++;
            if (passOip3s[i]) passO3Count++;
            if (passPouts[i]) passPoutCount++;
            if (passOp1s[i]) passOp1Count++;
        }

        sw.Stop();
        return new MonteCarloResult
        {
            Iterations = iters,
            ElapsedMs = sw.Elapsed.TotalMilliseconds,
            YieldPct = (passCount / (double)iters) * 100.0,
            GainYieldPct = (passGCount / (double)iters) * 100.0,
            NfYieldPct = (passNfCount / (double)iters) * 100.0,
            Iip3YieldPct = (passI3Count / (double)iters) * 100.0,
            Oip3YieldPct = (passO3Count / (double)iters) * 100.0,
            PoutYieldPct = (passPoutCount / (double)iters) * 100.0,
            Op1dbYieldPct = (passOp1Count / (double)iters) * 100.0,
            PassCount = passCount,
            Gain = SummarizeSamples(nomG, gains, wcGLow, wcGHigh, lsl: tMinG, usl: null),
            Nf = SummarizeSamples(nomNf, nfs, wcNfLow, wcNfHigh, lsl: null, usl: tMaxNf),
            Iip3 = iip3Available
                ? SummarizeSamples(nomIip3, iip3s, wcIip3Low, wcIip3High, lsl: hasIncompleteOip3 ? null : tMinI3, usl: null)
                : new MetricStats(),
            Oip3 = iip3Available
                ? SummarizeSamples(nomOip3, oip3s, wcOip3Low, wcOip3High, lsl: hasIncompleteOip3 ? null : tMinO3, usl: null)
                : new MetricStats(),
            Pout = SummarizeSamples(nomPout, pouts, wcPoutLow, wcPoutHigh, lsl: tMinPout, usl: null),
            Iip3Available = iip3Available,
            HasIncompleteOip3 = hasIncompleteOip3,
            HasIncompleteOp1db = hasIncompleteOp1db,
            IsConfirmedLinearPassive = isConfirmedLinearPassive,
            IsEmptyChain = project.Stages.Count == 0,
            TargetMinGainDb = tMinG,
            TargetMaxNfDb = tMaxNf,
            TargetMinIip3Dbm = tMinI3,
            TargetMinOip3Dbm = tMinO3,
            TargetMinPoutDbm = tMinPout,
            TargetMinOp1dbDbm = tMinOp1,
            Sensitivities = sensitivities
        };
    }

    private static ChainProject CreateLightweightProject(ChainProject src, double?[]? bakedBaseOip3 = null)
    {
        int? activeIdx = src.States.Count > 0
            ? Math.Clamp(src.ActiveState, 0, src.States.Count - 1)
            : null;
        var resolvedCfg = src.EffectiveConfig(activeIdx);
        OperatingState activeCopy = activeIdx.HasValue
            ? src.States[activeIdx.Value].Clone()
            : new OperatingState { Id = "st-mc", Name = AppLanguage.Pick("默认状态", "Default") };

        var lightStages = new List<Stage>(src.Stages.Count);
        for (int i = 0; i < src.Stages.Count; i++)
        {
            var s = src.Stages[i];
            // Pre-seed delta dictionaries so the hot parallel loop only overwrites slots without resizing or removing.
            if (!activeCopy.StageGainDeltas.ContainsKey(s.Id)) activeCopy.StageGainDeltas[s.Id] = 0.0;
            if (!s.Kind.IsPassive() && !activeCopy.StageNfDeltas.ContainsKey(s.Id)) activeCopy.StageNfDeltas[s.Id] = 0.0;
            List<StageFreqParamPoint>? lightFreqTable = null;
            if (s.FreqParamTable != null && s.FreqParamTable.Count > 0)
            {
                lightFreqTable = s.FreqParamTable.Where(p => p != null).Select(p =>
                {
                    var cp = p.Clone();
                    // OIP3 is baked into baseOip3 so MC OIP3 tolerance perturbations are never masked by FreqParamTable.
                    if (bakedBaseOip3 != null) cp.Oip3Dbm = null;
                    return cp;
                }).ToList();
            }
            lightStages.Add(new Stage
            {
                Id = s.Id,
                Group = s.Group,
                Name = s.Name,
                PartNumber = s.PartNumber,
                Vendor = s.Vendor,
                Kind = s.Kind,
                GainDb = s.GainDb,
                NfDb = s.NfDb,
                Oip3Dbm = bakedBaseOip3 != null && i < bakedBaseOip3.Length ? bakedBaseOip3[i] : s.Oip3Dbm,
                Oip2Dbm = s.Oip2Dbm,
                Op1dbDbm = s.Op1dbDbm,
                VswrIn = s.VswrIn,
                VswrOut = s.VswrOut,
                MaxPinDbm = s.MaxPinDbm,
                GainTolDb = s.GainTolDb,
                NfTolDb = s.NfTolDb,
                Oip3TolDb = s.Oip3TolDb,
                Bypassed = s.Bypassed,
                DcVoltageV = s.DcVoltageV,
                DcCurrentMa = s.DcCurrentMa,
                UnitCost = s.UnitCost,
                FilterType = s.FilterType,
                FilterPassbandStartMhz = s.FilterPassbandStartMhz,
                FilterPassbandStopMhz = s.FilterPassbandStopMhz,
                FilterRejectionDb = s.FilterRejectionDb,
                FilterPassbandRippleDb = s.FilterPassbandRippleDb,
                FilterBandEdgeLossDb = s.FilterBandEdgeLossDb,
                FilterOrder = s.FilterOrder,
                FilterBsfPassLowMhz = s.FilterBsfPassLowMhz,
                FilterBsfPassHighMhz = s.FilterBsfPassHighMhz,
                FilterStopbandBands = s.FilterStopbandBands,
                FilterApplyOutOfBandRejection = s.FilterApplyOutOfBandRejection,
                EqualizerSlopeDb = s.EqualizerSlopeDb,
                AttenStepDb = s.AttenStepDb,
                // MC only reads Gain/NF/IIP3/OIP3/Pout/OP1dB; omitting VvaCurve avoids 20,000 redundant voltage inversions.
                VvaCurve = null,
                DataProvenance = s.DataProvenance,
                TempDrift = s.TempDrift?.Clone(),
                FreqParamTable = lightFreqTable,
                AttenuatorType = s.AttenuatorType,
                SwitchType = s.SwitchType,
                SplitterType = s.SplitterType,
                CouplerCouplingDb = s.CouplerCouplingDb,
                CouplerIsCoupledPort = s.CouplerIsCoupledPort,
                FilterBank = s.FilterBank,
                Mixer = s.Mixer == null ? null : new MixerSpec
                {
                    Mode = s.Mixer.Mode,
                    LoFreqMhz = s.Mixer.LoFreqMhz,
                    LoDriveDbm = s.Mixer.LoDriveDbm,
                    NfMode = s.Mixer.NfMode,
                    AutoTrackLo = s.Mixer.AutoTrackLo,
                    TargetIfMhz = s.Mixer.TargetIfMhz
                }
            });
        }

        return new ChainProject
        {
            Config = resolvedCfg,
            Stages = lightStages,
            States = new List<OperatingState> { activeCopy },
            ActiveState = 0
        };
    }

    private static void SetDeltaFromBase(Dictionary<string, double> dict, string stageId, double baseDelta, double offset)
    {
        double v = baseDelta + offset;
        dict[stageId] = Math.Abs(v) < 1e-12 ? 0.0 : v;
    }
}
