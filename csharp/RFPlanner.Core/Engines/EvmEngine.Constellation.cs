using System.Numerics;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

/// <summary>Single synthesized constellation sample paired with its normalized ideal QAM reference.</summary>
public readonly record struct ConstellationPoint(
    double IdealI,
    double IdealQ,
    double RxI,
    double RxQ,
    bool SymbolError);

/// <summary>
/// Quasi-static symbol-level I/Q constellation synthesis result aligned with <see cref="LinkEvmResult"/>.
/// </summary>
public sealed class ConstellationResult
{
    public int Order { get; init; }
    public int GridSide { get; init; }
    public string OrderLabel { get; init; } = "";
    public bool IsSingleCarrier { get; init; }
    public double SymbolStep { get; init; }
    public double IdealExtent { get; init; }
    public double PlotExtent { get; init; }

    public double AnalyticalEvmPct { get; init; }
    public double AnalyticalEvmDb { get; init; }
    public double RawSampledEvmPct { get; init; }
    public double SampledEvmPct { get; init; }
    public double SampledEvmDb { get; init; }
    public double CalibrationFactor { get; init; } = 1.0;
    public double MerDb { get; init; }
    public int ErrorCount { get; init; }
    public double EstimatedSer { get; init; }
    public int RawErrorCount { get; init; }
    public double RawEstimatedSer { get; init; }
    public double AnalyticalSer { get; init; }
    public bool IsAwgnDominated { get; init; }

    public string DominantDistortionKey { get; init; } = "";
    public string DominantDistortionLabel { get; init; } = "";
    public string ModelTag { get; init; } = "";

    public IReadOnlyList<(double I, double Q)> IdealSymbols { get; init; } = Array.Empty<(double, double)>();
    public IReadOnlyList<ConstellationPoint> Samples { get; init; } = Array.Empty<ConstellationPoint>();
}

public static partial class EvmEngine
{
    private const ulong DefaultConstellationSeed = 0x5246_504C_414E_4552UL; // "RFPLANER"

    /// <summary>Resolves square-QAM order M and single-carrier vs OFDM envelope model from <see cref="ModulationEvmConfig"/>.</summary>
    public static (int Order, bool IsSingleCarrier) ResolveConstellationScheme(ModulationEvmConfig cfg)
    {
        if (cfg.Preset != ModulationPreset.Custom)
        {
            return cfg.Preset switch
            {
                ModulationPreset.QpskSc => (4, true),
                ModulationPreset.Qam16Sc => (16, true),
                ModulationPreset.Qam64Ofdm => (64, false),
                ModulationPreset.Qam256Ofdm => (256, false),
                ModulationPreset.Qam1024Ofdm => (1024, false),
                ModulationPreset.Qam4096Ofdm => (4096, false),
                _ => (256, false)
            };
        }
        // A-P1-06: Preserve decoupled modulation order & SC/OFDM waveform when user edits target EVM / PAPR
        int order = cfg.ExplicitModulationOrder is int ord && ord is (4 or 16 or 64 or 256 or 1024 or 4096)
            ? ord
            : InferOrderFromTargetEvm(cfg.TargetEvmPct);
        bool isSc = cfg.ExplicitSingleCarrier ?? (cfg.PaprDb <= 7.5);
        return (order, isSc);
    }

    private static int InferOrderFromTargetEvm(double targetEvmPct) =>
        targetEvmPct <= 1.35 ? 4096
        : targetEvmPct <= 2.20 ? 1024
        : targetEvmPct <= 5.00 ? 256
        : targetEvmPct <= 10.00 ? 64
        : targetEvmPct <= 15.00 ? 16
        : 4;

    public static string FormatOrderLabel(int order) => order == 4 ? "QPSK" : $"{order}-QAM";

