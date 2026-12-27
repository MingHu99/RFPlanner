using System.Text.Json;
using System.Windows;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class StageEditorDialog
{
    private Stage BuildDraftStage()
    {
        bool isNonNominalState = _app.Project.ActiveState > 0 && _app.Project.ActiveState < _app.Project.States.Count;
        var draft = _stage.Clone();
        draft.Kind = _draftKind;
        draft.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? draft.Name : NameBox.Text.Trim();
        draft.PartNumber = PartBox.Text.Trim();
        draft.Vendor = VendorBox.Text.Trim();
        draft.Group = GroupBox.Text.Trim();
        ApplyV130FieldsToDraft(draft);
        if (!isNonNominalState && (_app.Project.States.Count == 0
            || !_app.Project.States[0].StageBypassOverrides.TryGetValue(draft.Id, out bool nominal)
            || nominal != BypassCheck.IsChecked))
            draft.Bypassed = BypassCheck.IsChecked == true;

        if (draft.Kind == StageKind.Filter)
            ApplyFilterFieldsToDraft(draft);
        else
            ClearFilterFieldsOnDraft(draft);

        if (draft.Kind == StageKind.Equalizer)
        {
            if (TryParse(EqSlopeBox, out double slope))
                draft.EqualizerSlopeDb = Math.Clamp(slope, -15.0, 20.0);
        }

        if (draft.Kind == StageKind.Coupler)
        {
            draft.CouplerCouplingDb = _couplerCouplingDb;
            draft.CouplerIsCoupledPort = _couplerIsCoupledPort;
        }

        if (draft.Kind == StageKind.Splitter)
        {
            if (_splitterManuallyPicked || _splitterType != _stage.EffectiveSplitterType())
                draft.SplitterType = _splitterType;
        }
        else draft.SplitterType = null;

        if (draft.Kind == StageKind.Switch)
        {
            if (_switchManuallyPicked || _switchType != _stage.EffectiveSwitchType())
                draft.SwitchType = _switchType;
        }
        else draft.SwitchType = null;

        if (draft.Kind == StageKind.Attenuator)
        {
            if (_attenManuallyPicked || _attenuatorType != _stage.EffectiveAttenuatorType())
                draft.AttenuatorType = _attenuatorType;
            if (draft.EffectiveAttenuatorType() == AttenuatorType.Dsa)
            {
                draft.VvaCurve = null;
                if (TryParse(AttenStepBox, out double stepDb))
                {
                    double clamped = Math.Clamp(stepDb, 0.05, 20.0);
                    if (Math.Abs(clamped - draft.EffectiveAttenStepDb()) > 1e-6)
                        draft.AttenStepDb = clamped;
                }
            }
            else if (draft.EffectiveAttenuatorType() == AttenuatorType.Vva)
            {
                var curve = (_vvaCurveDraft ?? _stage.EffectiveVvaCurve()).Clone();
                if (VvaCurveSpec.TryParsePointsText(VvaPointsBox.Text, out var parsedPts, out _, out _))
                    curve.Points = parsedPts;
                if (TryParse(VvaCtrlVoltageBox, out double cv))
                    curve.ControlVoltageV = Math.Round(cv, 3);
                draft.VvaCurve = curve;
            }
            else
            {
                draft.VvaCurve = null;
            }
        }
        else
        {
            draft.AttenuatorType = null;
            draft.AttenStepDb = 1.0;
            draft.VvaCurve = null;
        }

        if (draft.Kind == StageKind.SwitchFilterBank)
        {
            draft.FilterBank = (_sfbDraft ?? FilterBankSpec.DefaultBroadband4Band()).Clone();
            // Always sync nominal SFB GainDb/ActiveChannel using nominal State-0 frequency so editing in
            // a non-nominal state (different CenterFreqMhz) never corrupts nominal GainDb or global IIP3!
            double nomFreq = GetNominalStageFreqInMhz();
            draft.SyncFromActiveFilterBankChannel(nomFreq);
        }
        else
        {
            draft.FilterBank = null;
        }

        if (draft.Kind != StageKind.SwitchFilterBank && TryParse(GainBox, out double g))
        {
            if (draft.Kind.IsPassive())
            {
                draft.GainDb = NormalizePassiveGainInput(g);
                if (draft.Kind == StageKind.Coupler)
                    draft.GainDb = draft.ClampCouplerGainDb(draft.GainDb);
                draft.NfDb = Math.Max(-draft.GainDb, 0.0);
            }
            else draft.GainDb = g;
        }
        if (!draft.Kind.IsPassive() && TryParse(NfBox, out double nf))
            draft.NfDb = Math.Max(nf, 0.0);

        double sfbGainShift = draft.Kind == StageKind.SwitchFilterBank ? draft.GainDb - _sfbIpRefGainDb : 0.0;
        double ToOut(double v, double? origOutVal, bool isP1 = false)
        {
            if (_inRef)
                return v + draft.GainDb - (isP1 && draft.Kind != StageKind.Limiter ? 1.0 : 0.0);
            // For SFB in Output-Ref mode, if the channel IL changed and the user did not manually edit the OIP box,
            // preserve constant input-referred IIP3/IIP2/IP1dB instead of clobbering SyncFromActiveFilterBankChannel.
            if (draft.Kind == StageKind.SwitchFilterBank && Math.Abs(sfbGainShift) > 1e-9
                && origOutVal.HasValue && Math.Abs(v - origOutVal.Value) < 1e-6)
                return v + sfbGainShift;
            return v;
        }
        draft.Oip3Dbm = string.IsNullOrWhiteSpace(Oip3Box.Text) ? null : TryParse(Oip3Box, out double v3) ? ToOut(v3, _sfbOrigOip3) : draft.Oip3Dbm;
        draft.Oip2Dbm = string.IsNullOrWhiteSpace(Oip2Box.Text) ? null : TryParse(Oip2Box, out double v2) ? ToOut(v2, _sfbOrigOip2) : draft.Oip2Dbm;
        draft.Op1dbDbm = string.IsNullOrWhiteSpace(Op1Box.Text) ? null : TryParse(Op1Box, out double vp) ? ToOut(vp, _sfbOrigOp1, isP1: true) : draft.Op1dbDbm;

        if (draft.Kind != StageKind.SwitchFilterBank)
        {
            if (TryParse(VswrInBox, out double vi)) draft.VswrIn = Math.Clamp(vi, 1.0, 20.0);
            if (TryParse(VswrOutBox, out double vo)) draft.VswrOut = Math.Clamp(vo, 1.0, 20.0);
        }
        if (TryParse(GainTolBox, out double gt)) draft.GainTolDb = Math.Max(gt, 0.0);
        if (TryParse(NfTolBox, out double nt)) draft.NfTolDb = Math.Max(nt, 0.0);
        if (TryParse(Oip3TolBox, out double ot)) draft.Oip3TolDb = Math.Max(ot, 0.0);

        draft.MaxPinDbm = string.IsNullOrWhiteSpace(MaxPinBox.Text) ? null : TryParse(MaxPinBox, out double mp) ? mp : draft.MaxPinDbm;
        if (StageKindUsesDcPower())
        {
            draft.DcVoltageV = string.IsNullOrWhiteSpace(DcVoltBox.Text) ? 0.0 : TryParse(DcVoltBox, out double dv) ? Math.Max(dv, 0.0) : draft.DcVoltageV;
            draft.DcCurrentMa = string.IsNullOrWhiteSpace(DcCurrBox.Text) ? 0.0 : TryParse(DcCurrBox, out double dc) ? Math.Max(dc, 0.0) : draft.DcCurrentMa;
        }
        else
        {
            draft.DcVoltageV = 0.0;
            draft.DcCurrentMa = 0.0;
        }
        draft.UnitCost = string.IsNullOrWhiteSpace(UnitCostBox.Text) ? 0.0 : TryParse(UnitCostBox, out double uc) ? Math.Max(uc, 0.0) : draft.UnitCost;

        if (draft.Kind == StageKind.Mixer)
        {
            draft.Mixer ??= new MixerSpec();
            draft.Mixer.Mode = _mixerMode;
            draft.Mixer.NfMode = _mixerNfMode;
            if (TryParse(MixerLoDriveBox, out double loDrv))
                draft.Mixer.LoDriveDbm = Math.Clamp(loDrv, -10.0, 30.0);
            if (_mixerSpurTableDraft != null)
            {
                bool isDefaultTable = _mixerSpurTableDraft.Preset == MixerSpurTablePreset.Level13DoubleBalanced
                    && _mixerSpurTableDraft.CustomOverrides.Count == 0
                    && Math.Abs(_mixerSpurTableDraft.RefRfPinDbm - (-10.0)) < 1e-4
                    && Math.Abs(_mixerSpurTableDraft.RefLoDriveDbm - 13.0) < 1e-4;
                if (_stage.Mixer?.SpurTable != null || !isDefaultTable)
                    draft.Mixer.SpurTable = _mixerSpurTableDraft.Clone();
            }
            if (!isNonNominalState || _pickedFromLibrary)
            {
                if (TryParseFreqMhz(MixerLoBox, out double lo)) draft.Mixer.LoFreqMhz = Math.Max(lo, 10.0);
                draft.Mixer.AutoTrackLo = MixerAutoTrackCheck.IsChecked == true;
                double fIn = _pickedFromLibrary ? GetNominalStageFreqInMhz() : GetStageFreqInMhz();
                if (!draft.Mixer.AutoTrackLo)
                {
                    draft.Mixer.TargetIfMhz = Math.Max(
                        RFPlanner.Core.Engines.SpurEngine.ComputeOutputFreq(fIn, draft.Mixer.LoFreqMhz, _mixerMode), 0.1);
                }
                else if (TryParseFreqMhz(MixerTargetIfBox, out double tif) && tif > 0.0
                    && RFPlanner.Core.Engines.SpurEngine.ComputeLoForTargetIf(fIn, tif, _mixerMode) is double nomLo)
                {
                    draft.Mixer.TargetIfMhz = Math.Max(tif, 0.1);
                    if (_pickedFromLibrary && isNonNominalState)
                        draft.Mixer.LoFreqMhz = Math.Max(nomLo, 10.0);
                }
                else
                {
                    // Never persist contradictory (LoFreqMhz, TargetIfMhz) when an unachievable IF pill was clicked
                    draft.Mixer.TargetIfMhz = Math.Max(
                        RFPlanner.Core.Engines.SpurEngine.ComputeOutputFreq(fIn, draft.Mixer.LoFreqMhz, _mixerMode), 0.1);
                }
            }
        }
        else
        {
            draft.Mixer = null;
        }

        if (_s2pManuallyEdited)
            draft.S2pPath = _draftS2pPath;
        else if (_pickedFromLibrary)
            draft.S2pPath = _pickedS2pStoredPath;
        return draft;
    }

    private double ComputeActiveStatePassiveBaseGainDb(Stage draft, int active)
    {
        double curFreq = GetStageFreqInMhz();
        var effCfg = _app.Project.EffectiveConfig(active);
        if (draft.Kind == StageKind.SwitchFilterBank && draft.FilterBank != null)
        {
            var resolved = draft.FilterBank.Resolve(curFreq, _sfbStateChannelOverride);
            if (resolved.AllDisabled || resolved.Channel == null)
                return draft.FilterBank.ComputeAllDisabledGainDb(0.0);
            double gBase = -Math.Max(resolved.Channel.InsertionLossDb, 0.0);
            if (draft.FilterBank.ApplyOutOfBandRejection && !resolved.Channel.IsThru)
                gBase += Math.Min(SParamEngine.ComputeChannelFilterSlope(curFreq, resolved.Channel), 0.0);
            return gBase;
        }
        Touchstone2Port? ts = (_s2pManuallyEdited || _pickedFromLibrary)
            ? _draftS2p
            : _app.S2pMap.GetValueOrDefault(draft.Id);
        if (effCfg.FollowS2pInCascade && ts != null && ts.Points.Count > 0)
            return S2pPoint.ComplexDb(ts.SampleAt(curFreq, enforcePassivity: false).S21);
        if (draft.Kind == StageKind.Coupler)
            return draft.EffectiveCouplerBaseGainDb();
        double filterDeltaDb = 0.0;
        if (draft.Kind == StageKind.Filter && draft.FilterApplyOutOfBandRejection)
            filterDeltaDb = Math.Min(SParamEngine.ComputeStageFilterDeltaDb(curFreq, draft, curFreq, effCfg.BandwidthMhz), 0.0);
        return Math.Min(draft.GainDb, 0.0) + filterDeltaDb;
    }

    // Preview and save both apply edits to a copy. Never change the live state before PushUndo.
    private bool ApplyStateEdits(List<OperatingState> states, Stage draft)
    {
        int active = _app.Project.ActiveState;
        if (active < 0 || active >= states.Count) return false;
        var state = states[active];
        bool changed = false;

        void SetOverride<T>(Dictionary<string, T> values, T? next) where T : struct
        {
            if (!next.HasValue)
            {
                changed |= values.Remove(draft.Id);
                return;
            }
            if (values.TryGetValue(draft.Id, out var old) && old.Equals(next.Value)) return;
            values[draft.Id] = next.Value;
            changed = true;
        }

        bool desiredBypass = BypassCheck.IsChecked == true;
        if (active == 0)
        {
            if (state.StageBypassOverrides.TryGetValue(draft.Id, out bool bypass) && bypass != desiredBypass)
                changed |= state.StageBypassOverrides.Remove(draft.Id);
            if (draft.Mixer == null || _pickedFromLibrary || draft.Mixer.Mode != _stage.Mixer?.Mode
                || draft.Mixer.LoFreqMhz != _stage.Mixer?.LoFreqMhz || draft.Mixer.AutoTrackLo != _stage.Mixer?.AutoTrackLo)
                changed |= state.StageLoOverrides.Remove(draft.Id);
            // Clear hidden State-0 S2P-relative inline offsets whenever nominal Gain/NF or S2P is edited in State 0
            if (Math.Abs(draft.GainDb - _stage.GainDb) > 1e-9 || _s2pManuallyEdited || _pickedFromLibrary)
                changed |= state.StageGainDeltas.Remove(draft.Id);
            if (draft.Kind.IsPassive() || Math.Abs(draft.NfDb - _stage.NfDb) > 1e-9 || _s2pManuallyEdited || _pickedFromLibrary)
                changed |= state.StageNfDeltas.Remove(draft.Id);
        }
        else
        {
            bool oldBypass = state.StageBypassOverrides.GetValueOrDefault(draft.Id, draft.Bypassed);
            if (desiredBypass != oldBypass)
                SetOverride(state.StageBypassOverrides, desiredBypass == draft.Bypassed ? null : desiredBypass);

            if (TryParse(StateDeltaGainBox, out double dg))
            {
                if (draft.Kind.IsPassive())
                {
                    double baseGainDb = ComputeActiveStatePassiveBaseGainDb(draft, active);
                    double maxPassiveGain = draft.Kind == StageKind.Coupler ? draft.CouplerMaxGainDb() : 0.0;
                    if (baseGainDb + dg > maxPassiveGain)
                        dg = Math.Floor((maxPassiveGain - baseGainDb) * 100.0) / 100.0;
                }
                SetOverride(state.StageGainDeltas, Math.Abs(dg) < 1e-6 ? null : dg);
            }
            if (draft.Kind.IsPassive())
                changed |= state.StageNfDeltas.Remove(draft.Id);
            else if (TryParse(StateDeltaNfBox, out double dnf))
                SetOverride(state.StageNfDeltas, Math.Abs(dnf) < 1e-6 ? null : dnf);

            SetOverride(state.StageChannelOverrides,
                draft.Kind == StageKind.SwitchFilterBank ? _sfbStateChannelOverride : null);
            double? desiredLo = null;
            if (draft.Mixer != null && !_pickedFromLibrary
                && !(MixerAutoTrackCheck.IsChecked == true && draft.Mixer.AutoTrackLo)
                && TryParseFreqMhz(MixerLoBox, out double enteredLo))
            {
                double lo = Math.Max(enteredLo, 10.0);
                if (draft.Mixer.AutoTrackLo || Math.Abs(lo - draft.Mixer.LoFreqMhz) > 1e-4)
                    desiredLo = lo;
            }
            SetOverride(state.StageLoOverrides, desiredLo);
        }

        // Always clear hidden State-0 S2P-relative inline deltas when S2P is attached/cleared or stage is replaced from library
        if ((_s2pManuallyEdited || _pickedFromLibrary) && states.Count > 0)
        {
            changed |= states[0].StageGainDeltas.Remove(draft.Id);
            changed |= states[0].StageNfDeltas.Remove(draft.Id);
        }

        // Replacing a stage with a different library part invalidates prior per-state gain/NF/LO/channel deltas across all states
        if (_pickedFromLibrary)
        {
            for (int si = 0; si < states.Count; si++)
            {
                var st = states[si];
                if (si != active)
                {
                    changed |= st.StageGainDeltas.Remove(draft.Id);
                    changed |= st.StageNfDeltas.Remove(draft.Id);
                }
                changed |= st.StageLoOverrides.Remove(draft.Id);
                if (si != active || draft.Kind != StageKind.SwitchFilterBank)
                    changed |= st.StageChannelOverrides.Remove(draft.Id);
            }
        }

        // Remap or prune inactive states' filter-bank channel indices when channels were deleted/disabled/replaced
        if (draft.FilterBank is { } bank)
        {
            var origChannels = _stage.FilterBank?.Channels;
            for (int si = 0; si < states.Count; si++)
            {
                var st = states[si];
                if (!st.StageChannelOverrides.TryGetValue(draft.Id, out int oldIdx)) continue;
                if (si != active && origChannels != null && oldIdx >= 0 && oldIdx < origChannels.Count)
                {
                    string origChId = origChannels[oldIdx].Id;
                    int remappedIdx = !string.IsNullOrEmpty(origChId)
                        ? bank.Channels.FindIndex(c => string.Equals(c.Id, origChId, StringComparison.Ordinal))
                        : -1;
                    if (remappedIdx >= 0 && bank.Channels[remappedIdx].Enabled)
                    {
                        if (remappedIdx != oldIdx)
                        {
                            st.StageChannelOverrides[draft.Id] = remappedIdx;
                            changed = true;
                        }
                        continue;
                    }
                    changed |= st.StageChannelOverrides.Remove(draft.Id);
                    continue;
                }
                if (oldIdx < 0 || oldIdx >= bank.Channels.Count || !bank.Channels[oldIdx].Enabled)
                    changed |= st.StageChannelOverrides.Remove(draft.Id);
            }
        }
        else if (draft.Kind != _stage.Kind || _pickedFromLibrary)
        {
            foreach (var st in states)
            {
                changed |= st.StageChannelOverrides.Remove(draft.Id);
                if (draft.Kind != StageKind.Mixer) changed |= st.StageLoOverrides.Remove(draft.Id);
                if (draft.Kind.IsPassive()) changed |= st.StageNfDeltas.Remove(draft.Id);
            }
        }
        return changed;
    }

    private double GetNominalStageFreqInMhz()
    {
        if (_app.Project.ActiveState <= 0) return GetStageFreqInMhz();
        var nomEv = RFPlanner.Core.Engines.CascadeEngine.EvaluateState(_app.Project, 0, null, _app.S2pMap);
        return _stageIdx >= 0 && _stageIdx < nomEv.Stages.Count
            ? nomEv.Stages[_stageIdx].FreqInMhz
            : _app.Project.Config.CenterFreqMhz;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        if (TryApplyEdits(out bool changed)) DialogResult = changed;
    }

    internal bool TryApplyEdits(out bool changed)
    {
        changed = false;
        bool attachmentEdited = _s2pManuallyEdited || _pickedFromLibrary;
        if (attachmentEdited) RefreshS2pStatusDisplay();
        if (!RefreshValidationAndImpact()) return false;
        var draft = BuildDraftStage();
        var draftStates = _app.Project.States.Select(s => s.Clone()).ToList();
        bool stateChanged = ApplyStateEdits(draftStates, draft);
        bool isSfb = draft.Kind == StageKind.SwitchFilterBank;
        bool hadPreexistingS2p = _app.S2pMap.ContainsKey(draft.Id)
            || !string.IsNullOrEmpty(_stage.S2pPath)
            || !string.IsNullOrEmpty(_stage.S2pEmbeddedText);
        bool sfbClearStaleS2p = isSfb && hadPreexistingS2p;
        if (isSfb)
        {
            draft.S2pPath = null;
            draft.S2pEmbeddedText = null;
            _draftS2p = null;
        }
        bool stageChanged = !string.Equals(JsonSerializer.Serialize(draft), JsonSerializer.Serialize(_stage), StringComparison.Ordinal);
        bool attachmentChanged = sfbClearStaleS2p
            || (!isSfb && attachmentEdited && (_draftS2p?.RawText != _app.S2pMap.GetValueOrDefault(draft.Id)?.RawText
                || (_draftS2p == null && _stage.S2pEmbeddedText != null)));
        if (!stageChanged && !stateChanged && !attachmentChanged) return true;

        MixerMode? prevMixerMode = _stage.Mixer?.Mode;
        bool mixerPlanChanged = draft.Kind == StageKind.Mixer && draft.Mixer != null && (
            _stage.Mixer == null
            || draft.Mixer.Mode != _stage.Mixer.Mode
            || Math.Abs(draft.Mixer.LoFreqMhz - _stage.Mixer.LoFreqMhz) > 1e-4
            || Math.Abs(draft.Mixer.TargetIfMhz - _stage.Mixer.TargetIfMhz) > 1e-4);
        _app.PushUndo();
        _app.Project.Stages[_stageIdx] = draft;
        if (_stage.Mixer != null && draft.Mixer == null)
            _app.PruneOrphanPhaseNoiseProfiles();
        if (stateChanged) _app.Project.States = draftStates;
        if ((!isSfb && attachmentEdited) || sfbClearStaleS2p) _app.ApplyStageS2p(draft, draft.S2pPath, _draftS2p);

        if (!_pickedFromLibrary && draft.Kind == StageKind.Mixer && draft.Mixer != null
            && prevMixerMode.HasValue && draft.Mixer.Mode != prevMixerMode.Value)
        {
            // Capture active state's explicit entered LO BEFORE reconciling other states' LO overrides,
            // then restore active state's entered LO when editing a non-nominal state.
            double? activeEnteredLo = _app.Project.ActiveState > 0
                && !(MixerAutoTrackCheck.IsChecked == true && draft.Mixer.AutoTrackLo)
                && TryParseFreqMhz(MixerLoBox, out double el)
                ? Math.Max(el, 10.0)
                : null;
            _app.ReconcileOtherStatesAfterMixerModeEdit(_stageIdx, prevMixerMode.Value, draft.Mixer.Mode);
            if (activeEnteredLo.HasValue && _app.Project.ActiveState > 0 && _app.Project.ActiveState < _app.Project.States.Count)
            {
                var activeSt = _app.Project.States[_app.Project.ActiveState];
                if (draft.Mixer.AutoTrackLo || Math.Abs(activeEnteredLo.Value - draft.Mixer.LoFreqMhz) > 1e-4)
                    activeSt.StageLoOverrides[draft.Id] = activeEnteredLo.Value;
                else
                    activeSt.StageLoOverrides.Remove(draft.Id);
            }
        }
        if (mixerPlanChanged || stateChanged)
            _app.ResetSpurViewportZoom(includeWhatIf: false);

        _app.StatusMessage = attachmentEdited && _draftS2p != null
            ? Pick($"已更新 S{_stageIdx + 1} · {draft.Name}（已载入 {_draftS2p.Name}）", $"Updated S{_stageIdx + 1} · {draft.Name} (loaded {_draftS2p.Name})")
            : Pick($"已更新 S{_stageIdx + 1} · {draft.Name}", $"Updated S{_stageIdx + 1} · {draft.Name}");
        _app.Notify();
        changed = true;
        return true;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var confirm = ModernMessageDialog.Show(
            this,
            Pick($"确定删除 S{_stageIdx + 1} · {_stage.Name}？\n删除后可通过 Ctrl+Z 撤销。", $"Delete S{_stageIdx + 1} · {_stage.Name}?\nYou can undo this action with Ctrl+Z."),
            Pick("删除器件", "Delete Stage"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            primaryText: Pick("删除", "Delete"),
            secondaryText: Pick("取消", "Cancel"));
        if (confirm != MessageBoxResult.Yes) return;
        if (!_app.DeleteStageAt(_stageIdx)) return;
        DialogResult = false;
        Close();
    }
}
