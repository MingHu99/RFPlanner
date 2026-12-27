using System.Globalization;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.State;

/// <summary>
/// Operating states management and cross-module analysis synchronization (Spur, S-Param, Monte Carlo).
/// </summary>
public sealed partial class AppController
{
    public const int RequirementsPreset = 4;

    public void LoadPreset(int idx)
    {
        ActivePresetIndex = idx;
        CurrentFilePath = null;
        _undoStack.Clear();
        _redoStack.Clear();
        _undoSeqs.Clear();
        _redoSeqs.Clear();
        _coalesceKey = null;
        S2pMap.Clear();
        S2pRev++;

        Project = idx switch
        {
            0 => Presets.DualConversion20StageRx(),
            1 => Presets.DualConversionTx(),
            2 => Presets.LimiterLnaFrontEnd(),
            RequirementsPreset => Presets.BlankChain(includeAmplifier: false),
            5 => Presets.Broadband2To18GHzRx(),
            6 => Presets.RfFrontendMatrix(),
            7 => Presets.Broadband2To18GHzTx(),
            _ => Presets.BlankChain()
        };
        if (idx is 3 or RequirementsPreset) ActivePresetIndex = null;
        if (idx == RequirementsPreset) ActiveNav = NavSection.FreqPlan;
        CalibrateNextId();

        ResetAnalysisForLoadedProject(idx == RequirementsPreset
            ? Loc.Get("Ctrl.NeedBlankSetup")
            : Loc.Format("Ctrl.PresetLoaded", Project.Config.Name));
    }

    public void SelectState(int idx)
    {
        if (idx >= 0 && idx < Project.States.Count)
        {
            if (Project.ActiveState == idx) return;
            _coalesceKey = null;
            Project.ActiveState = idx;
            MarkChanged();
            Notify();
        }
    }

    public void AddOperatingState()
    {
        PushUndo();
        Project.States.Add(OperatingState.Nominal(AllocateNextId("st"), Loc.Format("Ctrl.CustomStateName", Project.States.Count + 1)));
        Project.ActiveState = Project.States.Count - 1;
        StatusMessage = Loc.Format("Ctrl.StateAdded", Project.States[^1].Name);
        Notify();
    }

    public void DuplicateActiveState()
    {
        if (Project.ActiveState < 0 || Project.ActiveState >= Project.States.Count) return;
        PushUndo();
        var copy = Project.States[Project.ActiveState].Clone();
        copy.Id = AllocateNextId("st");
        copy.Name += Loc.Get("Ctrl.CopySuffix");
        Project.States.Add(copy);
        Project.ActiveState = Project.States.Count - 1;
        StatusMessage = Loc.Get("Ctrl.StateDuplicated");
        Notify();
    }

    public void DeleteActiveState()
    {
        if (Project.States.Count <= 1 || Project.ActiveState <= 0)
        {
            StatusMessage = Loc.Get("Ctrl.StateNominalLocked");
            Notify();
            return;
        }
        PushUndo();
        string name = Project.States[Project.ActiveState].Name;
        Project.States.RemoveAt(Project.ActiveState);
        Project.ActiveState = Math.Clamp(Project.ActiveState, 0, Project.States.Count - 1);
        StatusMessage = Loc.Format("Ctrl.StateDeleted", name);
        Notify();
    }

