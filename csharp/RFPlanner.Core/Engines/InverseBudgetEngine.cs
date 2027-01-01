using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public sealed class FeasibleCurvePoint
{
    public double StageGainDb { get; init; }
    public double? MaxAllowedNfDb { get; init; }
    public double? MinAllowedOip3Dbm { get; init; }
}

public sealed class StageInverseBudgetResult
{
    public int StageIndex { get; init; }
    public string StageName { get; init; } = "";
    public string PartNumber { get; init; } = "";
    public StageKind Kind { get; init; }
    public bool IsPassive => Kind.IsPassive();

    // Current stage values
    public double CurrentGainDb { get; init; }
    public double CurrentNfDb { get; init; }
    public double? CurrentOip3Dbm { get; init; }
    public double? CurrentOp1dbDbm { get; init; }

    // Cascaded upstream / downstream context
    public double PreGainDb { get; init; }
    public double PreNfDb { get; init; }
    public double PostNfDb { get; init; }

    // Solved single-stage allowable limits (holding all other stages fixed)
    public double? MinAllowedGainDb { get; init; }
    public double? MaxAllowedGainDb { get; init; }
    public double? MaxAllowedNfDb { get; init; }
    public double? MinAllowedOip3Dbm { get; init; }
    public double? MinAllowedOp1dbDbm { get; init; }

    public bool UpstreamNfAlreadyExceedsTarget { get; init; }
    public bool UpstreamIip3AlreadyFailsTarget { get; init; }
    public bool CurrentPointFeasible { get; init; }
    public string Diagnosis { get; init; } = "";

    public List<FeasibleCurvePoint> FeasibleCurve { get; init; } = new();
}

public sealed class SegmentBudgetRow
{
    public string SegmentName { get; init; } = "";
    public int StageCount { get; init; }
    public double ActualGainDb { get; init; }
    public double ActualNfImpactDb { get; init; }
    public double NfSharePct { get; init; }
    public double Iip3SharePct { get; init; }
    public double RecommendedNfShareMaxPct { get; init; }
    public double RecommendedIip3ShareMaxPct { get; init; }
    public bool OverBudget { get; init; }
    public string Guidance { get; init; } = "";
}

