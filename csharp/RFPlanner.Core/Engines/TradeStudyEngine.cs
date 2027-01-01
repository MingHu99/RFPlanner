using System.Globalization;
using System.Text;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public sealed class BaselineDeltaResult
{
    public string BaselineName { get; init; } = "";
    public double DeltaGainDb { get; init; }
    public double DeltaNfDb { get; init; }
    public double? DeltaIip3Db { get; init; }
    public double? DeltaOip3Db { get; init; }
    public double? DeltaOp1dbDb { get; init; }
    public double DeltaPoutDb { get; init; }
    public double DeltaDcPowerW { get; init; }
    public double DeltaBomCost { get; init; }
    public double? DeltaEvmPct { get; init; }
    public int DeltaStageCount { get; init; }
}

public sealed class VariantTradeStudyRow
{
    public string VariantId { get; init; } = "";
    public string Name { get; init; } = "";
    public string Notes { get; init; } = "";
    public bool IsActive { get; init; }
    public ChainDirection Direction { get; init; }
    public int StageCount { get; init; }
    public int MixerCount { get; init; }
    public double TotalGainDb { get; init; }
    public double TotalNfDb { get; init; }
    public double? TotalIip3Dbm { get; init; }
    public double? TotalOip3Dbm { get; init; }
    public double? TotalOp1dbDbm { get; init; }
    public double? SfdrDb { get; init; }
    public double OutputPowerDbm { get; init; }
    public double? TotalEvmPct { get; init; }
    public double? WorstSpurDbc { get; init; }
    public double CompliancePassRatePct { get; init; }
    public double WorstCornerMarginDb { get; init; }
    public bool CompliancePassed { get; init; }
    public double TotalDcPowerW { get; init; }
    public double TotalBomCost { get; init; }
    public double MaturityPct { get; init; }
    public double CompositeScore { get; set; }
}

public sealed class TradeStudyWeights
{
    public double RfPerfWeight { get; set; } = 0.45;
    public double ComplianceWeight { get; set; } = 0.35;
    public double SwapcWeight { get; set; } = 0.20;
}

public sealed class TradeStudyResult
{
    public List<VariantTradeStudyRow> Rows { get; init; } = new();
    public string? RecommendedVariantId { get; set; }
    public string SummaryNote { get; set; } = "";
}

/// <summary>
/// Computes real-time Baseline Diffs and side-by-side Multi-Architecture Variant Trade Studies.
/// </summary>
public static class TradeStudyEngine
{
    public static BaselineDeltaResult ComputeBaselineDelta(
        DesignBaselineSnapshot baseline,
        EvaluationResult current,
        double? currentEvmPct = null)
    {
        var s = current.Summary;
        return new BaselineDeltaResult
        {
            BaselineName = baseline.Name,
            DeltaGainDb = s.TotalGainDb - baseline.TotalGainDb,
            DeltaNfDb = s.TotalNfDb - baseline.TotalNfDb,
            DeltaIip3Db = s.TotalIip3Dbm.HasValue && baseline.TotalIip3Dbm.HasValue
                ? s.TotalIip3Dbm.Value - baseline.TotalIip3Dbm.Value : null,
            DeltaOip3Db = s.TotalOip3Dbm.HasValue && baseline.TotalOip3Dbm.HasValue
                ? s.TotalOip3Dbm.Value - baseline.TotalOip3Dbm.Value : null,
            DeltaOp1dbDb = s.TotalOp1dbDbm.HasValue && baseline.TotalOp1dbDbm.HasValue
                ? s.TotalOp1dbDbm.Value - baseline.TotalOp1dbDbm.Value : null,
            DeltaPoutDb = s.OutputPowerDbm - baseline.OutputPowerDbm,
            DeltaDcPowerW = s.TotalDcPowerW - baseline.TotalDcPowerW,
            DeltaBomCost = s.TotalBomCost - baseline.TotalBomCost,
            DeltaEvmPct = currentEvmPct.HasValue && baseline.TotalEvmPct.HasValue
                ? currentEvmPct.Value - baseline.TotalEvmPct.Value : null,
            DeltaStageCount = current.Stages.Count - baseline.StageCount
        };
    }