    /// <summary>
    /// Exact analytical square M-QAM symbol error rate under isotropic Gaussian error with RMS EVM ratio (linear).
    /// </summary>
    public static double ComputeAnalyticalQamSer(int order, double evmRms)
    {
        if (order < 4 || !double.IsFinite(evmRms) || evmRms <= 1e-9) return 0.0;
        double sqrtM = Math.Sqrt(order);
        // z = (d/2) / sigma_1D = sqrt(3 / ((M - 1) * evm^2)); P_PAM = (1 - 1/sqrt(M)) * erfc(z / sqrt(2))
        double x = Math.Sqrt(1.5 / ((order - 1.0) * evmRms * evmRms));
        double pPam = Math.Clamp((1.0 - 1.0 / sqrtM) * ApproxErfc(x), 0.0, 1.0);
        return Math.Clamp(2.0 * pPam - pPam * pPam, 0.0, 1.0);
    }

    /// <summary>
    /// Formats constellation SER cleanly: uses physical hard-decision SER when errors occur;
    /// when empirical errors are zero, reports analytical AWGN SER directly if AWGN-dominated,
    /// or explicitly tags non-Gaussian impairments (spurs/phase-noise/SC clipping) as AWGN-equivalent.
    /// </summary>
    public static string FormatSerDisplay(ConstellationResult data, bool includeCount = false)
    {
        if (data.ErrorCount > 0)
        {
            string pct = $"{data.EstimatedSer * 100.0:0.##}%";
            return includeCount ? $"SER {pct} ({data.ErrorCount}/{data.Samples.Count})" : $"SER {pct}";
        }
        string awgnVal = data.AnalyticalSer < 1e-12
            ? "< 1e-12"
            : (data.AnalyticalSer < 1e-3
                ? $"~{data.AnalyticalSer.ToString("0.0e0", System.Globalization.CultureInfo.InvariantCulture)}"
                : $"~{data.AnalyticalSer * 100.0:0.##}%");
        if (data.IsAwgnDominated)
            return $"SER {awgnVal}";
        return Pick($"SER 0 (AWGN等效 {awgnVal})", $"SER 0 (AWGN eq. {awgnVal})");
    }

    // Rational Chebyshev approximation to erfc(x) for x >= 0 (max relative error < 1.2e-7, safe down to 1e-300)
    private static double ApproxErfc(double x)
    {
        if (x <= 0.0) return 1.0;
        if (x >= 26.0) return 0.0;
        double t = 1.0 / (1.0 + 0.5 * x);
        double tau = t * Math.Exp(
            -x * x - 1.26551223 + t * (1.00002368 + t * (0.37409196 + t * (0.09678418
            + t * (-0.18628806 + t * (0.27886807 + t * (-1.13520398 + t * (1.48851587
            + t * (-0.82215223 + t * 0.17087277)))))))));
        return Math.Clamp(tau, 0.0, 1.0);
    }

    public static string DominantDistortionLabel(string key, bool isSingleCarrier) => key switch
    {
        "thermal" => Pick("热噪声云团", "Thermal Cloud"),
        "phasenoise" => Pick("相噪切向弧化", "Phase Noise Arc"),
        "nonlinear" => isSingleCarrier
            ? Pick("非线性压角 / AM-PM", "SC Compression / AM-PM")
            : Pick("OFDM 非线性弥散", "OFDM Nonlinear Spread"),
        "spur" => Pick("带内杂散环", "In-Band Spur Ring"),
        "ripple" => Pick("带内幅相纹波", "Passband Ripple"),
        _ => Pick("源本底弥散", "Source Floor")
    };

    /// <summary>
    /// Synthesizes a deterministic, physics-consistent I/Q constellation whose RMS EVM matches
    /// <see cref="LinkEvmResult.TotalEvmPct"/> after demodulator complex gain/phase normalization.
    /// </summary>
    public static ConstellationResult SynthesizeConstellation(
        ChainProject project,
        EvaluationResult eval,
        LinkEvmResult evmResult,
        ulong seed = DefaultConstellationSeed)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(eval);
        ArgumentNullException.ThrowIfNull(evmResult);

