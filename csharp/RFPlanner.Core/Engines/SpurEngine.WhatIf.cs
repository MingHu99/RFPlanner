using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;

namespace RFPlanner.Core.Engines;

public static partial class SpurEngine
{
    private static double[,] BuildSpurLevelCache(SpurAnalysisConfig cfg, int maxM, int maxN)
    {
        var cache = new double[maxM + 1, maxN + 1];
        for (int m = 0; m <= maxM; m++)
            for (int n = 0; n <= maxN; n++)
                cache[m, n] = (m == 0 && n == 0) ? -145.0 : EvaluateSpurLevelDbc(cfg, m, n);
        return cache;
    }

    private static List<CleanWindow> FindCleanIfWindows(SpurAnalysisConfig cfg, double scanMinMhz, double scanMaxMhz, double thresholdDbc = -65.0)
    {
        var (sLo, sHi) = NormalizeWhatIfScanRange(scanMinMhz, scanMaxMhz);
        double rfLo = Math.Min(cfg.RfStartMhz, cfg.RfStopMhz);
        double rfHi = Math.Max(cfg.RfStartMhz, cfg.RfStopMhz);
        double rfMid = 0.5 * (rfLo + rfHi);
        double ifBw = Math.Max(cfg.IfBwMhz, 1e-5);
        double halfBw = ifBw * 0.5;
        int maxM = Math.Clamp(cfg.MaxM, 1, 9);
        int maxN = Math.Clamp(cfg.MaxN, 1, 9);
        bool sweptLo = ShouldUseSweptLo(cfg, Math.Max(rfHi - rfLo, 0.0), ifBw);
        var levelCache = BuildSpurLevelCache(cfg, maxM, maxN);
        var (achLo, achHi) = ComputeAchievableIfDomain(rfLo, rfHi, rfMid, halfBw, cfg.Mode, sweptLo);
        double domLo = Math.Max(sLo, achLo);
        double domHi = Math.Min(sHi, achHi);
        var forbidden = CollectAnalyticalForbiddenIntervals(
            rfLo, rfHi, rfMid, halfBw, cfg.Mode, sweptLo, maxM, maxN, levelCache, thresholdDbc, domLo, domHi);
        double minWinWidth = Math.Max(halfBw * 0.5, 1e-3);
        var (windows, _, _) = SolveAnalyticalCleanWindows(
            cfg, rfLo, rfHi, rfMid, halfBw, cfg.Mode, sweptLo, maxM, maxN, levelCache, thresholdDbc,
            domLo, domHi, forbidden, minWinWidth, maxWindows: 4);
        return windows;
    }

    private static List<(double Lo, double Hi, double Dbc, string Formula)> CollectAnalyticalForbiddenIntervals(
        double rfLo, double rfHi, double rfMid, double halfBw, MixerMode mode, bool sweptLo,
        int maxM, int maxN, double[,] levelCache, double thresholdDbc, double domLo, double domHi)
    {
        int[] singleSign = [1];
        int[] bothSigns = [1, -1];
        var forbidden = new List<(double Lo, double Hi, double Dbc, string Formula)>();
        if (domHi < domLo) return forbidden;
        for (int mAbs = 0; mAbs <= maxM; mAbs++)
        {
            for (int nAbs = 0; nAbs <= maxN; nAbs++)
            {
                if (mAbs == 0 && nAbs == 0) continue;
                double dbc = levelCache[mAbs, nAbs];
                if (IsSpurPassing(dbc, thresholdDbc)) continue;
                int[] signs = (mAbs == 0 || nAbs == 0) ? singleSign : bothSigns;
                foreach (int sgn in signs)
                {
                    int nSigned = mAbs == 0 ? nAbs : nAbs * sgn;
                    if (IsDesiredConversion(mAbs, nAbs, nSigned, mode)) continue;
                    AddForbiddenIntervalsForProduct(
                        forbidden, mAbs, nSigned, dbc, rfLo, rfHi, rfMid, halfBw, mode, sweptLo, domLo, domHi);
                }
            }
        }
        return forbidden;
    }

