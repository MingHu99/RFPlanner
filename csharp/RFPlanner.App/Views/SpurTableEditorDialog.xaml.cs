using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

/// <summary>
/// Standalone modal editor for a Mixer's m×n datasheet spur suppression table.
/// Delegates grid rendering &amp; zero-lag inline editing to the shared SpurMatrixControl (5×5 / 7×7 / 9×9).
/// </summary>
public partial class SpurTableEditorDialog : Window
{
    private static readonly MixerSpurTablePreset[] PresetOrder =
    [
        MixerSpurTablePreset.Level13DoubleBalanced,
        MixerSpurTablePreset.Level7DoubleBalanced,
        MixerSpurTablePreset.Level17TripleBalanced,
        MixerSpurTablePreset.ActiveGilbertCell,
        MixerSpurTablePreset.Custom
    ];

    private readonly MixerSpurTable _draft;
    private readonly bool _isUpConvert;
    private int _maxOrder = 7;
    private bool _syncing = true;

    public MixerSpurTable ResultTable => _draft;

    public SpurTableEditorDialog(string mixerLabel, MixerSpurTable initial, int initialMaxOrder = 7, bool isUpConvert = false)
    {
        _draft = initial.Clone();
        _isUpConvert = isUpConvert;
        _maxOrder = Math.Clamp(initialMaxOrder, 5, SpurMatrixControl.MaxSupportedOrder);
        InitializeComponent();
        MicaBackdropHelper.ApplyModernDialogChrome(this);

        TitleText.Text = string.IsNullOrWhiteSpace(mixerLabel) ? Pick("混频器", "Mixer") : mixerLabel;
        if (RefInLbl != null)
            RefInLbl.Text = _isUpConvert ? Pick("标定 IF (dBm)", "Ref IF (dBm)") : Pick("标定 RF (dBm)", "Ref RF (dBm)");
        PresetCombo.ItemsSource = PresetOrder.Select(p => p.DisplayName()).ToList();

        SpurMatrix.CellCommitted += (m, n, normalizedDbc) =>
        {
            CaptureRefInputsToDraft();
            _draft.SetCustomCellDbc(m, n, normalizedDbc);
            SyncControlsFromDraft(forceRefBoxes: false);
            BindMatrix(force: true);
        };

        _syncing = true;
        OrderCombo.SelectedIndex = _maxOrder <= 5 ? 0 : _maxOrder <= 7 ? 1 : 2;
        _syncing = false;

        SyncControlsFromDraft(forceRefBoxes: true);
        BindMatrix(force: true);
    }

    private void CaptureRefInputsToDraft()
    {
        if (UiHelpers.TryParseDouble(RefRfBox.Text, out double rRf))
            _draft.RefRfPinDbm = Math.Clamp(Math.Round(rRf, 2), -60.0, 20.0);
        if (UiHelpers.TryParseDouble(RefLoBox.Text, out double rLo))
            _draft.RefLoDriveDbm = Math.Clamp(Math.Round(rLo, 2), -10.0, 30.0);
    }

