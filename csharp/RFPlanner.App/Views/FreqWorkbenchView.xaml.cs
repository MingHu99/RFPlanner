using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

/// <summary>
/// Unified RF Frequency Planning &amp; Spur Analysis Workbench.
/// Combines N-stage frequency conversion editing, live High/Low-Side LO comparison,
/// spectrum / m×n trajectories / Genesys WhatIF / multi-stage allocation map,
/// and linked spur list / m×n matrix / cascaded image breakdown on a single screen.
/// Modularized across .MixerTable.cs, .LoCompare.cs, .SpurAnalysis.cs, and .SpurMatrix.cs.
/// </summary>
public partial class FreqWorkbenchView : UserControl
{
    private static readonly double[] StandardSpurThresholds = [-55.0, -60.0, -65.0, -75.0, -85.0];
    private readonly List<double> _thrChoices = new();

    private readonly AppController _app;
    private readonly List<MixerRowHandle> _rowHandles = new();
    private readonly ObservableCollection<SpurRowVm> _spurRows = new();

    private bool _syncing = true;
    private UiLanguage _lastLang = AppLanguage.Current;
    private string _structureSig = "";
    private string _collapsedChipSig = "";
    private bool _upperCollapsed;
    private GridLength _savedUpperHeight = new(0.34, GridUnitType.Star);

    private int _activeMixerStageIdx = -1;
    private int _activeMixerOrdinal = -1;
    private double _activeMixerRefRfMhz = 10000.0;
    private string? _lastActiveMixerId;
    private ulong _lastDocumentLoadSeq;

    private FreqPlanAnalysis? _lastAnalysis;
    private string _lastStateName = "";
    private string _lastFlowPreview = "";
    private SpurAnalysisResult? _lastSpurResult;
    private SpurAnalysisConfig? _lastActiveSpurConfig;
    private WhatIfScanResult? _lastWhatIfResult;
    private LoInjectionComparison? _lastLoComparison;
    private double _lastActiveIfMhz = 1200.0;
    private double? _bestWhatIfTargetMhz;
    private double? _candidateWhatIfMhz;
    private bool _showOutOfBandSpurs;
    private (int M, int N)? _selectedSpurOrderCell;

    private bool UseGhz => _app.SpurFreqUnit == FreqDisplayUnit.Ghz;
    private string UnitSuffix => UseGhz ? "GHz" : "MHz";

    private string FormatDisplayVal(double mhz) => UseGhz
        ? (mhz * 0.001).ToString("0.######", CultureInfo.InvariantCulture)
        : mhz.ToString("0.#####", CultureInfo.InvariantCulture);

    private string FormatDisplayWithUnit(double mhz) => UseGhz
        ? $"{mhz * 0.001:0.######} GHz"
        : $"{mhz:0.#####} MHz";

    private string FormatBoxFreq(double mhz) => UseGhz
        ? (mhz * 0.001).ToString("0.#########", CultureInfo.InvariantCulture)
        : mhz.ToString("0.######", CultureInfo.InvariantCulture);

    private string FormatKpiFreq(double mhz) => UseGhz
        ? $"{(mhz * 0.001):0.######} GHz"
        : mhz < 1.0 ? $"{mhz:0.####} MHz" : $"{mhz:0.###} MHz";

    private static string FormatBand(double fMinMhz, double fMaxMhz, bool useGhz) => useGhz
        ? $"{(fMinMhz * 0.001):0.###} ~ {(fMaxMhz * 0.001):0.###}"
        : $"{fMinMhz:F0} ~ {fMaxMhz:F0}";

