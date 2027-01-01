using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Views;

public partial class SystemSettingsDialog : Window
{
    private readonly AppController _app;
    private Iip3Method _iip3Method;
    private bool _ready;
    private bool _ip3TargetIsTx;
    private string _savedIip3Text = "";
    private string _savedOip3Text = "";
    public const int RequirementsTab = 3;
    private (ulong PRev, ulong SRev, Iip3Method Method, ChainDirection Dir, double BwMhz, bool Clamp, bool Comp, ChainProject Proj, EvaluationResult Eval, double? MaxVswr)? _draftEvalCache;
    private (ulong PRev, ulong SRev, int MaxOrd, Iip3Method Method, bool Clamp, bool Comp, double? TargetSpur, bool HasActiveMixer, double? WorstSpur)? _spurPreviewCache;
    internal int SpurPreviewComputeCount { get; private set; }

    public SystemSettingsDialog(AppController app, int initialTab = 0)
    {
        _app = app;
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

        var cfg = _app.Project.EffectiveConfig(_app.Project.ActiveState);

        ProjectNameBox.Text = _app.Project.Config.Name;
        var baseline = _app.Project.Config;
        DirectionBox.SelectedIndex = baseline.Direction == ChainDirection.Transmit ? 1 : 0;
        BandwidthMhzBox.Text = baseline.BandwidthMhz.ToString(CultureInfo.InvariantCulture);
        WorkFrequencyStartMhzBox.Text = baseline.WorkFrequencyStartMhz?.ToString(CultureInfo.InvariantCulture) ?? "";
        WorkFrequencyStopMhzBox.Text = baseline.WorkFrequencyStopMhz?.ToString(CultureInfo.InvariantCulture) ?? "";
        MinInputPowerDbmBox.Text = baseline.MinInputPowerDbm?.ToString(CultureInfo.InvariantCulture) ?? "";
        TypicalInputPowerDbmBox.Text = baseline.TypicalInputPowerDbm?.ToString(CultureInfo.InvariantCulture) ?? "";
        MaxInputPowerDbmBox.Text = baseline.MaxInputPowerDbm?.ToString(CultureInfo.InvariantCulture) ?? "";
        MinTemperatureCBox.Text = baseline.MinTemperatureC?.ToString(CultureInfo.InvariantCulture) ?? "";
        MaxTemperatureCBox.Text = baseline.MaxTemperatureC?.ToString(CultureInfo.InvariantCulture) ?? "";
        double impedance = baseline.PlotImpedanceOhm();
        if (impedance is not (50 or 75))
            ReferenceImpedanceOhmBox.Items.Add(new ComboBoxItem { Content = Loc.Format("Settings.Req.Z0Custom", impedance), Tag = impedance });
        ReferenceImpedanceOhmBox.SelectedIndex = impedance switch { 50 => 0, 75 => 1, _ => 2 };
        SnrBox.Text = cfg.RequiredSnrDb.ToString("0.####", CultureInfo.InvariantCulture);
        LimiterClampCheck.IsChecked = _app.Project.Config.EnableLimiterClamping;
        CompPropCheck.IsChecked = _app.Project.Config.EnableCompressionPropagation;

        TargetGainBox.Text = _app.Project.Config.TargetMinGainDb?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        TargetNfBox.Text = _app.Project.Config.TargetMaxNfDb?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        TargetOp1dbBox.Text = _app.Project.Config.TargetMinOp1dbDbm?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        TargetPoutBox.Text = _app.Project.Config.TargetMinPoutDbm?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        _savedIip3Text = _app.Project.Config.TargetMinIip3Dbm?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        _savedOip3Text = _app.Project.Config.TargetMinOip3Dbm?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        _ip3TargetIsTx = baseline.Direction == ChainDirection.Transmit;
        TargetIip3Box.Text = _ip3TargetIsTx ? _savedOip3Text : _savedIip3Text;
        ApplyDirectionSpecChrome();
        TargetVswrBox.Text = _app.Project.Config.TargetMaxVswr?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        TargetSpurBox.Text = _app.Project.Config.TargetMaxSpurDbc?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        MirrorInterfererBox.Text = _app.Project.Config.MirrorInterfererDbm?.ToString(CultureInfo.InvariantCulture) ?? "";
        MirrorWantedBox.Text = _app.Project.Config.MirrorWantedSignalDbm?.ToString(CultureInfo.InvariantCulture) ?? "";
        MirrorAllowedBox.Text = _app.Project.Config.MirrorAllowedDbc?.ToString(CultureInfo.InvariantCulture) ?? "";
        MirrorIntrinsicBox.Text = _app.Project.Config.MirrorIntrinsicRejectionDb?.ToString(CultureInfo.InvariantCulture) ?? "";
        TargetSfdrBox.Text = _app.Project.Config.TargetMinSfdrDb?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        TargetDcBox.Text = _app.Project.Config.TargetMaxDcPowerW?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        InitV130SpecFields();

        DocNumberBox.Text = _app.Project.Config.DocNumber;
        DocRevBox.Text = _app.Project.Config.DocRevision;
        AuthorBox.Text = _app.Project.Config.Author;
        DesignNotesBox.Text = _app.Project.Config.DesignNotes;

        _iip3Method = _app.Project.Config.Iip3Method;
        UpdateIip3Buttons();
        SelectTab(initialTab);

        _ready = true;
        ValidateAllInputs();
    }