    private void RefBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || sender is not TextBox tb) return;
        bool ok = UiHelpers.TryParseDouble(tb.Text, out double val);
        if (!ok)
        {
            tb.Tag = "Invalid";
            UpdateOkEnabled();
            return;
        }
        if (ReferenceEquals(tb, RefRfBox))
        {
            bool clamped = val < -60.0 || val > 20.0;
            tb.Tag = clamped ? "Clamped" : null;
            _draft.RefRfPinDbm = Math.Clamp(Math.Round(val, 2), -60.0, 20.0);
        }
        else if (ReferenceEquals(tb, RefLoBox))
        {
            bool clamped = val < -10.0 || val > 30.0;
            tb.Tag = clamped ? "Clamped" : null;
            _draft.RefLoDriveDbm = Math.Clamp(Math.Round(val, 2), -10.0, 30.0);
        }
        UpdateOkEnabled();
    }

    private void UpdateOkEnabled()
    {
        bool rfInv = Equals(RefRfBox.Tag, "Invalid");
        bool loInv = Equals(RefLoBox.Tag, "Invalid");
        bool rfClamp = Equals(RefRfBox.Tag, "Clamped");
        bool loClamp = Equals(RefLoBox.Tag, "Clamped");
        if (OkBtn != null)
            OkBtn.IsEnabled = !rfInv && !loInv;

        if (RefNoticeBorder == null || RefNoticeText == null) return;
        string inSym = _isUpConvert ? "IF" : "RF";
        if (rfInv || loInv)
        {
            var invNames = new List<string>(2);
            if (rfInv) invNames.Add(Pick($"标定 {inSym}", $"Ref {inSym}"));
            if (loInv) invNames.Add(Pick("标定 LO", "Ref LO"));
            RefNoticeText.Text = Pick($"{string.Join("、", invNames)} 请输入有效数字", $"Enter a finite number for {string.Join(" & ", invNames)}.");
            RefNoticeBorder.SetResourceReference(Border.BackgroundProperty, "DangerSoftBrush");
            RefNoticeBorder.SetResourceReference(Border.BorderBrushProperty, "DangerBorderBrush");
            RefNoticeText.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
            RefNoticeBorder.Visibility = Visibility.Visible;
        }
        else if (rfClamp || loClamp)
        {
            var clampParts = new List<string>(2);
            if (rfClamp) clampParts.Add(Pick($"标定 {inSym} 已按 -60 ~ +20 dBm 限幅为 {_draft.RefRfPinDbm:0.##} dBm", $"Ref {inSym} clamped to {_draft.RefRfPinDbm:0.##} dBm (-60 to +20 dBm)"));
            if (loClamp) clampParts.Add(Pick($"标定 LO 已按 -10 ~ +30 dBm 限幅为 {_draft.RefLoDriveDbm:0.##} dBm", $"Ref LO clamped to {_draft.RefLoDriveDbm:0.##} dBm (-10 to +30 dBm)"));
            RefNoticeText.Text = string.Join(Pick("；", "; "), clampParts);
            RefNoticeBorder.SetResourceReference(Border.BackgroundProperty, "WarningSoftBrush");
            RefNoticeBorder.SetResourceReference(Border.BorderBrushProperty, "WarningBorderBrush");
            RefNoticeText.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
            RefNoticeBorder.Visibility = Visibility.Visible;
        }
        else
        {
            RefNoticeBorder.Visibility = Visibility.Collapsed;
        }
    }

    private void SyncControlsFromDraft(bool forceRefBoxes = false)
    {
        _syncing = true;
        int idx = Array.IndexOf(PresetOrder, _draft.Preset);
        if (idx < 0) idx = 0;
        if (PresetCombo.SelectedIndex != idx) PresetCombo.SelectedIndex = idx;
        if (forceRefBoxes || (!RefRfBox.IsKeyboardFocused && RefRfBox.Tag == null))
        {
            RefRfBox.Text = _draft.RefRfPinDbm.ToString("0.##", CultureInfo.InvariantCulture);
            RefRfBox.Tag = null;
        }
        if (forceRefBoxes || (!RefLoBox.IsKeyboardFocused && RefLoBox.Tag == null))
        {
            RefLoBox.Text = _draft.RefLoDriveDbm.ToString("0.##", CultureInfo.InvariantCulture);
            RefLoBox.Tag = null;
        }
        _syncing = false;
        UpdateOkEnabled();
    }

    private void BindMatrix(bool force = false) =>
        SpurMatrix.Bind(_draft, _maxOrder, _draft.RefRfPinDbm, _draft.RefLoDriveDbm, editBaseline: true, forceRefresh: force, isUpConvert: _isUpConvert);

    private void OrderCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || SpurMatrix == null || OrderCombo.SelectedIndex < 0) return;
        SpurMatrix.CommitPendingEdit();
        _maxOrder = OrderCombo.SelectedIndex switch { 0 => 5, 2 => 9, _ => 7 };
        BindMatrix(force: true);
    }

    private void PresetCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || SpurMatrix == null || PresetCombo.SelectedIndex < 0) return;
        SpurMatrix.CancelEdit();
        var chosen = PresetOrder[Math.Clamp(PresetCombo.SelectedIndex, 0, PresetOrder.Length - 1)];
        if (chosen == MixerSpurTablePreset.Custom)
        {
            if (_draft.Preset != MixerSpurTablePreset.Custom)
                _draft.BasePreset = _draft.Preset;
            _draft.Preset = MixerSpurTablePreset.Custom;
            return;
        }

        var fresh = MixerSpurTable.FromPreset(chosen);
        _draft.Preset = fresh.Preset;
        _draft.BasePreset = fresh.BasePreset;
        _draft.RefRfPinDbm = fresh.RefRfPinDbm;
        _draft.RefLoDriveDbm = fresh.RefLoDriveDbm;
        _draft.CustomOverrides.Clear();
        SyncControlsFromDraft(forceRefBoxes: true);
        BindMatrix(force: true);
    }

    private void ResetDefault_Click(object sender, RoutedEventArgs e)
    {
        SpurMatrix.CancelEdit();
        var basePreset = _draft.Preset == MixerSpurTablePreset.Custom ? _draft.BasePreset : _draft.Preset;
        var fresh = MixerSpurTable.FromPreset(basePreset);
        _draft.Preset = fresh.Preset;
        _draft.BasePreset = fresh.BasePreset;
        _draft.RefRfPinDbm = fresh.RefRfPinDbm;
        _draft.RefLoDriveDbm = fresh.RefLoDriveDbm;
        _draft.CustomOverrides.Clear();
        SyncControlsFromDraft(forceRefBoxes: true);
        BindMatrix(force: true);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            Ok_Click(sender, e);
            e.Handled = true;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        if (Equals(RefRfBox.Tag, "Invalid") || Equals(RefLoBox.Tag, "Invalid")) return;
        SpurMatrix.CommitPendingEdit();
        CaptureRefInputsToDraft();

        DialogResult = true;
        Close();
    }
}
