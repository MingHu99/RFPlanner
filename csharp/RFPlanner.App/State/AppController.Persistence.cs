using System.IO;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.State;

public sealed partial class AppController
{
    public void LoadFromFile(string path)
    {
        var loaded = ProjectStorage.LoadProject(path);
        Project = loaded;
        ActivePresetIndex = null;
        CurrentFilePath = path;
        _undoStack.Clear();
        _redoStack.Clear();
        _undoSeqs.Clear();
        _redoSeqs.Clear();
        _coalesceKey = null;
        S2pMap.Clear();
        CalibrateNextId();

        string? projectDir = Path.GetDirectoryName(path);
        var (resolvedS2p, embeddedFallbackCount, missingWarnings) = ProjectStorage.ResolveProjectS2pMap(Project, projectDir);
        S2pMap = resolvedS2p;
        LastLoadWarnings = missingWarnings;
        S2pRev++;

        string status = Loc.Format("Ctrl.OpenOk", Path.GetFileName(path));
        if (missingWarnings.Count > 0)
            status = Loc.Format("Ctrl.OpenMissingS2p", Path.GetFileName(path), missingWarnings.Count);
        else if (embeddedFallbackCount > 0)
            status = Loc.Format("Ctrl.OpenEmbeddedS2p", Path.GetFileName(path), embeddedFallbackCount);
        Preferences.RecordRecentFile(path);
        Preferences.Save();
        ResetAnalysisForLoadedProject(status);
    }

    public List<string> LastLoadWarnings { get; private set; } = new();

    /// <summary>Monotonically increments whenever a new project/template is loaded, separating document resets from in-project edits.</summary>
    public ulong DocumentLoadSeq { get; private set; }

    /// <summary>Resolves portable project-relative, library-relative, or local absolute S2P paths.</summary>
    public static string? ResolveStageS2pPath(string? s2pPath, string? projectDir = null) =>
        ProjectStorage.ResolveStageS2pPath(s2pPath, projectDir);

    private void ResetAnalysisForLoadedProject(string status)
    {
        ChainAutoWrap = true;
        SelectedStageIndex = 0;
        SelectedMixerListIdx = 0;
        SelectedSpurFormula = null;
        SpurManualRangeOverride = false;
        SpurManualPowerOverride = false;
        SParamSegmentIdx = 0;
        PnLoMode = PhaseNoiseLoMode.Single;
        PnSelectedLoIdx = 0;

        DocumentLoadSeq++;
        ProjectRev++;
        _savedUndoOffset = 0;
        IsDirty = false;
        McDirty = false;
        _evalCache = null;
        _vswrCache = null;
        _worstSpurCache = null;
        _sparamCache = null;
        _spurCache = null;
        _whatIfCache = null;
        McUseTempTargets = false;

        _ = GetPhaseNoiseProfile(0);
        SyncSpurFromActiveMixer();
        SyncSParamSegmentDefaults(0);
        var initEval = GetCachedEval();
        double fc = (Project.Config.Direction == ChainDirection.Transmit && FreqSweepTxOutputBand && initEval.Summary.FinalFreqMhz > 0.0)
            ? initEval.Summary.FinalFreqMhz
            : initEval.Summary.EffectiveFreqMhz;
        if (fc >= 2000.0 && fc <= 18000.0)
        {
            FreqSweepStartMhz = 2000.0;
            FreqSweepStopMhz = 18000.0;
        }
        else
        {
            FreqSweepStartMhz = Math.Max(Math.Round(fc * 0.5), 10.0);
            FreqSweepStopMhz = Math.Max(Math.Round(fc * 1.5), FreqSweepStartMhz + 100.0);
        }
        PinSweepStartDbm = -80.0;
        PinSweepStopDbm = 0.0;
        AgcMaxAttenDb = 30.0;
        AgcStageIdx = null;
        Blockers = BlockerEngine.CreateDefaultBlockers(Project, GetCachedEval());
        BlockersCustomized = false;
        EvmConfig = ModulationEvmConfig.FromPreset(ModulationPreset.Qam256Ofdm, Project.Config.Direction == ChainDirection.Transmit);
        SpurMaxOrder = 7;
        WhatIfThresholdDbc = Project.Config.TargetMaxSpurDbc ?? -65.0;
        WhatIfManualZoom = false;
        EnableCascadedImages = false;

        RestoreProjectAnalysisSettings();
        PushCalloutsToCharts();

        McResult = null;
        McDirty = true;
        StatusMessage = status;
        Notify();
    }