    private void SelectTab(int idx)
    {
        var act = (Style)FindResource("SegmentedBtnActive");
        var norm = (Style)FindResource("SegmentedBtn");
        TabSpecBtn.Style = idx == 0 ? act : norm;
        TabModelBtn.Style = idx == 1 ? act : norm;
        TabDocBtn.Style = idx == 2 ? act : norm;
        TabRequirementsBtn.Style = idx == RequirementsTab ? act : norm;
        RequirementsPanel.Visibility = idx == RequirementsTab ? Visibility.Visible : Visibility.Collapsed;
        SettingsScroll.ScrollToTop();
        SpecTabPanel.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        ModelTabPanel.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        DocTabPanel.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TabSpec_Click(object s, RoutedEventArgs e) => SelectTab(0);
    private void TabModel_Click(object s, RoutedEventArgs e) => SelectTab(1);
    private void TabDoc_Click(object s, RoutedEventArgs e) => SelectTab(2);
    private void TabRequirements_Click(object s, RoutedEventArgs e) => SelectTab(RequirementsTab);

    private void DefinitionChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        if (sender == DirectionBox)
        {
            bool nextTx = DirectionBox.SelectedIndex == 1;
            if (nextTx != _ip3TargetIsTx)
            {
                if (_ip3TargetIsTx) _savedOip3Text = TargetIip3Box.Text ?? "";
                else _savedIip3Text = TargetIip3Box.Text ?? "";
                _ip3TargetIsTx = nextTx;
                _ready = false;
                TargetIip3Box.Text = _ip3TargetIsTx ? _savedOip3Text : _savedIip3Text;
                ApplyDirectionSpecChrome();
                _ready = true;
            }
        }
        if (sender == BandwidthMhzBox || sender == DirectionBox)
        {
            _draftEvalCache = null;
            _spurPreviewCache = null;
        }
        ValidateAllInputs();
    }

    private static double? Frequency(TextBox box) =>
        FreqRangeParser.TryParseSingleFreqMhz(box.Text.Trim(), out double value)
            && double.IsFinite(value) && value >= 1e-5 ? value : null;

    private void ReadDefinition(SystemConfig cfg)
    {
        cfg.Direction = DirectionBox.SelectedIndex == 1 ? ChainDirection.Transmit : ChainDirection.Receive;
        cfg.BandwidthMhz = Frequency(BandwidthMhzBox) ?? cfg.BandwidthMhz;
        cfg.WorkFrequencyStartMhz = Frequency(WorkFrequencyStartMhzBox);
        cfg.WorkFrequencyStopMhz = Frequency(WorkFrequencyStopMhzBox);
        cfg.MinInputPowerDbm = ParseOpt(MinInputPowerDbmBox);
        cfg.TypicalInputPowerDbm = ParseOpt(TypicalInputPowerDbmBox);
        cfg.MaxInputPowerDbm = ParseOpt(MaxInputPowerDbmBox);
        cfg.MinTemperatureC = ParseOpt(MinTemperatureCBox);
        cfg.MaxTemperatureC = ParseOpt(MaxTemperatureCBox);
        cfg.ReferenceImpedanceOhm = ReferenceImpedanceOhmBox.SelectedIndex switch
        {
            0 => 50,
            1 => 75,
            _ => (double?)((ComboBoxItem?)ReferenceImpedanceOhmBox.SelectedItem)?.Tag
        };
    }

    private void ShowDefinition(SystemConfig cfg, ChainSummary sum)
    {
        var hints = new List<string>();
        if (!cfg.WorkFrequencyStartMhz.HasValue) hints.Add(Loc.Get("Settings.Req.HintBand"));
        if (!cfg.MinInputPowerDbm.HasValue) hints.Add(Loc.Get("Settings.Req.HintPower"));
        if (!cfg.MinTemperatureC.HasValue) hints.Add(Loc.Get("Settings.Req.HintTemp"));
        var warning = cfg.OperatingPointWarning(sum.EffectiveFreqMhz, sum.EffectivePinDbm, sum.EffectiveTempK, sum.FinalFreqMhz);
        if (warning.Length > 0) hints.Add(warning);
        if (sum.ArchitectureWarningCount > 0) hints.Add(Loc.Format("Settings.Req.HintArch", sum.ArchitectureWarningCount));
        DefinitionSummary.Text = Loc.Format("Settings.Req.Summary", cfg.Direction.Label(), cfg.WorkBandLabel(), CascadeEngine.FormatFreq(cfg.BandwidthMhz));
        var active = _app.Project.States.ElementAtOrDefault(_app.Project.ActiveState);
        var source = active?.BandwidthMhz.HasValue == true ? Loc.Get("Settings.Req.SourceOverride") : Loc.Get("Settings.Req.SourceNominal");
        CondSummaryText.Text = $"{sum.ActiveStateName} · {CascadeEngine.FormatFreq(sum.EffectiveFreqMhz)} · BW {CascadeEngine.FormatFreq(sum.EffectiveBandwidthMhz)}";
        CondSummaryText.ToolTip = CondSummaryText.Text;
        PointSummary.Text = Loc.Format("Settings.Req.PointSummary",
            sum.ActiveStateName,
            CascadeEngine.FormatFreq(sum.EffectiveFreqMhz),
            sum.EffectivePinDbm.ToString("0.##", CultureInfo.InvariantCulture),
            (sum.EffectiveTempK - 273.15).ToString("0.##", CultureInfo.InvariantCulture),
            CascadeEngine.FormatFreq(sum.EffectiveBandwidthMhz),
            source);
        DefinitionHint.Text = string.Join(" · ", hints);
        DefinitionHint.Visibility = hints.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static bool TryParseDouble(string text, out double val) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val) && double.IsFinite(val);