    public bool RenameOperatingState(int idx, string newName)
    {
        if (idx < 0 || idx >= Project.States.Count) return false;
        string trimmed = (newName ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed) || Project.States[idx].Name == trimmed) return false;
        PushUndo();
        Project.States[idx].Name = trimmed;
        StatusMessage = Loc.Format("Ctrl.StateRenamed", trimmed);
        Notify();
        return true;
    }

    public void SyncSpurFromActiveMixer()
    {
        var eval = GetCachedEval();
        var mixerIndices = Project.Stages
            .Select((s, i) => (s, i))
            .Where(x => x.s.Mixer != null && (x.i >= eval.Stages.Count || !eval.Stages[x.i].Bypassed))
            .Select(x => x.i)
            .ToList();
        if (mixerIndices.Count == 0)
        {
            ResetSpurViewportZoom(includeWhatIf: false);
            WhatIfManualZoom = false;
            return;
        }
        int sel = Math.Clamp(SelectedMixerListIdx, 0, mixerIndices.Count - 1);
        var cfg = SpurAnalysisConfig.FromChainMixer(Project, eval, mixerIndices[sel]);
        if (cfg == null) return;
        SpurRfStartMhz = cfg.RfStartMhz;
        SpurRfStopMhz = cfg.RfStopMhz;
        SpurIfCenterMhz = cfg.IfCenterMhz;
        SpurIfBwMhz = cfg.IfBwMhz;
        SpurRfInputDbm = cfg.RfInputDbm;
        SpurLoDriveDbm = cfg.LoDriveDbm;
        SpurPreRejDb = cfg.RfFilterRejectionDb;
        SpurManualRangeOverride = false;
        SpurManualPowerOverride = false;
        ResetSpurViewportZoom(includeWhatIf: false);
        CalibrateWhatIfScanRange(cfg.RfStartMhz, cfg.RfStopMhz, cfg.IfCenterMhz, cfg.IfBwMhz, cfg.Mode);
    }

    public void CalibrateWhatIfScanRange(double rfStartMhz, double rfStopMhz, double ifCenterMhz, double ifBwMhz, MixerMode mode)
    {
        WhatIfManualZoom = false;
        double rfLo = Math.Min(rfStartMhz, rfStopMhz);
        double rfHi = Math.Max(rfStartMhz, rfStopMhz);
        double rfMid = 0.5 * (rfLo + rfHi);
        if (mode.IsUpConversion())
        {
            double minUpStart = mode == MixerMode.UpConvert ? (rfHi + 10.0) : 10.0;
            double prefStart = Math.Max(mode == MixerMode.UpConvert ? (rfHi + Math.Max(ifBwMhz, 100.0)) : Math.Max(ifBwMhz, 100.0), 100.0);
            WhatIfScanStartMhz = Math.Round(Math.Min(prefStart, Math.Max(minUpStart, ifCenterMhz * 0.75)));
            WhatIfScanStopMhz = Math.Round(Math.Max(ifCenterMhz * 1.6, WhatIfScanStartMhz + 4000.0));
        }
        else if (mode == MixerMode.LowSideDown)
        {
            double maxLowIf = Math.Max(rfLo - 10.0, 100.0);
            WhatIfScanStartMhz = rfLo >= 3000.0 ? 50.0 : 10.0;
            WhatIfScanStopMhz = Math.Round(Math.Clamp(Math.Max(ifCenterMhz * 2.2, maxLowIf * 0.85), WhatIfScanStartMhz + 50.0, Math.Max(maxLowIf, WhatIfScanStartMhz + 50.0)));
        }
        else if (rfMid >= 3000.0)
        {
            WhatIfScanStartMhz = 50.0;
            WhatIfScanStopMhz = Math.Round(Math.Max(Math.Min(rfMid * 0.55, 6000.0), ifCenterMhz * 2.2));
        }
        else
        {
            WhatIfScanStartMhz = 10.0;
            WhatIfScanStopMhz = Math.Round(Math.Max(rfMid * 0.85, ifCenterMhz * 2.2));
        }
    }

    public void SyncSpurAfterUndoRedo()
    {
        if (Project.Config.TargetMaxSpurDbc.HasValue)
            WhatIfThresholdDbc = Math.Clamp(Project.Config.TargetMaxSpurDbc.Value, -140.0, 0.0);
        var eval = GetCachedEval();
        var mixerIndices = Project.Stages
            .Select((s, i) => (s, i))
            .Where(x => x.s.Mixer != null && (x.i >= eval.Stages.Count || !eval.Stages[x.i].Bypassed))
            .Select(x => x.i)
            .ToList();
        if (mixerIndices.Count == 0)
        {
            ResetSpurViewportZoom(includeWhatIf: false);
            WhatIfManualZoom = false;
            return;
        }
        int sel = Math.Clamp(SelectedMixerListIdx, 0, mixerIndices.Count - 1);
        int stageIdx = mixerIndices[sel];
        var cfg = SpurAnalysisConfig.FromChainMixer(Project, eval, stageIdx);
        if (cfg == null) return;

        if (!SpurManualBandOverride)
        {
            SpurRfStartMhz = cfg.RfStartMhz;
            SpurRfStopMhz = cfg.RfStopMhz;
            SpurIfCenterMhz = cfg.IfCenterMhz;
        }
        else
        {
            double effRfMid = 0.5 * (SpurRfStartMhz + SpurRfStopMhz);
            var mx = Project.Stages[stageIdx].Mixer!;
            SpurIfCenterMhz = cfg.AutoTrackLo
                ? mx.TargetIfMhz
                : SpurEngine.ComputeOutputFreq(effRfMid, cfg.LoFreqMhz, mx.Mode);
        }
        if (!SpurManualBwOverride)
            SpurIfBwMhz = cfg.IfBwMhz;
        if (!SpurManualPreRejOverride)
            SpurPreRejDb = cfg.RfFilterRejectionDb;
        if (!SpurManualPowerOverride)
            SpurRfInputDbm = cfg.RfInputDbm;
        SpurLoDriveDbm = cfg.LoDriveDbm;

        // Recalibrate WhatIF scan window if Undo/Redo restored a mode or IF incompatible with current scan range
        double rfLo = Math.Min(SpurRfStartMhz, SpurRfStopMhz);
        double rfHi = Math.Max(SpurRfStartMhz, SpurRfStopMhz);
        bool sweptLo = cfg.AutoTrackLo && (rfHi - rfLo) > Math.Max(SpurIfBwMhz * 1.05, 1e-4);
        double halfIfBw = Math.Max(SpurIfBwMhz * 0.5, 5e-6);
        bool scanStillValid = SpurEngine.IsIfAchievableAcrossSpan(rfLo, rfHi, WhatIfScanStartMhz, cfg.Mode, halfIfBw, sweptLo)
            || SpurEngine.IsIfAchievableAcrossSpan(rfLo, rfHi, WhatIfScanStopMhz, cfg.Mode, halfIfBw, sweptLo);
        bool scanCoversActiveIf = SpurIfCenterMhz >= WhatIfScanStartMhz && SpurIfCenterMhz <= WhatIfScanStopMhz;
        if (!WhatIfManualZoom && (!scanStillValid || !scanCoversActiveIf))
            CalibrateWhatIfScanRange(rfLo, rfHi, SpurIfCenterMhz, SpurIfBwMhz, cfg.Mode);
    }

    internal void PruneOrphanPhaseNoiseProfiles()
    {
        if (Project.PhaseNoiseProfiles == null || Project.PhaseNoiseProfiles.Count == 0) return;
        var validMixerIds = new HashSet<string>(
            Project.Stages.Where(s => s.Mixer != null && !string.IsNullOrEmpty(s.Id)).Select(s => s.Id),
            StringComparer.Ordinal);
        Project.PhaseNoiseProfiles.RemoveAll(p =>
            p == null || (!string.IsNullOrWhiteSpace(p.StageId) && !validMixerIds.Contains(p.StageId)));
    }

    private void RebaseHistoryS2pPaths(string? oldProjectDir, string? newProjectDir)
    {
        if (string.Equals(oldProjectDir ?? "", newProjectDir ?? "", StringComparison.OrdinalIgnoreCase))
            return;
        void RebaseStack(List<(ChainProject Proj, Dictionary<string, Touchstone2Port> S2p, double WhatIfThr)> stack)
        {
            foreach (var (proj, _, _) in stack)
            {
                foreach (var st in proj.Stages)
                {
                    if (string.IsNullOrWhiteSpace(st.S2pPath)) continue;
                    bool allowSibling = string.IsNullOrWhiteSpace(st.S2pEmbeddedText);
                    string? existingFull = ProjectStorage.ResolveStageS2pPath(st.S2pPath, oldProjectDir, allowSiblingFallback: allowSibling);
                    string source = !string.IsNullOrEmpty(existingFull) ? existingFull : st.S2pPath;
                    st.S2pPath = ProjectStorage.ToPortableS2pPath(source, newProjectDir);
                }
            }
        }
        RebaseStack(_undoStack);
        RebaseStack(_redoStack);
    }

    public void SyncSParamSegmentDefaults(int segIdx)
    {
        var segs = SParamEngine.DetectSegments(Project, GetCachedEval());
        if (segs.Count == 0) { SParamSegmentIdx = 0; return; }
        SParamSegmentIdx = Math.Clamp(segIdx, 0, segs.Count - 1);
        SweepStartMhz = segs[SParamSegmentIdx].DefaultFStartMhz;
        SweepStopMhz = segs[SParamSegmentIdx].DefaultFStopMhz;
    }

    public void RunMonteCarloNow()
    {
        McResult = MonteCarloEngine.Run(Project, McConfig, S2pMap);
        McDirty = false;
        StatusMessage = Loc.Format("Ctrl.McComplete",
            McResult.Iterations,
            McResult.ElapsedMs.ToString("F1", CultureInfo.InvariantCulture),
            McResult.YieldPct.ToString("F1", CultureInfo.InvariantCulture));
        Notify();
    }

    public bool IsMonteCarloRunning { get; private set; }

    public MonteCarloResult? GetReusableMonteCarloForReport()
    {
        if (McResult == null || McDirty || McUseTempTargets) return null;
        var cfg = McConfig;
        if (McResult.Iterations != cfg.Iterations) return null;
        bool isTx = Project.Config.Direction == ChainDirection.Transmit;
        if (McResult.TargetMinGainDb != Project.Config.TargetMinGainDb) return null;
        if (McResult.TargetMaxNfDb != Project.Config.TargetMaxNfDb) return null;
        if (McResult.TargetMinOp1dbDbm != Project.Config.TargetMinOp1dbDbm) return null;
        if (isTx)
        {
            if (McResult.TargetMinOip3Dbm != Project.Config.TargetMinOip3Dbm) return null;
            if (McResult.TargetMinPoutDbm != Project.Config.TargetMinPoutDbm) return null;
        }
        else
        {
            if (McResult.TargetMinIip3Dbm != Project.Config.TargetMinIip3Dbm) return null;
        }
        return McResult;
    }

    private static bool McConfigMatches(MonteCarloConfig a, MonteCarloConfig b) =>
        a.Iterations == b.Iterations
        && a.Distribution == b.Distribution
        && a.Seed == b.Seed
        && a.TargetMinGainDb == b.TargetMinGainDb
        && a.TargetMaxNfDb == b.TargetMaxNfDb
        && a.TargetMinIip3Dbm == b.TargetMinIip3Dbm
        && a.TargetMinOip3Dbm == b.TargetMinOip3Dbm
        && a.TargetMinPoutDbm == b.TargetMinPoutDbm
        && a.TargetMinOp1dbDbm == b.TargetMinOp1dbDbm;

    public async Task RunMonteCarloAsync()
    {
        if (IsMonteCarloRunning) return;
        IsMonteCarloRunning = true;
        ulong snapPRev = ProjectRev;
        ulong snapSRev = S2pRev;
        var snapProj = Project.Clone();
        var snapCfg = McConfig.Clone();
        var snapS2p = new Dictionary<string, Touchstone2Port>(S2pMap, StringComparer.Ordinal);
        SetStatus(AppLanguage.Pick($"正在后台运行蒙特卡洛仿真（{snapCfg.Iterations} 次）…", $"Running Monte Carlo simulation ({snapCfg.Iterations} trials)…"), StatusSeverity.Info);
        NotifyShellMeta();
        try
        {
            var res = await Task.Run(() => MonteCarloEngine.Run(snapProj, snapCfg, snapS2p));
            IsMonteCarloRunning = false;
            if (ProjectRev != snapPRev || S2pRev != snapSRev || !McConfigMatches(snapCfg, McConfig))
            {
                McDirty = true;
                SetStatus(AppLanguage.Pick("仿真期间链路或蒙特卡洛参数已变更，结果已标记为过期，请重新运行。",
                    "Link or Monte Carlo settings changed during the run; results marked stale. Please re-run."), StatusSeverity.Warning);
                Notify();
                return;
            }
            McResult = res;
            McDirty = false;
            SetStatus(Loc.Format("Ctrl.McComplete",
                McResult.Iterations,
                McResult.ElapsedMs.ToString("F1", CultureInfo.InvariantCulture),
                McResult.YieldPct.ToString("F1", CultureInfo.InvariantCulture)), StatusSeverity.Success);
            Notify();
        }
        catch (Exception ex)
        {
            IsMonteCarloRunning = false;
            SetStatus(AppLanguage.Pick($"蒙特卡洛仿真失败：{ex.Message}", $"Monte Carlo simulation failed: {ex.Message}"), StatusSeverity.Error);
            NotifyShellMeta();
        }
        finally
        {
            IsMonteCarloRunning = false;
        }
    }
}
