using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class StageEditorDialog
{
    private void PopulateV130Fields()
    {
        V130ProvenanceCombo.Items.Clear();
        V130ProvenanceCombo.Items.Add(Pick("自动推断（推荐）", "Auto-Infer (Recommended)"));
        V130ProvenanceCombo.Items.Add(StageDataProvenance.MeasuredS2p.DisplayName());
        V130ProvenanceCombo.Items.Add(StageDataProvenance.Datasheet.DisplayName());
        V130ProvenanceCombo.Items.Add(StageDataProvenance.Estimated.DisplayName());
        V130ProvenanceCombo.Items.Add(StageDataProvenance.Placeholder.DisplayName());

        TdPresetLnaBtn.Content = "LNA";
        TdPresetPaBtn.Content = "PA";
        TdPresetMixBtn.Content = Pick("混频", "Mixer");
        TdPresetPassBtn.Content = Pick("无源", "Passive");
        TdPresetClearBtn.Content = Pick("清空", "Clear");
        FreqParamHintText.Text = Pick(
            "频率表（支持 MHz/GHz）：每行「频率, 增益(dB), NF(dB)[, OIP3, OP1dB]」；若已加载 S2P，增益用 S2P，NF/OIP3/OP1dB 仍可由本表补充。温漂系数与工况 Δ 叠加，请勿重复录入。",
            "Freq table (MHz/GHz): 'Freq, Gain(dB), NF(dB)[, OIP3, OP1dB]'; with S2P loaded, Gain uses S2P while NF/OIP3/OP1dB still fuse from this table. TempDrift adds to per-state deltas — avoid double-counting.");

        PopulateV130FieldsFromStage(_stage);
    }

    private void PopulateV130FieldsFromStage(Stage src)
    {
        V130ProvenanceCombo.SelectedIndex = src.DataProvenance.HasValue ? ((int)src.DataProvenance.Value + 1) : 0;

        var inv = CultureInfo.InvariantCulture;
        var td = src.TempDrift;
        TdRefTempBox.Text = td != null ? td.RefTempC.ToString("0.#", inv) : "25";
        TdGainBox.Text = td != null && Math.Abs(td.GainDbPerC) > 1e-9 ? td.GainDbPerC.ToString("0.####", inv) : "";
        TdNfBox.Text = td != null && Math.Abs(td.NfDbPerC) > 1e-9 ? td.NfDbPerC.ToString("0.####", inv) : "";
        TdOip3Box.Text = td != null && Math.Abs(td.Oip3DbPerC) > 1e-9 ? td.Oip3DbPerC.ToString("0.####", inv) : "";
        TdOp1dbBox.Text = td != null && Math.Abs(td.Op1dbDbPerC) > 1e-9 ? td.Op1dbDbPerC.ToString("0.####", inv) : "";

        FreqParamTableBox.Text = Stage.FormatFreqParamTable(src.FreqParamTable);
        V130ModelExpander.IsExpanded = (td != null && td.HasAnyDrift) || (src.FreqParamTable != null && src.FreqParamTable.Count > 0);
    }

    private void ApplyV130FieldsToDraft(Stage draft)
    {
        draft.DataProvenance = V130ProvenanceCombo.SelectedIndex switch
        {
            1 => StageDataProvenance.MeasuredS2p,
            2 => StageDataProvenance.Datasheet,
            3 => StageDataProvenance.Estimated,
            4 => StageDataProvenance.Placeholder,
            _ => null
        };

        double refC = TryParse(TdRefTempBox, out double rc) ? Math.Clamp(rc, -100.0, 150.0) : 25.0;
        double dG = TryParse(TdGainBox, out double g) ? Math.Clamp(g, -1.0, 1.0) : 0.0;
        double dNf = TryParse(TdNfBox, out double n) ? Math.Clamp(n, -1.0, 1.0) : 0.0;
        double dO3 = TryParse(TdOip3Box, out double o3) ? Math.Clamp(o3, -1.0, 1.0) : 0.0;
        double dP1 = TryParse(TdOp1dbBox, out double p1) ? Math.Clamp(p1, -1.0, 1.0) : 0.0;
        var td = new StageTempDriftSpec
        {
            RefTempC = refC,
            GainDbPerC = dG,
            NfDbPerC = dNf,
            Oip3DbPerC = dO3,
            Op1dbDbPerC = dP1
        };
        draft.TempDrift = td.HasAnyDrift ? td : null;

        if (Stage.TryParseFreqParamTable(FreqParamTableBox.Text, out var pts, out _) && pts.Count > 0)
            draft.FreqParamTable = pts;
        else if (string.IsNullOrWhiteSpace(FreqParamTableBox.Text))
            draft.FreqParamTable = null;
    }

    private void ApplyTempDriftPreset(StageTempDriftSpec? preset)
    {
        var inv = CultureInfo.InvariantCulture;
        _ready = false;
        TdRefTempBox.Text = (preset?.RefTempC ?? 25.0).ToString("0.#", inv);
        TdGainBox.Text = preset != null && Math.Abs(preset.GainDbPerC) > 1e-9 ? preset.GainDbPerC.ToString("0.####", inv) : "";
        TdNfBox.Text = preset != null && Math.Abs(preset.NfDbPerC) > 1e-9 ? preset.NfDbPerC.ToString("0.####", inv) : "";
        TdOip3Box.Text = preset != null && Math.Abs(preset.Oip3DbPerC) > 1e-9 ? preset.Oip3DbPerC.ToString("0.####", inv) : "";
        TdOp1dbBox.Text = preset != null && Math.Abs(preset.Op1dbDbPerC) > 1e-9 ? preset.Op1dbDbPerC.ToString("0.####", inv) : "";
        _ready = true;
        RefreshValidationAndImpact();
    }

    private void TdPresetLna_Click(object s, RoutedEventArgs e) => ApplyTempDriftPreset(StageTempDriftSpec.LnaTypical());
    private void TdPresetPa_Click(object s, RoutedEventArgs e) => ApplyTempDriftPreset(StageTempDriftSpec.PaTypical());
    private void TdPresetMix_Click(object s, RoutedEventArgs e) => ApplyTempDriftPreset(StageTempDriftSpec.MixerTypical());
    private void TdPresetPass_Click(object s, RoutedEventArgs e) => ApplyTempDriftPreset(StageTempDriftSpec.PassiveTypical());
    private void TdPresetClear_Click(object s, RoutedEventArgs e) => ApplyTempDriftPreset(null);

    private void V130Combo_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_ready) RefreshValidationAndImpact();
    }
}
