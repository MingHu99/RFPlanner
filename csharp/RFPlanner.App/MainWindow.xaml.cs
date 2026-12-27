using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.Localization;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App;

public partial class MainWindow : Window
{
    private readonly AppController _app;
    private readonly CascadeView _cascadeView;
    private readonly PlotsView _plotsView;
    private readonly DiagramView _diagramView;
    private readonly FreqWorkbenchView _freqWorkbenchView;
    private readonly SParamView _sParamView;
    private readonly PhaseNoiseView _phaseNoiseView;
    private readonly MonteCarloView _monteCarloView;
    private readonly VerificationCenterView _verifyCenterView;
    private readonly RfToolsView _rfToolsView;
    private readonly LibraryToolsView _libraryToolsView;
    private NavSection? _lastNavStyled;
    private bool? _lastSidebarCollapsed;
    private bool _sidebarSyncing = true;
    private bool _userSidebarOverride;
    private bool _wasLibDrawerOpen;

    public MainWindow() : this(new AppController()) { }

    internal MainWindow(AppController app)
    {
        InitializeComponent();
        Icon = AppIconHelper.CreateAppIcon(64);
        MicaBackdropHelper.ApplyLightMica(this);

        _app = app;
        RestoreWindowPreferences();

        _cascadeView = new CascadeView(_app, initialRefresh: false);
        _plotsView = new PlotsView(_app, initialRefresh: false);
        _diagramView = new DiagramView(_app, initialRefresh: false);
        _freqWorkbenchView = new FreqWorkbenchView(_app, initialRefresh: false);
        _sParamView = new SParamView(_app, initialRefresh: false);
        _phaseNoiseView = new PhaseNoiseView(_app, initialRefresh: false);
        _monteCarloView = new MonteCarloView(_app, initialRefresh: false);
        _verifyCenterView = new VerificationCenterView(_app, initialRefresh: false);
        _rfToolsView = new RfToolsView(_app, initialRefresh: false);
        _libraryToolsView = new LibraryToolsView(_app, initialRefresh: false);
        UiHelpers.AttachPopupToggleGuard(TopSpecPopup, TopSpecBtn);
        _libraryToolsView.CloseDrawerRequested += () =>
        {
            _app.GlobalLibraryDrawerOpen = false;
            RefreshShellAndActiveView();
        };
        GlobalLibraryHost.Children.Add(_libraryToolsView);

        _cascadeView.Visibility = Visibility.Visible;
        MainViewGrid.Children.Add(_cascadeView);

        _sidebarSyncing = false;
        _app.StateChanged += RefreshShellAndActiveView;
        _app.ShellMetaChanged += RefreshShellMetaOnly;
        RfChartCanvas.GlobalToastRequested += ShowStatusMessage;
        ThemeManager.ThemeChanged += OnThemeChanged;
        LanguageManager.LanguageChanged += OnLanguageChanged;
        SizeChanged += (_, _) =>
        {
            ApplyResponsiveSidebarCollapse();
            UpdateGlobalLibraryDrawerWidth();
        };
        Closed += (_, _) =>
        {
            CancelStartupUpdateCheck();
            _app.StateChanged -= RefreshShellAndActiveView;
            _app.ShellMetaChanged -= RefreshShellMetaOnly;
            RfChartCanvas.GlobalToastRequested -= ShowStatusMessage;
            ThemeManager.ThemeChanged -= OnThemeChanged;
            LanguageManager.LanguageChanged -= OnLanguageChanged;
        };
        SyncThemeMenuHeader();
        SyncLanguageMenuChecks();
        SyncUpdateMenuChecks();
        ContentRendered += (_, _) => _ = RunStartupUpdateCheckAsync();
        if (!string.IsNullOrWhiteSpace(App.StartupProjectFile))
        {
            string startupPath = App.StartupProjectFile;
            Loaded += (_, _) => LoadStartupProjectSafe(startupPath);
        }
        RefreshShellAndActiveView();
    }

    internal void LoadStartupProjectSafe(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        try
        {
            _app.LoadFromFile(path);
            if (_app.LastLoadWarnings.Count > 0 && IsLoaded && IsVisible)
            {
                ModernMessageDialog.Show(this,
                    Loc.Format("Dialog.S2pMissing.Body", string.Join("\n• ", _app.LastLoadWarnings)),
                    Loc.Get("Dialog.S2pPartial.Title"),
                    MessageBoxButton.OK, MessageBoxImage.Warning, primaryText: Loc.Get("Common.GotIt"));
            }
        }
        catch (Exception ex)
        {
            _app.SetStatus(Loc.Format("Status.StartupOpenFail", ex.Message), StatusSeverity.Error);
            if (IsLoaded && IsVisible)
            {
                ModernMessageDialog.Show(this,
                    Loc.Format("Dialog.StartupOpenFail.Body", path, ex.Message),
                    Loc.Get("Dialog.StartupOpenFail.Title"),
                    MessageBoxButton.OK, MessageBoxImage.Warning, primaryText: Loc.Get("Common.GotIt"));
            }
        }
    }

