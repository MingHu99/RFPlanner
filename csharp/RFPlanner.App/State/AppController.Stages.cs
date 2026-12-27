using System.Globalization;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.State;

/// <summary>
/// Stage mutations: insert, duplicate, delete, reorder, bypass, SFB channel switching,
/// attenuator fine-tuning, inline table editing, S2P attachment, and mixer LO tuning.
/// </summary>
public sealed partial class AppController
{
    public void SelectStage(int idx)
    {
        if (idx >= 0 && idx < Project.Stages.Count)
        {
            _coalesceKey = null;
            SelectedStageIndex = idx;
            Notify();
        }
    }

    /// <summary>Computes physically sensible (Mode, TargetIfMhz, LoFreqMhz) for a mixer inserted at <paramref name="insertPos"/> based on upstream frequency.</summary>
    public static void InitializeSmartMixerParams(MixerSpec mx, double upstreamFreqMhz, ChainDirection direction, bool hasDownstreamMixer, double bandwidthMhz = 500.0)
    {
        double fIn = Math.Max(upstreamFreqMhz, 1.0);
        if (direction == ChainDirection.Transmit)
        {
            double targetOut = fIn < 1000.0 ? 3600.0
                : fIn < 6000.0 ? 10000.0
                : fIn < 14000.0 ? 18000.0
                : fIn + 4000.0;
            if (targetOut <= fIn + 100.0) targetOut = fIn + 2000.0;
            mx.Mode = MixerMode.UpConvert;
            mx.TargetIfMhz = Math.Round(targetOut, 1);
            mx.LoFreqMhz = Math.Round(targetOut - fIn, 1);
            mx.AutoTrackLo = false;
            return;
        }

        double targetIf;
        if (fIn >= 6000.0)
            targetIf = hasDownstreamMixer ? 3600.0 : 1200.0;
        else if (fIn >= 2000.0)
            targetIf = 400.0;
        else if (fIn >= 500.0)
            targetIf = 300.0;
        else if (fIn >= 50.0)
            targetIf = Math.Round(fIn * 0.2, 1);
        else
        {
            mx.Mode = MixerMode.UpConvert;
            mx.TargetIfMhz = Math.Round(fIn + 1000.0, 1);
            mx.LoFreqMhz = 1000.0;
            mx.AutoTrackLo = false;
            return;
        }

        double effectiveBandwidth = double.IsFinite(bandwidthMhz) ? Math.Max(0.0, bandwidthMhz) : 0.0;
        double minimumIf = effectiveBandwidth * 0.5 + 1.0;
        if (targetIf <= minimumIf)
        {
            double[] candidates = [70.0, 140.0, 300.0, 400.0, 750.0, 1200.0, 1500.0, 2400.0, 3600.0, 5100.0];
            double candidate = candidates
                .Where(value => value > minimumIf && SpurEngine.ComputeLoForTargetIf(fIn, value, MixerMode.HighSideDown).HasValue)
                .OrderBy(value => Math.Abs(value - targetIf))
                .FirstOrDefault();
            if (candidate > 0.0) targetIf = candidate;
        }

        mx.Mode = MixerMode.HighSideDown;
        mx.TargetIfMhz = targetIf;
        mx.LoFreqMhz = Math.Round(fIn + targetIf, 1);
        mx.AutoTrackLo = false;
    }

    private bool IsEntityIdInUse(string candidate)
    {
        if (Project.Stages.Any(s => string.Equals(s.Id, candidate, StringComparison.OrdinalIgnoreCase))) return true;
        if (Project.States.Any(s => string.Equals(s.Id, candidate, StringComparison.OrdinalIgnoreCase))) return true;
        if (Project.CustomDiagram?.Nodes != null && Project.CustomDiagram.Nodes.Any(n =>
            string.Equals(n.StageId, candidate, StringComparison.OrdinalIgnoreCase)
            || (n.StageId?.StartsWith("__LO__", StringComparison.Ordinal) == true
                && string.Equals(n.StageId[6..], candidate, StringComparison.OrdinalIgnoreCase))))
            return true;
        if (Project.PhaseNoiseProfiles != null && Project.PhaseNoiseProfiles.Any(p => string.Equals(p.StageId, candidate, StringComparison.OrdinalIgnoreCase)))
            return true;
        return false;
    }

    private string AllocateNextId(string prefix)
    {
        long cur = Math.Max(_nextId, Project.NextIdSeq);
        while (cur < long.MaxValue)
        {
            cur++;
            string candidate = $"{prefix}-{cur}";
            if (!IsEntityIdInUse(candidate))
            {
                _nextId = cur;
                Project.NextIdSeq = cur;
                return candidate;
            }
        }
        // Exhaustion fallback: guaranteed unique non-colliding ID
        while (true)
        {
            string fallback = $"{prefix}-{Guid.NewGuid():N}"[..16];
            if (!IsEntityIdInUse(fallback)) return fallback;
        }
    }

    private void CalibrateNextId()
    {
        long maxNum = Math.Max(200L, Project.NextIdSeq);
        var rx = new System.Text.RegularExpressions.Regex(@"(?:stage|st)-(\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        void Scan(string? id)
        {
            if (string.IsNullOrEmpty(id)) return;
            var m = rx.Match(id);
            if (m.Success && long.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long n) && n > maxNum)
                maxNum = n;
        }
        foreach (var s in Project.Stages) Scan(s.Id);
        foreach (var st in Project.States) Scan(st.Id);
        if (Project.CustomDiagram?.Nodes != null)
            foreach (var n in Project.CustomDiagram.Nodes)
                Scan(n.StageId?.StartsWith("__LO__", StringComparison.Ordinal) == true ? n.StageId[6..] : n.StageId);
        if (Project.PhaseNoiseProfiles != null)
            foreach (var p in Project.PhaseNoiseProfiles) Scan(p.StageId);
        _nextId = maxNum;
    }

    private double ResolveUpstreamFreqMhz(int insertPos)
    {
        var ev = GetCachedEval();
        if (insertPos > 0 && insertPos - 1 < ev.Stages.Count)
            return ev.Stages[insertPos - 1].FreqOutMhz;
        return Project.EffectiveConfig(Project.ActiveState).CenterFreqMhz;
    }