    private static (List<CleanWindow> Windows, int TotalWindowCount, double TotalCleanMhz) SolveAnalyticalCleanWindows(
        SpurAnalysisConfig cfg,
        double rfLo, double rfHi, double rfMid, double halfBw, MixerMode mode, bool sweptLo,
        int maxM, int maxN, double[,] levelCache, double thresholdDbc,
        double domLo, double domHi,
        List<(double Lo, double Hi, double Dbc, string Formula)> forbidden,
        double minWinWidth,
        int maxWindows)
    {
        var windows = new List<CleanWindow>();
        if (domHi > domLo + 1e-6)
        {
            var merged = new List<(double Lo, double Hi)>();
            if (forbidden.Count > 0)
            {
                forbidden.Sort((a, b) => a.Lo.CompareTo(b.Lo));
                double curLo = forbidden[0].Lo, curHi = forbidden[0].Hi;
                for (int i = 1; i < forbidden.Count; i++)
                {
                    if (forbidden[i].Lo <= curHi + 1e-9)
                        curHi = Math.Max(curHi, forbidden[i].Hi);
                    else
                    {
                        merged.Add((curLo, curHi));
                        curLo = forbidden[i].Lo;
                        curHi = forbidden[i].Hi;
                    }
                }
                merged.Add((curLo, curHi));
            }

            void TryAddCleanWindow(double wLo, double wHi)
            {
                double width = wHi - wLo;
                if (width < minWinWidth) return;
                double center = 0.5 * (wLo + wHi);
                var verify = EvaluateWhatIfPointInternal(cfg, rfLo, rfHi, rfMid, halfBw, center, thresholdDbc, mode, sweptLo, maxM, maxN, levelCache);
                if (!verify.IsAchievable || !verify.IsSpurFree || !verify.RequiredLoMhz.HasValue) return;
                windows.Add(new CleanWindow
                {
                    IfStartMhz = wLo,
                    IfStopMhz = wHi,
                    WidthMhz = width,
                    CenterMhz = center,
                    WorstSpurDbc = verify.WorstSpurDbc,
                    RequiredLoMhz = verify.RequiredLoMhz
                });
            }

            double cursor = domLo;
            foreach (var (fLo, fHi) in merged)
            {
                if (fLo > cursor) TryAddCleanWindow(cursor, fLo);
                cursor = Math.Max(cursor, fHi);
            }
            if (domHi > cursor) TryAddCleanWindow(cursor, domHi);
        }

        int totalWindowCount = windows.Count;
        double totalCleanMhz = windows.Sum(w => w.WidthMhz);
        windows.Sort((a, b) => b.WidthMhz.CompareTo(a.WidthMhz));
        if (windows.Count > maxWindows) windows.RemoveRange(maxWindows, windows.Count - maxWindows);
        return (windows, totalWindowCount, totalCleanMhz);
    }

    /// <summary>
    /// Keysight PathWave Genesys WhatIF-style full candidate-IF frequency planner scan:
    /// sweeps candidate IF center frequencies across [scanStartMhz, scanStopMhz], solves the required LO for each
    /// candidate IF under the selected sideband mode, evaluates all m*fRF +/- n*fLO products inside the IF channel
    /// (including instantaneous ±m·BW/2 passband spread in Swept-LO mode), identifies contiguous spur-free windows,
    /// and compares High-Side vs Low-Side LO cleanliness.
    /// </summary>
    /// <summary>
    /// Evaluates a single exact candidate IF center frequency against all m×n mixer products.
    /// Used both for WhatIF candidate preview verification and exact clean-window center checks.
    /// </summary>
    public static WhatIfBin EvaluateWhatIfCandidate(
        SpurAnalysisConfig cfg,
        double targetIfMhz,
        double thresholdDbc = -65.0,
        MixerMode? modeOverride = null)
    {
        double rfLo = Math.Min(cfg.RfStartMhz, cfg.RfStopMhz);
        double rfHi = Math.Max(cfg.RfStartMhz, cfg.RfStopMhz);
        double rfMid = 0.5 * (rfLo + rfHi);
        double ifBw = Math.Max(cfg.IfBwMhz, 1e-5);
        double halfBw = 0.5 * ifBw;
        var mode = modeOverride ?? cfg.Mode;
        bool sweptLo = ShouldUseSweptLo(cfg, Math.Max(rfHi - rfLo, 0.0), ifBw);
        int maxM = Math.Clamp(cfg.MaxM, 1, 9);
        int maxN = Math.Clamp(cfg.MaxN, 1, 9);
        var levelCache = BuildSpurLevelCache(cfg, maxM, maxN);
        return EvaluateWhatIfPointInternal(cfg, rfLo, rfHi, rfMid, halfBw, targetIfMhz, thresholdDbc, mode, sweptLo, maxM, maxN, levelCache);
    }

