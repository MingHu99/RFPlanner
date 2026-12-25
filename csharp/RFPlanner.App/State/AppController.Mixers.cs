using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.State;

public sealed partial class AppController
{
    private bool IsSelectedActiveMixer(int stageIdx)
    {
        var eval = GetCachedEval();
        var mixerIndices = Project.Stages
            .Select((s, i) => (s, i))
            .Where(x => x.s.Mixer != null && (x.i >= eval.Stages.Count || !eval.Stages[x.i].Bypassed))
            .Select(x => x.i)
            .ToList();
        if (mixerIndices.Count == 0) return false;
        int sel = Math.Clamp(SelectedMixerListIdx, 0, mixerIndices.Count - 1);
        return mixerIndices[sel] == stageIdx;
    }

    public void SetMixerLoMhz(int stageIdx, double newLoMhz)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        var st = Project.Stages[stageIdx];
        var m = st.Mixer;
        if (m == null) return;
        bool isSelectedMixer = IsSelectedActiveMixer(stageIdx);
        double clamped = Math.Max(newLoMhz, 10.0);
        PushUndo();
        if (Project.ActiveState > 0 && Project.ActiveState < Project.States.Count)
        {
            Project.States[Project.ActiveState].StageLoOverrides[st.Id] = clamped;
            StatusMessage = $"已将 S{stageIdx + 1} 本振 LO 调至 {clamped:F1} MHz（仅 {Project.States[Project.ActiveState].Name}）";
        }
        else
        {
            m.AutoTrackLo = false;
            m.LoFreqMhz = clamped;
            if (Project.States.Count > 0) Project.States[0].StageLoOverrides.Remove(st.Id);
            StatusMessage = $"已将 S{stageIdx + 1} 本振 LO 调至 {m.LoFreqMhz:F1} MHz";
        }
        if (isSelectedMixer)
            ResetSpurViewportZoom(includeWhatIf: false);
        Notify();
    }

    // Validate a WhatIF proposal on a copy, including the actual operating point and fixed downstream LOs.
    internal string? CandidateWarning(int stageIdx, double targetIf, double lo)
    {
        var candidate = Project.Clone();
        ApplyTarget(candidate, stageIdx, targetIf, lo);
        var before = GetCachedEval();
        var after = CascadeEngine.EvaluateChain(candidate, S2pMap);
        for (int i = stageIdx; i < after.Stages.Count; i++)
        {
            if (after.Stages[i].ArchitectureWarning is string warning
                && (i == stageIdx || before.Stages[i].ArchitectureWarning == null))
                return warning;
        }
        return null;
    }

    private static void ApplyTarget(ChainProject project, int index, double targetIf, double lo)
    {
        var stage = project.Stages[index];
        if (project.ActiveState > 0 && project.ActiveState < project.States.Count)
        {
            project.States[project.ActiveState].StageLoOverrides[stage.Id] = lo;
            return;
        }
        stage.Mixer!.TargetIfMhz = targetIf;
        stage.Mixer.LoFreqMhz = lo;
        if (project.States.Count > 0) project.States[0].StageLoOverrides.Remove(stage.Id);
    }

    public bool SetMixerTargetIfMhz(
        int stageIdx,
        double targetIfMhz,
        double refInputFreqMhz,
        double? rfStartMhz = null,
        double? rfStopMhz = null,
        double? ifBwMhz = null,
        bool? autoTrackLoOverride = null)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return false;
        var st = Project.Stages[stageIdx];
        var m = st.Mixer;
        if (m == null) return false;
        bool isSelectedMixer = IsSelectedActiveMixer(stageIdx);
        double clampedIf = Math.Max(targetIfMhz, 0.1);
        double? lo = SpurEngine.ComputeLoForTargetIf(refInputFreqMhz, clampedIf, m.Mode);
        if (!lo.HasValue)
        {
            StatusMessage = m.Mode == MixerMode.LowSideDown
                ? $"低本振模式下目标中频 {clampedIf:0.#} MHz 需小于输入射频 {refInputFreqMhz:0.#} MHz"
                : $"上变频模式下目标输出 {clampedIf:0.#} MHz 需大于输入频率 {refInputFreqMhz:0.#} MHz";
            Notify();
            return false;
        }
        double bw = Math.Max(ifBwMhz ?? Project.EffectiveConfig(Project.ActiveState).BandwidthMhz, 1e-5);
        double start = rfStartMhz ?? (refInputFreqMhz - 0.5 * bw);
        double stop = rfStopMhz ?? (refInputFreqMhz + 0.5 * bw);
        double span = Math.Abs(stop - start);
        bool swept = SpurEngine.ShouldUseSweptLo(autoTrackLoOverride ?? m.AutoTrackLo, span, bw);
        if (!SpurEngine.IsIfAchievableAcrossSpan(start, stop, clampedIf, m.Mode, 0.5 * bw, swept))
        {
            double limit = 0.5 * (swept ? bw : Math.Max(bw, span));
            string reason = clampedIf <= limit + 1e-6
                ? $"通带跨越或触及直流，输出中心需高于 {limit:0.######} MHz"
                : "请检查扫频范围内的本振是否始终达到 10 MHz";
            SetStatus($"S{stageIdx + 1} 目标 {clampedIf:0.######} MHz 不可实现，{reason}", StatusSeverity.Warning);
            Notify();
            return false;
        }
        if (CandidateWarning(stageIdx, clampedIf, lo.Value) is string warning)
        {
            SetStatus($"目标未应用，{warning}", StatusSeverity.Warning);
            Notify();
            return false;
        }
        PushUndo();
        ApplyTarget(Project, stageIdx, clampedIf, lo.Value);
        string scope = Project.ActiveState > 0 && Project.ActiveState < Project.States.Count
            ? $"，仅 {Project.States[Project.ActiveState].Name}" : "";
        StatusMessage = $"已设 S{stageIdx + 1} 目标中频 {clampedIf:0.#} MHz（LO = {lo.Value:0.#} MHz{scope}）";
        if (isSelectedMixer)
        {
            SpurIfCenterMhz = clampedIf;
            ResetSpurViewportZoom(includeWhatIf: false);
        }
        Notify();
        return true;
    }

    public void SetMixerMode(int stageIdx, MixerMode mode, double refInputFreqMhz, double? keepIfMhz = null)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        var st = Project.Stages[stageIdx];
        var m = st.Mixer;
        if (m == null || m.Mode == mode) return;

        // Capture true pre-mutation effective LO (honoring AutoTrackLo & active state overrides) before mutating
        bool isSelectedMixer = IsSelectedActiveMixer(stageIdx);
        var preEval = GetCachedEval();
        bool isNonNominal = Project.ActiveState > 0 && Project.ActiveState < Project.States.Count;
        double currentEffLo = Math.Max(
            (stageIdx < preEval.Stages.Count ? preEval.Stages[stageIdx].EffectiveLoFreqMhz : null) ?? m.LoFreqMhz,
            10.0);

        double nomInFreq = refInputFreqMhz;
        double nomEffLo = currentEffLo;
        double nomEffIf = (stageIdx < preEval.Stages.Count && !preEval.Stages[stageIdx].Bypassed)
            ? preEval.Stages[stageIdx].FreqOutMhz
            : SpurEngine.ComputeOutputFreq(nomInFreq, nomEffLo, m.Mode);
        if (isNonNominal)
        {
            var nomEval = CascadeEngine.EvaluateState(Project, 0, null, S2pMap);
            nomInFreq = stageIdx < nomEval.Stages.Count ? nomEval.Stages[stageIdx].FreqInMhz : Project.EffectiveConfig(0).CenterFreqMhz;
            nomEffLo = Math.Max(
                (stageIdx < nomEval.Stages.Count ? nomEval.Stages[stageIdx].EffectiveLoFreqMhz : null) ?? m.LoFreqMhz,
                10.0);
            nomEffIf = (stageIdx < nomEval.Stages.Count && !nomEval.Stages[stageIdx].Bypassed)
                ? nomEval.Stages[stageIdx].FreqOutMhz
                : SpurEngine.ComputeOutputFreq(nomInFreq, nomEffLo, m.Mode);
        }

        // Snapshot inactive non-nominal states that carry explicit StageLoOverrides so SolveLo/SolveRf mode changes keep them consistent
        var inactiveLoSnapshots = new List<(int StateIdx, double InFreq, double OldLo, double OldIf)>();
        if (keepIfMhz.HasValue)
        {
            for (int si = 1; si < Project.States.Count; si++)
            {
                if (si == Project.ActiveState) continue;
                if (Project.States[si].StageLoOverrides.TryGetValue(st.Id, out double ovLo) && ovLo > 0.0)
                {
                    var tmpEval = CascadeEngine.EvaluateState(Project, si, null, S2pMap);
                    double stIn = stageIdx < tmpEval.Stages.Count ? tmpEval.Stages[stageIdx].FreqInMhz : Project.EffectiveConfig(si).CenterFreqMhz;
                    double stIf = (stageIdx < tmpEval.Stages.Count && !tmpEval.Stages[stageIdx].Bypassed)
                        ? tmpEval.Stages[stageIdx].FreqOutMhz
                        : SpurEngine.ComputeOutputFreq(stIn, ovLo, m.Mode);
                    inactiveLoSnapshots.Add((si, stIn, Math.Max(ovLo, 10.0), Math.Max(stIf, 0.1)));
                }
            }
        }

        static (double Lo, double If, bool AchievableForTrack) ResolveConsistentPair(double inFreq, double baseLo, MixerMode targetMode)
        {
            double candIf = Math.Max(SpurEngine.ComputeOutputFreq(inFreq, baseLo, targetMode), 0.1);
            double? properLo = SpurEngine.ComputeLoForTargetIf(inFreq, candIf, targetMode);
            if (properLo.HasValue)
                return (properLo.Value, candIf, true);
            if (targetMode == MixerMode.LowSideDown && inFreq >= 10.1)
            {
                double maxValidIf = Math.Max(inFreq - 10.0, 0.1);
                double safeIf = Math.Round(Math.Clamp(inFreq * 0.2, 0.1, maxValidIf), 1);
                if (safeIf > maxValidIf) safeIf = Math.Max(Math.Floor(maxValidIf * 10.0) / 10.0, 0.1);
                double? safeLo = SpurEngine.ComputeLoForTargetIf(inFreq, safeIf, targetMode);
                if (safeLo.HasValue)
                    return (safeLo.Value, safeIf, true);
            }
            return (Math.Max(baseLo, 10.0), candIf, false);
        }

        PushUndo();
        MixerMode prevMode = m.Mode;
        m.Mode = mode;

        double resolvedLo;
        double resolvedIf;
        bool resolvedAchievable;
        if (keepIfMhz.HasValue)
        {
            double reqIf = Math.Max(keepIfMhz.Value, 0.1);
            double? solvedLo = SpurEngine.ComputeLoForTargetIf(refInputFreqMhz, reqIf, mode);
            if (solvedLo.HasValue)
            {
                resolvedLo = solvedLo.Value;
                resolvedIf = reqIf;
                resolvedAchievable = true;
            }
            else
            {
                (resolvedLo, resolvedIf, resolvedAchievable) = ResolveConsistentPair(refInputFreqMhz, currentEffLo, mode);
            }
        }
        else
        {
            // SolveIf mode: preserve current effective LO and solve output IF directly
            resolvedLo = currentEffLo;
            resolvedIf = Math.Max(SpurEngine.ComputeOutputFreq(refInputFreqMhz, resolvedLo, mode), 0.1);
            resolvedAchievable = false;
        }

        if (!isNonNominal)
        {
            m.LoFreqMhz = resolvedLo;
            m.TargetIfMhz = resolvedIf;
            if (!keepIfMhz.HasValue || !resolvedAchievable)
                m.AutoTrackLo = false;
            if (Project.States.Count > 0) Project.States[0].StageLoOverrides.Remove(st.Id);
        }
        else
        {
            // Because m.Mode is shared across all operating states, keep nominal State 0's (Lo, TargetIf, AutoTrackLo) consistent
            if (keepIfMhz.HasValue || m.AutoTrackLo)
            {
                double nomDesiredIf = m.AutoTrackLo ? Math.Max(m.TargetIfMhz, 0.1) : Math.Max(nomEffIf, 0.1);
                double? nomSolvedLo = SpurEngine.ComputeLoForTargetIf(nomInFreq, nomDesiredIf, mode);
                if (nomSolvedLo.HasValue)
                {
                    m.LoFreqMhz = nomSolvedLo.Value;
                    m.TargetIfMhz = nomDesiredIf;
                }
                else
                {
                    var (nLo, nIf, nOk) = ResolveConsistentPair(nomInFreq, nomEffLo, mode);
                    m.LoFreqMhz = nLo;
                    m.TargetIfMhz = nIf;
                    if (!nOk) m.AutoTrackLo = false;
                }
            }
            else
            {
                m.TargetIfMhz = Math.Max(SpurEngine.ComputeOutputFreq(nomInFreq, m.LoFreqMhz, mode), 0.1);
            }

            // Apply active non-nominal state override cleanly (always pin LO in SolveIf; remove only if redundant under keepIfMhz)
            var curSt = Project.States[Project.ActiveState];
            bool matchesNomAutoTrack = keepIfMhz.HasValue
                && m.AutoTrackLo
                && Math.Abs(resolvedIf - m.TargetIfMhz) < 0.05
                && SpurEngine.ComputeLoForTargetIf(refInputFreqMhz, m.TargetIfMhz, mode) is double trackedLo
                && Math.Abs(trackedLo - resolvedLo) < 0.05;
            bool matchesNomFixed = keepIfMhz.HasValue
                && !m.AutoTrackLo
                && Math.Abs(resolvedLo - m.LoFreqMhz) < 0.05;
            if (matchesNomAutoTrack || matchesNomFixed)
                curSt.StageLoOverrides.Remove(st.Id);
            else
                curSt.StageLoOverrides[st.Id] = resolvedLo;
        }

        // Reconcile any inactive non-nominal states' explicit StageLoOverrides to the new global mixer mode
        foreach (var (si, stIn, oldLo, oldIf) in inactiveLoSnapshots)
        {
            double? newOvLo = SpurEngine.ComputeLoForTargetIf(stIn, oldIf, mode);
            double reconciledLo = newOvLo ?? ResolveConsistentPair(stIn, oldLo, mode).Lo;
            Project.States[si].StageLoOverrides[st.Id] = reconciledLo;
        }

        if (isSelectedMixer)
        {
            SpurIfCenterMhz = resolvedIf;
            ResetSpurViewportZoom(includeWhatIf: false);

            // Auto-recalibrate WhatIF scan range when crossing between UpConvert and DownConvert, or if current range has no achievable span
            double rfLo = SpurManualBandOverride ? Math.Min(SpurRfStartMhz, SpurRfStopMhz) : Math.Max(refInputFreqMhz - SpurIfBwMhz * 0.5, 0.1);
            double rfHi = SpurManualBandOverride ? Math.Max(SpurRfStartMhz, SpurRfStopMhz) : refInputFreqMhz + SpurIfBwMhz * 0.5;
            bool crossedUpDown = (prevMode == MixerMode.UpConvert) != (mode == MixerMode.UpConvert);
            bool sweptLo = st.Mixer!.AutoTrackLo && !isNonNominal && (rfHi - rfLo) > Math.Max(SpurIfBwMhz * 1.05, 1.0);
            double halfIfBw = Math.Max(SpurIfBwMhz * 0.5, 0.005);
            bool scanStillValid = SpurEngine.IsIfAchievableAcrossSpan(rfLo, rfHi, WhatIfScanStartMhz, mode, halfIfBw, sweptLo)
                || SpurEngine.IsIfAchievableAcrossSpan(rfLo, rfHi, WhatIfScanStopMhz, mode, halfIfBw, sweptLo);
            if (crossedUpDown || !scanStillValid)
                CalibrateWhatIfScanRange(rfLo, rfHi, resolvedIf, SpurIfBwMhz, mode);
        }

        string modeName = mode switch
        {
            MixerMode.HighSideDown => "高本振 (IF = LO − RF)",
            MixerMode.LowSideDown => "低本振 (IF = RF − LO)",
            MixerMode.UpConvert => "上变频 (RF = IF + LO)",
            _ => mode.ToString()
        };
        StatusMessage = $"已切换 S{stageIdx + 1} 变频模式：{modeName}";
        Notify();
    }

    /// <summary>
    /// Reconciles State 0's (LoFreqMhz, TargetIfMhz, AutoTrackLo) and all inactive states' explicit StageLoOverrides
    /// when a mixer's shared Mode is changed while editing in a non-nominal operating state.
    /// </summary>
    internal void ReconcileOtherStatesAfterMixerModeEdit(int stageIdx, MixerMode oldMode, MixerMode newMode)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count || oldMode == newMode) return;
        var st = Project.Stages[stageIdx];
        var m = st.Mixer;
        if (m == null) return;

        static (double Lo, double If, bool Ok) ResolvePair(double inFreq, double baseLo, MixerMode targetMode)
        {
            double candIf = Math.Max(SpurEngine.ComputeOutputFreq(inFreq, baseLo, targetMode), 0.1);
            double? properLo = SpurEngine.ComputeLoForTargetIf(inFreq, candIf, targetMode);
            if (properLo.HasValue) return (properLo.Value, candIf, true);
            if (targetMode == MixerMode.LowSideDown && inFreq >= 10.1)
            {
                double maxValidIf = Math.Max(inFreq - 10.0, 0.1);
                double safeIf = Math.Round(Math.Clamp(inFreq * 0.2, 0.1, maxValidIf), 1);
                if (safeIf > maxValidIf) safeIf = Math.Max(Math.Floor(maxValidIf * 10.0) / 10.0, 0.1);
                double? safeLo = SpurEngine.ComputeLoForTargetIf(inFreq, safeIf, targetMode);
                if (safeLo.HasValue) return (safeLo.Value, safeIf, true);
            }
            return (Math.Max(baseLo, 10.0), candIf, false);
        }

        // Reconcile nominal State 0 against its own upstream input frequency
        var nomEval = CascadeEngine.EvaluateState(Project, 0, null, S2pMap);
        double nomInFreq = stageIdx < nomEval.Stages.Count ? nomEval.Stages[stageIdx].FreqInMhz : Project.EffectiveConfig(0).CenterFreqMhz;
        double oldNomIf = Math.Max(m.AutoTrackLo ? m.TargetIfMhz : SpurEngine.ComputeOutputFreq(nomInFreq, m.LoFreqMhz, oldMode), 0.1);
        double? nomSolvedLo = SpurEngine.ComputeLoForTargetIf(nomInFreq, oldNomIf, newMode);
        if (nomSolvedLo.HasValue)
        {
            m.LoFreqMhz = nomSolvedLo.Value;
            m.TargetIfMhz = oldNomIf;
        }
        else
        {
            var (nLo, nIf, nOk) = ResolvePair(nomInFreq, m.LoFreqMhz, newMode);
            m.LoFreqMhz = nLo;
            m.TargetIfMhz = nIf;
            if (!nOk) m.AutoTrackLo = false;
        }

        // Reconcile inactive non-nominal states with explicit StageLoOverrides
        for (int si = 1; si < Project.States.Count; si++)
        {
            if (si == Project.ActiveState) continue;
            if (Project.States[si].StageLoOverrides.TryGetValue(st.Id, out double ovLo) && ovLo > 0.0)
            {
                var stEval = CascadeEngine.EvaluateState(Project, si, null, S2pMap);
                double stIn = stageIdx < stEval.Stages.Count ? stEval.Stages[stageIdx].FreqInMhz : Project.EffectiveConfig(si).CenterFreqMhz;
                double oldStIf = Math.Max(SpurEngine.ComputeOutputFreq(stIn, ovLo, oldMode), 0.1);
                double? newOvLo = SpurEngine.ComputeLoForTargetIf(stIn, oldStIf, newMode);
                Project.States[si].StageLoOverrides[st.Id] = newOvLo ?? ResolvePair(stIn, ovLo, newMode).Lo;
            }
        }
    }

    public void SetMixerAutoTrack(int stageIdx, bool autoTrack, double? targetIfMhz = null)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        var st = Project.Stages[stageIdx];
        var m = st.Mixer;
        if (m == null) return;
        bool isSelectedMixer = IsSelectedActiveMixer(stageIdx);

        bool isNonNominal = Project.ActiveState > 0 && Project.ActiveState < Project.States.Count;
        if (isNonNominal)
        {
            var curSt = Project.States[Project.ActiveState];
            if (autoTrack)
            {
                // Only resume nominal auto-track by clearing this state's fixed LO override (never mutate nominal state)
                if (!m.AutoTrackLo)
                {
                    StatusMessage = "自动跟踪中频为标称态全局设置，请切回标称态开启";
                    Notify();
                    return;
                }
                if (!curSt.StageLoOverrides.ContainsKey(st.Id)) return;
                PushUndo();
                curSt.StageLoOverrides.Remove(st.Id);
                if (isSelectedMixer)
                    SpurIfCenterMhz = m.TargetIfMhz;
                StatusMessage = $"S{stageIdx + 1} 已恢复跟随标称态自动跟踪中频 {m.TargetIfMhz:0.#} MHz（{curSt.Name}）";
                Notify();
                return;
            }
            else
            {
                // Pin current effective LO into this non-nominal state's override without mutating nominal state
                var ev = GetCachedEval();
                double curEffLo = (stageIdx < ev.Stages.Count ? ev.Stages[stageIdx].EffectiveLoFreqMhz : null) ?? m.LoFreqMhz;
                double clampedLo = Math.Max(curEffLo, 10.0);
                if (curSt.StageLoOverrides.TryGetValue(st.Id, out double existingLo) && Math.Abs(existingLo - clampedLo) < 1e-4)
                    return;
                PushUndo();
                curSt.StageLoOverrides[st.Id] = clampedLo;
                StatusMessage = $"S{stageIdx + 1} 已在「{curSt.Name}」固定本振 LO = {clampedLo:0.#} MHz";
                Notify();
                return;
            }
        }

        double? pinnedNominalLo = null;
        if (!autoTrack && m.AutoTrackLo)
        {
            var ev = GetCachedEval();
            double curEffLo = (stageIdx < ev.Stages.Count ? ev.Stages[stageIdx].EffectiveLoFreqMhz : null) ?? m.LoFreqMhz;
            pinnedNominalLo = Math.Max(curEffLo, 10.0);
        }

        PushUndo();
        m.AutoTrackLo = autoTrack;
        if (pinnedNominalLo.HasValue)
            m.LoFreqMhz = pinnedNominalLo.Value;
        if (targetIfMhz.HasValue && targetIfMhz.Value > 0.1)
            m.TargetIfMhz = targetIfMhz.Value;
        if (Project.States.Count > 0)
            Project.States[0].StageLoOverrides.Remove(st.Id);
        if (autoTrack && isSelectedMixer)
            SpurIfCenterMhz = m.TargetIfMhz;
        StatusMessage = autoTrack
            ? $"S{stageIdx + 1} 已锁定中频 {m.TargetIfMhz:0.#} MHz（自动跟踪本振 LO）"
            : $"S{stageIdx + 1} 已切换为固定本振 LO 模式（{m.LoFreqMhz:0.#} MHz）";
        Notify();
    }

    public void SetMixerLoDriveDbm(int stageIdx, double loDriveDbm)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        var m = Project.Stages[stageIdx].Mixer;
        if (m == null) return;
        double clamped = Math.Clamp(Math.Round(loDriveDbm, 1), -10.0, 30.0);
        if (Math.Abs(m.LoDriveDbm - clamped) < 1e-4) return;
        bool isSelectedMixer = IsSelectedActiveMixer(stageIdx);
        PushCoalescedUndo($"mix-lodrive-{stageIdx}");
        m.LoDriveDbm = clamped;
        if (isSelectedMixer)
            SpurLoDriveDbm = clamped;
        StatusMessage = $"S{stageIdx + 1} 本振驱动功率 → {clamped:+0.#;-0.#;0.0} dBm";
        Notify();
    }

    public void SetMixerSpurTablePreset(int stageIdx, MixerSpurTablePreset preset)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        var m = Project.Stages[stageIdx].Mixer;
        if (m == null) return;
        var cur = m.SpurTable ?? MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
        if (cur.Preset == preset && (preset == MixerSpurTablePreset.Custom || cur.CustomOverrides.Count == 0)) return;
        bool isSelectedMixer = IsSelectedActiveMixer(stageIdx);
        PushUndo();
        if (preset == MixerSpurTablePreset.Custom)
        {
            var tbl = m.EnsureSpurTable();
            if (tbl.Preset != MixerSpurTablePreset.Custom)
                tbl.BasePreset = tbl.Preset;
            tbl.Preset = MixerSpurTablePreset.Custom;
        }
        else
        {
            var next = MixerSpurTable.FromPreset(preset);
            m.SpurTable = next;
            m.LoDriveDbm = next.RefLoDriveDbm;
            if (isSelectedMixer)
                SpurLoDriveDbm = next.RefLoDriveDbm;
        }
        StatusMessage = $"S{stageIdx + 1} 杂散模型 → {preset.DisplayName()}";
        Notify();
    }

    public void SetMixerSpurTableRefPowers(int stageIdx, double refRfDbm, double refLoDbm)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        var m = Project.Stages[stageIdx].Mixer;
        if (m == null) return;
        var cur = m.SpurTable ?? MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
        double rf = Math.Clamp(Math.Round(refRfDbm, 1), -60.0, 20.0);
        double lo = Math.Clamp(Math.Round(refLoDbm, 1), -10.0, 30.0);
        if (Math.Abs(cur.RefRfPinDbm - rf) < 1e-4 && Math.Abs(cur.RefLoDriveDbm - lo) < 1e-4) return;
        PushCoalescedUndo($"mix-spurref-{stageIdx}");
        var tbl = m.EnsureSpurTable();
        tbl.RefRfPinDbm = rf;
        tbl.RefLoDriveDbm = lo;
        StatusMessage = $"S{stageIdx + 1} 杂散表标定基准 → RF {rf:+0.#;-0.#;0} / LO {lo:+0.#;-0.#;0} dBm";
        Notify();
    }

    public void SetMixerSpurTableCell(int stageIdx, int mAbs, int nAbs, double dbc)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        if (mAbs == 1 && nAbs == 1) return;
        var m = Project.Stages[stageIdx].Mixer;
        if (m == null) return;
        var cur = m.SpurTable ?? MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
        double signed = (mAbs > 0 && dbc > 0.0) ? -dbc : dbc;
        double clamped = Math.Round(Math.Clamp(signed, -150.0, mAbs == 0 ? 80.0 : 0.0), 1);
        if (Math.Abs(cur.GetBaseDbc(mAbs, nAbs) - clamped) < 1e-4 && cur.Preset == MixerSpurTablePreset.Custom)
            return;
        PushUndo();
        var tbl = m.EnsureSpurTable();
        tbl.SetCustomCellDbc(mAbs, nAbs, clamped);
        StatusMessage = $"S{stageIdx + 1} 手册杂散表 ({mAbs}×{nAbs}) → {clamped:F1} dBc";
        Notify();
    }

    public void ResetMixerSpurTable(int stageIdx)
    {
        if (stageIdx < 0 || stageIdx >= Project.Stages.Count) return;
        var m = Project.Stages[stageIdx].Mixer;
        if (m == null) return;
        var curPreset = m.SpurTable?.Preset ?? MixerSpurTablePreset.Level13DoubleBalanced;
        var curBase = m.SpurTable?.BasePreset ?? MixerSpurTablePreset.Level13DoubleBalanced;
        var resetPreset = curPreset == MixerSpurTablePreset.Custom
            ? (curBase == MixerSpurTablePreset.Custom ? MixerSpurTablePreset.Level13DoubleBalanced : curBase)
            : curPreset;
        bool isSelectedMixer = IsSelectedActiveMixer(stageIdx);
        PushUndo();
        var fresh = MixerSpurTable.FromPreset(resetPreset);
        m.SpurTable = fresh;
        m.LoDriveDbm = fresh.RefLoDriveDbm;
        if (isSelectedMixer)
            SpurLoDriveDbm = fresh.RefLoDriveDbm;
        StatusMessage = $"S{stageIdx + 1} 已恢复默认杂散表（{resetPreset.DisplayName()}）";
        Notify();
    }
}
