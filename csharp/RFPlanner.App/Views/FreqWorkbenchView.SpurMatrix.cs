using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

/// <summary>
/// Right-hand 3-tab data panel switching (Spur List / m×n Matrix / Cascaded Images)
/// and full bidirectional linkage between SpurMatrixControl and the left spectrum / trajectory chart.
/// </summary>
public partial class FreqWorkbenchView
{
    private static readonly MixerSpurTablePreset[] PresetOrder =
    [
        MixerSpurTablePreset.Level13DoubleBalanced,
        MixerSpurTablePreset.Level7DoubleBalanced,
        MixerSpurTablePreset.Level17TripleBalanced,
        MixerSpurTablePreset.ActiveGilbertCell,
        MixerSpurTablePreset.Custom
    ];

    private Dictionary<(int M, int N), SpurCellLinkInfo> _lastMatrixLinks = new();

    private void WireSpurMatrixEvents()
    {
        SpurMatrix.CellSelected += OnSpurMatrixCellSelected;
        SpurChart.SpurClicked += OnChartSpurClicked;
        SpurMatrix.CellCommitted += (m, n, normalizedDbc) =>
        {
            _selectedSpurOrderCell = (m, n);
            if (_activeMixerStageIdx >= 0)
                _app.SetMixerSpurTableCell(_activeMixerStageIdx, m, n, normalizedDbc);
        };
        SpurMatrix.RequestBaselineEditMode += () =>
        {
            if (_app.SpurMatrixEditBaseline) return;
            _app.SpurMatrixEditBaseline = true;
            _syncing = true;
            SpurMatrixModeCombo.SelectedIndex = 0;
            _syncing = false;
            _app.SetStatus(Pick("已自动切换为「手册标定表」以便直接编辑杂散抑制值", "Switched to Datasheet Table view for direct spur-suppression editing."), StatusSeverity.Info);
            _app.NotifyShellMeta();
        };
    }

    private void SyncLeftAndRightViewChrome()
    {
        var segAct = (Style)FindResource("SegmentedBtnActive");
        var segNorm = (Style)FindResource("SegmentedBtn");

        bool isMap = _app.SpurChartViewMode == SpurChartMode.FreqMap;
        bool isWhatIf = _app.SpurChartViewMode == SpurChartMode.WhatIf;

        TabSpectrumBtn.Style = _app.SpurChartViewMode == SpurChartMode.Spectrum ? segAct : segNorm;
        TabSpurLinesBtn.Style = _app.SpurChartViewMode == SpurChartMode.SpurLines ? segAct : segNorm;
        TabWhatIfBtn.Style = isWhatIf ? segAct : segNorm;
        TabFreqMapBtn.Style = isMap ? segAct : segNorm;

        SpurChartActionHost.Visibility = isMap ? Visibility.Collapsed : Visibility.Visible;
        MapScaleHost.Visibility = isMap ? Visibility.Visible : Visibility.Collapsed;
        SpurSubToolbar.Visibility = isMap ? Visibility.Collapsed : Visibility.Visible;
        SpurChart.Visibility = isMap ? Visibility.Collapsed : Visibility.Visible;
        FreqMapPanel.Visibility = isMap ? Visibility.Visible : Visibility.Collapsed;
        WhatIfRangeBar.Visibility = isWhatIf ? Visibility.Visible : Visibility.Collapsed;
        if (isMap)
        {
            SpurOverrideStrip.Visibility = Visibility.Collapsed;
            WhatIfPreviewBar.Visibility = Visibility.Collapsed;
        }
        ResetZoomBtn.Visibility = (!isMap && _app.HasSpurViewportZoom) ? Visibility.Visible : Visibility.Collapsed;

        ApplyRightTabVisibilityOnly();
    }