    private bool TryParseUnitAwareFreqMhz(string? raw, out double mhz)
    {
        raw = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(raw))
        {
            mhz = 0.0;
            return false;
        }
        return FreqRangeParser.TryParseSingleFreqMhz(raw, out mhz, defaultUnitIsGhz: UseGhz);
    }

    public FreqWorkbenchView(AppController app, bool initialRefresh = true)
    {
        _app = app;
        InitializeComponent();
        SpurPresetCombo.ItemsSource = PresetOrder.Select(p => p.DisplayName()).ToList();
        SpurTable.ItemsSource = _spurRows;

        WireSpurMatrixEvents();
        WireChartEvents();

        CascadedSubPage.CascadedToggleChanged += enabled =>
        {
            if (_app.EnableCascadedImages == enabled) return;
            _app.EnableCascadedImages = enabled;
            _app.MarkAnalysisSettingsChanged();
            Refresh();
        };

        UiHelpers.AttachPopupToggleGuard(AssumptionsPopup, AssumptionsBtn);

        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
            UpdateSpurSplitBounds();
            SyncMixerTableWidth();
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        SizeChanged += (_, _) =>
        {
            UpdateSpurSplitBounds();
            SyncMixerTableWidth();
        };

        _syncing = false;
        if (initialRefresh) Refresh();
    }

    private void OnThemeChanged(AppThemeMode _)
    {
        _structureSig = "";
        _collapsedChipSig = "";
        if (IsVisible) Refresh();
    }

    public void Refresh()
    {
        if (_lastLang != AppLanguage.Current)
        {
            _lastLang = AppLanguage.Current;
            _structureSig = "";
            _collapsedChipSig = "";
            _syncing = true;
            SpurPresetCombo.ItemsSource = PresetOrder.Select(p => p.DisplayName()).ToList();
            ToggleUpperBtn.Content = _upperCollapsed ? Loc.Get("Freq.UpperExpand") : Loc.Get("Freq.UpperCollapse");
            _syncing = false;
        }

        var eval = _app.GetCachedEval();
        var sum = eval.Summary;
        var cfg = _app.Project.EffectiveConfig(_app.Project.ActiveState);
        bool isTx = sum.Direction == ChainDirection.Transmit;

        // 1. Top Control Bar: Quiet inline architecture summary + Final Freq (tint only on architecture fault)
        SysOutFreqLbl.Text = isTx ? Pick("发射终频", "TX Out") : Loc.Get("Freq.OutFreqLbl");
        var issue = eval.Stages.FirstOrDefault(s => s.ArchitectureWarning != null);
        if (issue == null)
        {
            OutputBadge.Background = System.Windows.Media.Brushes.Transparent;
            OutputBadge.BorderBrush = System.Windows.Media.Brushes.Transparent;
            SysOutFreqVal.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        }
        else
        {
            OutputBadge.SetResourceReference(Border.BackgroundProperty, "DangerSoftBrush");
            OutputBadge.SetResourceReference(Border.BorderBrushProperty, "DangerBorderBrush");
            SysOutFreqVal.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
        }
        OutputBadge.ToolTip = issue?.ArchitectureWarning ?? Loc.Get("Freq.OutFreqTip");
        SysOutFreqVal.Text = FormatDisplayWithUnit(sum.FinalFreqMhz);

        var allMixers = new List<(int StageIdx, bool Bypassed, int ActiveOrd)>();
        var activeMixerStageIndices = new List<int>();
        for (int i = 0; i < _app.Project.Stages.Count && i < eval.Stages.Count; i++)
        {
            if (_app.Project.Stages[i].Mixer != null)
            {
                bool bp = eval.Stages[i].Bypassed;
                allMixers.Add((i, bp, bp ? -1 : activeMixerStageIndices.Count));
                if (!bp) activeMixerStageIndices.Add(i);
            }
        }

        string dirLabel = isTx ? "TX" : "RX";
        PlanArchSummaryText.Text = activeMixerStageIndices.Count switch
        {
            0 => Pick($"{dirLabel} · 直通", $"{dirLabel} · Direct"),
            1 => Pick($"{dirLabel} · 单级变频", $"{dirLabel} · Single-Conv"),
            2 => Pick($"{dirLabel} · 二次变频", $"{dirLabel} · Dual-Conv"),
            _ => Pick($"{dirLabel} · {activeMixerStageIndices.Count} 级变频", $"{dirLabel} · {activeMixerStageIndices.Count}-Stage Conv")
        };

        var ribbonParts = new List<string> { $"{(isTx ? "IF" : "RF")} {FormatDisplayWithUnit(cfg.CenterFreqMhz)} (BW {CascadeEngine.FormatFreq(cfg.BandwidthMhz)})" };
        int loOrd = 0;
        foreach (var (si, bp, _) in allMixers)
        {
            if (bp) continue;
            loOrd++;
            double fLo = eval.Stages[si].EffectiveLoFreqMhz ?? _app.Project.Stages[si].Mixer!.LoFreqMhz;
            double fOut = eval.Stages[si].FreqOutMhz;
            ribbonParts.Add($"LO{loOrd} {CascadeEngine.FormatFreq(fLo)}");
            ribbonParts.Add($"{(_app.Project.Stages[si].Mixer!.Mode.IsUpConversion() ? "RF" : "IF")}{loOrd} {FormatDisplayWithUnit(fOut)}");
        }
        PlanArchSummaryText.ToolTip = string.Join("  →  ", ribbonParts);

        _syncing = true;
        int ordIdx = _app.SpurMaxOrder <= 5 ? 0 : _app.SpurMaxOrder <= 7 ? 1 : 2;
        if (SpurOrderCombo.SelectedIndex != ordIdx) SpurOrderCombo.SelectedIndex = ordIdx;

        double syncedThr = _app.Project.Config.TargetMaxSpurDbc ?? _app.WhatIfThresholdDbc;
        if (Math.Abs(_app.WhatIfThresholdDbc - syncedThr) > 0.05)
            _app.WhatIfThresholdDbc = syncedThr;
        SyncThresholdCombo(_app.WhatIfThresholdDbc);
        _syncing = false;

        AppendMixerButton.Visibility = allMixers.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (allMixers.Count == 0)
        {
            MixerStartText.Text = eval.Stages.Count == 0
                ? Pick(
                    $"输入 {CascadeEngine.FormatFreq(sum.EffectiveFreqMhz)} · 带宽 {CascadeEngine.FormatFreq(sum.EffectiveBandwidthMhz)} · {sum.EffectivePinDbm:0.##} dBm",
                    $"Input {CascadeEngine.FormatFreq(sum.EffectiveFreqMhz)} · BW {CascadeEngine.FormatFreq(sum.EffectiveBandwidthMhz)} · {sum.EffectivePinDbm:0.##} dBm")
                : Pick(
                    $"当前链路无混频器 · 末级输出 {sum.OutputPowerDbm:0.##} dBm",
                    $"No mixers in chain · Output {sum.OutputPowerDbm:0.##} dBm");
            SpurMatrix.CancelEdit();
            _activeMixerStageIdx = -1;
            _activeMixerOrdinal = -1;
            _lastActiveMixerId = null;
            _lastAnalysis = null;
            _lastLoComparison = null;
            _candidateWhatIfMhz = null;
            _selectedSpurOrderCell = null;
            NoMixerPanel.Visibility = Visibility.Visible;
            MainWorkbenchGrid.Visibility = Visibility.Collapsed;
            return;
        }

        NoMixerPanel.Visibility = Visibility.Collapsed;
        MainWorkbenchGrid.Visibility = Visibility.Visible;

        var flowParts = new List<string> { CascadeEngine.FormatFreq(sum.EffectiveFreqMhz) };
        foreach (var (si, bp, _) in allMixers)
            if (!bp) flowParts.Add(CascadeEngine.FormatFreq(eval.Stages[si].FreqOutMhz));
        _lastStateName = sum.ActiveStateName;
        _lastFlowPreview = string.Join("  →  ", flowParts);

        // 2. Resolve Active Focused Mixer Ordinal & Guard Cross-Project Loads / Implicit Bypass Switches
        if (activeMixerStageIndices.Count > 0)
        {
            int sel = Math.Clamp(_app.SelectedMixerListIdx, 0, activeMixerStageIndices.Count - 1);
            int stageIdx = activeMixerStageIndices[sel];
            string curMixerId = _app.Project.Stages[stageIdx].Id;
            bool docReloaded = _lastDocumentLoadSeq != _app.DocumentLoadSeq;
            if (docReloaded || _activeMixerStageIdx != stageIdx || !string.Equals(_lastActiveMixerId, curMixerId, StringComparison.Ordinal))
            {
                bool implicitSwitch = !docReloaded && _lastActiveMixerId != null && !string.Equals(_lastActiveMixerId, curMixerId, StringComparison.Ordinal);
                _candidateWhatIfMhz = null;
                _selectedSpurOrderCell = null;
                _app.SelectedSpurFormula = null;
                SpurMatrix.CancelEdit();
                _syncing = true;
                SpurTable.SelectedIndex = -1;
                _syncing = false;
                _lastActiveMixerId = curMixerId;
                _lastDocumentLoadSeq = _app.DocumentLoadSeq;
                if (implicitSwitch)
                    _app.SyncSpurFromActiveMixer();
            }
            _activeMixerStageIdx = stageIdx;
            _activeMixerOrdinal = sel;
            FocusMixerBadge.Visibility = _upperCollapsed ? Visibility.Collapsed : Visibility.Visible;
            FocusMixerBadgeText.Text = Pick($"焦点：S{stageIdx + 1} {_app.Project.Stages[stageIdx].Name}", $"Focus: S{stageIdx + 1} {_app.Project.Stages[stageIdx].Name}");
        }
        else
        {
            SpurMatrix.CancelEdit();
            _activeMixerStageIdx = -1;
            _activeMixerOrdinal = -1;
            _lastActiveMixerId = null;
            _lastLoComparison = null;
            _candidateWhatIfMhz = null;
            _selectedSpurOrderCell = null;
            FocusMixerBadge.Visibility = Visibility.Collapsed;
        }

        // 3. Build/Sync Active Mixer Spur Analysis FIRST so focused row badge & LO compare share exact overrides
        SpurAnalysisConfig? focusedCfg = null;
        if (_activeMixerStageIdx >= 0)
        {
            AllBypassedPanel.Visibility = Visibility.Collapsed;
            AnalysisSplitGrid.Visibility = Visibility.Visible;
            focusedCfg = RefreshSpurAnalysisCore(eval, _activeMixerStageIdx);
        }
        else
        {
            AllBypassedPanel.Visibility = Visibility.Visible;
            AnalysisSplitGrid.Visibility = Visibility.Collapsed;
        }

        // 4. Rebuild/Update Multi-Stage Mixer Table (with live per-row in-band spur badges + FreqMap + CascadedImagePage)
        string sig = string.Join("|", allMixers.Select(m => $"{m.StageIdx}:{_app.Project.Stages[m.StageIdx].Id}"));
        if (_structureSig != sig)
        {
            _structureSig = sig;
            RebuildRows(allMixers);
        }
        UpdateRowsInPlace(eval, allMixers, cfg.BandwidthMhz, focusedCfg);
        UpdateCollapsedMixerChips(eval, activeMixerStageIndices);

        // 5. Update High-Side vs Low-Side LO Instant Compare Strip
        RefreshLoCompareStrip(eval, _activeMixerStageIdx, focusedCfg);

        // 6. Sync Left 4-Tab & Right 3-Tab Visibility
        SyncLeftAndRightViewChrome();
    }

    private void SyncThresholdCombo(double activeThr)
    {
        var list = StandardSpurThresholds.ToList();
        if (!list.Any(v => Math.Abs(v - activeThr) < 0.05))
        {
            list.Add(Math.Round(activeThr, 1));
            list.Sort((a, b) => b.CompareTo(a));
        }
        bool rebuild = list.Count != _thrChoices.Count || list.Zip(_thrChoices).Any(p => Math.Abs(p.First - p.Second) > 0.05);
        if (rebuild)
        {
            _thrChoices.Clear();
            _thrChoices.AddRange(list);
            WhatIfThrCombo.ItemsSource = _thrChoices.Select(v => $"{v:0.#} dBc").ToList();
        }
        int idx = _thrChoices.FindIndex(v => Math.Abs(v - activeThr) < 0.05);
        if (idx >= 0 && WhatIfThrCombo.SelectedIndex != idx)
            WhatIfThrCombo.SelectedIndex = idx;
    }

    private void SelectActiveMixerOrdinal(int activeOrdinal, int stageIdx)
    {
        if (activeOrdinal < 0) return;
        bool changed = _app.SelectedMixerListIdx != activeOrdinal;
        if (changed)
        {
            _app.SelectedMixerListIdx = activeOrdinal;
            _app.SelectedSpurFormula = null;
            _candidateWhatIfMhz = null;
            _selectedSpurOrderCell = null;
            _app.SyncSpurFromActiveMixer();
            _app.MarkAnalysisSettingsChanged();
        }
        if (stageIdx >= 0 && stageIdx < _app.Project.Stages.Count)
            _app.SelectedStageIndex = stageIdx;
        if (changed)
            Refresh();
    }

    private void UpdateCollapsedMixerChips(EvaluationResult eval, List<int> activeMixerIndices)
    {
        if (!_upperCollapsed || activeMixerIndices.Count == 0)
        {
            CollapsedMixerChipsPanel.Visibility = Visibility.Collapsed;
            return;
        }
        CollapsedMixerChipsPanel.Visibility = Visibility.Visible;
        string chipSig = $"{_activeMixerOrdinal}|" + string.Join("|", activeMixerIndices.Select(si => $"{si}:{_app.Project.Stages[si].Name}"));
        if (_collapsedChipSig == chipSig) return;
        _collapsedChipSig = chipSig;

        CollapsedMixerChipsPanel.Children.Clear();
        var activeStyle = (Style)FindResource("CompactActivePillButton");
        var normalStyle = (Style)FindResource("CompactPillButton");
        for (int mi = 0; mi < activeMixerIndices.Count; mi++)
        {
            int capMi = mi;
            int si = activeMixerIndices[mi];
            var btn = new Button
            {
                Content = $"S{si + 1} {_app.Project.Stages[si].Name}",
                Style = mi == _activeMixerOrdinal ? activeStyle : normalStyle,
                Margin = new Thickness(0, 0, 4, 0)
            };
            btn.Click += (_, _) => SelectActiveMixerOrdinal(capMi, si);
            CollapsedMixerChipsPanel.Children.Add(btn);
        }
    }

    internal void RevealMixer(int stageIndex)
    {
        if (_upperCollapsed) ToggleUpperCollapse_Click(ToggleUpperBtn, new RoutedEventArgs());
        var row = _rowHandles.FirstOrDefault(r => r.StageIdx == stageIndex);
        if (row == null) return;
        row.RowBorder.BringIntoView();
        row.OutCombo.Focus();
    }

    private void ToggleUpperCollapse_Click(object sender, RoutedEventArgs e)
    {
        _upperCollapsed = !_upperCollapsed;
        if (_upperCollapsed)
        {
            if (UpperRow.Height.Value > 0)
                _savedUpperHeight = UpperRow.Height;
            MixerTableScroll.Visibility = Visibility.Collapsed;
            LoCompareStrip.Visibility = Visibility.Collapsed;
            MainVertSplitter.Visibility = Visibility.Collapsed;
            SplitterRow.Height = new GridLength(6);
            UpperRow.MinHeight = 36;
            UpperRow.Height = GridLength.Auto;
            ToggleUpperBtn.Content = Loc.Get("Freq.UpperExpand");
            FocusMixerBadge.Visibility = Visibility.Collapsed;
            _collapsedChipSig = "";
            Refresh();
        }
        else
        {
            MixerTableScroll.Visibility = Visibility.Visible;
            MainVertSplitter.Visibility = Visibility.Visible;
            SplitterRow.Height = new GridLength(8);
            UpperRow.MinHeight = 112;
            UpperRow.Height = _savedUpperHeight;
            ToggleUpperBtn.Content = Loc.Get("Freq.UpperCollapse");
            CollapsedMixerChipsPanel.Visibility = Visibility.Collapsed;
            Refresh();
        }
    }

    private void AddMixerStage_Click(object sender, RoutedEventArgs e)
    {
        _app.InsertStageAt(StageKind.Mixer, _app.Project.Stages.Count);
    }

    private void SpurOrderCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || SpurOrderCombo.SelectedIndex < 0) return;
        SpurMatrix.CommitPendingEdit();
        int ord = SpurOrderCombo.SelectedIndex switch { 0 => 5, 2 => 9, _ => 7 };
        if (_app.SpurMaxOrder != ord)
        {
            _app.SpurMaxOrder = ord;
            _app.MarkAnalysisSettingsChanged(fullNotify: true);
        }
    }

    private void WhatIfThrCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || WhatIfThrCombo.SelectedIndex < 0 || WhatIfThrCombo.SelectedIndex >= _thrChoices.Count) return;
        double thr = _thrChoices[WhatIfThrCombo.SelectedIndex];
        if (Math.Abs(_app.WhatIfThresholdDbc - thr) > 0.05 || _app.Project.Config.TargetMaxSpurDbc != thr)
        {
            _app.PushUndo();
            _app.WhatIfThresholdDbc = thr;
            _app.Project.Config.TargetMaxSpurDbc = thr;
            _app.SetStatus(Pick($"杂散规格门限 → {thr:0.#} dBc", $"Spur spec limit → {thr:0.#} dBc"), StatusSeverity.Info);
            _app.Notify();
        }
    }
}