    private static WhatIfBin EvaluateWhatIfPointInternal(
        SpurAnalysisConfig cfg,
        double rfLo,
        double rfHi,
        double rfMid,
        double halfBw,
        double fIf,
        double thresholdDbc,
        MixerMode mode,
        bool sweptLo,
        int maxM,
        int maxN,
        double[,] levelCache)
    {
        double? loOpt = IsIfAchievableAcrossSpan(rfLo, rfHi, fIf, mode, halfBw, sweptLo)
            ? ComputeLoForTargetIf(rfMid, fIf, mode)
            : null;
        if (!loOpt.HasValue)
        {
            return new WhatIfBin
            {
                IfCenterMhz = fIf,
                RequiredLoMhz = null,
                WorstSpurDbc = 0.0,
                WorstFormula = AppLanguage.Pick("不可实现", "Infeasible"),
                InBandSpurCount = 0,
                IsAchievable = false,
                IsSpurFree = false
            };
        }

        double candLo = loOpt.Value;
        double candIfLo = Math.Max(fIf - halfBw, 0.0);
        double candIfHi = fIf + halfBw;
        double evalFloor = ComputeEvaluationMinDbcFloor(cfg.MinDbcThreshold, thresholdDbc);
        double worst = double.NegativeInfinity;
        bool hasInBand = false;
        string worstFormula = "";
        int inBandCount = 0;
        int[] singleSign = [1];
        int[] bothSigns = [1, -1];

        for (int mAbs = 0; mAbs <= maxM; mAbs++)
        {
            for (int nAbs = 0; nAbs <= maxN; nAbs++)
            {
                if (mAbs == 0 && nAbs == 0) continue;
                double dbc = levelCache[mAbs, nAbs];
                if (dbc < evalFloor) continue;
                int[] signs = (mAbs == 0 || nAbs == 0) ? singleSign : bothSigns;
                foreach (int sgn in signs)
                {
                    int nSigned = mAbs == 0 ? nAbs : nAbs * sgn;
                    if (IsDesiredConversion(mAbs, nAbs, nSigned, mode)) continue;

                    var (_, _, _, sMin, sMax, _) = EvaluateProductRange(
                        mAbs, nSigned, rfLo, rfHi, rfMid, candLo, fIf, mode, sweptLo, halfBw);
                    if (sMax >= candIfLo && sMin <= candIfHi)
                    {
                        inBandCount++;
                        hasInBand = true;
                        if (dbc > worst)
                        {
                            worst = dbc;
                            worstFormula = FormatSpurFormula(mAbs, nSigned, mode.IsUpConversion());
                        }
                    }
                }
            }
        }

        double displayWorst = hasInBand ? worst : Math.Min(-140.0, thresholdDbc - 10.0);
        return new WhatIfBin
        {
            IfCenterMhz = fIf,
            RequiredLoMhz = candLo,
            WorstSpurDbc = displayWorst,
            WorstFormula = worstFormula,
            InBandSpurCount = inBandCount,
            IsAchievable = true,
            IsSpurFree = !hasInBand || IsSpurPassing(worst, thresholdDbc)
        };
    }