    private void ApplyRightTabVisibilityOnly()
    {
        SpurMatrix.CancelEdit();
        var activeStyle = (Style)FindResource("SegmentedBtnActive");
        var normStyle = (Style)FindResource("SegmentedBtn");

        var tab = _app.FreqRightTab;
        RightTabListBtn.Style = tab == FreqWorkbenchRightTab.SpurList ? activeStyle : normStyle;
        RightTabMatrixBtn.Style = tab == FreqWorkbenchRightTab.SpurMatrix ? activeStyle : normStyle;
        RightTabImageBtn.Style = tab == FreqWorkbenchRightTab.CascadedImages ? activeStyle : normStyle;

        SpurTable.Visibility = tab == FreqWorkbenchRightTab.SpurList ? Visibility.Visible : Visibility.Collapsed;
        SpurMatrixPanel.Visibility = tab == FreqWorkbenchRightTab.SpurMatrix ? Visibility.Visible : Visibility.Collapsed;
        CascadedSubPage.Visibility = tab == FreqWorkbenchRightTab.CascadedImages ? Visibility.Visible : Visibility.Collapsed;

        ShowOobSpursCheck.Visibility = tab == FreqWorkbenchRightTab.SpurList ? Visibility.Visible : Visibility.Collapsed;
        ClearSpurSelBtn.Visibility = (tab == FreqWorkbenchRightTab.SpurList
            && _app.SpurChartViewMode is SpurChartMode.Spectrum or SpurChartMode.SpurLines
            && _app.SelectedSpurFormula != null)
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (tab == FreqWorkbenchRightTab.SpurMatrix && _activeMixerStageIdx >= 0 && _activeMixerStageIdx < _app.Project.Stages.Count)
        {
            var mixer = _app.Project.Stages[_activeMixerStageIdx].Mixer;
            if (mixer != null && _lastActiveSpurConfig != null)
                RefreshSpurMatrixPanel(_activeMixerStageIdx, mixer, _lastActiveSpurConfig);
        }
    }

    private void TabSpectrum_Click(object s, RoutedEventArgs e)
    {
        if (_app.SpurChartViewMode != SpurChartMode.Spectrum) { _app.SpurChartViewMode = SpurChartMode.Spectrum; Refresh(); }
    }

    private void TabSpurLines_Click(object s, RoutedEventArgs e)
    {
        if (_app.SpurChartViewMode != SpurChartMode.SpurLines) { _app.SpurChartViewMode = SpurChartMode.SpurLines; Refresh(); }
    }

    private void TabWhatIf_Click(object s, RoutedEventArgs e)
    {
        if (_app.SpurChartViewMode != SpurChartMode.WhatIf) { _app.SpurChartViewMode = SpurChartMode.WhatIf; Refresh(); }
    }

    private void TabFreqMap_Click(object s, RoutedEventArgs e)
    {
        if (_app.SpurChartViewMode != SpurChartMode.FreqMap) { _app.SpurChartViewMode = SpurChartMode.FreqMap; Refresh(); }
    }

    private void RightTabList_Click(object s, RoutedEventArgs e)
    {
        if (_app.FreqRightTab != FreqWorkbenchRightTab.SpurList) { _app.FreqRightTab = FreqWorkbenchRightTab.SpurList; ApplyRightTabVisibilityOnly(); }
    }

    private void RightTabMatrix_Click(object s, RoutedEventArgs e)
    {
        if (_app.FreqRightTab != FreqWorkbenchRightTab.SpurMatrix) { _app.FreqRightTab = FreqWorkbenchRightTab.SpurMatrix; ApplyRightTabVisibilityOnly(); }
    }

    private void RightTabImage_Click(object s, RoutedEventArgs e)
    {
        if (_app.FreqRightTab != FreqWorkbenchRightTab.CascadedImages) { _app.FreqRightTab = FreqWorkbenchRightTab.CascadedImages; ApplyRightTabVisibilityOnly(); }
    }