        var cfg = evmResult.Config;
        var (order, isSc) = ResolveConstellationScheme(cfg);
        int side = (int)Math.Round(Math.Sqrt(order));
        if (side * side != order || side < 2) { order = 256; side = 16; }

        // Normalize square-QAM lattice so average symbol energy E[|s|^2] == 1.0
        double pamNorm = Math.Sqrt(2.0 * (order - 1) / 3.0);
        double step = 2.0 / pamNorm;
        double halfSpan = (side - 1) * 0.5;
        double idealExtent = halfSpan * step;

        var idealSymbols = new (double I, double Q)[order];
        int idx = 0;
        for (int qi = 0; qi < side; qi++)
        {
            double q = (qi - halfSpan) * step;
            for (int ii = 0; ii < side; ii++)
            {
                double iVal = (ii - halfSpan) * step;
                idealSymbols[idx++] = (iVal, q);
            }
        }

        // Stratified sample budget (1024..4096) keeps high-order QAM dense yet fast in WPF
        int samplesPerSymbol = order switch
        {
            4 => 256,      // 1024 pts
            16 => 96,      // 1536 pts
            64 => 32,      // 2048 pts
            256 => 10,     // 2560 pts
            1024 => 3,     // 3072 pts
            _ => 1         // 4096 pts
        };
        int totalSamples = order * samplesPerSymbol;

        double targetRms = SanitizeRms(evmResult.TotalEvmPct * 0.01);
        double rmsAwgn = Math.Sqrt(
            (evmResult.ThermalEvmPct * 0.01) * (evmResult.ThermalEvmPct * 0.01) +
            (evmResult.SourceEvmPct * 0.01) * (evmResult.SourceEvmPct * 0.01));
        double rmsNl = SanitizeRms(evmResult.NonlinearEvmPct * 0.01);
        double rmsPn = ClampPhaseRms(evmResult.PhaseNoiseEvmPct * 0.01);
        double rmsSpur = SanitizeRms(evmResult.SpurEvmPct * 0.01);
        double rmsRipple = SanitizeRms(evmResult.RippleGdEvmPct * 0.01);

        // Recover RMS phase jitter sigma_phi (rad) from exact Gaussian identity: EVM_pn = sqrt(2*(1 - exp(-sigma^2/2)))
        double pnArg = Math.Max(1.0 - 0.5 * rmsPn * rmsPn, 1e-4);
        double sigmaPhiRad = rmsPn > 1e-7 ? Math.Sqrt(-2.0 * Math.Log(pnArg)) : 0.0;

        // Split passband ripple into amplitude vs phase proportions matching S21 measurements
        double ampRaw = 0.11512925465 * evmResult.InBandAmpRippleRmsDb;
        double phRaw = evmResult.InBandPhaseErrRmsDeg * (Math.PI / 180.0);
        double ripNorm = Math.Sqrt(ampRaw * ampRaw + phRaw * phRaw);
        double ripAmpFrac = ripNorm > 1e-9 ? ampRaw / ripNorm : 0.70710678;
        double ripPhFrac = ripNorm > 1e-9 ? phRaw / ripNorm : 0.70710678;

        // Precompute single-carrier per-symbol deterministic Rapp AM-AM + AM-PM response if applicable
        var scCompressed = isSc && rmsNl > 1e-7
            ? ComputeSingleCarrierSymbolResponse(eval, project.Config.EnableLimiterClamping, cfg.AmPmDegPerDb, idealSymbols)
            : (Symbols: null as Complex[], DetRms: 0.0);
        double scResidualNlRms = isSc
            ? Math.Sqrt(Math.Max(rmsNl * rmsNl - scCompressed.DetRms * scCompressed.DetRms, 0.0))
            : rmsNl;

        var rng = new DeterministicRng(seed ^ ((ulong)order * 0x9E3779B97F4A7C15UL));
        var rawRx = new Complex[totalSamples];
        var idealIdxMap = new int[totalSamples];