    private void SyncPhaseNoiseProfilesToChain()
    {
        if (Project.PhaseNoiseProfiles == null || Project.PhaseNoiseProfiles.Count == 0) return;
        var ev = GetCachedEval();
        PhaseNoiseEngine.MigrateProfilesToStageIds(Project, ev);
        PruneOrphanPhaseNoiseProfiles();
        var mixerLoById = new Dictionary<string, double>(StringComparer.Ordinal);
        for (int i = 0; i < Project.Stages.Count; i++)
        {
            var st = Project.Stages[i];
            if (st.Mixer == null || string.IsNullOrEmpty(st.Id)) continue;
            mixerLoById[st.Id] = (i < ev.Stages.Count ? ev.Stages[i].EffectiveLoFreqMhz : null) ?? st.Mixer.LoFreqMhz;
        }
        foreach (var pn in Project.PhaseNoiseProfiles)
        {
            if (!string.IsNullOrWhiteSpace(pn.StageId) && mixerLoById.TryGetValue(pn.StageId, out double loMhz))
                pn.CarrierFreqMhz = loMhz;
            pn.SignalBwMhz = ev.Summary.EffectiveBandwidthMhz;
            pn.ThermalMdsDbm = ev.Summary.MdsDbm;
        }
    }

    public void CaptureProjectAnalysisSettings()
    {
        Project.SchemaVersion = ChainProject.CurrentSchemaVersion;
        Project.AnalysisSettings = new ProjectAnalysisSettings
        {
            SelectedMixerListIdx = SelectedMixerListIdx,
            SpurMaxOrder = SpurMaxOrder,
            WhatIfThresholdDbc = WhatIfThresholdDbc,
            WhatIfManualZoom = WhatIfManualZoom,
            WhatIfScanStartMhz = WhatIfScanStartMhz,
            WhatIfScanStopMhz = WhatIfScanStopMhz,
            SpurManualRangeOverride = SpurManualRangeOverride,
            SpurRfStartMhz = SpurManualBandOverride ? SpurRfStartMhz : null,
            SpurRfStopMhz = SpurManualBandOverride ? SpurRfStopMhz : null,
            SpurIfCenterMhz = SpurManualBandOverride ? SpurIfCenterMhz : null,
            SpurIfBwMhz = SpurManualBwOverride ? SpurIfBwMhz : null,
            SpurManualPowerOverride = SpurManualPowerOverride,
            SpurRfInputDbm = SpurManualPowerOverride ? SpurRfInputDbm : null,
            SpurLoDriveDbm = SpurManualPowerOverride ? SpurLoDriveDbm : null,
            SpurPreRejDb = SpurManualPreRejOverride ? SpurPreRejDb : null,
            PinSweepStartDbm = PinSweepStartDbm,
            PinSweepStopDbm = PinSweepStopDbm,
            FreqSweepStartMhz = FreqSweepStartMhz,
            FreqSweepStopMhz = FreqSweepStopMhz,
            AgcMaxAttenDb = AgcMaxAttenDb,
            AgcStageIdx = AgcStageIdx,
            SParamSegmentIdx = SParamSegmentIdx,
            SParamSweepStartMhz = SweepStartMhz,
            SParamSweepStopMhz = SweepStopMhz,
            PnLoMode = PnLoMode.ToString(),
            PnSelectedLoIdx = PnSelectedLoIdx,
            EnableCascadedImages = EnableCascadedImages,
            McUseTempTargets = McUseTempTargets,
            PinnedCallouts = _chartCalloutSync.Count > 0
                ? CollectPinnedCallouts()
                : (Project.AnalysisSettings?.PinnedCallouts?.Select(c => c.Clone()).ToList() ?? new List<PinnedCalloutRecord>()),
            Blockers = BlockersCustomized && Blockers.Count > 0
                ? Blockers.Select(b => b.Clone()).ToList()
                : null,
            ModulationEvm = EvmConfig?.Clone()
        };
    }

