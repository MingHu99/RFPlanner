using System.IO;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.State;

public sealed partial class AppController
{
    private ((ulong PRev, ulong SRev, int N, bool AllStates, bool AutoSfb, UiLanguage Lang) Key, ComplianceMatrixResult Res)? _complianceCache;
    private ((ulong PRev, ulong SRev, UiLanguage Lang) Key, TradeStudyResult Res)? _tradeStudyCache;
    public int VerifyCenterSubTab { get; set; } // 0 = Compliance Matrix, 1 = Variants & Baseline, 2 = Inverse Budget

    // Saved snapshot before JumpToComplianceCorner so users can restore their nominal operating point in 1 click
    private (int ActiveState, double ConfigFreqMhz, double ConfigTempK, int? StateIdx, double? StateFreqMhz, double? StateTempK, Dictionary<string, int>? SfbOverrides)? _preJumpCorner;
    public bool HasPreJumpCorner => _preJumpCorner.HasValue;

    public ComplianceMatrixResult GetCachedComplianceMatrix(ComplianceMatrixConfig? config = null)
    {
        var cfg = config ?? new ComplianceMatrixConfig();
        var key = (ProjectRev, S2pRev, Math.Clamp(cfg.FreqSampleCount, 3, 25), cfg.IncludeAllStates, cfg.AutoTrackFilterBanks, Current);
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
            var evmRes = AnalyzeModulationEvm(eval);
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

    public BaselineDeltaResult? GetBaselineDelta(bool includeEvm = true)
    {
        if (Project.Baseline == null) return null;
        var eval = GetCachedEval();
        double? evmPct = null;
        if (includeEvm && Project.Baseline.TotalEvmPct.HasValue && eval.Stages.Count > 0)
        {
            var evmRes = AnalyzeModulationEvm(eval);
            if (double.IsFinite(evmRes.TotalEvmPct)) evmPct = evmRes.TotalEvmPct;
        }
        return TradeStudyEngine.ComputeBaselineDelta(Project.Baseline, eval, evmPct);
    }

    public void SyncActiveVariantFromCurrent()
    {
        if (Project.Variants == null || Project.Variants.Count == 0) return;
        SyncPhaseNoiseProfilesToChain();
        CaptureProjectAnalysisSettings();
        var cur = Project.Variants.FirstOrDefault(v => string.Equals(v.Id, Project.ActiveVariantId, StringComparison.Ordinal))
            ?? Project.Variants[0];
        Project.ActiveVariantId = cur.Id;
        cur.Config = Project.Config.Clone();
        cur.Stages = Project.Stages.Select(s => s.Clone()).ToList();
        cur.States = Project.States.Select(s => s.Clone()).ToList();
        cur.ActiveState = Project.ActiveState;
        cur.AnalysisSettings = Project.AnalysisSettings?.Clone();
        cur.PhaseNoiseProfiles = Project.PhaseNoiseProfiles?.Where(p => p != null).Select(p => p.Clone()).ToList();
    }

    public ProjectVariant CloneCurrentAsVariant(string? name = null, string notes = "")
    {
        PushUndo();
        SyncPhaseNoiseProfilesToChain();
        CaptureProjectAnalysisSettings();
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
        _tradeStudyCache = null;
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
        ApplyVariantToActiveProject(target);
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
        _tradeStudyCache = null;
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
            ApplyVariantToActiveProject(next);
        }
        else
        {
            _tradeStudyCache = null;
        }
        SetStatus(Pick($"已删除方案：{removedName}", $"Deleted variant: {removedName}"), StatusSeverity.Info);
        Notify();
        return true;
    }

    private void ApplyVariantToActiveProject(ProjectVariant target)
    {
        Project.Config = target.Config.Clone();
        Project.Stages = target.Stages.Select(s => s.Clone()).ToList();
        Project.States = target.States.Select(s => s.Clone()).ToList();
        Project.ActiveState = Math.Clamp(target.ActiveState, 0, Math.Max(Project.States.Count - 1, 0));
        Project.AnalysisSettings = target.AnalysisSettings?.Clone();
        Project.PhaseNoiseProfiles = target.PhaseNoiseProfiles?.Where(p => p != null).Select(p => p.Clone()).ToList();
        Project.ActiveVariantId = target.Id;
        SelectedStageIndex = Math.Clamp(SelectedStageIndex, 0, Math.Max(Project.Stages.Count - 1, 0));
        _preJumpCorner = null;
        _tradeStudyCache = null;
        ReloadProjectS2pFiles();
        PruneOrphanPhaseNoiseProfiles();
        RestoreProjectAnalysisSettings();
        PushCalloutsToCharts();
        SyncSpurFromActiveMixer();
        SyncSParamSegmentDefaults(0);
    }

    public TradeStudyResult EvaluateTradeStudy(TradeStudyWeights? weights = null)
    {
        var key = (ProjectRev, S2pRev, Current);
        if (_tradeStudyCache is { } cached && cached.Key == key)
        {
            TradeStudyEngine.ApplyScores(cached.Res, weights);
            return cached.Res;
        }
        SyncActiveVariantFromCurrent();
        var res = TradeStudyEngine.CompareVariants(Project, ResolveS2pMapForVariantProject, weights);
        _tradeStudyCache = (key, res);
        return res;
    }