    private static (double Lo, double Hi) ComputeAchievableIfDomain(
        double rfLo, double rfHi, double rfMid, double halfBw, MixerMode mode, bool sweptLo)
    {
        double dcFloor = sweptLo
            ? (halfBw > 0.0 ? halfBw + 1e-6 : 0.1)
            : (Math.Max(halfBw, 0.5 * (rfHi - rfLo)) + 1e-6);
        double loBound = Math.Max(0.1, dcFloor);
        double hiBound = double.PositiveInfinity;

        if (!sweptLo)
        {
            switch (mode)
            {
                case MixerMode.HighSideDown:
                case MixerMode.UpConvertDiff: loBound = Math.Max(loBound, 10.0 - rfMid); break;
                case MixerMode.LowSideDown: hiBound = Math.Min(hiBound, rfMid - 10.0); break;
                case MixerMode.UpConvert: loBound = Math.Max(loBound, rfMid + 10.0); break;
            }
        }
        else
        {
            switch (mode)
            {
                case MixerMode.HighSideDown:
                case MixerMode.UpConvertDiff: loBound = Math.Max(loBound, 10.0 - rfLo); break;
                case MixerMode.LowSideDown: hiBound = Math.Min(hiBound, rfLo - 10.0); break;
                case MixerMode.UpConvert: loBound = Math.Max(loBound, rfHi + 10.0); break;
            }
        }
        return (loBound, hiBound);
    }

    private static void AddForbiddenIntervalsForProduct(
        List<(double Lo, double Hi, double Dbc, string Formula)> forbidden,
        int mAbs,
        int nSigned,
        double dbc,
        double rfLo,
        double rfHi,
        double rfMid,
        double halfBw,
        MixerMode mode,
        bool sweptLo,
        double domLo,
        double domHi)
    {
        int k = mode == MixerMode.LowSideDown ? -nSigned : nSigned;
        double cMin, cMax;
        if (!sweptLo)
        {
            double loConst = mode == MixerMode.UpConvert ? -nSigned * rfMid : nSigned * rfMid;
            cMin = mAbs * rfLo + loConst;
            cMax = mAbs * rfHi + loConst;
        }
        else
        {
            int slope = mode == MixerMode.UpConvert ? (mAbs - nSigned) : (mAbs + nSigned);
            double tuneLo = Math.Min(rfLo + halfBw, rfMid);
            double tuneHi = Math.Max(rfHi - halfBw, rfMid);
            double t1 = slope * tuneLo;
            double t2 = slope * tuneHi;
            double spread = mAbs * halfBw;
            cMin = Math.Min(t1, t2) - spread;
            cMax = Math.Max(t1, t2) + spread;
        }

        string formula = FormatSpurFormula(mAbs, nSigned, mode.IsUpConversion());
        void AddBranch(int denom)
        {
            double uLo, uHi;
            if (denom == 0)
            {
                if (cMin <= halfBw + 1e-9 && cMax >= -halfBw - 1e-9)
                {
                    uLo = domLo;
                    uHi = domHi;
                }
                else return;
            }
            else if (denom > 0)
            {
                uLo = (-halfBw - cMax) / denom;
                uHi = (halfBw - cMin) / denom;
            }
            else
            {
                uLo = (halfBw - cMin) / denom;
                uHi = (-halfBw - cMax) / denom;
            }

            double clampedLo = Math.Max(uLo, domLo);
            double clampedHi = Math.Min(uHi, domHi);
            if (clampedHi >= clampedLo - 1e-12)
                forbidden.Add((clampedLo, Math.Max(clampedLo, clampedHi), dbc, formula));
        }

        AddBranch(k - 1);
        AddBranch(k + 1);
    }