    private void RestoreWindowPreferences()
    {
        var p = _app.Preferences;
        var area = SystemParameters.WorkArea;
        if (area.Width > 200 && area.Width - 16.0 < MinWidth)
            MinWidth = Math.Max(640.0, Math.Floor(area.Width - 16.0));
        if (area.Height > 200 && area.Height - 16.0 < MinHeight)
            MinHeight = Math.Max(480.0, Math.Floor(area.Height - 16.0));

        double maxW = area.Width > 200 ? Math.Max(MinWidth, area.Width - 16.0) : double.PositiveInfinity;
        double maxH = area.Height > 200 ? Math.Max(MinHeight, area.Height - 16.0) : double.PositiveInfinity;

        double targetW = double.IsFinite(p.WindowWidth) && p.WindowWidth >= MinWidth ? p.WindowWidth : Width;
        double targetH = double.IsFinite(p.WindowHeight) && p.WindowHeight >= MinHeight ? p.WindowHeight : Height;
        Width = Math.Clamp(targetW, MinWidth, maxW);
        Height = Math.Clamp(targetH, MinHeight, maxH);
        if (p.WindowMaximized)
            WindowState = WindowState.Maximized;
        // Preserve explicitly saved collapsed sidebar state across startup SizeChanged.
        if (p.SidebarCollapsed)
            _userSidebarOverride = true;
    }