    private void RefreshSpurMatrixPanel(int stageIdx, MixerSpec mixer, SpurAnalysisConfig cfg)
    {
        var tbl = mixer.SpurTable ?? MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
        int presetIdx = Array.IndexOf(PresetOrder, tbl.Preset);
        if (presetIdx < 0) presetIdx = 0;

        _syncing = true;
        if (SpurPresetCombo.SelectedIndex != presetIdx) SpurPresetCombo.SelectedIndex = presetIdx;
        int matModeIdx = _app.SpurMatrixEditBaseline ? 0 : 1;
        if (SpurMatrixModeCombo.SelectedIndex != matModeIdx) SpurMatrixModeCombo.SelectedIndex = matModeIdx;
        if (!RefRfBox.IsKeyboardFocused) RefRfBox.Text = tbl.RefRfPinDbm.ToString("0.#", CultureInfo.InvariantCulture);
        if (!RefLoBox.IsKeyboardFocused) RefLoBox.Text = tbl.RefLoDriveDbm.ToString("0.#", CultureInfo.InvariantCulture);
        _syncing = false;

        int maxOrder = Math.Clamp(_app.SpurMaxOrder, 5, SpurMatrixControl.MaxSupportedOrder);
        _lastMatrixLinks = _lastSpurResult != null
            ? BuildSpurMatrixLinkMap(cfg, _lastSpurResult, tbl, maxOrder, _app.SpurChartViewMode)
            : new Dictionary<(int M, int N), SpurCellLinkInfo>();

        if (_selectedSpurOrderCell is { } selCell && _lastMatrixLinks.TryGetValue(selCell, out var selInfo))
        {
            string? targetFormula = ResolveLinkedChartFormula(selInfo);
            if (targetFormula != null)
                _app.SelectedSpurFormula = targetFormula;
        }

        string linkSig = _lastSpurResult != null
            ? $"{(int)_app.SpurChartViewMode}:{_lastSpurResult.SpectrumMinMhz:F0}:{_lastSpurResult.SpectrumMaxMhz:F0}:{_lastSpurResult.ChartIfMinMhz:F0}:{_lastSpurResult.ChartIfMaxMhz:F0}:{cfg.LoFreqMhz:F1}:{cfg.IfCenterMhz:F1}:{_lastSpurResult.InBandSpurs.Count}:{_lastSpurResult.SpectrumSpurs.Count}:{_lastSpurResult.ChartLines.Count}"
            : "";

        bool isUp = cfg.Mode.IsUpConversion();
        MatrixRefInLbl.Text = Loc.Get(isUp ? "Freq.Matrix.RefIfLbl" : "Freq.Matrix.RefRfLbl");
        SpurMatrix.Bind(tbl, maxOrder, cfg.RfInputDbm, cfg.LoDriveDbm, _app.SpurMatrixEditBaseline,
            thresholdDbc: _app.WhatIfThresholdDbc,
            highlightedCell: _selectedSpurOrderCell,
            cellLinks: _lastMatrixLinks,
            linkContextSig: linkSig,
            freqUnit: _app.SpurFreqUnit,
            isUpConvert: isUp,
            conversionGainDb: cfg.ConversionGainDb);

        UpdateMatrixLinkBanner(tbl, cfg);
    }