    public static WhatIfScanResult RunWhatIfScan(
        SpurAnalysisConfig cfg,
        double scanStartMhz,
        double scanStopMhz,
        double thresholdDbc = -65.0,
        int numBins = 200,
        bool compareSidebands = true)
    {
        double rfLo = Math.Min(cfg.RfStartMhz, cfg.RfStopMhz);
        double rfHi = Math.Max(cfg.RfStartMhz, cfg.RfStopMhz);
        double rfMid = 0.5 * (rfLo + rfHi);
        double ifBw = Math.Max(cfg.IfBwMhz, 1e-5);
        double halfBw = 0.5 * ifBw;

        var (sLo, sHi) = NormalizeWhatIfScanRange(scanStartMhz, scanStopMhz);
        int nBins = Math.Clamp(numBins, 20, 400);
        double step = (sHi - sLo) / (nBins - 1);

        var (bins, windows, activeTotalCount, activeTotalMhz) = EvaluateWhatIfGrid(cfg, rfLo, rfHi, rfMid, halfBw, sLo, sHi, step, nBins, thresholdDbc, cfg.Mode);

        int hsCount = 0, lsCount = 0;
        double hsMhz = 0.0, lsMhz = 0.0;
        if (compareSidebands)
        {
            if (cfg.Mode == MixerMode.HighSideDown)
            {
                hsCount = activeTotalCount;
                hsMhz = activeTotalMhz;
                var (_, _, lCnt, lMhz) = EvaluateWhatIfGrid(cfg, rfLo, rfHi, rfMid, halfBw, sLo, sHi, step, nBins, thresholdDbc, MixerMode.LowSideDown);
                lsCount = lCnt;
                lsMhz = lMhz;
            }
            else if (cfg.Mode == MixerMode.LowSideDown)
            {
                lsCount = activeTotalCount;
                lsMhz = activeTotalMhz;
                var (_, _, hCnt, hMhz) = EvaluateWhatIfGrid(cfg, rfLo, rfHi, rfMid, halfBw, sLo, sHi, step, nBins, thresholdDbc, MixerMode.HighSideDown);
                hsCount = hCnt;
                hsMhz = hMhz;
            }
            else if (cfg.Mode == MixerMode.UpConvertDiff)
            {
                hsCount = activeTotalCount;
                hsMhz = activeTotalMhz;
                var (_, _, lCnt, lMhz) = EvaluateWhatIfGrid(cfg, rfLo, rfHi, rfMid, halfBw, sLo, sHi, step, nBins, thresholdDbc, MixerMode.UpConvert);
                lsCount = lCnt;
                lsMhz = lMhz;
            }
            else if (cfg.Mode == MixerMode.UpConvert)
            {
                lsCount = activeTotalCount;
                lsMhz = activeTotalMhz;
                var (_, _, hCnt, hMhz) = EvaluateWhatIfGrid(cfg, rfLo, rfHi, rfMid, halfBw, sLo, sHi, step, nBins, thresholdDbc, MixerMode.UpConvertDiff);
                hsCount = hCnt;
                hsMhz = hMhz;
            }
        }

        return new WhatIfScanResult
        {
            RfStartMhz = rfLo,
            RfStopMhz = rfHi,
            IfBwMhz = ifBw,
            ScanStartMhz = sLo,
            ScanStopMhz = sHi,
            ThresholdDbc = thresholdDbc,
            Mode = cfg.Mode,
            UsedSweptLo = ShouldUseSweptLo(cfg, Math.Max(rfHi - rfLo, 0.0), ifBw),
            Bins = bins,
            SpurFreeWindows = windows,
            HighSideCleanWindowCount = hsCount,
            LowSideCleanWindowCount = lsCount,
            HighSideTotalCleanMhz = hsMhz,
            LowSideTotalCleanMhz = lsMhz
        };
    }

