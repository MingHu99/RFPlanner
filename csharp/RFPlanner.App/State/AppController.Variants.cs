using System.IO;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.State;

public sealed partial class AppController
{
    private ((ulong PRev, ulong SRev, int N, bool AllStates, bool AutoSfb) Key, ComplianceMatrixResult Res)? _complianceCache;
    public int VerifyCenterSubTab { get; set; } // 0 = Compliance Matrix, 1 = Variants & Baseline, 2 = Inverse Budget

    public ComplianceMatrixResult GetCachedComplianceMatrix(ComplianceMatrixConfig? config = null)
    {
        var cfg = config ?? new ComplianceMatrixConfig();
        var key = (ProjectRev, S2pRev, Math.Clamp(cfg.FreqSampleCount, 3, 25), cfg.IncludeAllStates, cfg.AutoTrackFilterBanks);
        if (_complianceCache is { } cached && cached.Key == key && (cfg.CustomTempsC == null || cfg.CustomTempsC.Count == 0))
            return cached.Res;
        var res = ComplianceMatrixEngine.Evaluate(Project, S2pMap, cfg);
        if (cfg.CustomTempsC == null || cfg.CustomTempsC.Count == 0)
            _complianceCache = (key, res);
        return res;
    }

    public void PinBaseline(string? name = null)
    {
        PushUndo();
        var eval = GetCachedEval();
        double? evmPct = null;
        if (eval.Stages.Count > 0)
        {
            var evmRes = EvmEngine.EvaluateLink(Project, eval, EvmConfig, S2pMap);
            if (double.IsFinite(evmRes.TotalEvmPct)) evmPct = evmRes.TotalEvmPct;
        }
        string label = string.IsNullOrWhiteSpace(name)
            ? Pick($"基线 ({Project.Config.Name})", $"Baseline ({Project.Config.Name})")
            : name.Trim();
        Project.Baseline = DesignBaselineSnapshot.FromEvaluation(eval, label, evmPct);
        SetStatus(Pick($"已钉选设计基线：{Project.Baseline.Name}", $"Pinned design baseline: {Project.Baseline.Name}"), StatusSeverity.Success);
        Notify();
    }

    public void ClearBaseline()
    {
        if (Project.Baseline == null) return;
        PushUndo();
        Project.Baseline = null;
        SetStatus(Pick("已清除设计基线对照", "Cleared design baseline"), StatusSeverity.Info);
        Notify();
    }

    public BaselineDeltaResult? GetBaselineDelta()
    {
        if (Project.Baseline == null) return null;
        var eval = GetCachedEval();
        double? evmPct = null;
        if (Project.Baseline.TotalEvmPct.HasValue && eval.Stages.Count > 0)
        {
            var evmRes = EvmEngine.EvaluateLink(Project, eval, EvmConfig, S2pMap);
            if (double.IsFinite(evmRes.TotalEvmPct)) evmPct = evmRes.TotalEvmPct;
        }
        return TradeStudyEngine.ComputeBaselineDelta(Project.Baseline, eval, evmPct);
    }

    public void SyncActiveVariantFromCurrent()
    {
        if (Project.Variants == null || Project.Variants.Count == 0) return;
        var cur = Project.Variants.FirstOrDefault(v => string.Equals(v.Id, Project.ActiveVariantId, StringComparison.Ordinal))
            ?? Project.Variants[0];
        Project.ActiveVariantId = cur.Id;
        cur.Config = Project.Config.Clone();
        cur.Stages = Project.Stages.Select(s => s.Clone()).ToList();
        cur.States = Project.States.Select(s => s.Clone()).ToList();
        cur.ActiveState = Project.ActiveState;
        cur.AnalysisSettings = Project.AnalysisSettings?.Clone();
    }