    private bool ValidateAllInputs()
    {
        if (!_ready) return true;
        var errors = new List<string>();

        void CheckOptional(TextBox box, string name, double? minVal = null, double? maxVal = null)
        {
            string raw = (box.Text ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) { box.Tag = null; return; }
            if (!TryParseDouble(raw, out double v))
            {
                box.Tag = "Invalid";
                errors.Add(Loc.Format("Settings.Err.NeedNumber", name));
            }
            else if (minVal.HasValue && v < minVal.Value)
            {
                box.Tag = "Invalid";
                errors.Add(Loc.Format("Settings.Err.MinVal", name, minVal.Value.ToString("0.##", CultureInfo.InvariantCulture)));
            }
            else if (maxVal.HasValue && v > maxVal.Value)
            {
                box.Tag = "Invalid";
                errors.Add(Loc.Format("Settings.Err.MaxVal", name, maxVal.Value.ToString("0.##", CultureInfo.InvariantCulture)));
            }
            else box.Tag = null;
        }

        var definition = _app.Project.Config.Clone();
        ReadDefinition(definition);
        void CheckFrequency(TextBox box, string name, bool required = false)
        {
            bool invalid = (required || !string.IsNullOrWhiteSpace(box.Text)) && Frequency(box) == null;
            box.Tag = invalid ? "Invalid" : null;
            if (invalid) errors.Add(Loc.Format("Settings.Err.InvalidFreq", name));
        }
        CheckFrequency(BandwidthMhzBox, Loc.Get("Settings.Req.Bw"), true);
        CheckFrequency(WorkFrequencyStartMhzBox, Loc.Get("Settings.Req.FreqStart"));
        CheckFrequency(WorkFrequencyStopMhzBox, Loc.Get("Settings.Req.FreqStop"));
        CheckOptional(MinInputPowerDbmBox, Loc.Get("Settings.Req.PinMin"));
        CheckOptional(TypicalInputPowerDbmBox, Loc.Get("Settings.Req.PinTyp"));
        if (definition.TypicalInputPowerDbm < definition.MinInputPowerDbm ||
            definition.TypicalInputPowerDbm > definition.MaxInputPowerDbm)
        {
            TypicalInputPowerDbmBox.Tag = "Invalid";
            errors.Add(Loc.Get("Settings.Err.TypPinBounds"));
        }
        CheckOptional(MaxInputPowerDbmBox, Loc.Get("Settings.Req.PinMax"));
        CheckOptional(MinTemperatureCBox, Loc.Get("Settings.Req.TempMin"), -272.15);
        CheckOptional(MaxTemperatureCBox, Loc.Get("Settings.Req.TempMax"), -272.15);
        if (definition.ReferenceImpedanceOhm == null) errors.Add(Loc.Get("Settings.Err.NeedZ0"));
        if (definition.WorkFrequencyStartMhz.HasValue != definition.WorkFrequencyStopMhz.HasValue ||
            definition.WorkFrequencyStartMhz >= definition.WorkFrequencyStopMhz)
        {
            WorkFrequencyStartMhzBox.Tag = "Invalid";
            WorkFrequencyStopMhzBox.Tag = "Invalid";
            errors.Add(Loc.Get("Settings.Err.BandRange"));
        }
        if (definition.MinInputPowerDbm.HasValue != definition.MaxInputPowerDbm.HasValue ||
            definition.MinInputPowerDbm > definition.MaxInputPowerDbm)
        {
            MinInputPowerDbmBox.Tag = "Invalid";
            MaxInputPowerDbmBox.Tag = "Invalid";
            errors.Add(Loc.Get("Settings.Err.PowerRange"));
        }
        if (definition.MinTemperatureC.HasValue != definition.MaxTemperatureC.HasValue ||
            definition.MinTemperatureC > definition.MaxTemperatureC)
        {
            MinTemperatureCBox.Tag = "Invalid";
            MaxTemperatureCBox.Tag = "Invalid";
            errors.Add(Loc.Get("Settings.Err.TempRange"));
        }
        bool definitionValid = errors.Count == 0;
        CheckOptional(TargetGainBox, Loc.Get("Spec.Name.Gain"));
        CheckOptional(TargetGainMaxBox, AppLanguage.Pick("增益上限", "Max Gain"));
        CheckOptional(TargetFlatnessBox, AppLanguage.Pick("带内增益平坦度", "Gain Flatness"), 0.0);
        if (TryParseDouble(TargetGainBox.Text ?? "", out double tGMin)
            && TryParseDouble(TargetGainMaxBox.Text ?? "", out double tGMax)
            && tGMax < tGMin)
        {
            TargetGainBox.Tag = "Invalid";
            TargetGainMaxBox.Tag = "Invalid";
            errors.Add(AppLanguage.Pick("增益上限不能小于增益下限", "Max Gain cannot be less than Min Gain"));
        }
        ValidateBandRules(errors);
        CheckOptional(TargetNfBox, Loc.Get("Spec.Name.Nf"), 0.0);
        CheckOptional(TargetOp1dbBox, Loc.Get("Spec.Name.Op1db"));
        if (_ip3TargetIsTx) CheckOptional(TargetPoutBox, Loc.Get("Spec.Name.Pout"));
        else TargetPoutBox.Tag = null;
        CheckOptional(TargetIip3Box, _ip3TargetIsTx ? Loc.Get("Spec.Name.Oip3") : Loc.Get("Settings.Spec.RowIip3"));
        CheckOptional(TargetVswrBox, Loc.Get("Spec.Name.Vswr"), 1.0);
        CheckOptional(TargetSpurBox, Loc.Get("Settings.Spec.RowSpur"), -140.0, 0.0);
        CheckOptional(MirrorInterfererBox, Loc.Get("Settings.Spec.MirrorInterferer"));
        CheckOptional(MirrorWantedBox, Loc.Get("Settings.Spec.MirrorWanted"));
        CheckOptional(MirrorAllowedBox, Loc.Get("Settings.Spec.MirrorAllowed"), maxVal: 0);
        CheckOptional(MirrorIntrinsicBox, Loc.Get("Settings.Spec.MirrorIntrinsic"), minVal: 0);
        CheckOptional(TargetSfdrBox, Loc.Get("Spec.Name.Sfdr"), 0.0);
        CheckOptional(TargetDcBox, Loc.Get("Spec.Name.Dc"), 0.01);

        if (!_ip3TargetIsTx && !TryParseDouble(SnrBox.Text ?? "", out _))
        {
            SnrBox.Tag = "Invalid";
            errors.Add(Loc.Format("Settings.Err.NeedNumber", Loc.Get("Settings.Spec.SnrLabel")));
        }
        else SnrBox.Tag = null;

        bool ok = errors.Count == 0;
        SettingsErrBanner.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        SettingsErrText.Text = ok ? "" : string.Join(Loc.Get("Settings.Err.Sep"), errors);
        ApplyBtn.IsEnabled = ok;
        OkBtn.IsEnabled = ok;

        if (!definitionValid)
        {
            DefinitionSummary.Text = Loc.Get("Settings.Req.FixPrompt");
            PointSummary.Text = DefinitionHint.Text = "";
            CondSummaryText.Text = Loc.Get("Settings.Req.FixShort");
            return false;
        }
        var (draftProj, eval, modelChanged) = GetDraftProjectAndEval();
        var sum = eval.Summary;
        ShowDefinition(definition, sum);
        bool hasActiveStages = eval.Stages.Any(s => !s.Bypassed);
        double? vswr = modelChanged ? _draftEvalCache?.MaxVswr : _app.GetCachedMaxVswr();
        double? editedSpurTarget = TargetSpurBox.Tag == null ? ParseOpt(TargetSpurBox) : _app.Project.Config.TargetMaxSpurDbc;
        bool spurTargetChanged = editedSpurTarget.HasValue != _app.Project.Config.TargetMaxSpurDbc.HasValue
            || (editedSpurTarget.HasValue && Math.Abs(editedSpurTarget.Value - _app.Project.Config.TargetMaxSpurDbc!.Value) > 1e-9);
        bool draftClamp = LimiterClampCheck.IsChecked == true;
        bool draftComp = CompPropCheck.IsChecked == true;
        bool hasActiveMixer;
        double? worstSpur;
        if (!spurTargetChanged && !modelChanged)
        {
            (hasActiveMixer, worstSpur) = _app.GetCachedWorstChainSpurDbc(eval);
        }
        else if (_spurPreviewCache is { } spc
            && spc.PRev == _app.ProjectRev
            && spc.SRev == _app.S2pRev
            && spc.MaxOrd == _app.SpurMaxOrder
            && spc.Method == _iip3Method
            && spc.Clamp == draftClamp
            && spc.Comp == draftComp
            && spc.TargetSpur.HasValue == editedSpurTarget.HasValue
            && (!editedSpurTarget.HasValue || Math.Abs(spc.TargetSpur!.Value - editedSpurTarget.Value) <= 1e-9))
        {
            hasActiveMixer = spc.HasActiveMixer;
            worstSpur = spc.WorstSpur;
        }
        else
        {
            (hasActiveMixer, worstSpur) = CascadeEngine.ComputeWorstChainSpurDbc(draftProj, eval, _app.SpurMaxOrder, editedSpurTarget);
            SpurPreviewComputeCount++;
            _spurPreviewCache = (_app.ProjectRev, _app.S2pRev, _app.SpurMaxOrder, _iip3Method, draftClamp, draftComp, editedSpurTarget, hasActiveMixer, worstSpur);
        }

        bool isConfirmedLinearPassive = CascadeEngine.IsConfirmedLinearPassiveChain(eval);
        bool hasIncompleteOip3 = sum.HasIncompleteOip3Data || (hasActiveStages && !isConfirmedLinearPassive);
        bool hasIncompleteOp1db = sum.HasIncompleteOp1dbData;
        bool isConfirmedNoCompLimit = eval.Stages.Count > 0 && !hasIncompleteOp1db;
        int totalSpecs = 0, passSpecs = 0;

        static void SetVerdictBadge(Border badge, TextBlock tb, string text, string fgKey, string? bgKey = null)
        {
            tb.Text = text;
            tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            if (!string.IsNullOrEmpty(bgKey))
                badge.SetResourceReference(Border.BackgroundProperty, bgKey);
            else
                badge.Background = System.Windows.Media.Brushes.Transparent;
        }

        void UpdateRow(
            TextBox box,
            TextBlock actTb,
            TextBlock marTb,
            Border verdictBadge,
            TextBlock verdictTb,
            double? actual,
            bool isMaxLimit,
            string marginUnit,
            string fmt = "F2",
            bool nullMeansInfiniteLinear = false,
            bool requireCompleteOip3 = false,
            bool requireCompleteOp1db = false)
        {
            bool boxInvalid = box.Tag != null;
            double? lim = boxInvalid ? null : ParseOpt(box);
            if ((requireCompleteOip3 && hasIncompleteOip3) || (requireCompleteOp1db && hasIncompleteOp1db))
            {
                string missingLbl = requireCompleteOp1db ? Loc.Get("Spec.MissingOp1db") : Loc.Get("Spec.MissingOip3");
                actTb.Text = actual.HasValue && double.IsFinite(actual.Value)
                    ? $"{actual.Value.ToString(fmt, CultureInfo.InvariantCulture)} ({missingLbl})"
                    : Loc.Format("Spec.UnknownMissing", missingLbl);
                if (boxInvalid)
                {
                    marTb.Text = "—";
                    marTb.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                    SetVerdictBadge(verdictBadge, verdictTb, Loc.Get("Settings.Verdict.Invalid"), "DangerTextBrush", "DangerSoftBrush");
                }
                else if (lim.HasValue)
                {
                    totalSpecs++;
                    marTb.Text = Loc.Get("Spec.Incomplete");
                    marTb.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                    SetVerdictBadge(verdictBadge, verdictTb, "FAIL", "DangerTextBrush", "DangerSoftBrush");
                }
                else
                {
                    marTb.Text = "—";
                    marTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                    SetVerdictBadge(verdictBadge, verdictTb, Loc.Get("Settings.Verdict.None"), "TextMutedBrush");
                }
                return;
            }
            if (!actual.HasValue || !double.IsFinite(actual.Value))
            {
                bool confirmedLinear = requireCompleteOp1db ? isConfirmedNoCompLimit : isConfirmedLinearPassive;
                if (nullMeansInfiniteLinear && confirmedLinear)
                {
                    actTb.Text = Loc.Get("Spec.InfiniteLinear");
                    if (boxInvalid)
                    {
                        marTb.Text = "—";
                        marTb.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                        SetVerdictBadge(verdictBadge, verdictTb, Loc.Get("Settings.Verdict.Invalid"), "DangerTextBrush", "DangerSoftBrush");
                    }
                    else if (lim.HasValue)
                    {
                        totalSpecs++;
                        passSpecs++;
                        marTb.Text = "+∞";
                        marTb.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
                        SetVerdictBadge(verdictBadge, verdictTb, "PASS", "SuccessTextBrush", "SuccessSoftBrush");
                    }
                    else
                    {
                        marTb.Text = "—";
                        marTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                        SetVerdictBadge(verdictBadge, verdictTb, Loc.Get("Settings.Verdict.None"), "TextMutedBrush");
                    }
                    return;
                }
                actTb.Text = "—";
                if (boxInvalid)
                {
                    marTb.Text = "—";
                    marTb.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                    SetVerdictBadge(verdictBadge, verdictTb, Loc.Get("Settings.Verdict.Invalid"), "DangerTextBrush", "DangerSoftBrush");
                }
                else if (lim.HasValue)
                {
                    totalSpecs++;
                    marTb.Text = "—";
                    marTb.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                    SetVerdictBadge(verdictBadge, verdictTb, "FAIL", "DangerTextBrush", "DangerSoftBrush");
                }
                else
                {
                    marTb.Text = "—";
                    marTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                    SetVerdictBadge(verdictBadge, verdictTb, Loc.Get("Settings.Verdict.None"), "TextMutedBrush");
                }
                return;
            }
            actTb.Text = actual.Value.ToString(fmt, CultureInfo.InvariantCulture);
            if (boxInvalid)
            {
                marTb.Text = "—";
                marTb.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                SetVerdictBadge(verdictBadge, verdictTb, Loc.Get("Settings.Verdict.Invalid"), "DangerTextBrush", "DangerSoftBrush");
                return;
            }
            if (!lim.HasValue)
            {
                marTb.Text = "—";
                marTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                SetVerdictBadge(verdictBadge, verdictTb, Loc.Get("Settings.Verdict.None"), "TextMutedBrush");
                return;
            }
            totalSpecs++;
            double margin = isMaxLimit ? lim.Value - actual.Value : actual.Value - lim.Value;
            bool pass = margin >= -1e-9;
            if (pass) passSpecs++;
            string mVal = pass
                ? $"+{Math.Abs(margin).ToString("0.00", CultureInfo.InvariantCulture)}"
                : $"-{Math.Abs(margin).ToString("0.00", CultureInfo.InvariantCulture)}";
            marTb.Text = string.IsNullOrEmpty(marginUnit) ? mVal : $"{mVal} {marginUnit}";
            marTb.SetResourceReference(TextBlock.ForegroundProperty, pass ? "SuccessTextBrush" : "DangerTextBrush");
            SetVerdictBadge(verdictBadge, verdictTb, pass ? "PASS" : "FAIL",
                pass ? "SuccessTextBrush" : "DangerTextBrush",
                pass ? "SuccessSoftBrush" : "DangerSoftBrush");
        }

        // Engineering spec order: Gain -> NF -> OP1dB -> IIP3 -> VSWR -> Spur -> SFDR -> DC Power
        // Margins between dBm/dBc values are strictly in dB; VSWR is dimensionless.
        UpdateRow(TargetGainBox, ActGainText, MarGainText, VerdictGainBadge, VerdictGainText, sum.TotalGainDb, false, "dB");
        UpdateRow(TargetNfBox, ActNfText, MarNfText, VerdictNfBadge, VerdictNfText, sum.TotalNfDb, true, "dB");
        UpdateRow(TargetOp1dbBox, ActOp1dbText, MarOp1dbText, VerdictOp1dbBadge, VerdictOp1dbText, sum.TotalOp1dbDbm, false, "dB", "F2", nullMeansInfiniteLinear: true, requireCompleteOp1db: true);
        if (_ip3TargetIsTx)
            UpdateRow(TargetPoutBox, ActPoutText, MarPoutText, VerdictPoutBadge, VerdictPoutText, sum.OutputPowerDbm, false, "dB", "F2");
        UpdateRow(TargetIip3Box, ActIip3Text, MarIip3Text, VerdictIip3Badge, VerdictIip3Text, _ip3TargetIsTx ? sum.TotalOip3Dbm : sum.TotalIip3Dbm, false, "dB", "F2", nullMeansInfiniteLinear: true, requireCompleteOip3: true);
        UpdateRow(TargetVswrBox, ActVswrText, MarVswrText, VerdictVswrBadge, VerdictVswrText, vswr, true, "");

        // Row 6: Mixer Spur Rejection (strictly matches CascadeEngine.EvaluateSpecCompliance!)
        bool spurInvalid = TargetSpurBox.Tag != null;
        double? spurLim = spurInvalid ? null : ParseOpt(TargetSpurBox);
        if (!hasActiveMixer)
        {
            ActSpurText.Text = Loc.Get("Settings.Spec.NoMixer");
            MarSpurText.Text = "—";
            MarSpurText.SetResourceReference(TextBlock.ForegroundProperty, spurInvalid ? "DangerTextBrush" : "TextMutedBrush");
            SetVerdictBadge(VerdictSpurBadge, VerdictSpurText,
                spurInvalid ? Loc.Get("Settings.Verdict.Invalid") : spurLim.HasValue ? Loc.Get("Settings.Verdict.Na") : Loc.Get("Settings.Verdict.None"),
                spurInvalid ? "DangerTextBrush" : "TextMutedBrush", spurInvalid ? "DangerSoftBrush" : null);
        }
        else if (!worstSpur.HasValue)
        {
            ActSpurText.Text = Loc.Get("Spec.NoInBandSpur");
            if (spurInvalid)
            {
                MarSpurText.Text = "—";
                MarSpurText.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                SetVerdictBadge(VerdictSpurBadge, VerdictSpurText, Loc.Get("Settings.Verdict.Invalid"), "DangerTextBrush", "DangerSoftBrush");
            }
            else if (spurLim.HasValue)
            {
                totalSpecs++;
                passSpecs++;
                MarSpurText.Text = Loc.Get("Spec.Clean");
                MarSpurText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
                SetVerdictBadge(VerdictSpurBadge, VerdictSpurText, "PASS", "SuccessTextBrush", "SuccessSoftBrush");
            }
            else
            {
                MarSpurText.Text = "—";
                MarSpurText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                SetVerdictBadge(VerdictSpurBadge, VerdictSpurText, Loc.Get("Settings.Verdict.None"), "TextMutedBrush");
            }
        }
        else
        {
            UpdateRow(TargetSpurBox, ActSpurText, MarSpurText, VerdictSpurBadge, VerdictSpurText, worstSpur, true, "dB", "F1");
        }

        UpdateRow(TargetSfdrBox, ActSfdrText, MarSfdrText, VerdictSfdrBadge, VerdictSfdrText, sum.SfdrDb, false, "dB", "F1", nullMeansInfiniteLinear: true, requireCompleteOip3: true);
        UpdateRow(TargetDcBox, ActDcText, MarDcText, VerdictDcBadge, VerdictDcText, sum.TotalDcPowerW, true, "W");

        if (!hasActiveStages)
        {
            SpecOverallBadge.Text = Loc.Get("Settings.Overall.NoStages");
            SpecOverallBadge.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        }
        else if (sum.ArchitectureWarningCount > 0)
        {
            SpecOverallBadge.Text = Loc.Format("Settings.Overall.ArchInfeasible", passSpecs, totalSpecs);
            SpecOverallBadge.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
        }
        else if (totalSpecs == 0)
        {
            SpecOverallBadge.Text = Loc.Get("Settings.Overall.NoTargets");
            SpecOverallBadge.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        }
        else if (passSpecs == totalSpecs)
        {
            SpecOverallBadge.Text = Loc.Format("Settings.Overall.AllPass", passSpecs, totalSpecs);
            SpecOverallBadge.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
        }
        else
        {
            SpecOverallBadge.Text = Loc.Format("Settings.Overall.Failed", passSpecs, totalSpecs);
            SpecOverallBadge.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
        }
        double snrPreview = TryParseDouble(SnrBox.Text ?? "", out double sv) ? sv : _app.Project.Config.RequiredSnrDb;
        SpecLiveReadout.Text = _ip3TargetIsTx
            ? RFPlanner.Core.Localization.AppLanguage.Pick(
                string.Format(CultureInfo.InvariantCulture, "发射预览：Pout {0:+0.0;-0.0;0.0} dBm · 输出噪密 {1:F1} dBm/Hz", sum.OutputPowerDbm, sum.OutputNoiseDensityDbmHz),
                string.Format(CultureInfo.InvariantCulture, "TX Preview: Pout {0:+0.0;-0.0;0.0} dBm · Out Noise {1:F1} dBm/Hz", sum.OutputPowerDbm, sum.OutputNoiseDensityDbmHz))
            : Loc.Format("Settings.Spec.SensitivityPreview",
                (sum.MdsDbm + snrPreview).ToString("F1", CultureInfo.InvariantCulture),
                sum.MdsDbm.ToString("F1", CultureInfo.InvariantCulture));
        return ok;
    }