    private bool PlanInsertedMixer(Stage stage, int stageIdx, double upstreamFrequencyMhz, double bandwidthMhz, bool replaceExisting = false)
    {
        if (stage.Mixer == null) return true;
        bool Feasible(double targetIf) => SpurEngine.IsIfAchievableAcrossSpan(
                upstreamFrequencyMhz, upstreamFrequencyMhz, targetIf, stage.Mixer.Mode, bandwidthMhz * 0.5, sweptLo: false)
            && SpurEngine.ComputeLoForTargetIf(upstreamFrequencyMhz, targetIf, stage.Mixer.Mode).HasValue
            && IsCandidateValidForDownstreamStages(targetIf);

        if (Feasible(stage.Mixer.TargetIfMhz)) return true;
        double[] candidates = stage.Mixer.Mode.IsUpConversion()
            ? [1200.0, 2400.0, 3600.0, 6000.0, 8000.0, 10000.0, 12000.0, 15000.0, 18000.0, 24000.0, 30000.0, upstreamFrequencyMhz + 2000.0]
            : [70.0, 140.0, 300.0, 400.0, 750.0, 1200.0, 1500.0, 2400.0, 3600.0, 5100.0];
        foreach (double candidate in candidates.OrderBy(value => Math.Abs(value - stage.Mixer.TargetIfMhz)))
        {
            if (!Feasible(candidate)) continue;
            stage.Mixer.TargetIfMhz = candidate;
            stage.Mixer.LoFreqMhz = SpurEngine.ComputeLoForTargetIf(upstreamFrequencyMhz, candidate, stage.Mixer.Mode)!.Value;
            return true;
        }

        return false;
        bool IsCandidateValidForDownstreamStages(double targetIf)
        {
            var trial = Project.Clone();
            var trialMixer = stage.Mixer.Clone();
            trialMixer.TargetIfMhz = targetIf;
            trialMixer.LoFreqMhz = SpurEngine.ComputeLoForTargetIf(upstreamFrequencyMhz, targetIf, trialMixer.Mode) ?? trialMixer.LoFreqMhz;
            trialMixer.AutoTrackLo = false;
            var candidateStage = stage.Clone();
            candidateStage.Mixer = trialMixer;
            if (replaceExisting && stageIdx >= 0 && stageIdx < trial.Stages.Count)
            {
                trial.Stages[stageIdx] = candidateStage;
                foreach (var opSt in trial.States) opSt.StageLoOverrides.Remove(candidateStage.Id);
            }
            else
            {
                trial.Stages.Insert(stageIdx, candidateStage);
            }
            var evaluation = CascadeEngine.EvaluateState(trial, trial.ActiveState, null, S2pMap);
            return evaluation.Summary.ArchitectureWarningCount == 0;
        }
    }

    public void InsertStageAt(StageKind kind, int insertAt, FilterType? filterType = null)
    {
        int pos = Math.Clamp(insertAt, 0, Project.Stages.Count);
        double upstreamFreq = ResolveUpstreamFreqMhz(pos);
        bool hasDownstreamMixer = false;
        for (int i = pos; i < Project.Stages.Count; i++)
            if (Project.Stages[i].Mixer != null && !Project.Stages[i].Bypassed) { hasDownstreamMixer = true; break; }

        var st = Stage.DefaultForKind(kind, AllocateNextId("stage"));
        if (kind == StageKind.Filter && filterType.HasValue)
        {
            st.FilterType = filterType.Value;
            st.Name = filterType.Value switch
            {
                FilterType.LowPass => Loc.Get("FilterName.LowPass"),
                FilterType.HighPass => Loc.Get("FilterName.HighPass"),
                FilterType.BandStop => Loc.Get("FilterName.BandStop"),
                _ => Loc.Get("FilterName.BandPass")
            };
            st.PartNumber = $"{filterType.Value.ShortLabel()}-CUSTOM";
        }
        if (kind == StageKind.SwitchFilterBank)
        {
            var fb = st.EnsureFilterBank();
            int matchIdx = fb.Channels.FindIndex(c => c.Enabled && c.CoversFrequency(upstreamFreq));
            if (matchIdx >= 0) fb.ActiveChannel = matchIdx;
            st.SyncFromActiveFilterBankChannel(upstreamFreq);
        }
        if (kind == StageKind.Mixer)
        {
            st.Mixer ??= new MixerSpec();
            InitializeSmartMixerParams(st.Mixer, upstreamFreq, Project.Config.Direction, hasDownstreamMixer, Project.EffectiveConfig(Project.ActiveState).BandwidthMhz);
        }
        bool mixerPlanIsValid = kind != StageKind.Mixer || PlanInsertedMixer(st, pos, upstreamFreq, Project.EffectiveConfig(Project.ActiveState).BandwidthMhz);
        PushUndo();
        Project.Stages.Insert(pos, st);
        SelectedStageIndex = pos;
        StatusMessage = mixerPlanIsValid
            ? Loc.Format("Ctrl.StageInserted", pos + 1, st.Name)
            : Loc.Format("Ctrl.StageInsertedIfPending", pos + 1, st.Name, st.Mixer!.TargetIfMhz.ToString("0.###", CultureInfo.InvariantCulture));
        Notify();
    }