/// <summary>
/// Analytical &amp; numerical inverse-budget solver:
/// given system specification targets, computes the exact feasible parameter bounds
/// (Max NF, Min/Max Gain, Min OIP3, Min OP1dB) and 2D (Gain vs NF) feasible region for any selected stage,
/// plus architectural segment budget allocation.
/// </summary>
public static class InverseBudgetEngine
{
    public static StageInverseBudgetResult SolveStageLimits(
        ChainProject project,
        EvaluationResult eval,
        int stageIndex,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null)
    {
        if (project.Stages.Count == 0 || eval.Stages.Count == 0)
            return new StageInverseBudgetResult { Diagnosis = Pick("链路为空", "Chain is empty") };

        int idx = Math.Clamp(stageIndex, 0, Math.Min(project.Stages.Count, eval.Stages.Count) - 1);
        var stage = project.Stages[idx];
        var sr = eval.Stages[idx];
        var cfg = project.Config;
        bool isTx = cfg.Direction == ChainDirection.Transmit;
        double specFreq = isTx && double.IsFinite(eval.Summary.FinalFreqMhz) && eval.Summary.FinalFreqMhz > 0.0
            ? eval.Summary.FinalFreqMhz
            : eval.Summary.EffectiveFreqMhz;
        var targets = cfg.ResolveTargetsAt(specFreq);

        // 1. Compute exact Pre-Stage (0..idx-1) and Post-Stage (idx+1..N-1) Friis blocks
        double preGainDb = 0.0;
        double preNfLin = 1.0;
        double gAcc = 1.0;
        for (int i = 0; i < idx; i++)
        {
            double gi = CascadeEngine.DbToLin(eval.Stages[i].StageGainDb);
            double fi = CascadeEngine.DbToLin(eval.Stages[i].StageNfDb);
            preNfLin += (i == 0 ? (fi - 1.0) : (fi - 1.0) / Math.Max(gAcc, 1e-300));
            preGainDb += eval.Stages[i].StageGainDb;
            gAcc *= gi;
        }
        double preGainLin = CascadeEngine.DbToLin(preGainDb);
        double preNfDb = CascadeEngine.LinToDb(preNfLin);

        double postGainDb = 0.0;
        double postNfLin = 1.0;
        double postGAcc = 1.0;
        for (int i = idx + 1; i < eval.Stages.Count; i++)
        {
            double gi = CascadeEngine.DbToLin(eval.Stages[i].StageGainDb);
            double fi = CascadeEngine.DbToLin(eval.Stages[i].StageNfDb);
            postNfLin += (i == idx + 1 ? (fi - 1.0) : (fi - 1.0) / Math.Max(postGAcc, 1e-300));
            postGainDb += eval.Stages[i].StageGainDb;
            postGAcc *= gi;
        }
        double postNfDb = CascadeEngine.LinToDb(postNfLin);

        // 2. Analytical Friis inversion: F_sys = F_pre + (F_i - 1)/G_pre + (F_post - 1)/(G_pre * G_i)
        bool upstreamNfExceeded = false;
        double? maxNfDbAtCurrentGain = null;
        double? minGainFromNfDb = null;
        if (targets.MaxNfDb is double targetNfDb && double.IsFinite(targetNfDb))
        {
            double fTarget = CascadeEngine.DbToLin(targetNfDb);
            double headroomAtStage = preGainLin * (fTarget - preNfLin);
            if (headroomAtStage <= 0.0)
            {
                upstreamNfExceeded = true;
            }
            else
            {
                double giCur = CascadeEngine.DbToLin(sr.StageGainDb);
                double fMaxAtCur = 1.0 + headroomAtStage - (postNfLin - 1.0) / Math.Max(giCur, 1e-300);
                if (fMaxAtCur >= 1.0)
                    maxNfDbAtCurrentGain = CascadeEngine.LinToDb(fMaxAtCur);

                // Minimum stage gain needed so post-stage noise doesn't breach target NF (at current stage NF).
                // For passive stages, couple F_i(G_i) = 1 + (1/G_i - 1)*(T/T0): (T/T0 + F_post - 1)/G_i - T/T0 <= headroom.
                if (sr.Kind.IsPassive())
                {
                    double tRatio = Math.Max(eval.Summary.EffectiveTempK / CascadeEngine.T0Kelvin, 1e-6);
                    double denom = headroomAtStage + tRatio;
                    if (denom > 1e-12)
                    {
                        double minGPassiveLin = (tRatio + Math.Max(postNfLin - 1.0, 0.0)) / denom;
                        if (minGPassiveLin > 0.0 && minGPassiveLin <= 1.0 + 1e-9)
                            minGainFromNfDb = Math.Min(CascadeEngine.LinToDb(minGPassiveLin), 0.0);
                    }
                }
                else
                {
                    double fCur = CascadeEngine.DbToLin(sr.StageNfDb);
                    double remForPost = headroomAtStage - (fCur - 1.0);
                    if (postNfLin > 1.0 + 1e-9 && remForPost > 1e-12)
                        minGainFromNfDb = CascadeEngine.LinToDb((postNfLin - 1.0) / remForPost);
                }
            }
        }

        // 3. Gain min/max from Gain specs + TX MinPout + Friis floor
        double otherGainDb = preGainDb + postGainDb;
        double? minGainDb = targets.MinGainDb.HasValue ? targets.MinGainDb.Value - otherGainDb : null;
        if (isTx && targets.MinPoutDbm.HasValue && double.IsFinite(targets.MinPoutDbm.Value))
        {
            double minGainFromPout = targets.MinPoutDbm.Value - eval.Summary.EffectivePinDbm - otherGainDb;
            minGainDb = minGainDb.HasValue ? Math.Max(minGainDb.Value, minGainFromPout) : minGainFromPout;
        }
        if (minGainFromNfDb.HasValue)
            minGainDb = minGainDb.HasValue ? Math.Max(minGainDb.Value, minGainFromNfDb.Value) : minGainFromNfDb.Value;
        double? maxGainDb = targets.MaxGainDb.HasValue ? targets.MaxGainDb.Value - otherGainDb : null;

        // 4. Analytical OIP3 inversion (coherent voltage or non-coherent RSS).
        // In TX mode with an OIP3_sys spec, the equivalent IIP3_sys target depends on candidateGainDb:
        // IIP3_sys(G_i) = OIP3_sys - (otherGainDb + G_i), preserving exact TX feasible-curve slope.
        bool upstreamIip3Exceeded = false;
        double? minOip3Dbm = null;
        bool hasIp3Target = isTx ? targets.MinOip3Dbm.HasValue : targets.MinIip3Dbm.HasValue;

        double SolveMinOip3AtGain(double candidateGainDb, out bool otherAlreadyExceeded)
        {
            otherAlreadyExceeded = false;
            if (!hasIp3Target) return double.NaN;
            double effIip3TargetDbm = isTx
                ? targets.MinOip3Dbm!.Value - (otherGainDb + candidateGainDb)
                : targets.MinIip3Dbm!.Value;
            double targetIip3Mw = CascadeEngine.DbToLin(effIip3TargetDbm);
            double invTarget = 1.0 / Math.Max(targetIip3Mw, 1e-300);

            double otherCoherent = 0.0;
            double otherRssSq = 0.0;
            double gBefore = 1.0;
            for (int i = 0; i < eval.Stages.Count; i++)
            {
                double gi = i == idx ? CascadeEngine.DbToLin(candidateGainDb) : CascadeEngine.DbToLin(eval.Stages[i].StageGainDb);
                if (i != idx && eval.Stages[i].StageOip3Dbm is double o3)
                {
                    double iip3Mw = CascadeEngine.DbToLin(o3) / Math.Max(gi, 1e-300);
                    double term = gBefore / Math.Max(iip3Mw, 1e-300);
                    otherCoherent += term;
                    otherRssSq += term * term;
                }
                gBefore *= gi;
            }

            double maxTerm;
            if (cfg.Iip3Method == Iip3Method.CoherentVoltage)
            {
                maxTerm = invTarget - otherCoherent;
            }
            else
            {
                double remSq = invTarget * invTarget - otherRssSq;
                maxTerm = remSq > 0.0 ? Math.Sqrt(remSq) : -1.0;
            }
            if (maxTerm <= 1e-18)
            {
                otherAlreadyExceeded = true;
                return double.NaN;
            }
            // term_i = preGainLin / (OIP3_i / G_i) => OIP3_i = preGainLin * G_i / term_i
            double minOip3Mw = preGainLin * CascadeEngine.DbToLin(candidateGainDb) / maxTerm;
            return CascadeEngine.LinToDb(minOip3Mw);
        }

        if (hasIp3Target)
        {
            double solved = SolveMinOip3AtGain(sr.StageGainDb, out upstreamIip3Exceeded);
            if (double.IsFinite(solved)) minOip3Dbm = solved;
        }

        // 5. Monotonic binary search for MinAllowedOp1dbDbm
        // Freeze stage idx on a dedicated probe clone to its exact evaluated Gain/NF/OIP3 (removing FreqParamTable,
        // TempDrift, state deltas, filter OOB rejection, and S2P override for stage idx only) so the searched candOp1 is never masked.
        double? minOp1dbDbm = null;
        if (targets.MinOp1dbDbm is double targetOp1 && double.IsFinite(targetOp1) && !sr.Bypassed)
        {
            var probe = new ChainProject
            {
                Config = project.Config.Clone(),
                Stages = project.Stages.Select(s => s.Clone()).ToList(),
                States = project.States.Select(s => s.Clone()).ToList(),
                ActiveState = project.ActiveState
            };
            var probeStage = probe.Stages[idx];
            probeStage.FreqParamTable = null;
            probeStage.TempDrift = null;
            probeStage.FilterApplyOutOfBandRejection = false;
            probeStage.GainDb = sr.StageGainDb;
            probeStage.NfDb = sr.StageNfDb;
            probeStage.Oip3Dbm = sr.StageOip3Dbm;
            probeStage.Oip2Dbm = sr.StageOip2Dbm;
            if (probe.States.Count > 0)
            {
                int actIdx = Math.Clamp(probe.ActiveState, 0, probe.States.Count - 1);
                probe.States[actIdx].StageGainDeltas.Remove(probeStage.Id);
                probe.States[actIdx].StageNfDeltas.Remove(probeStage.Id);
            }
            IReadOnlyDictionary<string, Touchstone2Port>? probeS2p = s2pMap;
            if (s2pMap != null && s2pMap.ContainsKey(probeStage.Id))
            {
                var filteredS2p = new Dictionary<string, Touchstone2Port>(s2pMap);
                filteredS2p.Remove(probeStage.Id);
                probeS2p = filteredS2p;
            }

            double EvalSysOp1(double candOp1)
            {
                probeStage.Op1dbDbm = candOp1;
                var res = CascadeEngine.EvaluateChain(probe, probeS2p);
                return res.Summary.TotalOp1dbDbm ?? double.PositiveInfinity;
            }
            if (EvalSysOp1(80.0) >= targetOp1 - 1e-6)
            {
                double lo = -40.0, hi = 80.0;
                for (int it = 0; it < 30; it++)
                {
                    double mid = 0.5 * (lo + hi);
                    if (EvalSysOp1(mid) >= targetOp1) hi = mid;
                    else lo = mid;
                }
                minOp1dbDbm = hi;
            }
        }

        // 6. Generate 2D Feasible Region Curve (Gain vs MaxAllowedNF & MinAllowedOIP3)
        double gSpanLo = sr.Kind.IsPassive() ? Math.Min(sr.StageGainDb - 8.0, -15.0) : sr.StageGainDb - 12.0;
        double gSpanHi = sr.Kind.IsPassive() ? 0.0 : sr.StageGainDb + 12.0;
        if (minGainDb.HasValue) gSpanLo = Math.Min(gSpanLo, minGainDb.Value - 3.0);
        if (maxGainDb.HasValue) gSpanHi = Math.Max(gSpanHi, maxGainDb.Value + 3.0);
        if (sr.Kind.IsPassive()) gSpanHi = Math.Min(gSpanHi, 0.0);
        if (gSpanHi <= gSpanLo + 1.0) gSpanHi = gSpanLo + 10.0;

        const int curvePts = 41;
        var curve = new List<FeasibleCurvePoint>(curvePts);
        for (int k = 0; k < curvePts; k++)
        {
            double g = gSpanLo + (gSpanHi - gSpanLo) * k / (curvePts - 1);
            double? nfMax = null;
            if (targets.MaxNfDb is double tNf && double.IsFinite(tNf) && !upstreamNfExceeded)
            {
                double fTarget = CascadeEngine.DbToLin(tNf);
                double fMax = 1.0 + preGainLin * (fTarget - preNfLin) - (postNfLin - 1.0) / Math.Max(CascadeEngine.DbToLin(g), 1e-300);
                if (fMax >= 1.0) nfMax = CascadeEngine.LinToDb(fMax);
            }
            double? o3Min = null;
            if (hasIp3Target)
            {
                double sO3 = SolveMinOip3AtGain(g, out _);
                if (double.IsFinite(sO3)) o3Min = sO3;
            }
            curve.Add(new FeasibleCurvePoint { StageGainDb = g, MaxAllowedNfDb = nfMax, MinAllowedOip3Dbm = o3Min });
        }

        // 7. Current point feasibility & clear engineer diagnosis
        bool nfOk = !targets.MaxNfDb.HasValue || (!upstreamNfExceeded && maxNfDbAtCurrentGain.HasValue && sr.StageNfDb <= maxNfDbAtCurrentGain.Value + 1e-6);
        bool gOk = (!minGainDb.HasValue || sr.StageGainDb >= minGainDb.Value - 1e-6)
            && (!maxGainDb.HasValue || sr.StageGainDb <= maxGainDb.Value + 1e-6);
        bool ip3Ok = !hasIp3Target || (!upstreamIip3Exceeded && (!minOip3Dbm.HasValue || !sr.StageOip3Dbm.HasValue || sr.StageOip3Dbm.Value >= minOip3Dbm.Value - 1e-6));
        bool p1Ok = !minOp1dbDbm.HasValue || !sr.StageOp1dbDbm.HasValue || sr.StageOp1dbDbm.Value >= minOp1dbDbm.Value - 1e-6;
        bool currentFeasible = nfOk && gOk && ip3Ok && p1Ok;

        string diag = BuildDiagnosis(sr, upstreamNfExceeded, upstreamIip3Exceeded, maxNfDbAtCurrentGain, minGainDb, maxGainDb, minOip3Dbm, minOp1dbDbm, currentFeasible);

        return new StageInverseBudgetResult
        {
            StageIndex = idx,
            StageName = sr.Name,
            PartNumber = sr.PartNumber,
            Kind = sr.Kind,
            CurrentGainDb = sr.StageGainDb,
            CurrentNfDb = sr.StageNfDb,
            CurrentOip3Dbm = sr.StageOip3Dbm,
            CurrentOp1dbDbm = sr.StageOp1dbDbm,
            PreGainDb = preGainDb,
            PreNfDb = preNfDb,
            PostNfDb = postNfDb,
            MinAllowedGainDb = minGainDb,
            MaxAllowedGainDb = maxGainDb,
            MaxAllowedNfDb = maxNfDbAtCurrentGain,
            MinAllowedOip3Dbm = minOip3Dbm,
            MinAllowedOp1dbDbm = minOp1dbDbm,
            UpstreamNfAlreadyExceedsTarget = upstreamNfExceeded,
            UpstreamIip3AlreadyFailsTarget = upstreamIip3Exceeded,
            CurrentPointFeasible = currentFeasible,
            Diagnosis = diag,
            FeasibleCurve = curve
        };
    }

