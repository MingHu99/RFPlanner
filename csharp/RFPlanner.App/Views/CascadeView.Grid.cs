using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class CascadeView
{
    internal sealed class CascadeRowVm : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Set(ref string field, string value, [CallerMemberName] string? prop = null)
        {
            if (field == value) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
        }

        private int _stageIndex;
        public int StageIndex { get => _stageIndex; set { if (_stageIndex != value) { _stageIndex = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StageIndex))); } } }

        private string _idxLabel = "", _nameAndPart = "", _group = "", _gain = "", _nf = "";
        private string _cumGain = "", _cumNf = "", _cumIip3 = "", _cumIip2 = "", _cumOp1 = "";
        private string _pin = "", _pout = "", _backoff = "", _freqIn = "", _freqOut = "";
        private string _nfPct = "", _nfDb = "", _iip3Pct = "", _stageOip3 = "", _stageOp1 = "", _statusText = "", _statusTip = "", _reason = "";
        private int _statusLevel;
        private Visibility _attenTuneVisibility = Visibility.Collapsed;
        private bool _attenTuneEnabled = true;
        private string _attenInputText = "", _attenMinusTip = "", _attenPlusTip = "", _attenBoxTip = "";

        public string IdxLabel { get => _idxLabel; set => Set(ref _idxLabel, value); }
        public string NameAndPart { get => _nameAndPart; set => Set(ref _nameAndPart, value); }
        public string Group { get => _group; set => Set(ref _group, value); }
        public string Gain { get => _gain; set => Set(ref _gain, value); }
        public string Nf { get => _nf; set => Set(ref _nf, value); }
        public string CumGain { get => _cumGain; set => Set(ref _cumGain, value); }
        public string CumNf { get => _cumNf; set => Set(ref _cumNf, value); }
        public string CumIip3 { get => _cumIip3; set => Set(ref _cumIip3, value); }
        public string CumIip2 { get => _cumIip2; set => Set(ref _cumIip2, value); }
        public string CumOp1 { get => _cumOp1; set => Set(ref _cumOp1, value); }
        public string Pin { get => _pin; set => Set(ref _pin, value); }
        public string Pout { get => _pout; set => Set(ref _pout, value); }
        public string Backoff { get => _backoff; set => Set(ref _backoff, value); }
        public string FreqIn { get => _freqIn; set => Set(ref _freqIn, value); }
        public string FreqOut { get => _freqOut; set => Set(ref _freqOut, value); }
        public string NfPct { get => _nfPct; set => Set(ref _nfPct, value); }
        public string NfDb { get => _nfDb; set => Set(ref _nfDb, value); }
        public string Iip3Pct { get => _iip3Pct; set => Set(ref _iip3Pct, value); }
        public string StageOip3 { get => _stageOip3; set => Set(ref _stageOip3, value); }
        public string StageOp1 { get => _stageOp1; set => Set(ref _stageOp1, value); }
        public string StatusText { get => _statusText; set => Set(ref _statusText, value); }
        public string StatusTip { get => _statusTip; set => Set(ref _statusTip, value); }
        public int StatusLevel
        {
            get => _statusLevel;
            set { if (_statusLevel != value) { _statusLevel = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusLevel))); } }
        }
        public string Reason { get => _reason; set => Set(ref _reason, value); }

        // Numeric sort backing properties so DataGrid header clicks sort numerically instead of lexicographically.
        public double SortGain { get; private set; }
        public double SortNf { get; private set; }
        public double SortStageOip3 { get; private set; }
        public double SortStageOp1 { get; private set; }
        public double SortCumGain { get; private set; }
        public double SortCumNf { get; private set; }
        public double SortCumIip3 { get; private set; }
        public double SortCumIip2 { get; private set; }
        public double SortCumOp1 { get; private set; }
        public double SortPin { get; private set; }
        public double SortPout { get; private set; }
        public double SortBackoff { get; private set; }
        public double SortFreqIn { get; private set; }
        public double SortFreqOut { get; private set; }
        public double SortNfPct { get; private set; }
        public double SortNfDb { get; private set; }
        public double SortIip3Pct { get; private set; }
        public int SortStatus { get; private set; }

        public Visibility AttenTuneVisibility
        {
            get => _attenTuneVisibility;
            set { if (_attenTuneVisibility != value) { _attenTuneVisibility = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AttenTuneVisibility))); } }
        }
        public bool AttenTuneEnabled
        {
            get => _attenTuneEnabled;
            set { if (_attenTuneEnabled != value) { _attenTuneEnabled = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AttenTuneEnabled))); } }
        }
        public string AttenInputText { get => _attenInputText; set => Set(ref _attenInputText, value); }
        public string AttenMinusTip { get => _attenMinusTip; set => Set(ref _attenMinusTip, value); }
        public string AttenPlusTip { get => _attenPlusTip; set => Set(ref _attenPlusTip, value); }
        public string AttenBoxTip { get => _attenBoxTip; set => Set(ref _attenBoxTip, value); }
        public double AttenStepDb { get; private set; } = 1.0;

        private static string FormatAtten(double attDb) =>
            Math.Abs(attDb * 10.0 - Math.Round(attDb * 10.0)) < 1e-4
                ? attDb.ToString("F1", CultureInfo.InvariantCulture)
                : attDb.ToString("F2", CultureInfo.InvariantCulture);

        public void UpdateFrom(int idx, StageResult s, bool isTx = false, bool hasS2p = false)
        {
            StageIndex = idx;
            IdxLabel = $"S{s.Index}";
            string sfbTag = s.Kind == StageKind.SwitchFilterBank
                ? (s.SfbAllDisabled ? Pick(" [无启用通道]", " [No Active Ch]") : $" [{s.ActiveSfbChannelName} {s.ActiveSfbChannelRange}]")
                : "";
            string s2pTag = hasS2p ? " [S2P]" : "";
            NameAndPart = $"{s.Name}{sfbTag}{s2pTag}  ({s.PartNumber})";
            Group = s.Group;
            Gain = s.Bypassed ? "BYP" : $"{s.StageGainDb:+0.0;-0.0;0.0}";
            Nf = $"{s.StageNfDb:F2}";
            CumGain = $"{s.CumGainDb:+0.0;-0.0;0.0}";
            CumNf = $"{s.CumNfDb:F2}";
            CumIip3 = CascadeEngine.FormatOpt(isTx ? s.CumOip3Dbm : s.CumIip3Dbm);
            CumIip2 = CascadeEngine.FormatOpt(isTx ? s.CumOip2Dbm : s.CumIip2Dbm);
            CumOp1 = CascadeEngine.FormatOpt(s.CumOp1dbDbm);
            Pin = $"{s.PinDbm:+0.0;-0.0;0.0}";
            Pout = $"{s.PoutDbm:+0.0;-0.0;0.0}";
            Backoff = CascadeEngine.FormatOpt(s.BackoffToP1db);
            FreqIn = CascadeEngine.FormatFreq(s.FreqInMhz);
            FreqOut = CascadeEngine.FormatFreq(s.FreqOutMhz);
            NfPct = $"{s.NfContributionPct:F1}%";
            NfDb = $"+{s.NfContributionDb:F2}";
            Iip3Pct = $"{s.Iip3ContributionPct:F1}%";
            StageOip3 = CascadeEngine.FormatOpt(s.StageOip3Dbm);
            StageOp1 = CascadeEngine.FormatOpt(s.StageOp1dbDbm);
            SortGain = s.Bypassed ? 0.0 : s.StageGainDb;
            SortNf = s.StageNfDb;
            SortStageOip3 = s.StageOip3Dbm ?? double.PositiveInfinity;
            SortStageOp1 = s.StageOp1dbDbm ?? double.PositiveInfinity;
            SortCumGain = s.CumGainDb;
            SortCumNf = s.CumNfDb;
            SortCumIip3 = (isTx ? s.CumOip3Dbm : s.CumIip3Dbm) ?? double.PositiveInfinity;
            SortCumIip2 = (isTx ? s.CumOip2Dbm : s.CumIip2Dbm) ?? double.PositiveInfinity;
            SortCumOp1 = s.CumOp1dbDbm ?? double.PositiveInfinity;
            SortPin = s.PinDbm;
            SortPout = s.PoutDbm;
            SortBackoff = s.BackoffToP1db ?? double.PositiveInfinity;
            SortFreqIn = s.FreqInMhz;
            SortFreqOut = s.FreqOutMhz;
            SortNfPct = s.NfContributionPct;
            SortNfDb = s.NfContributionDb;
            SortIip3Pct = s.Iip3ContributionPct;
            StatusText = ResolveStageStatusLabel(s, shortForm: false);
            StatusLevel = s.Bypassed ? 1
                : (s.ArchitectureWarning != null || s.SfbAllDisabled || s.Status == LevelStatus.Overloaded) ? 3
                : (s.LimiterClamped || s.Status == LevelStatus.NearCompression || s.SfbOutOfBand) ? 2
                : 0;
            SortStatus = StatusLevel;
            Reason = s.StatusReason ?? (s.NfContributionPct >= 30.0
                ? Pick("主导噪声贡献级", "Dominant NF contributor")
                : s.Iip3ContributionPct >= 30.0
                    ? Pick("主导三阶交调级", "Dominant IMD3 contributor")
                    : Pick("正常", "OK"));
            StatusTip = string.IsNullOrWhiteSpace(s.StatusReason) ? StatusText : $"{StatusText} · {s.StatusReason}";

            bool tunableAtt = s.Kind == StageKind.Attenuator && s.EffectiveAttenuatorType.IsTunable();
            AttenTuneVisibility = tunableAtt ? Visibility.Visible : Visibility.Collapsed;
            AttenTuneEnabled = tunableAtt && !s.Bypassed;
            AttenStepDb = s.AttenStepDb > 0.0 ? s.AttenStepDb : 1.0;
            if (tunableAtt)
            {
                double attDb = s.Bypassed ? 0.0 : Math.Max(-s.StageGainDb, 0.0);
                AttenInputText = FormatAtten(attDb);
                if (s.EffectiveAttenuatorType == AttenuatorType.Vva)
                {
                    string vStr = s.VvaControlVoltageV.HasValue
                        ? (s.VvaOutOfCurveRange
                            ? Pick($" · Vctrl ≈ {s.VvaControlVoltageV.Value:0.##} V（超曲线范围）", $" · Vctrl ≈ {s.VvaControlVoltageV.Value:0.##} V (out of curve)")
                            : $" · Vctrl = {s.VvaControlVoltageV.Value:0.##} V")
                        : "";
                    AttenMinusTip = Pick("微调减小压控衰减（提高链路增益）", "Nudge VVA attenuation down (higher gain)");
                    AttenPlusTip = Pick("微调增大压控衰减（降低输出电平）", "Nudge VVA attenuation up (lower level)");
                    AttenBoxTip = Pick(
                        $"压控衰减器 VVA · 连续压控曲线{vStr} · 输入任意衰减量(dB)回车生效",
                        $"Voltage-Variable Attenuator (VVA) · Continuous curve{vStr} · Enter any dB value");
                }
                else
                {
                    AttenMinusTip = Pick($"减少衰减 {AttenStepDb:0.##} dB（提高链路增益）", $"Decrease attenuation by {AttenStepDb:0.##} dB (higher gain)");
                    AttenPlusTip = Pick($"增加衰减 {AttenStepDb:0.##} dB（降低输出电平）", $"Increase attenuation by {AttenStepDb:0.##} dB (lower level)");
                    AttenBoxTip = Pick(
                        $"{s.EffectiveAttenuatorType.DisplayName()} · 步进 {AttenStepDb:0.##} dB · 输入衰减量(dB)回车生效，↑/↓ 步进",
                        $"{s.EffectiveAttenuatorType.DisplayName()} · Step {AttenStepDb:0.##} dB · Enter dB or use ↑/↓");
                }
            }
            else
            {
                AttenInputText = "";
                AttenMinusTip = "";
                AttenPlusTip = "";
                AttenBoxTip = "";
            }
        }
    }

    internal static readonly string[] DefaultDetailColumnKeys =
    [
        "gain", "nf", "nf_pct", "op1", "oip3", "ip3_pct", "pout"
    ];

    private sealed record DetailColumnSpec(string Key, DataGridColumn Column, Func<string> Label);
    private List<DetailColumnSpec> _detailColumns = new();
    private readonly HashSet<string> _visibleDetailColumnKeys = new(StringComparer.OrdinalIgnoreCase);

    private void InitDetailColumnSelector()
    {
        _detailColumns =
        [
            new("gain", ColPanGain, () => Pick("增益 G", "Gain (G)")),
            new("nf", ColPanNf, () => Pick("噪声系数 NF", "Noise Figure (NF)")),
            new("nf_pct", ColDetNfPct, () => Pick("NF 影响度", "NF Impact %")),
            new("op1", ColPanStageOp1, () => Pick("输出 P-1 (OP1dB)", "OP1dB")),
            new("oip3", ColPanOip3, () => Pick("输出三阶截点 OIP3", "OIP3")),
            new("ip3_pct", ColDetIp3Pct, () => Pick("IP3 影响度", "IP3 Impact %")),
            new("pout", ColDetPout, () => Pick("输出功率 Pout", "Output Pout")),
            new("pin", ColDetPin, () => Pick("输入功率 Pin", "Input Pin")),
            new("p1_margin", ColDetBackoff, () => Pick("P1 裕量", "P1 Margin")),
            new("cum_gain", ColDetCumGain, () => Pick("级联 ∑G", "Cascade ∑G")),
            new("cum_nf", ColDetCumNf, () => Pick("级联 ∑NF", "Cascade ∑NF")),
            new("cum_ip3", ColCumIip3, () => Pick("级联 ∑IP3", "Cascade ∑IP3")),
            new("cum_ip2", ColCumIip2, () => Pick("级联 ∑IP2", "Cascade ∑IP2")),
            new("cum_op1", ColDetCumOp1, () => Pick("级联 ∑OP1dB", "Cascade ∑OP1dB")),
            new("nf_db", ColDetNfDb, () => Pick("NF 恶化 ΔNF", "NF Delta (ΔNF)")),
            new("freq_in", ColDetFreqIn, () => Pick("输入频率", "Freq In")),
            new("freq_out", ColDetFreqOut, () => Pick("输出频率", "Freq Out")),
            new("group", ColDetGroup, () => Pick("分组", "Group")),
            new("reason", ColDetReason, () => Pick("诊断说明", "Diagnostics"))
        ];

        _visibleDetailColumnKeys.Clear();
        var saved = _app.Preferences.CascadeDetailColumns;
        if (saved != null && saved.Count > 0)
        {
            foreach (var k in saved)
            {
                if (_detailColumns.Any(c => string.Equals(c.Key, k, StringComparison.OrdinalIgnoreCase)))
                    _visibleDetailColumnKeys.Add(k);
            }
        }
        if (_visibleDetailColumnKeys.Count == 0)
        {
            foreach (var k in DefaultDetailColumnKeys)
                _visibleDetailColumnKeys.Add(k);
        }

        ApplyDetailColumnVisibility();
        RebuildDetailColumnCheckboxes();
    }

    internal void SetDetailColumnVisible(string key, bool visible, bool persist = true)
    {
        if (visible) _visibleDetailColumnKeys.Add(key);
        else _visibleDetailColumnKeys.Remove(key);
        ApplyDetailColumnVisibility();
        if (persist) PersistDetailColumnSelection();
    }

    private void ApplyDetailColumnVisibility()
    {
        foreach (var spec in _detailColumns)
            spec.Column.Visibility = _visibleDetailColumnKeys.Contains(spec.Key) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PersistDetailColumnSelection()
    {
        _app.Preferences.CascadeDetailColumns = _detailColumns
            .Where(c => _visibleDetailColumnKeys.Contains(c.Key))
            .Select(c => c.Key)
            .ToList();
        _app.Preferences.Save();
    }

    private void RebuildDetailColumnCheckboxes()
    {
        if (DetailColumnsCheckGrid == null) return;
        DetailColumnsCheckGrid.Children.Clear();
        foreach (var spec in _detailColumns)
        {
            string key = spec.Key;
            var cb = new CheckBox
            {
                Content = spec.Label(),
                IsChecked = _visibleDetailColumnKeys.Contains(key),
                FontSize = 11.5,
                Margin = new Thickness(0, 3, 6, 3),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            cb.SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
            cb.Checked += (_, _) => SetDetailColumnVisible(key, true);
            cb.Unchecked += (_, _) => SetDetailColumnVisible(key, false);
            DetailColumnsCheckGrid.Children.Add(cb);
        }
    }

    private void DetailColumnsBtn_Click(object s, RoutedEventArgs e)
    {
        RebuildDetailColumnCheckboxes();
        DetailColumnsPopup.IsOpen = !DetailColumnsPopup.IsOpen;
    }

    private void DetailColsResetDefault_Click(object s, RoutedEventArgs e)
    {
        _visibleDetailColumnKeys.Clear();
        foreach (var k in DefaultDetailColumnKeys) _visibleDetailColumnKeys.Add(k);
        ApplyDetailColumnVisibility();
        RebuildDetailColumnCheckboxes();
        _app.Preferences.CascadeDetailColumns = null;
        _app.Preferences.Save();
    }

    private void DetailColsSelectAll_Click(object s, RoutedEventArgs e)
    {
        _visibleDetailColumnKeys.Clear();
        foreach (var spec in _detailColumns) _visibleDetailColumnKeys.Add(spec.Key);
        ApplyDetailColumnVisibility();
        RebuildDetailColumnCheckboxes();
        PersistDetailColumnSelection();
    }

    private DataGrid? ActiveStageGrid => _app.ShowStateCompare || _app.TableMode == TableViewMode.SystemSummary
        ? null
        : GridPanoramic;

    private void RefreshTableModeButtons()
    {
        var active = (Style)FindResource("SegmentedBtnActive");
        var mini = (Style)FindResource("SegmentedBtn");
        var compactAct = (Style)FindResource("CompactActivePillButton");
        var compactNorm = (Style)FindResource("CompactPillButton");
        bool showCmp = _app.ShowStateCompare;
        bool isSummary = !showCmp && _app.TableMode == TableViewMode.SystemSummary;
        bool isDetail = !showCmp && !isSummary;

        TabSummaryBtn.Style = isSummary ? active : mini;
        TabPanoramicBtn.Style = isDetail ? active : mini;
        StateCompareToggleBtn.Style = showCmp ? compactAct : compactNorm;
        DetailColumnsBtn.Visibility = isDetail ? Visibility.Visible : Visibility.Collapsed;
        if (!isDetail) DetailColumnsPopup.IsOpen = false;

        static Visibility Vis(bool b) => b ? Visibility.Visible : Visibility.Collapsed;

        StateCompareContainer.Visibility = Vis(showCmp);
        SystemSummaryScroll.Visibility = Vis(isSummary);
        GridPanoramic.Visibility = Vis(isDetail);
    }

    private void SyncActiveStageGridSelection()
    {
        var grid = ActiveStageGrid;
        if (grid == null) return;
        _syncingSelection = true;
        try
        {
            var target = _gridRows.FirstOrDefault(r => r.StageIndex == _app.SelectedStageIndex);
            if (target != null && !ReferenceEquals(grid.SelectedItem, target))
            {
                grid.SelectedItem = target;
                if (grid.Visibility == Visibility.Visible)
                    grid.ScrollIntoView(target);
            }
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private bool IsGroupCol(DataGridColumn? col) => ReferenceEquals(col, ColDetGroup);
    private bool IsGainCol(DataGridColumn? col) => ReferenceEquals(col, ColPanGain);
    private bool IsNfCol(DataGridColumn? col) => ReferenceEquals(col, ColPanNf);
    private bool IsOip3Col(DataGridColumn? col) => ReferenceEquals(col, ColPanOip3);
    private bool IsOp1Col(DataGridColumn? col) => ReferenceEquals(col, ColPanStageOp1);

    private bool CanInlineEdit(int stageIdx, DataGridColumn? col)
    {
        if (col == null || col.IsReadOnly || stageIdx < 0 || stageIdx >= _app.Project.Stages.Count)
            return false;
        var s = _app.Project.Stages[stageIdx];
        var ev = _app.GetCachedEval();
        bool bypassed = stageIdx < ev.Stages.Count && ev.Stages[stageIdx].Bypassed;

        if (IsGroupCol(col)) return true;
        if (bypassed) return false;
        if (IsGainCol(col)) return s.Kind != StageKind.SwitchFilterBank;
        if (IsNfCol(col)) return !s.Kind.IsPassive();
        if (IsOip3Col(col) || IsOp1Col(col)) return true;
        return false;
    }

    private void StageGrid_BeginningEdit(object sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row.Item is not CascadeRowVm row) { e.Cancel = true; return; }
        int idx = row.StageIndex;
        if (CanInlineEdit(idx, e.Column)) return;

        e.Cancel = true;
        if (idx >= 0 && idx < _app.Project.Stages.Count)
        {
            var s = _app.Project.Stages[idx];
            if (IsNfCol(e.Column) && s.Kind.IsPassive())
            {
                _app.StatusMessage = Pick("无源器件噪声系数自动等于物理插损，请直接修改 G(dB) 或衰减量", "Passive stage NF is derived from physical loss; edit G (dB) or attenuation directly.");
                _app.Notify();
            }
            else if (IsGainCol(e.Column) && s.Kind == StageKind.SwitchFilterBank)
            {
                _app.StatusMessage = Pick("开关滤波组插损由当前选通通道决定，请双击器件名配置各通道", "SFB insertion loss is set by the active channel; double-click stage name to edit channels.");
                _app.Notify();
            }
        }
    }

    private string? _gridEditInitialText;

    private void StageGrid_PreparingCellForEdit(object sender, DataGridPreparingCellForEditEventArgs e)
    {
        if (e.EditingElement is TextBox tb)
        {
            string? fullPrecision = null;
            if (e.Row.Item is CascadeRowVm row && row.StageIndex >= 0 && row.StageIndex < _app.Project.Stages.Count)
            {
                var ev = _app.GetCachedEval();
                var st = _app.Project.Stages[row.StageIndex];
                var sr = row.StageIndex < ev.Stages.Count ? ev.Stages[row.StageIndex] : null;
                var inv = CultureInfo.InvariantCulture;
                if (IsGroupCol(e.Column)) fullPrecision = st.Group ?? "";
                else if (IsGainCol(e.Column)) fullPrecision = (sr?.StageGainDb ?? st.GainDb).ToString("G15", inv);
                else if (IsNfCol(e.Column)) fullPrecision = (sr?.StageNfDb ?? st.NfDb).ToString("G15", inv);
                else if (IsOip3Col(e.Column)) fullPrecision = (sr?.StageOip3Dbm ?? st.Oip3Dbm)?.ToString("G15", inv) ?? "";
                else if (IsOp1Col(e.Column)) fullPrecision = (sr?.StageOp1dbDbm ?? st.Op1dbDbm)?.ToString("G15", inv) ?? "";
            }

            if (fullPrecision != null)
            {
                tb.Text = fullPrecision;
            }
            else
            {
                string txt = (tb.Text ?? "").Trim();
                if (txt == "—") tb.Text = "";
                else if (txt.StartsWith('+')) tb.Text = txt[1..];
            }
            _gridEditInitialText = (tb.Text ?? "").Trim();
            tb.SelectAll();
        }
    }

    private void StageGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (_syncing || e.EditAction != DataGridEditAction.Commit) return;
        if (e.Row.Item is not CascadeRowVm row) return;
        int idx = row.StageIndex;
        var col = e.Column;
        string raw = (e.EditingElement as TextBox)?.Text?.Trim() ?? "";
        string? initial = _gridEditInitialText;
        _gridEditInitialText = null;

        // Commit synchronously so Ctrl+S / Close / Export via CommitFocusedUiEdits never loses in-flight inline edits!
        if (initial != null && string.Equals(raw, initial, StringComparison.Ordinal))
        {
            // Untouched edit buffer: restore formatted display without mutating model or marking dirty
            Dispatcher.BeginInvoke(() => RefreshSingleGridRow(idx));
            return;
        }
        ApplyInlineCellEdit(idx, col, raw);
    }

    private void RefreshSingleGridRow(int idx)
    {
        var ev = _app.GetCachedEval();
        if (idx >= 0 && idx < _gridRows.Count && idx < ev.Stages.Count)
        {
            bool hasS2p = idx < _app.Project.Stages.Count && _app.S2pMap.ContainsKey(_app.Project.Stages[idx].Id);
            _gridRows[idx].UpdateFrom(idx, ev.Stages[idx], ev.Summary.Direction == ChainDirection.Transmit, hasS2p);
        }
    }

    private void ApplyInlineCellEdit(int idx, DataGridColumn col, string raw)
    {
        if (idx < 0 || idx >= _app.Project.Stages.Count) return;

        bool changed = false;
        bool invalidNumeric = false;
        if (IsGroupCol(col))
        {
            changed = _app.SetStageGroupInline(idx, raw);
        }
        else if (IsGainCol(col))
        {
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double g) && double.IsFinite(g))
                changed = _app.SetStageGainInline(idx, g);
            else invalidNumeric = true;
        }
        else if (IsNfCol(col))
        {
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double nf) && double.IsFinite(nf))
                changed = _app.SetStageNfInline(idx, nf);
            else invalidNumeric = true;
        }
        else if (IsOip3Col(col))
        {
            if (string.IsNullOrWhiteSpace(raw) || raw == "—")
                changed = _app.SetStageOip3Inline(idx, null);
            else if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double oip3) && double.IsFinite(oip3))
                changed = _app.SetStageOip3Inline(idx, oip3);
            else invalidNumeric = true;
        }
        else if (IsOp1Col(col))
        {
            if (string.IsNullOrWhiteSpace(raw) || raw == "—")
                changed = _app.SetStageOp1dbInline(idx, null);
            else if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double op1) && double.IsFinite(op1))
                changed = _app.SetStageOp1dbInline(idx, op1);
            else invalidNumeric = true;
        }

        if (invalidNumeric)
        {
            _app.StatusMessage = Pick($"无效数值「{raw}」，已恢复原值", $"Invalid value \"{raw}\"; restored previous value.");
            _app.Notify();
        }

        // Always re-apply formatted/clamped cell text AFTER WPF finishes its synchronous TwoWay CommitEdit pushback,
        // so raw inputs like "6" on a passive stage (clamped to -6.0) or "" on OIP3 (normalized to "—") never overwrite the display.
        Dispatcher.BeginInvoke(() => RefreshSingleGridRow(idx));
    }

    private int SelectedGridStageIndex() =>
        ActiveStageGrid?.SelectedItem is CascadeRowVm row ? row.StageIndex : -1;

    private void StageGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || _syncingSelection || !ReferenceEquals(sender, ActiveStageGrid)) return;
        int idx = SelectedGridStageIndex();
        if (idx >= 0 && idx != _app.SelectedStageIndex)
            _app.SelectStage(idx);
    }

    private void StageGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        var dep = e.OriginalSource as DependencyObject;
        if (FindVisualAncestor<Button>(dep) != null || FindVisualAncestor<TextBox>(dep) != null)
            return;

        var row = FindVisualAncestor<DataGridRow>(dep);
        if (row?.Item is not CascadeRowVm r) return;
        int stageIdx = r.StageIndex;
        var cell = FindVisualAncestor<DataGridCell>(dep);
        if (cell != null && stageIdx >= 0 && CanInlineEdit(stageIdx, cell.Column))
        {
            if (!cell.IsEditing) grid.BeginEdit(e);
            return;
        }

        if (stageIdx >= 0)
            OpenStageEditor(stageIdx);
    }

    private void StopDoubleClick_Preview(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void RowAttenMinus_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.Tag is int idx && idx >= 0 && idx < _app.Project.Stages.Count)
        {
            double step = _app.Project.Stages[idx].EffectiveAttenStepDb();
            _app.StepAttenuationAt(idx, -step);
        }
    }

    private void RowAttenPlus_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.Tag is int idx && idx >= 0 && idx < _app.Project.Stages.Count)
        {
            double step = _app.Project.Stages[idx].EffectiveAttenStepDb();
            _app.StepAttenuationAt(idx, step);
        }
    }

    private void AttenBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox tb) tb.SelectAll();
    }

    private void AttenBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox tb) CommitAttenBox(tb);
    }

    private void AttenBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb || tb.Tag is not int idx) return;
        if (e.Key == Key.Enter)
        {
            CommitAttenBox(tb);
            tb.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            RestoreAttenBox(tb);
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Up && idx >= 0 && idx < _app.Project.Stages.Count)
        {
            _app.StepAttenuationAt(idx, _app.Project.Stages[idx].EffectiveAttenStepDb());
            RestoreAttenBox(tb);
            tb.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && idx >= 0 && idx < _app.Project.Stages.Count)
        {
            _app.StepAttenuationAt(idx, -_app.Project.Stages[idx].EffectiveAttenStepDb());
            RestoreAttenBox(tb);
            tb.SelectAll();
            e.Handled = true;
        }
    }

    private void CommitAttenBox(TextBox tb)
    {
        if (_syncing || tb.Tag is not int idx) return;
        string raw = (tb.Text ?? "").Trim();
        if (idx >= 0 && idx < _gridRows.Count && raw == _gridRows[idx].AttenInputText)
            return;

        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) && double.IsFinite(val))
        {
            _app.SetAttenuationAt(idx, val);
        }
        else
        {
            _app.StatusMessage = Pick($"无效衰减值「{raw}」，请输入有效数字 (dB)", $"Invalid attenuation \"{raw}\"; enter a finite number (dB).");
            _app.Notify();
        }
        RestoreAttenBox(tb);
    }

    private void RestoreAttenBox(TextBox tb)
    {
        if (tb.Tag is int idx && idx >= 0 && idx < _gridRows.Count)
        {
            string expected = _gridRows[idx].AttenInputText;
            if (tb.Text != expected) tb.Text = expected;
        }
    }

    private void StageDataGridRow_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGridRow row && row.Item is CascadeRowVm vm)
        {
            row.IsSelected = true;
            if (ActiveStageGrid is DataGrid dg && !ReferenceEquals(dg.SelectedItem, vm))
                dg.SelectedItem = vm;
            if (vm.StageIndex >= 0 && vm.StageIndex < _app.Project.Stages.Count && _app.SelectedStageIndex != vm.StageIndex)
                _app.SelectStage(vm.StageIndex);
        }
    }

    private void RowCtxEdit_Click(object s, RoutedEventArgs e)
    {
        int idx = SelectedGridStageIndex();
        if (idx >= 0) OpenStageEditor(idx);
    }

    private void RowCtxReplaceFromLib_Click(object s, RoutedEventArgs e)
    {
        int idx = SelectedGridStageIndex();
        if (idx >= 0) ReplaceStageFromLibrary(idx);
    }

    private void RowCtxBypass_Click(object s, RoutedEventArgs e)
    {
        int idx = SelectedGridStageIndex();
        if (idx >= 0) _app.ToggleBypassAt(idx);
    }

    private void RowCtxMovePrev_Click(object s, RoutedEventArgs e)
    {
        int idx = SelectedGridStageIndex();
        if (idx > 0) _app.MoveStage(idx, idx - 1);
    }

    private void RowCtxMoveNext_Click(object s, RoutedEventArgs e)
    {
        int idx = SelectedGridStageIndex();
        if (idx >= 0 && idx + 1 < _app.Project.Stages.Count) _app.MoveStage(idx, idx + 1);
    }

    private void RowCtxDup_Click(object s, RoutedEventArgs e)
    {
        int idx = SelectedGridStageIndex();
        if (idx >= 0)
        {
            _app.SelectStage(idx);
            _app.DuplicateSelectedStage();
        }
    }

    private void RowCtxDel_Click(object s, RoutedEventArgs e)
    {
        int idx = SelectedGridStageIndex();
        if (idx >= 0) _app.DeleteStageAt(idx);
    }
}