    public static TradeStudyResult CompareVariants(
        ChainProject project,
        Func<ChainProject, IReadOnlyDictionary<string, Touchstone2Port>?>? s2pResolver = null,
        TradeStudyWeights? weights = null)
    {
        var w = weights ?? new TradeStudyWeights();
        var variants = project.Variants != null && project.Variants.Count > 0
            ? project.Variants
            : new List<ProjectVariant>
            {
                ProjectVariant.FromProject(project, string.IsNullOrWhiteSpace(project.Config.Name) ? Pick("当前方案", "Current") : project.Config.Name, "active")
            };

        var rows = new List<VariantTradeStudyRow>(variants.Count);
        var matrixCfg = new ComplianceMatrixConfig { FreqSampleCount = 5, IncludeAllStates = true };

        foreach (var v in variants)
        {
            bool isActive = string.Equals(v.Id, project.ActiveVariantId, StringComparison.Ordinal)
                || (project.Variants == null || project.Variants.Count == 0);
            var subProj = isActive ? project.Clone() : v.ToStandaloneProject();
            var s2pMap = s2pResolver != null
                ? s2pResolver(subProj)
                : ProjectStorage.ResolveProjectS2pMap(subProj).Map;
            var eval = CascadeEngine.EvaluateChain(subProj, s2pMap);
            var sum = eval.Summary;

            var comp = ComplianceMatrixEngine.Evaluate(subProj, s2pMap, matrixCfg);
            var spur = CascadeEngine.ComputeWorstChainSpurDbc(subProj, eval, Math.Clamp(subProj.AnalysisSettings?.SpurMaxOrder ?? 7, 3, 9), subProj.Config.TargetMaxSpurDbc);
            double? evmPct = null;
            if (subProj.AnalysisSettings?.ModulationEvm != null)
            {
                var evm = EvmEngine.EvaluateLink(subProj, eval, subProj.AnalysisSettings.ModulationEvm, s2pMap, subProj.PhaseNoiseProfiles);
                if (double.IsFinite(evm.TotalEvmPct)) evmPct = evm.TotalEvmPct;
            }

            // Include constrained flatness checks in compliance pass rate & worst margin so a flatness failure never reads 100% pass.
            int checkedFlatTotal = 0, checkedFlatPass = 0;
            double worstCornerMargin = comp.GlobalWorstCell?.WorstMarginDb ?? 0.0;
            foreach (var fr in comp.FlatnessRows)
            {
                if (!fr.LimitDb.HasValue) continue;
                checkedFlatTotal++;
                if (fr.Passed) checkedFlatPass++;
                double fm = fr.LimitDb.Value - fr.FlatnessDb;
                if (fm < worstCornerMargin) worstCornerMargin = fm;
            }
            int totalChecks = comp.TotalCorners + checkedFlatTotal;
            int totalPasses = (comp.PassCount + comp.TightCount) + checkedFlatPass;
            double combinedPassRate = totalChecks > 0 ? 100.0 * totalPasses / totalChecks : 100.0;

            rows.Add(new VariantTradeStudyRow
            {
                VariantId = v.Id,
                Name = v.Name,
                Notes = v.Notes,
                IsActive = isActive,
                Direction = sum.Direction,
                StageCount = eval.Stages.Count,
                MixerCount = subProj.Stages.Count(s => s.Mixer != null && !s.Bypassed),
                TotalGainDb = sum.TotalGainDb,
                TotalNfDb = sum.TotalNfDb,
                TotalIip3Dbm = sum.TotalIip3Dbm,
                TotalOip3Dbm = sum.TotalOip3Dbm,
                TotalOp1dbDbm = sum.TotalOp1dbDbm,
                SfdrDb = sum.SfdrDb,
                OutputPowerDbm = sum.OutputPowerDbm,
                TotalEvmPct = evmPct,
                WorstSpurDbc = spur.HasActiveMixer ? spur.WorstInBandDbc : null,
                CompliancePassRatePct = combinedPassRate,
                WorstCornerMarginDb = worstCornerMargin,
                CompliancePassed = comp.OverallPassed,
                TotalDcPowerW = sum.TotalDcPowerW,
                TotalBomCost = sum.TotalBomCost,
                MaturityPct = sum.MaturityPct
            });
        }

        var result = new TradeStudyResult { Rows = rows };
        ApplyScores(result, w);
        return result;
    }