    /// <summary>1-click insert a real datasheet component from the library at <paramref name="insertAt"/> with auto S2P attach and smart mixer/SFB setup.</summary>
    public void InsertStageFromLibrary(LibraryEntry entry, int insertAt)
    {
        int pos = Math.Clamp(insertAt, 0, Project.Stages.Count);
        double upstreamFreq = ResolveUpstreamFreqMhz(pos);
        bool hasDownstreamMixer = false;
        for (int i = pos; i < Project.Stages.Count; i++)
            if (Project.Stages[i].Mixer != null && !Project.Stages[i].Bypassed) { hasDownstreamMixer = true; break; }

        var st = entry.Stage.Clone();
        PresetTextLocalizer.LocalizeStageInPlace(st);
        st.Id = AllocateNextId("stage");
        if (string.IsNullOrWhiteSpace(st.Vendor) && !string.IsNullOrWhiteSpace(entry.Vendor))
            st.Vendor = entry.Vendor;
        if (st.Kind == StageKind.SwitchFilterBank)
        {
            var fb = st.EnsureFilterBank();
            int matchIdx = fb.Channels.FindIndex(c => c.Enabled && c.CoversFrequency(upstreamFreq));
            if (matchIdx >= 0) fb.ActiveChannel = matchIdx;
            st.SyncFromActiveFilterBankChannel(upstreamFreq);
        }
        if (st.Kind == StageKind.Mixer)
        {
            st.Mixer ??= new MixerSpec();
            InitializeSmartMixerParams(st.Mixer, upstreamFreq, Project.Config.Direction, hasDownstreamMixer, Project.EffectiveConfig(Project.ActiveState).BandwidthMhz);
        }

        bool mixerPlanIsValid = st.Mixer == null || PlanInsertedMixer(st, pos, upstreamFreq, Project.EffectiveConfig(Project.ActiveState).BandwidthMhz);
        PushUndo();
        Project.Stages.Insert(pos, st);
        string? s2pFull = st.Kind == StageKind.SwitchFilterBank ? null : Library.ResolveAssetFullPath(entry.DefaultS2pAsset);
        string? storedS2p = !string.IsNullOrEmpty(s2pFull) && System.IO.File.Exists(s2pFull) ? s2pFull : null;
        bool s2pLoaded = SyncStageS2pSilently(st.Id, storedS2p);
        SelectedStageIndex = pos;
        StatusMessage = !mixerPlanIsValid
            ? Loc.Format("Ctrl.LibInsertedIfPending", pos + 1, st.PartNumber, st.Mixer!.TargetIfMhz.ToString("0.###", CultureInfo.InvariantCulture))
            : s2pLoaded
                ? Loc.Format("Ctrl.LibInsertedS2p", pos + 1, st.PartNumber)
                : Loc.Format("Ctrl.LibInserted", pos + 1, st.PartNumber);
        Notify();
    }

    /// <summary>1-click replace an existing chain stage with a real datasheet component from the library (preserving stage position, group, and frequency plan when replacing a mixer).</summary>
    public void ReplaceStageFromLibrary(int stageIdx, LibraryEntry entry)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        var oldStage = Project.Stages[stageIdx];
        double upstreamFreq = ResolveUpstreamFreqMhz(stageIdx);
        bool hasDownstreamMixer = false;
        for (int i = stageIdx + 1; i < Project.Stages.Count; i++)
            if (Project.Stages[i].Mixer != null && !Project.Stages[i].Bypassed) { hasDownstreamMixer = true; break; }

        var next = entry.Stage.Clone();
        PresetTextLocalizer.LocalizeStageInPlace(next);
        next.Id = oldStage.Id;
        if (string.IsNullOrWhiteSpace(next.Vendor) && !string.IsNullOrWhiteSpace(entry.Vendor))
            next.Vendor = entry.Vendor;
        if (!string.IsNullOrWhiteSpace(oldStage.Group))
            next.Group = oldStage.Group;

        if (next.Kind == StageKind.Mixer)
        {
            next.Mixer ??= new MixerSpec();
            if (oldStage.Mixer != null)
            {
                // Preserve existing frequency plan (Mode/LO/TargetIf/AutoTrack) while taking new part's SpurTable & LO drive
                next.Mixer.Mode = oldStage.Mixer.Mode;
                next.Mixer.LoFreqMhz = oldStage.Mixer.LoFreqMhz;
                next.Mixer.TargetIfMhz = oldStage.Mixer.TargetIfMhz;
                next.Mixer.AutoTrackLo = oldStage.Mixer.AutoTrackLo;
            }
            else
            {
                InitializeSmartMixerParams(next.Mixer, upstreamFreq, Project.Config.Direction, hasDownstreamMixer, Project.EffectiveConfig(Project.ActiveState).BandwidthMhz);
            }
        }
        else if (next.Kind == StageKind.SwitchFilterBank)
        {
            var fb = next.EnsureFilterBank();
            int matchIdx = fb.Channels.FindIndex(c => c.Enabled && c.CoversFrequency(upstreamFreq));
            if (matchIdx >= 0) fb.ActiveChannel = matchIdx;
            next.SyncFromActiveFilterBankChannel(upstreamFreq);
        }

        bool mixerPlanIsValid = oldStage.Mixer != null || next.Mixer == null || PlanInsertedMixer(next, stageIdx, upstreamFreq, Project.EffectiveConfig(Project.ActiveState).BandwidthMhz, replaceExisting: true);
        PushUndo();
        // Clear stale state overrides for this stage if kind changed, SFB was replaced, or deltas came from previous part
        foreach (var opState in Project.States)
        {
            opState.StageGainDeltas.Remove(oldStage.Id);
            opState.StageNfDeltas.Remove(oldStage.Id);
            if (oldStage.Kind != next.Kind || next.Kind == StageKind.SwitchFilterBank)
                opState.StageChannelOverrides.Remove(oldStage.Id);
            if (oldStage.Kind != next.Kind)
                opState.StageLoOverrides.Remove(oldStage.Id);
        }