    public ProjectVariant CloneCurrentAsVariant(string? name = null, string notes = "")
    {
        PushUndo();
        Project.Variants ??= new List<ProjectVariant>();
        if (Project.Variants.Count == 0)
        {
            var first = ProjectVariant.FromProject(Project, Pick("方案 A（当前基准）", "Variant A (Base)"), "var-a");
            Project.Variants.Add(first);
            Project.ActiveVariantId = first.Id;
        }
        else
        {
            SyncActiveVariantFromCurrent();
        }

        if (Project.Variants.Count >= 6)
        {
            SetStatus(Pick("同一工程最多支持 6 套独立架构方案", "Maximum 6 variants per project"), StatusSeverity.Warning);
            Notify();
            return Project.Variants[^1];
        }

        char nextLetter = (char)('A' + Math.Min(Project.Variants.Count, 25));
        string vName = string.IsNullOrWhiteSpace(name)
            ? Pick($"方案 {nextLetter}", $"Variant {nextLetter}")
            : name.Trim();
        var created = ProjectVariant.FromProject(Project, vName, notes: notes);
        Project.Variants.Add(created);
        Project.ActiveVariantId = created.Id;
        SetStatus(Pick($"已新建并切换到架构方案：{created.Name}", $"Created & switched to variant: {created.Name}"), StatusSeverity.Success);
        Notify();
        return created;
    }

    public bool SwitchVariant(string variantId)
    {
        if (Project.Variants == null || Project.Variants.Count == 0) return false;
        if (string.Equals(Project.ActiveVariantId, variantId, StringComparison.Ordinal)) return true;
        var target = Project.Variants.FirstOrDefault(v => string.Equals(v.Id, variantId, StringComparison.Ordinal));
        if (target == null) return false;

        PushUndo();
        SyncActiveVariantFromCurrent();

        Project.Config = target.Config.Clone();
        Project.Stages = target.Stages.Select(s => s.Clone()).ToList();
        Project.States = target.States.Select(s => s.Clone()).ToList();
        Project.ActiveState = Math.Clamp(target.ActiveState, 0, Math.Max(Project.States.Count - 1, 0));
        Project.AnalysisSettings = target.AnalysisSettings?.Clone();
        Project.ActiveVariantId = target.Id;
        SelectedStageIndex = Math.Clamp(SelectedStageIndex, 0, Math.Max(Project.Stages.Count - 1, 0));
        ReloadProjectS2pFiles();
        SetStatus(Pick($"已切换至架构方案：{target.Name}", $"Switched to variant: {target.Name}"), StatusSeverity.Success);
        Notify();
        return true;
    }

    public bool RenameVariant(string variantId, string newName)
    {
        if (Project.Variants == null || string.IsNullOrWhiteSpace(newName)) return false;
        var target = Project.Variants.FirstOrDefault(v => string.Equals(v.Id, variantId, StringComparison.Ordinal));
        if (target == null) return false;
        PushUndo();
        target.Name = newName.Trim();
        SetStatus(Pick($"已重命名方案为「{target.Name}」", $"Renamed variant to \"{target.Name}\""), StatusSeverity.Info);
        Notify();
        return true;
    }

    public bool DeleteVariant(string variantId)
    {
        if (Project.Variants == null || Project.Variants.Count <= 1) return false;
        int idx = Project.Variants.FindIndex(v => string.Equals(v.Id, variantId, StringComparison.Ordinal));
        if (idx < 0) return false;

        PushUndo();
        bool wasActive = string.Equals(Project.ActiveVariantId, variantId, StringComparison.Ordinal);
        string removedName = Project.Variants[idx].Name;
        Project.Variants.RemoveAt(idx);
        if (wasActive)
        {
            var next = Project.Variants[Math.Clamp(idx, 0, Project.Variants.Count - 1)];
            Project.Config = next.Config.Clone();
            Project.Stages = next.Stages.Select(s => s.Clone()).ToList();
            Project.States = next.States.Select(s => s.Clone()).ToList();
            Project.ActiveState = Math.Clamp(next.ActiveState, 0, Math.Max(Project.States.Count - 1, 0));
            Project.AnalysisSettings = next.AnalysisSettings?.Clone();
            Project.ActiveVariantId = next.Id;
            ReloadProjectS2pFiles();
        }
        SetStatus(Pick($"已删除方案：{removedName}", $"Deleted variant: {removedName}"), StatusSeverity.Info);
        Notify();
        return true;
    }