    private static Dictionary<(int M, int N), SpurCellLinkInfo> BuildSpurMatrixLinkMap(
        SpurAnalysisConfig cfg,
        SpurAnalysisResult res,
        MixerSpurTable tbl,
        int maxOrder,
        SpurChartMode activeChartMode)
    {
        var map = new Dictionary<(int M, int N), SpurCellLinkInfo>();
        var inBandByOrder = new Dictionary<(int M, int N), SpurProduct>();
        foreach (var sp in res.InBandSpurs)
        {
            var key = (sp.M, Math.Abs(sp.N));
            if (!inBandByOrder.TryGetValue(key, out var prev) || sp.LevelDbc > prev.LevelDbc)
                inBandByOrder[key] = sp;
        }

        var specByOrder = new Dictionary<(int M, int N), SpurProduct>();
        foreach (var sp in res.SpectrumSpurs)
        {
            var key = (sp.M, Math.Abs(sp.N));
            if (!specByOrder.TryGetValue(key, out var prev)
                || (sp.InIfBand && !prev.InIfBand)
                || (sp.InIfBand == prev.InIfBand && sp.LevelDbc > prev.LevelDbc))
                specByOrder[key] = sp;
        }

        var lineByOrder = new Dictionary<(int M, int N), SpurChartLine>();
        foreach (var line in res.ChartLines)
        {
            if (line.IsDesired) continue;
            var key = (line.M, Math.Abs(line.N));
            if (!lineByOrder.TryGetValue(key, out var prev)
                || (line.InIfBand && !prev.InIfBand)
                || (line.InIfBand == prev.InIfBand && line.LevelDbc > prev.LevelDbc))
                lineByOrder[key] = line;
        }

        double rfMid = 0.5 * (cfg.RfStartMhz + cfg.RfStopMhz);
        for (int m = 0; m <= maxOrder; m++)
        {
            for (int n = 0; n <= maxOrder; n++)
            {
                if ((m == 0 && n == 0) || (m == 1 && n == 1)) continue;
                var key = (m, n);
                bool inIf = inBandByOrder.TryGetValue(key, out var inSp);
                bool visSpec = specByOrder.TryGetValue(key, out var specSp);
                bool visChart = lineByOrder.TryGetValue(key, out var chartLn);
                bool visActive = activeChartMode == SpurChartMode.SpurLines
                    ? visChart
                    : activeChartMode == SpurChartMode.Spectrum && (inIf || visSpec);
                string? specFormula = (inSp ?? specSp)?.Formula;
                string? chartFormula = chartLn?.Formula;

                // B-P2-02: Compute true folded midpoint frequency |m*f_mid +/- n*f_LO| instead of 0.5*(start+stop)
                // which fails on V-shaped zero-crossing spur lines (e.g. |2*f_RF - 2000| over 900..1100 MHz -> 0 MHz, not 200 MHz).
                double EvalLineMidIf(SpurChartLine ln)
                {
                    double sign = ln.N < 0 ? -1.0 : 1.0;
                    int absN = Math.Abs(ln.N);
                    if (ln.Formula.Contains('−') || ln.Formula.Contains('-'))
                        return Math.Abs(ln.M * rfMid - absN * cfg.LoFreqMhz);
                    if (ln.Formula.Contains('+'))
                        return Math.Abs(ln.M * rfMid + absN * cfg.LoFreqMhz);
                    return Math.Abs(ln.M * rfMid + sign * absN * cfg.LoFreqMhz);
                }

                if (activeChartMode == SpurChartMode.SpurLines && chartLn != null)
                {
                    double midIf = EvalLineMidIf(chartLn);
                    map[key] = new SpurCellLinkInfo(inIf, visSpec, true, true, midIf, chartLn.Formula, chartLn.LevelDbc, specFormula, chartFormula);
                    continue;
                }
                if (inSp != null || specSp != null)
                {
                    var pick = inSp ?? specSp!;
                    map[key] = new SpurCellLinkInfo(inIf, visSpec, visChart, visActive, pick.SpurCenterMhz, pick.Formula, pick.LevelDbc, specFormula, chartFormula);
                    continue;
                }
                if (chartLn != null)
                {
                    double midIf = EvalLineMidIf(chartLn);
                    map[key] = new SpurCellLinkInfo(false, false, true, visActive, midIf, chartLn.Formula, chartLn.LevelDbc, null, chartFormula);
                    continue;
                }

                double opDbc = tbl.EvaluateOperatingDbc(m, n, cfg.RfInputDbm, cfg.LoDriveDbm, cfg.ConversionGainDb);
                (double nearF, string nearFormula) = ComputeNearestNonDesiredProduct(m, n, rfMid, cfg.LoFreqMhz, cfg.IfCenterMhz, cfg.Mode);
                map[key] = new SpurCellLinkInfo(false, false, false, false, nearF, nearFormula, opDbc, null, null);
            }
        }
        return map;
    }