    private (ChainProject Proj, EvaluationResult Eval, bool ModelChanged) GetDraftProjectAndEval()
    {
        var definition = _app.Project.Config.Clone();
        ReadDefinition(definition);
        bool draftClamp = LimiterClampCheck.IsChecked == true;
        bool draftComp = CompPropCheck.IsChecked == true;
        bool modelChanged = _iip3Method != _app.Project.Config.Iip3Method
            || definition.BandwidthMhz != _app.Project.Config.BandwidthMhz
            || definition.Direction != _app.Project.Config.Direction
            || draftClamp != _app.Project.Config.EnableLimiterClamping
            || draftComp != _app.Project.Config.EnableCompressionPropagation;
        if (!modelChanged)
            return (_app.Project, _app.GetCachedEval(), false);

        if (_draftEvalCache is { } dc
            && dc.PRev == _app.ProjectRev
            && dc.SRev == _app.S2pRev
            && dc.Method == _iip3Method
            && dc.Dir == definition.Direction
            && Math.Abs(dc.BwMhz - definition.BandwidthMhz) <= 1e-9
            && dc.Clamp == draftClamp
            && dc.Comp == draftComp)
            return (dc.Proj, dc.Eval, true);

        var draftProj = _app.Project.Clone();
        draftProj.Config = definition;
        draftProj.Config.Iip3Method = _iip3Method;
        draftProj.Config.EnableLimiterClamping = draftClamp;
        draftProj.Config.EnableCompressionPropagation = draftComp;
        var draftEval = CascadeEngine.EvaluateChain(draftProj, _app.S2pMap);
        double? draftVswr = SParamEngine.EvaluateAllSegments(draftProj, draftEval, _app.S2pMap).Item2;
        _draftEvalCache = (_app.ProjectRev, _app.S2pRev, _iip3Method, definition.Direction, definition.BandwidthMhz, draftClamp, draftComp, draftProj, draftEval, draftVswr);
        return (draftProj, draftEval, true);
    }

