using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using RFPlanner.App.Helpers;
using RFPlanner.App.Localization;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Services;
using RFPlanner.Core.Storage;

namespace RFPlanner.App;

public partial class MainWindow
{
    private readonly Dictionary<TextBox, double?> _sideDrafts = new();
    private ChainProject? _sideProject;
    private OperatingState? _sideState;
    private ulong _lastExternalSyncRev = ulong.MaxValue;

    private void ClearSideDrafts()
    {
        foreach (var box in _sideDrafts.Keys) box.Tag = null;
        _sideDrafts.Clear();
        SideInputErrText.Visibility = Visibility.Collapsed;
    }

    private void SyncSidebarSystemPanel(EvaluationResult eval)
    {
        var cfg = _app.Project.EffectiveConfig(_app.Project.ActiveState);
        var baseCfg = _app.Project.Config;
        var sum = eval.Summary;
        bool isOverrideState = _app.Project.ActiveState > 0 && _app.Project.ActiveState < _app.Project.States.Count;
        var st = isOverrideState ? _app.Project.States[_app.Project.ActiveState] : null;
        if (_sideProject != _app.Project || _sideState != st)
        {
            ClearSideDrafts();
            _sideProject = _app.Project;
            _sideState = st;
        }
        else if (_sideDrafts.Count > 0 && !SideFreqBox.IsKeyboardFocusWithin && !SidePinBox.IsKeyboardFocusWithin
            && !SideBwBox.IsKeyboardFocusWithin && !SideTempCBox.IsKeyboardFocusWithin)
        {
            // Clear stale unfocused invalid drafts when external edits (System Settings, Reset, Undo) trigger Notify()
            bool anyValidDraft = _sideDrafts.Values.Any(v => v.HasValue);
            if (!anyValidDraft && _lastExternalSyncRev != _app.ProjectRev)
                ClearSideDrafts();
        }
        _lastExternalSyncRev = _app.ProjectRev;
        string stateName = _app.Project.ActiveState >= 0 && _app.Project.ActiveState < _app.Project.States.Count
            ? _app.Project.States[_app.Project.ActiveState].Name
            : Loc.Get("Side.NominalState");

        MiniFreqText.Text = cfg.CenterFreqMhz >= 1000.0 ? $"{cfg.CenterFreqMhz * 0.001:0.#}G" : $"{cfg.CenterFreqMhz:0.#}M";
        MiniPinText.Text = $"{cfg.InputPowerDbm:0.#}";
        MiniDirText.Text = baseCfg.Direction == ChainDirection.Transmit ? "TX" : "RX";

        if (_app.SidebarCollapsed) return;

        int ovCount = 0;
        bool ovFreq = st?.CenterFreqMhz.HasValue == true; if (ovFreq) ovCount++;
        bool ovPin = st?.InputPowerDbm.HasValue == true; if (ovPin) ovCount++;
        bool ovBw = st?.BandwidthMhz.HasValue == true; if (ovBw) ovCount++;
        bool ovTemp = st?.TemperatureK.HasValue == true; if (ovTemp) ovCount++;

        FreqOverrideDot.Visibility = ovFreq ? Visibility.Visible : Visibility.Collapsed;
        PinOverrideDot.Visibility = ovPin ? Visibility.Visible : Visibility.Collapsed;
        BwOverrideDot.Visibility = ovBw ? Visibility.Visible : Visibility.Collapsed;
        TempOverrideDot.Visibility = ovTemp ? Visibility.Visible : Visibility.Collapsed;

        SideFreqBox.ToolTip = ovFreq
            ? Loc.Format("Side.FreqBoxOverrideTip", baseCfg.CenterFreqMhz.ToString("0.###", CultureInfo.InvariantCulture))
            : Loc.Get("Side.FreqBoxTip");
        SidePinBox.ToolTip = ovPin
            ? Loc.Format("Side.PinBoxOverrideTip", baseCfg.InputPowerDbm.ToString("0.##", CultureInfo.InvariantCulture))
            : Loc.Get("Side.PinBoxTip");
        SideBwBox.ToolTip = ovBw
            ? Loc.Format("Side.BwBoxOverrideTip", baseCfg.BandwidthMhz.ToString("0.###", CultureInfo.InvariantCulture))
            : isOverrideState ? Loc.Get("Side.BwBoxStateTip") : Loc.Get("Side.BwBoxNominalTip");
        SideTempCBox.ToolTip = ovTemp
            ? Loc.Format("Side.TempBoxOverrideTip", (baseCfg.TemperatureK - 273.15).ToString("0.##", CultureInfo.InvariantCulture))
            : Loc.Get("Side.TempBoxTip");

        SideStateBadge.Visibility = ovCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        SideStateBadgeText.Text = Loc.Format("Side.OverrideCount", ovCount);
        SideResetOverrideBtn.Visibility = ovCount > 0 ? Visibility.Visible : Visibility.Collapsed;

        _sidebarSyncing = true;
        try
        {
            var names = _app.Project.States.Select(state => state.Name);
            if (!SideStateCombo.Items.Cast<string>().SequenceEqual(names))
                SideStateCombo.ItemsSource = names.ToArray();
            SideStateCombo.SelectedIndex = _app.Project.ActiveState;
            SideStateCombo.ToolTip = stateName;
            void SetBox(TextBox box, string text)
            {
                if (!_sideDrafts.ContainsKey(box) && box.Text != text)
                {
                    box.Text = text;
                    box.Tag = null;
                }
            }
            SetBox(SideFreqBox, cfg.CenterFreqMhz.ToString("0.######", CultureInfo.InvariantCulture));
            int lastMixer = LastActiveMixer(eval);
            SideOutFreqBox.IsReadOnly = lastMixer < 0;
            SideOutFreqBox.ToolTip = lastMixer < 0
                ? Loc.Get("Side.OutFreqNoMixerTip")
                : Loc.Format("Side.OutFreqMixerTip", lastMixer + 1);
            if (lastMixer < 0 && _sideDrafts.Remove(SideOutFreqBox))
            {
                SideOutFreqBox.Tag = null;
                UpdateSideInputError();
            }
            SetBox(SideOutFreqBox, sum.FinalFreqMhz.ToString("0.######", CultureInfo.InvariantCulture));
            SetBox(SidePinBox, cfg.InputPowerDbm.ToString("0.##", CultureInfo.InvariantCulture));
            SetBox(SideBwBox, cfg.BandwidthMhz.ToString("0.######", CultureInfo.InvariantCulture));
            SetBox(SideTempCBox, (cfg.TemperatureK - 273.15).ToString("0.##", CultureInfo.InvariantCulture));
        }
        finally
        {
            _sidebarSyncing = false;
        }

        string warning = baseCfg.OperatingPointWarning(cfg.CenterFreqMhz, cfg.InputPowerDbm, cfg.TemperatureK, sum.FinalFreqMhz);
        SideBandText.Text = Loc.Format("Side.WorkBand", baseCfg.WorkBandLabel()) + (warning.Length == 0 ? "" : $"\n{warning}");
        SideBandText.SetResourceReference(TextBlock.ForegroundProperty, warning.Length == 0 ? "TextSecondaryBrush" : "WarningTextBrush");
    }