    private static string BuildDiagnosis(
        StageResult sr,
        bool upstreamNfExceeded,
        bool upstreamIip3Exceeded,
        double? maxNf,
        double? minG,
        double? maxG,
        double? minOip3,
        double? minOp1db,
        bool feasible)
    {
        if (upstreamNfExceeded)
            return Pick("前级累积噪声已超过系统 NF 门限，仅优化当前级无法达标，须先降低前级插损或提升前级增益。",
                "Upstream noise already exceeds system NF target; optimizing this stage alone cannot close budget — reduce upstream loss first.");
        if (upstreamIip3Exceeded)
            return Pick("其余级联非线性已耗尽系统 IIP3/OIP3 预算，仅提高当前级线性度无法达标，请优先排查后级混频/中放。",
                "Other stages already exhaust system IIP3/OIP3 budget; improving this stage alone is insufficient — check downstream mixer/IF linearity.");
        if (feasible)
            return Pick("当前器件工作点位于所有系统规格可行域内部，具备设计裕量。",
                "Current stage operating point lies inside the system feasible region with positive margin.");

        var issues = new List<string>();
        if (maxNf.HasValue && sr.StageNfDb > maxNf.Value)
            issues.Add(Pick($"NF 需 ≤ {maxNf.Value:F2} dB（当前 {sr.StageNfDb:F2}）", $"NF must be ≤ {maxNf.Value:F2} dB (now {sr.StageNfDb:F2})"));
        if (minG.HasValue && sr.StageGainDb < minG.Value)
            issues.Add(Pick($"增益需 ≥ {minG.Value:F2} dB（当前 {sr.StageGainDb:F2}）", $"Gain must be ≥ {minG.Value:F2} dB (now {sr.StageGainDb:F2})"));
        if (maxG.HasValue && sr.StageGainDb > maxG.Value)
            issues.Add(Pick($"增益需 ≤ {maxG.Value:F2} dB（当前 {sr.StageGainDb:F2}）", $"Gain must be ≤ {maxG.Value:F2} dB (now {sr.StageGainDb:F2})"));
        if (minOip3.HasValue && sr.StageOip3Dbm.HasValue && sr.StageOip3Dbm.Value < minOip3.Value)
            issues.Add(Pick($"OIP3 需 ≥ {minOip3.Value:F1} dBm（当前 {sr.StageOip3Dbm.Value:F1}）", $"OIP3 must be ≥ {minOip3.Value:F1} dBm (now {sr.StageOip3Dbm.Value:F1})"));
        if (minOp1db.HasValue && sr.StageOp1dbDbm.HasValue && sr.StageOp1dbDbm.Value < minOp1db.Value)
            issues.Add(Pick($"OP1dB 需 ≥ {minOp1db.Value:F1} dBm（当前 {sr.StageOp1dbDbm.Value:F1}）", $"OP1dB must be ≥ {minOp1db.Value:F1} dBm (now {sr.StageOp1dbDbm.Value:F1})"));
        return string.Join(" · ", issues);
    }

