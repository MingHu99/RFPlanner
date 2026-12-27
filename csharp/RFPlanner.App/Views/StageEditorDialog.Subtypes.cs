using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class StageEditorDialog
{
    private void UpdateFilterTypeButtons()
    {
        FtLpfBtn.Style = (Style)FindResource(_filterType == FilterType.LowPass ? "ActivePillButton" : "MiniPillButton");
        FtHpfBtn.Style = (Style)FindResource(_filterType == FilterType.HighPass ? "ActivePillButton" : "MiniPillButton");
        FtBpfBtn.Style = (Style)FindResource(_filterType == FilterType.BandPass ? "ActivePillButton" : "MiniPillButton");
        FtBsfBtn.Style = (Style)FindResource(_filterType == FilterType.BandStop ? "ActivePillButton" : "MiniPillButton");
        UpdateFilterPassbandEnabled();
    }

    private void UpdateSplitterTypeButtons()
    {
        SpWay2Btn.Style = (Style)FindResource(_splitterType == SplitterType.Way2 ? "ActivePillButton" : "MiniPillButton");
        SpWay3Btn.Style = (Style)FindResource(_splitterType == SplitterType.Way3 ? "ActivePillButton" : "MiniPillButton");
        SpWay4Btn.Style = (Style)FindResource(_splitterType == SplitterType.Way4 ? "ActivePillButton" : "MiniPillButton");
        SpWay8Btn.Style = (Style)FindResource(_splitterType == SplitterType.Way8 ? "ActivePillButton" : "MiniPillButton");
    }

    private void UpdateSwitchTypeButtons()
    {
        SwSpstBtn.Style = (Style)FindResource(_switchType == SwitchType.Spst ? "ActivePillButton" : "MiniPillButton");
        SwSpdtBtn.Style = (Style)FindResource(_switchType == SwitchType.Spdt ? "ActivePillButton" : "MiniPillButton");
        SwSp4tBtn.Style = (Style)FindResource(_switchType == SwitchType.Sp4t ? "ActivePillButton" : "MiniPillButton");
        SwSp6tBtn.Style = (Style)FindResource(_switchType == SwitchType.Sp6t ? "ActivePillButton" : "MiniPillButton");
    }

    private void UpdateAttenuatorTypeButtons()
    {
        AttDsaBtn.Style = (Style)FindResource(_attenuatorType == AttenuatorType.Dsa ? "ActivePillButton" : "MiniPillButton");
        AttVvaBtn.Style = (Style)FindResource(_attenuatorType == AttenuatorType.Vva ? "ActivePillButton" : "MiniPillButton");
        AttFixBtn.Style = (Style)FindResource(_attenuatorType == AttenuatorType.Fixed ? "ActivePillButton" : "MiniPillButton");
        AttenStepRow.Visibility = _attenuatorType == AttenuatorType.Dsa ? Visibility.Visible : Visibility.Collapsed;
        VvaCurvePanel.Visibility = _attenuatorType == AttenuatorType.Vva ? Visibility.Visible : Visibility.Collapsed;
        if (_attenuatorType == AttenuatorType.Vva)
        {
            if (_vvaCurveDraft == null) LoadVvaCurveFromStage(_stage);
            else UpdateVvaHintAndPlot();
        }
        UpdateAttenStepButtons();
        UpdateDcPowerVisibility();
    }

    private void UpdateEqualizerSlopeButtons()
    {
        if (EqSlopeBox == null) return;
        double cur = TryParse(EqSlopeBox, out double v) ? v : 1.8;
        EqSlope15Btn.Style = (Style)FindResource(Math.Abs(cur - 1.5) < 0.05 ? "ActivePillButton" : "MiniPillButton");
        EqSlope30Btn.Style = (Style)FindResource(Math.Abs(cur - 3.0) < 0.05 ? "ActivePillButton" : "MiniPillButton");
        EqSlope45Btn.Style = (Style)FindResource(Math.Abs(cur - 4.5) < 0.05 ? "ActivePillButton" : "MiniPillButton");
        EqSlope60Btn.Style = (Style)FindResource(Math.Abs(cur - 6.0) < 0.05 ? "ActivePillButton" : "MiniPillButton");
    }

    private void PickEqSlope(double slopeDb)
    {
        EqSlopeBox.Text = slopeDb.ToString("0.0", CultureInfo.InvariantCulture);
        UpdateEqualizerSlopeButtons();
    }

    private void EqSlope15_Click(object s, RoutedEventArgs e) => PickEqSlope(1.5);
    private void EqSlope30_Click(object s, RoutedEventArgs e) => PickEqSlope(3.0);
    private void EqSlope45_Click(object s, RoutedEventArgs e) => PickEqSlope(4.5);
    private void EqSlope60_Click(object s, RoutedEventArgs e) => PickEqSlope(6.0);

    private void UpdateCouplerButtons()
    {
        if (CplThruBtn == null) return;
        CplThruBtn.Style = (Style)FindResource(!_couplerIsCoupledPort ? "ActivePillButton" : "MiniPillButton");
        CplCoupledBtn.Style = (Style)FindResource(_couplerIsCoupledPort ? "ActivePillButton" : "MiniPillButton");
        Cpl6Btn.Style = (Style)FindResource(Math.Abs(_couplerCouplingDb - 6.0) < 0.1 ? "ActivePillButton" : "MiniPillButton");
        Cpl10Btn.Style = (Style)FindResource(Math.Abs(_couplerCouplingDb - 10.0) < 0.1 ? "ActivePillButton" : "MiniPillButton");
        Cpl15Btn.Style = (Style)FindResource(Math.Abs(_couplerCouplingDb - 15.0) < 0.1 ? "ActivePillButton" : "MiniPillButton");
        Cpl20Btn.Style = (Style)FindResource(Math.Abs(_couplerCouplingDb - 20.0) < 0.1 ? "ActivePillButton" : "MiniPillButton");
        Cpl30Btn.Style = (Style)FindResource(Math.Abs(_couplerCouplingDb - 30.0) < 0.1 ? "ActivePillButton" : "MiniPillButton");
    }

    private void ApplyCouplerLossPreset()
    {
        double oldGain = TryParse(GainBox, out double prevIl) ? NormalizePassiveGainInput(prevIl) : _stage.EffectiveCouplerBaseGainDb();
        double loss = _couplerIsCoupledPort
            ? -_couplerCouplingDb
            : _couplerCouplingDb switch
            {
                <= 6.5 => -1.4,
                <= 11.0 => -0.8,
                <= 16.0 => -0.5,
                <= 21.0 => -0.4,
                _ => -0.3
            };
        double gainDelta = loss - oldGain;
        if (!_inRef && Math.Abs(gainDelta) > 1e-6)
        {
            static void ShiftOptBox(TextBox box, double d)
            {
                if (double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v))
                    box.Text = (v + d).ToString("0.####", CultureInfo.InvariantCulture);
            }
            ShiftOptBox(Oip3Box, gainDelta);
            ShiftOptBox(Oip2Box, gainDelta);
            ShiftOptBox(Op1Box, gainDelta);
        }
        GainBox.Text = Math.Abs(loss).ToString("0.####", CultureInfo.InvariantCulture);
        NfBox.Text = FormatPassiveEffectiveNf(Math.Abs(loss));
        UpdateCouplerButtons();
        UpdatePreview();
        RefreshValidationAndImpact();
    }

    private void CplThru_Click(object s, RoutedEventArgs e) { _couplerIsCoupledPort = false; ApplyCouplerLossPreset(); }
    private void CplCoupled_Click(object s, RoutedEventArgs e) { _couplerIsCoupledPort = true; ApplyCouplerLossPreset(); }
    private void Cpl6_Click(object s, RoutedEventArgs e) { _couplerCouplingDb = 6.0; ApplyCouplerLossPreset(); }
    private void Cpl10_Click(object s, RoutedEventArgs e) { _couplerCouplingDb = 10.0; ApplyCouplerLossPreset(); }
    private void Cpl15_Click(object s, RoutedEventArgs e) { _couplerCouplingDb = 15.0; ApplyCouplerLossPreset(); }
    private void Cpl20_Click(object s, RoutedEventArgs e) { _couplerCouplingDb = 20.0; ApplyCouplerLossPreset(); }
    private void Cpl30_Click(object s, RoutedEventArgs e) { _couplerCouplingDb = 30.0; ApplyCouplerLossPreset(); }

    private void CableCalcInput_Changed(object s, TextChangedEventArgs e)
    {
        if (s is TextBox tb) tb.Tag = null;
    }

    private void CableApplyCalc_Click(object s, RoutedEventArgs e)
    {
        bool lenOk = TryParse(CableLenBox, out double lenM) && lenM >= 0.0;
        bool attnOk = TryParse(CableAttnBox, out double dbPerM) && dbPerM >= 0.0;
        CableLenBox.Tag = lenOk ? null : "Invalid";
        CableAttnBox.Tag = attnOk ? null : "Invalid";
        if (!lenOk || !attnOk) return;
        double loss = Math.Clamp(lenM * dbPerM, 0.0, 60.0);
        GainBox.Text = loss.ToString("F2", CultureInfo.InvariantCulture);
        NfBox.Text = FormatPassiveEffectiveNf(loss);
    }

    private void UpdateAttenStepButtons()
    {
        double cur = TryParse(AttenStepBox, out double v) ? v : 1.0;
        Step025Btn.Style = (Style)FindResource(Math.Abs(cur - 0.25) < 1e-4 ? "ActivePillButton" : "MiniPillButton");
        Step05Btn.Style = (Style)FindResource(Math.Abs(cur - 0.5) < 1e-4 ? "ActivePillButton" : "MiniPillButton");
        Step10Btn.Style = (Style)FindResource(Math.Abs(cur - 1.0) < 1e-4 ? "ActivePillButton" : "MiniPillButton");
        Step20Btn.Style = (Style)FindResource(Math.Abs(cur - 2.0) < 1e-4 ? "ActivePillButton" : "MiniPillButton");
    }

    private void PickFilterType(FilterType ft)
    {
        _filterType = ft;
        _filterManuallyPicked = true;
        UpdateFilterTypeButtons();
        UpdatePreview();
    }

    private void FtLpf_Click(object s, RoutedEventArgs e) => PickFilterType(FilterType.LowPass);
    private void FtHpf_Click(object s, RoutedEventArgs e) => PickFilterType(FilterType.HighPass);
    private void FtBpf_Click(object s, RoutedEventArgs e) => PickFilterType(FilterType.BandPass);
    private void FtBsf_Click(object s, RoutedEventArgs e) => PickFilterType(FilterType.BandStop);

    private void PickSplitterType(SplitterType st)
    {
        _splitterType = st;
        _splitterManuallyPicked = true;
        double loss = st.TypicalLossDb();
        GainBox.Text = Math.Abs(loss).ToString("F1", CultureInfo.InvariantCulture);
        NfBox.Text = FormatPassiveEffectiveNf(Math.Abs(loss));
        UpdateSplitterTypeButtons();
        UpdatePreview();
    }

    private void SpWay2_Click(object s, RoutedEventArgs e) => PickSplitterType(SplitterType.Way2);
    private void SpWay3_Click(object s, RoutedEventArgs e) => PickSplitterType(SplitterType.Way3);
    private void SpWay4_Click(object s, RoutedEventArgs e) => PickSplitterType(SplitterType.Way4);
    private void SpWay8_Click(object s, RoutedEventArgs e) => PickSplitterType(SplitterType.Way8);

    private void PickSwitchType(SwitchType sw)
    {
        _switchType = sw;
        _switchManuallyPicked = true;
        double loss = sw.TypicalLossDb();
        GainBox.Text = Math.Abs(loss).ToString("F1", CultureInfo.InvariantCulture);
        NfBox.Text = FormatPassiveEffectiveNf(Math.Abs(loss));
        UpdateSwitchTypeButtons();
        UpdatePreview();
    }

    private void SwSpst_Click(object s, RoutedEventArgs e) => PickSwitchType(SwitchType.Spst);
    private void SwSpdt_Click(object s, RoutedEventArgs e) => PickSwitchType(SwitchType.Spdt);
    private void SwSp4t_Click(object s, RoutedEventArgs e) => PickSwitchType(SwitchType.Sp4t);
    private void SwSp6t_Click(object s, RoutedEventArgs e) => PickSwitchType(SwitchType.Sp6t);

    private void PickAttenuatorType(AttenuatorType at)
    {
        _attenuatorType = at;
        _attenManuallyPicked = true;
        UpdateAttenuatorTypeButtons();
        UpdatePreview();
        RefreshValidationAndImpact();
    }

    private void AttDsa_Click(object s, RoutedEventArgs e) => PickAttenuatorType(AttenuatorType.Dsa);
    private void AttVva_Click(object s, RoutedEventArgs e) => PickAttenuatorType(AttenuatorType.Vva);
    private void AttFix_Click(object s, RoutedEventArgs e) => PickAttenuatorType(AttenuatorType.Fixed);

    private void PickAttenStep(double step)
    {
        AttenStepBox.Text = step.ToString("0.##", CultureInfo.InvariantCulture);
        UpdateAttenStepButtons();
    }

    private void Step025_Click(object s, RoutedEventArgs e) => PickAttenStep(0.25);
    private void Step05_Click(object s, RoutedEventArgs e) => PickAttenStep(0.5);
    private void Step10_Click(object s, RoutedEventArgs e) => PickAttenStep(1.0);
    private void Step20_Click(object s, RoutedEventArgs e) => PickAttenStep(2.0);

    private bool ValidateStageSpecificInputs(List<string> errors, List<string> notices)
    {
        bool specErr = false;

        void ClearAllSpecTags()
        {
            MixerLoBox.Tag = null;
            MixerTargetIfBox.Tag = null;
            MixerLoDriveBox.Tag = null;
            FilterStartBox.Tag = null;
            FilterStopBox.Tag = null;
            FilterRejBox.Tag = null;
            FilterRippleBox.Tag = null;
            FilterEdgeLossBox.Tag = null;
            FilterBsfPassLowBox.Tag = null;
            FilterBsfPassHighBox.Tag = null;
            EqSlopeBox.Tag = null;
            AttenStepBox.Tag = null;
            CableLenBox.Tag = null;
            CableAttnBox.Tag = null;
            SfbActiveEdgeBox.Tag = null;
            SfbActiveBsfLowBox.Tag = null;
            SfbActiveBsfHighBox.Tag = null;
            foreach (var r in _sfbRowControls)
            {
                r.F1Box.Tag = null;
                r.F2Box.Tag = null;
                r.IlBox.Tag = null;
                r.RippleBox.Tag = null;
                r.RejBox.Tag = null;
            }
        }
        ClearAllSpecTags();

        void CheckRangeOpt(TextBox box, string label, double minVal, double maxVal)
        {
            if (string.IsNullOrWhiteSpace(box.Text)) { box.Tag = null; return; }
            if (!TryParse(box, out double v))
            {
                box.Tag = "Invalid";
                errors.Add(Pick($"{label}须为数字", $"{label} must be numeric"));
                specErr = true;
                return;
            }
            if (v < minVal || v > maxVal)
            {
                box.Tag = "Clamped";
                notices.Add(Pick($"{label}超界将自动限幅", $"{label} out of range (auto-clamped)"));
            }
        }

        if (_draftKind == StageKind.Mixer)
        {
            if (!TryParseFreqMhz(MixerLoBox, out double loChk) || loChk <= 0)
            {
                MixerLoBox.Tag = "Invalid";
                errors.Add(Pick("本振频率须大于 0", "LO frequency must be > 0"));
                specErr = true;
            }
            else if (loChk < 10.0)
            {
                MixerLoBox.Tag = "Clamped";
                notices.Add(Pick("本振频率 < 10 MHz 将自动限幅为 10 MHz", "LO frequency < 10 MHz will be clamped to 10 MHz"));
            }
            string rawIf = (MixerTargetIfBox.Text ?? "").Trim();
            if (!string.IsNullOrEmpty(rawIf))
            {
                if (!TryParseFreqMhz(MixerTargetIfBox, out double tif) || tif <= 0)
                {
                    MixerTargetIfBox.Tag = "Invalid";
                    errors.Add(Pick("目标中频须大于 0", "Target IF must be > 0"));
                    specErr = true;
                }
                else if (_mixerLastEditedIf)
                {
                    double fIn = GetStageFreqInMhz();
                    if (!RFPlanner.Core.Engines.SpurEngine.ComputeLoForTargetIf(fIn, tif, _mixerMode).HasValue)
                    {
                        MixerTargetIfBox.Tag = "Invalid";
                        errors.Add(Pick("当前变频模式下无法实现该目标输出频率", "Target output frequency is not feasible in current mixing mode"));
                        specErr = true;
                    }
                }
            }
            CheckRangeOpt(MixerLoDriveBox, Pick("LO 驱动功率", "LO Drive"), -10.0, 30.0);
        }
        else if (_draftKind == StageKind.Filter)
        {
            bool hasS1 = false, hasS2 = false;
            double f1Chk = 0, f2Chk = 0;
            if (_filterType != FilterType.LowPass && !string.IsNullOrWhiteSpace(FilterStartBox.Text))
            {
                if (!TryParseFreqMhz(FilterStartBox, out f1Chk, allowZero: true) || f1Chk < 0)
                {
                    FilterStartBox.Tag = "Invalid";
                    errors.Add(Pick("滤波器起始频率格式无效", "Invalid filter start frequency"));
                    specErr = true;
                }
                else hasS1 = true;
            }
            if (_filterType != FilterType.HighPass && !string.IsNullOrWhiteSpace(FilterStopBox.Text))
            {
                if (!TryParseFreqMhz(FilterStopBox, out f2Chk) || f2Chk < 0)
                {
                    FilterStopBox.Tag = "Invalid";
                    errors.Add(Pick("滤波器截止频率格式无效", "Invalid filter stop frequency"));
                    specErr = true;
                }
                else hasS2 = true;
            }
            if (_filterType is FilterType.BandPass or FilterType.BandStop && hasS1 && hasS2 && f1Chk >= f2Chk)
            {
                FilterStartBox.Tag = "Invalid";
                FilterStopBox.Tag = "Invalid";
                errors.Add(Pick("滤波器起始频率须小于截止频率", "Filter start frequency must be less than stop frequency"));
                specErr = true;
            }
            if (_filterType == FilterType.BandStop)
            {
                if (!string.IsNullOrWhiteSpace(FilterBsfPassLowBox.Text))
                {
                    if (!TryParseFreqMhz(FilterBsfPassLowBox, out double pl, allowZero: true) || pl < 0)
                    {
                        FilterBsfPassLowBox.Tag = "Invalid";
                        errors.Add(Pick("下通带止频格式无效", "Invalid lower passband end frequency"));
                        specErr = true;
                    }
                    else if (hasS1 && pl >= f1Chk)
                    {
                        FilterBsfPassLowBox.Tag = "Invalid";
                        errors.Add(Pick("下通带止频须小于阻带起频", "Lower passband end must be < stopband start"));
                        specErr = true;
                    }
                }
                if (!string.IsNullOrWhiteSpace(FilterBsfPassHighBox.Text))
                {
                    if (!TryParseFreqMhz(FilterBsfPassHighBox, out double ph) || ph < 0)
                    {
                        FilterBsfPassHighBox.Tag = "Invalid";
                        errors.Add(Pick("上通带起频格式无效", "Invalid upper passband start frequency"));
                        specErr = true;
                    }
                    else if (hasS2 && ph <= f2Chk)
                    {
                        FilterBsfPassHighBox.Tag = "Invalid";
                        errors.Add(Pick("上通带起频须大于阻带止频", "Upper passband start must be > stopband stop"));
                        specErr = true;
                    }
                }
            }
            CheckRangeOpt(FilterRejBox, Pick("带外抑制", "OOB Rejection"), 0.0, 140.0);
            CheckRangeOpt(FilterRippleBox, Pick("带内纹波", "Passband Ripple"), 0.0, 10.0);
            CheckRangeOpt(FilterEdgeLossBox, Pick("边带滚降插损", "Edge Roll-off"), 0.0, 15.0);
            if (_filterStopbandControls.Count == _filterStopbandsDraft.Count)
            {
                if (ValidateStopbandRowControls(_filterStopbandControls, "", errors, notices))
                    specErr = true;
            }
            else
            {
                for (int sbIdx = 0; sbIdx < _filterStopbandsDraft.Count; sbIdx++)
                {
                    var sbSpec = _filterStopbandsDraft[sbIdx];
                    if (sbSpec.FreqStopMhz <= sbSpec.FreqStartMhz)
                    {
                        errors.Add(Pick($"分段阻带 #{sbIdx + 1} 起频须小于止频", $"Stopband #{sbIdx + 1} start must be < stop"));
                        specErr = true;
                    }
                    if (sbSpec.RejectionDb <= 0.0)
                    {
                        errors.Add(Pick($"分段阻带 #{sbIdx + 1} 抑制度须大于 0 dB", $"Stopband #{sbIdx + 1} rejection must be > 0 dB"));
                        specErr = true;
                    }
                }
            }
        }
        else if (_draftKind == StageKind.Equalizer)
        {
            if (!TryParse(EqSlopeBox, out double slope))
            {
                EqSlopeBox.Tag = "Invalid";
                errors.Add(Pick("均衡斜率须为数字", "Equalizer slope must be numeric"));
                specErr = true;
            }
            else if (slope < -15.0 || slope > 20.0)
            {
                EqSlopeBox.Tag = "Clamped";
                notices.Add(Pick("均衡斜率超界将自动限幅", "Equalizer slope out of range (auto-clamped)"));
            }
            UpdateEqualizerSlopeButtons();
        }
        else if (_draftKind == StageKind.Attenuator && _attenuatorType == AttenuatorType.Dsa)
        {
            if (!TryParse(AttenStepBox, out double step))
            {
                AttenStepBox.Tag = "Invalid";
                errors.Add(Pick("微调步进须为数字", "Attenuation step must be numeric"));
                specErr = true;
            }
            else if (step < 0.05 || step > 20.0)
            {
                AttenStepBox.Tag = "Clamped";
                notices.Add(Pick("微调步进超界将自动限幅", "Attenuation step out of range (auto-clamped)"));
            }
            UpdateAttenStepButtons();
        }
        else if (_draftKind == StageKind.Attenuator && _attenuatorType == AttenuatorType.Vva)
        {
            if (!ValidateVvaCurveInputs(errors, notices))
                specErr = true;
        }
        else if (_draftKind == StageKind.SwitchFilterBank && _sfbDraft != null)
        {
            for (int ci = 0; ci < _sfbRowControls.Count && ci < _sfbDraft.Channels.Count; ci++)
            {
                var row = _sfbRowControls[ci];
                var ch = _sfbDraft.Channels[row.Index];
                string chLbl = string.IsNullOrWhiteSpace(ch.Name) ? $"CH{ci + 1}" : ch.Name;
                if (!TryParse(row.IlBox, out double ilVal))
                {
                    row.IlBox.Tag = "Invalid";
                    errors.Add(Pick($"滤波组通道「{chLbl}」插损须为数字", $"Channel \"{chLbl}\" IL must be numeric"));
                    specErr = true;
                }
                else if (Math.Abs(ilVal) > 60.0)
                {
                    row.IlBox.Tag = "Clamped";
                    notices.Add(Pick($"通道「{chLbl}」插损超界将自动限幅", $"Channel \"{chLbl}\" IL out of range (auto-clamped)"));
                }

                if (!ch.IsThru)
                {
                    bool hasF1 = false, hasF2 = false;
                    double f1Val = 0.0, f2Val = 0.0;
                    if (ch.FilterType != FilterType.LowPass)
                    {
                        if (!TryParseFreqMhz(row.F1Box, out f1Val, allowZero: true) || f1Val < 0.0)
                        {
                            row.F1Box.Tag = "Invalid";
                            errors.Add(Pick($"通道「{chLbl}」起频格式无效", $"Channel \"{chLbl}\" start freq is invalid"));
                            specErr = true;
                        }
                        else hasF1 = true;
                    }
                    if (ch.FilterType != FilterType.HighPass)
                    {
                        if (!TryParseFreqMhz(row.F2Box, out f2Val) || f2Val < 0.0)
                        {
                            row.F2Box.Tag = "Invalid";
                            errors.Add(Pick($"通道「{chLbl}」止频格式无效", $"Channel \"{chLbl}\" stop freq is invalid"));
                            specErr = true;
                        }
                        else hasF2 = true;
                    }
                    if (ch.FilterType is FilterType.BandPass or FilterType.BandStop && hasF1 && hasF2 && f1Val >= f2Val)
                    {
                        row.F1Box.Tag = "Invalid";
                        row.F2Box.Tag = "Invalid";
                        errors.Add(Pick($"通道「{chLbl}」起频须小于止频", $"Channel \"{chLbl}\" start must be < stop"));
                        specErr = true;
                    }
                    CheckRangeOpt(row.RippleBox, Pick($"通道「{chLbl}」带内波动", $"Channel \"{chLbl}\" ripple"), 0.0, 10.0);
                    if (!TryParse(row.RejBox, out double rejVal))
                    {
                        row.RejBox.Tag = "Invalid";
                        errors.Add(Pick($"通道「{chLbl}」带外抑制须为数字", $"Channel \"{chLbl}\" rejection must be numeric"));
                        specErr = true;
                    }
                    else if (Math.Abs(rejVal) > 140.0)
                    {
                        row.RejBox.Tag = "Clamped";
                        notices.Add(Pick($"通道「{chLbl}」带外抑制超界将自动限幅", $"Channel \"{chLbl}\" rejection out of range (auto-clamped)"));
                    }
                }

                bool isActiveDetailCh = ReferenceEquals(ch, GetActiveSfbChannel()) && !ch.IsThru
                    && ch.StopbandBands != null && _sfbActiveStopbandControls.Count == ch.StopbandBands.Count;
                if (isActiveDetailCh)
                {
                    if (ValidateStopbandRowControls(_sfbActiveStopbandControls, Pick($"通道「{chLbl}」", $"Channel \"{chLbl}\" "), errors, notices))
                        specErr = true;
                }
                else if (!ch.IsThru && ch.StopbandBands != null)
                {
                    if (ch.FilterType == FilterType.BandStop)
                    {
                        double bF1 = Math.Min(ch.FreqStartMhz, ch.FreqStopMhz);
                        double bF2 = Math.Max(ch.FreqStartMhz, ch.FreqStopMhz);
                        if (ch.BsfPassLowMhz is double bpl && bF1 > 0.0 && bpl >= bF1)
                        {
                            errors.Add(Pick($"通道「{chLbl}」BSF 下通带止频须小于阻带起频", $"Channel \"{chLbl}\" BSF lower passband end must be < stopband start"));
                            specErr = true;
                        }
                        if (ch.BsfPassHighMhz is double bph && bF2 > 0.0 && bph <= bF2)
                        {
                            errors.Add(Pick($"通道「{chLbl}」BSF 上通带起频须大于阻带止频", $"Channel \"{chLbl}\" BSF upper passband start must be > stopband stop"));
                            specErr = true;
                        }
                    }
                    for (int sbIdx = 0; sbIdx < ch.StopbandBands.Count; sbIdx++)
                    {
                        var sbSpec = ch.StopbandBands[sbIdx];
                        if (_sfbStopbandDraftText.TryGetValue(sbSpec, out var raw))
                        {
                            if (ValidateStopbandRawText(raw.F1, raw.F2, raw.Rej, Pick($"通道「{chLbl}」分段阻带 #{sbIdx + 1}", $"Channel \"{chLbl}\" stopband #{sbIdx + 1}"), errors, notices))
                                specErr = true;
                        }
                        else
                        {
                            if (sbSpec.FreqStopMhz <= sbSpec.FreqStartMhz)
                            {
                                errors.Add(Pick($"通道「{chLbl}」分段阻带 #{sbIdx + 1} 起频须小于止频", $"Channel \"{chLbl}\" stopband #{sbIdx + 1} start must be < stop"));
                                specErr = true;
                            }
                            if (sbSpec.RejectionDb <= 0.0)
                            {
                                errors.Add(Pick($"通道「{chLbl}」分段阻带 #{sbIdx + 1} 抑制度须大于 0 dB", $"Channel \"{chLbl}\" stopband #{sbIdx + 1} rejection must be > 0 dB"));
                                specErr = true;
                            }
                        }
                    }
                }
            }

            var activeCh = GetActiveSfbChannel();
            if (activeCh != null && !activeCh.IsThru)
            {
                CheckRangeOpt(SfbActiveEdgeBox, Pick("当前通道边带滚降插损", "Active channel edge roll-off"), 0.0, 15.0);
                if (activeCh.FilterType == FilterType.BandStop)
                {
                    double chF1 = Math.Min(activeCh.FreqStartMhz, activeCh.FreqStopMhz);
                    double chF2 = Math.Max(activeCh.FreqStartMhz, activeCh.FreqStopMhz);
                    if (!string.IsNullOrWhiteSpace(SfbActiveBsfLowBox.Text))
                    {
                        if (!TryParseFreqMhz(SfbActiveBsfLowBox, out double pl, allowZero: true) || pl < 0.0)
                        {
                            SfbActiveBsfLowBox.Tag = "Invalid";
                            errors.Add(Pick("BSF 下通带止频格式无效", "Invalid BSF lower passband end"));
                            specErr = true;
                        }
                        else if (chF1 > 0.0 && pl >= chF1)
                        {
                            SfbActiveBsfLowBox.Tag = "Invalid";
                            errors.Add(Pick("BSF 下通带止频须小于阻带起频", "BSF lower passband end must be < stopband start"));
                            specErr = true;
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(SfbActiveBsfHighBox.Text))
                    {
                        if (!TryParseFreqMhz(SfbActiveBsfHighBox, out double ph) || ph < 0.0)
                        {
                            SfbActiveBsfHighBox.Tag = "Invalid";
                            errors.Add(Pick("BSF 上通带起频格式无效", "Invalid BSF upper passband start"));
                            specErr = true;
                        }
                        else if (chF2 > 0.0 && ph <= chF2)
                        {
                            SfbActiveBsfHighBox.Tag = "Invalid";
                            errors.Add(Pick("BSF 上通带起频须大于阻带止频", "BSF upper passband start must be > stopband stop"));
                            specErr = true;
                        }
                    }
                }
            }
        }

        return specErr;
    }

    private static bool ValidateStopbandRowControls(
        List<StopbandRowControls> rows,
        string prefix,
        List<string> errors,
        List<string> notices)
    {
        bool hasErr = false;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (ValidateStopbandRawText(r.F1Box.Text, r.F2Box.Text, r.RejBox.Text, Pick($"{prefix}分段阻带 #{i + 1}", $"{prefix}Stopband #{i + 1}"), errors, notices, r.F1Box, r.F2Box, r.RejBox))
                hasErr = true;
        }
        return hasErr;
    }

    private static bool ValidateStopbandRawText(
        string? f1Text,
        string? f2Text,
        string? rejText,
        string label,
        List<string> errors,
        List<string> notices,
        TextBox? f1Box = null,
        TextBox? f2Box = null,
        TextBox? rejBox = null)
    {
        bool hasErr = false;
        if (f1Box != null) f1Box.Tag = null;
        if (f2Box != null) f2Box.Tag = null;
        if (rejBox != null) rejBox.Tag = null;

        bool okF1 = FreqRangeParser.TryParseSingleFreqMhz((f1Text ?? "").Trim(), out double f1, defaultUnitIsGhz: false, allowZero: true) && f1 >= 0.0;
        if (!okF1)
        {
            if (f1Box != null) f1Box.Tag = "Invalid";
            errors.Add(Pick($"{label} 起频格式无效", $"{label} start freq is invalid"));
            hasErr = true;
        }
        bool okF2 = FreqRangeParser.TryParseSingleFreqMhz((f2Text ?? "").Trim(), out double f2, defaultUnitIsGhz: false) && f2 >= 0.0;
        if (!okF2)
        {
            if (f2Box != null) f2Box.Tag = "Invalid";
            errors.Add(Pick($"{label} 止频格式无效", $"{label} stop freq is invalid"));
            hasErr = true;
        }
        if (okF1 && okF2 && f2 <= f1)
        {
            if (f1Box != null) f1Box.Tag = "Invalid";
            if (f2Box != null) f2Box.Tag = "Invalid";
            errors.Add(Pick($"{label} 起频须小于止频", $"{label} start must be < stop"));
            hasErr = true;
        }
        if (!UiHelpers.TryParseDouble(rejText, out double rej) || Math.Abs(rej) <= 0.0)
        {
            if (rejBox != null) rejBox.Tag = "Invalid";
            errors.Add(Pick($"{label} 抑制度须大于 0 dB", $"{label} rejection must be > 0 dB"));
            hasErr = true;
        }
        else if (Math.Abs(rej) > 140.0)
        {
            if (rejBox != null) rejBox.Tag = "Clamped";
            notices.Add(Pick($"{label} 抑制度超界将自动限幅", $"{label} rejection out of range (auto-clamped)"));
        }
        return hasErr;
    }
}