    public void RestoreProjectAnalysisSettings()
    {
        var s = Project.AnalysisSettings;
        if (s == null) return;

        SelectedMixerListIdx = Math.Max(s.SelectedMixerListIdx, 0);
        SpurMaxOrder = Math.Clamp(s.SpurMaxOrder, 2, 9);
        WhatIfThresholdDbc = Project.Config.TargetMaxSpurDbc.HasValue
            ? Math.Clamp(Project.Config.TargetMaxSpurDbc.Value, -140.0, 0.0)
            : Math.Clamp(s.WhatIfThresholdDbc, -110.0, -20.0);
        // Sync fills in missing fields for older projects and resets both override flags.
        SyncSpurFromActiveMixer();
        SpurManualRangeOverride = false;
        SpurManualPowerOverride = s.SpurManualPowerOverride;

        if (s.SpurManualRangeOverride)
        {
            bool hasBand = s.SpurRfStartMhz is double rfStart && double.IsFinite(rfStart) && rfStart > 0.0
                && s.SpurRfStopMhz is double rfStop && double.IsFinite(rfStop) && rfStop > 0.0;
            bool hasBw = s.SpurIfBwMhz is double ifBw && double.IsFinite(ifBw) && ifBw > 0.0;
            bool hasPre = s.SpurPreRejDb is double preRej && double.IsFinite(preRej);
            if (hasBand)
            {
                SpurRfStartMhz = Math.Max(s.SpurRfStartMhz!.Value, 1e-4);
                SpurRfStopMhz = Math.Max(s.SpurRfStopMhz!.Value, 2e-4);
                if (SpurRfStopMhz <= SpurRfStartMhz)
                    SpurRfStopMhz = SpurRfStartMhz + Math.Max(SpurIfBwMhz, 1e-4);
                SpurManualBandOverride = true;
            }
            if (s.SpurIfCenterMhz is double ifC && double.IsFinite(ifC) && ifC > 0.0)
                SpurIfCenterMhz = Math.Max(ifC, 1e-4);
            if (hasBw) { SpurIfBwMhz = Math.Max(s.SpurIfBwMhz!.Value, 1e-5); SpurManualBwOverride = true; }
            if (hasPre) { SpurPreRejDb = Math.Clamp(s.SpurPreRejDb!.Value, 0.0, 120.0); SpurManualPreRejOverride = true; }
            if (!hasBand && !hasBw && !hasPre) SpurManualBandOverride = true;
        }
        if (s.SpurManualPowerOverride)
        {
            if (s.SpurRfInputDbm is double rfIn && double.IsFinite(rfIn))
                SpurRfInputDbm = Math.Clamp(rfIn, -160.0, 60.0);
            if (s.SpurLoDriveDbm is double loDrv && double.IsFinite(loDrv))
                SpurLoDriveDbm = Math.Clamp(loDrv, -30.0, 40.0);
        }
        if (s.WhatIfManualZoom && s.WhatIfScanStartMhz is double wiStart && s.WhatIfScanStopMhz is double wiStop
            && double.IsFinite(wiStart) && double.IsFinite(wiStop) && wiStop > wiStart)
        {
            WhatIfManualZoom = true;
            (WhatIfScanStartMhz, WhatIfScanStopMhz) = SpurEngine.NormalizeWhatIfScanRange(wiStart, wiStop);
        }
        else if (s.SpurManualRangeOverride)
        {
            var eval = GetCachedEval();
            var mixers = Project.Stages
                .Where((st, idx) => st.Mixer != null && (idx >= eval.Stages.Count || !eval.Stages[idx].Bypassed))
                .ToList();
            if (mixers.Count > 0)
            {
                var activeMode = mixers[Math.Clamp(SelectedMixerListIdx, 0, mixers.Count - 1)].Mixer!.Mode;
                CalibrateWhatIfScanRange(SpurRfStartMhz, SpurRfStopMhz, SpurIfCenterMhz, SpurIfBwMhz, activeMode);
            }
        }

        if (double.IsFinite(s.PinSweepStartDbm) && double.IsFinite(s.PinSweepStopDbm) && s.PinSweepStopDbm > s.PinSweepStartDbm)
        {
            PinSweepStartDbm = Math.Clamp(s.PinSweepStartDbm, -160.0, 60.0);
            PinSweepStopDbm = Math.Clamp(s.PinSweepStopDbm, PinSweepStartDbm + 1.0, 80.0);
        }
        if (s.FreqSweepStartMhz is double fs1 && s.FreqSweepStopMhz is double fs2 && double.IsFinite(fs1) && double.IsFinite(fs2) && fs1 > 0.0 && fs2 > fs1)
        {
            FreqSweepStartMhz = fs1;
            FreqSweepStopMhz = fs2;
        }
        AgcMaxAttenDb = double.IsFinite(s.AgcMaxAttenDb) ? Math.Clamp(s.AgcMaxAttenDb, 1.0, 90.0) : 31.5;
        AgcStageIdx = s.AgcStageIdx;

        SyncSParamSegmentDefaults(s.SParamSegmentIdx);
        if (s.SParamSweepStartMhz is double sp1 && s.SParamSweepStopMhz is double sp2 && double.IsFinite(sp1) && double.IsFinite(sp2) && sp1 > 0.0 && sp2 > sp1)
        {
            SweepStartMhz = sp1;
            SweepStopMhz = sp2;
        }

        if (Enum.TryParse<PhaseNoiseLoMode>(s.PnLoMode, out var pnMode) && Enum.IsDefined(pnMode))
            PnLoMode = pnMode;
        PnSelectedLoIdx = Math.Max(s.PnSelectedLoIdx, 0);
        EnableCascadedImages = s.EnableCascadedImages;
        McUseTempTargets = s.McUseTempTargets;
        if (s.Blockers is { Count: > 0 })
        {
            Blockers = s.Blockers.Where(b => b != null && double.IsFinite(b.FreqMhz) && b.FreqMhz > 0.0 && double.IsFinite(b.PowerDbm))
                .Select(b => b.Clone()).ToList();
            BlockersCustomized = Blockers.Count > 0;
        }
        if (s.ModulationEvm != null)
        {
            EvmConfig = s.ModulationEvm.Clone();
            EvmConfig.Sanitize();
        }
    }