        // Edge case: ideal noiseless chain
        if (targetRms <= 1e-7)
        {
            var cleanPts = new ConstellationPoint[totalSamples];
            int k0 = 0;
            for (int sym = 0; sym < order; sym++)
            {
                var (sI, sQ) = idealSymbols[sym];
                for (int rep = 0; rep < samplesPerSymbol; rep++)
                    cleanPts[k0++] = new ConstellationPoint(sI, sQ, sI, sQ, false);
            }
            return BuildResult(order, side, isSc, step, idealExtent, idealExtent * 1.28,
                evmResult, 0.0, 0.0, 1.0, 0, 0, idealSymbols, cleanPts);
        }

        double awgnSigma1D = rmsAwgn * 0.7071067811865475;
        double nlResSigma1D = scResidualNlRms * 0.7071067811865475;
        double ripAmpSigma = rmsRipple * ripAmpFrac;
        double ripPhSigma = rmsRipple * ripPhFrac;

        // A-P0-01: Decouple passband frequency sampling from per-symbol repetition index `rep`
        // via global stratified uniform frequency positions deterministically shuffled with an independent RNG stream,
        // preventing 4096-QAM (samplesPerSymbol == 1) from collapsing to uFreq == 0 (~40x calibration blowup)
        // without perturbing the independent AWGN/phase-noise RNG stream.
        double[]? freqU = null;
        if (rmsRipple > 1e-9)
        {
            var rippleRng = new DeterministicRng(seed ^ ((ulong)order * 0xD1B54A32D192ED03UL) ^ 0xA24BAED4963EE407UL);
            freqU = new double[totalSamples];
            for (int i = 0; i < totalSamples; i++)
                freqU[i] = ((i + 0.5) / totalSamples) * 2.0 - 1.0;
            for (int i = totalSamples - 1; i > 0; i--)
            {
                int j = (int)(rippleRng.NextUniform() * (i + 1));
                if (j > i) j = i;
                (freqU[i], freqU[j]) = (freqU[j], freqU[i]);
            }
        }

        int k = 0;
        for (int sym = 0; sym < order; sym++)
        {
            var (sI, sQ) = idealSymbols[sym];
            Complex sC = new(sI, sQ);
            Complex baseAfterNl = scCompressed.Symbols != null ? scCompressed.Symbols[sym] : sC;

            for (int rep = 0; rep < samplesPerSymbol; rep++)
            {
                idealIdxMap[k] = sym;
                Complex y = baseAfterNl;

                // 1. Nonlinear distortion:
                //    SC uses deterministic Rapp AM-AM corner compression + AM-PM twist on baseAfterNl,
                //    plus residual pulse-shaping/IM3 spread; OFDM uses frequency-domain Bussgang cloud.
                if (nlResSigma1D > 1e-9)
                {
                    var (g1, g2) = rng.NextGaussianPair();
                    if (isSc && evmResult.AmPmEvmPct > 0.25 * evmResult.NonlinearEvmPct && y.Magnitude > 1e-6)
                    {
                        // Mild radial/tangential coupling for SC residual pulse-shaping nonlinearity
                        double ampRatio = y.Magnitude / Math.Max(idealExtent, 1e-6);
                        double boost = 0.75 + 0.50 * ampRatio * ampRatio;
                        y += new Complex(g1 * nlResSigma1D * boost, g2 * nlResSigma1D * boost);
                    }
                    else
                    {
                        y += new Complex(g1 * nlResSigma1D, g2 * nlResSigma1D);
                    }
                }

                // 2. Passband amplitude/phase ripple (quasi-static subchannel dispersion across passband)
                if (freqU != null)
                {
                    double uFreq = freqU[k];
                    double dAmp = ripAmpSigma * Math.Sqrt(2.0) * Math.Cos(Math.PI * uFreq);
                    double dPh = ripPhSigma * Math.Sqrt(2.0) * Math.Sin(Math.PI * uFreq);
                    double scale = Math.Max(1.0 + dAmp, 0.15);
                    y *= Complex.FromPolarCoordinates(scale, dPh);
                }

                // 3. Integrated LO phase noise: pure tangential phase jitter exp(j * dPhi)
                if (sigmaPhiRad > 1e-9)
                {
                    double dPhi = rng.NextGaussian() * sigmaPhiRad;
                    y *= Complex.FromPolarCoordinates(1.0, dPhi);
                }

                // 4. In-band mixer spurs: constant-envelope random-phase ring r_s * exp(j * theta)
                if (rmsSpur > 1e-9)
                {
                    double theta = rng.NextUniform() * (2.0 * Math.PI);
                    y += Complex.FromPolarCoordinates(rmsSpur, theta);
                }

                // 5. Thermal noise + source baseline + optional blocker desense (isotropic AWGN)
                if (awgnSigma1D > 1e-9)
                {
                    var (nI, nQ) = rng.NextGaussianPair();
                    y += new Complex(nI * awgnSigma1D, nQ * awgnSigma1D);
                }

                rawRx[k] = y;
                k++;
            }
        }