    private static (double FreqMhz, string Formula) ComputeNearestNonDesiredProduct(
        int m, int n, double rfMid, double loMhz, double ifCenterMhz, MixerMode mode)
    {
        string inSym = mode.IsUpConversion() ? "fIF" : "fRF";
        if (m == 0) return (n * loMhz, $"{n}·fLO");
        if (n == 0) return (m * rfMid, $"{m}·{inSym}");
        double fPlus = Math.Abs(m * rfMid + n * loMhz);
        double fMinus = Math.Abs(m * rfMid - n * loMhz);
        if (m == 1 && n == 1 && mode == MixerMode.UpConvert) return (fMinus, $"{m}·{inSym} - {n}·fLO");
        if (m == 1 && n == 1 && mode != MixerMode.UpConvert) return (fPlus, $"{m}·{inSym} + {n}·fLO");
        return Math.Abs(fMinus - ifCenterMhz) <= Math.Abs(fPlus - ifCenterMhz)
            ? (fMinus, $"{m}·{inSym} - {n}·fLO")
            : (fPlus, $"{m}·{inSym} + {n}·fLO");
    }

    private string? ResolveLinkedChartFormula(SpurCellLinkInfo info)
    {
        if (_app.SpurChartViewMode == SpurChartMode.SpurLines)
            return info.VisibleOnChart ? info.ChartFormula : null;
        if (_app.SpurChartViewMode == SpurChartMode.Spectrum)
            return (info.InIfBand || info.VisibleInSpectrum) ? info.SpectrumFormula : null;
        return null;
    }

    private void OnSpurMatrixCellSelected(int m, int n)
    {
        _selectedSpurOrderCell = (m, n);
        SpurMatrix.SetHighlightedCell((m, n));
        if (_lastMatrixLinks.TryGetValue((m, n), out var info))
        {
            string? chartFormula = ResolveLinkedChartFormula(info);
            _app.SelectedSpurFormula = chartFormula;
            SyncSpurListSelectionToFormula(chartFormula);
        }
        else
        {
            _app.SelectedSpurFormula = null;
            SyncSpurListSelectionToFormula(null);
        }

        if (_activeMixerStageIdx >= 0 && _activeMixerStageIdx < _app.Project.Stages.Count
            && _app.Project.Stages[_activeMixerStageIdx].Mixer is { } mixer
            && _lastActiveSpurConfig != null)
        {
            var tbl = mixer.SpurTable ?? MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            UpdateMatrixLinkBanner(tbl, _lastActiveSpurConfig);
        }
        UpdateSpurHighlight();
    }

    private void OnChartSpurClicked(int m, int absN, string formula)
    {
        _app.SelectedSpurFormula = formula;
        _selectedSpurOrderCell = (m, absN);
        SyncSpurListSelectionToFormula(formula);

        if (_app.FreqRightTab == FreqWorkbenchRightTab.SpurMatrix && _activeMixerStageIdx >= 0 && _activeMixerStageIdx < _app.Project.Stages.Count
            && _app.Project.Stages[_activeMixerStageIdx].Mixer is { } mixer
            && _lastActiveSpurConfig != null)
        {
            RefreshSpurMatrixPanel(_activeMixerStageIdx, mixer, _lastActiveSpurConfig);
        }
        UpdateSpurHighlight();
    }

    private void SyncSpurListSelectionToFormula(string? formula)
    {
        _syncing = true;
        SpurRowVm? matchedVm = null;
        if (formula != null)
        {
            for (int i = 1; i < _spurRows.Count; i++)
            {
                if (string.Equals(_spurRows[i].Formula, formula, StringComparison.Ordinal))
                {
                    matchedVm = _spurRows[i];
                    break;
                }
            }
        }
        if (!ReferenceEquals(SpurTable.SelectedItem, matchedVm)) SpurTable.SelectedItem = matchedVm;
        if (matchedVm != null) SpurTable.ScrollIntoView(matchedVm);
        _syncing = false;
    }