    /// <summary>Re-scores an existing TradeStudyResult in O(V) when the user switches weight presets without re-running compliance sweeps.</summary>
    public static void ApplyScores(TradeStudyResult result, TradeStudyWeights? weights = null)
    {
        var w = weights ?? new TradeStudyWeights();
        ScoreVariants(result.Rows, w);
        var best = result.Rows.OrderByDescending(r => r.CompositeScore).FirstOrDefault();
        result.RecommendedVariantId = best?.VariantId;
        if (best == null)
        {
            result.SummaryNote = "";
            return;
        }
        if (best.Direction == ChainDirection.Transmit)
        {
            string oip3Text = best.TotalOip3Dbm.HasValue ? $" · OIP3 {best.TotalOip3Dbm.Value:+0.0;-0.0;0.0} dBm" : "";
            result.SummaryNote = Pick(
                $"综合推荐：{best.Name}（评分 {best.CompositeScore:F1}/100 · 全角点通过率 {best.CompliancePassRatePct:F0}% · Pout {best.OutputPowerDbm:+0.0;-0.0;0.0} dBm{oip3Text}）",
                $"Recommended: {best.Name} (Score {best.CompositeScore:F1}/100 · Corner Pass {best.CompliancePassRatePct:F0}% · Pout {best.OutputPowerDbm:+0.0;-0.0;0.0} dBm{oip3Text})");
        }
        else
        {
            result.SummaryNote = Pick(
                $"综合推荐：{best.Name}（评分 {best.CompositeScore:F1}/100 · 全角点通过率 {best.CompliancePassRatePct:F0}% · NF {best.TotalNfDb:F2} dB）",
                $"Recommended: {best.Name} (Score {best.CompositeScore:F1}/100 · Corner Pass {best.CompliancePassRatePct:F0}% · NF {best.TotalNfDb:F2} dB)");
        }
    }

    private static void ScoreVariants(List<VariantTradeStudyRow> rows, TradeStudyWeights w)
    {
        if (rows.Count == 0) return;
        double sumW = Math.Max(w.RfPerfWeight + w.ComplianceWeight + w.SwapcWeight, 1e-6);
        double wRf = w.RfPerfWeight / sumW;
        double wComp = w.ComplianceWeight / sumW;
        double wSwap = w.SwapcWeight / sumW;

        static double NormHigher(double val, double min, double max) =>
            max - min > 1e-6 ? Math.Clamp((val - min) / (max - min), 0.0, 1.0) : 0.75;
        static double NormLower(double val, double min, double max) =>
            max - min > 1e-6 ? Math.Clamp((max - val) / (max - min), 0.0, 1.0) : 0.75;

        bool isTx = rows.All(r => r.Direction == ChainDirection.Transmit);
        double nfMin = rows.Min(r => r.TotalNfDb), nfMax = rows.Max(r => r.TotalNfDb);
        double ipMin = rows.Min(r => isTx ? (r.TotalOip3Dbm ?? 0.0) : (r.TotalIip3Dbm ?? r.TotalOip3Dbm ?? 0.0));
        double ipMax = rows.Max(r => isTx ? (r.TotalOip3Dbm ?? 0.0) : (r.TotalIip3Dbm ?? r.TotalOip3Dbm ?? 0.0));
        double poutMin = rows.Min(r => r.OutputPowerDbm), poutMax = rows.Max(r => r.OutputPowerDbm);
        double op1Min = rows.Min(r => r.TotalOp1dbDbm ?? r.OutputPowerDbm), op1Max = rows.Max(r => r.TotalOp1dbDbm ?? r.OutputPowerDbm);
        double dcMin = rows.Min(r => r.TotalDcPowerW), dcMax = rows.Max(r => r.TotalDcPowerW);
        double bomMin = rows.Min(r => r.TotalBomCost), bomMax = rows.Max(r => r.TotalBomCost);

        foreach (var r in rows)
        {
            double rfScore;
            if (isTx)
            {
                double oip3Score = NormHigher(r.TotalOip3Dbm ?? 0.0, ipMin, ipMax);
                double poutScore = NormHigher(r.OutputPowerDbm, poutMin, poutMax);
                double op1Score = NormHigher(r.TotalOp1dbDbm ?? r.OutputPowerDbm, op1Min, op1Max);
                rfScore = 0.35 * oip3Score + 0.35 * poutScore + 0.30 * op1Score;
            }
            else
            {
                double nfScore = NormLower(r.TotalNfDb, nfMin, nfMax);
                double ipScore = NormHigher(r.TotalIip3Dbm ?? r.TotalOip3Dbm ?? 0.0, ipMin, ipMax);
                rfScore = 0.55 * nfScore + 0.45 * ipScore;
            }

            double marginBonus = Math.Clamp((r.WorstCornerMarginDb + 5.0) / 15.0, 0.0, 1.0);
            double compScore = 0.70 * (r.CompliancePassRatePct / 100.0) + 0.30 * marginBonus;

            double dcScore = NormLower(r.TotalDcPowerW, dcMin, dcMax);
            double bomScore = NormLower(r.TotalBomCost, bomMin, bomMax);
            double swapScore = 0.50 * dcScore + 0.50 * bomScore;

            r.CompositeScore = Math.Round((wRf * rfScore + wComp * compScore + wSwap * swapScore) * 100.0, 1);
        }
    }