    public TradeStudyResult EvaluateTradeStudy(TradeStudyWeights? weights = null)
    {
        SyncActiveVariantFromCurrent();
        return TradeStudyEngine.CompareVariants(Project, ResolveS2pMapForVariantProject, weights);
    }

    private IReadOnlyDictionary<string, Touchstone2Port> ResolveS2pMapForVariantProject(ChainProject variantProject)
    {
        string? baseDir = !string.IsNullOrWhiteSpace(CurrentFilePath) ? Path.GetDirectoryName(CurrentFilePath) : null;
        var (resolved, _, _) = ProjectStorage.ResolveProjectS2pMap(variantProject, baseDir);
        if (S2pMap.Count == 0)
            return resolved;
        // Fallback to active in-memory S2pMap ONLY if this variant stage has the exact same S2P identity
        // (S2pPath & S2pEmbeddedText) as the active project's stage, preventing cross-variant S2P contamination
        // when two variants share a Stage.Id with different parts/S2P files.
        var activeById = Project.Stages.ToDictionary(s => s.Id, StringComparer.Ordinal);
        foreach (var st in variantProject.Stages)
        {
            if (resolved.ContainsKey(st.Id)) continue;
            if (S2pMap.TryGetValue(st.Id, out var ts)
                && activeById.TryGetValue(st.Id, out var actSt)
                && string.Equals(st.S2pPath, actSt.S2pPath, StringComparison.Ordinal)
                && string.Equals(st.S2pEmbeddedText, actSt.S2pEmbeddedText, StringComparison.Ordinal))
            {
                resolved[st.Id] = ts;
            }
        }
        return resolved;
    }

    public void JumpToComplianceCorner(int stateIndex, double tempC, double inputFreqMhz)
    {
        PushUndo();
        if (Project.States.Count > 0)
        {
            int idx = Math.Clamp(stateIndex, 0, Project.States.Count - 1);
            Project.ActiveState = idx;
            if (idx == 0)
            {
                Project.Config.CenterFreqMhz = inputFreqMhz;
                Project.Config.TemperatureK = Math.Max(tempC + 273.15, 1.0);
                Project.States[0].CenterFreqMhz = null;
                Project.States[0].TemperatureK = null;
            }
            else
            {
                Project.States[idx].CenterFreqMhz = inputFreqMhz;
                Project.States[idx].TemperatureK = Math.Max(tempC + 273.15, 1.0);
            }
        }
        else
        {
            Project.Config.CenterFreqMhz = inputFreqMhz;
            Project.Config.TemperatureK = Math.Max(tempC + 273.15, 1.0);
        }
        ActiveNav = NavSection.Cascade;
        SetStatus(Pick(
            $"已定位到角点：{CascadeEngine.FormatFreq(inputFreqMhz)} · {tempC:0}°C（可在级联页排查瓶颈）",
            $"Jumped to corner: {CascadeEngine.FormatFreq(inputFreqMhz)} · {tempC:0}°C"), StatusSeverity.Warning);
        Notify();
    }

    private void ReloadProjectS2pFiles()
    {
        S2pMap.Clear();
        string? baseDir = !string.IsNullOrWhiteSpace(CurrentFilePath) ? Path.GetDirectoryName(CurrentFilePath) : null;
        // Delegate to ProjectStorage.ResolveProjectS2pMap so disk-first / embedded-fallback priority
        // stays 100% consistent with project open/reload semantics.
        var (resolved, _, _) = ProjectStorage.ResolveProjectS2pMap(Project, baseDir);
        foreach (var kv in resolved)
            S2pMap[kv.Key] = kv.Value;
        S2pRev++;
    }
}