    public static List<SegmentBudgetRow> AllocateSegmentBudget(ChainProject project, EvaluationResult eval)
    {
        var blocks = CascadeEngine.BuildBriefBlocks(eval);
        var rows = new List<SegmentBudgetRow>(blocks.Count);
        int cursor = 0;
        for (int b = 0; b < blocks.Count; b++)
        {
            var blk = blocks[b];
            double nfImpact = 0.0, nfShare = 0.0, ip3Share = 0.0;
            bool hasAmp = false, hasMixer = blk.HasMixer;
            for (int k = 0; k < blk.StageCount && cursor + k < eval.Stages.Count; k++)
            {
                var sr = eval.Stages[cursor + k];
                nfImpact += sr.NfContributionDb;
                nfShare += sr.NfContributionPct;
                ip3Share += sr.Iip3ContributionPct;
                if (sr.Kind == StageKind.Amplifier && !sr.Bypassed) hasAmp = true;
            }
            cursor += blk.StageCount;

            // Canonical RF engineering segment budgets (TX PA output stages naturally dominate cascade nonlinearity)
            bool isTx = project.Config.Direction == ChainDirection.Transmit;
            double recNfMax = isTx ? 85.0 : (b == 0 ? 45.0 : (hasAmp && b <= 2 ? 55.0 : 25.0));
            double recIp3Max = isTx
                ? (b == blocks.Count - 1 ? 92.0 : (hasAmp ? 65.0 : 45.0))
                : (b == blocks.Count - 1 ? 65.0 : (hasMixer ? 50.0 : 35.0));
            bool overNf = !isTx && nfShare > recNfMax + 1e-6;
            bool overIp3 = ip3Share > recIp3Max + 1e-6;
            string guide = overNf && overIp3
                ? Pick("噪声与线性度占比同时偏高，建议拆分增益或更换高动态器件", "Both NF and IIP3 shares exceed guideline; rebalance gain or upgrade dynamic range")
                : overNf
                    ? Pick("该段噪声占比偏高，建议降低前级插损或选用更低 NF 器件", "High NF share; reduce pre-stage loss or pick lower-NF active stage")
                    : overIp3
                        ? Pick("该段三阶交调占比偏高，建议增加前级衰减或提升本段 OIP3", "High IIP3 share; back off preceding gain or increase stage OIP3")
                        : Pick("分配均衡，处于合理工程预算区间", "Balanced allocation within engineering guideline");

            rows.Add(new SegmentBudgetRow
            {
                SegmentName = blk.GroupName,
                StageCount = blk.StageCount,
                ActualGainDb = blk.BlockGainDb,
                ActualNfImpactDb = nfImpact,
                NfSharePct = nfShare,
                Iip3SharePct = ip3Share,
                RecommendedNfShareMaxPct = recNfMax,
                RecommendedIip3ShareMaxPct = recIp3Max,
                OverBudget = overNf || overIp3,
                Guidance = guide
            });
        }
        return rows;
    }
}