    public void SaveToFile(string path)
    {
        // Ensure persisted MonteCarlo, PhaseNoise, analysis settings, active variant & portable S2P snapshots are up to date before writing
        _ = McConfig;
        SyncPhaseNoiseProfilesToChain();
        CaptureProjectAnalysisSettings();
        SyncActiveVariantFromCurrent();

        string? oldProjectDir = !string.IsNullOrEmpty(CurrentFilePath) ? Path.GetDirectoryName(CurrentFilePath) : null;
        string? newProjectDir = Path.GetDirectoryName(path);

        // Prepare S2P paths on a cloned snapshot first so a failed Save never corrupts live Project.Stages
        var saveSnapshot = Project.Clone();
        var resolvedPaths = new List<(int Idx, string? NewS2pPath, string? NewEmbedded)>();
        for (int i = 0; i < saveSnapshot.Stages.Count; i++)
        {
            var st = saveSnapshot.Stages[i];
            if (!string.IsNullOrWhiteSpace(st.S2pPath))
            {
                // Resolve relative paths against OLD project directory first so SaveAs to a different folder
                // never orphans large (>256 KB) external S2P attachments, while matching Load's sibling fallback priority!
                bool allowSibling = string.IsNullOrWhiteSpace(st.S2pEmbeddedText);
                string? existingFull = ProjectStorage.ResolveStageS2pPath(st.S2pPath, oldProjectDir, allowSiblingFallback: allowSibling);
                string sourceForPortable = !string.IsNullOrEmpty(existingFull) ? existingFull : st.S2pPath;
                st.S2pPath = ProjectStorage.ToPortableS2pPath(sourceForPortable, newProjectDir);
            }
            if (S2pMap.TryGetValue(st.Id, out var ts) && !string.IsNullOrEmpty(ts.RawText))
            {
                st.S2pEmbeddedText = ts.RawText.Length <= ProjectStorage.MaxEmbeddedS2pChars
                    ? ts.RawText
                    : null;
            }
            resolvedPaths.Add((i, st.S2pPath, st.S2pEmbeddedText));
        }
        // Rebase portable S2P paths inside all stored Variants too (and sync active variant with updated portable paths)
        if (saveSnapshot.Variants != null)
        {
            foreach (var v in saveSnapshot.Variants)
            {
                bool isAct = string.Equals(v.Id, saveSnapshot.ActiveVariantId, StringComparison.Ordinal);
                if (isAct)
                {
                    v.Stages = saveSnapshot.Stages.Select(s => s.Clone()).ToList();
                }
                else if (v.Stages != null)
                {
                    foreach (var vst in v.Stages)
                    {
                        if (string.IsNullOrWhiteSpace(vst.S2pPath)) continue;
                        bool allowSib = string.IsNullOrWhiteSpace(vst.S2pEmbeddedText);
                        string? full = ProjectStorage.ResolveStageS2pPath(vst.S2pPath, oldProjectDir, allowSiblingFallback: allowSib);
                        vst.S2pPath = ProjectStorage.ToPortableS2pPath(!string.IsNullOrEmpty(full) ? full : vst.S2pPath, newProjectDir);
                    }
                }
            }
        }

        ProjectStorage.SaveProject(path, saveSnapshot);

        // Commit rewritten portable S2P paths back to live Project and undo/redo history only after disk write succeeds
        foreach (var (idx, newS2pPath, newEmbedded) in resolvedPaths)
        {
            if (idx < Project.Stages.Count)
            {
                Project.Stages[idx].S2pPath = newS2pPath;
                Project.Stages[idx].S2pEmbeddedText = newEmbedded;
            }
        }
        if (Project.Variants != null && saveSnapshot.Variants != null)
        {
            for (int vi = 0; vi < Project.Variants.Count && vi < saveSnapshot.Variants.Count; vi++)
                Project.Variants[vi].Stages = saveSnapshot.Variants[vi].Stages.Select(s => s.Clone()).ToList();
        }
        RebaseHistoryS2pPaths(oldProjectDir, newProjectDir);
        CurrentFilePath = path;
        _coalesceKey = null;
        _savedUndoOffset = 0;
        IsDirty = false;
        Preferences.RecordRecentFile(path);
        Preferences.Save();
        RaiseProjectSaved();
        StatusMessage = Loc.Format("Ctrl.SaveOk", Path.GetFileName(path));
        Notify();
    }
}