    public Task<TradeStudyResult> EvaluateTradeStudyAsync(TradeStudyWeights? weights = null)
    {
        var key = (ProjectRev, S2pRev, Current);
        if (_tradeStudyCache is { } cached && cached.Key == key)
        {
            TradeStudyEngine.ApplyScores(cached.Res, weights);
            return Task.FromResult(cached.Res);
        }
        SyncActiveVariantFromCurrent();
        var projSnap = Project.Clone();
        var s2pSnap = new Dictionary<string, Touchstone2Port>(S2pMap, StringComparer.Ordinal);
        string? baseDir = !string.IsNullOrWhiteSpace(CurrentFilePath) ? Path.GetDirectoryName(CurrentFilePath) : null;
        var wSnap = weights;
        return Task.Run(() =>
        {
            var res = TradeStudyEngine.CompareVariants(
                projSnap,
                vp => ResolveS2pMapForSnapshot(projSnap, vp, s2pSnap, baseDir),
                wSnap);
            return res;
        }).ContinueWith(t =>
        {
            var res = t.Result;
            if (ProjectRev == key.ProjectRev && S2pRev == key.S2pRev && Current == key.Current)
                _tradeStudyCache = (key, res);
            return res;
        }, TaskScheduler.Default);
    }

    private IReadOnlyDictionary<string, Touchstone2Port> ResolveS2pMapForVariantProject(ChainProject variantProject)
    {
        string? baseDir = !string.IsNullOrWhiteSpace(CurrentFilePath) ? Path.GetDirectoryName(CurrentFilePath) : null;
        return ResolveS2pMapForSnapshot(Project, variantProject, S2pMap, baseDir);
    }

    private static IReadOnlyDictionary<string, Touchstone2Port> ResolveS2pMapForSnapshot(
        ChainProject activeProj,
        ChainProject variantProject,
        IReadOnlyDictionary<string, Touchstone2Port> activeS2p,
        string? baseDir)
    {
        var (resolved, _, _) = ProjectStorage.ResolveProjectS2pMap(variantProject, baseDir);
        if (activeS2p.Count == 0)
            return resolved;
        var activeById = activeProj.Stages.ToDictionary(s => s.Id, StringComparer.Ordinal);
        foreach (var st in variantProject.Stages)
        {
            if (resolved.ContainsKey(st.Id)) continue;
            if (activeS2p.TryGetValue(st.Id, out var ts)
                && activeById.TryGetValue(st.Id, out var actSt)
                && string.Equals(st.S2pPath, actSt.S2pPath, StringComparison.Ordinal)
                && string.Equals(st.S2pEmbeddedText, actSt.S2pEmbeddedText, StringComparison.Ordinal))
            {
                resolved[st.Id] = ts;
            }
        }
        return resolved;
    }

    public void JumpToComplianceCorner(int stateIndex, double tempC, double inputFreqMhz, bool autoTrackFilterBanks = true)
    {
        // Preserve original pre-jump operating point so the user can restore without digging through Undo history
        if (!_preJumpCorner.HasValue)
        {
            int curIdx = Project.States.Count > 0 ? Math.Clamp(Project.ActiveState, 0, Project.States.Count - 1) : -1;
            _preJumpCorner = (
                Project.ActiveState,
                Project.Config.CenterFreqMhz,
                Project.Config.TemperatureK,
                curIdx >= 0 ? curIdx : null,
                curIdx >= 0 ? Project.States[curIdx].CenterFreqMhz : null,
                curIdx >= 0 ? Project.States[curIdx].TemperatureK : null,
                curIdx >= 0 ? new Dictionary<string, int>(Project.States[curIdx].StageChannelOverrides) : null);
        }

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
            if (autoTrackFilterBanks)
            {
                foreach (var st in Project.Stages)
                {
                    if (st.Kind == StageKind.SwitchFilterBank && st.FilterBank != null)
                        Project.States[idx].StageChannelOverrides.Remove(st.Id);
                }
            }
        }
        else
        {
            Project.Config.CenterFreqMhz = inputFreqMhz;
            Project.Config.TemperatureK = Math.Max(tempC + 273.15, 1.0);
        }
        if (autoTrackFilterBanks)
        {
            foreach (var st in Project.Stages)
            {
                if (st.Kind == StageKind.SwitchFilterBank && st.FilterBank != null)
                    st.FilterBank.AutoSelectByFreq = true;
            }
        }
        ActiveNav = NavSection.Cascade;
        SetStatus(Pick(
            $"已定位到角点：{CascadeEngine.FormatFreq(inputFreqMhz)} · {tempC:0}°C（按 Ctrl+Z 或点击恢复可返回原工作点）",
            $"Jumped to corner: {CascadeEngine.FormatFreq(inputFreqMhz)} · {tempC:0}°C (Ctrl+Z or Restore to return)"), StatusSeverity.Warning);
        Notify();
    }

    public bool RestorePreJumpCorner()
    {
        if (!_preJumpCorner.HasValue) return false;
        var saved = _preJumpCorner.Value;
        _preJumpCorner = null;
        PushUndo();
        Project.Config.CenterFreqMhz = saved.ConfigFreqMhz;
        Project.Config.TemperatureK = saved.ConfigTempK;
        if (saved.StateIdx is int sIdx && sIdx >= 0 && sIdx < Project.States.Count)
        {
            Project.ActiveState = Math.Clamp(saved.ActiveState, 0, Project.States.Count - 1);
            Project.States[sIdx].CenterFreqMhz = saved.StateFreqMhz;
            Project.States[sIdx].TemperatureK = saved.StateTempK;
            if (saved.SfbOverrides != null)
                Project.States[sIdx].StageChannelOverrides = new Dictionary<string, int>(saved.SfbOverrides);
        }
        SetStatus(Pick("已恢复跳转前的标称工作点", "Restored pre-jump operating point"), StatusSeverity.Info);
        Notify();
        return true;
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