    private void UpdateMatrixLinkBanner(MixerSpurTable tbl, SpurAnalysisConfig cfg)
    {
        if (_selectedSpurOrderCell is not { } cell || !_lastMatrixLinks.TryGetValue(cell, out var info))
        {
            SpurMatrixLinkBar.Visibility = Visibility.Collapsed;
            LocateMatrixCellBtn.Visibility = Visibility.Collapsed;
            SpurMatrixLinkText.Text = "";
            return;
        }

        SpurMatrixLinkBar.Visibility = Visibility.Visible;
        double baseDbc = tbl.GetBaseDbc(cell.M, cell.N);
        double delta = info.OperatingDbc - baseDbc;
        string freqStr = FormatKpiFreq(info.NearestFreqMhz);
        string shiftHint = Math.Abs(delta) >= 0.1 ? $" ({baseDbc:F0}{delta:+0.#;-0.#;0}dB)" : "";
        bool belowFloor = info.OperatingDbc < cfg.MinDbcThreshold;
        bool onActiveChart = ResolveLinkedChartFormula(info) != null;

        if (onActiveChart)
        {
            string tag = info.InIfBand ? Pick("带内·已在左图高亮", "In-band · Highlighted on chart") : Pick("已在左图高亮", "Highlighted on chart");
            SpurMatrixLinkText.Text = $"{cell.M}×{cell.N} ({info.NearestFormula}) · {freqStr} · {info.OperatingDbc:F1} dBc{shiftHint} · {tag}";
            SpurMatrixLinkText.SetResourceReference(TextBlock.ForegroundProperty, info.InIfBand ? "DangerTextBrush" : "AccentTextBrush");
            LocateMatrixCellBtn.Visibility = Visibility.Collapsed;
        }
        else if (belowFloor)
        {
            SpurMatrixLinkText.Text = Pick(
                $"{cell.M}×{cell.N} ({info.NearestFormula}) · {freqStr} · {info.OperatingDbc:F1} dBc{shiftHint} · 低于 {cfg.MinDbcThreshold:F0} dBc 底噪",
                $"{cell.M}×{cell.N} ({info.NearestFormula}) · {freqStr} · {info.OperatingDbc:F1} dBc{shiftHint} · Below {cfg.MinDbcThreshold:F0} dBc floor");
            SpurMatrixLinkText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            LocateMatrixCellBtn.Visibility = Visibility.Collapsed;
        }
        else if (_app.SpurChartViewMode is SpurChartMode.WhatIf or SpurChartMode.FreqMap)
        {
            SpurMatrixLinkText.Text = Pick(
                $"{cell.M}×{cell.N} ({info.NearestFormula}) · {freqStr} · {info.OperatingDbc:F1} dBc{shiftHint} · 切至频谱/轨迹可高亮",
                $"{cell.M}×{cell.N} ({info.NearestFormula}) · {freqStr} · {info.OperatingDbc:F1} dBc{shiftHint} · Switch to Spectrum/m×n to highlight");
            SpurMatrixLinkText.SetResourceReference(TextBlock.ForegroundProperty, info.InIfBand ? "DangerTextBrush" : "AccentTextBrush");
            LocateMatrixCellBtn.Visibility = Visibility.Visible;
        }
        else
        {
            SpurMatrixLinkText.Text = Pick(
                $"{cell.M}×{cell.N} ({info.NearestFormula}) · {freqStr} · {info.OperatingDbc:F1} dBc{shiftHint} · 超出左图视口",
                $"{cell.M}×{cell.N} ({info.NearestFormula}) · {freqStr} · {info.OperatingDbc:F1} dBc{shiftHint} · Outside chart viewport");
            SpurMatrixLinkText.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
            LocateMatrixCellBtn.Visibility = Visibility.Visible;
        }
        SpurMatrixLinkText.ToolTip = SpurMatrixLinkText.Text;
    }