    private void ShowStatusMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        _app.SetStatus(message, InferSeverity(message));
        UpdateStatusBarMessage();
    }

    private static StatusSeverity InferSeverity(string message)
    {
        if (message.Contains("失败", StringComparison.Ordinal) || message.Contains("错误", StringComparison.Ordinal) || message.Contains("无效", StringComparison.Ordinal)
            || message.Contains("failed", StringComparison.OrdinalIgnoreCase) || message.Contains("error", StringComparison.OrdinalIgnoreCase) || message.Contains("invalid", StringComparison.OrdinalIgnoreCase))
            return StatusSeverity.Error;
        if (message.Contains("⚠", StringComparison.Ordinal) || message.Contains("无法", StringComparison.Ordinal) || message.Contains("缺失", StringComparison.Ordinal)
            || message.Contains("missing", StringComparison.OrdinalIgnoreCase) || message.Contains("unable", StringComparison.OrdinalIgnoreCase) || message.Contains("warning", StringComparison.OrdinalIgnoreCase))
            return StatusSeverity.Warning;
        return StatusSeverity.Success;
    }

    private void UpdateStatusBarMessage()
    {
        if (!string.IsNullOrWhiteSpace(_app.StatusMessage))
        {
            StatusBarMsgText.Text = _app.StatusMessage;
            var sev = _app.StatusMessageSeverity == StatusSeverity.Info
                ? InferSeverity(_app.StatusMessage)
                : _app.StatusMessageSeverity;
            string dotKey = sev switch
            {
                StatusSeverity.Error => "DangerBrush",
                StatusSeverity.Warning => "WarningBrush",
                _ => "SuccessBrush"
            };
            StatusBarDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, dotKey);
        }
        else
        {
            StatusBarMsgText.Text = Loc.Get("Status.Ready");
            StatusBarDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "SuccessBrush");
        }
    }

    private void RefreshShellMetaOnly()
    {
        HeaderProjectTitle.Text = _app.Project.Config.Name;
        HeaderProjectTitle.ToolTip = _app.Project.Config.Name;
        DirtyBadge.Visibility = _app.IsDirty ? Visibility.Visible : Visibility.Collapsed;
        bool drawerOpen = _app.GlobalLibraryDrawerOpen;
        bool inCustomDiag = _app.ActiveNav == NavSection.Diagram && _app.DiagramMode == DiagramViewMode.CustomEditor;
        UndoBtn.IsEnabled = !drawerOpen && (inCustomDiag ? (_diagramView.CanCustomUndo || _app.CanUndo) : _app.CanUndo);
        RedoBtn.IsEnabled = !drawerOpen && (inCustomDiag ? (_diagramView.CanCustomRedo || _app.CanRedo) : _app.CanRedo);
        Title = $"RFPlanner — {_app.Project.Config.Name}{(_app.IsDirty ? " *" : "")}";
        UpdateStatusBarMessage();
    }

    private void SyncThemeMenuHeader()
    {
        MiThemeToggle.Header = ThemeManager.IsDark
            ? Loc.Get("Menu.Theme.SwitchToLight")
            : Loc.Get("Menu.Theme.SwitchToDark");
        if (TopThemeIcon != null)
            TopThemeIcon.Icon = ThemeManager.IsDark ? LucideIconKind.Sun : LucideIconKind.Moon;
    }

    private void ThemeToggle_Click(object sender, RoutedEventArgs e) => ThemeManager.Toggle();

    private void OnThemeChanged(AppThemeMode _) => SyncThemeMenuHeader();

    private void ShowOnlyView(UIElement activeView)
    {
        if (!MainViewGrid.Children.Contains(activeView))
            MainViewGrid.Children.Add(activeView);
        foreach (UIElement child in MainViewGrid.Children)
            child.Visibility = ReferenceEquals(child, activeView) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshShellAndActiveView()
    {
        var eval = _app.GetCachedEval();
        var sum = eval.Summary;

        // Sidebar collapse state (only touch layout when changed!)
        if (_lastSidebarCollapsed != _app.SidebarCollapsed)
        {
            _lastSidebarCollapsed = _app.SidebarCollapsed;
            SidebarCol.Width = new GridLength(_app.SidebarCollapsed ? 58 : 228);
            var vis = _app.SidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
            BrandTextPanel.Visibility = vis;
            NavGroupPlanLbl.Visibility = vis;
            NavGroupVerifyLbl.Visibility = vis; NavGroupDeliverLbl.Visibility = vis;
            LblCascade.Visibility = vis; LblPlots.Visibility = vis; LblDiagram.Visibility = vis;
            LblFreqPlan.Visibility = vis; LblSParam.Visibility = vis; LblPn.Visibility = vis;
            LblMc.Visibility = vis; LblVerify.Visibility = vis; LblTools.Visibility = vis;
            SidebarSystemScroll.Visibility = vis;
            SidebarMiniSummary.Visibility = _app.SidebarCollapsed ? Visibility.Visible : Visibility.Collapsed;
        }

        // Redirect legacy LibraryAndTools nav to Global Drawer
        if (_app.ActiveNav == NavSection.LibraryAndTools)
        {
            _app.GlobalLibraryDrawerOpen = true;
            _app.ActiveNav = NavSection.Cascade;
        }
        // Redirect legacy FreqSpur nav cleanly into unified FreqWorkbenchView (focused on spur spectrum)
        if (_app.ActiveNav == NavSection.FreqSpur)
        {
            _app.ActiveNav = NavSection.FreqPlan;
            if (_app.SpurChartViewMode == SpurChartMode.FreqMap)
                _app.SpurChartViewMode = SpurChartMode.Spectrum;
        }

        // Active nav styling (7 pure workflow nav items)
        if (_lastNavStyled != _app.ActiveNav)
        {
            _lastNavStyled = _app.ActiveNav;
            void StyleNav(Button btn, NavSection sec) =>
                btn.Style = (Style)FindResource(_app.ActiveNav == sec ? "NavButtonActive" : "NavButton");

            StyleNav(NavCascadeBtn, NavSection.Cascade);
            StyleNav(NavPlotsBtn, NavSection.Plots);
            StyleNav(NavDiagramBtn, NavSection.Diagram);
            StyleNav(NavFreqPlanBtn, NavSection.FreqPlan);
            StyleNav(NavSParamBtn, NavSection.SParam);
            StyleNav(NavPnBtn, NavSection.PhaseNoise);
            StyleNav(NavMcBtn, NavSection.MonteCarlo);
            StyleNav(NavVerifyBtn, NavSection.VerifyCenter);
            StyleNav(NavToolsBtn, NavSection.RfTools);
        }

        SyncGlobalLibraryDrawerPresentation();
        if (_app.GlobalLibraryDrawerOpen)
            _libraryToolsView.Refresh();

        // Sync live sidebar System Conditions + Top Spec Bus + Persistent Status Bar
        SyncSidebarSystemPanel(eval);
        UpdateSpecBusAndStatusBar(eval);

        // Mount once & toggle Visibility (zero visual-tree teardown lag)
        switch (_app.ActiveNav)
        {
            case NavSection.Cascade:
                ShowOnlyView(_cascadeView);
                _cascadeView.Refresh();
                break;
            case NavSection.Plots:
                ShowOnlyView(_plotsView);
                _plotsView.Refresh();
                break;
            case NavSection.Diagram:
                ShowOnlyView(_diagramView);
                _diagramView.Refresh();
                break;
            case NavSection.FreqPlan:
            case NavSection.FreqSpur:
                ShowOnlyView(_freqWorkbenchView);
                _freqWorkbenchView.Refresh();
                break;
            case NavSection.SParam:
                ShowOnlyView(_sParamView);
                _sParamView.Refresh();
                break;
            case NavSection.PhaseNoise:
                ShowOnlyView(_phaseNoiseView);
                _phaseNoiseView.Refresh();
                break;
            case NavSection.MonteCarlo:
                ShowOnlyView(_monteCarloView);
                _monteCarloView.Refresh();
                break;
            case NavSection.VerifyCenter:
                ShowOnlyView(_verifyCenterView);
                _verifyCenterView.Refresh();
                break;
            case NavSection.RfTools:
                ShowOnlyView(_rfToolsView);
                _rfToolsView.Refresh();
                break;
            case NavSection.LibraryAndTools:
                ShowOnlyView(_libraryToolsView);
                _libraryToolsView.Refresh();
                break;
        }

        // Refresh shell meta AFTER active view refresh so DiagramView's freshly reset custom undo/redo stacks
        // immediately update the top-bar Undo/Redo buttons.
        RefreshShellMetaOnly();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (Keyboard.FocusedElement is TextBox sideBox && _sideDrafts.ContainsKey(sideBox)
            && (key is Key.Enter or Key.Escape || (key == Key.S && mods.HasFlag(ModifierKeys.Control))))
        {
            FinishSideEdit(sideBox, cancel: key == Key.Escape);
            if (key != Key.S)
            {
                e.Handled = true;
                return;
            }
        }
        bool ctrl = (mods & ModifierKeys.Control) != 0;
        bool alt = (mods & ModifierKeys.Alt) != 0;
        bool shift = (mods & ModifierKeys.Shift) != 0;

        if (key == Key.Escape && _app.GlobalLibraryDrawerOpen)
        {
            if (!_libraryToolsView.HandleEscapeKey())
            {
                _app.GlobalLibraryDrawerOpen = false;
                RefreshShellAndActiveView();
            }
            e.Handled = true;
            return;
        }

        if (_app.ActiveNav == NavSection.Diagram && _diagramView?.HasActiveCustomDiagramTransientOp == true)
            return;

        if (ctrl && !alt && shift && key == Key.S)
        {
            SaveAsProject();
            e.Handled = true;
            return;
        }
        if (ctrl && !alt && !shift && key == Key.S)
        {
            QuickSave();
            e.Handled = true;
            return;
        }
        if (ctrl && !alt && !shift && key == Key.O)
        {
            OpenProject_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        if (!ctrl && !alt && !shift && key == Key.F1)
        {
            Shortcuts_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        if (ctrl && !alt && !shift && key == Key.L)
        {
            ToggleGlobalLibDrawer_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        if (ctrl && !alt && shift && key == Key.N)
        {
            OpenTemplateGallery();
            e.Handled = true;
            return;
        }
        if (ctrl && !alt && !shift && key == Key.N)
        {
            LoadPresetWithGuard(AppController.RequirementsPreset);
            e.Handled = true;
            return;
        }

        // Ctrl+1..7 instant workflow navigation
        if (ctrl && !alt && !shift)
        {
            NavSection? jump = key switch
            {
                Key.D1 or Key.NumPad1 => NavSection.FreqPlan,
                Key.D2 or Key.NumPad2 => NavSection.Cascade,
                Key.D3 or Key.NumPad3 => NavSection.Plots,
                Key.D4 or Key.NumPad4 => NavSection.SParam,
                Key.D5 or Key.NumPad5 => NavSection.PhaseNoise,
                Key.D6 or Key.NumPad6 => NavSection.MonteCarlo,
                Key.D7 or Key.NumPad7 => NavSection.Diagram,
                Key.D8 or Key.NumPad8 => NavSection.RfTools,
                _ => null
            };
            if (jump.HasValue)
            {
                UiHelpers.CommitFocusedUiEdits(this);
                _app.GlobalLibraryDrawerOpen = false;
                _app.ActiveNav = jump.Value;
                _app.Notify();
                e.Handled = true;
                return;
            }
        }

        if (_app.GlobalLibraryDrawerOpen) return;

        bool focusedSupportsNativeUndo = Keyboard.FocusedElement is TextBoxBase tbUndo && tbUndo.IsUndoEnabled;
        if (!focusedSupportsNativeUndo)
        {
            if (ctrl && !alt && shift && key == Key.Z)
            {
                bool preferChain = IsFocusInSidebar();
                UiHelpers.CommitFocusedUiEdits(this);
                DispatchRedo(preferChain);
                e.Handled = true;
                return;
            }
            if (ctrl && !alt && !shift && key == Key.Y)
            {
                bool preferChain = IsFocusInSidebar();
                UiHelpers.CommitFocusedUiEdits(this);
                DispatchRedo(preferChain);
                e.Handled = true;
                return;
            }
            if (ctrl && !alt && !shift && key == Key.Z)
            {
                bool preferChain = IsFocusInSidebar();
                UiHelpers.CommitFocusedUiEdits(this);
                DispatchUndo(preferChain);
                e.Handled = true;
                return;
            }
        }

        if (Keyboard.FocusedElement is TextBoxBase or PasswordBox) return;

        if (ctrl && !alt && !shift && key == Key.B)
        {
            _userSidebarOverride = true;
            _app.SidebarCollapsed = !_app.SidebarCollapsed;
            _app.Notify();
            e.Handled = true;
            return;
        }

        if (_app.ActiveNav != NavSection.Cascade) return;

        bool focusedInteractive = Keyboard.FocusedElement is ButtonBase or ComboBox or ComboBoxItem or MenuItem or Slider;
        bool inDataGrid = IsInsideVisualAncestor<DataGrid>(Keyboard.FocusedElement as DependencyObject);
        bool inCompareMode = _app.ShowStateCompare;
        if (!ctrl && !alt && !shift && !inDataGrid && !inCompareMode && (key == Key.F2 || (key == Key.Enter && !focusedInteractive)))
        {
            if (_app.SelectedStageIndex >= 0 && _app.SelectedStageIndex < _app.Project.Stages.Count)
            {
                StageEditorDialog.ShowSteppable(_app, _app.SelectedStageIndex, this);
                e.Handled = true;
            }
        }
        else if (!ctrl && !alt && !shift && !inCompareMode && key == Key.Space && !focusedInteractive)
        {
            if (_app.SelectedStageIndex >= 0 && _app.SelectedStageIndex < _app.Project.Stages.Count)
            {
                _app.ToggleBypassAt(_app.SelectedStageIndex);
                e.Handled = true;
            }
        }
        else if (!ctrl && !alt && !shift && !inCompareMode && !focusedInteractive && key == Key.Delete)
        {
            _app.DeleteStageAt(_app.SelectedStageIndex);
            e.Handled = true;
        }
        else if (ctrl && !alt && !shift && !inCompareMode && !focusedInteractive && key == Key.D)
        {
            _app.DuplicateSelectedStage();
            e.Handled = true;
        }
        else if (alt && !ctrl && !shift && !inCompareMode && (key == Key.Left || key == Key.Up))
        {
            _app.MoveStage(_app.SelectedStageIndex, _app.SelectedStageIndex - 1);
            e.Handled = true;
        }
        else if (alt && !ctrl && !shift && !inCompareMode && (key == Key.Right || key == Key.Down))
        {
            _app.MoveStage(_app.SelectedStageIndex, _app.SelectedStageIndex + 1);
            e.Handled = true;
        }
        else if (!ctrl && !alt && !shift && !inDataGrid && !focusedInteractive && (key == Key.Left || key == Key.Up))
        {
            if (_app.SelectedStageIndex > 0) _app.SelectStage(_app.SelectedStageIndex - 1);
            e.Handled = true;
        }
        else if (!ctrl && !alt && !shift && !inDataGrid && !focusedInteractive && (key == Key.Right || key == Key.Down))
        {
            if (_app.SelectedStageIndex + 1 < _app.Project.Stages.Count) _app.SelectStage(_app.SelectedStageIndex + 1);
            e.Handled = true;
        }
    }

    private static bool IsInsideVisualAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T) return true;
            current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return false;
    }

    private bool QuickSave()
    {
        UiHelpers.CommitFocusedUiEdits(this);
        if (!string.IsNullOrEmpty(_app.CurrentFilePath))
        {
            try
            {
                _app.SaveToFile(_app.CurrentFilePath);
                return true;
            }
            catch (Exception ex)
            {
                _app.StatusMessage = Loc.Format("Status.SaveFailed", ex.Message);
                _app.Notify();
                return false;
            }
        }
        return SaveAsProject();
    }

    private bool SaveAsProject()
    {
        UiHelpers.CommitFocusedUiEdits(this);
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ProjectsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}.rfp.json",
            Filter = Loc.Get("FileFilter.Project")
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                _app.SaveToFile(dlg.FileName);
                return true;
            }
            catch (Exception ex)
            {
                _app.StatusMessage = Loc.Format("Status.SaveFailed", ex.Message);
                _app.Notify();
                return false;
            }
        }
        return false;
    }

    private bool ConfirmDiscardChanges()
    {
        UiHelpers.CommitFocusedUiEdits(this);
        if (!_app.IsDirty) return true;
        var res = ModernMessageDialog.Show(
            this,
            Loc.Format("Dialog.Unsaved.Message", _app.Project.Config.Name),
            Loc.Get("Dialog.Unsaved.Title"),
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question,
            primaryText: Loc.Get("Common.Save"),
            secondaryText: Loc.Get("Common.DontSave"),
            cancelText: Loc.Get("Common.Cancel"));
        if (res == MessageBoxResult.Cancel) return false;
        if (res == MessageBoxResult.Yes) return QuickSave();
        return true;
    }

    private bool _skipCloseDirtyPromptOnce;

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_skipCloseDirtyPromptOnce && !ConfirmDiscardChanges())
        {
            e.Cancel = true;
            return;
        }
        _skipCloseDirtyPromptOnce = false;
        var prefs = _app.Preferences;
        _app.CapturePreferencesTo(prefs);
        prefs.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            prefs.WindowWidth = ActualWidth > MinWidth ? ActualWidth : Width;
            prefs.WindowHeight = ActualHeight > MinHeight ? ActualHeight : Height;
        }
        else if (RestoreBounds.Width >= MinWidth && RestoreBounds.Height >= MinHeight)
        {
            prefs.WindowWidth = RestoreBounds.Width;
            prefs.WindowHeight = RestoreBounds.Height;
        }
        prefs.Save();
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        if ((sender as FrameworkElement)?.Tag is string tag && Enum.TryParse<NavSection>(tag, out var sec))
        {
            _app.GlobalLibraryDrawerOpen = false;
            _app.ActiveNav = sec;
            _app.Notify();
        }
    }

    private void LoadPresetWithGuard(int idx)
    {
        if (!ConfirmDiscardChanges()) return;
        _app.LoadPreset(idx);
    }

    private void Shortcuts_Click(object s, RoutedEventArgs e)
    {
        var dlg = new ShortcutsDialog { Owner = this };
        dlg.ShowDialog();
    }

    private void TemplateGallery_Click(object s, RoutedEventArgs e) => OpenTemplateGallery();

    private void OpenTemplateGallery()
    {
        var dlg = new TemplateGalleryDialog(_app.ActivePresetIndex) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.ChosenPresetIndex.HasValue)
            LoadPresetWithGuard(dlg.ChosenPresetIndex.Value);
    }

    private void PresetRx2_Click(object s, RoutedEventArgs e) => LoadPresetWithGuard(0);
    private void PresetTx2_Click(object s, RoutedEventArgs e) => LoadPresetWithGuard(1);
    private void PresetLnaFe_Click(object s, RoutedEventArgs e) => LoadPresetWithGuard(2);
    private void PresetBlank_Click(object s, RoutedEventArgs e) => LoadPresetWithGuard(AppController.RequirementsPreset);
    private void PresetAmplifier_Click(object s, RoutedEventArgs e) => LoadPresetWithGuard(3);
    private bool IsFocusInSidebar()
    {
        if (Keyboard.FocusedElement is not DependencyObject cur) return false;
        while (cur != null)
        {
            if (ReferenceEquals(cur, SidebarSystemScroll)) return true;
            cur = VisualTreeHelper.GetParent(cur) ?? LogicalTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void DispatchUndo(bool preferChain)
    {
        bool inCustomDiagram = _app.ActiveNav == NavSection.Diagram && _app.DiagramMode == DiagramViewMode.CustomEditor;
        if (inCustomDiagram && !preferChain && _diagramView.CanCustomUndo
            && (!_app.CanUndo || _diagramView.TopCustomUndoSeq >= _app.TopChainUndoSeq))
        {
            _diagramView.TryCustomUndo();
            return;
        }
        if (_app.CanUndo)
        {
            _app.Undo();
            return;
        }
        if (inCustomDiagram)
            _diagramView.TryCustomUndo();
    }

    private void DispatchRedo(bool preferChain)
    {
        bool inCustomDiagram = _app.ActiveNav == NavSection.Diagram && _app.DiagramMode == DiagramViewMode.CustomEditor;
        if (inCustomDiagram && !preferChain && _diagramView.CanCustomRedo
            && (!_app.CanRedo || _diagramView.TopCustomRedoSeq >= _app.TopChainRedoSeq))
        {
            _diagramView.TryCustomRedo();
            return;
        }
        if (_app.CanRedo)
        {
            _app.Redo();
            return;
        }
        if (inCustomDiagram)
            _diagramView.TryCustomRedo();
    }

    private void Undo_Click(object s, RoutedEventArgs e)
    {
        if (_app.GlobalLibraryDrawerOpen) return;
        bool preferChain = IsFocusInSidebar();
        UiHelpers.CommitFocusedUiEdits(this);
        DispatchUndo(preferChain);
    }

    private void Redo_Click(object s, RoutedEventArgs e)
    {
        if (_app.GlobalLibraryDrawerOpen) return;
        bool preferChain = IsFocusInSidebar();
        UiHelpers.CommitFocusedUiEdits(this);
        DispatchRedo(preferChain);
    }
    private void SaveProject_Click(object s, RoutedEventArgs e) => QuickSave();
    private void SaveAsProject_Click(object s, RoutedEventArgs e) => SaveAsProject();

    private void OpenProjectPath(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        if (!File.Exists(filePath))
        {
            _app.Preferences.RecentFiles.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
            _app.Preferences.Save();
            _app.SetStatus(Loc.Format("Status.RecentMissing", Path.GetFileName(filePath)), StatusSeverity.Warning);
            _app.NotifyShellMeta();
            return;
        }
        if (!ConfirmDiscardChanges()) return;
        try
        {
            _app.LoadFromFile(filePath);
            if (_app.LastLoadWarnings.Count > 0)
            {
                ModernMessageDialog.Show(
                    this,
                    Loc.Format("Dialog.S2pMissing.Body", string.Join("\n• ", _app.LastLoadWarnings)),
                    Loc.Get("Dialog.S2pMissing.Title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning,
                    primaryText: Loc.Get("Common.GotIt"));
            }
        }
        catch (Exception ex) { _app.SetStatus(Loc.Format("Status.OpenFailed", ex.Message), StatusSeverity.Error); _app.Notify(); }
    }

    private void OpenProject_Click(object s, RoutedEventArgs e)
    {
        if (!ConfirmDiscardChanges()) return;
        var dlg = new OpenFileDialog
        {
            InitialDirectory = WorkspacePaths.ProjectsDir(),
            Filter = Loc.Get("FileFilter.Project")
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                _app.LoadFromFile(dlg.FileName);
                if (_app.LastLoadWarnings.Count > 0)
                {
                    ModernMessageDialog.Show(
                        this,
                        Loc.Format("Dialog.S2pMissing.Body", string.Join("\n• ", _app.LastLoadWarnings)),
                        Loc.Get("Dialog.S2pMissing.Title"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning,
                        primaryText: Loc.Get("Common.GotIt"));
                }
            }
            catch (Exception ex) { _app.SetStatus(Loc.Format("Status.OpenFailed", ex.Message), StatusSeverity.Error); _app.Notify(); }
        }
    }

    private void TopExportMenu_Click(object s, RoutedEventArgs e)
    {
        if (TopExportBtn.ContextMenu != null)
        {
            TopExportBtn.ContextMenu.PlacementTarget = TopExportBtn;
            TopExportBtn.ContextMenu.Placement = PlacementMode.Bottom;
            TopExportBtn.ContextMenu.IsOpen = true;
        }
    }

    private static byte[] RenderDiagramPngBytes(ChainProject project, EvaluationResult eval, bool detailed)
    {
        var bmp = DiagramCanvas.RenderToBitmap(project, eval, detailed, 2.0);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    private async void ExportWord_Click(object s, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}_proposal.docx",
            Filter = Loc.Get("FileFilter.Word")
        };
        if (dlg.ShowDialog() == true)
        {
            TopExportBtn.IsEnabled = false;
            try
            {
                var eval = _app.GetCachedEval();
                byte[] briefPng = RenderDiagramPngBytes(_app.Project, eval, detailed: false);
                byte[] detailedPng = RenderDiagramPngBytes(_app.Project, eval, detailed: true);
                byte[]? customPng = (_app.Project.CustomDiagram?.Nodes.Count ?? 0) > 0
                    ? CustomDiagramCanvas.RenderToPngBytes(_app.Project.CustomDiagram!, scale: 2.0)
                    : null;
                var projSnap = _app.Project.Clone();
                var s2pSnap = new Dictionary<string, Touchstone2Port>(_app.S2pMap, StringComparer.Ordinal);
                var mcSnap = _app.McConfig.Clone();
                var pnSnap = (_app.Project.PhaseNoiseProfiles ?? []).Select(p => p.Clone()).ToList();
                var reusableMc = _app.GetReusableMonteCarloForReport();
                int spurOrd = _app.SpurMaxOrder;
                string outPath = dlg.FileName;
                _app.SetStatus(AppLanguage.Pick("正在生成 Word 报告…", "Generating Word report…"), StatusSeverity.Info);
                _app.NotifyShellMeta();
                await Task.Run(() => WordReportExporter.ExportProposalDocx(
                    outPath, projSnap, eval, s2pSnap, mcSnap, pnSnap,
                    briefPng, detailedPng, customPng, spurMaxOrderOverride: spurOrd, precomputedMc: reusableMc));
                if (IsLoaded)
                {
                    _app.StatusMessage = Loc.Format("Status.ExportWordOk", Path.GetFileName(outPath));
                    _app.NotifyShellMeta();
                }
            }
            catch (Exception ex)
            {
                if (IsLoaded)
                {
                    _app.StatusMessage = Loc.Format("Status.ExportWordFail", ex.Message);
                    _app.NotifyShellMeta();
                }
            }
            finally
            {
                if (IsLoaded) TopExportBtn.IsEnabled = true;
            }
        }
    }

    private void ExportExcel_Click(object s, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}_link_budget.xlsx",
            Filter = Loc.Get("FileFilter.Excel")
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                ExcelExporter.ExportWorkbookXlsx(dlg.FileName, _app.Project, _app.GetCachedEval(), _app.S2pMap, spurMaxOrderOverride: _app.SpurMaxOrder);
                _app.StatusMessage = Loc.Format("Status.ExportExcelOk", Path.GetFileName(dlg.FileName));
                _app.Notify();
            }
            catch (Exception ex)
            {
                _app.StatusMessage = Loc.Format("Status.ExportExcelFail", ex.Message);
                _app.Notify();
            }
        }
    }

    private async void ExportReport_Click(object s, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}_review_report.html",
            Filter = Loc.Get("FileFilter.Html")
        };
        if (dlg.ShowDialog() == true)
        {
            TopExportBtn.IsEnabled = false;
            try
            {
                var eval = _app.GetCachedEval();
                var projSnap = _app.Project.Clone();
                var s2pSnap = new Dictionary<string, Touchstone2Port>(_app.S2pMap, StringComparer.Ordinal);
                var mcSnap = _app.McConfig.Clone();
                var pnSnap = (_app.Project.PhaseNoiseProfiles ?? []).Select(p => p.Clone()).ToList();
                var reusableMc = _app.GetReusableMonteCarloForReport();
                int spurOrd = _app.SpurMaxOrder;
                string outPath = dlg.FileName;
                _app.SetStatus(AppLanguage.Pick("正在生成 HTML 报告…", "Generating HTML report…"), StatusSeverity.Info);
                _app.NotifyShellMeta();
                await Task.Run(() => ReportExporter.ExportReviewReportHtml(
                    outPath, projSnap, eval, s2pSnap, mcSnap, pnSnap,
                    spurMaxOrderOverride: spurOrd, precomputedMc: reusableMc));
                if (IsLoaded)
                {
                    _app.StatusMessage = Loc.Format("Status.ExportHtmlOk", Path.GetFileName(outPath));
                    _app.NotifyShellMeta();
                }
            }
            catch (Exception ex)
            {
                if (IsLoaded)
                {
                    _app.StatusMessage = Loc.Format("Status.ExportHtmlFail", ex.Message);
                    _app.NotifyShellMeta();
                }
            }
            finally
            {
                if (IsLoaded) TopExportBtn.IsEnabled = true;
            }
        }
    }

    private void ExportCsv_Click(object s, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}_cascade.csv",
            Filter = Loc.Get("FileFilter.Csv")
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                ProjectStorage.ExportCascadeCsv(dlg.FileName, _app.Project, _app.GetCachedEval());
                _app.StatusMessage = Loc.Format("Status.ExportCsvOk", Path.GetFileName(dlg.FileName));
                _app.Notify();
            }
            catch (Exception ex)
            {
                _app.StatusMessage = Loc.Format("Status.ExportCsvFail", ex.Message);
                _app.Notify();
            }
        }
    }
}