    public static string BuildTradeStudyHtmlTable(TradeStudyResult result)
    {
        var inv = CultureInfo.InvariantCulture;
        static string Esc(string? s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        var sb = new StringBuilder();
        sb.Append(Pick(
            "<table><thead><tr><th>方案名称</th><th>级数/混频</th><th>总增益 (dB)</th><th>NF (dB)</th><th>IIP3 / OIP3 (dBm)</th><th>OP1dB (dBm)</th><th>全角点通过率</th><th>最差裕量</th><th>直流功耗 (W)</th><th>BOM 成本</th><th>成熟度</th><th>综合评分</th></tr></thead><tbody>",
            "<table><thead><tr><th>Variant</th><th>Stages/Mix</th><th>Gain (dB)</th><th>NF (dB)</th><th>IIP3 / OIP3 (dBm)</th><th>OP1dB (dBm)</th><th>Corner Pass</th><th>Worst Margin</th><th>DC (W)</th><th>BOM Cost</th><th>Maturity</th><th>Score</th></tr></thead><tbody>"));
        foreach (var r in result.Rows)
        {
            string ipStr = r.Direction == ChainDirection.Transmit
                ? (r.TotalOip3Dbm.HasValue ? r.TotalOip3Dbm.Value.ToString("+0.0;-0.0;0.0", inv) : "—")
                : (r.TotalIip3Dbm.HasValue ? r.TotalIip3Dbm.Value.ToString("+0.0;-0.0;0.0", inv) : "—");
            string p1Str = r.TotalOp1dbDbm.HasValue ? r.TotalOp1dbDbm.Value.ToString("+0.0;-0.0;0.0", inv) : "—";
            string mStr = double.IsFinite(r.WorstCornerMarginDb) ? r.WorstCornerMarginDb.ToString("+0.00;-0.00;0.00", inv) + " dB" : "—";
            string star = r.VariantId == result.RecommendedVariantId ? " ★" : "";
            sb.AppendFormat(inv,
                "<tr><td><b>{0}{1}</b></td><td>{2}/{3}</td><td>{4:+0.00;-0.00;0.00}</td><td>{5:F2}</td><td>{6}</td><td>{7}</td><td>{8:F0}%</td><td>{9}</td><td>{10:F2}</td><td>{11:F1}</td><td>{12:F0}%</td><td><b>{13:F1}</b></td></tr>",
                Esc(r.Name), star, r.StageCount, r.MixerCount, r.TotalGainDb, r.TotalNfDb,
                ipStr, p1Str, r.CompliancePassRatePct, mStr, r.TotalDcPowerW, r.TotalBomCost, r.MaturityPct, r.CompositeScore);
        }
        sb.Append("</tbody></table>");
        return sb.ToString();
    }
}
