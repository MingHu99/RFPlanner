using System.Numerics;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public static partial class EvmEngine
{
    private static (double[] StageCompPout, double FinalPoutDbm, double TotalCompressionDb) ComputePhysicalCompressedTrajectory(
        IReadOnlyList<StageResult> stages,
        double pinDbm,
        bool enableLimiterClamping)
    {
        var compPout = new double[stages.Count];
        double p = pinDbm;
        double pLin = pinDbm;
        for (int i = 0; i < stages.Count; i++)
        {
            var st = stages[i];
            if (!st.Bypassed)
            {
                pLin += st.StageGainDb;
                p = CascadeEngine.ComputeStageCompressedOutputDbm(
                    st.Kind, p + st.StageGainDb, st.StageOp1dbDbm,
                    enableLimiterClamping, enableCompression: true, out _);
            }
            compPout[i] = p;
        }
        return (compPout, p, Math.Max(pLin - p, 0.0));
    }

    private static (EvmValidityStatus Status, string Note) ResolveValidityStatus(
        ChainProject project,
        EvaluationResult eval,
        double totalCompDb)
    {
        if (eval.Stages.Count == 0)
            return (EvmValidityStatus.NoSignalPath, Pick("空链路（0 级），无有效射频通路", "Empty chain (0 stages); no active RF path"));

        var openSfb = eval.Stages.FirstOrDefault(s => !s.Bypassed && s.SfbAllDisabled);
        if (openSfb != null)
            return (EvmValidityStatus.NoSignalPath, Pick(
                $"S{openSfb.Index} {openSfb.Name} 全部通道关闭（仅隔离泄漏，无正常信号通路）",
                $"S{openSfb.Index} {openSfb.Name} has all channels disabled (isolation leakage only)"));

        if (eval.Summary.ArchitectureWarningCount > 0)
            return (EvmValidityStatus.InvalidFrequencyPlan, Pick(
                $"存在 {eval.Summary.ArchitectureWarningCount} 项变频架构告警，请先检查频率规划",
                $"{eval.Summary.ArchitectureWarningCount} frequency-plan warning(s); verify mixer architecture first"));

        var maxPinStage = eval.Stages.FirstOrDefault(s =>
            !s.Bypassed && s.StageIndexValid(project) && project.Stages[s.Index - 1].MaxPinDbm is double mp && s.PinDbm > mp + 1e-6);
        if (maxPinStage != null)
            return (EvmValidityStatus.Overdrive, Pick(
                $"S{maxPinStage.Index} {maxPinStage.Name} 超过最大允许输入额定值（超出模型有效区）",
                $"S{maxPinStage.Index} {maxPinStage.Name} exceeds Max Pin rating (beyond valid model range)"));

        if (totalCompDb > 10.0)
            return (EvmValidityStatus.Overdrive, Pick(
                $"链路深度压缩 {totalCompDb:F1} dB（>10 dB，已超出准静态模型可靠范围）",
                $"Deep compression {totalCompDb:F1} dB (>10 dB; beyond quasi-static model validity)"));

        bool missOip3 = eval.Summary.HasIncompleteOip3Data;
        bool missOp1 = eval.Summary.HasIncompleteOp1dbData;
        if (missOip3 || missOp1)
        {
            var idSet = new HashSet<string>(eval.Summary.MissingOip3StageIds.Concat(eval.Summary.MissingOp1dbStageIds), StringComparer.Ordinal);
            var missingNames = eval.Stages.Where(s => idSet.Contains(s.Id)).Select(s => $"S{s.Index} {s.Name}").Take(3).ToList();
            string tag = (missOip3, missOp1) switch
            {
                (true, true) => "OIP3 / OP1dB",
                (true, false) => "OIP3",
                _ => "OP1dB"
            };
            string detail = missingNames.Count > 0 ? $"（{string.Join("、", missingNames)}）" : "";
            string detailEn = missingNames.Count > 0 ? $" ({string.Join(", ", missingNames)})" : "";
            return (EvmValidityStatus.Incomplete, Pick(
                $"有源器件缺少 {tag}{detail}，当前 EVM 仅为已知误差下界",
                $"Active stage(s) missing {tag}{detailEn}; EVM is a lower bound only"));
        }

        return (EvmValidityStatus.Valid, "");
    }

    private static (double RippleRms, double AmpRmsDb, double PhaseRmsDeg, double[] PrefixRippleRms, List<string> OutOfRangeWarnings) ComputePassbandRippleEvm(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap,
        bool equalizerEnabled)
    {
        int stageCount = eval.Stages.Count;
        var prefixRipple = new double[stageCount];
        var oorWarnings = new List<string>();
        if (stageCount == 0) return (0.0, 0.0, 0.0, prefixRipple, oorWarnings);
        var segs = SParamEngine.DetectSegments(project, eval);
        if (segs.Count == 0) return (0.0, 0.0, 0.0, prefixRipple, oorWarnings);

        double bwMhz = Math.Max(eval.Summary.EffectiveBandwidthMhz, 0.01);
        const int nPts = 129; // High passband resolution catches narrowband ripples & 1 MHz notches cleanly (A-P1-10)
        double eqFactor = equalizerEnabled ? 0.12 : 1.0;

        static (double RippleRms, double AmpRmsDb, double PhaseRmsDeg) EvalRippleMetrics(double[] ampDb, double[] phDeg, double eqFac)
        {
            int n = ampDb.Length;
            double meanAmp = 0.0, meanY = 0.0;
            for (int i = 0; i < n; i++) { meanAmp += ampDb[i]; meanY += phDeg[i]; }
            meanAmp /= n;
            meanY /= n;
            double meanX = (n - 1) * 0.5;
            double sumAmpSq = 0.0, sxx = 0.0, sxy = 0.0;
            for (int i = 0; i < n; i++)
            {
                double da = ampDb[i] - meanAmp;
                sumAmpSq += da * da;
                double dx = i - meanX;
                sxx += dx * dx;
                sxy += dx * (phDeg[i] - meanY);
            }
            double slope = sxx > 1e-18 ? sxy / sxx : 0.0;
            double sumPhSq = 0.0;
            for (int i = 0; i < n; i++)
            {
                double dp = phDeg[i] - (meanY + slope * (i - meanX));
                sumPhSq += dp * dp;
            }
            double ampRms = Math.Sqrt(sumAmpSq / n);
            double phRmsDeg = Math.Sqrt(sumPhSq / n);
            double phRmsRad = phRmsDeg * (Math.PI / 180.0);
            // Small-perturbation identity: dA/A = (ln(10)/20) * dA_dB = 0.115129 * dA_dB
            double rawRms = Math.Sqrt((0.11512925465 * ampRms) * (0.11512925465 * ampRms) + phRmsRad * phRmsRad);
            return (SanitizeRms(rawRms * eqFac), ampRms, phRmsDeg);
        }

        static void UnwrapS21ToAmpAndDeg(Complex[] s21, double[] ampOut, double[] degOut)
        {
            double prevRaw = 0.0, acc = 0.0;
            for (int i = 0; i < s21.Length; i++)
            {
                ampOut[i] = S2pPoint.ComplexDb(s21[i]);
                double raw = s21[i].Phase;
                if (i == 0) acc = raw;
                else
                {
                    double diff = raw - prevRaw;
                    if (diff > Math.PI) diff -= 2.0 * Math.PI;
                    else if (diff < -Math.PI) diff += 2.0 * Math.PI;
                    acc += diff;
                }
                prevRaw = raw;
                degOut[i] = acc * (180.0 / Math.PI);
            }
        }

        var safeS2p = s2pMap ?? new Dictionary<string, Touchstone2Port>();
        var cumAmpBase = new double[nPts];
        var cumPhBase = new double[nPts];
        var workAmp = new double[nPts];
        var workPh = new double[nPts];
        var segAmpTmp = new double[nPts];
        var segPhTmp = new double[nPts];
        bool inverted = false;
        int lastStageScanned = -1;
        double currentPrefixRipple = 0.0;
        double finalAmpRms = 0.0, finalPhRms = 0.0;
        int validSegs = 0;

        foreach (var seg in segs)
        {
            if (seg.StageIndices.Count == 0) continue;
            int segStart = seg.StageIndices[0];
            int segEnd = seg.StageIndices[^1];
            for (int si = lastStageScanned + 1; si < segStart && si < stageCount; si++)
            {
                prefixRipple[si] = currentPrefixRipple;
                if (si < project.Stages.Count && !eval.Stages[si].Bypassed && project.Stages[si].Mixer is { } mx
                    && (mx.Mode == MixerMode.HighSideDown || mx.Mode == MixerMode.UpConvertDiff))
                    inverted = !inverted;
            }

            double fStart = Math.Max(seg.CenterFreqMhz - bwMhz * 0.5, 1e-4);
            double fStop = seg.CenterFreqMhz + bwMhz * 0.5;
            if (fStop <= fStart + 1e-6)
            {
                for (int si = Math.Max(lastStageScanned + 1, segStart); si <= segEnd && si < stageCount; si++)
                    prefixRipple[si] = currentPrefixRipple;
                lastStageScanned = segEnd;
                continue;
            }

            var (activeIdxs, prefixS21, segOor) = SParamEngine.SweepSegmentPrefixS21(
                project, eval, safeS2p, seg, fStart, fStop, nPts, lockSfbToNominal: true);
            if (segOor.Count > 0) oorWarnings.AddRange(segOor);

            if (activeIdxs.Count == 0)
            {
                for (int si = Math.Max(lastStageScanned + 1, segStart); si <= segEnd && si < stageCount; si++)
                    prefixRipple[si] = currentPrefixRipple;
                lastStageScanned = segEnd;
                continue;
            }

            validSegs++;
            int activeCursor = 0;
            for (int si = Math.Max(lastStageScanned + 1, segStart); si <= segEnd && si < stageCount; si++)
            {
                if (activeCursor < activeIdxs.Count && activeIdxs[activeCursor] == si)
                {
                    UnwrapS21ToAmpAndDeg(prefixS21[activeCursor], segAmpTmp, segPhTmp);
                    for (int i = 0; i < nPts; i++)
                    {
                        int srcIdx = inverted ? (nPts - 1 - i) : i;
                        workAmp[i] = cumAmpBase[i] + segAmpTmp[srcIdx];
                        workPh[i] = cumPhBase[i] + (inverted ? -1.0 : 1.0) * segPhTmp[srcIdx];
                    }
                    (currentPrefixRipple, finalAmpRms, finalPhRms) = EvalRippleMetrics(workAmp, workPh, eqFactor);
                    activeCursor++;
                }
                prefixRipple[si] = currentPrefixRipple;
            }

            Array.Copy(workAmp, cumAmpBase, nPts);
            Array.Copy(workPh, cumPhBase, nPts);
            lastStageScanned = segEnd;
        }

        for (int si = lastStageScanned + 1; si < stageCount; si++)
            prefixRipple[si] = currentPrefixRipple;

        if (validSegs == 0) return (0.0, 0.0, 0.0, prefixRipple, oorWarnings);
        return (currentPrefixRipple, finalAmpRms, finalPhRms, prefixRipple, oorWarnings);
    }

    private static double[] ComputePrefixBlockerDesenseDb(
        EvaluationResult eval,
        BlockerAnalysisResult? blockerResult,
        double totalExtraDesenseDb)
    {
        int n = eval.Stages.Count;
        var prefix = new double[n];
        if (n == 0 || totalExtraDesenseDb <= 1e-9 || blockerResult == null)
            return prefix;

        double mdsMw = Math.Max(CascadeEngine.DbmToMw(eval.Summary.MdsDbm), 1e-24);
        double tRatio = Math.Max(eval.Summary.EffectiveTempK / CascadeEngine.T0Kelvin, 1e-6);
        double cumGainLin = 1.0;
        double cumGainCompLin = 1.0;
        double fNom = tRatio;
        double fBlk = tRatio;

        int firstDirectInBandStage = n;
        if (blockerResult.TotalDirectInBandInDbm.HasValue)
        {
            foreach (var tr in blockerResult.Traces)
            {
                if (!tr.HitsInBandSomewhere) continue;
                for (int k = 0; k < tr.Stages.Count; k++)
                {
                    if (tr.Stages[k].InSignalPassband)
                    {
                        firstDirectInBandStage = Math.Min(firstDirectInBandStage, Math.Max(tr.Stages[k].StageIndex - 1, 0));
                        break;
                    }
                }
            }
            if (firstDirectInBandStage >= n) firstDirectInBandStage = 0;
        }

        for (int i = 0; i < n; i++)
        {
            var st = eval.Stages[i];
            if (st.Bypassed)
            {
                prefix[i] = i > 0 ? prefix[i - 1] : 0.0;
                continue;
            }

            double dI = (i < blockerResult.StageSummaries.Count) ? Math.Max(blockerResult.StageSummaries[i].SmallSignalGainDropDb, 0.0) : 0.0;
            double stageF = CascadeEngine.DbToLin(st.StageNfDb);
            double stageFBlk = CascadeEngine.DbToLin(st.StageNfDb + dI);
            double stageG = Math.Max(CascadeEngine.DbToLin(st.StageGainDb), 1e-12);
            double stageGComp = Math.Max(CascadeEngine.DbToLin(st.StageGainDb - dI), 1e-12);

            fNom += (stageF - 1.0) / Math.Max(cumGainLin, 1e-12);
            fBlk += (stageFBlk - 1.0) / Math.Max(cumGainCompLin, 1e-12);
            cumGainLin *= stageG;
            cumGainCompLin *= stageGComp;

            double blkDesenseI = Math.Max(0.0, 10.0 * Math.Log10(Math.Max(fBlk, 1e-12)) - 10.0 * Math.Log10(Math.Max(fNom, 1e-12)));
            double recMwI = 0.0;
            foreach (var r in blockerResult.ReciprocalItems)
                if (r.MixerStageIdx - 1 <= i) recMwI += CascadeEngine.DbmToMw(r.ReciprocalNoiseInDbm);
            double im3MwI = 0.0;
            foreach (var im in blockerResult.Im3Products)
                if (im.FallsInBand && im.DominantStageIdx - 1 <= i) im3MwI += CascadeEngine.DbmToMw(im.InputReferredIm3Dbm);
            double directMwI = (blockerResult.TotalDirectInBandInDbm.HasValue && i >= firstDirectInBandStage)
                ? CascadeEngine.DbmToMw(blockerResult.TotalDirectInBandInDbm.Value)
                : 0.0;

            double totMwI = mdsMw * CascadeEngine.DbToLin(blkDesenseI) + recMwI + im3MwI + directMwI;
            double rawDesenseI = Math.Max(0.0, 10.0 * Math.Log10(Math.Max(totMwI / mdsMw, 1.0)));
            double prevVal = i > 0 ? prefix[i - 1] : 0.0;
            prefix[i] = Math.Clamp(Math.Max(rawDesenseI, prevVal), 0.0, totalExtraDesenseDb);
        }

        int lastActive = -1;
        for (int i = n - 1; i >= 0; i--) { if (!eval.Stages[i].Bypassed) { lastActive = i; break; } }
        if (lastActive >= 0)
        {
            prefix[lastActive] = totalExtraDesenseDb;
            for (int i = lastActive + 1; i < n; i++) prefix[i] = totalExtraDesenseDb;
        }
        return prefix;
    }

    private static List<StageEvmPoint> BuildStageProgression(
        ChainProject project,
        EvaluationResult eval,
        ModulationEvmConfig cfg,
        double extraDesenseDb,
        BlockerAnalysisResult? blockerResult,
        double[] stageCompPout,
        double inputBaselineRms,
        double[] xGrid,
        double[] wGrid,
        Dictionary<int, double> pnPerMixerPhaseVarRad2,
        Dictionary<int, double> spurPowerByStage,
        double[] prefixRippleRms)
    {
        var list = new List<StageEvmPoint>(eval.Stages.Count);
        double evmInSq = SanitizeRms(cfg.SourceEvmPct * 0.01);
        evmInSq *= evmInSq;
        double bwHz = Math.Max(eval.Summary.EffectiveBandwidthMhz * 1e6, 1.0);
        double cumPhaseVar = 0.0;
        double cumSpurSq = 0.0;

        // A-P0-03: Start from S0 input baseline (source EVM + input thermal noise at NF=0 dB),
        // so bypassed or ideal noiseless stages incur strictly 0 incremental degradation.
        double prevTotalSq = inputBaselineRms * inputBaselineRms;
        double prevThRms = Math.Sqrt(Math.Max(prevTotalSq - evmInSq, 0.0));
        double prevNlRms = 0.0;
        double prevFloorRms = Math.Sqrt(evmInSq);

        var prefixDesense = ComputePrefixBlockerDesenseDb(eval, blockerResult, extraDesenseDb);
        var rawDeltas = new double[eval.Stages.Count];

        for (int i = 0; i < eval.Stages.Count; i++)
        {
            var st = eval.Stages[i];
            if (st.Bypassed)
            {
                rawDeltas[i] = 0.0;
                list.Add(new StageEvmPoint
                {
                    StageIndex = i,
                    StageNumber = st.Index,
                    StageName = st.Name,
                    CumTotalEvmPct = SanitizeRms(Math.Sqrt(prevTotalSq)) * 100.0,
                    CumThermalEvmPct = prevThRms * 100.0,
                    CumNonlinearEvmPct = prevNlRms * 100.0,
                    CumFloorEvmPct = prevFloorRms * 100.0
                });
                continue;
            }

            if (pnPerMixerPhaseVarRad2.TryGetValue(i, out double pVar)) cumPhaseVar += pVar;
            if (spurPowerByStage.TryGetValue(i, out double sSq)) cumSpurSq += sSq;

            double fLin = Math.Pow(10.0, st.CumNfDb / 10.0);
            double tSys = eval.Summary.EffectiveTempK + Math.Max(fLin - 1.0, 0.0) * CascadeEngine.T0Kelvin;
            double mdsI = 10.0 * Math.Log10(CascadeEngine.KBoltzmann * tSys * 1000.0) + 10.0 * Math.Log10(bwHz) + prefixDesense[i];
            double compPoutI = i < stageCompPout.Length ? stageCompPout[i] : st.PoutDbm;
            double snrI = compPoutI - (mdsI + st.CumGainDb);
            double thRms = SanitizeRms(Math.Pow(10.0, -snrI / 20.0));

            double im3Rms = ComputeIm3Rms(st.CumOip3Dbm, compPoutI, xGrid, wGrid);
            var (amAmRms, amPmRms) = ComputeBussgangDistortion(
                eval.Stages, i + 1, eval.Summary.EffectivePinDbm,
                project.Config.EnableLimiterClamping, cfg.AmPmDegPerDb, cfg.PaprDb, xGrid, wGrid);
            double nlRms = SanitizeRms(Math.Sqrt(Math.Max(im3Rms, amAmRms) * Math.Max(im3Rms, amAmRms) + amPmRms * amPmRms));

            // Exact Gaussian phase-noise EVM closure: EVM_pn^2 = 2 * (1 - exp(-sum(sigma_phi^2) / 2))
            double cumPnSq = cumPhaseVar > 1e-18 ? 2.0 * (1.0 - Math.Exp(-0.5 * cumPhaseVar)) : 0.0;
            double ripRmsI = i < prefixRippleRms.Length ? prefixRippleRms[i] : 0.0;
            double floorSq = evmInSq + cumPnSq + cumSpurSq + ripRmsI * ripRmsI;
            double totSq = floorSq + thRms * thRms + nlRms * nlRms;
            rawDeltas[i] = Math.Max(totSq - prevTotalSq, 0.0);
            prevTotalSq = totSq;
            prevThRms = thRms;
            prevNlRms = nlRms;
            prevFloorRms = SanitizeRms(Math.Sqrt(floorSq));

            list.Add(new StageEvmPoint
            {
                StageIndex = i,
                StageNumber = st.Index,
                StageName = st.Name,
                CumTotalEvmPct = SanitizeRms(Math.Sqrt(totSq)) * 100.0,
                CumThermalEvmPct = thRms * 100.0,
                CumNonlinearEvmPct = nlRms * 100.0,
                CumFloorEvmPct = prevFloorRms * 100.0
            });
        }

        double deltaSum = rawDeltas.Sum();
        // Suppress floating-point / sub-0.001%-EVM noise from claiming a 100% dominant stage on ideal chains
        bool hasMeaningfulDegradation = deltaSum > 1e-10;
        for (int i = 0; i < list.Count; i++)
        {
            var p = list[i];
            list[i] = new StageEvmPoint
            {
                StageIndex = p.StageIndex,
                StageNumber = p.StageNumber,
                StageName = p.StageName,
                CumTotalEvmPct = p.CumTotalEvmPct,
                CumThermalEvmPct = p.CumThermalEvmPct,
                CumNonlinearEvmPct = p.CumNonlinearEvmPct,
                CumFloorEvmPct = p.CumFloorEvmPct,
                DeltaPowerSharePct = hasMeaningfulDegradation ? (rawDeltas[i] / deltaSum) * 100.0 : 0.0
            };
        }

        return list;
    }

    private static bool StageIndexValid(this StageResult st, ChainProject project)
        => st.Index >= 1 && st.Index <= project.Stages.Count;
}