        // 6. Standard demodulator complex gain/phase normalization: g_hat = sum(conj(s)*y) / sum(|s|^2)
        Complex sumSY = Complex.Zero;
        double sumS2 = 0.0;
        for (int i = 0; i < totalSamples; i++)
        {
            var (sI, sQ) = idealSymbols[idealIdxMap[i]];
            Complex s = new(sI, sQ);
            sumSY += Complex.Conjugate(s) * rawRx[i];
            sumS2 += sI * sI + sQ * sQ;
        }
        Complex gHat = sumS2 > 1e-18 ? sumSY / sumS2 : Complex.One;
        if (gHat.Magnitude < 1e-6 || !double.IsFinite(gHat.Real) || !double.IsFinite(gHat.Imaginary))
            gHat = Complex.One;

        double sumErrSq = 0.0;
        for (int i = 0; i < totalSamples; i++)
        {
            rawRx[i] /= gHat;
            var (sI, sQ) = idealSymbols[idealIdxMap[i]];
            double dI = rawRx[i].Real - sI;
            double dQ = rawRx[i].Imaginary - sQ;
            sumErrSq += dI * dI + dQ * dQ;
        }
        double rawEvmRms = Math.Sqrt(sumErrSq / Math.Max(sumS2, 1e-18));

        // A-P0-02: Compute display hard-decision SER on final calibrated display coordinates (rxI, rxQ)
        // so plotted point colors, HUD SER, and CSV re-decision are 100% self-consistent;
        // retain raw pre-calibration error count as a diagnostic field.
        double calib = rawEvmRms > 1e-9 ? targetRms / rawEvmRms : 1.0;

        var points = new ConstellationPoint[totalSamples];
        int errorCount = 0;
        int rawErrorCount = 0;
        double finalErrSq = 0.0;
        var absCoords = new double[totalSamples];

        for (int i = 0; i < totalSamples; i++)
        {
            int sym = idealIdxMap[i];
            var (sI, sQ) = idealSymbols[sym];
            double rawI = rawRx[i].Real;
            double rawQ = rawRx[i].Imaginary;

            int idealIi = sym % side;
            int idealQi = sym / side;
            int rawDecIi = Math.Clamp((int)Math.Round(rawI / step + halfSpan), 0, side - 1);
            int rawDecQi = Math.Clamp((int)Math.Round(rawQ / step + halfSpan), 0, side - 1);
            if (rawDecIi != idealIi || rawDecQi != idealQi) rawErrorCount++;

            double eI = (rawI - sI) * calib;
            double eQ = (rawQ - sQ) * calib;
            double rxI = sI + eI;
            double rxQ = sQ + eQ;

            int decIi = Math.Clamp((int)Math.Round(rxI / step + halfSpan), 0, side - 1);
            int decQi = Math.Clamp((int)Math.Round(rxQ / step + halfSpan), 0, side - 1);
            bool isErr = decIi != idealIi || decQi != idealQi;
            if (isErr) errorCount++;

            finalErrSq += eI * eI + eQ * eQ;
            absCoords[i] = Math.Max(Math.Abs(rxI), Math.Abs(rxQ));

            points[i] = new ConstellationPoint(sI, sQ, rxI, rxQ, isErr);
        }