    private void LocateMatrixCellBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedSpurOrderCell is not { } cell || !_lastMatrixLinks.TryGetValue(cell, out var info) || _lastSpurResult == null || _lastActiveSpurConfig == null)
            return;

        double targetF = Math.Max(info.NearestFreqMhz, 0.0);
        double pad = Math.Max(targetF * 0.08, Math.Max(_lastActiveSpurConfig.IfBwMhz * 3.0, 500.0));

        if (_app.SpurChartViewMode is SpurChartMode.WhatIf or SpurChartMode.FreqMap)
            _app.SpurChartViewMode = SpurChartMode.Spectrum;

        if (_app.SpurChartViewMode == SpurChartMode.SpurLines)
        {
            double loIf = Math.Min(_lastSpurResult.ChartIfMinMhz, Math.Max(0.0, targetF - pad));
            double hiIf = Math.Max(_lastSpurResult.ChartIfMaxMhz, targetF + pad);
            _app.SpurChartIfMinMhz = loIf;
            _app.SpurChartIfMaxMhz = Math.Max(hiIf, loIf + 100.0);
        }
        else
        {
            double loSpec = Math.Min(_lastSpurResult.SpectrumMinMhz, Math.Max(0.0, targetF - pad));
            double hiSpec = Math.Max(_lastSpurResult.SpectrumMaxMhz, targetF + pad);
            _app.SpurSpectrumMinMhz = loSpec;
            _app.SpurSpectrumMaxMhz = Math.Max(hiSpec, loSpec + 100.0);
        }

        _app.SelectedSpurFormula = info.NearestFormula;
        _app.SetStatus(Pick(
            $"左图已缩放并定位至 {cell.M}×{cell.N} ({info.NearestFormula} ≈ {FormatKpiFreq(targetF)})",
            $"Zoomed left chart to {cell.M}×{cell.N} ({info.NearestFormula} ≈ {FormatKpiFreq(targetF)})"), StatusSeverity.Info);
        _app.NotifyShellMeta();
        Refresh();
    }

    private void UpdateSpurSplitBounds()
    {
        double hostW = Parent is FrameworkElement fe && fe.ActualWidth > 1.0 ? fe.ActualWidth : ActualWidth;
        if (hostW <= 1.0) return;
        double avail = Math.Max(hostW - 36.0, 480.0);
        double minLeft = Math.Min(420.0, Math.Floor(avail * 0.48));
        double minRight = Math.Min(330.0, Math.Floor(avail * 0.38));
        SpurLeftCol.MinWidth = minLeft;
        SpurRightCol.MinWidth = minRight;
        SpurRightCol.MaxWidth = Math.Max(minRight, avail - minLeft);
    }

    private void SpurPresetCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || _activeMixerStageIdx < 0 || SpurPresetCombo.SelectedIndex < 0) return;
        SpurMatrix.CancelEdit();
        int idx = Math.Clamp(SpurPresetCombo.SelectedIndex, 0, PresetOrder.Length - 1);
        var chosen = PresetOrder[idx];
        if (chosen == MixerSpurTablePreset.Custom)
            _app.SpurMatrixEditBaseline = true;
        _app.SetMixerSpurTablePreset(_activeMixerStageIdx, chosen);
    }

    private void SpurMatrixModeCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || SpurMatrixModeCombo.SelectedIndex < 0) return;
        SpurMatrix.CancelEdit();
        bool edit = SpurMatrixModeCombo.SelectedIndex == 0;
        if (_app.SpurMatrixEditBaseline != edit)
        {
            _app.SpurMatrixEditBaseline = edit;
            if (_activeMixerStageIdx >= 0 && _activeMixerStageIdx < _app.Project.Stages.Count
                && _app.Project.Stages[_activeMixerStageIdx].Mixer is { } mixer
                && _lastActiveSpurConfig != null)
            {
                RefreshSpurMatrixPanel(_activeMixerStageIdx, mixer, _lastActiveSpurConfig);
            }
        }
    }

    private void CommitRefPowers()
    {
        if (_syncing || _activeMixerStageIdx < 0) return;
        if (UiHelpers.TryParseDouble(RefRfBox.Text, out double rRf)
            && UiHelpers.TryParseDouble(RefLoBox.Text, out double rLo))
        {
            _app.SetMixerSpurTableRefPowers(_activeMixerStageIdx, rRf, rLo);
        }
    }

    private void RefPowerBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitRefPowers();
            _syncing = true;
            Keyboard.ClearFocus();
            _syncing = false;
            Refresh();
        }
    }

    private void RefPowerBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_syncing) { CommitRefPowers(); Refresh(); }
    }

    private void ResetSpurMatrix_Click(object sender, RoutedEventArgs e)
    {
        if (_activeMixerStageIdx < 0) return;
        SpurMatrix.CancelEdit();
        _app.ResetMixerSpurTable(_activeMixerStageIdx);
    }
}
