using System.Numerics;
using RFPlanner.Core.Models;

namespace RFPlanner.Core.Engines;

public static partial class EvmEngine
{
    // 16-point Gauss-Legendre nodes and weights on [-1, 1] (exact for polynomials up to degree 31)
    private static readonly double[] Gl16Nodes =
    [
        -0.98940093499164993260, -0.94457502307323257608, -0.86563120238783174388, -0.75540440835500303390,
        -0.61787624440264374845, -0.45801677765722738634, -0.28160355077925891323, -0.09501250983763744019,
         0.09501250983763744019,  0.28160355077925891323,  0.45801677765722738634,  0.61787624440264374845,
         0.75540440835500303390,  0.86563120238783174388,  0.94457502307323257608,  0.98940093499164993260
    ];

    private static readonly double[] Gl16Weights =
    [
        0.02715245941175409485, 0.06225352393864789286, 0.09515851168249278481, 0.12462897125553387205,
        0.14959598881657673208, 0.16915651939500253819, 0.18260341504492358887, 0.18945061045506849629,
        0.18945061045506849629, 0.18260341504492358887, 0.16915651939500253819, 0.14959598881657673208,
        0.12462897125553387205, 0.09515851168249278481, 0.06225352393864789286, 0.02715245941175409485
    ];

    private const double EnvelopeUMax = 24.0; // exp(-24) = 3.8e-11 CCDF tail coverage
    private const double InBandIm3Fraction = 2.0 / 3.0; // Brickwall wideband 3rd-order spectral regrowth in-band energy fraction

    /// <summary>
    /// Solves shape exponent beta for Weibull-power envelope X = U^beta / Gamma(1 + beta) (U ~ Exp(1), E[X] = 1)
    /// so that its 99.99% CCDF peak equals 10^(paprDb / 10). Expands upper search bound adaptively up to >20 dB PAPR.
    /// </summary>
    internal static double SolveEnvelopeShapeBeta(double paprDb)
    {
        if (paprDb <= 0.05) return 0.0;
        double targetPeak = Math.Pow(10.0, paprDb / 10.0);
        const double u9999 = 9.210340371976184; // -ln(1e-4)

        static double PeakForBeta(double b) => Math.Pow(u9999, b) / ApproxGamma(1.0 + b);

        double loB = 1e-4;
        double hiB = 2.2;
        while (hiB < 8.0 && PeakForBeta(hiB) < targetPeak)
            hiB *= 1.5;

        for (int iter = 0; iter < 48; iter++)
        {
            double mid = 0.5 * (loB + hiB);
            if (PeakForBeta(mid) < targetPeak) loB = mid;
            else hiB = mid;
        }
        return 0.5 * (loB + hiB);
    }