    private void Input_ValidatedChanged(object sender, TextChangedEventArgs e) => ValidateAllInputs();

    private void ModelOption_Changed(object sender, RoutedEventArgs e) => ValidateAllInputs();

    private void UpdateIip3Buttons()
    {
        Iip3CohBtn.Style = (Style)FindResource(_iip3Method == Iip3Method.CoherentVoltage ? "ActivePillButton" : "MiniPillButton");
        Iip3RssBtn.Style = (Style)FindResource(_iip3Method == Iip3Method.NonCoherentPower ? "ActivePillButton" : "MiniPillButton");
    }

    private void Iip3Coh_Click(object s, RoutedEventArgs e) { _iip3Method = Iip3Method.CoherentVoltage; UpdateIip3Buttons(); ValidateAllInputs(); }
    private void Iip3Rss_Click(object s, RoutedEventArgs e) { _iip3Method = Iip3Method.NonCoherentPower; UpdateIip3Buttons(); ValidateAllInputs(); }

    private static double? ParseOpt(TextBox box) =>
        string.IsNullOrWhiteSpace(box.Text) ? null : TryParseDouble(box.Text, out double v) ? v : null;

    private bool CommitChanges()
    {
        UiHelpers.CommitFocusedUiEdits(this);
        if (!ValidateAllInputs()) return false;

        var beforeSnap = JsonSerializer.Serialize(_app.Project.Config);

        var draftCfg = _app.Project.Config.Clone();
        ReadDefinition(draftCfg);
        if (!string.IsNullOrWhiteSpace(ProjectNameBox.Text))
            draftCfg.Name = ProjectNameBox.Text.Trim();
        draftCfg.EnableLimiterClamping = LimiterClampCheck.IsChecked == true;
        draftCfg.EnableCompressionPropagation = CompPropCheck.IsChecked == true;
        draftCfg.Iip3Method = _iip3Method;

        if (TryParseDouble(SnrBox.Text, out double snr)) draftCfg.RequiredSnrDb = snr;
        draftCfg.TargetMinGainDb = ParseOpt(TargetGainBox);
        draftCfg.TargetMaxNfDb = ParseOpt(TargetNfBox);
        draftCfg.TargetMinOp1dbDbm = ParseOpt(TargetOp1dbBox);
        if (_ip3TargetIsTx)
            draftCfg.TargetMinPoutDbm = ParseOpt(TargetPoutBox);
        if (_ip3TargetIsTx)
        {
            draftCfg.TargetMinOip3Dbm = ParseOpt(TargetIip3Box);
            draftCfg.TargetMinIip3Dbm = string.IsNullOrWhiteSpace(_savedIip3Text)
                ? null
                : TryParseDouble(_savedIip3Text, out double i3v) ? i3v : _app.Project.Config.TargetMinIip3Dbm;
        }
        else
        {
            draftCfg.TargetMinIip3Dbm = ParseOpt(TargetIip3Box);
            draftCfg.TargetMinOip3Dbm = string.IsNullOrWhiteSpace(_savedOip3Text)
                ? null
                : TryParseDouble(_savedOip3Text, out double o3v) ? o3v : _app.Project.Config.TargetMinOip3Dbm;
        }
        draftCfg.TargetMaxVswr = ParseOpt(TargetVswrBox);
        draftCfg.TargetMaxSpurDbc = ParseOpt(TargetSpurBox);
        draftCfg.MirrorInterfererDbm = ParseOpt(MirrorInterfererBox);
        draftCfg.MirrorWantedSignalDbm = ParseOpt(MirrorWantedBox);
        draftCfg.MirrorAllowedDbc = ParseOpt(MirrorAllowedBox);
        draftCfg.MirrorIntrinsicRejectionDb = ParseOpt(MirrorIntrinsicBox);
        draftCfg.TargetMinSfdrDb = ParseOpt(TargetSfdrBox);
        draftCfg.TargetMaxDcPowerW = ParseOpt(TargetDcBox);
        ApplyV130SpecsToDraft(draftCfg);

        draftCfg.DocNumber = DocNumberBox.Text.Trim();
        draftCfg.DocRevision = string.IsNullOrWhiteSpace(DocRevBox.Text) ? "V1.0" : DocRevBox.Text.Trim();
        draftCfg.Author = AuthorBox.Text.Trim();
        draftCfg.DesignNotes = DesignNotesBox.Text.Trim();

        var afterSnap = JsonSerializer.Serialize(draftCfg);
        if (string.Equals(beforeSnap, afterSnap, StringComparison.Ordinal))
            return true;

        _app.PushUndo();
        _app.Project.Config = draftCfg;
        if (draftCfg.TargetMaxSpurDbc.HasValue)
            _app.WhatIfThresholdDbc = draftCfg.TargetMaxSpurDbc.Value;

        _app.SetStatus(Loc.Get("Settings.Status.Updated"), StatusSeverity.Success);
        _app.Notify();
        ValidateAllInputs();
        return true;
    }

    private void ApplyDirectionSpecChrome()
    {
        RowPoutGrid.Visibility = _ip3TargetIsTx ? Visibility.Visible : Visibility.Collapsed;
        RowIp3Label.Text = _ip3TargetIsTx ? Loc.Get("Spec.Name.Oip3") : Loc.Get("Settings.Spec.RowIip3");
        TargetIip3Box.ToolTip = _ip3TargetIsTx ? Loc.Get("Settings.Spec.TipOip3") : Loc.Get("Settings.Spec.TipIip3");
        SnrRowLabel.Visibility = _ip3TargetIsTx ? Visibility.Collapsed : Visibility.Visible;
        SnrBox.Visibility = _ip3TargetIsTx ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumn(SpecLiveReadout, _ip3TargetIsTx ? 0 : 2);
        Grid.SetColumnSpan(SpecLiveReadout, _ip3TargetIsTx ? 6 : 4);
    }

    private void ApplyOnly_Click(object sender, RoutedEventArgs e) => CommitChanges();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!CommitChanges()) return;
        DialogResult = true;
        Close();
    }
}