    private static (List<WhatIfBin> Bins, List<CleanWindow> Windows, int TotalWindowCount, double TotalCleanMhz) EvaluateWhatIfGrid(
        SpurAnalysisConfig cfg,
        double rfLo,
        double rfHi,
        double rfMid,
        double halfBw,
        double sLo,
        double sHi,
        double step,
        int nBins,
        double thresholdDbc,
        MixerMode mode)
    {
        int maxM = Math.Clamp(cfg.MaxM, 1, 9);
        int maxN = Math.Clamp(cfg.MaxN, 1, 9);
        int[] singleSign = [1];
        int[] bothSigns = [1, -1];

        double rfSpan = Math.Max(rfHi - rfLo, 0.0);
        bool sweptLo = ShouldUseSweptLo(cfg, rfSpan, halfBw * 2.0);
        var levelCache = BuildSpurLevelCache(cfg, maxM, maxN);
        var (achLo, achHi) = ComputeAchievableIfDomain(rfLo, rfHi, rfMid, halfBw, mode, sweptLo);
        double domLo = Math.Max(sLo, achLo);
        double domHi = Math.Min(sHi, achHi);

        // Compute exact analytical forbidden intervals for every spur that fails the spec threshold
        var forbidden = CollectAnalyticalForbiddenIntervals(
            rfLo, rfHi, rfMid, halfBw, mode, sweptLo, maxM, maxN, levelCache, thresholdDbc, domLo, domHi);

        // Evaluate plot bins and fold any narrowband intra-bin forbidden spurs into their intersecting bin
        var bins = new List<WhatIfBin>(nBins);
        for (int i = 0; i < nBins; i++)
        {
            double fIf = sLo + i * step;
            var centerBin = EvaluateWhatIfPointInternal(cfg, rfLo, rfHi, rfMid, halfBw, fIf, thresholdDbc, mode, sweptLo, maxM, maxN, levelCache);
            var bin = new WhatIfBin
            {
                IfCenterMhz = centerBin.IfCenterMhz,
                RequiredLoMhz = centerBin.RequiredLoMhz,
                WorstSpurDbc = centerBin.WorstSpurDbc,
                WorstFormula = centerBin.WorstFormula,
                InBandSpurCount = centerBin.InBandSpurCount,
                IsAchievable = centerBin.IsAchievable,
                IsSpurFree = centerBin.IsSpurFree,
                CenterWorstSpurDbc = centerBin.InBandSpurCount > 0 ? centerBin.WorstSpurDbc : null,
                CenterInBandSpurCount = centerBin.InBandSpurCount,
                CenterIsSpurFree = centerBin.IsSpurFree,
                HasBinEnvelopeSpur = false
            };
            if (bin.IsAchievable && forbidden.Count > 0)
            {
                double cellLo = Math.Max(fIf - step * 0.5, domLo);
                double cellHi = Math.Min(fIf + step * 0.5, domHi);
                double worst = bin.InBandSpurCount > 0 ? bin.WorstSpurDbc : double.NegativeInfinity;
                string worstFormula = bin.WorstFormula;
                int cnt = bin.InBandSpurCount;
                bool violated = !bin.IsSpurFree;
                foreach (var f in forbidden)
                {
                    if (f.Hi >= cellLo && f.Lo <= cellHi)
                    {
                        violated = true;
                        if (f.Dbc > worst)
                        {
                            worst = f.Dbc;
                            worstFormula = f.Formula;
                            if (cnt == 0) cnt = 1;
                        }
                    }
                }
                if (violated && (double.IsFinite(worst) && worst > bin.WorstSpurDbc || bin.IsSpurFree))
                {
                    bin = new WhatIfBin
                    {
                        IfCenterMhz = bin.IfCenterMhz,
                        RequiredLoMhz = bin.RequiredLoMhz,
                        WorstSpurDbc = double.IsFinite(worst) ? worst : bin.WorstSpurDbc,
                        WorstFormula = worstFormula,
                        InBandSpurCount = cnt,
                        IsAchievable = true,
                        IsSpurFree = false,
                        CenterWorstSpurDbc = bin.CenterWorstSpurDbc,
                        CenterInBandSpurCount = bin.CenterInBandSpurCount,
                        CenterIsSpurFree = bin.CenterIsSpurFree,
                        HasBinEnvelopeSpur = true
                    };
                }
            }
            bins.Add(bin);
        }

        // Compute exact spur-free windows as complement of merged forbidden intervals within [domLo, domHi]
        double minWinWidth = Math.Min(Math.Max(halfBw * 0.5, 1e-3), step * 1.4);
        var (windows, totalWindowCount, totalCleanMhz) = SolveAnalyticalCleanWindows(
            cfg, rfLo, rfHi, rfMid, halfBw, mode, sweptLo, maxM, maxN, levelCache, thresholdDbc,
            domLo, domHi, forbidden, minWinWidth, maxWindows: 8);
        return (bins, windows, totalWindowCount, totalCleanMhz);
    }
}
