using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class CascadeView : UserControl
{
    private readonly AppController _app;
    private bool _syncing = true;
    private bool _syncingSelection;
    private Point _dragStart;
    private int _dragSourceStageIdx = -1;
    private (StageKind Kind, FilterType? Filter)? _dragNewItem;

    private ulong _lastStateCompareRev;
    private UiLanguage _lastLang = AppLanguage.Current;
    private string _lastCardStructureSig = "";
    private string _lastFirstStageId = "";
    private readonly List<StageCardHandle> _cardHandles = new();
    private readonly List<(Border Tile, Controls.RfSymbolIcon Icon, TextBlock Label)> _dockTiles = new();
    private Controls.ChainConnectorOverlay? _connectorOverlay;
    private StageCardHandle? _dragHoveredHandle;
    private ulong _lastGridRev;
    private int _refreshRenderSeq;
    private bool _compactKpiRibbon;
    private bool _compactDockTiles;
    private bool _inspectorVisible = true;
    private bool _summaryTwoCol;
    private readonly ObservableCollection<CascadeRowVm> _gridRows = new();

    internal sealed class StateCompareRowVm
    {
        public int StateIndex { get; init; }
        public string Name { get; init; } = "";
        public string Pin { get; init; } = "";
        public string Freq { get; init; } = "";
        public string Temp { get; init; } = "";
        public string Gain { get; init; } = "";
        public string Nf { get; init; } = "";
        public string Iip3 { get; init; } = "";
        public string Op1 { get; init; } = "";
        public string Pout { get; init; } = "";
        public string Sens { get; init; } = "";
        public double SortPin { get; init; }
        public double SortFreq { get; init; }
        public double SortTemp { get; init; }
        public double SortGain { get; init; }
        public double SortNf { get; init; }
        public double SortIip3 { get; init; }
        public double SortOp1 { get; init; }
        public double SortPout { get; init; }
        public double SortSens { get; init; }
    }

    public CascadeView(AppController app, bool initialRefresh = true)
    {
        _app = app;
        InitializeComponent();

        GridPanoramic.ItemsSource = new System.Windows.Data.ListCollectionView(_gridRows);
        InitDetailColumnSelector();

        double savedTop = _app.Preferences.CascadeTopHeight;
        if (double.IsFinite(savedTop) && savedTop >= 140 && savedTop <= 580)
            ChainPanelRow.Height = new GridLength(savedTop);

        SizeChanged += (_, _) => OnCascadeSizeChanged();
        _syncing = false;
        BuildComponentDock();
        if (initialRefresh) Refresh();
    }

    private void OnCascadeSizeChanged()
    {
        ClampChainSplitterBounds();
        UpdateResponsiveDockTiles();
        UpdateResponsiveSummaryColumns();
        bool wantCompactKpi = ActualHeight > 120 && ActualHeight < 640;
        if (wantCompactKpi != _compactKpiRibbon)
        {
            _compactKpiRibbon = wantCompactKpi;
            _lastRibbonRev = 0;
            var eval = _app.GetCachedEval();
            ulong langMask = IsEnglish ? 0x5A5A5A5A5A5A5A5AUL : 0UL;
            RefreshTopKpiRibbon(eval, _app.EvaluateCurrentSpecs(eval), _app.ProjectRev ^ (_app.S2pRev * 0x9E3779B97F4A7C15UL) ^ langMask);
        }
    }

    private void ClampChainSplitterBounds()
    {
        if (ActualHeight <= 300) return;
        // R2-P0-01: Proportional clamping on short windows guarantees bottom workbench gets >= 55% height
        double safeMax = ActualHeight < 680
            ? Math.Clamp(ActualHeight * 0.42, 130.0, 340.0)
            : Math.Clamp(ActualHeight - 250.0, 160.0, 560.0);
        ChainPanelRow.MaxHeight = safeMax;
        if (ChainPanelRow.Height.IsAbsolute && ChainPanelRow.Height.Value > safeMax)
            ChainPanelRow.Height = new GridLength(safeMax);
    }

    private void UpdateResponsiveDockTiles()
    {
        double winW = Window.GetWindow(this)?.ActualWidth ?? ActualWidth;
        bool wantCompact = (winW > 100 && winW < 1180) || (ActualWidth > 100 && ActualWidth < 940);
        if (wantCompact == _compactDockTiles && _dockTiles.Count > 0) return;
        _compactDockTiles = wantCompact;
        foreach (var (tile, icon, lbl) in _dockTiles)
        {
            tile.Width = wantCompact ? 36 : 54;
            tile.MinHeight = wantCompact ? 30 : 46;
            tile.Padding = wantCompact ? new Thickness(1, 3, 1, 3) : new Thickness(3, 4, 3, 3);
            icon.Width = wantCompact ? 30 : 34;
            icon.Height = wantCompact ? 20 : 22;
            lbl.Visibility = wantCompact ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void UpdateResponsiveSummaryColumns()
    {
        double leftW = ActualWidth - (_inspectorVisible ? 228 : 0) - 28;
        bool wantTwo = leftW > 100 && leftW < 640;
        if (wantTwo == _summaryTwoCol) return;
        _summaryTwoCol = wantTwo;
        if (wantTwo)
        {
            SummaryCol2Def.Width = new GridLength(0);
            Grid.SetRow(SummaryCol2Border, 1);
            Grid.SetColumn(SummaryCol2Border, 0);
            Grid.SetColumnSpan(SummaryCol2Border, 2);
            SummaryCol2Border.BorderThickness = new Thickness(0, 1, 0, 0);
        }
        else
        {
            SummaryCol2Def.Width = new GridLength(1, GridUnitType.Star);
            Grid.SetRow(SummaryCol2Border, 0);
            Grid.SetColumn(SummaryCol2Border, 2);
            Grid.SetColumnSpan(SummaryCol2Border, 1);
            SummaryCol2Border.BorderThickness = new Thickness(1, 0, 0, 0);
        }
    }

    private void ToggleInspector_Click(object s, RoutedEventArgs e)
    {
        _inspectorVisible = !_inspectorVisible;
        InspectorCol.Width = _inspectorVisible ? new GridLength(228) : new GridLength(0);
        InspectorHostBorder.Visibility = _inspectorVisible ? Visibility.Visible : Visibility.Collapsed;
        InspectorToggleBtn.Style = (Style)FindResource(_inspectorVisible ? "CompactActivePillButton" : "CompactPillButton");
        UpdateResponsiveSummaryColumns();
    }

    private static string BuildNfBreakdownTooltip(EvaluationResult eval)
    {
        var sum = eval.Summary;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(Pick(
            $"当前状态「{sum.ActiveStateName}」级联总 NF = {sum.TotalNfDb:F2} dB",
            $"State \"{sum.ActiveStateName}\" Cascade NF = {sum.TotalNfDb:F2} dB"));
        var top = eval.Stages
            .Where(st => !st.Bypassed && st.NfContributionPct > 0.5)
            .OrderByDescending(st => st.NfContributionPct)
            .Take(3)
            .ToList();
        if (top.Count > 0)
        {
            sb.AppendLine(Pick("主导噪声系数贡献级（Friis 级联）：", "Dominant NF Contributors (Friis Cascade):"));
            foreach (var st in top)
                sb.AppendLine(Pick(
                    $"• S{st.Index} {st.Name} ({st.PartNumber})：占比 {st.NfContributionPct:F1}%（+{st.NfContributionDb:F2} dB）",
                    $"• S{st.Index} {st.Name} ({st.PartNumber}): {st.NfContributionPct:F1}% (+{st.NfContributionDb:F2} dB)"));
        }
        double totalAttenDb = eval.Stages
            .Where(st => !st.Bypassed && st.Kind == StageKind.Attenuator && st.StageGainDb < 0.0)
            .Sum(st => -st.StageGainDb);
        if (totalAttenDb >= 15.0)
            sb.Append(Pick(
                $"注：当前状态衰减器总衰减 {totalAttenDb:F1} dB，前级净增益降低会使后级噪声按 Friis 公式放大。",
                $"Note: Total attenuation is {totalAttenDb:F1} dB; lower front-end net gain amplifies downstream noise per Friis."));
        return sb.ToString().TrimEnd();
    }

    private bool _stateCompareShowDelta;

    private void OpenStageEditor(int stageIdx)
    {
        if (stageIdx < 0 || stageIdx >= _app.Project.Stages.Count) return;
        StageEditorDialog.ShowSteppable(_app, stageIdx, Window.GetWindow(this));
    }

    private static T? FindVisualAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match) return match;
            current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    public void Refresh()
    {
        int refreshToken = ++_refreshRenderSeq;
        var eval = _app.GetCachedEval();
        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;

        var specs = _app.EvaluateCurrentSpecs(eval);

        // 1. Folded Operating State Dropdown Label + Multi-State Comparison (D4)
        ActiveStateLabel.Text = sum.ActiveStateName;
        var compactActStyle = (Style)FindResource("CompactActivePillButton");
        var compactNormStyle = (Style)FindResource("CompactPillButton");
        var miniPillStyle = (Style)FindResource("MiniPillButton");

        // V1.3.0 Live Design Baseline Diff Pill & Button state (skip EVM recompute since pill displays Gain/NF/IP3 only)
        var baseDelta = _app.GetBaselineDelta(includeEvm: false);
        PinBaselineBtn.Content = baseDelta != null ? Loc.Get("Cascade.ClearBaseline") : Loc.Get("Cascade.PinBaseline");
        PinBaselineBtn.Style = baseDelta != null ? compactActStyle : compactNormStyle;
        if (baseDelta != null)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string ipD = baseDelta.DeltaIip3Db.HasValue
                ? string.Format(inv, " · ΔIIP3 {0:+0.0;-0.0;0.0}", baseDelta.DeltaIip3Db.Value)
                : (baseDelta.DeltaOip3Db.HasValue ? string.Format(inv, " · ΔOIP3 {0:+0.0;-0.0;0.0}", baseDelta.DeltaOip3Db.Value) : "");
            BaselineDiffPillText.Text = string.Format(inv, "ΔG {0:+0.00;-0.00;0.00} · ΔNF {1:+0.00;-0.00;0.00}{2}",
                baseDelta.DeltaGainDb, baseDelta.DeltaNfDb, ipD);
            BaselineDiffPill.ToolTip = Pick($"对比基线「{baseDelta.BaselineName}」（点击进入方案对比页）", $"Comparing vs \"{baseDelta.BaselineName}\" (click for Trade Study)");
            BaselineDiffPill.Visibility = Visibility.Visible;
        }
        else
        {
            BaselineDiffPill.Visibility = Visibility.Collapsed;
        }

        if (_lastLang != AppLanguage.Current)
        {
            _lastLang = AppLanguage.Current;
            BuildComponentDock();
            RebuildDetailColumnCheckboxes();
            _compactDockTiles = !_compactDockTiles;
            UpdateResponsiveDockTiles();
        }

        ulong combinedRev = _app.ProjectRev ^ (_app.S2pRev * 0x9E3779B97F4A7C15UL) ^ (IsEnglish ? 0x5A5A5A5A5A5A5A5AUL : 0UL);
        StateCompareToggleBtn.Style = _app.ShowStateCompare ? compactActStyle : compactNormStyle;
        if (_app.ShowStateCompare && _lastStateCompareRev != combinedRev)
        {
            _lastStateCompareRev = combinedRev;
            ColStateIp3.Header = isTx ? "OIP3" : "IIP3";
            ColStateSensOrPae.Header = isTx ? "PAE(%)" : Pick("灵敏度(dBm)", "Sens (dBm)");
            var allEvals = CascadeEngine.EvaluateAllStates(_app.Project, _app.S2pMap);
            var nomSum = allEvals.Count > 0 ? allEvals[0].Summary : null;
            StateDeltaToggleBtn.Style = (Style)FindResource(_stateCompareShowDelta ? "CompactActivePillButton" : "CompactPillButton");
            _syncing = true;
            StateCompareGrid.ItemsSource = allEvals.Select((r, idx) =>
            {
                bool isDelta = _stateCompareShowDelta && idx > 0 && nomSum != null;
                double? ip3Val = isTx ? r.Summary.TotalOip3Dbm : r.Summary.TotalIip3Dbm;
                double? nomIp3 = nomSum != null ? (isTx ? nomSum.TotalOip3Dbm : nomSum.TotalIip3Dbm) : null;
                string ip3Disp = isDelta
                    ? (ip3Val.HasValue && nomIp3.HasValue ? $"{ip3Val.Value - nomIp3.Value:+0.0;-0.0;0.0}" : "—")
                    : r.Summary.HasIncompleteOip3Data
                        ? (ip3Val.HasValue ? $"{CascadeEngine.FormatOpt(ip3Val)}*" : Pick("缺OIP3", "No OIP3"))
                        : CascadeEngine.FormatOpt(ip3Val);
                string op1Disp = isDelta
                    ? (r.Summary.TotalOp1dbDbm.HasValue && nomSum!.TotalOp1dbDbm.HasValue ? $"{r.Summary.TotalOp1dbDbm.Value - nomSum.TotalOp1dbDbm.Value:+0.0;-0.0;0.0}" : "—")
                    : r.Summary.HasIncompleteOp1dbData
                        ? (r.Summary.TotalOp1dbDbm.HasValue ? $"{CascadeEngine.FormatOpt(r.Summary.TotalOp1dbDbm)}*" : Pick("缺OP1dB", "No OP1dB"))
                        : CascadeEngine.FormatOpt(r.Summary.TotalOp1dbDbm);
                string sensDisp = isTx
                    ? (isDelta
                        ? (r.Summary.PaePct.HasValue && nomSum!.PaePct.HasValue ? $"{r.Summary.PaePct.Value - nomSum.PaePct.Value:+0.0;-0.0;0.0}%" : "—")
                        : (r.Summary.PaePct.HasValue ? $"{r.Summary.PaePct.Value:F1}%" : "—"))
                    : (isDelta
                        ? $"{r.Summary.SensitivityDbm - nomSum!.SensitivityDbm:+0.0;-0.0;0.0}"
                        : $"{r.Summary.SensitivityDbm:F1}");
                bool isActive = idx == _app.Project.ActiveState;
                return new StateCompareRowVm
                {
                    StateIndex = idx,
                    Name = isActive ? $"● {r.Summary.ActiveStateName}" : r.Summary.ActiveStateName,
                    Pin = $"{r.Summary.EffectivePinDbm:+0.0;-0.0;0.0}",
                    Freq = CascadeEngine.FormatFreq(r.Summary.EffectiveFreqMhz),
                    Temp = $"{r.Summary.EffectiveTempK - 273.15:F0}°C",
                    Gain = isDelta ? $"{r.Summary.TotalGainDb - nomSum!.TotalGainDb:+0.00;-0.00;0.00}" : $"{r.Summary.TotalGainDb:+0.00;-0.00;0.00}",
                    Nf = isDelta ? $"{r.Summary.TotalNfDb - nomSum!.TotalNfDb:+0.00;-0.00;0.00}" : $"{r.Summary.TotalNfDb:F2}",
                    Iip3 = ip3Disp,
                    Op1 = op1Disp,
                    Pout = isDelta ? $"{r.Summary.OutputPowerDbm - nomSum!.OutputPowerDbm:+0.0;-0.0;0.0}" : $"{r.Summary.OutputPowerDbm:+0.0;-0.0;0.0}",
                    Sens = sensDisp,
                    SortPin = r.Summary.EffectivePinDbm,
                    SortFreq = r.Summary.EffectiveFreqMhz,
                    SortTemp = r.Summary.EffectiveTempK,
                    SortGain = r.Summary.TotalGainDb,
                    SortNf = r.Summary.TotalNfDb,
                    SortIip3 = ip3Val ?? (r.Summary.HasIncompleteOip3Data ? double.NegativeInfinity : double.PositiveInfinity),
                    SortOp1 = r.Summary.TotalOp1dbDbm ?? (r.Summary.HasIncompleteOp1dbData ? double.NegativeInfinity : double.PositiveInfinity),
                    SortPout = r.Summary.OutputPowerDbm,
                    SortSens = isTx ? (r.Summary.PaePct ?? double.NegativeInfinity) : r.Summary.SensitivityDbm
                };
            }).ToList();
            if (_app.Project.ActiveState >= 0 && _app.Project.ActiveState < allEvals.Count)
                StateCompareGrid.SelectedIndex = _app.Project.ActiveState;
            _syncing = false;
        }

        // 3. Stage Cards (Action-oriented toggle)
        CardDensityBtn.Content = _app.Preferences.CascadeCardDetailed ? Loc.Get("Cascade.DensityCompact") : Loc.Get("Cascade.DensityDetailed");
        CardDensityBtn.Style = (Style)FindResource("GhostButton");
        SyncStageCards(eval);

        // 4. Bottom Panel: Permanent Top Spec KPI Ribbon + System Summary + Persistent Selected Stage Inspector + DataGrids
        ColCumIip3.Header = isTx ? "∑OIP3" : "∑IIP3";
        ColCumIip2.Header = isTx ? "∑OIP2" : "∑IIP2";
        RefreshTableModeButtons();
        RefreshTopKpiRibbon(eval, specs, combinedRev);
        RefreshSystemSummary(eval, combinedRev);
        RefreshSelectedStageColumn(eval, combinedRev);
        // If clearing a focused inspector TextBox caused a synchronous re-entrant commit + Refresh(),
        // that inner Refresh() already rendered the newer revision — abort this stale outer pass!
        if (_refreshRenderSeq != refreshToken)
            return;

        if (_lastGridRev != combinedRev)
        {
            _lastGridRev = combinedRev;
            _syncing = true;
            int needed = eval.Stages.Count;
            while (_gridRows.Count > needed)
                _gridRows.RemoveAt(_gridRows.Count - 1);

            for (int i = 0; i < needed; i++)
            {
                bool hasS2p = _app.S2pMap.ContainsKey(eval.Stages[i].Id);
                if (i < _gridRows.Count)
                    _gridRows[i].UpdateFrom(i, eval.Stages[i], isTx, hasS2p);
                else
                {
                    var row = new CascadeRowVm();
                    row.UpdateFrom(i, eval.Stages[i], isTx, hasS2p);
                    _gridRows.Add(row);
                }
            }
            _syncing = false;
        }

        SyncActiveStageGridSelection();
    }

    private void StateSelectorBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = StateSelectorBtn, Placement = PlacementMode.Bottom };
        for (int i = 0; i < _app.Project.States.Count; i++)
        {
            int idx = i;
            var st = _app.Project.States[i];
            var mi = new MenuItem
            {
                Header = st.Name.Replace("_", "__", StringComparison.Ordinal),
                IsCheckable = true,
                IsChecked = idx == _app.Project.ActiveState
            };
            mi.Click += (_, _) => _app.SelectState(idx);
            menu.Items.Add(mi);
        }
        menu.Items.Add(new Separator());
        var miAdd = new MenuItem { Header = Pick("+ 新增工作状态", "+ New Operating State") };
        miAdd.Click += (_, _) => _app.AddOperatingState();
        var miDup = new MenuItem { Header = Pick("复制当前状态", "Duplicate Active State") };
        miDup.Click += (_, _) => _app.DuplicateActiveState();
        var miRen = new MenuItem { Header = Pick("重命名当前状态…", "Rename Active State…") };
        miRen.Click += (_, _) => OpenRenameStatePopup();
        var miDel = new MenuItem { Header = Pick("删除当前状态", "Delete Active State"), IsEnabled = _app.Project.ActiveState > 0 };
        miDel.Click += (_, _) => _app.DeleteActiveState();
        menu.Items.Add(miAdd);
        menu.Items.Add(miDup);
        menu.Items.Add(miRen);
        menu.Items.Add(miDel);
        menu.IsOpen = true;
    }

    private void OpenRenameStatePopup()
    {
        int idx = _app.Project.ActiveState;
        if (idx < 0 || idx >= _app.Project.States.Count) return;
        RenameStateBox.Text = _app.Project.States[idx].Name;
        RenameStatePopup.IsOpen = true;
        Dispatcher.BeginInvoke(() => { RenameStateBox.Focus(); RenameStateBox.SelectAll(); });
    }

    private void CommitRenameState_Click(object s, RoutedEventArgs e)
    {
        int idx = _app.Project.ActiveState;
        string name = (RenameStateBox.Text ?? "").Trim();
        RenameStatePopup.IsOpen = false;
        if (idx >= 0 && idx < _app.Project.States.Count && !string.IsNullOrEmpty(name) && name != _app.Project.States[idx].Name)
            _app.RenameOperatingState(idx, name);
    }

    private void RenameStateBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) { CommitRenameState_Click(sender, e); e.Handled = true; }
        else if (e.Key == System.Windows.Input.Key.Escape) { RenameStatePopup.IsOpen = false; e.Handled = true; }
    }

    private void InsertFromLibrary_Click(object s, RoutedEventArgs e)
    {
        var picker = new ComponentPickerDialog(_app, targetKind: null, customTitle: Pick("从器件库选型插入链路", "Insert Component from Library"))
        {
            Owner = Window.GetWindow(this)
        };
        if (picker.ShowDialog() == true && picker.SelectedEntry != null)
        {
            int insertPos = _app.SelectedStageIndex >= 0 && _app.SelectedStageIndex < _app.Project.Stages.Count
                ? _app.SelectedStageIndex + 1
                : _app.Project.Stages.Count;
            _app.InsertStageFromLibrary(picker.SelectedEntry, insertPos);
        }
    }

    private void ReplaceStageFromLibrary(int stageIdx)
    {
        if (stageIdx < 0 || stageIdx >= _app.Project.Stages.Count) return;
        var st = _app.Project.Stages[stageIdx];
        var picker = new ComponentPickerDialog(_app, st.Kind, st.PartNumber, Pick($"替换 S{stageIdx + 1} · {st.Name}", $"Replace S{stageIdx + 1} · {st.Name}"))
        {
            Owner = Window.GetWindow(this)
        };
        if (picker.ShowDialog() == true && picker.SelectedEntry != null)
            _app.ReplaceStageFromLibrary(stageIdx, picker.SelectedEntry);
    }

    private void ReplaceSelectedFromLib_Click(object s, RoutedEventArgs e) => ReplaceStageFromLibrary(_app.SelectedStageIndex);
    private void EditSelectedRow_Click(object s, RoutedEventArgs e) => OpenStageEditor(_app.SelectedStageIndex);
    private void AddStateBtn_Click(object s, RoutedEventArgs e) => _app.AddOperatingState();
    private void DupStateBtn_Click(object s, RoutedEventArgs e) => _app.DuplicateActiveState();
    private void DelStateBtn_Click(object s, RoutedEventArgs e) => _app.DeleteActiveState();
    private void ToggleStateCompareBtn_Click(object s, RoutedEventArgs e) { _app.ShowStateCompare = !_app.ShowStateCompare; Refresh(); }
    private void PinBaselineBtn_Click(object s, RoutedEventArgs e)
    {
        if (_app.Project.Baseline != null) _app.ClearBaseline();
        else _app.PinBaseline();
    }

    private void BaselineDiffPill_Click(object s, System.Windows.Input.MouseButtonEventArgs e)
    {
        _app.VerifyCenterSubTab = 1;
        _app.ActiveNav = NavSection.VerifyCenter;
        _app.Notify();
    }
    private void ToggleStateDeltaBtn_Click(object s, RoutedEventArgs e)
    {
        _stateCompareShowDelta = !_stateCompareShowDelta;
        _lastStateCompareRev = ulong.MaxValue;
        Refresh();
    }

    private void StateCompareGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (StateCompareGrid.SelectedItem is StateCompareRowVm row && row.StateIndex != _app.Project.ActiveState)
            _app.SelectState(row.StateIndex);
    }
    private void ToggleCardDensity_Click(object s, RoutedEventArgs e)
    {
        _app.Preferences.CascadeCardDetailed = !_app.Preferences.CascadeCardDetailed;
        _lastCardStructureSig = "";
        Refresh();
    }
    private void ChainGridSplitter_DragCompleted(object s, DragCompletedEventArgs e)
    {
        double h = ChainPanelRow.ActualHeight;
        if (!double.IsFinite(h) || h < 140 || h > 580) return;
        // Snap chain viewport height to whole card rows to avoid clipping the bottom row in half
        bool detailed = _app.Preferences.CascadeCardDetailed;
        double rowStep = detailed ? 152.0 : 98.0;
        double headerChrome = 68.0;
        int rows = Math.Clamp((int)Math.Round((h - headerChrome) / rowStep), 1, 3);
        double snapped = Math.Clamp(headerChrome + rows * rowStep, 140.0, ChainPanelRow.MaxHeight);
        ChainPanelRow.Height = new GridLength(snapped);
        _app.Preferences.CascadeTopHeight = Math.Round(snapped);
    }

    private void TableModeSummary_Click(object s, RoutedEventArgs e) { _app.ShowStateCompare = false; _app.TableMode = TableViewMode.SystemSummary; RefreshTableModeButtons(); }
    private void TableModePanoramic_Click(object s, RoutedEventArgs e) { _app.ShowStateCompare = false; _app.TableMode = TableViewMode.Panoramic; RefreshTableModeButtons(); SyncActiveStageGridSelection(); }
}