    /// <summary>
    /// Builds a high-accuracy composite 16-point Gauss-Legendre quadrature grid over U ~ Exp(1) on [0, 24]
    /// (covering down to 3.8e-11 CCDF so 7–18 dB OFDM tails are integrated with &lt;1e-8 error),
    /// optionally splitting panels at exact limiter clipping breakpoints in X.
    /// </summary>
    internal static (double[] X, double[] W, double Beta, double Gamma1PlusBeta) BuildEnvelopePowerGrid(
        double paprDb,
        IReadOnlyList<double>? extraBreakPointsX = null)
    {
        if (paprDb <= 0.05)
            return ([1.0], [1.0], 0.0, 1.0);

        double beta = SolveEnvelopeShapeBeta(paprDb);
        double gammaVal = ApproxGamma(1.0 + beta);

        var edges = new List<double> { 0.0, 0.5, 2.0, 5.0, 10.0, 16.0, EnvelopeUMax };
        if (extraBreakPointsX != null && beta > 1e-6)
        {
            foreach (double xc in extraBreakPointsX)
            {
                if (!double.IsFinite(xc) || xc <= 1e-9) continue;
                double uc = Math.Pow(xc * gammaVal, 1.0 / beta);
                if (uc > 1e-6 && uc < EnvelopeUMax - 1e-6)
                    edges.Add(uc);
            }
        }
        edges.Sort();

        // Deduplicate closely spaced edges to avoid zero-width panels
        var panels = new List<(double A, double B)>();
        double prev = edges[0];
        for (int i = 1; i < edges.Count; i++)
        {
            if (edges[i] - prev > 1e-6)
            {
                panels.Add((prev, edges[i]));
                prev = edges[i];
            }
        }

        int nNodes = panels.Count * Gl16Nodes.Length;
        var x = new double[nNodes];
        var w = new double[nNodes];
        int k = 0;
        double sumW = 0.0;
        double sumWX = 0.0;

        foreach (var (a, b) in panels)
        {
            double mid = 0.5 * (a + b);
            double half = 0.5 * (b - a);
            for (int j = 0; j < Gl16Nodes.Length; j++)
            {
                double u = mid + half * Gl16Nodes[j];
                double wk = half * Gl16Weights[j] * Math.Exp(-u);
                double xk = Math.Pow(Math.Max(u, 1e-18), beta) / gammaVal;
                x[k] = xk;
                w[k] = wk;
                sumW += wk;
                sumWX += wk * xk;
                k++;
            }
        }

        // Normalize strictly to E[1] = 1 and E[X] = 1 (correction is < 1e-9 for uMax = 24)
        double meanX = Math.Max(sumWX / Math.Max(sumW, 1e-18), 1e-12);
        for (int i = 0; i < nNodes; i++)
        {
            w[i] /= sumW;
            x[i] /= meanX;
        }
        return (x, w, beta, gammaVal);
    }

    /// <summary>
    /// Moment-based memoryless 3rd-order IM3/NPR EVM:
    /// EVM_3 = (P_avg / P_OIP3) * sqrt(eta_IB * (E[X^3] - E[X^2]^2)), identically 0 for constant-envelope (PAPR = 0 dB).
    /// </summary>
    internal static double ComputeIm3Rms(double? totalOip3Dbm, double avgPoutDbm, double[] xGrid, double[] wGrid)
    {
        if (!totalOip3Dbm.HasValue || !double.IsFinite(totalOip3Dbm.Value)) return 0.0;
        double mu2 = 0.0, mu3 = 0.0;
        for (int i = 0; i < xGrid.Length; i++)
        {
            double xi = xGrid[i];
            double wi = wGrid[i];
            double x2 = xi * xi;
            mu2 += wi * x2;
            mu3 += wi * x2 * xi;
        }
        double momentVar = Math.Max(mu3 - mu2 * mu2, 0.0);
        if (momentVar <= 1e-12) return 0.0;

        double cModDb = 10.0 * Math.Log10(InBandIm3Fraction * momentVar);
        double ci3Db = 2.0 * (totalOip3Dbm.Value - avgPoutDbm) - cModDb;
        return SanitizeRms(Math.Pow(10.0, -ci3Db / 20.0));
    }

    private static double ApproxGamma(double z)
    {
        // Lanczos approximation (accurate < 1e-12 for z > 0.5)
        double[] p = [676.5203681218851, -1259.1392167224028, 771.32342877765313,
            -176.61502916214059, 12.507343278686905, -0.13857109526572012,
            9.9843695780195716e-6, 1.5056327351493116e-7];
        z -= 1.0;
        double a = 0.99999999999980993;
        for (int i = 0; i < p.Length; i++) a += p[i] / (z + i + 1);
        double t = z + p.Length - 0.5;
        return Math.Sqrt(2.0 * Math.PI) * Math.Pow(t, z + 0.5) * Math.Exp(-t) * a;
    }