    private void UpdateSpecBusAndStatusBar(EvaluationResult eval)
    {
        var sum = eval.Summary;
        var checks = _app.EvaluateCurrentSpecs(eval);
        int pending = checks.Count(c => c.MissingData);
        int passed = checks.Count(c => c.Passed);
        int failed = checks.Count - passed - pending;
        bool active = eval.Stages.Any(s => !s.Bypassed);
        bool hasMixer = eval.Stages.Any(s => !s.Bypassed && s.Kind == StageKind.Mixer);
        var issue = StageIssues(eval).FirstOrDefault();
        TopStateText.Text = $"{(sum.Direction == ChainDirection.Transmit ? "TX" : "RX")} · {sum.ActiveStateName}";
        TopStateText.ToolTip = TopStateText.Text;
        ArchitectureButton.Content = issue?.ArchitectureWarning != null ? Loc.Format("Top.Arch.Infeasible", issue.Index)
            : issue != null ? Loc.Format("Top.Arch.DeviceWarn", issue.Index)
            : !active ? Loc.Get("Top.Arch.NeedEnable") : hasMixer ? Loc.Get("Top.Arch.PassbandOk") : Loc.Get("Top.Arch.NoMixer");
        if (eval.Stages.Count == 0) ArchitectureButton.Content = Loc.Get("Top.Arch.NeedAdd");
        ArchitectureButton.ToolTip = issue?.StatusReason ?? (active ? Loc.Get("Top.Arch.ViewDetailsTip") : Loc.Get("Top.SpecBtnNoActiveTip"));
        ArchitectureButton.SetResourceReference(ForegroundProperty,
            issue?.ArchitectureWarning != null || issue?.Status == LevelStatus.Overloaded || issue?.SfbAllDisabled == true
                ? "DangerTextBrush" : issue != null ? "WarningTextBrush" : hasMixer ? "SuccessTextBrush" : "TextMutedBrush");

        TopSpecText.Text = !active ? Loc.Get("Top.SpecNotComputed") : checks.Count == 0 ? Loc.Get("Top.SpecBtnDefault")
            : failed > 0 ? Loc.Format("Top.SpecFailCount", passed, checks.Count, failed)
            : pending > 0 ? Loc.Format("Top.SpecPending", passed, checks.Count)
            : Loc.Format("Top.SpecPassAll", passed, checks.Count);
        string? tone = !active || checks.Count == 0 ? null : failed > 0 ? "Danger" : pending > 0 ? "Warning" : "Success";
        TopSpecDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, tone == null ? "TextMutedBrush" : tone + "Brush");
        TopSpecBtn.SetResourceReference(Button.BorderBrushProperty, tone == null ? "ButtonBorderBrush" : tone + "BorderBrush");
        TopSpecBtn.SetResourceReference(Button.BackgroundProperty, tone == null ? "ButtonBgBrush" : tone + "SoftBrush");
        TopSpecBtn.ToolTip = !active ? Loc.Get("Top.SpecBtnNoActiveTip") : Loc.Format("Top.SpecBtnSummaryTip", passed, failed, pending);

        StatusBarChainText.Text = Loc.Format("Status.ChainStats", _app.Project.Stages.Count, _app.LastEvalMs.ToString("F1", CultureInfo.InvariantCulture));
        StatusUnitToggleBtn.Content = _app.GlobalFreqUnit == FreqDisplayUnit.Ghz ? "GHz" : "MHz";

