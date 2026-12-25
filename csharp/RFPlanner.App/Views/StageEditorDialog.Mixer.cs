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
    private void MixerAutoTrack_Changed(object sender, RoutedEventArgs e)
    {
        if (MixerLoBox == null || MixerTargetIfBox == null || _mixerSyncing) return;
        bool auto = MixerAutoTrackCheck.IsChecked == true;
        bool isNonNominalState = _app.Project.ActiveState > 0 && _app.Project.ActiveState < _app.Project.States.Count;
        if (auto)
        {
            double fIn = GetStageFreqInMhz();
            double targetIf;
            if (isNonNominalState && !_pickedFromLibrary && _stage.Mixer != null)
            {
                // Re-checking in a non-nominal state resumes nominal auto-tracked TargetIfMhz (clearing state override)
                targetIf = Math.Max(_stage.Mixer.TargetIfMhz, 0.1);
                _mixerLastEditedIf = false;
                _mixerSyncing = true;
                MixerTargetIfBox.Text = targetIf.ToString("0.####", CultureInfo.InvariantCulture);
                _mixerSyncing = false;
            }
            else if (TryParseFreqMhz(MixerTargetIfBox, out double parsedIf))
            {
                targetIf = Math.Max(parsedIf, 0.1);
            }
            else
            {
                RefreshMixerDiagram();
                return;
            }

            double? lo = RFPlanner.Core.Engines.SpurEngine.ComputeLoForTargetIf(fIn, targetIf, _mixerMode);
            if (lo.HasValue)
            {
                _mixerSyncing = true;
                MixerLoBox.Text = lo.Value.ToString("0.####", CultureInfo.InvariantCulture);
                _mixerSyncing = false;
            }
        }
        RefreshMixerDiagram();
    }

    private void MixerLoBox_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _mixerSyncing || _draftKind != StageKind.Mixer) return;
        _mixerLastEditedIf = false;
        if (!TryParseFreqMhz(MixerLoBox, out double lo) || lo <= 0.0)
        {
            RefreshMixerDiagram();
            return;
        }
        double fIn = GetStageFreqInMhz();
        double fOut = _mixerMode switch
        {
            MixerMode.HighSideDown => Math.Abs(lo - fIn),
            MixerMode.LowSideDown => Math.Abs(fIn - lo),
            MixerMode.UpConvert => fIn + lo,
            _ => fIn
        };
        _mixerSyncing = true;
        MixerTargetIfBox.Text = fOut.ToString("0.####", CultureInfo.InvariantCulture);
        if (MixerAutoTrackCheck.IsChecked == true)
            MixerAutoTrackCheck.IsChecked = false;
        _mixerSyncing = false;
        RefreshMixerDiagram();
    }

    private void MixerTargetIfBox_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _mixerSyncing || _draftKind != StageKind.Mixer) return;
        _mixerLastEditedIf = true;
        bool isNonNominalState = _app.Project.ActiveState > 0 && _app.Project.ActiveState < _app.Project.States.Count;
        if (isNonNominalState && !_pickedFromLibrary && MixerAutoTrackCheck.IsChecked == true)
        {
            _mixerSyncing = true;
            MixerAutoTrackCheck.IsChecked = false;
            _mixerSyncing = false;
        }
        if (TryParseFreqMhz(MixerTargetIfBox, out double targetIf) && targetIf > 0.0)
        {
            double fIn = GetStageFreqInMhz();
            double? lo = RFPlanner.Core.Engines.SpurEngine.ComputeLoForTargetIf(fIn, targetIf, _mixerMode);
            if (lo.HasValue)
            {
                _mixerSyncing = true;
                MixerLoBox.Text = lo.Value.ToString("0.####", CultureInfo.InvariantCulture);
                _mixerSyncing = false;
            }
        }
        RefreshMixerDiagram();
    }

    private void QuickIf_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double ifMhz))
        {
            _mixerLastEditedIf = true;
            MixerTargetIfBox.Text = ifMhz.ToString("0.####", CultureInfo.InvariantCulture);
            RefreshMixerDiagram();
        }
    }

    private void RefreshMixerDiagram()
    {
        if (MixDiagramInVal == null || _draftKind != StageKind.Mixer) return;
        RefreshValidationAndImpact();
        double fIn = GetStageFreqInMhz();
        bool isUp = _mixerMode == MixerMode.UpConvert;
        MixDiagramInLbl.Text = isUp ? Pick("输入 IF", "Input IF") : Pick("输入 RF", "Input RF");
        MixDiagramOutLbl.Text = isUp ? Pick("输出 RF", "Output RF") : Pick("输出 IF", "Output IF");
        MixerInFreqLbl.Text = isUp ? Pick("输入 IF (MHz)", "Input IF (MHz)") : Pick("输入 RF (MHz)", "Input RF (MHz)");
        MixerTargetIfLbl.Text = isUp ? Pick("输出 RF (MHz)", "Output RF (MHz)") : Pick("中频 IF (MHz)", "IF Freq (MHz)");
        MixerInFreqBox.Text = fIn.ToString("0.####", CultureInfo.InvariantCulture);
        MixDiagramInVal.Text = RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fIn);

        MixDiagramFormulaText.Text = _mixerMode switch
        {
            MixerMode.HighSideDown => Pick("高本振：IF = LO − RF", "High LO: IF = LO − RF"),
            MixerMode.LowSideDown => Pick("低本振：IF = RF − LO", "Low LO: IF = RF − LO"),
            MixerMode.UpConvert => Pick("上变频：RF = IF + LO", "Up-Conv: RF = IF + LO"),
            _ => Pick("变频公式", "Mixing Formula")
        };

        bool hasIf = TryParseFreqMhz(MixerTargetIfBox, out double targetIf) && targetIf > 0.0;
        bool hasLo = TryParseFreqMhz(MixerLoBox, out double loMhz) && loMhz > 0.0;

        if (hasIf && _mixerLastEditedIf)
        {
            double? checkLo = RFPlanner.Core.Engines.SpurEngine.ComputeLoForTargetIf(fIn, targetIf, _mixerMode);
            if (!checkLo.HasValue)
            {
                MixDiagramLoVal.Text = _mixerMode == MixerMode.LowSideDown
                    ? Pick($"⚠ 低本振要求 IF < RF − 10 MHz（当前 RF {fIn:0.#} MHz）", $"⚠ Low-side LO requires IF < RF − 10 MHz (RF = {fIn:0.#} MHz)")
                    : Pick($"⚠ 上变频要求 输出RF > 输入IF + 10 MHz（当前输入 {fIn:0.#} MHz）", $"⚠ Up-conversion requires RF > IF + 10 MHz (Input = {fIn:0.#} MHz)");
                MixDiagramLoVal.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                MixDiagramOutVal.Text = RFPlanner.Core.Engines.CascadeEngine.FormatFreq(targetIf);
                return;
            }
        }

        if (hasLo)
        {
            double fOut = _mixerMode switch
            {
                MixerMode.HighSideDown => Math.Abs(loMhz - fIn),
                MixerMode.LowSideDown => Math.Abs(fIn - loMhz),
                MixerMode.UpConvert => fIn + loMhz,
                _ => fIn
            };
            // Exact physical image frequency: for downconversion, always |2*fLO - fRF| (opposite side of fLO from fRF)
            double fImg = _mixerMode == MixerMode.UpConvert
                ? Math.Abs(loMhz - fIn)
                : Math.Abs(2.0 * loMhz - fIn);
            bool sidebandInverted = (_mixerMode == MixerMode.HighSideDown && loMhz < fIn)
                || (_mixerMode == MixerMode.LowSideDown && loMhz > fIn);
            MixDiagramOutVal.Text = RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fOut);
            MixDiagramLoVal.Text = sidebandInverted
                ? Pick($"⚠ LO {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(loMhz)} 跨过 RF · 镜像 {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fImg)}", $"⚠ LO {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(loMhz)} crosses RF · Image {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fImg)}")
                : Pick($"LO {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(loMhz)} · 镜像 {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fImg)}", $"LO {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(loMhz)} · Image {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fImg)}");
            MixDiagramLoVal.SetResourceReference(TextBlock.ForegroundProperty, sidebandInverted ? "WarningTextBrush" : "TextSecondaryBrush");
        }
        else
        {
            MixDiagramOutVal.Text = "—";
            MixDiagramLoVal.Text = Pick("请输入本振 LO 或中频 IF", "Enter LO or target IF frequency");
            MixDiagramLoVal.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        }
    }

    private void UpdateMixerButtons()
    {
        bool prev = _mixerSyncing;
        _mixerSyncing = true;
        int mIdx = UiHelpers.MixerModeToIndex(_mixerMode);
        if (MixerModeCombo.SelectedIndex != mIdx)
            MixerModeCombo.SelectedIndex = mIdx;
        var curPreset = _mixerSpurTableDraft?.Preset ?? MixerSpurTablePreset.Level13DoubleBalanced;
        int pIdx = Array.IndexOf(MixerSpurPresets, curPreset);
        if (pIdx < 0) pIdx = 0;
        if (MixerSpurPresetCombo.SelectedIndex != pIdx)
            MixerSpurPresetCombo.SelectedIndex = pIdx;
        _mixerSyncing = prev;

        MixSsbBtn.Style = (Style)FindResource(_mixerNfMode == MixerNfMode.Ssb ? "CompactActivePillButton" : "CompactPillButton");
        MixDsbBtn.Style = (Style)FindResource(_mixerNfMode == MixerNfMode.DsbToSsb ? "CompactActivePillButton" : "CompactPillButton");
    }

    private void SwitchMixerMode(MixerMode newMode)
    {
        if (_mixerMode == newMode) return;
        _mixerMode = newMode;
        _mixerLastEditedIf = false;
        UpdateMixerButtons();

        double fIn = GetStageFreqInMhz();
        _mixerSyncing = true;
        if (TryParseFreqMhz(MixerTargetIfBox, out double desiredIf) && desiredIf > 0.0)
        {
            double? newLo = RFPlanner.Core.Engines.SpurEngine.ComputeLoForTargetIf(fIn, desiredIf, newMode);
            if (newLo.HasValue)
            {
                MixerLoBox.Text = newLo.Value.ToString("0.####", CultureInfo.InvariantCulture);
            }
            else
            {
                if (MixerAutoTrackCheck.IsChecked == true)
                    MixerAutoTrackCheck.IsChecked = false;
                if (TryParseFreqMhz(MixerLoBox, out double curLo) && curLo > 0.0)
                {
                    double recomputedOut = newMode == MixerMode.UpConvert ? fIn + curLo : Math.Abs(curLo - fIn);
                    MixerTargetIfBox.Text = recomputedOut.ToString("0.####", CultureInfo.InvariantCulture);
                }
            }
        }
        _mixerSyncing = false;
        RefreshMixerDiagram();
    }

    private void MixerModeCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _mixerSyncing || MixerModeCombo.SelectedIndex < 0) return;
        SwitchMixerMode(UiHelpers.IndexToMixerMode(MixerModeCombo.SelectedIndex));
    }

    private void MixerSpurPresetCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _mixerSyncing || MixerSpurPresetCombo.SelectedIndex < 0) return;
        var preset = MixerSpurPresets[Math.Clamp(MixerSpurPresetCombo.SelectedIndex, 0, MixerSpurPresets.Length - 1)];
        if (preset == MixerSpurTablePreset.Custom)
        {
            _mixerSpurTableDraft ??= MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            if (_mixerSpurTableDraft.Preset != MixerSpurTablePreset.Custom)
                _mixerSpurTableDraft.BasePreset = _mixerSpurTableDraft.Preset;
            _mixerSpurTableDraft.Preset = MixerSpurTablePreset.Custom;
        }
        else
        {
            _mixerSpurTableDraft = MixerSpurTable.FromPreset(preset);
            double refLo = _mixerSpurTableDraft.RefLoDriveDbm;
            if (!TryParse(MixerLoDriveBox, out double curLo) || Math.Abs(curLo - refLo) > 0.1)
            {
                var ans = ModernMessageDialog.Show(
                    this,
                    Pick(
                        $"所选杂散模型的标准本振驱动为 {refLo:+0.#;-0.#;0} dBm（当前为 {MixerLoDriveBox.Text.Trim()} dBm）。\n是否同步更新本振驱动功率？",
                        $"The selected spur model uses {refLo:+0.#;-0.#;0} dBm nominal LO drive (current: {MixerLoDriveBox.Text.Trim()} dBm).\nSync LO drive power to this preset?"),
                    Pick("同步本振驱动功率", "Sync LO Drive Power"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question,
                    primaryText: Pick($"同步为 {refLo:+0.#;-0.#;0} dBm", $"Sync to {refLo:+0.#;-0.#;0} dBm"),
                    secondaryText: Pick("保留当前值", "Keep Current"));
                if (ans == MessageBoxResult.Yes)
                {
                    _mixerSyncing = true;
                    MixerLoDriveBox.Text = refLo.ToString("0.#", CultureInfo.InvariantCulture);
                    _mixerSyncing = false;
                }
            }
        }
    }

    private void EditSpurTable_Click(object sender, RoutedEventArgs e)
    {
        var cur = _mixerSpurTableDraft ?? MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
        string label = string.IsNullOrWhiteSpace(PartBox.Text) ? NameBox.Text : $"{NameBox.Text} ({PartBox.Text})";
        var dlg = new SpurTableEditorDialog(label, cur, _app.SpurMaxOrder) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _mixerSpurTableDraft = dlg.ResultTable.Clone();
            UpdateMixerButtons();
        }
    }

    private void MixSsb_Click(object s, RoutedEventArgs e) { _mixerNfMode = MixerNfMode.Ssb; UpdateMixerButtons(); RefreshValidationAndImpact(); }
    private void MixDsb_Click(object s, RoutedEventArgs e) { _mixerNfMode = MixerNfMode.DsbToSsb; UpdateMixerButtons(); RefreshValidationAndImpact(); }
}