    internal static (double AmAmRms, double AmPmRms) ComputeBussgangDistortion(
        IReadOnlyList<StageResult> stages,
        int prefixCount,
        double avgPinDbm,
        bool enableLimiterClamping,
        double amPmDegPerDb,
        double paprDb,
        double[] baseXGrid,
        double[] baseWGrid)
    {
        bool hasAnyOp1 = false;
        double totalGainDb = 0.0;
        List<double>? limiterBreakX = null;
        double cumGainBeforeDb = 0.0;

        for (int i = 0; i < prefixCount && i < stages.Count; i++)
        {
            var st = stages[i];
            if (st.Bypassed) continue;
            totalGainDb += st.StageGainDb;
            if (st.StageOp1dbDbm.HasValue)
            {
                hasAnyOp1 = true;
                if (enableLimiterClamping && st.Kind == StageKind.Limiter && paprDb > 0.05)
                {
                    double linearPinAtClipDbm = st.StageOp1dbDbm.Value - (cumGainBeforeDb + st.StageGainDb);
                    double xc = Math.Pow(10.0, Math.Clamp((linearPinAtClipDbm - avgPinDbm) / 10.0, -12.0, 6.0));
                    limiterBreakX ??= new List<double>(2);
                    limiterBreakX.Add(xc);
                }
            }
            cumGainBeforeDb += st.StageGainDb;
        }
        if (!hasAnyOp1) return (0.0, 0.0);

        double[] xGrid = baseXGrid;
        double[] wGrid = baseWGrid;
        if (limiterBreakX != null)
            (xGrid, wGrid, _, _) = BuildEnvelopePowerGrid(paprDb, limiterBreakX);

        double refOutDbm = avgPinDbm + totalGainDb;
        int n = xGrid.Length;
        var r = new double[n];
        var ampOut = new double[n];
        var phOut = new double[n];
        double sumR2 = 0.0;
        double sumRAmp = 0.0;
        Complex sumRY = Complex.Zero;

        for (int k = 0; k < n; k++)
        {
            double xk = xGrid[k];
            double wk = wGrid[k];
            double rk = Math.Sqrt(xk);
            r[k] = rk;

            double p = avgPinDbm + 10.0 * Math.Log10(Math.Max(xk, 1e-18));
            double phaseRad = 0.0;
            for (int i = 0; i < prefixCount && i < stages.Count; i++)
            {
                var st = stages[i];
                if (st.Bypassed) continue;
                double pLin = p + st.StageGainDb;
                double pComp = CascadeEngine.ComputeStageCompressedOutputDbm(
                    st.Kind, pLin, st.StageOp1dbDbm, enableLimiterClamping, enableCompression: true, out _);
                double compDb = Math.Max(pLin - pComp, 0.0);
                if (amPmDegPerDb > 0.0 && compDb > 1e-6 && st.Kind != StageKind.Limiter)
                    phaseRad += compDb * amPmDegPerDb * (Math.PI / 180.0);
                p = pComp;
            }

            double aOut = Math.Pow(10.0, (p - refOutDbm) / 20.0);
            ampOut[k] = aOut;
            phOut[k] = phaseRad;
            sumR2 += wk * rk * rk;
            sumRAmp += wk * rk * aOut;
            sumRY += wk * rk * Complex.FromPolarCoordinates(aOut, phaseRad);
        }

        if (sumR2 < 1e-24) return (0.0, 0.0);
        double alphaAmp = sumRAmp / sumR2;
        Complex alphaC = sumRY / sumR2;
        if (alphaAmp < 1e-12 || alphaC.Magnitude < 1e-12) return (1.0, 0.0);

        double errAmpSq = 0.0;
        double errTotSq = 0.0;
        for (int k = 0; k < n; k++)
        {
            double wk = wGrid[k];
            double rk = r[k];
            double da = ampOut[k] - alphaAmp * rk;
            errAmpSq += wk * da * da;
            Complex dy = Complex.FromPolarCoordinates(ampOut[k], phOut[k]) - alphaC * rk;
            errTotSq += wk * dy.Magnitude * dy.Magnitude;
        }

        double amAmRms = SanitizeRms(Math.Sqrt(errAmpSq / (alphaAmp * alphaAmp * sumR2)));
        double totRms = SanitizeRms(Math.Sqrt(errTotSq / (alphaC.Magnitude * alphaC.Magnitude * sumR2)));
        double amPmRms = SanitizeRms(Math.Sqrt(Math.Max(totRms * totRms - amAmRms * amAmRms, 0.0)));
        return (amAmRms, amPmRms);
    }
}