        double? minBackoff = eval.Stages
            .Where(s => !s.Bypassed && s.BackoffToP1db.HasValue)
            .Select(s => s.BackoffToP1db)
            .Min();
        // D6 (R2-P1-05): Hide StatusBar P1 margin on CascadeView since CascadeView's KPI ribbon already displays it
        StatusBarMarginText.Visibility = _app.ActiveNav == NavSection.Cascade ? Visibility.Collapsed : Visibility.Visible;
        if (minBackoff.HasValue)
        {
            StatusBarMarginText.Text = Loc.Format("Status.MinP1Margin", minBackoff.Value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture));
            StatusBarMarginText.SetResourceReference(TextBlock.ForegroundProperty,
                AppController.MarginBrushKey(minBackoff, normalKey: "TextSecondaryBrush"));
        }
        else
        {
            StatusBarMarginText.Text = sum.HasIncompleteOp1dbData ? Loc.Get("Status.MinP1Missing") : Loc.Get("Status.MinP1Dash");
            StatusBarMarginText.SetResourceReference(TextBlock.ForegroundProperty,
                sum.HasIncompleteOp1dbData ? "WarningTextBrush" : "TextMutedBrush");
        }


        UpdateStatusBarMessage();
    }

    private void SideSystemInput_Changed(object sender, TextChangedEventArgs e)
    {
        if (_sidebarSyncing || sender is not TextBox src) return;

        double val;
        bool valid;
        if (src == SideFreqBox || src == SideBwBox || src == SideOutFreqBox)
            valid = FreqRangeParser.TryParseSingleFreqMhz(src.Text.Trim(), out val)
                && double.IsFinite(val) && val >= (src == SideOutFreqBox ? 0.1 : 1e-5);
        else
            valid = double.TryParse(src.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val) && double.IsFinite(val);

        _sideDrafts[src] = valid ? val : null;
        src.Tag = valid ? null : "Invalid";
        UpdateSideInputError();
    }

    private void UpdateSideInputError()
    {
        var invalid = _sideDrafts.FirstOrDefault(pair => !pair.Value.HasValue).Key;
        SideInputErrText.Visibility = invalid == null ? Visibility.Collapsed : Visibility.Visible;
        if (invalid == null) return;
        string field = invalid == SideFreqBox ? Loc.Get("Side.Field.Freq")
            : invalid == SideOutFreqBox ? Loc.Get("Side.Field.OutFreq")
            : invalid == SideBwBox ? Loc.Get("Side.Field.Bw")
            : invalid == SidePinBox ? Loc.Get("Side.Field.Pin")
            : Loc.Get("Side.Field.Temp");
        string example = invalid == SideFreqBox || invalid == SideBwBox || invalid == SideOutFreqBox ? "10G / 400M / 200k" : "-55 / 25";
        SideInputErrText.Text = Loc.Format("Side.InvalidInput", field, example);
    }

    internal void FinishSideEdit(TextBox src, bool cancel = false)
    {
        if (!_sideDrafts.TryGetValue(src, out var draft) || (!cancel && !draft.HasValue)) return;
        _sideDrafts.Remove(src);
        src.Tag = null;
        UpdateSideInputError();
        if (!cancel) ApplySideValue(src, draft.GetValueOrDefault());
        SyncSidebarSystemPanel(_app.GetCachedEval());
    }

    private void ApplySideValue(TextBox src, double val)
    {
        if (src == SideOutFreqBox)
        {
            var eval = _app.GetCachedEval();
            int index = LastActiveMixer(eval);
            if (index >= 0 && Math.Abs(eval.Summary.FinalFreqMhz - val) > 1e-6)
                _app.SetMixerTargetIfMhz(index, val, eval.Stages[index].FreqInMhz);
            return;
        }
        bool isOverrideState = _app.Project.ActiveState > 0 && _app.Project.ActiveState < _app.Project.States.Count;
        var st0 = _app.Project.States.Count > 0 ? _app.Project.States[0] : null;
        var effCfg = _app.Project.EffectiveConfig(_app.Project.ActiveState);
        double nextVal;
        double curVal;
        if (ReferenceEquals(src, SideFreqBox))
        {
            nextVal = Math.Max(val, 1e-5);
            curVal = effCfg.CenterFreqMhz;
        }
        else if (ReferenceEquals(src, SidePinBox))
        {
            nextVal = val;
            curVal = effCfg.InputPowerDbm;
        }
        else if (ReferenceEquals(src, SideBwBox))
        {
            nextVal = Math.Max(val, 1e-5);
            curVal = effCfg.BandwidthMhz;
        }
        else if (ReferenceEquals(src, SideTempCBox))
        {
            nextVal = Math.Max(val + 273.15, 1.0);
            curVal = effCfg.TemperatureK;
        }
        else
        {
            return;
        }

        if (Math.Abs(nextVal - curVal) <= 1e-6)
            return;

        _app.PushUndo();

        if (ReferenceEquals(src, SideFreqBox))
        {
            if (isOverrideState)
                _app.Project.States[_app.Project.ActiveState].CenterFreqMhz = Math.Abs(nextVal - _app.Project.Config.CenterFreqMhz) <= 1e-6 ? null : nextVal;
            else
            {
                _app.Project.Config.CenterFreqMhz = nextVal;
                if (st0 != null) st0.CenterFreqMhz = null;
            }
        }
        else if (ReferenceEquals(src, SidePinBox))
        {
            if (isOverrideState)
                _app.Project.States[_app.Project.ActiveState].InputPowerDbm = Math.Abs(nextVal - _app.Project.Config.InputPowerDbm) <= 1e-6 ? null : nextVal;
            else
            {
                _app.Project.Config.InputPowerDbm = nextVal;
                if (st0 != null) st0.InputPowerDbm = null;
            }
        }
        else if (ReferenceEquals(src, SideBwBox))
        {
            if (isOverrideState)
                _app.Project.States[_app.Project.ActiveState].BandwidthMhz = Math.Abs(nextVal - _app.Project.Config.BandwidthMhz) <= 1e-6 ? null : nextVal;
            else
            {
                _app.Project.Config.BandwidthMhz = nextVal;
                if (st0 != null) st0.BandwidthMhz = null;
            }
        }
        else if (ReferenceEquals(src, SideTempCBox))
        {
            if (isOverrideState)
                _app.Project.States[_app.Project.ActiveState].TemperatureK = Math.Abs(nextVal - _app.Project.Config.TemperatureK) <= 1e-6 ? null : nextVal;
            else
            {
                _app.Project.Config.TemperatureK = nextVal;
                if (st0 != null) st0.TemperatureK = null;
            }
        }

        _app.Notify();
    }

    private void SideBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_sidebarSyncing && sender is TextBox box) FinishSideEdit(box);
    }

    private void SideResetOverride_Click(object s, RoutedEventArgs e)
    {
        if (_app.Project.ActiveState <= 0 || _app.Project.ActiveState >= _app.Project.States.Count) return;
        ClearSideDrafts();
        _app.PushUndo();
        var st = _app.Project.States[_app.Project.ActiveState];
        st.CenterFreqMhz = null;
        st.InputPowerDbm = null;
        st.BandwidthMhz = null;
        st.TemperatureK = null;
        _app.StatusMessage = Loc.Format("Status.OverrideCleared", st.Name);
        _app.Notify();
    }

    private static int LastActiveMixer(EvaluationResult eval) =>
        eval.Stages.FindLastIndex(stage => !stage.Bypassed && stage.Kind == StageKind.Mixer);

    private void SidePreset_Click(object sender, RoutedEventArgs e)
    {
        var menu = BuildSidePresetMenu((Button)sender);
        menu.IsOpen = true;
    }

    internal ContextMenu BuildSidePresetMenu(Button button)
    {
        bool power = button == SidePinMenu;
        var box = power ? SidePinBox : SideTempCBox;
        var cfg = _app.Project.Config;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        void AddChoice(string label, double? value)
        {
            string unit = power ? "dBm" : "°C";
            var item = new MenuItem
            {
                Header = value.HasValue
                    ? FormattableString.Invariant($"{label}    {value:0.######} {unit}")
                    : $"{label}    {Loc.Get("Side.Preset.Undefined")}",
                IsEnabled = value.HasValue
            };
            item.Click += (_, _) =>
            {
                box.Text = value.GetValueOrDefault().ToString(CultureInfo.InvariantCulture);
                FinishSideEdit(box);
            };
            menu.Items.Add(item);
        }
        if (power)
        {
            AddChoice(Loc.Get("Side.Preset.Max"), cfg.MaxInputPowerDbm);
            AddChoice(Loc.Get("Side.Preset.Typical"), cfg.TypicalInputPowerDbm);
            AddChoice(Loc.Get("Side.Preset.Min"), cfg.MinInputPowerDbm);
        }
        else
        {
            AddChoice(Loc.Get("Side.Preset.HighTemp"), cfg.MaxTemperatureC);
            AddChoice(Loc.Get("Side.Preset.RoomTemp"), 25);
            AddChoice(Loc.Get("Side.Preset.LowTemp"), cfg.MinTemperatureC);
        }
        return menu;
    }

    private void SideOutFreq_Click(object s, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        _app.GlobalLibraryDrawerOpen = false;
        _app.ActiveNav = NavSection.FreqPlan;
        _app.Notify();
    }

    private void ApplyResponsiveSidebarCollapse()
    {
        if (_userSidebarOverride || ActualWidth < 200) return;
        // D2 (R2-P1-04): Auto-collapse sidebar on narrow screens (< 1240px) while respecting manual toggle
        bool shouldCollapse = ActualWidth < 1240.0;
        if (_app.SidebarCollapsed != shouldCollapse)
        {
            _app.SidebarCollapsed = shouldCollapse;
            RefreshShellAndActiveView();
        }
    }

    private void ToggleSidebar_Click(object s, RoutedEventArgs e) { _userSidebarOverride = true; _app.SidebarCollapsed = !_app.SidebarCollapsed; _app.Notify(); }
    private void ToggleSidebar_Click(object s, MouseButtonEventArgs e) { _userSidebarOverride = true; _app.SidebarCollapsed = false; _app.Notify(); }

    internal void PopulateRecentFilesMenu()
    {
        MiRecentFiles.Items.Clear();
        var recent = _app.Preferences.RecentFiles;
        if (recent == null || recent.Count == 0)
        {
            MiRecentFiles.Items.Add(new MenuItem { Header = Loc.Get("Menu.File.RecentEmpty"), IsEnabled = false });
            return;
        }
        int shown = 0;
        foreach (string rawPath in recent)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) continue;
            string path = rawPath;
            string fileName = System.IO.Path.GetFileName(path);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = path;
            // Escape underscores so WPF MenuItem does not treat '_' as an access-key mnemonic.
            string escapedHeader = $"{shown + 1}. {fileName.Replace("_", "__", StringComparison.Ordinal)}";
            var mi = new MenuItem
            {
                Header = escapedHeader,
                ToolTip = path
            };
            mi.Click += (_, _) => OpenProjectPath(path);
            MiRecentFiles.Items.Add(mi);
            shown++;
        }
        if (shown == 0)
        {
            MiRecentFiles.Items.Add(new MenuItem { Header = Loc.Get("Menu.File.RecentEmpty"), IsEnabled = false });
            return;
        }
        MiRecentFiles.Items.Add(new Separator());
        var clearItem = new MenuItem { Header = Loc.Get("Menu.File.RecentClear") };
        clearItem.Click += (_, _) =>
        {
            _app.Preferences.RecentFiles.Clear();
            _app.Preferences.Save();
            _app.SetStatus(Loc.Get("Status.RecentCleared"), StatusSeverity.Info);
            _app.NotifyShellMeta();
        };
        MiRecentFiles.Items.Add(clearItem);
    }

    private void FileMenu_Click(object s, RoutedEventArgs e)
    {
        if (FileMenuBtn.ContextMenu != null)
        {
            PopulateRecentFilesMenu();
            FileMenuBtn.ContextMenu.PlacementTarget = FileMenuBtn;
            FileMenuBtn.ContextMenu.Placement = PlacementMode.Bottom;
            FileMenuBtn.ContextMenu.IsOpen = true;
        }
    }

    private static IEnumerable<StageResult> StageIssues(EvaluationResult eval) =>
        eval.Stages.Where(stage => !stage.Bypassed && (stage.ArchitectureWarning != null ||
            stage.Status != LevelStatus.Normal || stage.SfbAllDisabled || stage.SfbOutOfBand))
            .OrderByDescending(stage => stage.ArchitectureWarning != null)
            .ThenByDescending(stage => stage.Status == LevelStatus.Overloaded || stage.SfbAllDisabled);

    private void Architecture_Click(object sender, RoutedEventArgs e)
    {
        var eval = _app.GetCachedEval();
        var issue = StageIssues(eval).FirstOrDefault();
        if (issue == null) TopSpec_Click(sender, e);
        else RevealStage(issue, issue.ArchitectureWarning != null);
    }

    private void RevealStage(StageResult stage, bool mixer, bool showSpurs = false)
    {
        TopSpecPopup.IsOpen = false;
        _app.GlobalLibraryDrawerOpen = false;
        int index = _app.Project.Stages.FindIndex(s => s.Id == stage.Id);
        if (index < 0) return;
        if (mixer)
        {
            _app.ActiveNav = NavSection.FreqPlan;
            int ordinal = _app.GetCachedEval().Stages.Take(index).Count(s => !s.Bypassed && s.Kind == StageKind.Mixer);
            if (_app.SelectedMixerListIdx != ordinal)
            {
                _app.SelectedMixerListIdx = ordinal;
                _app.SyncSpurFromActiveMixer();
            }
            if (showSpurs)
            {
                _app.SpurChartViewMode = SpurChartMode.Spectrum;
                _app.FreqRightTab = FreqWorkbenchRightTab.SpurList;
            }
            _app.SelectStage(index);
            _freqWorkbenchView.RevealMixer(index);
            return;
        }
        _app.ActiveNav = NavSection.Cascade;
        _app.ShowStateCompare = false;
        _app.TableMode = TableViewMode.Bottleneck;
        _app.SelectStage(index);
    }

    internal void RevealSpec(SpecCheckItem check)
    {
        TopSpecPopup.IsOpen = false;
        _app.GlobalLibraryDrawerOpen = false;
        var eval = _app.GetCachedEval();
        var stages = eval.Stages.Where(s => !s.Bypassed);
        var missing = check.Metric == SpecMetric.Compression ? eval.Summary.MissingOp1dbStageIds : eval.Summary.MissingOip3StageIds;
        var target = check.MissingData
            ? stages.FirstOrDefault(s => check.Metric is SpecMetric.Iip3 or SpecMetric.Oip3 or SpecMetric.Sfdr or SpecMetric.Compression && missing.Contains(s.Id))
            : check.Metric switch
            {
                SpecMetric.NoiseFigure => stages.MaxBy(s => s.NfContributionPct),
                SpecMetric.Iip3 or SpecMetric.Oip3 => stages.MaxBy(s => s.Iip3ContributionPct),
                SpecMetric.DcPower => stages.MaxBy(s => s.DcPowerW),
                SpecMetric.Compression or SpecMetric.Pout => stages.Where(s => s.StageOp1dbDbm.HasValue)
                    .MinBy(s => s.StageOp1dbDbm!.Value - s.CumGainDb),
                SpecMetric.Spur => eval.Stages.ElementAtOrDefault(_app.WorstSpurStageIndex),
                _ => null
            };
        if (target != null)
        {
            string reason = check.MissingData ? Loc.Get("SpecPopup.ReasonMissing")
                : check.Metric == SpecMetric.Spur ? Loc.Get("SpecPopup.ReasonWorstSpur")
                : Loc.Get("SpecPopup.ReasonDominant");
            _app.SetStatus(Loc.Format("SpecPopup.LocateStatus", check.Name, reason, target.Index, target.Name), StatusSeverity.Info);
            RevealStage(target, check.Metric == SpecMetric.Spur, showSpurs: true);
            return;
        }
        _app.ActiveNav = check.Metric == SpecMetric.Vswr ? NavSection.SParam : NavSection.Cascade;
        _app.ShowStateCompare = false;
        _app.TableMode = check.Metric == SpecMetric.Gain ? TableViewMode.Panoramic : TableViewMode.SystemSummary;
        _app.SetStatus(Loc.Format("SpecPopup.SummaryStatus", check.Name, check.RequirementText, check.ActualText), StatusSeverity.Info);
        _app.Notify();
    }

    private static string ShortSpecMetricLabel(SpecMetric metric, string fallbackName) => metric switch
    {
        SpecMetric.Gain => AppLanguage.Pick("增益 (Gain)", "Gain"),
        SpecMetric.NoiseFigure => AppLanguage.Pick("噪声系数 (NF)", "NF"),
        SpecMetric.Compression => "OP1dB",
        SpecMetric.Iip3 => "IIP3",
        SpecMetric.Oip3 => "OIP3",
        SpecMetric.Pout => AppLanguage.Pick("输出功率 (Pout)", "Pout"),
        SpecMetric.Vswr => AppLanguage.Pick("端口驻波", "VSWR"),
        SpecMetric.Spur => AppLanguage.Pick("带内杂散", "Spurs"),
        SpecMetric.Sfdr => AppLanguage.Pick("动态范围 (SFDR)", "SFDR"),
        SpecMetric.DcPower => AppLanguage.Pick("直流功耗", "DC Power"),
        _ => fallbackName
    };

    private static string CompactSpecActual(SpecCheckItem c)
    {
        if (c.Metric == SpecMetric.Spur && c.Passed && !c.MissingData
            && (c.ActualText.Contains("无带内杂散", StringComparison.Ordinal) || c.ActualText.Contains("Spur-Free", StringComparison.OrdinalIgnoreCase)))
        {
            return AppLanguage.Pick("无杂散", "Clean");
        }
        return c.ActualText;
    }

    private void TopSpec_Click(object s, RoutedEventArgs e)
    {
        if (UiHelpers.ConsumePopupToggleClose(TopSpecPopup, TopSpecBtn)) return;
        TopSpecPopup.HorizontalOffset = Math.Min(0.0, TopSpecBtn.ActualWidth - 388.0);
        TopSpecPopupPanel.Children.Clear();
        var eval = _app.GetCachedEval();
        var checks = _app.EvaluateCurrentSpecs(eval);

        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var cfgBtn = new Button { Content = Loc.Get("SpecPopup.ConfigBtn"), Style = (Style)FindResource("CompactActivePillButton") };
        cfgBtn.Click += (_, _) =>
        {
            TopSpecPopup.IsOpen = false;
            var dlg = new SystemSettingsDialog(_app) { Owner = this };
            dlg.ShowDialog();
        };
        DockPanel.SetDock(cfgBtn, Dock.Right);
        hdr.Children.Add(cfgBtn);
        var titleTb = new TextBlock { Text = Loc.Get("SpecPopup.Title"), FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        titleTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        hdr.Children.Add(titleTb);
        TopSpecPopupPanel.Children.Add(hdr);

        if (!eval.Stages.Any(stage => !stage.Bypassed) || checks.Count == 0)
        {
            var emptyTb = new TextBlock { Text = !eval.Stages.Any(stage => !stage.Bypassed)
                ? Loc.Get("SpecPopup.EmptyNoActive") : Loc.Get("SpecPopup.EmptyNoTarget"), FontSize = 12 };
            emptyTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            TopSpecPopupPanel.Children.Add(emptyTb);
        }
        else
        {
            static Grid BuildSpecGrid()
            {
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SpecName" });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SpecTarget" });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SpecActual" });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                return g;
            }

            // Compact aligned column header
            var colHdrGrid = BuildSpecGrid();
            colHdrGrid.Margin = new Thickness(6, 0, 6, 4);
            (string Text, HorizontalAlignment Align, Thickness Margin)[] hdrCols =
            [
                (AppLanguage.Pick("指标", "Metric"), HorizontalAlignment.Left, new Thickness(0, 0, 12, 0)),
                (AppLanguage.Pick("目标", "Goal"), HorizontalAlignment.Right, new Thickness(0, 0, 12, 0)),
                (AppLanguage.Pick("当前", "Actual"), HorizontalAlignment.Right, new Thickness(0, 0, 12, 0)),
                (AppLanguage.Pick("判定 / 裕量", "Status"), HorizontalAlignment.Right, new Thickness(0))
            ];
            for (int ci = 0; ci < hdrCols.Length; ci++)
            {
                var hTb = new TextBlock
                {
                    Text = hdrCols[ci].Text,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = hdrCols[ci].Align,
                    Margin = hdrCols[ci].Margin
                };
                hTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                Grid.SetColumn(hTb, ci);
                colHdrGrid.Children.Add(hTb);
            }
            var hdrBorder = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Margin = new Thickness(0, 0, 0, 4),
                Child = colHdrGrid
            };
            hdrBorder.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
            TopSpecPopupPanel.Children.Add(hdrBorder);

            foreach (var c in checks)
            {
                string shortName = ShortSpecMetricLabel(c.Metric, c.Name);
                string statusText = c.MissingData ? Loc.Get("SpecPopup.Pending")
                    : c.Passed ? Loc.Format("SpecPopup.Pass", c.MarginText)
                    : Loc.Format("SpecPopup.Fail", c.MarginText);
                string fullTip = $"{c.Name} ({c.RequirementText}) · {c.ActualText}  |  {statusText}";

                var row = BuildSpecGrid();

                var nameTb = new TextBlock
                {
                    Text = shortName,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0)
                };
                nameTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                Grid.SetColumn(nameTb, 0);
                row.Children.Add(nameTb);

                var reqTb = new TextBlock
                {
                    Text = c.RequirementText,
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 0, 12, 0)
                };
                System.Windows.Documents.Typography.SetNumeralAlignment(reqTb, FontNumeralAlignment.Tabular);
                reqTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                Grid.SetColumn(reqTb, 1);
                row.Children.Add(reqTb);

                var actTb = new TextBlock
                {
                    Text = CompactSpecActual(c),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 0, 12, 0)
                };
                System.Windows.Documents.Typography.SetNumeralAlignment(actTb, FontNumeralAlignment.Tabular);
                actTb.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
                Grid.SetColumn(actTb, 2);
                row.Children.Add(actTb);

                var stTb = new TextBlock
                {
                    Text = statusText,
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                System.Windows.Documents.Typography.SetNumeralAlignment(stTb, FontNumeralAlignment.Tabular);
                stTb.SetResourceReference(TextBlock.ForegroundProperty, c.MissingData ? "WarningTextBrush" : c.Passed ? "SuccessTextBrush" : "DangerTextBrush");
                Grid.SetColumn(stTb, 3);
                row.Children.Add(stTb);

                if (c.Passed)
                {
                    var passBox = new Border { Padding = new Thickness(6, 4, 6, 4), Child = row, ToolTip = fullTip };
                    TopSpecPopupPanel.Children.Add(passBox);
                }
                else
                {
                    var link = new Button
                    {
                        Content = row,
                        Style = (Style)FindResource("MicroIconButton"),
                        Padding = new Thickness(6, 4, 6, 4),
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        ToolTip = $"{fullTip}\n{Loc.Get("SpecPopup.LocateTip")}"
                    };
                    link.Click += (_, _) => RevealSpec(c);
                    TopSpecPopupPanel.Children.Add(link);
                }
            }
        }

        // Unified Single-Source Diagnostics: Device Overload / Compression / OOB Warnings (R2-P1-02)
        var warnStages = StageIssues(eval).ToList();
        if (warnStages.Count > 0)
        {
            var sep = new Border { Height = 1, Margin = new Thickness(0, 7, 0, 6) };
            sep.SetResourceReference(Border.BackgroundProperty, "HairlineBrush");
            TopSpecPopupPanel.Children.Add(sep);
            var wHdr = new TextBlock { Text = Loc.Format("SpecPopup.WarningsHeader", warnStages.Count), FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) };
            wHdr.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            TopSpecPopupPanel.Children.Add(wHdr);
            foreach (var st in warnStages)
            {
                bool severe = st.ArchitectureWarning != null || st.Status == LevelStatus.Overloaded || st.SfbAllDisabled;
                var item = new Border
                {
                    CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 4, 7, 4),
                    Margin = new Thickness(0, 0, 0, 4), BorderThickness = new Thickness(1), Cursor = Cursors.Hand
                };
                item.SetResourceReference(Border.BackgroundProperty, severe ? "DangerSoftBrush" : "WarningSoftBrush");
                item.SetResourceReference(Border.BorderBrushProperty, severe ? "DangerBorderBrush" : "WarningBorderBrush");
                var sp = new StackPanel();
                var nt = new TextBlock { Text = $"S{st.Index} · {st.Name}", FontSize = 11, FontWeight = FontWeights.SemiBold };
                nt.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                var rt = new TextBlock { Text = string.IsNullOrWhiteSpace(st.StatusReason) ? Loc.Get("SpecPopup.WarningFallback") : st.StatusReason, FontSize = 10, TextWrapping = TextWrapping.Wrap };
                rt.SetResourceReference(TextBlock.ForegroundProperty, severe ? "DangerTextBrush" : "WarningTextBrush");
                sp.Children.Add(nt);
                sp.Children.Add(rt);
                item.Child = sp;
                item.MouseLeftButtonUp += (_, _) => RevealStage(st, st.ArchitectureWarning != null);
                TopSpecPopupPanel.Children.Add(item);
            }
        }
        TopSpecPopup.IsOpen = true;
    }

    private void UpdateGlobalLibraryDrawerWidth()
    {
        double hostW = MainViewGrid.ActualWidth;
        if (hostW < 200) return;
        double availMax = Math.Max(hostW - 24.0, 320.0);
        double minW = Math.Min(720.0, availMax);
        double maxW = Math.Min(1100.0, availMax);
        GlobalLibraryDrawerBorder.Width = Math.Round(Math.Clamp(hostW * 0.62, minW, maxW));
    }

    private void SyncGlobalLibraryDrawerPresentation()
    {
        bool open = _app.GlobalLibraryDrawerOpen;
        TopLibDrawerBtn.Style = (Style)FindResource(open ? "ActivePillButton" : "MiniPillButton");
        if (open)
        {
            UpdateGlobalLibraryDrawerWidth();
            GlobalLibraryOverlay.Visibility = Visibility.Visible;
            if (!_wasLibDrawerOpen)
            {
                double startX = Math.Min(GlobalLibraryDrawerBorder.Width > 0 ? GlobalLibraryDrawerBorder.Width : 320.0, 320.0);
                var anim = new DoubleAnimation(startX, 0.0, new Duration(TimeSpan.FromMilliseconds(180)))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                GlobalLibraryDrawerTransform.BeginAnimation(TranslateTransform.XProperty, anim);
            }
        }
        else
        {
            GlobalLibraryDrawerTransform.BeginAnimation(TranslateTransform.XProperty, null);
            GlobalLibraryDrawerTransform.X = 0.0;
            GlobalLibraryOverlay.Visibility = Visibility.Collapsed;
        }
        _wasLibDrawerOpen = open;
    }

    private void ToggleGlobalLibDrawer_Click(object s, RoutedEventArgs e)
    {
        _app.GlobalLibraryDrawerOpen = !_app.GlobalLibraryDrawerOpen;
        RefreshShellAndActiveView();
        if (_app.GlobalLibraryDrawerOpen)
            Dispatcher.BeginInvoke(() => _libraryToolsView?.FocusSearchBox(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void CloseGlobalLibOverlay_Click(object s, MouseButtonEventArgs e)
    {
        _app.GlobalLibraryDrawerOpen = false;
        RefreshShellAndActiveView();
    }

    private void GlobalFreqUnitToggle_Click(object s, RoutedEventArgs e)
    {
        _app.GlobalFreqUnit = _app.GlobalFreqUnit == FreqDisplayUnit.Mhz ? FreqDisplayUnit.Ghz : FreqDisplayUnit.Mhz;
    }

    private void SideState_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_sidebarSyncing && SideStateCombo.SelectedIndex >= 0)
            _app.SelectState(SideStateCombo.SelectedIndex);
    }

    private void Definition_Click(object s, RoutedEventArgs e)
    {
        var dialog = new SystemSettingsDialog(_app, SystemSettingsDialog.RequirementsTab) { Owner = this };
        dialog.ShowDialog();
    }

    internal void SyncLanguageMenuChecks()
    {
        var pref = LanguageManager.Preference;
        MiLangSystem.IsChecked = pref == AppLanguagePreference.System;
        MiLangZhHans.IsChecked = pref == AppLanguagePreference.ZhHans;
        MiLangEn.IsChecked = pref == AppLanguagePreference.En;
    }

    private bool _inLanguageApply;

    internal void ApplyLanguagePreference(AppLanguagePreference preference, bool persist = true)
    {
        _inLanguageApply = true;
        try
        {
            var resolved = LanguageManager.Apply(preference, _app.Preferences, persist: persist);
            _app.RefreshForLanguageChange(resolved);
            SyncLanguageMenuChecks();
            SyncThemeMenuHeader();
            UpdatePendingBadgeUi();
            _app.SetStatus(LanguageManager.FormatLanguageSwitchStatus(preference, resolved), StatusSeverity.Success);
            RefreshShellAndActiveView();
        }
        finally
        {
            _inLanguageApply = false;
        }
    }

    private void OnLanguageChanged(UiLanguage lang)
    {
        if (_inLanguageApply) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnLanguageChanged(lang));
            return;
        }
        _app.RefreshForLanguageChange(lang);
        SyncLanguageMenuChecks();
        SyncThemeMenuHeader();
        UpdatePendingBadgeUi();
        RefreshShellAndActiveView();
    }

    private void LangSystem_Click(object s, RoutedEventArgs e) => ApplyLanguagePreference(AppLanguagePreference.System);
    private void LangZhHans_Click(object s, RoutedEventArgs e) => ApplyLanguagePreference(AppLanguagePreference.ZhHans);
    private void LangEn_Click(object s, RoutedEventArgs e) => ApplyLanguagePreference(AppLanguagePreference.En);

    public static bool DisableStartupUpdateCheckForTests { get; set; }
    private AppUpdateInfo? _pendingUpdate;
    private bool _startupUpdateCheckStarted;

    internal void SyncUpdateMenuChecks()
    {
        MiAutoCheckUpdates.IsChecked = _app.Preferences.AutoCheckUpdates;
        UpdatePendingBadgeUi();
    }

    internal void ApplyPendingUpdateInfo(AppUpdateInfo? info)
    {
        _pendingUpdate = info;
        UpdatePendingBadgeUi();
    }

    private void UpdatePendingBadgeUi()
    {
        bool show = _pendingUpdate != null
            && _pendingUpdate.IsUpdateAvailable
            && !string.Equals(_pendingUpdate.LatestVersion, _app.Preferences.SkippedUpdateVersion, StringComparison.OrdinalIgnoreCase);
        UpdateBadgeBtn.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            UpdateBadgeText.Text = AppLanguage.Pick($"新版本 v{_pendingUpdate!.LatestVersion}", $"Update v{_pendingUpdate!.LatestVersion}");
        }
    }

    private CancellationTokenSource? _startupUpdateCts;

    private void CancelStartupUpdateCheck()
    {
        try { _startupUpdateCts?.Cancel(); } catch { }
        try { _startupUpdateCts?.Dispose(); } catch { }
        _startupUpdateCts = null;
    }

    private async Task RunStartupUpdateCheckAsync()
    {
        if (_startupUpdateCheckStarted || DisableStartupUpdateCheckForTests || !_app.Preferences.AutoCheckUpdates)
            return;
        _startupUpdateCheckStarted = true;
        CancelStartupUpdateCheck();
        var cts = new CancellationTokenSource();
        _startupUpdateCts = cts;
        var ct = cts.Token;
        try
        {
            await Task.Delay(1500, ct);
            if (!IsLoaded || ct.IsCancellationRequested) return;
            var res = await AppUpdateService.CheckForUpdateAsync(ct: ct);
            if (!IsLoaded || ct.IsCancellationRequested || !res.Success || res.Update == null || !res.Update.IsUpdateAvailable) return;
            if (string.Equals(res.Update.LatestVersion, _app.Preferences.SkippedUpdateVersion, StringComparison.OrdinalIgnoreCase)) return;
            ApplyPendingUpdateInfo(res.Update);
            _app.SetStatus(AppLanguage.Pick(
                $"发现新版本 v{res.Update.LatestVersion}，点击顶栏「新版本」查看更新",
                $"New version v{res.Update.LatestVersion} available — click the top Update pill"), StatusSeverity.Info);
            RefreshShellMetaOnly();
        }
        catch { }
    }

    private void CheckUpdate_Click(object s, RoutedEventArgs e) => OpenUpdateDialog(initialUpdate: null);

    private void UpdateBadge_Click(object s, RoutedEventArgs e) => OpenUpdateDialog(initialUpdate: _pendingUpdate);

    private void OpenUpdateDialog(AppUpdateInfo? initialUpdate)
    {
        var dlg = new UpdateDialog(_app, initialUpdate) { Owner = this };
        dlg.PreferencesChanged += SyncUpdateMenuChecks;
        dlg.VersionSkipped += _ => UpdatePendingBadgeUi();
        dlg.ShowDialog();
        SyncUpdateMenuChecks();
        if (dlg.InstallingUpdateExitConfirmed)
        {
            _skipCloseDirtyPromptOnce = true;
            Application.Current?.Shutdown();
        }
    }

    private void AutoCheckUpdates_Click(object s, RoutedEventArgs e)
    {
        _app.Preferences.AutoCheckUpdates = MiAutoCheckUpdates.IsChecked;
        _app.Preferences.Save();
        _app.SetStatus(AppLanguage.Pick(
            _app.Preferences.AutoCheckUpdates ? "已开启启动时自动检查更新" : "已关闭启动时自动检查更新",
            _app.Preferences.AutoCheckUpdates ? "Enabled automatic startup update checks" : "Disabled automatic startup update checks"), StatusSeverity.Info);
        RefreshShellMetaOnly();
    }
}
