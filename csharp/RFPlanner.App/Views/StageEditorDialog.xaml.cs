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
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                e.Handled = true;
                Save_Click(this, new RoutedEventArgs());
            }
        };
        MixerSpurPresetCombo.ItemsSource = MixerSpurPresets.Select(p => p.DisplayName()).ToList();
        MicaBackdropHelper.ApplyModernDialogChrome(this);

        _draftS2pPath = _stage.S2pPath;
        var baseEval = _app.GetCachedEval();
        _baselineSummary = baseEval.Summary;
        _baselineMinP1 = baseEval.Stages.Where(s => !s.Bypassed && s.BackoffToP1db.HasValue).Select(s => s.BackoffToP1db).Min();
        PopulateFields();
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

    private void RefreshS2pStatusDisplay()
    {
        if (_draftKind == StageKind.SwitchFilterBank)
        {
            _draftS2p = null;
            _draftS2pError = null;
            return;
        }
        string? curPath = _s2pManuallyEdited ? _draftS2pPath : (_pickedFromLibrary ? _pickedS2pStoredPath : _stage.S2pPath);
        _draftS2p = null;
        _draftS2pError = null;
        bool edited = _s2pManuallyEdited || _pickedFromLibrary;
        if (!edited)
            _draftS2p = _app.S2pMap.GetValueOrDefault(_stage.Id);
        else if (!string.IsNullOrWhiteSpace(curPath))
        {
            try
            {
                string? dir = Path.GetDirectoryName(_app.CurrentFilePath);
                string? resolved = _s2pManuallyEdited ? curPath : AppController.ResolveStageS2pPath(curPath, dir);
                if (resolved == null) throw new FileNotFoundException(Pick("找不到所选文件", "Selected file not found"));
                _draftS2p = ProjectStorage.LoadTouchstoneFile(resolved);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
            {
                _draftS2pError = Pick($"S2P 加载失败，重新选择或清除后再保存。{ex.Message}", $"S2P load failed; reselect or clear before saving. {ex.Message}");
            }
        }
        bool has = !string.IsNullOrWhiteSpace(curPath) || _draftS2p != null;
        StageS2pStatusText.Text = _draftS2p != null ? Pick($"S2P 已绑定 · {_draftS2p.Name}", $"S2P Bound · {_draftS2p.Name}")
            : has ? Pick($"S2P 未载入 · {Path.GetFileName(curPath)}", $"S2P Missing · {Path.GetFileName(curPath)}") : Pick("未绑定", "Not bound");
        StageS2pStatusText.SetResourceReference(TextBlock.ForegroundProperty,
            _draftS2p != null ? "SuccessTextBrush" : has ? "WarningTextBrush" : "TextSecondaryBrush");
        ClearStageS2pBtn.Visibility = has ? Visibility.Visible : Visibility.Collapsed;

        // S2P Frequency Coverage Check against this stage's active operating frequency (M5 Pin 4)
        if (!has)
        {
            StageS2pCoverageText.Visibility = Visibility.Collapsed;
            return;
        }
        var ts = _draftS2p;
        if (ts != null && ts.Points.Count > 0)
        {
            double fMin = ts.Points[0].FreqMhz;
            double fMax = ts.Points[^1].FreqMhz;
            double fOp = GetStageFreqInMhz();
            bool covered = fOp >= fMin - 1e-3 && fOp <= fMax + 1e-3;
            StageS2pCoverageText.Text = covered
                ? Pick($"✓ 覆盖当前工作频点 {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fOp)}（实测 {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fMin)} ~ {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fMax)}，{ts.Points.Count} 点）", $"✓ Covers operating point {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fOp)} ({RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fMin)} ~ {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fMax)}, {ts.Points.Count} pts)")
                : Pick($"⚠ 当前工作频点 {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fOp)} 超出实测频段（仅 {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fMin)} ~ {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fMax)}，将边界外推）", $"⚠ Operating point {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fOp)} is outside S2P span ({RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fMin)} ~ {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fMax)}; edge-clamped)");
            StageS2pCoverageText.SetResourceReference(TextBlock.ForegroundProperty, covered ? "SuccessTextBrush" : "WarningTextBrush");
            StageS2pCoverageText.Visibility = Visibility.Visible;
        }
        else
        {
            StageS2pCoverageText.Text = _draftS2pError ?? Pick("当前使用标称参数，请重新选择有效的 S2P 文件。", "Using nominal parameters; reselect a valid S2P file.");
            StageS2pCoverageText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            StageS2pCoverageText.Visibility = Visibility.Visible;
        }
    }

    private void BindStageS2p_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Pick($"为 S{_stageIdx + 1} 绑定 Touchstone S2P 文件", $"Bind Touchstone S2P File for S{_stageIdx + 1}"),
            Filter = Pick("Touchstone S2P (*.s2p)|*.s2p|所有文件 (*.*)|*.*", "Touchstone S2P (*.s2p)|*.s2p|All Files (*.*)|*.*")
        };
        if (dlg.ShowDialog(this) == true) SetDraftS2pPath(dlg.FileName);
    }

    private void ClearStageS2p_Click(object sender, RoutedEventArgs e) => SetDraftS2pPath(null);

    internal void SetDraftS2pPath(string? path)
    {
        _s2pManuallyEdited = true;
        _draftS2pPath = path;
        RefreshS2pStatusDisplay();
        RefreshValidationAndImpact();
    }

    private bool RefreshValidationAndImpact()
    {
        if (!_ready) return true;
        var errors = new List<string>();
        var notices = new List<string>();

        void CheckReq(TextBox box, string label, double? minClamp = null, double? maxClamp = null)
        {
            if (box.IsReadOnly) { box.Tag = null; return; }
            if (!TryParse(box, out double v))
            {
                box.Tag = "Invalid";
                errors.Add(Pick($"{label}须为数字", $"{label} must be numeric"));
                return;
            }
            if ((minClamp.HasValue && v < minClamp.Value) || (maxClamp.HasValue && v > maxClamp.Value))
            {
                box.Tag = "Clamped";
                notices.Add(Pick($"{label}超界将自动限幅", $"{label} out of range (auto-clamped)"));
            }
            else box.Tag = null;
        }

        void CheckOpt(TextBox box, string label, double? minClamp = null)
        {
            string raw = (box.Text ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) { box.Tag = null; return; }
            if (!TryParse(box, out double v))
            {
                box.Tag = "Invalid";
                errors.Add(Pick($"{label}须为数字", $"{label} must be numeric"));
                return;
            }
            if (minClamp.HasValue && v < minClamp.Value)
            {
                box.Tag = "Clamped";
                notices.Add(Pick($"{label}将限幅≥{minClamp.Value:0.##}", $"{label} will clamp to ≥{minClamp.Value:0.##}"));
            }
            else box.Tag = null;
        }

        if (_draftKind != StageKind.SwitchFilterBank)
        {
            CheckReq(GainBox, _draftKind.IsPassive() ? Pick("插损 IL", "IL") : Pick("增益 G", "Gain"));
            if (_draftKind.IsPassive() && TryParse(GainBox, out double rawIl))
            {
                double signedG = NormalizePassiveGainInput(rawIl);
                if (_draftKind == StageKind.Coupler)
                {
                    double maxG = new Stage { Kind = StageKind.Coupler, CouplerCouplingDb = _couplerCouplingDb, CouplerIsCoupledPort = _couplerIsCoupledPort }.CouplerMaxGainDb();
                    if (signedG > maxG + 1e-9)
                    {
                        signedG = maxG;
                        GainBox.Tag = "Clamped";
                        notices.Add(Pick($"耦合器最小物理插损为 {-maxG:0.##} dB，保存将自动限幅", $"Coupler min physical loss is {-maxG:0.##} dB (clamped on save)"));
                    }
                }
                double absIl = Math.Max(-signedG, 0.0);
                GainLbl.Text = Pick("插损 IL (dB)", "IL (dB)");
                string effGainTip = Pick($"等效增益 G = −{absIl:0.##} dB", $"Effective Gain G = −{absIl:0.##} dB");
                GainLbl.ToolTip = effGainTip;
                GainBox.ToolTip = effGainTip;
            }
        }
        else
        {
            GainBox.Tag = null;
        }
        if (!_draftKind.IsPassive()) CheckReq(NfBox, "NF", 0.0);
        else NfBox.Tag = null;
        CheckOpt(Oip3Box, Ip3Lbl.Text);
        CheckOpt(Oip2Box, Ip2Lbl.Text);
        CheckOpt(Op1Box, P1Lbl.Text);
        CheckReq(VswrInBox, "VSWR In", 1.0, 20.0);
        CheckReq(VswrOutBox, "VSWR Out", 1.0, 20.0);
        CheckReq(GainTolBox, Pick("±G 容差", "±G Tol"), 0.0);
        CheckReq(NfTolBox, Pick("±NF 容差", "±NF Tol"), 0.0);
        CheckReq(Oip3TolBox, Pick("±OIP3 容差", "±OIP3 Tol"), 0.0);
        CheckOpt(MaxPinBox, Pick("耐受 Pin", "Max Pin"));
        if (StageKindUsesDcPower())
        {
            CheckOpt(DcVoltBox, Pick("供电 Vdc", "Supply Vdc"), 0.0);
            CheckOpt(DcCurrBox, Pick("电流 Idc", "Current Idc"), 0.0);
        }
        else
        {
            DcVoltBox.Tag = null;
            DcCurrBox.Tag = null;
        }
        CheckOpt(UnitCostBox, Pick("BOM 单价", "BOM Unit Cost"), 0.0);
        if (_app.Project.ActiveState > 0)
        {
            CheckReq(StateDeltaGainBox, Pick("状态增益偏移", "State ΔGain"));
            if (!_draftKind.IsPassive()) CheckReq(StateDeltaNfBox, Pick("状态噪声偏移", "State ΔNF"));
            else StateDeltaNfBox.Tag = null;
        }
        else
        {
            StateDeltaGainBox.Tag = null;
            StateDeltaNfBox.Tag = null;
        }

        bool idErr = string.IsNullOrWhiteSpace(NameBox.Text);
        NameBox.Tag = idErr ? "Invalid" : null;
        ValidateStageSpecificInputs(errors, notices);
        if (_draftS2pError != null) errors.Add(_draftS2pError);
        if (idErr) errors.Add(Pick("器件名称不能为空", "Stage name is required"));

        bool ok = errors.Count == 0;
        SaveBtn.IsEnabled = ok;
        if (!ok)
        {
            ValidationBanner.SetResourceReference(Border.BackgroundProperty, "DangerSoftBrush");
            ValidationBanner.SetResourceReference(Border.BorderBrushProperty, "DangerBorderBrush");
            ValidationBannerText.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
            ValidationBannerText.Text = Pick("输入校验未通过：", "Validation failed: ") + string.Join(Pick("；", "; "), errors);
            ValidationBanner.Visibility = Visibility.Visible;
        }
        else if (notices.Count > 0)
        {
            ValidationBanner.SetResourceReference(Border.BackgroundProperty, "WarningSoftBrush");
            ValidationBanner.SetResourceReference(Border.BorderBrushProperty, "WarningBorderBrush");
            ValidationBannerText.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
            ValidationBannerText.Text = Pick("数值范围提示：", "Range notice: ") + string.Join(Pick("；", "; "), notices);
            ValidationBanner.Visibility = Visibility.Visible;
        }
        else
        {
            ValidationBanner.Visibility = Visibility.Collapsed;
        }

        // Right Side Panel (or Top Compact Bar for SwitchFilterBank): Structured Before -> After + Δ Cascade Impact
        ImpactSidePanel.Children.Clear();
        ImpactCompactPanel.Children.Clear();
        void AddImpactPlaceholder(string message)
        {
            var sideTb = new TextBlock { Text = message, FontSize = 11, TextWrapping = TextWrapping.Wrap };
            sideTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            ImpactSidePanel.Children.Add(sideTb);
            var compactTb = new TextBlock { Text = message, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            compactTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            ImpactCompactPanel.Children.Add(compactTb);
        }
        if (!ok)
        {
            AddImpactPlaceholder(Pick("修正红色校验项后将实时刷新整机影响", "Fix highlighted inputs to preview live cascade impact"));
        }
        else if (_baselineSummary != null)
        {
            try
            {
                var projClone = _app.Project.Clone();
                var draft = BuildDraftStage();
                projClone.Stages[_stageIdx] = draft;
                ApplyStateEdits(projClone.States, draft);
                var map = _app.S2pMap;
                if (_s2pManuallyEdited || _pickedFromLibrary)
                {
                    map = new Dictionary<string, Touchstone2Port>(map);
                    if (_draftS2p != null) map[draft.Id] = _draftS2p;
                    else map.Remove(draft.Id);
                }
                var nextEval = CascadeEngine.EvaluateChain(projClone, map);
                var nextSum = nextEval.Summary;
                double? nextMinP1 = nextEval.Stages.Where(s => !s.Bypassed && s.BackoffToP1db.HasValue).Select(s => s.BackoffToP1db).Min();
                bool compactMode = _draftKind == StageKind.SwitchFilterBank;

                void AddImpactRow(string label, double? beforeVal, double? afterVal, string unit, bool lowerIsBetter = false, bool isLast = false)
                {
                    bool changed = beforeVal.HasValue && afterVal.HasValue && Math.Abs(afterVal.Value - beforeVal.Value) > 0.005;
                    string bStr = beforeVal.HasValue ? $"{beforeVal.Value:0.00}" : "—";
                    string aStr = afterVal.HasValue ? $"{afterVal.Value:0.00}" : "—";
                    if (compactMode)
                    {
                        var chip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 14, 1) };
                        var l = new TextBlock { Text = $"{label.Split(' ')[0]} ", FontSize = 12.0 };
                        l.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                        var v = new TextBlock
                        {
                            Text = changed ? $"{bStr}→{aStr}{unit}" : $"{aStr}{unit}",
                            FontSize = 12.0,
                            FontWeight = changed ? FontWeights.Bold : FontWeights.Bold
                        };
                        System.Windows.Documents.Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
                        v.SetResourceReference(TextBlock.ForegroundProperty, changed ? "AccentTextBrush" : "TextPrimaryBrush");
                        chip.Children.Add(l);
                        chip.Children.Add(v);
                        ImpactCompactPanel.Children.Add(chip);
                        return;
                    }
                    var row = new Border
                    {
                        BorderThickness = isLast ? new Thickness(0) : new Thickness(0, 0, 0, 1),
                        Padding = new Thickness(0, 5, 0, 5)
                    };
                    if (!isLast) row.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
                    var sp = new StackPanel();
                    var top = new DockPanel();
                    if (changed)
                    {
                        double d = afterVal!.Value - beforeVal!.Value;
                        bool improved = lowerIsBetter ? d < 0 : d > 0;
                        var dtb = new TextBlock
                        {
                            Text = $"{d:+0.00;-0.00;0.00}", FontSize = 12.0, FontWeight = FontWeights.Bold,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        dtb.SetResourceReference(TextBlock.ForegroundProperty, improved ? "SuccessTextBrush" : "WarningTextBrush");
                        DockPanel.SetDock(dtb, Dock.Right);
                        top.Children.Add(dtb);
                    }
                    var ltb = new TextBlock { Text = label, FontSize = 12.0 };
                    ltb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                    top.Children.Add(ltb);
                    sp.Children.Add(top);

                    var vtb = new TextBlock
                    {
                        Text = changed ? $"{bStr} → {aStr} {unit}" : $"{aStr} {unit}",
                        FontSize = 12, FontWeight = changed ? FontWeights.Bold : FontWeights.Bold,
                        Margin = new Thickness(0, 1, 0, 0)
                    };
                    System.Windows.Documents.Typography.SetNumeralAlignment(vtb, FontNumeralAlignment.Tabular);
                    vtb.SetResourceReference(TextBlock.ForegroundProperty, changed ? "AccentTextBrush" : "TextPrimaryBrush");
                    sp.Children.Add(vtb);
                    row.Child = sp;
                    ImpactSidePanel.Children.Add(row);
                }

                bool isTx = nextSum.Direction == ChainDirection.Transmit;
                AddImpactRow(Pick("∑Gain 级联增益", "∑Gain Cascade"), _baselineSummary.TotalGainDb, nextSum.TotalGainDb, "dB");
                AddImpactRow(Pick("∑NF 噪声系数", "∑NF Noise Fig"), _baselineSummary.TotalNfDb, nextSum.TotalNfDb, "dB", lowerIsBetter: true);
                AddImpactRow(isTx ? Pick("∑OIP3 截点", "∑OIP3 Intercept") : Pick("∑IIP3 截点", "∑IIP3 Intercept"),
                    isTx ? _baselineSummary.TotalOip3Dbm : _baselineSummary.TotalIip3Dbm,
                    isTx ? nextSum.TotalOip3Dbm : nextSum.TotalIip3Dbm, "dBm");
                AddImpactRow(Pick("∑OP1dB 压缩点", "∑OP1dB Comp"), _baselineSummary.TotalOp1dbDbm, nextSum.TotalOp1dbDbm, "dBm");
                AddImpactRow(Pick("最小P1 裕量", "MinP1 Margin"), _baselineMinP1, nextMinP1, "dB");
                AddImpactRow(Pick("整机直流功耗", "DC Power"), _baselineSummary.TotalDcPowerW, nextSum.TotalDcPowerW, "W", lowerIsBetter: true, isLast: true);
            }
            catch
            {
                AddImpactPlaceholder(Pick("实时链路影响预览待就绪", "Live cascade preview pending"));
            }
        }
        return ok;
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

    private void RefOut_Click(object s, RoutedEventArgs e) => SwitchRef(false);
    private void RefIn_Click(object s, RoutedEventArgs e) => SwitchRef(true);
}