        Project.Stages[stageIdx] = next;
        if (oldStage.Mixer != null && next.Mixer == null)
            PruneOrphanPhaseNoiseProfiles();
        string? s2pFull = next.Kind == StageKind.SwitchFilterBank ? null : Library.ResolveAssetFullPath(entry.DefaultS2pAsset);
        string? storedS2p = !string.IsNullOrEmpty(s2pFull) && System.IO.File.Exists(s2pFull) ? s2pFull : null;
        bool s2pLoaded = SyncStageS2pSilently(next.Id, storedS2p);
        SelectedStageIndex = stageIdx;
        StatusMessage = !mixerPlanIsValid
            ? Loc.Format("Ctrl.LibReplacedIfPending", stageIdx + 1, next.PartNumber, next.Mixer!.TargetIfMhz.ToString("0.###", CultureInfo.InvariantCulture))
            : s2pLoaded
                ? Loc.Format("Ctrl.LibReplacedS2p", stageIdx + 1, next.PartNumber)
                : Loc.Format("Ctrl.LibReplaced", stageIdx + 1, next.PartNumber);
        Notify();
    }

    public void DuplicateSelectedStage()
    {
        if (SelectedStageIndex < 0 || SelectedStageIndex >= Project.Stages.Count) return;
        PushUndo();
        var orig = Project.Stages[SelectedStageIndex];
        var copy = orig.Clone();
        copy.Id = AllocateNextId("stage");
        copy.Name += Loc.Get("Ctrl.CopySuffix");
        foreach (var state in Project.States)
            state.CopyStageOverrides(orig.Id, copy.Id);
        if (orig.Mixer != null && Project.PhaseNoiseProfiles != null)
        {
            var srcPn = Project.PhaseNoiseProfiles.FirstOrDefault(p => p != null && string.Equals(p.StageId, orig.Id, StringComparison.Ordinal));
            if (srcPn != null)
            {
                var dupPn = srcPn.Clone();
                dupPn.StageId = copy.Id;
                Project.PhaseNoiseProfiles.Add(dupPn);
            }
        }
        if (S2pMap.TryGetValue(orig.Id, out var ts))
        {
            S2pMap[copy.Id] = ts;
            S2pRev++;
        }
        int insertAt = Math.Clamp(SelectedStageIndex + 1, 0, Project.Stages.Count);
        Project.Stages.Insert(insertAt, copy);
        SelectedStageIndex = insertAt;
        StatusMessage = Loc.Format("Ctrl.StageDuplicated", insertAt + 1);
        Notify();
    }

    public bool DeleteStageAt(int idx)
    {
        if (idx < 0 || idx >= Project.Stages.Count) return false;
        if (Project.Stages.Count <= 1)
        {
            SetStatus(Loc.Get("Ctrl.MinOneStage"), StatusSeverity.Warning);
            Notify();
            return false;
        }
        PushUndo();
        var removed = Project.Stages[idx];
        Project.Stages.RemoveAt(idx);
        if (S2pMap.Remove(removed.Id)) S2pRev++;
        // Clean up orphan state dictionary keys for deleted stage
        foreach (var opState in Project.States)
        {
            opState.StageGainDeltas.Remove(removed.Id);
            opState.StageNfDeltas.Remove(removed.Id);
            opState.StageBypassOverrides.Remove(removed.Id);
            opState.StageChannelOverrides.Remove(removed.Id);
            opState.StageLoOverrides.Remove(removed.Id);
        }
        if (removed.Mixer != null)
            PruneOrphanPhaseNoiseProfiles();
        SelectedStageIndex = Math.Clamp(idx, 0, Project.Stages.Count - 1);
        StatusMessage = Loc.Format("Ctrl.StageDeleted", idx + 1, removed.Name);
        Notify();
        return true;
    }

    public void MoveStage(int fromIdx, int toIdx)
    {
        if (fromIdx < 0 || fromIdx >= Project.Stages.Count) return;
        int clamped = Math.Clamp(toIdx, 0, Project.Stages.Count - 1);
        if (fromIdx == clamped) return;
        PushUndo();
        var item = Project.Stages[fromIdx];
        Project.Stages.RemoveAt(fromIdx);
        Project.Stages.Insert(clamped, item);
        SelectedStageIndex = clamped;
        StatusMessage = Loc.Format("Ctrl.StageMoved", item.Name, clamped + 1);
        Notify();
    }

    public void ToggleBypassAt(int idx)
    {
        if (idx < 0 || idx >= Project.Stages.Count) return;
        PushUndo();
        var s = Project.Stages[idx];
        if (Project.ActiveState > 0 && Project.ActiveState < Project.States.Count)
        {
            var st = Project.States[Project.ActiveState];
            bool cur = st.StageBypassOverrides.TryGetValue(s.Id, out bool ov) ? ov : s.Bypassed;
            st.StageBypassOverrides[s.Id] = !cur;
        }
        else
        {
            bool current = s.Bypassed;
            if (Project.States.Count > 0 && Project.States[0].StageBypassOverrides.Remove(s.Id, out bool nominal))
                current = nominal;
            s.Bypassed = !current;
        }
        Notify();
    }

    private (double BaseGainDb, bool FromS2p, double FilterDeltaDb) ResolveStageBaseGainDb(int idx, Stage s, EvaluationResult ev)
    {
        var effCfg = Project.EffectiveConfig(Project.ActiveState);
        if (effCfg.FollowS2pInCascade
            && s.Kind != StageKind.SwitchFilterBank
            && S2pMap.TryGetValue(s.Id, out var ts)
            && ts.Points.Count > 0)
        {
            double freqInMhz = idx < ev.Stages.Count ? ev.Stages[idx].FreqInMhz : effCfg.CenterFreqMhz;
            return (S2pPoint.ComplexDb(ts.SampleAt(freqInMhz).S21), true, 0.0);
        }
        double filterDeltaDb = 0.0;
        if (s.Kind == StageKind.Filter && s.FilterApplyOutOfBandRejection)
        {
            double freqInMhz = idx < ev.Stages.Count ? ev.Stages[idx].FreqInMhz : effCfg.CenterFreqMhz;
            double d = SParamEngine.ComputeStageFilterDeltaDb(freqInMhz, s, freqInMhz, effCfg.BandwidthMhz);
            if (d < 0.0) filterDeltaDb = d;
        }
        double baseGain = s.Kind == StageKind.Coupler
            ? s.EffectiveCouplerBaseGainDb()
            : (s.Kind.IsPassive() ? Math.Min(s.GainDb, 0.0) + filterDeltaDb : s.GainDb);
        return (baseGain, false, filterDeltaDb);
    }

    private (double BaseNfDb, bool FromS2p) ResolveStageBaseNfDb(int idx, Stage s, EvaluationResult ev)
    {
        var effCfg = Project.EffectiveConfig(Project.ActiveState);
        if (effCfg.FollowS2pInCascade
            && s.Kind != StageKind.SwitchFilterBank
            && S2pMap.TryGetValue(s.Id, out var ts)
            && ts.Points.Count > 0)
        {
            double freqInMhz = idx < ev.Stages.Count ? ev.Stages[idx].FreqInMhz : effCfg.CenterFreqMhz;
            double? s2pNf = ts.SampleNoiseFigure50OhmDb(freqInMhz);
            if (s2pNf.HasValue)
                return (s2pNf.Value, true);
        }
        return (s.NfDb, false);
    }

    private static void ShiftInputReferredOutputIps(Stage s, double gainShiftDb)
    {
        if (!s.IsInputReferredNonlinear() || Math.Abs(gainShiftDb) < 1e-9) return;
        if (s.Oip3Dbm.HasValue) s.Oip3Dbm = Math.Round((s.Oip3Dbm.Value + gainShiftDb) * 100.0) / 100.0;
        if (s.Oip2Dbm.HasValue) s.Oip2Dbm = Math.Round((s.Oip2Dbm.Value + gainShiftDb) * 100.0) / 100.0;
        if (s.Op1dbDbm.HasValue && s.Kind != StageKind.Limiter)
            s.Op1dbDbm = Math.Round((s.Op1dbDbm.Value + gainShiftDb) * 100.0) / 100.0;
    }

    /// <summary>Set attenuation (positive dB) for a tunable DSA / VVA attenuator, state-aware.</summary>
    public void SetAttenuationAt(int idx, double attenDb)
    {
        if (idx < 0 || idx >= Project.Stages.Count) return;
        var s = Project.Stages[idx];
        if (!s.IsTunableAttenuator()) return;

        double rawAtten = Math.Clamp(Math.Abs(attenDb), 0.0, 120.0);
        // B-P1-05: Quantize DSA attenuation strictly to legal hardware step multiples when applying from AGC/UI
        if (s.EffectiveAttenuatorType() == AttenuatorType.Dsa)
        {
            double dsaStep = s.EffectiveAttenStepDb();
            if (double.IsFinite(dsaStep) && dsaStep >= 0.05)
                rawAtten = Math.Round(rawAtten / dsaStep) * dsaStep;
        }
        double clampedAtten = Math.Clamp(Math.Round(rawAtten * 10000.0) / 10000.0, 0.0, 120.0);
        double targetGain = -clampedAtten;

        var ev = GetCachedEval();
        if (idx < ev.Stages.Count && ev.Stages[idx].Bypassed) return;
        if (idx < ev.Stages.Count && Math.Abs(ev.Stages[idx].StageGainDb - targetGain) < 1e-4)
            return;

        var (baseGainDb, fromS2p, _) = ResolveStageBaseGainDb(idx, s, ev);
        PushUndo();
        if (Project.ActiveState > 0 && Project.ActiveState < Project.States.Count)
        {
            var st = Project.States[Project.ActiveState];
            double delta = Math.Round((targetGain - baseGainDb) * 100.0) / 100.0;
            if (Math.Abs(delta) < 1e-6) st.StageGainDeltas.Remove(s.Id);
            else st.StageGainDeltas[s.Id] = delta;
            StatusMessage = Loc.Format("Ctrl.AttenState", idx + 1, s.Name, clampedAtten.ToString("0.##", CultureInfo.InvariantCulture), st.Name);
        }
        else if (fromS2p)
        {
            if (Project.States.Count == 0)
            {
                Project.States.Add(new OperatingState { Name = Loc.Get("Side.NominalState") });
                Project.ActiveState = 0;
            }
            var st0 = Project.States[0];
            double delta = Math.Round((targetGain - baseGainDb) * 100.0) / 100.0;
            if (Math.Abs(delta) < 1e-6) st0.StageGainDeltas.Remove(s.Id);
            else st0.StageGainDeltas[s.Id] = delta;
            StatusMessage = Loc.Format("Ctrl.AttenS2p", idx + 1, s.Name, clampedAtten.ToString("0.##", CultureInfo.InvariantCulture));
        }
        else
        {
            double oldGain = s.GainDb;
            s.GainDb = targetGain;
            s.NfDb = clampedAtten;
            ShiftInputReferredOutputIps(s, targetGain - oldGain);
            if (Project.States.Count > 0)
                Project.States[0].StageGainDeltas.Remove(s.Id);
            StatusMessage = Loc.Format("Ctrl.AttenNominal", idx + 1, s.Name, clampedAtten.ToString("0.##", CultureInfo.InvariantCulture));
        }
        Notify();
    }

    /// <summary>Step attenuation by +/- step dB (positive increases attenuation) for a tunable DSA / VVA attenuator.</summary>
    public void StepAttenuationAt(int idx, double deltaAttenDb)
    {
        if (idx < 0 || idx >= Project.Stages.Count) return;
        var s = Project.Stages[idx];
        if (!s.IsTunableAttenuator()) return;

        var ev = GetCachedEval();
        if (idx < ev.Stages.Count && ev.Stages[idx].Bypassed) return;
        double curAtten = idx < ev.Stages.Count ? Math.Max(-ev.Stages[idx].StageGainDb, 0.0) : Math.Max(-s.GainDb, 0.0);
        SetAttenuationAt(idx, Math.Max(curAtten + deltaAttenDb, 0.0));
    }

    /// <summary>Directly edit stage gain (dB) inline from the cascade table, respecting passive limits and active state.</summary>
    public bool SetStageGainInline(int idx, double newGainDb)
    {
        if (idx < 0 || idx >= Project.Stages.Count) return false;
        var s = Project.Stages[idx];
        if (s.Kind == StageKind.SwitchFilterBank) return false;

        var ev = GetCachedEval();
        if (idx < ev.Stages.Count && ev.Stages[idx].Bypassed) return false;

        double target = Math.Round(newGainDb * 100.0) / 100.0;
        bool autoNegatedPassive = false;
        if (s.Kind.IsPassive() && target > 0.0)
        {
            target = -target;
            autoNegatedPassive = true;
        }
        bool clampedCouplerFloor = false;
        if (s.Kind == StageKind.Coupler)
        {
            double floorDb = s.CouplerMaxGainDb();
            if (target > floorDb)
            {
                target = Math.Round(floorDb * 100.0) / 100.0;
                clampedCouplerFloor = true;
            }
        }

        if (idx < ev.Stages.Count && Math.Abs(ev.Stages[idx].StageGainDb - target) < 1e-4)
        {
            if (autoNegatedPassive || clampedCouplerFloor)
            {
                string tStr = target.ToString("0.##", CultureInfo.InvariantCulture);
                StatusMessage = clampedCouplerFloor
                    ? Loc.Format("Ctrl.CouplerFloor", idx + 1, tStr)
                    : Loc.Format("Ctrl.PassiveFloor", idx + 1, tStr);
                Notify();
            }
            return false;
        }

        var (baseGainDb, fromS2p, filterDeltaDb) = ResolveStageBaseGainDb(idx, s, ev);
        bool clampedByFilterRej = false;
        double nominalTarget = target;
        if (Project.ActiveState == 0 && !fromS2p && filterDeltaDb < -1e-9)
        {
            double rawNom = Math.Round((target - filterDeltaDb) * 100.0) / 100.0;
            if (rawNom > 0.0)
            {
                nominalTarget = 0.0;
                clampedByFilterRej = true;
            }
            else
            {
                nominalTarget = rawNom;
            }
            if (Math.Abs(nominalTarget - s.GainDb) < 1e-6 && (Project.States.Count == 0 || !Project.States[0].StageGainDeltas.ContainsKey(s.Id)))
            {
                StatusMessage = Loc.Format("Ctrl.FilterLossZero", idx + 1, filterDeltaDb.ToString("0.##", CultureInfo.InvariantCulture));
                Notify();
                return false;
            }
        }

        PushUndo();
        var inv = CultureInfo.InvariantCulture;
        if (Project.ActiveState > 0 && Project.ActiveState < Project.States.Count)
        {
            var st = Project.States[Project.ActiveState];
            double delta = Math.Round((target - baseGainDb) * 100.0) / 100.0;
            if (Math.Abs(delta) < 1e-6) st.StageGainDeltas.Remove(s.Id);
            else st.StageGainDeltas[s.Id] = delta;
            StatusMessage = autoNegatedPassive
                ? Loc.Format("Ctrl.PassiveLossState", idx + 1, target.ToString("0.##", inv), st.Name)
                : Loc.Format("Ctrl.GainState", idx + 1, target.ToString("+0.##;-0.##;0.0", inv), st.Name);
        }
        else if (fromS2p)
        {
            if (Project.States.Count == 0)
            {
                Project.States.Add(new OperatingState { Name = Loc.Get("Side.NominalState") });
                Project.ActiveState = 0;
            }
            var st0 = Project.States[0];
            double delta = Math.Round((target - baseGainDb) * 100.0) / 100.0;
            if (Math.Abs(delta) < 1e-6) st0.StageGainDeltas.Remove(s.Id);
            else st0.StageGainDeltas[s.Id] = delta;
            StatusMessage = autoNegatedPassive
                ? Loc.Format("Ctrl.PassiveLossS2p", idx + 1, target.ToString("0.##", inv))
                : Loc.Format("Ctrl.GainS2p", idx + 1, target.ToString("+0.##;-0.##;0.0", inv));
        }
        else
        {
            double oldGain = s.GainDb;
            s.GainDb = nominalTarget;
            if (s.Kind.IsPassive()) s.NfDb = Math.Max(-nominalTarget, 0.0);
            ShiftInputReferredOutputIps(s, nominalTarget - oldGain);
            if (Project.States.Count > 0) Project.States[0].StageGainDeltas.Remove(s.Id);
            StatusMessage = clampedByFilterRej
                ? Loc.Format("Ctrl.FilterLossZeroEff", idx + 1, filterDeltaDb.ToString("0.##", inv))
                : filterDeltaDb < -1e-9
                    ? Loc.Format("Ctrl.FilterLossNomEff", idx + 1, nominalTarget.ToString("0.##", inv), (nominalTarget + filterDeltaDb).ToString("0.##", inv))
                    : autoNegatedPassive
                        ? Loc.Format("Ctrl.PassiveLossNeg", idx + 1, nominalTarget.ToString("0.##", inv))
                        : Loc.Format("Ctrl.GainNom", idx + 1, nominalTarget.ToString("+0.##;-0.##;0.0", inv));
        }
        Notify();
        return true;
    }

    /// <summary>Directly edit active-stage noise figure (dB) inline from the cascade table.</summary>
    public bool SetStageNfInline(int idx, double newNfDb)
    {
        if (idx < 0 || idx >= Project.Stages.Count) return false;
        var s = Project.Stages[idx];
        if (s.Kind.IsPassive()) return false;

        var ev = GetCachedEval();
        if (idx < ev.Stages.Count && ev.Stages[idx].Bypassed) return false;

        double target = Math.Max(Math.Round(newNfDb * 100.0) / 100.0, 0.0);
        double imgPenalty = s.Mixer?.NfMode == MixerNfMode.DsbToSsb ? 10.0 * Math.Log10(2.0) : 0.0;
        double baseTarget = Math.Max(Math.Round((target - imgPenalty) * 100.0) / 100.0, 0.0);
        double effectiveTarget = Math.Round((baseTarget + imgPenalty) * 100.0) / 100.0;
        if (idx < ev.Stages.Count && Math.Abs(ev.Stages[idx].StageNfDb - (baseTarget + imgPenalty)) < 1e-4)
            return false;

        var (baseNfDb, fromS2p) = ResolveStageBaseNfDb(idx, s, ev);

        PushUndo();
        if (Project.ActiveState > 0 && Project.ActiveState < Project.States.Count)
        {
            var st = Project.States[Project.ActiveState];
            double delta = Math.Round((baseTarget - baseNfDb) * 100.0) / 100.0;
            if (Math.Abs(delta) < 1e-6) st.StageNfDeltas.Remove(s.Id);
            else st.StageNfDeltas[s.Id] = delta;
            StatusMessage = Loc.Format("Ctrl.NfState", idx + 1, effectiveTarget.ToString("0.##", CultureInfo.InvariantCulture), st.Name);
        }
        else if (fromS2p)
        {
            if (Project.States.Count == 0)
            {
                Project.States.Add(new OperatingState { Name = Loc.Get("Side.NominalState") });
                Project.ActiveState = 0;
            }
            var st0 = Project.States[0];
            double delta = Math.Round((baseTarget - baseNfDb) * 100.0) / 100.0;
            if (Math.Abs(delta) < 1e-6) st0.StageNfDeltas.Remove(s.Id);
            else st0.StageNfDeltas[s.Id] = delta;
            StatusMessage = Loc.Format("Ctrl.NfS2p", idx + 1, effectiveTarget.ToString("0.##", CultureInfo.InvariantCulture));
        }
        else
        {
            s.NfDb = baseTarget;
            if (Project.States.Count > 0) Project.States[0].StageNfDeltas.Remove(s.Id);
            StatusMessage = $"S{idx + 1} NF → {effectiveTarget:0.##} dB";
        }
        Notify();
        return true;
    }

    /// <summary>Directly edit stage OIP3 (dBm) inline from the cascade table (null = ideal linear).</summary>
    public bool SetStageOip3Inline(int idx, double? newOip3Dbm)
    {
        if (idx < 0 || idx >= Project.Stages.Count) return false;
        var s = Project.Stages[idx];
        double? nominalTarget = newOip3Dbm;
        if (nominalTarget.HasValue && s.IsInputReferredNonlinear())
        {
            // CascadeView displays gain-shifted effective StageOip3Dbm; reverse gainShiftDb before storing nominal s.Oip3Dbm
            var ev = GetCachedEval();
            if (idx < ev.Stages.Count && !ev.Stages[idx].Bypassed)
            {
                double nomGainDb = s.Kind.IsPassive() ? Math.Min(s.GainDb, 0.0) : s.GainDb;
                double gainShiftDb = ev.Stages[idx].StageGainDb - nomGainDb;
                if (Math.Abs(gainShiftDb) > 1e-9)
                    nominalTarget = nominalTarget.Value - gainShiftDb;
            }
        }
        double? rounded = nominalTarget.HasValue ? Math.Round(nominalTarget.Value * 100.0) / 100.0 : null;
        if (s.Oip3Dbm == rounded) return false;
        PushUndo();
        s.Oip3Dbm = rounded;
        StatusMessage = newOip3Dbm.HasValue
            ? $"S{idx + 1} OIP3 → {newOip3Dbm.Value:+0.##;-0.##;0.0} dBm"
            : Loc.Format("Ctrl.Oip3Ideal", idx + 1);
        Notify();
        return true;
    }

    /// <summary>Directly edit stage OP1dB (dBm) inline from the cascade table (null = ideal linear).</summary>
    public bool SetStageOp1dbInline(int idx, double? newOp1dbDbm)
    {
        if (idx < 0 || idx >= Project.Stages.Count) return false;
        var s = Project.Stages[idx];
        double? nominalTarget = newOp1dbDbm;
        if (nominalTarget.HasValue && s.IsInputReferredNonlinear() && s.Kind != StageKind.Limiter)
        {
            var ev = GetCachedEval();
            if (idx < ev.Stages.Count && !ev.Stages[idx].Bypassed)
            {
                double nomGainDb = s.Kind.IsPassive() ? Math.Min(s.GainDb, 0.0) : s.GainDb;
                double gainShiftDb = ev.Stages[idx].StageGainDb - nomGainDb;
                if (Math.Abs(gainShiftDb) > 1e-9)
                    nominalTarget = nominalTarget.Value - gainShiftDb;
            }
        }
        double? rounded = nominalTarget.HasValue ? Math.Round(nominalTarget.Value * 100.0) / 100.0 : null;
        if (s.Op1dbDbm == rounded) return false;
        PushUndo();
        s.Op1dbDbm = rounded;
        StatusMessage = newOp1dbDbm.HasValue
            ? $"S{idx + 1} OP1dB → {newOp1dbDbm.Value:+0.##;-0.##;0.0} dBm"
            : Loc.Format("Ctrl.Op1dbIdeal", idx + 1);
        Notify();
        return true;
    }

    /// <summary>Directly edit stage name inline from the cascade table.</summary>
    public bool SetStageNameInline(int idx, string newName)
    {
        if (idx < 0 || idx >= Project.Stages.Count) return false;
        var s = Project.Stages[idx];
        string trimmed = (newName ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed) || s.Name == trimmed) return false;
        PushUndo();
        s.Name = trimmed;
        StatusMessage = Loc.Format("Ctrl.StageName", idx + 1, trimmed);
        Notify();
        return true;
    }

    public void ToggleCompressionPropagation()
    {
        PushUndo();
        Project.Config.EnableCompressionPropagation = !Project.Config.EnableCompressionPropagation;
        StatusMessage = Project.Config.EnableCompressionPropagation
            ? Loc.Get("Ctrl.CompPropOn")
            : Loc.Get("Ctrl.CompPropOff");
        Notify();
    }

    public void ToggleFollowS2pInCascade()
    {
        PushUndo();
        Project.Config.FollowS2pInCascade = !Project.Config.FollowS2pInCascade;
        // Clear any hidden State-0 S2P-relative inline deltas when leaving S2P-follow mode so nominal values stay clean
        if (!Project.Config.FollowS2pInCascade && Project.States.Count > 0)
        {
            foreach (var stageId in S2pMap.Keys)
            {
                Project.States[0].StageGainDeltas.Remove(stageId);
                Project.States[0].StageNfDeltas.Remove(stageId);
            }
        }
        StatusMessage = Project.Config.FollowS2pInCascade
            ? Loc.Get("Ctrl.FollowS2pOn")
            : Loc.Get("Ctrl.FollowS2pOff");
        Notify();
    }

    /// <summary>Directly edit stage functional group name inline from the cascade table.</summary>
    public bool SetStageGroupInline(int idx, string newGroup)
    {
        if (idx < 0 || idx >= Project.Stages.Count) return false;
        var s = Project.Stages[idx];
        string trimmed = (newGroup ?? "").Trim();
        if (s.Group == trimmed) return false;
        PushUndo();
        s.Group = trimmed;
        StatusMessage = Loc.Format("Ctrl.GroupChanged", idx + 1, string.IsNullOrEmpty(trimmed) ? Loc.Get("Ctrl.Ungrouped") : trimmed);
        Notify();
        return true;
    }

    public void SelectSfbChannel(int stageIdx, int channelIdx)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        var s = Project.Stages[stageIdx];
        if (s.Kind != StageKind.SwitchFilterBank) return;
        var fb = s.EnsureFilterBank();
        if (channelIdx < 0 || channelIdx >= fb.Channels.Count || !fb.Channels[channelIdx].Enabled) return;

        // Capture upstream frequency BEFORE PushUndo()/mutating fb so GetCachedEval() never caches a half-mutated SFB state.
        var preEv = GetCachedEval();
        double stageFreq = stageIdx < preEv.Stages.Count
            ? preEv.Stages[stageIdx].FreqInMhz
            : Project.EffectiveConfig(Project.ActiveState).CenterFreqMhz;

        PushUndo();
        if (Project.ActiveState > 0 && Project.ActiveState < Project.States.Count)
        {
            Project.States[Project.ActiveState].StageChannelOverrides[s.Id] = channelIdx;
        }
        else
        {
            fb.AutoSelectByFreq = false;
            fb.ActiveChannel = channelIdx;
            if (Project.States.Count > 0)
                Project.States[0].StageChannelOverrides.Remove(s.Id);
            s.SyncFromActiveFilterBankChannel(stageFreq);
        }
        var ch = fb.Channels[channelIdx];
        string stateTag = Project.ActiveState > 0 && Project.ActiveState < Project.States.Count
            ? Loc.Format("Ctrl.OnlyStateTag", Project.States[Project.ActiveState].Name)
            : "";
        StatusMessage = Loc.Format("Ctrl.SfbSelected", stageIdx + 1, ch.Name, ch.FreqRangeShort(),
            ch.InsertionLossDb.ToString("F1", CultureInfo.InvariantCulture), stateTag);
        Notify();
    }

    public void ToggleSfbAutoSelect(int stageIdx, bool autoSelect)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        var s = Project.Stages[stageIdx];
        if (s.Kind != StageKind.SwitchFilterBank) return;
        var ev = GetCachedEval();
        double stageFreq = stageIdx < ev.Stages.Count ? ev.Stages[stageIdx].FreqInMhz : Project.EffectiveConfig(Project.ActiveState).CenterFreqMhz;
        int resolvedIdx = stageIdx < ev.Stages.Count ? ev.Stages[stageIdx].ActiveSfbChannelIndex : -1;

        PushUndo();
        var fb = s.EnsureFilterBank();
        if (Project.ActiveState > 0 && Project.ActiveState < Project.States.Count)
        {
            var st = Project.States[Project.ActiveState];
            if (autoSelect)
                st.StageChannelOverrides.Remove(s.Id);
            else if (resolvedIdx >= 0 && resolvedIdx < fb.Channels.Count)
                st.StageChannelOverrides[s.Id] = resolvedIdx;
            StatusMessage = autoSelect
                ? Loc.Format("Ctrl.SfbOverrideAuto", stageIdx + 1, st.Name)
                : Loc.Format("Ctrl.SfbOverrideLocked", stageIdx + 1, st.Name);
        }
        else
        {
            fb.AutoSelectByFreq = autoSelect;
            if (Project.States.Count > 0)
                Project.States[0].StageChannelOverrides.Remove(s.Id);
            if (!autoSelect && resolvedIdx >= 0 && resolvedIdx < fb.Channels.Count)
                fb.ActiveChannel = resolvedIdx;
            s.SyncFromActiveFilterBankChannel(stageFreq);
            StatusMessage = autoSelect ? Loc.Format("Ctrl.SfbAutoOn", stageIdx + 1) : Loc.Format("Ctrl.SfbAutoOff", stageIdx + 1);
        }
        Notify();
    }

    public void AttachS2p(int stageIdx, string filePath)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        if (Project.Stages[stageIdx].Kind == StageKind.SwitchFilterBank)
        {
            StatusMessage = AppLanguage.Pick("开关滤波组使用多通道分段模型，不支持挂载单端口 S2P 文件", "Switch Filter Banks use multi-channel models and do not accept single S2P attachments");
            Notify();
            return;
        }
        var ts = ProjectStorage.LoadTouchstoneFile(filePath);
        PushUndo();
        ApplyStageS2p(Project.Stages[stageIdx], filePath, ts);
        StatusMessage = Loc.Format("Ctrl.S2pLoaded", stageIdx + 1, ts.Name);
        Notify();
    }

    public void ClearS2p(int stageIdx)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        PushUndo();
        ApplyStageS2p(Project.Stages[stageIdx], null, null);
        StatusMessage = Loc.Format("Ctrl.S2pCleared", stageIdx + 1);
        Notify();
    }

    // Commit the same parsed data used for validation and preview, without a second read after PushUndo.
    internal void ApplyStageS2p(Stage stage, string? path, Touchstone2Port? data)
    {
        stage.S2pPath = data != null && !string.IsNullOrWhiteSpace(path)
            ? ProjectStorage.ToPortableS2pPath(path, System.IO.Path.GetDirectoryName(CurrentFilePath))
            : null;
        stage.S2pEmbeddedText = data?.RawText is { Length: > 0 and <= ProjectStorage.MaxEmbeddedS2pChars } text ? text : null;
        if (Project.States.Count > 0)
        {
            // Clear State-0 S2P-relative inline offsets whenever S2P attachment is replaced or cleared
            Project.States[0].StageGainDeltas.Remove(stage.Id);
            Project.States[0].StageNfDeltas.Remove(stage.Id);
        }
        if (data != null)
        {
            S2pMap[stage.Id] = data;
            S2pRev++;
        }
        else if (S2pMap.Remove(stage.Id)) S2pRev++;
    }

    /// <summary>Silently binds or clears a stage's Touchstone S2P (accepts relative library path or full file path).</summary>
    public bool SyncStageS2pSilently(string stageId, string? filePath)
    {
        string? projectDir = !string.IsNullOrEmpty(CurrentFilePath) ? System.IO.Path.GetDirectoryName(CurrentFilePath) : null;
        string? resolved = ResolveStageS2pPath(filePath, projectDir);
        var st = Project.Stages.FirstOrDefault(x => x.Id == stageId);
        if (st == null) return false;
        Touchstone2Port? ts = null;
        if (!string.IsNullOrEmpty(resolved))
        {
            try { ts = ProjectStorage.LoadTouchstoneFile(resolved); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or FormatException or ArgumentException) { }
        }
        ApplyStageS2p(st, filePath, ts);
        return ts != null;
    }
}
