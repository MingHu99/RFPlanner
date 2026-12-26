using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class LibraryEntryEditorDialog : Window
{
    private static readonly StageKind[] EditableKinds =
    [
        StageKind.Amplifier,
        StageKind.Filter,
        StageKind.SwitchFilterBank,
        StageKind.Mixer,
        StageKind.Attenuator,
        StageKind.Equalizer,
        StageKind.Switch,
        StageKind.Splitter,
        StageKind.Coupler,
        StageKind.Limiter,
        StageKind.Cable
    ];

    private static readonly int[] LibFilterOrders = [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];
    private readonly LibraryEntry? _existing;
    private bool _ready;

    public LibraryEntry? ResultEntry { get; private set; }
    public bool ReplaceAssetsOnSave { get; private set; }

    public LibraryEntryEditorDialog(LibraryEntry? existing = null)
    {
        _existing = existing;
        InitializeComponent();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                e.Handled = true;
                Save_Click(this, new RoutedEventArgs());
            }
        };
        MicaBackdropHelper.ApplyModernDialogChrome(this);
        Title = existing == null
            ? Pick("新建器件库条目", "New Component Library Entry")
            : Pick($"编辑器件 — {existing.Stage.PartNumber}", $"Edit Component — {existing.Stage.PartNumber}");

        KindCombo.ItemsSource = EditableKinds.Select(k => k.DisplayName()).ToList();

        if (existing != null)
        {
            VendorBox.Text = existing.Vendor;
            PartBox.Text = existing.Stage.PartNumber;
            NameBox.Text = PresetTextLocalizer.Localize(existing.Stage.Name);
            FreqBox.Text = existing.FreqRange;
            PackBox.Text = PresetTextLocalizer.Localize(existing.PackName);
            GroupBox.Text = PresetTextLocalizer.Localize(existing.Stage.Group);
            NotesBox.Text = PresetTextLocalizer.Localize(existing.Notes);
            MatchingNotesBox.Text = PresetTextLocalizer.Localize(existing.MatchingNotes);

            int kIdx = Array.IndexOf(EditableKinds, existing.Stage.Kind);
            KindCombo.SelectedIndex = kIdx >= 0 ? kIdx : 0;

            bool initPassive = existing.Stage.Kind.IsPassive();
            GainBox.Text = (initPassive ? Math.Abs(existing.Stage.GainDb) : existing.Stage.GainDb).ToString("0.####", CultureInfo.InvariantCulture);
            NfBox.Text = existing.Stage.NfDb.ToString("0.####", CultureInfo.InvariantCulture);
            Oip3Box.Text = existing.Stage.Oip3Dbm?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
            Oip2Box.Text = existing.Stage.Oip2Dbm?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
            Op1Box.Text = existing.Stage.Op1dbDbm?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
            VswrInBox.Text = existing.Stage.VswrIn.ToString("0.####", CultureInfo.InvariantCulture);
            VswrOutBox.Text = existing.Stage.VswrOut.ToString("0.####", CultureInfo.InvariantCulture);
            MaxPinBox.Text = existing.Stage.MaxPinDbm?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
            DcVoltBox.Text = existing.Stage.DcVoltageV > 0 ? existing.Stage.DcVoltageV.ToString("0.####", CultureInfo.InvariantCulture) : "";
            DcCurrBox.Text = existing.Stage.DcCurrentMa > 0 ? existing.Stage.DcCurrentMa.ToString("0.####", CultureInfo.InvariantCulture) : "";
            UnitCostBox.Text = existing.Stage.UnitCost > 0 ? existing.Stage.UnitCost.ToString("0.####", CultureInfo.InvariantCulture) : "";
            GainTolBox.Text = existing.Stage.GainTolDb.ToString("0.####", CultureInfo.InvariantCulture);
            NfTolBox.Text = existing.Stage.NfTolDb.ToString("0.####", CultureInfo.InvariantCulture);
            Oip3TolBox.Text = existing.Stage.Oip3TolDb.ToString("0.####", CultureInfo.InvariantCulture);

            var ft = existing.Stage.EffectiveFilterType();
            LibFilterTypeCombo.SelectedIndex = ft switch { FilterType.LowPass => 1, FilterType.HighPass => 2, FilterType.BandStop => 3, _ => 0 };
            LibFltStartBox.Text = existing.Stage.FilterPassbandStartMhz?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
            LibFltStopBox.Text = existing.Stage.FilterPassbandStopMhz?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
            LibFltRejBox.Text = existing.Stage.FilterRejectionDb?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
            LibFltRippleBox.Text = existing.Stage.FilterPassbandRippleDb > 0 ? existing.Stage.FilterPassbandRippleDb.ToString("0.###", CultureInfo.InvariantCulture) : "";
            LibFltEdgeBox.Text = existing.Stage.FilterBandEdgeLossDb > 0 ? existing.Stage.FilterBandEdgeLossDb.ToString("0.###", CultureInfo.InvariantCulture) : "";
            int targetOrd = existing.Stage.FilterOrder <= 0 ? 5 : Math.Clamp(existing.Stage.FilterOrder, LibFilterOrders[0], LibFilterOrders[^1]);
            int ordIdx = Array.IndexOf(LibFilterOrders, targetOrd);
            LibFltOrderCombo.SelectedIndex = ordIdx >= 0 ? ordIdx : Array.IndexOf(LibFilterOrders, 5);
        }
        else
        {
            VendorBox.Text = "Custom";
            PackBox.Text = Pick("用户自定义", "User Custom");
            FreqBox.Text = "2–18 GHz";
            KindCombo.SelectedIndex = 0;
            GainBox.Text = "18.0";
            NfBox.Text = "2.0";
            Oip3Box.Text = "30.0";
            Op1Box.Text = "18.0";
            VswrInBox.Text = "1.5";
            VswrOutBox.Text = "1.5";
            DcVoltBox.Text = "5";
            DcCurrBox.Text = "100";
            GainTolBox.Text = "0.5";
            NfTolBox.Text = "0.3";
            Oip3TolBox.Text = "1.5";
            LibFilterTypeCombo.SelectedIndex = 0;
            LibFltRejBox.Text = "50";
            LibFltOrderCombo.SelectedIndex = Array.IndexOf(LibFilterOrders, 5);
        }

        _ready = true;
        SyncKindMode();
        ValidateInputs();
    }

    private StageKind SelectedKind()
    {
        int idx = KindCombo.SelectedIndex;
        return idx >= 0 && idx < EditableKinds.Length ? EditableKinds[idx] : StageKind.Amplifier;
    }

    private FilterType SelectedLibFilterType() => LibFilterTypeCombo.SelectedIndex switch
    {
        1 => FilterType.LowPass,
        2 => FilterType.HighPass,
        3 => FilterType.BandStop,
        _ => FilterType.BandPass
    };

    private void SyncLibFilterLayout()
    {
        if (LibFilterSection == null) return;
        bool isFlt = SelectedKind() == StageKind.Filter;
        LibFilterSection.Visibility = isFlt ? Visibility.Visible : Visibility.Collapsed;
        if (!isFlt) return;

        var ft = SelectedLibFilterType();
        bool isLpf = ft == FilterType.LowPass;
        bool isHpf = ft == FilterType.HighPass;
        bool isBsf = ft == FilterType.BandStop;

        LibFltStartPanel.Visibility = isLpf ? Visibility.Collapsed : Visibility.Visible;
        LibFltStartCol.Width = isLpf ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        LibFltStartGapCol.Width = isLpf ? new GridLength(0) : new GridLength(8);
        LibFltStopPanel.Visibility = isHpf ? Visibility.Collapsed : Visibility.Visible;
        LibFltStopCol.Width = isHpf ? new GridLength(0) : new GridLength(1, GridUnitType.Star);

        LibFltStartLbl.Text = isHpf ? Pick("截止频率 fc (MHz)", "Cutoff fc (MHz)") : isBsf ? Pick("阻带起频 (MHz)", "Stopband Start (MHz)") : Pick("通带起频 (MHz)", "Passband Start (MHz)");
        LibFltStopLbl.Text = isLpf ? Pick("截止频率 fc (MHz)", "Cutoff fc (MHz)") : isBsf ? Pick("阻带止频 (MHz)", "Stopband Stop (MHz)") : Pick("通带止频 (MHz)", "Passband Stop (MHz)");
        LibFltRejLbl.Text = isBsf ? Pick("阻带陷波深度 (dB)", "Notch Depth (dB)") : isLpf ? Pick("高阻带抑制 (dB)", "High Stop Rej (dB)") : isHpf ? Pick("低阻带抑制 (dB)", "Low Stop Rej (dB)") : Pick("默认带外抑制 (dB)", "Stopband Rej (dB)");
        LibFltTypeLbl.SetResourceReference(TextBlock.ForegroundProperty, isBsf ? "WarningTextBrush" : "AccentTextBrush");
        LibFltStartLbl.SetResourceReference(TextBlock.ForegroundProperty, isBsf ? "WarningTextBrush" : "TextMutedBrush");
        LibFltStopLbl.SetResourceReference(TextBlock.ForegroundProperty, isBsf ? "WarningTextBrush" : "TextMutedBrush");
        LibFltRejLbl.SetResourceReference(TextBlock.ForegroundProperty, isBsf ? "WarningTextBrush" : "AccentTextBrush");
    }

    private void LibFilterTypeCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        SyncLibFilterLayout();
        ValidateInputs();
    }

    private void SyncKindMode()
    {
        if (!_ready) return;
        SyncLibFilterLayout();
        bool passive = SelectedKind().IsPassive();
        NfBox.IsReadOnly = passive;
        GainLbl.Text = passive ? Pick("插损 IL (dB)", "Insertion Loss IL (dB)") : Pick("增益 Gain (dB)", "Gain (dB)");
        GainBox.ToolTip = passive ? Pick("无源插入损耗 IL (dB)，输正负均可（自动按损耗计入）", "Passive insertion loss (dB); positive or negative accepted as loss") : Pick("器件功率增益 (dB)", "Stage power gain (dB)");
        NfLbl.Text = passive ? "NF (= IL)" : "NF (dB)";
        if (passive && TryParse(GainBox, out double g))
        {
            double il = Math.Abs(g);
            if (g < 0.0) GainBox.Text = il.ToString("0.####", CultureInfo.InvariantCulture);
            NfBox.Text = il.ToString("0.####", CultureInfo.InvariantCulture);
        }
        if (_existing == null)
        {
            if (passive && DcVoltBox.Text.Trim() == "5" && DcCurrBox.Text.Trim() == "100")
            {
                DcVoltBox.Text = "";
                DcCurrBox.Text = "";
            }
            else if (!passive && string.IsNullOrWhiteSpace(DcVoltBox.Text) && string.IsNullOrWhiteSpace(DcCurrBox.Text))
            {
                DcVoltBox.Text = "5";
                DcCurrBox.Text = "100";
            }
        }
        ValidateInputs();
    }

    private void KindCombo_Changed(object sender, SelectionChangedEventArgs e) => SyncKindMode();

    private void EntryField_ValidatedChanged(object sender, TextChangedEventArgs e) => ValidateInputs();

    private void GainBox_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        if (SelectedKind().IsPassive() && TryParse(GainBox, out double g))
        {
            double signedG = g > 0.0 ? -g : g;
            NfBox.Text = Math.Max(-signedG, 0.0).ToString("0.####", CultureInfo.InvariantCulture);
        }
        ValidateInputs();
    }

    private static bool TryParse(TextBox b, out double v) =>
        double.TryParse(b.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);

    private bool ValidateInputs()
    {
        if (!_ready) return true;
        var errors = new List<string>();
        bool hasIdentity = !string.IsNullOrWhiteSpace(PartBox.Text) || !string.IsNullOrWhiteSpace(NameBox.Text);
        PartBox.Tag = hasIdentity ? null : "Invalid";
        NameBox.Tag = hasIdentity ? null : "Invalid";
        if (!hasIdentity) errors.Add(Pick("请至少填写器件型号或器件名称", "Enter at least a part number or component name"));

        void CheckReq(TextBox box, string label, double? minVal = null, double? maxVal = null)
        {
            if (!TryParse(box, out double v)) { box.Tag = "Invalid"; errors.Add(Pick($"「{label}」需为有效数字", $"\"{label}\" must be a finite number")); return; }
            if (minVal.HasValue && v < minVal.Value) { box.Tag = "Invalid"; errors.Add(Pick($"「{label}」不能小于 {minVal.Value:0.##}", $"\"{label}\" cannot be less than {minVal.Value:0.##}")); return; }
            if (maxVal.HasValue && v > maxVal.Value) { box.Tag = "Invalid"; errors.Add(Pick($"「{label}」不能大于 {maxVal.Value:0.##}", $"\"{label}\" cannot exceed {maxVal.Value:0.##}")); return; }
            box.Tag = null;
        }
        void CheckOpt(TextBox box, string label, double? minVal = null, double? maxVal = null)
        {
            if (string.IsNullOrWhiteSpace(box.Text)) { box.Tag = null; return; }
            CheckReq(box, label, minVal, maxVal);
        }

        bool passive = SelectedKind().IsPassive();
        CheckReq(GainBox, passive ? Pick("插损 IL", "IL") : Pick("增益 Gain", "Gain"));
        if (!passive) CheckReq(NfBox, Pick("噪声系数 NF", "NF"), 0.0);
        else NfBox.Tag = null;
        CheckOpt(Oip3Box, "OIP3");
        CheckOpt(Oip2Box, "OIP2");
        CheckOpt(Op1Box, "OP1dB");
        CheckReq(VswrInBox, "VSWR In", 1.0, 20.0);
        CheckReq(VswrOutBox, "VSWR Out", 1.0, 20.0);
        CheckOpt(MaxPinBox, Pick("耐受 Pin", "Max Pin"));
        CheckOpt(DcVoltBox, Pick("供电 Vdc", "Supply Vdc"), 0.0);
        CheckOpt(DcCurrBox, Pick("电流 Idc", "Current Idc"), 0.0);
        CheckOpt(UnitCostBox, Pick("BOM 单价", "Unit Cost"), 0.0);
        CheckReq(GainTolBox, Pick("±G 容差", "±G Tol"), 0.0);
        CheckReq(NfTolBox, Pick("±NF 容差", "±NF Tol"), 0.0);
        CheckReq(Oip3TolBox, Pick("±OIP3 容差", "±OIP3 Tol"), 0.0);

        if (SelectedKind() == StageKind.Filter)
        {
            var ft = SelectedLibFilterType();
            bool CheckFreqOpt(TextBox box, string label, bool visible, out double? parsedMhz, bool allowZero = false)
            {
                parsedMhz = null;
                if (!visible || string.IsNullOrWhiteSpace(box.Text)) { box.Tag = null; return true; }
                if (!FreqRangeParser.TryParseSingleFreqMhz(box.Text.Trim(), out double f, defaultUnitIsGhz: false, allowZero: allowZero) || f < 0 || !double.IsFinite(f))
                {
                    box.Tag = "Invalid";
                    errors.Add(Pick($"「{label}」频率格式无效", $"Invalid frequency for \"{label}\""));
                    return false;
                }
                box.Tag = null;
                parsedMhz = f;
                return true;
            }
            bool okFs = CheckFreqOpt(LibFltStartBox, LibFltStartLbl.Text, ft != FilterType.LowPass, out double? fsVal, allowZero: true);
            bool okFe = CheckFreqOpt(LibFltStopBox, LibFltStopLbl.Text, ft != FilterType.HighPass, out double? feVal);
            var (rangeMin, rangeMax) = FreqRangeParser.ParseMhz(FreqBox.Text.Trim());
            bool hasExplicitBand = fsVal.HasValue || feVal.HasValue;
            double? effFs = ft == FilterType.BandPass ? (fsVal ?? rangeMin) : fsVal;
            double? effFe = ft == FilterType.BandPass ? (feVal ?? rangeMax) : feVal;
            bool invalidBandOrder = hasExplicitBand
                ? (effFs.HasValue && effFe.HasValue && effFs.Value >= effFe.Value)
                : (ft == FilterType.BandPass && rangeMin.HasValue && rangeMax.HasValue && rangeMin.Value > rangeMax.Value);
            if ((ft == FilterType.BandPass || ft == FilterType.BandStop) && okFs && okFe && invalidBandOrder)
            {
                if (fsVal.HasValue || !feVal.HasValue) LibFltStartBox.Tag = "Invalid";
                if (feVal.HasValue || !fsVal.HasValue) LibFltStopBox.Tag = "Invalid";
                errors.Add(ft == FilterType.BandStop
                    ? Pick("阻带起频必须小于阻带止频", "Stopband start must be less than stopband stop")
                    : Pick("通带起频必须小于通带止频", "Passband start must be less than passband stop"));
            }
            CheckOpt(LibFltRejBox, Pick("默认带外抑制", "Stopband Rej"), 0.0, 140.0);
            CheckOpt(LibFltRippleBox, Pick("带内波动", "Ripple"), 0.0, 10.0);
            CheckOpt(LibFltEdgeBox, Pick("边带滚降", "Edge Loss"), 0.0, 15.0);
        }

        bool ok = errors.Count == 0;
        EntryErrBanner.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        EntryErrText.Text = ok ? "" : string.Join(Pick("；", "; "), errors);
        SaveBtn.IsEnabled = ok;
        return ok;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        if (!ValidateInputs()) return;
        string part = PartBox.Text.Trim();
        string name = NameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(part)) part = name;
        if (string.IsNullOrWhiteSpace(name)) name = part;

        var kind = SelectedKind();
        string id = _existing?.Id ?? $"lib-custom-{Guid.NewGuid().ToString("N")[..8]}";
        bool kindChanged = _existing != null && _existing.Stage.Kind != kind;

        List<LibraryAsset> nextAssets;
        ReplaceAssetsOnSave = false;
        if (kindChanged && _existing!.Assets.Count > 0)
        {
            var choice = ModernMessageDialog.Show(
                this,
                Pick(
                    $"已更改器件大类（{_existing.Stage.Kind.DisplayName()} → {kind.DisplayName()}）。\n是否保留原有已绑定的 {_existing.Assets.Count} 个附件（S2P / PDF / 匹配）？",
                    $"Component type changed ({_existing.Stage.Kind.DisplayName()} → {kind.DisplayName()}).\nKeep the {_existing.Assets.Count} existing attachment(s) (S2P / PDF / matching)?"),
                Pick("变更器件类型", "Component Type Changed"),
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question,
                primaryText: Pick("保留附件", "Keep Files"),
                secondaryText: Pick("清除旧附件", "Clear Old Files"),
                cancelText: Pick("取消", "Cancel"));
            if (choice == MessageBoxResult.Cancel) return;
            if (choice == MessageBoxResult.No)
            {
                nextAssets = new List<LibraryAsset>();
                ReplaceAssetsOnSave = true;
            }
            else
            {
                nextAssets = CloneAssets(_existing.Assets, id);
            }
        }
        else
        {
            nextAssets = _existing != null ? CloneAssets(_existing.Assets, id) : new List<LibraryAsset>();
        }

        Stage stage;
        if (_existing != null && !kindChanged)
        {
            stage = _existing.Stage.Clone();
        }
        else
        {
            stage = Stage.DefaultForKind(kind, id);
            if (_existing != null)
            {
                stage.GainTolDb = _existing.Stage.GainTolDb;
                stage.NfTolDb = _existing.Stage.NfTolDb;
                stage.Oip3TolDb = _existing.Stage.Oip3TolDb;
            }
        }
        stage.Id = id;
        stage.Vendor = string.IsNullOrWhiteSpace(VendorBox.Text) ? "Custom" : VendorBox.Text.Trim();
        stage.PartNumber = part;
        stage.Name = name;
        stage.Group = GroupBox.Text.Trim();

        if (TryParse(GainBox, out double g))
            stage.GainDb = kind.IsPassive() ? (g > 0.0 ? -g : g) : g;
        if (kind.IsPassive())
            stage.NfDb = Math.Max(-stage.GainDb, 0.0);
        else if (TryParse(NfBox, out double nf))
            stage.NfDb = Math.Max(nf, 0.0);

        stage.Oip3Dbm = string.IsNullOrWhiteSpace(Oip3Box.Text) ? null : TryParse(Oip3Box, out double o3) ? o3 : stage.Oip3Dbm;
        stage.Oip2Dbm = string.IsNullOrWhiteSpace(Oip2Box.Text) ? null : TryParse(Oip2Box, out double o2) ? o2 : stage.Oip2Dbm;
        stage.Op1dbDbm = string.IsNullOrWhiteSpace(Op1Box.Text) ? null : TryParse(Op1Box, out double p1) ? p1 : stage.Op1dbDbm;
        if (TryParse(VswrInBox, out double vi)) stage.VswrIn = Math.Clamp(vi, 1.0, 20.0);
        if (TryParse(VswrOutBox, out double vo)) stage.VswrOut = Math.Clamp(vo, 1.0, 20.0);
        stage.MaxPinDbm = string.IsNullOrWhiteSpace(MaxPinBox.Text) ? null : TryParse(MaxPinBox, out double mp) ? mp : stage.MaxPinDbm;
        stage.DcVoltageV = string.IsNullOrWhiteSpace(DcVoltBox.Text) ? 0.0 : TryParse(DcVoltBox, out double dv) ? Math.Max(dv, 0.0) : stage.DcVoltageV;
        stage.DcCurrentMa = string.IsNullOrWhiteSpace(DcCurrBox.Text) ? 0.0 : TryParse(DcCurrBox, out double dc) ? Math.Max(dc, 0.0) : stage.DcCurrentMa;
        stage.UnitCost = string.IsNullOrWhiteSpace(UnitCostBox.Text) ? 0.0 : TryParse(UnitCostBox, out double uc) ? Math.Max(uc, 0.0) : stage.UnitCost;
        if (TryParse(GainTolBox, out double gt)) stage.GainTolDb = Math.Max(gt, 0.0);
        if (TryParse(NfTolBox, out double nt)) stage.NfTolDb = Math.Max(nt, 0.0);
        if (TryParse(Oip3TolBox, out double ot)) stage.Oip3TolDb = Math.Max(ot, 0.0);

        var (fMin, fMax) = FreqRangeParser.ParseMhz(FreqBox.Text.Trim());
        if (kind == StageKind.Filter)
        {
            var ft = SelectedLibFilterType();
            stage.FilterType = ft;
            bool hasExplicitStart = FreqRangeParser.TryParseSingleFreqMhz(LibFltStartBox.Text.Trim(), out double fs, defaultUnitIsGhz: false, allowZero: true);
            bool hasExplicitStop = FreqRangeParser.TryParseSingleFreqMhz(LibFltStopBox.Text.Trim(), out double fe, defaultUnitIsGhz: false);
            if (ft == FilterType.BandStop)
            {
                stage.FilterPassbandStartMhz = hasExplicitStart ? Math.Max(fs, 0.0) : null;
                stage.FilterPassbandStopMhz = hasExplicitStop ? Math.Max(fe, 0.0) : null;
            }
            else
            {
                stage.FilterPassbandStartMhz = ft == FilterType.LowPass ? null : (hasExplicitStart ? Math.Max(fs, 0.0) : fMin);
                stage.FilterPassbandStopMhz = ft == FilterType.HighPass ? null : (hasExplicitStop ? Math.Max(fe, 0.0) : fMax);
                stage.FilterBsfPassLowMhz = null;
                stage.FilterBsfPassHighMhz = null;
            }
            stage.FilterRejectionDb = string.IsNullOrWhiteSpace(LibFltRejBox.Text)
                ? null
                : TryParse(LibFltRejBox, out double fr) ? Math.Clamp(fr, 0.0, 140.0) : stage.FilterRejectionDb;
            stage.FilterPassbandRippleDb = TryParse(LibFltRippleBox, out double rip) ? Math.Clamp(rip, 0.0, 10.0) : 0.0;
            stage.FilterBandEdgeLossDb = TryParse(LibFltEdgeBox, out double edg) ? Math.Clamp(edg, 0.0, 15.0) : 0.0;
            int ordIdx = Math.Clamp(LibFltOrderCombo.SelectedIndex, 0, LibFilterOrders.Length - 1);
            stage.FilterOrder = LibFilterOrders[ordIdx];
        }
        else if (kind == StageKind.Attenuator)
            stage.AttenuatorType ??= AttenuatorTypeExtensions.InferFromText(name, part) ?? AttenuatorType.Dsa;
        else if (kind == StageKind.Splitter)
            stage.SplitterType ??= SplitterTypeExtensions.InferFromText(name, part) ?? SplitterType.Way2;
        else if (kind == StageKind.Switch)
            stage.SwitchType ??= SwitchTypeExtensions.InferFromText(name, part) ?? SwitchType.Spdt;
        else if (kind == StageKind.SwitchFilterBank)
        {
            double ilDb = Math.Max(-stage.GainDb, 0.0);
            if (_existing == null || kindChanged || stage.FilterBank == null)
            {
                stage.FilterBank ??= FilterBankSpec.DefaultBroadband4Band();
                foreach (var ch in stage.FilterBank.Channels)
                {
                    ch.InsertionLossDb = ilDb;
                    ch.VswrIn = stage.VswrIn;
                    ch.VswrOut = stage.VswrOut;
                }
            }
            else
            {
                bool gainEdited = _existing == null || kindChanged || Math.Abs(stage.GainDb - _existing.Stage.GainDb) > 1e-6;
                bool vswrInEdited = _existing == null || kindChanged || Math.Abs(stage.VswrIn - _existing.Stage.VswrIn) > 1e-6;
                bool vswrOutEdited = _existing == null || kindChanged || Math.Abs(stage.VswrOut - _existing.Stage.VswrOut) > 1e-6;
                if (gainEdited || vswrInEdited || vswrOutEdited)
                {
                    double probeFreq = fMin.HasValue && fMax.HasValue ? 0.5 * (fMin.Value + fMax.Value) : (fMin ?? fMax ?? 10000.0);
                    var activeCh = stage.FilterBank.Resolve(probeFreq, null).Channel ?? stage.FilterBank.Channels.FirstOrDefault();
                    if (activeCh != null)
                    {
                        if (gainEdited) activeCh.InsertionLossDb = ilDb;
                        if (vswrInEdited) activeCh.VswrIn = stage.VswrIn;
                        if (vswrOutEdited) activeCh.VswrOut = stage.VswrOut;
                    }
                }
            }
        }
        ResultEntry = new LibraryEntry
        {
            Id = id,
            Vendor = string.IsNullOrWhiteSpace(VendorBox.Text) ? "Custom" : VendorBox.Text.Trim(),
            FreqRange = FreqBox.Text.Trim(),
            FreqMinMhz = fMin,
            FreqMaxMhz = fMax,
            PackName = string.IsNullOrWhiteSpace(PackBox.Text) ? Pick("用户自定义", "User Custom") : PackBox.Text.Trim(),
            Notes = NotesBox.Text.Trim(),
            MatchingNotes = MatchingNotesBox.Text.Trim(),
            Stage = stage,
            Assets = nextAssets
        };

        DialogResult = true;
        Close();
    }

    private static List<LibraryAsset> CloneAssets(IEnumerable<LibraryAsset> source, string componentId) =>
        source.Select(a => new LibraryAsset
        {
            Id = a.Id,
            ComponentId = componentId,
            Kind = a.Kind,
            Label = a.Label,
            RelativePath = a.RelativePath,
            IsDefault = a.IsDefault,
            Notes = a.Notes
        }).ToList();
}
