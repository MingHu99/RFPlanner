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
        double fOut = RFPlanner.Core.Engines.SpurEngine.ComputeOutputFreq(fIn, lo, _mixerMode);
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
        bool isUp = _mixerMode.IsUpConversion();
        MixDiagramInLbl.Text = isUp ? Pick("输入 IF", "Input IF") : Pick("输入 RF", "Input RF");
        MixDiagramOutLbl.Text = isUp ? Pick("输出 RF", "Output RF") : Pick("输出 IF", "Output IF");
        MixerInFreqLbl.Text = isUp ? Pick("输入 IF (MHz)", "Input IF (MHz)") : Pick("输入 RF (MHz)", "Input RF (MHz)");
        MixerTargetIfLbl.Text = isUp ? Pick("输出 RF (MHz)", "Output RF (MHz)") : Pick("中频 IF (MHz)", "IF Freq (MHz)");
        if (_app.Project.ActiveState == 0)
            MixerAutoTrackCheck.ToolTip = isUp
                ? Pick("勾选后输入 IF 频率变化时自动跟踪本振 LO 以维持目标输出 RF 恒定", "Auto-track LO when input IF changes to hold output RF constant")
                : Pick("勾选后输入 RF 频率变化时自动跟踪本振 LO 以维持目标中频 IF 恒定", "Auto-track LO when input RF changes to hold target IF constant");
        if (MixerQuickFreqLbl != null)
            MixerQuickFreqLbl.Text = isUp ? Pick("常用 RF:", "Quick RF:") : Pick("常用 IF:", "Quick IF:");
        if (MixerQuickFreqPanel != null)
        {
            (string Text, string Tag)[] presets = isUp
                ? [("2.4G", "2400"), ("3.6G", "3600"), ("6G", "6000"), ("10G", "10000"), ("12G", "12000"), ("15G", "15000"), ("18G", "18000")]
                : [("70M", "70"), ("140M", "140"), ("300M", "300"), ("750M", "750"), ("1.2G", "1200"), ("2.4G", "2400"), ("3.6G", "3600")];
            for (int bi = 0; bi < MixerQuickFreqPanel.Children.Count && bi < presets.Length; bi++)
            {
                if (MixerQuickFreqPanel.Children[bi] is Button qb)
                {
                    qb.Content = presets[bi].Text;
                    qb.Tag = presets[bi].Tag;
                }
            }
        }
        MixerInFreqBox.Text = fIn.ToString("0.####", CultureInfo.InvariantCulture);
        MixDiagramInVal.Text = RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fIn);

        MixDiagramFormulaText.Text = _mixerMode switch
        {
            MixerMode.HighSideDown => Pick("高本振：IF = LO − RF", "High LO: IF = LO − RF"),
            MixerMode.LowSideDown => Pick("低本振：IF = RF − LO", "Low LO: IF = RF − LO"),
            MixerMode.UpConvert => Pick("低本振上变频：RF = IF + LO", "Low-LO Up: RF = IF + LO"),
            MixerMode.UpConvertDiff => Pick("高本振上变频：RF = LO − IF", "High-LO Up: RF = LO − IF"),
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
                    : _mixerMode == MixerMode.UpConvert
                        ? Pick($"⚠ 低本振上变频要求 输出RF > 输入IF + 10 MHz（当前输入 {fIn:0.#} MHz）", $"⚠ Low-LO up-conversion requires RF > IF + 10 MHz (Input = {fIn:0.#} MHz)")
                        : Pick("⚠ 当前频点所需本振 LO = 输入 + 输出 < 10 MHz", "⚠ Required LO = Input + Output must be ≥ 10 MHz");
                MixDiagramLoVal.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                MixDiagramOutVal.Text = RFPlanner.Core.Engines.CascadeEngine.FormatFreq(targetIf);
                return;
            }
        }

        if (hasLo)
        {
            double fOut = RFPlanner.Core.Engines.SpurEngine.ComputeOutputFreq(fIn, loMhz, _mixerMode);
            double fImg = RFPlanner.Core.Engines.FreqPlanEngine.ComputeOutputImageMhz(fIn, loMhz, _mixerMode);
            bool sidebandInverted = (_mixerMode == MixerMode.HighSideDown && loMhz < fIn)
                || (_mixerMode == MixerMode.LowSideDown && loMhz > fIn)
                || (_mixerMode == MixerMode.UpConvertDiff && loMhz < fIn);
            MixDiagramOutVal.Text = RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fOut);
            string imgLblCn = _mixerMode == MixerMode.UpConvertDiff ? "上边带" : (_mixerMode == MixerMode.UpConvert ? "下边带" : "镜像");
            string imgLblEn = _mixerMode == MixerMode.UpConvertDiff ? "USB" : (_mixerMode == MixerMode.UpConvert ? "LSB" : "Image");
            MixDiagramLoVal.Text = sidebandInverted
                ? Pick($"⚠ LO {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(loMhz)} 跨过 RF · 镜像 {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fImg)}", $"⚠ LO {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(loMhz)} crosses RF · Image {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fImg)}")
                : Pick($"LO {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(loMhz)} · {imgLblCn} {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fImg)}", $"LO {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(loMhz)} · {imgLblEn} {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fImg)}");
            MixDiagramLoVal.SetResourceReference(TextBlock.ForegroundProperty, sidebandInverted ? "WarningTextBrush" : "TextSecondaryBrush");
        }
        else
        {
            MixDiagramOutVal.Text = "—";
            MixDiagramLoVal.Text = _mixerMode.IsUpConversion()
                ? Pick("请输入本振 LO 或输出 RF", "Enter LO or target RF frequency")
                : Pick("请输入本振 LO 或中频 IF", "Enter LO or target IF frequency");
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
        var dlg = new SpurTableEditorDialog(label, cur, _app.SpurMaxOrder, isUpConvert: _mixerMode.IsUpConversion()) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _mixerSpurTableDraft = dlg.ResultTable.Clone();
            UpdateMixerButtons();
        }
    }

    private void MixSsb_Click(object s, RoutedEventArgs e) { _mixerNfMode = MixerNfMode.Ssb; UpdateMixerButtons(); RefreshValidationAndImpact(); }
    private void MixDsb_Click(object s, RoutedEventArgs e) { _mixerNfMode = MixerNfMode.DsbToSsb; UpdateMixerButtons(); RefreshValidationAndImpact(); }
}