        double sampledEvmRms = Math.Sqrt(finalErrSq / Math.Max(sumS2, 1e-18));

        Array.Sort(absCoords);
        double p98 = absCoords[Math.Clamp((int)(totalSamples * 0.985), 0, totalSamples - 1)];
        double plotExtent = Math.Clamp(Math.Max(idealExtent * 1.26, p98 * 1.12), idealExtent * 1.24, idealExtent * 2.15);

        return BuildResult(order, side, isSc, step, idealExtent, plotExtent,
            evmResult, rawEvmRms, sampledEvmRms, calib, errorCount, rawErrorCount, idealSymbols, points);
    }

    private static (Complex[]? Symbols, double DetRms) ComputeSingleCarrierSymbolResponse(
        EvaluationResult eval,
        bool enableLimiterClamping,
        double amPmDegPerDb,
        (double I, double Q)[] idealSymbols)
    {
        bool hasAnyOp1 = false;
        double totalGainDb = 0.0;
        foreach (var st in eval.Stages)
        {
            if (st.Bypassed) continue;
            totalGainDb += st.StageGainDb;
            if (st.StageOp1dbDbm.HasValue) hasAnyOp1 = true;
        }
        if (!hasAnyOp1)
            return (null, 0.0);

        double avgPinDbm = eval.Summary.EffectivePinDbm;
        double refOutDbm = avgPinDbm + totalGainDb;
        int m = idealSymbols.Length;
        var outSyms = new Complex[m];
        Complex sumSY = Complex.Zero;
        double sumS2 = 0.0;

        for (int idx = 0; idx < m; idx++)
        {
            var (sI, sQ) = idealSymbols[idx];
            Complex s = new(sI, sQ);
            double r2 = Math.Max(sI * sI + sQ * sQ, 1e-9);
            double p = avgPinDbm + 10.0 * Math.Log10(r2);
            double phaseRad = 0.0;

            foreach (var st in eval.Stages)
            {
                if (st.Bypassed) continue;
                double pLin = p + st.StageGainDb;
                double pComp = CascadeEngine.ComputeStageCompressedOutputDbm(
                    st.Kind, pLin, st.StageOp1dbDbm, enableLimiterClamping, enableCompression: true, out _);
                double compDb = Math.Max(pLin - pComp, 0.0);
                if (amPmDegPerDb > 0.0 && compDb > 1e-6 && st.Kind != StageKind.Limiter)
                    phaseRad += compDb * amPmDegPerDb * (Math.PI / 180.0);
                p = pComp;
            }

            double magOut = Math.Pow(10.0, (p - refOutDbm) / 20.0);
            double baseAngle = Math.Atan2(sQ, sI);
            var y = Complex.FromPolarCoordinates(magOut, baseAngle + phaseRad);
            outSyms[idx] = y;
            sumSY += Complex.Conjugate(s) * y;
            sumS2 += r2;
        }

        Complex gHat = sumS2 > 1e-18 ? sumSY / sumS2 : Complex.One;
        if (gHat.Magnitude < 1e-9)
            return (null, 0.0);

        double errSq = 0.0;
        for (int idx = 0; idx < m; idx++)
        {
            outSyms[idx] /= gHat;
            var (sI, sQ) = idealSymbols[idx];
            double dI = outSyms[idx].Real - sI;
            double dQ = outSyms[idx].Imaginary - sQ;
            errSq += dI * dI + dQ * dQ;
        }
        double detRms = Math.Sqrt(errSq / Math.Max(sumS2, 1e-18));
        return (outSyms, detRms);
    }

    private static ConstellationResult BuildResult(
        int order,
        int side,
        bool isSc,
        double step,
        double idealExtent,
        double plotExtent,
        LinkEvmResult evmResult,
        double rawEvmRms,
        double sampledEvmRms,
        double calibrationFactor,
        int errorCount,
        int rawErrorCount,
        (double I, double Q)[] idealSymbols,
        ConstellationPoint[] points)
    {
        double sampledPct = sampledEvmRms * 100.0;
        double sampledDb = PctToDb(sampledPct);
        double merDb = sampledEvmRms <= 1e-6 ? 120.0 : -20.0 * Math.Log10(sampledEvmRms);
        double ser = points.Length > 0 ? (double)errorCount / points.Length : 0.0;
        double rawSer = points.Length > 0 ? (double)rawErrorCount / points.Length : 0.0;
        double analyticalSer = ComputeAnalyticalQamSer(order, sampledEvmRms);
        string domKey = string.IsNullOrWhiteSpace(evmResult.DominantSourceKey) ? "thermal" : evmResult.DominantSourceKey;
        // Analytical AWGN SER holds directly when total error variance is dominated by isotropic Gaussian noise
        double awgnSq = evmResult.ThermalEvmPct * evmResult.ThermalEvmPct
            + evmResult.SourceEvmPct * evmResult.SourceEvmPct
            + (isSc ? 0.0 : evmResult.NonlinearEvmPct * evmResult.NonlinearEvmPct);
        double totSq = Math.Max(evmResult.TotalEvmPct * evmResult.TotalEvmPct, 1e-12);
        bool isAwgnDom = (awgnSq / totSq) >= 0.70;

        return new ConstellationResult
        {
            Order = order,
            GridSide = side,
            OrderLabel = FormatOrderLabel(order),
            IsSingleCarrier = isSc,
            SymbolStep = step,
            IdealExtent = idealExtent,
            PlotExtent = plotExtent,
            AnalyticalEvmPct = evmResult.TotalEvmPct,
            AnalyticalEvmDb = evmResult.TotalEvmDb,
            RawSampledEvmPct = rawEvmRms * 100.0,
            SampledEvmPct = sampledPct,
            SampledEvmDb = sampledDb,
            CalibrationFactor = calibrationFactor,
            MerDb = merDb,
            ErrorCount = errorCount,
            EstimatedSer = ser,
            RawErrorCount = rawErrorCount,
            RawEstimatedSer = rawSer,
            AnalyticalSer = analyticalSer,
            IsAwgnDominated = isAwgnDom,
            DominantDistortionKey = domKey,
            DominantDistortionLabel = DominantDistortionLabel(domKey, isSc),
            ModelTag = isSc
                ? Pick("SC · 瞬时压角/AM-PM", "SC · Instantaneous AM-AM/PM")
                : Pick("OFDM · 频域等效 Bussgang", "OFDM · Freq-Domain Bussgang"),
            IdealSymbols = idealSymbols,
            Samples = points
        };
    }

    /// <summary>Cross-runtime deterministic SplitMix64 PRNG with Box-Muller Gaussian sampling.</summary>
    private struct DeterministicRng
    {
        private ulong _state;
        private bool _hasSpare;
        private double _spare;

        public DeterministicRng(ulong seed)
        {
            _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
            _hasSpare = false;
            _spare = 0.0;
        }

        private ulong NextUInt64()
        {
            ulong z = (_state += 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>Uniform double in (0, 1).</summary>
        public double NextUniform() => ((NextUInt64() >> 11) + 0.5) * (1.0 / (1UL << 53));

        public (double Z0, double Z1) NextGaussianPair()
        {
            double u1 = Math.Max(NextUniform(), 1e-15);
            double u2 = NextUniform();
            double mag = Math.Sqrt(-2.0 * Math.Log(u1));
            double ang = 2.0 * Math.PI * u2;
            return (mag * Math.Cos(ang), mag * Math.Sin(ang));
        }

        public double NextGaussian()
        {
            if (_hasSpare)
            {
                _hasSpare = false;
                return _spare;
            }
            var (z0, z1) = NextGaussianPair();
            _hasSpare = true;
            _spare = z1;
            return z0;
        }
    }
}
