using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class StageEditorDialog : Window
{
    private readonly AppController _app;
    private readonly int _stageIdx;
    private readonly Stage _stage;
    private StageKind _draftKind;
    private bool _ready;
    private FilterType _filterType;
    private bool _filterManuallyPicked;
    private SplitterType _splitterType;
    private bool _splitterManuallyPicked;
    private SwitchType _switchType;
    private bool _switchManuallyPicked;
    private AttenuatorType _attenuatorType;
    private bool _attenManuallyPicked;
    private FilterBankSpec? _sfbDraft;
    private int? _sfbStateChannelOverride;
    private double _sfbIpRefGainDb;
    private double? _sfbOrigOip3;
    private double? _sfbOrigOip2;
    private double? _sfbOrigOp1;
    private static readonly MixerSpurTablePreset[] MixerSpurPresets =
    [
        MixerSpurTablePreset.Level13DoubleBalanced,
        MixerSpurTablePreset.Level7DoubleBalanced,
        MixerSpurTablePreset.Level17TripleBalanced,
        MixerSpurTablePreset.ActiveGilbertCell,
        MixerSpurTablePreset.Custom
    ];

    private MixerMode _mixerMode = MixerMode.HighSideDown;
    private MixerNfMode _mixerNfMode = MixerNfMode.Ssb;
    private MixerSpurTable? _mixerSpurTableDraft;
    private bool _mixerSyncing;
    private bool _mixerLastEditedIf;
    private double _couplerCouplingDb = 10.0;
    private bool _couplerIsCoupledPort;
    private bool _inRef;
    private bool _pickedFromLibrary;
    private string? _pickedS2pStoredPath;
    private bool _s2pManuallyEdited;
    private string? _draftS2pPath;
    private Touchstone2Port? _draftS2p;
    private string? _draftS2pError;
    private ChainSummary? _baselineSummary;
    private double? _baselineMinP1;

    /// <summary>When non-null after closing, caller should immediately open the editor on this stage index.</summary>
    public int? NextNavigateStageIndex { get; private set; }

    public static void ShowSteppable(AppController app, int initialStageIdx, Window? owner)
    {
        int curIdx = initialStageIdx;
        while (curIdx >= 0 && curIdx < app.Project.Stages.Count)
        {
            app.SelectStage(curIdx);
            var dlg = new StageEditorDialog(app, curIdx) { Owner = owner };
            dlg.ShowDialog();
            if (dlg.NextNavigateStageIndex is int next && next >= 0 && next < app.Project.Stages.Count)
                curIdx = next;
            else
                break;
        }
    }

    public StageEditorDialog(AppController app, int stageIdx)
    {
        _app = app;
        _stageIdx = stageIdx;
        _stage = app.Project.Stages[stageIdx];
        _draftKind = _stage.Kind;
        _inRef = false;
        _filterType = _stage.EffectiveFilterType();
        _filterManuallyPicked = _stage.FilterType.HasValue;
        _splitterType = _stage.EffectiveSplitterType();
        _splitterManuallyPicked = _stage.SplitterType.HasValue;
        _switchType = _stage.EffectiveSwitchType();
        _switchManuallyPicked = _stage.SwitchType.HasValue;
        _attenuatorType = _stage.EffectiveAttenuatorType();
        _attenManuallyPicked = _stage.AttenuatorType.HasValue;
        if (_draftKind == StageKind.SwitchFilterBank)
        {
            _sfbDraft = (_stage.FilterBank ?? FilterBankSpec.DefaultBroadband4Band()).Clone();
            if (_app.Project.ActiveState > 0 && _app.Project.ActiveState < _app.Project.States.Count
                && _app.Project.States[_app.Project.ActiveState].StageChannelOverrides.TryGetValue(_stage.Id, out int stChOv))
            {
                _sfbStateChannelOverride = stChOv;
            }
        }

        InitializeComponent();
        double targetH = _draftKind switch
        {
            StageKind.SwitchFilterBank => 760.0,
            StageKind.Filter or StageKind.Mixer => 720.0,
            StageKind.Attenuator when _attenuatorType == AttenuatorType.Vva => 720.0,
            _ => 630.0
        };
        Height = ComputeClampedInitialHeight(targetH, MinHeight, MaxHeight, SystemParameters.WorkArea.Height, out double effMinH);
        if (effMinH < MinHeight) MinHeight = effMinH;
        if (app.Project.Stages.Count <= 1)
        {
            DeleteStageButton.IsEnabled = false;
            DeleteStageButton.ToolTip = Pick("链路至少需保留 1 级器件", "At least 1 stage is required in the chain");
            ToolTipService.SetShowOnDisabled(DeleteStageButton, true);
        }
        StageStepBadge.Text = $"S{_stageIdx + 1} / {app.Project.Stages.Count}";
        PrevStageBtn.IsEnabled = _stageIdx > 0;
        NextStageBtn.IsEnabled = _stageIdx + 1 < app.Project.Stages.Count;
        PrevStageBtn.ToolTip = Pick("保存并切换至上一级 (Alt+←)", "Save & go to previous stage (Alt+Left)");
        NextStageBtn.ToolTip = Pick("保存并切换至下一级 (Alt+→)", "Save & go to next stage (Alt+Right)");

        PreviewKeyDown += (_, e) =>
        {
            var mods = System.Windows.Input.Keyboard.Modifiers;
            var k = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            if (k == System.Windows.Input.Key.Enter && mods == System.Windows.Input.ModifierKeys.Control)
            {
                e.Handled = true;
                Save_Click(this, new RoutedEventArgs());
            }
            else if (mods == System.Windows.Input.ModifierKeys.Alt && k == System.Windows.Input.Key.Left && _stageIdx > 0)
            {
                e.Handled = true;
                NavigateStageBy(-1);
            }
            else if (mods == System.Windows.Input.ModifierKeys.Alt && k == System.Windows.Input.Key.Right && _stageIdx + 1 < _app.Project.Stages.Count)
            {
                e.Handled = true;
                NavigateStageBy(1);
            }
        };
        MixerSpurPresetCombo.ItemsSource = MixerSpurPresets.Select(p => p.DisplayName()).ToList();
        MicaBackdropHelper.ApplyModernDialogChrome(this);

        _draftS2pPath = _stage.S2pPath;
        var baseEval = _app.GetCachedEval();
        _baselineSummary = baseEval.Summary;
        _baselineMinP1 = baseEval.Stages.Where(s => !s.Bypassed && s.BackoffToP1db.HasValue).Select(s => s.BackoffToP1db).Min();
        PopulateFields();
        PopulateV130Fields();
        _ready = true;
        UpdatePreview();
        RefreshS2pStatusDisplay();
        RefreshValidationAndImpact();
    }

    internal static double ComputeClampedInitialHeight(double targetH, double minH, double maxH, double workAreaHeight, out double effectiveMinH)
    {
        double maxWorkH = workAreaHeight > 460.0 ? Math.Max(360.0, workAreaHeight - 48.0) : maxH;
        double effMaxH = Math.Min(maxH, maxWorkH);
        effectiveMinH = Math.Min(minH, effMaxH);
        return Math.Clamp(targetH, effectiveMinH, effMaxH);
    }

    private void OpenLibPicker_Click(object sender, RoutedEventArgs e)
    {
        var picker = new ComponentPickerDialog(_app, _draftKind, PartBox.Text.Trim())
        {
            Owner = this
        };
        if (picker.ShowDialog() == true && picker.SelectedEntry != null)
        {
            ApplyLibraryEntry(picker.SelectedEntry);
        }
    }

    private void ApplyKindLayout()
    {
        bool passive = _draftKind.IsPassive();
        bool isSfb = _draftKind == StageKind.SwitchFilterBank;
        GainBox.IsReadOnly = isSfb;
        NfBox.IsReadOnly = passive;
        GainLbl.Text = isSfb ? Pick("当前选通通道插损 IL (dB)", "Active Channel IL (dB)") : (passive ? Pick("插损 IL (dB)", "Loss IL (dB)") : Pick("增益 Gain (dB)", "Gain (dB)"));
        GainBox.ToolTip = passive ? Pick("无源插入损耗 IL (dB)，输正负均可（自动按损耗计入）", "Passive insertion loss IL (dB); positive or negative input is treated as loss") : Pick("器件功率增益 (dB)", "Stage power gain (dB)");
        double effTempK = _baselineSummary?.EffectiveTempK ?? _app.Project.Config.TemperatureK;
        double effTempC = effTempK - 273.15;
        bool isT0 = Math.Abs(effTempK - CascadeEngine.T0Kelvin) < 0.05;
        NfLbl.Text = passive ? (isT0 ? Pick("噪声系数 NF (dB · 290K)", "Noise Figure NF (dB · 290K)") : Pick($"噪声系数 NF (dB · {effTempC:0.#}°C)", $"Noise Figure NF (dB · {effTempC:0.#}°C)")) : Pick("噪声系数 NF (dB)", "Noise Figure NF (dB)");
        NfBox.ToolTip = passive ? Pick($"无源损耗按物理温度 {effTempC:0.#}°C 折算 IEEE 噪声系数：F = 1 + (L−1)·(T/290K)", $"Passive loss referred to physical temperature {effTempC:0.#}°C via IEEE NF: F = 1 + (L−1)·(T/290K)") : null;
        FilterTypeSection.Visibility = _draftKind == StageKind.Filter ? Visibility.Visible : Visibility.Collapsed;
        EqualizerSection.Visibility = _draftKind == StageKind.Equalizer ? Visibility.Visible : Visibility.Collapsed;
        CouplerSection.Visibility = _draftKind == StageKind.Coupler ? Visibility.Visible : Visibility.Collapsed;
        CableSection.Visibility = _draftKind == StageKind.Cable ? Visibility.Visible : Visibility.Collapsed;
        SplitterTypeSection.Visibility = _draftKind == StageKind.Splitter ? Visibility.Visible : Visibility.Collapsed;
        SwitchTypeSection.Visibility = _draftKind == StageKind.Switch ? Visibility.Visible : Visibility.Collapsed;
        AttenuatorTypeSection.Visibility = _draftKind == StageKind.Attenuator ? Visibility.Visible : Visibility.Collapsed;
        FilterBankSection.Visibility = isSfb ? Visibility.Visible : Visibility.Collapsed;
        MixerSection.Visibility = _draftKind == StageKind.Mixer ? Visibility.Visible : Visibility.Collapsed;
        SecS2p.Visibility = isSfb ? Visibility.Collapsed : Visibility.Visible;
        // D7: Collapse right Impact sidebar into a top compact bar for SwitchFilterBank so its 10-col table fits cleanly
        ImpactCol.Width = isSfb ? new GridLength(0) : new GridLength(204);
        ImpactGapCol.Width = isSfb ? new GridLength(0) : new GridLength(10);
        ImpactSideBorder.Visibility = isSfb ? Visibility.Collapsed : Visibility.Visible;
        ImpactCompactBar.Visibility = isSfb ? Visibility.Visible : Visibility.Collapsed;
        StateDeltaNfCol.Visibility = passive ? Visibility.Collapsed : Visibility.Visible;
        UpdateDcPowerVisibility();
        UpdateLimiterLabels();
        UpdateFilterPassbandEnabled();
    }

    private bool StageKindUsesDcPower() => _draftKind switch
    {
        StageKind.Amplifier or StageKind.Mixer or StageKind.Switch or StageKind.SwitchFilterBank => true,
        StageKind.Attenuator => _attenuatorType.IsTunable(),
        _ => false
    };

    private void UpdateDcPowerVisibility()
    {
        if (DcVoltPanel == null || DcCurrPanel == null) return;
        bool showDc = StageKindUsesDcPower();
        DcVoltPanel.Visibility = showDc ? Visibility.Visible : Visibility.Collapsed;
        DcCurrPanel.Visibility = showDc ? Visibility.Visible : Visibility.Collapsed;
        DcVoltCol.Width = showDc ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        DcVoltGapCol.Width = showDc ? new GridLength(8) : new GridLength(0);
        DcCurrCol.Width = showDc ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        DcCurrGapCol.Width = showDc ? new GridLength(8) : new GridLength(0);
    }

    private void UpdateLimiterLabels()
    {
        if (P1Lbl == null || MaxPinLbl == null) return;
        bool isLim = _draftKind == StageKind.Limiter;
        P1Lbl.Text = isLim ? (_inRef ? Pick("限幅起限 IP1dB (dBm)", "Limit Threshold IP1dB (dBm)") : Pick("限幅钳位 OP1dB (dBm)", "Clamp Level OP1dB (dBm)")) : (_inRef ? "IP1dB (dBm)" : "OP1dB (dBm)");
        P1Lbl.SetResourceReference(TextBlock.ForegroundProperty, isLim ? "WarningTextBrush" : "TextMutedBrush");
        MaxPinLbl.Text = isLim ? Pick("最大耐受 Pin (dBm)", "Max Survival Pin (dBm)") : Pick("耐受 Pin (dBm)", "Max Pin (dBm)");
        MaxPinLbl.SetResourceReference(TextBlock.ForegroundProperty, isLim ? "WarningTextBrush" : "TextMutedBrush");
    }

    private string FormatPassiveEffectiveNf(double lossDb) =>
        CascadeEngine.ComputePassiveEffectiveNfDb(lossDb, _baselineSummary?.EffectiveTempK ?? _app.Project.Config.TemperatureK)
            .ToString("F2", CultureInfo.InvariantCulture);

    private static double NormalizePassiveGainInput(double entered) => entered > 0.0 ? -entered : entered;

    private void UpdateFilterPassbandEnabled() => UpdateFilterTopologyLayout();


    private void ApplyLibraryEntry(LibraryEntry entry)
    {
        var src = entry.Stage;
        _pickedFromLibrary = true;
        _draftKind = src.Kind;
        string? s2pFull = _app.Library.ResolveAssetFullPath(entry.DefaultS2pAsset);
        _pickedS2pStoredPath = !string.IsNullOrEmpty(s2pFull) && File.Exists(s2pFull)
            ? (!string.IsNullOrWhiteSpace(entry.DefaultS2pAsset?.RelativePath) ? entry.DefaultS2pAsset.RelativePath : s2pFull)
            : null;

        bool prevReady = _ready;
        _ready = false;
        _sfbStopbandDraftText.Clear();
        try
        {
            ApplyKindLayout();

            NameBox.Text = RFPlanner.Core.Localization.PresetTextLocalizer.Localize(src.Name);
            PartBox.Text = src.PartNumber;
            VendorBox.Text = !string.IsNullOrWhiteSpace(entry.Vendor) ? entry.Vendor : src.Vendor;
            if (string.IsNullOrWhiteSpace(GroupBox.Text) && !string.IsNullOrWhiteSpace(src.Group))
                GroupBox.Text = RFPlanner.Core.Localization.PresetTextLocalizer.Localize(src.Group);

            bool passive = _draftKind.IsPassive();
            double effGain = passive ? Math.Min(src.GainDb, 0.0) : src.GainDb;
            GainBox.Text = (passive ? Math.Abs(effGain) : effGain).ToString(CultureInfo.InvariantCulture);
            NfBox.Text = passive ? FormatPassiveEffectiveNf(-effGain) : src.NfDb.ToString(CultureInfo.InvariantCulture);

            string FmtIp(double? outVal, bool isP1 = false) => outVal.HasValue
                ? (_inRef ? outVal.Value - effGain + (isP1 && _draftKind != StageKind.Limiter ? 1.0 : 0.0) : outVal.Value).ToString(CultureInfo.InvariantCulture)
                : "";
            Oip3Box.Text = FmtIp(src.Oip3Dbm);
            Oip2Box.Text = FmtIp(src.Oip2Dbm);
            Op1Box.Text = FmtIp(src.Op1dbDbm, isP1: true);

            VswrInBox.Text = src.VswrIn.ToString(CultureInfo.InvariantCulture);
            VswrOutBox.Text = src.VswrOut.ToString(CultureInfo.InvariantCulture);
            GainTolBox.Text = src.GainTolDb.ToString(CultureInfo.InvariantCulture);
            NfTolBox.Text = src.NfTolDb.ToString(CultureInfo.InvariantCulture);
            Oip3TolBox.Text = src.Oip3TolDb.ToString(CultureInfo.InvariantCulture);

            MaxPinBox.Text = src.MaxPinDbm?.ToString(CultureInfo.InvariantCulture) ?? "";
            DcVoltBox.Text = src.DcVoltageV > 0 ? src.DcVoltageV.ToString(CultureInfo.InvariantCulture) : "";
            DcCurrBox.Text = src.DcCurrentMa > 0 ? src.DcCurrentMa.ToString(CultureInfo.InvariantCulture) : "";
            UnitCostBox.Text = src.UnitCost > 0 ? src.UnitCost.ToString(CultureInfo.InvariantCulture) : "";
            PopulateV130FieldsFromStage(src);

            if (_draftKind == StageKind.Filter)
            {
                _filterType = src.EffectiveFilterType();
                _filterManuallyPicked = true;
                PopulateFilterFieldsFromStage(src);
            }
            else if (_draftKind == StageKind.Equalizer)
            {
                EqSlopeBox.Text = src.EqualizerSlopeDb.ToString(CultureInfo.InvariantCulture);
                UpdateEqualizerSlopeButtons();
            }
            else if (_draftKind == StageKind.Coupler)
            {
                _couplerCouplingDb = src.CouplerCouplingDb > 0 ? src.CouplerCouplingDb : 10.0;
                _couplerIsCoupledPort = src.CouplerIsCoupledPort;
                UpdateCouplerButtons();
            }
            else if (_draftKind == StageKind.Splitter)
            {
                _splitterType = src.EffectiveSplitterType();
                _splitterManuallyPicked = true;
                UpdateSplitterTypeButtons();
            }
            else if (_draftKind == StageKind.Switch)
            {
                _switchType = src.EffectiveSwitchType();
                _switchManuallyPicked = true;
                UpdateSwitchTypeButtons();
            }
            else if (_draftKind == StageKind.Attenuator)
            {
                _attenuatorType = src.EffectiveAttenuatorType();
                _attenManuallyPicked = true;
                AttenStepBox.Text = src.EffectiveAttenStepDb().ToString(CultureInfo.InvariantCulture);
                LoadVvaCurveFromStage(src);
                UpdateAttenuatorTypeButtons();
            }
            else if (_draftKind == StageKind.SwitchFilterBank)
            {
                _sfbDraft = (src.FilterBank ?? FilterBankSpec.DefaultBroadband4Band()).Clone();
                _sfbStateChannelOverride = null;
                _sfbIpRefGainDb = Math.Min(src.GainDb, 0.0);
                _sfbOrigOip3 = src.Oip3Dbm;
                _sfbOrigOip2 = src.Oip2Dbm;
                _sfbOrigOp1 = src.Op1dbDbm;
                SfbAutoFreqCheck.IsChecked = _sfbDraft.AutoSelectByFreq;
                SfbOobRejCheck.IsChecked = _sfbDraft.ApplyOutOfBandRejection;
                BuildSfbChannelRows();
                SyncSfbSummaryFields();
            }
            else if (_draftKind == StageKind.Mixer)
            {
                var mx = src.Mixer ?? new MixerSpec();
                _mixerSyncing = true;
                _mixerMode = mx.Mode;
                _mixerNfMode = mx.NfMode;
                _mixerSpurTableDraft = mx.SpurTable?.Clone() ?? MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
                MixerLoDriveBox.Text = mx.LoDriveDbm.ToString(CultureInfo.InvariantCulture);
                double fIn = GetStageFreqInMhz();
                double effLo = mx.AutoTrackLo
                    ? (RFPlanner.Core.Engines.SpurEngine.ComputeLoForTargetIf(fIn, mx.TargetIfMhz, mx.Mode) ?? mx.LoFreqMhz)
                    : mx.LoFreqMhz;
                double effOut = mx.AutoTrackLo ? mx.TargetIfMhz : (mx.Mode == MixerMode.UpConvert ? fIn + effLo : Math.Abs(effLo - fIn));
                MixerLoLbl.Text = Pick("本振 LO (MHz)", "LO Freq (MHz)");
                MixerLoBox.Text = effLo.ToString(CultureInfo.InvariantCulture);
                MixerAutoTrackCheck.IsEnabled = true;
                MixerAutoTrackCheck.ToolTip = Pick("开启后随输入频率变化自动跟踪本振 LO，保持中频 IF 恒定", "Auto-track LO with input frequency to hold IF constant");
                MixerAutoTrackCheck.IsChecked = mx.AutoTrackLo;
                MixerTargetIfBox.Text = effOut.ToString(CultureInfo.InvariantCulture);
                _mixerSyncing = false;
                UpdateMixerButtons();
                RefreshMixerDiagram();
            }
            if (_app.Project.ActiveState > 0 && _app.Project.ActiveState < _app.Project.States.Count)
            {
                StateDeltaGainBox.Text = "0.0";
                StateDeltaNfBox.Text = "0.0";
            }
        }
        finally
        {
            _ready = prevReady;
        }
        _s2pManuallyEdited = false;
        UpdatePreview();
        RefreshS2pStatusDisplay();
        RefreshValidationAndImpact();
    }

    // These inputs are read back on save even when untouched. Keep round-trip precision.
    private void PopulateFields()
    {
        DialogTitleText.Text = $"S{_stageIdx + 1} · {_stage.Name}";
        DialogKindText.Text = _draftKind == StageKind.Filter
            ? $"{StageKind.Filter.DisplayName()} · {_filterType.DisplayName()}"
            : _draftKind.DisplayName();

        NameBox.Text = _stage.Name;
        PartBox.Text = _stage.PartNumber;
        VendorBox.Text = _stage.Vendor;
        GroupBox.Text = _stage.Group;

        bool isNonNominalState = _app.Project.ActiveState > 0 && _app.Project.ActiveState < _app.Project.States.Count;
        if (isNonNominalState)
        {
            var curState = _app.Project.States[_app.Project.ActiveState];
            BypassCheck.Content = Pick($"旁路直通 ({curState.Name})", $"Bypass ({curState.Name})");
            BypassCheck.IsChecked = curState.StageBypassOverrides.TryGetValue(_stage.Id, out bool bp) ? bp : _stage.Bypassed;
        }
        else
        {
            BypassCheck.Content = Pick("旁路直通", "Bypass");
            BypassCheck.IsChecked = _app.Project.States.Count > 0
                ? _app.Project.States[0].StageBypassOverrides.GetValueOrDefault(_stage.Id, _stage.Bypassed)
                : _stage.Bypassed;
        }

        ApplyKindLayout();

        bool passive = _draftKind.IsPassive();
        bool isSfb = _draftKind == StageKind.SwitchFilterBank;

        GainBox.Text = (passive ? Math.Abs(_stage.GainDb) : _stage.GainDb).ToString(CultureInfo.InvariantCulture);
        NfBox.Text = (passive && _stage.GainDb <= 0)
            ? FormatPassiveEffectiveNf(-_stage.GainDb)
            : _stage.NfDb.ToString(CultureInfo.InvariantCulture);

        PopulateIpFields();

        VswrInBox.Text = _stage.VswrIn.ToString(CultureInfo.InvariantCulture);
        VswrOutBox.Text = _stage.VswrOut.ToString(CultureInfo.InvariantCulture);
        GainTolBox.Text = _stage.GainTolDb.ToString(CultureInfo.InvariantCulture);
        NfTolBox.Text = _stage.NfTolDb.ToString(CultureInfo.InvariantCulture);
        Oip3TolBox.Text = _stage.Oip3TolDb.ToString(CultureInfo.InvariantCulture);

        MaxPinBox.Text = _stage.MaxPinDbm?.ToString(CultureInfo.InvariantCulture) ?? "";
        DcVoltBox.Text = _stage.DcVoltageV > 0 ? _stage.DcVoltageV.ToString(CultureInfo.InvariantCulture) : "";
        DcCurrBox.Text = _stage.DcCurrentMa > 0 ? _stage.DcCurrentMa.ToString(CultureInfo.InvariantCulture) : "";
        UnitCostBox.Text = _stage.UnitCost > 0 ? _stage.UnitCost.ToString(CultureInfo.InvariantCulture) : "";

        PopulateFilterFieldsFromStage(_stage);
        EqSlopeBox.Text = _stage.EqualizerSlopeDb.ToString(CultureInfo.InvariantCulture);
        UpdateEqualizerSlopeButtons();
        _couplerCouplingDb = _stage.CouplerCouplingDb > 0 ? _stage.CouplerCouplingDb : 10.0;
        _couplerIsCoupledPort = _stage.CouplerIsCoupledPort;
        UpdateCouplerButtons();
        UpdateSplitterTypeButtons();
        UpdateSwitchTypeButtons();

        AttenStepBox.Text = _stage.EffectiveAttenStepDb().ToString(CultureInfo.InvariantCulture);
        LoadVvaCurveFromStage(_stage);
        UpdateAttenuatorTypeButtons();

        if (isSfb && _sfbDraft != null)
        {
            _sfbIpRefGainDb = Math.Min(_stage.GainDb, 0.0);
            _sfbOrigOip3 = _stage.Oip3Dbm;
            _sfbOrigOip2 = _stage.Oip2Dbm;
            _sfbOrigOp1 = _stage.Op1dbDbm;
            SfbAutoFreqCheck.IsChecked = _sfbDraft.AutoSelectByFreq;
            SfbOobRejCheck.IsChecked = _sfbDraft.ApplyOutOfBandRejection;
            BuildSfbChannelRows();
            SyncSfbSummaryFields();
        }

        if (_draftKind == StageKind.Mixer)
        {
            var mx = _stage.Mixer ?? new MixerSpec();
            _mixerSyncing = true;
            _mixerMode = mx.Mode;
            _mixerNfMode = mx.NfMode;
            _mixerSpurTableDraft = mx.SpurTable?.Clone() ?? MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            MixerLoDriveBox.Text = mx.LoDriveDbm.ToString(CultureInfo.InvariantCulture);
            double fIn = GetStageFreqInMhz();
            double effLo;
            if (isNonNominalState)
            {
                var curState = _app.Project.States[_app.Project.ActiveState];
                bool hasLoOv = curState.StageLoOverrides.TryGetValue(_stage.Id, out double stateLo) && stateLo > 0.0;
                MixerLoLbl.Text = hasLoOv ? Pick($"本振 LO ({curState.Name} 覆盖)", $"LO ({curState.Name} override)") : Pick($"本振 LO ({curState.Name})", $"LO ({curState.Name})");
                effLo = hasLoOv
                    ? stateLo
                    : (mx.AutoTrackLo ? (RFPlanner.Core.Engines.SpurEngine.ComputeLoForTargetIf(fIn, mx.TargetIfMhz, mx.Mode) ?? mx.LoFreqMhz) : mx.LoFreqMhz);
                MixerAutoTrackCheck.IsChecked = !hasLoOv && mx.AutoTrackLo;
                // Only allow re-enabling auto-track in a non-nominal state if nominal already uses AutoTrackLo (i.e. revert override)
                MixerAutoTrackCheck.IsEnabled = mx.AutoTrackLo;
                MixerAutoTrackCheck.ToolTip = mx.AutoTrackLo
                    ? Pick("勾选则跟随标称态自动跟踪中频（清除本状态 LO 覆盖）；修改 LO/IF 仅覆盖当前状态", "Check to follow nominal auto-track IF (clears state LO override); editing LO/IF overrides this state only")
                    : Pick("自动跟踪中频为标称态全局配置；当前非标称态修改 LO/IF 仅覆盖本状态", "Auto-track IF is a nominal setting; editing LO/IF here overrides this state only");
            }
            else
            {
                MixerLoLbl.Text = Pick("本振 LO (MHz)", "LO Freq (MHz)");
                effLo = mx.AutoTrackLo
                    ? (RFPlanner.Core.Engines.SpurEngine.ComputeLoForTargetIf(fIn, mx.TargetIfMhz, mx.Mode) ?? mx.LoFreqMhz)
                    : mx.LoFreqMhz;
                MixerAutoTrackCheck.IsChecked = mx.AutoTrackLo;
                MixerAutoTrackCheck.IsEnabled = true;
                MixerAutoTrackCheck.ToolTip = Pick("开启后随输入频率变化自动跟踪本振 LO，保持中频 IF 恒定", "Auto-track LO with input frequency to hold IF constant");
            }
            double effIf = MixerAutoTrackCheck.IsChecked == true
                ? mx.TargetIfMhz
                : (_mixerMode == MixerMode.UpConvert ? fIn + effLo : Math.Abs(effLo - fIn));
            MixerLoBox.Text = effLo.ToString(CultureInfo.InvariantCulture);
            MixerTargetIfBox.Text = effIf.ToString(CultureInfo.InvariantCulture);
            _mixerSyncing = false;
            UpdateMixerButtons();
            RefreshMixerDiagram();
        }

        if (isNonNominalState)
        {
            var curState = _app.Project.States[_app.Project.ActiveState];
            StateDeltaSection.Visibility = Visibility.Visible;
            StateDeltaTitle.Text = Pick($"工作状态「{curState.Name}」本级偏移（仅影响该状态）", $"State \"{curState.Name}\" Stage Offsets (this state only)");
            double dg = curState.StageGainDeltas.TryGetValue(_stage.Id, out double v1) ? v1 : 0.0;
            double dnf = curState.StageNfDeltas.TryGetValue(_stage.Id, out double v2) ? v2 : 0.0;
            StateDeltaGainBox.Text = dg.ToString(CultureInfo.InvariantCulture);
            StateDeltaNfBox.Text = dnf.ToString(CultureInfo.InvariantCulture);
            StateDeltaNfCol.Visibility = passive ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            StateDeltaSection.Visibility = Visibility.Collapsed;
        }
    }

    private void PopulateIpFields()
    {
        RefOutBtn.Style = (Style)FindResource(!_inRef ? "ActivePillButton" : "MiniPillButton");
        RefInBtn.Style = (Style)FindResource(_inRef ? "ActivePillButton" : "MiniPillButton");
        Ip3Lbl.Text = _inRef ? "IIP3 (dBm)" : "OIP3 (dBm)";
        Ip2Lbl.Text = _inRef ? "IIP2 (dBm)" : "OIP2 (dBm)";
        UpdateLimiterLabels();

        double g = TryParse(GainBox, out double parsedG)
            ? (_draftKind.IsPassive() ? NormalizePassiveGainInput(parsedG) : parsedG)
            : _stage.GainDb;
        string Fmt(double? outVal, bool isP1 = false) => outVal.HasValue
            ? (_inRef ? outVal.Value - g + (isP1 && _draftKind != StageKind.Limiter ? 1.0 : 0.0) : outVal.Value).ToString(CultureInfo.InvariantCulture)
            : "";

        Oip3Box.Text = Fmt(_stage.Oip3Dbm);
        Oip2Box.Text = Fmt(_stage.Oip2Dbm);
        Op1Box.Text = Fmt(_stage.Op1dbDbm, isP1: true);
    }

    private void UpdatePreview()
    {
        if (!_ready) return;
        PreviewSymbol.Kind = _draftKind;
        PreviewSymbol.FilterType = _filterType;
        PreviewSymbol.SplitterType = _splitterType;
        PreviewSymbol.SwitchType = _switchType;
        PreviewSymbol.AttenuatorType = _attenuatorType;
        PreviewSymbol.Bypassed = BypassCheck.IsChecked == true;
        DialogTitleText.Text = $"S{_stageIdx + 1} · {NameBox.Text}";

        if (_draftKind == StageKind.SwitchFilterBank && _sfbDraft != null)
        {
            double curFreq = GetStageFreqInMhz();
            var resolved = _sfbDraft.Resolve(curFreq, _sfbStateChannelOverride);
            int enabledCnt = _sfbDraft.Channels.Count(c => c.Enabled);
            PreviewSymbol.SfbBranchCount = enabledCnt;
            if (resolved.AllDisabled || resolved.Channel == null)
            {
                PreviewSymbol.SfbActiveBranch = -1;
                DialogKindText.Text = Pick($"开关滤波组 · 0/{_sfbDraft.Channels.Count} 启用（断路隔离）", $"Filter Bank · 0/{_sfbDraft.Channels.Count} enabled (Isolated)");
            }
            else
            {
                PreviewSymbol.SfbActiveBranch = _sfbDraft.GetVisualSlotIndex(resolved.Index, enabledCnt);
                DialogKindText.Text = Pick($"开关滤波组 · {enabledCnt}/{_sfbDraft.Channels.Count} 启用 · 当前 {resolved.Channel.Name} ({resolved.Channel.FreqRangeShort()})", $"Filter Bank · {enabledCnt}/{_sfbDraft.Channels.Count} enabled · Active {resolved.Channel.Name} ({resolved.Channel.FreqRangeShort()})");
            }
            return;
        }

        DialogKindText.Text = _draftKind switch
        {
            StageKind.Filter => $"{StageKind.Filter.DisplayName()} · {_filterType.DisplayName()}",
            StageKind.Splitter => $"{StageKind.Splitter.DisplayName()} · {_splitterType.DisplayName()}",
            StageKind.Switch => $"{StageKind.Switch.DisplayName()} · {_switchType.DisplayName()}",
            StageKind.Attenuator => $"{StageKind.Attenuator.DisplayName()} · {_attenuatorType.DisplayName()}",
            _ => _draftKind.DisplayName()
        };
    }

    private static bool TryParse(TextBox box, out double val) =>
        double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val) && double.IsFinite(val);

    private static bool TryParseFreqMhz(TextBox box, out double mhz, bool allowZero = false) =>
        FreqRangeParser.TryParseSingleFreqMhz(box.Text.Trim(), out mhz, defaultUnitIsGhz: false, allowZero: allowZero);

    private void NameOrPart_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        if (_draftKind == StageKind.Filter && !_filterManuallyPicked)
        {
            var inferred = FilterTypeExtensions.InferFromText(NameBox.Text, PartBox.Text);
            if (inferred.HasValue && inferred.Value != _filterType)
            {
                _filterType = inferred.Value;
                UpdateFilterTypeButtons();
            }
        }
        else if (_draftKind == StageKind.Attenuator && !_attenManuallyPicked)
        {
            var inferred = AttenuatorTypeExtensions.InferFromText(NameBox.Text, PartBox.Text);
            if (inferred.HasValue && inferred.Value != _attenuatorType)
            {
                _attenuatorType = inferred.Value;
                UpdateAttenuatorTypeButtons();
            }
        }
        UpdatePreview();
        RefreshValidationAndImpact();
    }

    private void GainBox_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _syncingSfb) return;
        if (_draftKind.IsPassive() && TryParse(GainBox, out double g))
        {
            double signedG = NormalizePassiveGainInput(g);
            if (_draftKind == StageKind.Coupler)
                signedG = new Stage { Kind = StageKind.Coupler, CouplerCouplingDb = _couplerCouplingDb, CouplerIsCoupledPort = _couplerIsCoupledPort }.ClampCouplerGainDb(signedG);
            NfBox.Text = FormatPassiveEffectiveNf(-signedG);
            if (_draftKind == StageKind.Filter)
                RefreshFilterLiveSummary();
            else if (_draftKind == StageKind.Attenuator && _attenuatorType == AttenuatorType.Vva)
                SyncVvaControlVoltageFromGainBox();
        }
        RefreshValidationAndImpact();
    }

    private void LiveValidateAndImpact_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        if (!_syncingSfb && _draftKind == StageKind.SwitchFilterBank && _sfbDraft != null
            && (ReferenceEquals(sender, VswrInBox) || ReferenceEquals(sender, VswrOutBox)))
        {
            var actCh = GetActiveSfbChannel();
            if (actCh != null)
            {
                if (ReferenceEquals(sender, VswrInBox) && TryParse(VswrInBox, out double vi))
                    actCh.VswrIn = Math.Clamp(vi, 1.0, 20.0);
                else if (ReferenceEquals(sender, VswrOutBox) && TryParse(VswrOutBox, out double vo))
                    actCh.VswrOut = Math.Clamp(vo, 1.0, 20.0);
            }
        }
        RefreshValidationAndImpact();
    }

    private void Preview_Changed(object sender, RoutedEventArgs e)
    {
        UpdatePreview();
        RefreshValidationAndImpact();
    }

    private void SwitchRef(bool toInRef)
    {
        if (_inRef == toInRef) return;
        double curG = _draftKind == StageKind.SwitchFilterBank
            ? ComputeNominalSfbGainDb()
            : (TryParse(GainBox, out double parsedG)
                ? (_draftKind.IsPassive() ? NormalizePassiveGainInput(parsedG) : parsedG)
                : _stage.GainDb);
        double p1Offset = _draftKind != StageKind.Limiter ? (toInRef ? 1.0 : -1.0) : 0.0;
        void ShiftBox(TextBox box, double? origOutVal, double extraOffset = 0.0)
        {
            if (!double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                return;
            // In SFB Output-Ref mode, unedited OIP boxes remain referenced to _sfbIpRefGainDb until Save;
            // use _sfbIpRefGainDb when switching to Input-Ref so IIP3/IIP2/IP1dB stay invariant across channel/IL edits.
            double refG = (toInRef && _draftKind == StageKind.SwitchFilterBank
                && origOutVal.HasValue && Math.Abs(v - origOutVal.Value) < 1e-6)
                ? _sfbIpRefGainDb
                : curG;
            double delta = (toInRef ? -refG : curG) + extraOffset;
            box.Text = (v + delta).ToString(CultureInfo.InvariantCulture);
        }
        ShiftBox(Oip3Box, _sfbOrigOip3);
        ShiftBox(Oip2Box, _sfbOrigOip2);
        ShiftBox(Op1Box, _sfbOrigOp1, p1Offset);
        if (!toInRef && _draftKind == StageKind.SwitchFilterBank)
        {
            _sfbIpRefGainDb = curG;
            _sfbOrigOip3 = TryParse(Oip3Box, out double o3) ? o3 : null;
            _sfbOrigOip2 = TryParse(Oip2Box, out double o2) ? o2 : null;
            _sfbOrigOp1 = TryParse(Op1Box, out double op1) ? op1 : null;
        }
        _inRef = toInRef;
        RefOutBtn.Style = (Style)FindResource(!_inRef ? "ActivePillButton" : "MiniPillButton");
        RefInBtn.Style = (Style)FindResource(_inRef ? "ActivePillButton" : "MiniPillButton");
        Ip3Lbl.Text = _inRef ? "IIP3 (dBm)" : "OIP3 (dBm)";
        Ip2Lbl.Text = _inRef ? "IIP2 (dBm)" : "OIP2 (dBm)";
        UpdateLimiterLabels();
        RefreshValidationAndImpact();
    }

    private void PrevStage_Click(object sender, RoutedEventArgs e) => NavigateStageBy(-1);
    private void NextStage_Click(object sender, RoutedEventArgs e) => NavigateStageBy(1);

    internal bool NavigateStageBy(int delta)
    {
        int target = _stageIdx + delta;
        if (target < 0 || target >= _app.Project.Stages.Count) return false;
        UiHelpers.CommitFocusedUiEdits(this);
        if (!TryApplyEdits(out bool changed)) return false;
        NextNavigateStageIndex = target;
        if (System.Windows.Interop.ComponentDispatcher.IsThreadModal)
            DialogResult = changed;
        else
            Close();
        return true;
    }

    private void RefOut_Click(object s, RoutedEventArgs e) => SwitchRef(false);
    private void RefIn_Click(object s, RoutedEventArgs e) => SwitchRef(true);
}
