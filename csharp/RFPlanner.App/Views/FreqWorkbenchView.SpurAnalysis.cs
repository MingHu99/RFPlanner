using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

/// <summary>
/// Active-mixer spur evaluation, WhatIF clean-window scanning &amp; safe candidate preview,
/// local analysis assumptions popup &amp; per-field amber override chips, LO drive edit, and chart interactions.
/// </summary>
public partial class FreqWorkbenchView
{
    private sealed class SpurRowVm : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Set(ref string field, string value, [CallerMemberName] string? prop = null)
        {
            if (field == value) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
        }

        private bool _isDesired;
        public bool IsDesired
        {
            get => _isDesired;
            set { if (_isDesired != value) { _isDesired = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDesired))); } }
        }

        private string _orderTag = "", _formula = "", _category = "", _centerFreq = "", _band = "", _dbc = "", _marginStr = "", _verdict = "", _marginVerdict = "", _detailTip = "";
        private int _verdictSeverity;
        public string OrderTag { get => _orderTag; set => Set(ref _orderTag, value); }
        public string Formula { get => _formula; set => Set(ref _formula, value); }
        public string Category { get => _category; set => Set(ref _category, value); }
        public string CenterFreq { get => _centerFreq; set => Set(ref _centerFreq, value); }
        public string Band { get => _band; set => Set(ref _band, value); }
        public string Dbc { get => _dbc; set => Set(ref _dbc, value); }
        public string MarginStr { get => _marginStr; set => Set(ref _marginStr, value); }
        public string Verdict { get => _verdict; set => Set(ref _verdict, value); }
        public string MarginVerdict { get => _marginVerdict; set => Set(ref _marginVerdict, value); }
        public string DetailTip { get => _detailTip; set => Set(ref _detailTip, value); }
        public double LevelDbcVal { get; private set; }
        public double MarginDbVal { get; private set; }
        public int MOrder { get; private set; }
        public int NOrder { get; private set; }
        public int VerdictSeverity
        {
            get => _verdictSeverity;
            set { if (_verdictSeverity != value) { _verdictSeverity = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VerdictSeverity))); } }
        }

        public void SetDesired(SpurAnalysisResult res, bool useGhz)
        {
            IsDesired = true;
            OrderTag = "1×1";
            MOrder = 1; NOrder = 1;
            Formula = $"★ {res.DesiredFormula}";
            Category = Pick("主信号", "Desired");
            double fc = 0.5 * (res.IfLowMhz + res.IfHighMhz);
            CenterFreq = useGhz ? $"{fc * 0.001:0.###}" : $"{fc:F0}";
            Band = FormatBand(res.IfLowMhz, res.IfHighMhz, useGhz);
            LevelDbcVal = 0.0;
            MarginDbVal = 999.0;
            Dbc = "0.0";
            MarginStr = "—";
            Verdict = $"{res.DesiredIfDbm:+0.0;-0.0;0.0} dBm";
            MarginVerdict = Pick($"主信号 {res.DesiredIfDbm:+0.0;-0.0;0.0} dBm", $"Desired {res.DesiredIfDbm:+0.0;-0.0;0.0} dBm");
            DetailTip = Pick(
                $"期望主信号 {res.DesiredFormula} · 中心 {CenterFreq} {(useGhz ? "GHz" : "MHz")} · 频段 {Band} · 电平 {res.DesiredIfDbm:+0.0;-0.0;0.0} dBm",
                $"Desired signal {res.DesiredFormula} · Center {CenterFreq} {(useGhz ? "GHz" : "MHz")} · Band {Band} · Level {res.DesiredIfDbm:+0.0;-0.0;0.0} dBm");
            VerdictSeverity = 0;
        }

        public void UpdateFrom(SpurProduct sp, bool useGhz, double thresholdDbc)
        {
            IsDesired = false;
            int absN = Math.Abs(sp.N);
            MOrder = sp.M; NOrder = absN;
            OrderTag = $"{sp.M}×{absN}";
            Formula = sp.Formula;
            Category = sp.InIfBand ? sp.Category : Pick($"[带外] {sp.Category}", $"[OOB] {sp.Category}");
            CenterFreq = useGhz ? $"{sp.SpurCenterMhz * 0.001:0.###}" : $"{sp.SpurCenterMhz:F0}";
            Band = FormatBand(sp.SpurMinMhz, sp.SpurMaxMhz, useGhz);
            LevelDbcVal = sp.LevelDbc;
            double margin = thresholdDbc - sp.LevelDbc;
            MarginDbVal = margin;
            Dbc = $"{sp.LevelDbc:F1}";
            MarginStr = $"{margin:+0.0;-0.0;0.0}";
            if (!sp.InIfBand)
            {
                Verdict = Pick("带外", "OOB");
                MarginVerdict = Pick($"{MarginStr} · 带外", $"{MarginStr} · OOB");
                VerdictSeverity = 0;
            }
            else if (!SpurEngine.IsSpurPassing(sp.LevelDbc, thresholdDbc))
            {
                Verdict = "FAIL";
                MarginVerdict = $"{MarginStr} · FAIL";
                VerdictSeverity = 2;
            }
            else if (sp.LevelDbc >= thresholdDbc - 10.0)
            {
                Verdict = Pick("临界", "Near");
                MarginVerdict = Pick($"{MarginStr} · 临界", $"{MarginStr} · Near");
                VerdictSeverity = 1;
            }
            else
            {
                Verdict = "PASS";
                MarginVerdict = $"{MarginStr} · PASS";
                VerdictSeverity = 0;
            }
            DetailTip = Pick(
                $"{OrderTag} {Formula} ({Category})\n中心 {CenterFreq} {(useGhz ? "GHz" : "MHz")} · 频段 {Band}\n电平 {Dbc} dBc · 裕量 {MarginStr} dB ({Verdict})",
                $"{OrderTag} {Formula} ({Category})\nCenter {CenterFreq} {(useGhz ? "GHz" : "MHz")} · Band {Band}\nLevel {Dbc} dBc · Margin {MarginStr} dB ({Verdict})");
        }
    }

    private void WireChartEvents()
    {
        SpurChart.WhatIfClickedIfMhz += ifMhz =>
        {
            if (_activeMixerStageIdx < 0) return;
            double span = Math.Max(_app.WhatIfScanStopMhz - _app.WhatIfScanStartMhz, SpurEngine.MinWhatIfScanSpanMhz);
            _candidateWhatIfMhz = Math.Round(ifMhz, span < 20.0 ? 3 : 1);
            UpdateWhatIfCandidateBanner();
            UpdateSpurHighlight();
        };
        SpurChart.SpectrumRangeChanged += (minMhz, maxMhz) =>
        {
            _app.SpurSpectrumMinMhz = minMhz;
            _app.SpurSpectrumMaxMhz = maxMhz;
            Refresh();
        };
        SpurChart.SpurChartRangeChanged += (rfMin, rfMax, ifMin, ifMax) =>
        {
            _app.SpurChartRfMinMhz = rfMin;
            _app.SpurChartRfMaxMhz = rfMax;
            _app.SpurChartIfMinMhz = ifMin;
            _app.SpurChartIfMaxMhz = ifMax;
            Refresh();
        };
        SpurChart.WhatIfRangeChanged += (sLo, sHi) =>
        {
            _app.WhatIfScanStartMhz = sLo;
            _app.WhatIfScanStopMhz = sHi;
            _app.WhatIfManualZoom = true;
            _app.MarkAnalysisSettingsChanged();
            Refresh();
        };
        SpurChart.FrequencyZoomResetRequested += ResetZoom;
        _app.RegisterChartCalloutSync("freq_spur", () => SpurChart.ExportPinnedCallouts("freq_spur"), SpurChart.ImportPinnedCallouts);
        SpurChart.PinnedCalloutsChanged += _app.NotifyChartCalloutsMutated;
    }

    private SpurAnalysisConfig RefreshSpurAnalysisCore(EvaluationResult eval, int stageIdx)
    {
        var baseCfg = SpurAnalysisConfig.FromChainMixer(_app.Project, eval, stageIdx)!;
        _activeMixerRefRfMhz = stageIdx < eval.Stages.Count ? eval.Stages[stageIdx].FreqInMhz : 0.5 * (baseCfg.RfStartMhz + baseCfg.RfStopMhz);
        _app.SpurIfCenterMhz = baseCfg.IfCenterMhz;
        if (!_app.SpurManualBandOverride) { _app.SpurRfStartMhz = baseCfg.RfStartMhz; _app.SpurRfStopMhz = baseCfg.RfStopMhz; }
        if (!_app.SpurManualBwOverride) _app.SpurIfBwMhz = baseCfg.IfBwMhz;
        if (!_app.SpurManualPreRejOverride) _app.SpurPreRejDb = baseCfg.RfFilterRejectionDb;
        if (!_app.SpurManualPowerOverride) _app.SpurRfInputDbm = baseCfg.RfInputDbm;
        _app.SpurLoDriveDbm = baseCfg.LoDriveDbm;

        var curStage = _app.Project.Stages[stageIdx];
        var curMixer = curStage.Mixer!;
        bool useGhz = UseGhz;
        bool isUp = curMixer.Mode.IsUpConversion();

        SpurBandColumn.Header = Pick($"频段 ({UnitSuffix})", $"Band ({UnitSuffix})");
        RfPortLbl.Text = isUp ? Pick("扫频 IF:", "Sweep IF:") : Pick("扫频 RF:", "Sweep RF:");
        IfPortLbl.Text = isUp ? Pick("RF通带:", "RF BW:") : Pick("IF通带:", "IF BW:");
        RfPowerLbl.Text = isUp ? "IF (dBm)" : "RF (dBm)";
        WhatIfScanLbl.Text = Loc.Get(isUp ? "Freq.WhatIfScanRfLbl" : "Freq.WhatIfScanLbl");
        PreRejLbl.Text = isUp ? Pick("后级抑制 (dB)", "Post-Filt (dB)") : Pick("预选 (dB)", "Preselect (dB)");
        PreRejBox.ToolTip = isUp
            ? Pick("混频器后级 RF 滤波镜像抑制量（局部假设）", "Post-mixer RF filter image rejection (local assumption)")
            : Pick("前级预选抑制量（局部假设）", "Upstream preselector rejection (local assumption)");

        bool effectiveAutoTrack = baseCfg.AutoTrackLo;
        double effRfCenter = 0.5 * (_app.SpurRfStartMhz + _app.SpurRfStopMhz);
        double shownIfMhz = baseCfg.IfCenterMhz;
        double shownLoMhz = baseCfg.LoFreqMhz;
        if (_app.SpurManualBandOverride)
        {
            if (effectiveAutoTrack)
            {
                shownIfMhz = Math.Max(baseCfg.IfCenterMhz, 0.1);
                shownLoMhz = SpurEngine.ComputeLoForTargetIf(effRfCenter, shownIfMhz, curMixer.Mode) ?? baseCfg.LoFreqMhz;
            }
            else
            {
                shownLoMhz = baseCfg.LoFreqMhz;
                shownIfMhz = Math.Max(SpurEngine.ComputeOutputFreq(effRfCenter, shownLoMhz, curMixer.Mode), 1e-4);
            }
            _app.SpurIfCenterMhz = shownIfMhz;
        }

        RebuildOverrideChips(baseCfg, isUp, useGhz);

        if (!_app.WhatIfManualZoom)
        {
            double rfLoCheck = Math.Min(_app.SpurRfStartMhz, _app.SpurRfStopMhz);
            double rfHiCheck = Math.Max(_app.SpurRfStartMhz, _app.SpurRfStopMhz);
            bool sweptCheck = effectiveAutoTrack && (rfHiCheck - rfLoCheck) > Math.Max(_app.SpurIfBwMhz * 1.05, 1e-4);
            double halfIfBwCheck = Math.Max(_app.SpurIfBwMhz * 0.5, 5e-6);
            bool scanAchievable = SpurEngine.IsIfAchievableAcrossSpan(rfLoCheck, rfHiCheck, _app.WhatIfScanStartMhz, curMixer.Mode, halfIfBwCheck, sweptCheck)
                || SpurEngine.IsIfAchievableAcrossSpan(rfLoCheck, rfHiCheck, _app.WhatIfScanStopMhz, curMixer.Mode, halfIfBwCheck, sweptCheck);
            bool coversActiveIf = shownIfMhz >= _app.WhatIfScanStartMhz && shownIfMhz <= _app.WhatIfScanStopMhz;
            if (!scanAchievable || !coversActiveIf)
                _app.CalibrateWhatIfScanRange(rfLoCheck, rfHiCheck, shownIfMhz, _app.SpurIfBwMhz, curMixer.Mode);
        }

        _syncing = true;
        if (!RfStartBox.IsKeyboardFocused) RfStartBox.Text = FormatBoxFreq(_app.SpurRfStartMhz);
        if (!RfStopBox.IsKeyboardFocused) RfStopBox.Text = FormatBoxFreq(_app.SpurRfStopMhz);
        if (!IfBwBox.IsKeyboardFocused) IfBwBox.Text = FormatBoxFreq(_app.SpurIfBwMhz);
        if (!RfPowerBox.IsKeyboardFocused) RfPowerBox.Text = _app.SpurRfInputDbm.ToString("F1", CultureInfo.InvariantCulture);
        if (!LoDriveBox.IsKeyboardFocused) LoDriveBox.Text = _app.SpurLoDriveDbm.ToString("F1", CultureInfo.InvariantCulture);
        if (!PreRejBox.IsKeyboardFocused) PreRejBox.Text = _app.SpurPreRejDb.ToString("0.##", CultureInfo.InvariantCulture);
        if (!WhatIfStartBox.IsKeyboardFocused) WhatIfStartBox.Text = FormatBoxFreq(_app.WhatIfScanStartMhz);
        if (!WhatIfStopBox.IsKeyboardFocused) WhatIfStopBox.Text = FormatBoxFreq(_app.WhatIfScanStopMhz);
        AssumptionsSummaryText.Text = Pick(
            $"扫频 {(isUp ? "IF" : "RF")} {FormatBand(_app.SpurRfStartMhz, _app.SpurRfStopMhz, useGhz)} {UnitSuffix}",
            $"Sweep {(isUp ? "IF" : "RF")} {FormatBand(_app.SpurRfStartMhz, _app.SpurRfStopMhz, useGhz)} {UnitSuffix}");
        AssumptionsSummaryText.ToolTip = Pick(
            $"{(isUp ? "扫频 IF" : "扫频 RF")}：{FormatBand(_app.SpurRfStartMhz, _app.SpurRfStopMhz, useGhz)} {UnitSuffix}\n{(isUp ? "输出带宽" : "中频带宽")}：{FormatKpiFreq(_app.SpurIfBwMhz)}\n输入功率 Pin：{_app.SpurRfInputDbm:+0.#;-0.#;0} dBm\n{(isUp ? "后级镜像抑" : "前级预选抑")}：{_app.SpurPreRejDb:0} dB",
            $"Sweep {(isUp ? "IF" : "RF")}: {FormatBand(_app.SpurRfStartMhz, _app.SpurRfStopMhz, useGhz)} {UnitSuffix}\n{(isUp ? "Output BW" : "IF BW")}: {FormatKpiFreq(_app.SpurIfBwMhz)}\nInput Pin: {_app.SpurRfInputDbm:+0.#;-0.#;0} dBm\n{(isUp ? "Post-filter Rej" : "Preselector Rej")}: {_app.SpurPreRejDb:0} dB");
        _syncing = false;

        var cfg = baseCfg.Clone();
        cfg.RfStartMhz = Math.Max(_app.SpurRfStartMhz, 1e-5);
        cfg.RfStopMhz = Math.Max(_app.SpurRfStopMhz, cfg.RfStartMhz + 1e-5);
        cfg.IfCenterMhz = Math.Max(shownIfMhz, 1e-5);
        cfg.LoFreqMhz = Math.Max(shownLoMhz, 1e-5);
        cfg.IfBwMhz = Math.Max(_app.SpurIfBwMhz, 1e-5);
        cfg.RfInputDbm = _app.SpurRfInputDbm;
        cfg.LoDriveDbm = _app.SpurLoDriveDbm;
        cfg.RfFilterRejectionDb = Math.Clamp(_app.SpurPreRejDb, 0.0, 120.0);
        cfg.AutoTrackLo = effectiveAutoTrack;
        cfg.MaxM = _app.SpurMaxOrder;
        cfg.MaxN = _app.SpurMaxOrder;
        cfg.MinDbcThreshold = SpurEngine.ComputeEvaluationMinDbcFloor(cfg.MinDbcThreshold, _app.WhatIfThresholdDbc);
        cfg.SpectrumMinOverrideMhz = _app.SpurSpectrumMinMhz;
        cfg.SpectrumMaxOverrideMhz = _app.SpurSpectrumMaxMhz;
        cfg.ChartRfMinOverrideMhz = _app.SpurChartRfMinMhz;
        cfg.ChartRfMaxOverrideMhz = _app.SpurChartRfMaxMhz;
        cfg.ChartIfMinOverrideMhz = _app.SpurChartIfMinMhz;
        cfg.ChartIfMaxOverrideMhz = _app.SpurChartIfMaxMhz;

        _lastActiveSpurConfig = cfg;
        var res = _app.GetCachedSpur(stageIdx, cfg);
        bool showWhatIf = _app.SpurChartViewMode == SpurChartMode.WhatIf;
        var whatIf = showWhatIf ? _app.GetCachedWhatIf(stageIdx, cfg) : null;
        _lastWhatIfResult = whatIf;
        _lastActiveIfMhz = cfg.IfCenterMhz;
        _lastSpurResult = res;

        double thrDbc = _app.WhatIfThresholdDbc;

        // WhatIF Best Clean Window Quick-Preview Button
        var bestWin = (showWhatIf && whatIf != null)
            ? whatIf.SpurFreeWindows.FirstOrDefault(w => w.RequiredLoMhz.HasValue)
            : null;
        if (bestWin != null)
        {
            double targetIf = bestWin.WidthMhz >= 2.0 ? Math.Round(bestWin.CenterMhz, 1) : Math.Round(bestWin.CenterMhz, 4);
            var verifyRounded = SpurEngine.EvaluateWhatIfCandidate(cfg, targetIf, thrDbc);
            if (!verifyRounded.IsAchievable || !verifyRounded.IsSpurFree)
                targetIf = bestWin.CenterMhz;
            double targetLo = SpurEngine.ComputeLoForTargetIf(0.5 * (cfg.RfStartMhz + cfg.RfStopMhz), targetIf, cfg.Mode) ?? bestWin.RequiredLoMhz!.Value;
            _bestWhatIfTargetMhz = targetIf;
            WhatIfBestWinBtn.Visibility = Visibility.Visible;
            WhatIfBestWinBtn.ToolTip = Pick(
                $"预览最宽洁净窗中心 {(isUp ? "RF" : "IF")} = {FormatKpiFreq(targetIf)}（LO = {FormatKpiFreq(targetLo)}，带宽 {FormatKpiFreq(bestWin.WidthMhz)}）",
                $"Preview widest clean window center {(isUp ? "RF" : "IF")} = {FormatKpiFreq(targetIf)} (LO = {FormatKpiFreq(targetLo)}, Width {FormatKpiFreq(bestWin.WidthMhz)})");
        }
        else
        {
            _bestWhatIfTargetMhz = null;
            WhatIfBestWinBtn.Visibility = Visibility.Collapsed;
        }
        if (!showWhatIf) _candidateWhatIfMhz = null;
        UpdateWhatIfCandidateBanner();

        // Populate Sortable Spur List (Row 0 = Main Signal, Rows 1..N = In-Band + optional Out-of-Band spurs)
        var listSource = _showOutOfBandSpurs
            ? res.InBandSpurs.Concat(res.SpectrumSpurs.Where(s => !s.InIfBand).Take(30)).ToList()
            : res.InBandSpurs.ToList();
        _syncing = true;
        int totalRows = 1 + listSource.Count;
        while (_spurRows.Count > totalRows) _spurRows.RemoveAt(_spurRows.Count - 1);
        while (_spurRows.Count < totalRows) _spurRows.Add(new SpurRowVm());

        _spurRows[0].SetDesired(res, useGhz);
        for (int i = 0; i < listSource.Count; i++)
            _spurRows[i + 1].UpdateFrom(listSource[i], useGhz, thrDbc);

        bool formulaStillVisible = _app.SelectedSpurFormula != null && (listSource.Any(s => s.Formula == _app.SelectedSpurFormula)
            || res.SpectrumSpurs.Any(s => s.Formula == _app.SelectedSpurFormula)
            || res.ChartLines.Any(l => !l.IsDesired && l.Formula == _app.SelectedSpurFormula));
        if (_app.SelectedSpurFormula != null && !formulaStillVisible)
        {
            _app.SelectedSpurFormula = null;
            if (_app.FreqRightTab != FreqWorkbenchRightTab.SpurMatrix) _selectedSpurOrderCell = null;
        }
        SpurRowVm? matchedVm = _app.SelectedSpurFormula == null
            ? null
            : _spurRows.Skip(1).FirstOrDefault(r => string.Equals(r.Formula, _app.SelectedSpurFormula, StringComparison.Ordinal));
        if (!ReferenceEquals(SpurTable.SelectedItem, matchedVm)) SpurTable.SelectedItem = matchedVm;
        _syncing = false;

        if (_app.FreqRightTab == FreqWorkbenchRightTab.SpurMatrix)
            RefreshSpurMatrixPanel(stageIdx, curMixer, cfg);

        UpdateSpurHighlight();
        return cfg;
    }

    private void RebuildOverrideChips(SpurAnalysisConfig baseCfg, bool isUp, bool useGhz)
    {
        OverrideChipsPanel.Children.Clear();
        bool rfBandOv = Math.Abs(_app.SpurRfStartMhz - baseCfg.RfStartMhz) > 1e-7 || Math.Abs(_app.SpurRfStopMhz - baseCfg.RfStopMhz) > 1e-7;
        bool bwOv = Math.Abs(_app.SpurIfBwMhz - baseCfg.IfBwMhz) > 1e-7;
        bool pwrOv = Math.Abs(_app.SpurRfInputDbm - baseCfg.RfInputDbm) > 0.05;
        bool preOv = Math.Abs(_app.SpurPreRejDb - baseCfg.RfFilterRejectionDb) > 0.05;

        void AddOverrideChip(string label, Action onReset)
        {
            var btn = new Button
            {
                Content = $"{label} ⟲",
                Style = (Style)FindResource("CompactPillButton"),
                Margin = new Thickness(0, 1, 6, 1),
                ToolTip = Pick("点击将此字段恢复与主链路同步", "Click to reset this field to sync with the chain")
            };
            btn.SetResourceReference(Button.ForegroundProperty, "WarningTextBrush");
            btn.SetResourceReference(Button.BorderBrushProperty, "WarningBorderBrush");
            btn.Click += (_, _) => { onReset(); _app.MarkAnalysisSettingsChanged(); Refresh(); };
            OverrideChipsPanel.Children.Add(btn);
        }

        if (rfBandOv)
            AddOverrideChip(Pick($"频段 {FormatBand(_app.SpurRfStartMhz, _app.SpurRfStopMhz, useGhz)}{UnitSuffix}", $"Band {FormatBand(_app.SpurRfStartMhz, _app.SpurRfStopMhz, useGhz)} {UnitSuffix}"),
                () => { _app.SpurRfStartMhz = baseCfg.RfStartMhz; _app.SpurRfStopMhz = baseCfg.RfStopMhz; _app.ResetSpurViewportZoom(false); UpdateManualOverrideFlags(baseCfg); });
        if (bwOv)
            AddOverrideChip(Pick($"通带 {FormatKpiFreq(_app.SpurIfBwMhz)}", $"BW {FormatKpiFreq(_app.SpurIfBwMhz)}"),
                () => { _app.SpurIfBwMhz = baseCfg.IfBwMhz; UpdateManualOverrideFlags(baseCfg); });
        if (pwrOv)
            AddOverrideChip($"{(isUp ? "IF" : "RF")} {_app.SpurRfInputDbm:+0.0;-0.0;0.0} dBm",
                () => { _app.SpurRfInputDbm = baseCfg.RfInputDbm; _app.SpurManualPowerOverride = false; });
        if (preOv)
            AddOverrideChip($"{(isUp ? Pick("后级", "Post") : Pick("预选", "Pre"))} {_app.SpurPreRejDb:F0} dB",
                () => { _app.SpurPreRejDb = baseCfg.RfFilterRejectionDb; UpdateManualOverrideFlags(baseCfg); });

        bool anyOverride = OverrideChipsPanel.Children.Count > 0;
        SpurOverrideStrip.Visibility = (anyOverride && _app.SpurChartViewMode != SpurChartMode.FreqMap)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateWhatIfCandidateBanner()
    {
        if (_app.SpurChartViewMode != SpurChartMode.WhatIf || !_candidateWhatIfMhz.HasValue || _lastActiveSpurConfig == null || _activeMixerStageIdx < 0)
        {
            WhatIfPreviewBar.Visibility = Visibility.Collapsed;
            return;
        }
        double candIf = _candidateWhatIfMhz.Value;
        var exact = SpurEngine.EvaluateWhatIfCandidate(_lastActiveSpurConfig, candIf, _app.WhatIfThresholdDbc);
        string worstCand = exact.IsAchievable ? (exact.InBandSpurCount > 0 ? $"{exact.WorstSpurDbc:F1} dBc" : Pick("洁净", "Clean")) : Pick("不可实现", "Infeasible");
        string curWorst = _lastSpurResult?.WorstInBandDbc.HasValue == true ? $"{_lastSpurResult.WorstInBandDbc.Value:F1} dBc" : Pick("无带内", "None");
        string loStr = exact.IsAchievable && exact.RequiredLoMhz.HasValue ? FormatKpiFreq(exact.RequiredLoMhz.Value) : Pick("不可行", "Infeasible");
        string candOutSym = _lastActiveSpurConfig.Mode.IsUpConversion() ? "RF" : "IF";
        WhatIfPreviewText.Text = Pick(
            $"候选 {candOutSym} = {FormatKpiFreq(candIf)} · 所需 LO = {loStr} · 预计最差杂散 {worstCand}（当前 {curWorst}）",
            $"Candidate {candOutSym} = {FormatKpiFreq(candIf)} · Req LO = {loStr} · Worst Spur {worstCand} (Current {curWorst})");
        string? warning = exact.IsAchievable && exact.RequiredLoMhz is double lo
            ? _app.CandidateWarning(_activeMixerStageIdx, candIf, lo) : null;
        if (warning != null) WhatIfPreviewText.Text = warning;
        WhatIfPreviewText.ToolTip = WhatIfPreviewText.Text;
        ApplyWhatIfCandBtn.Content = Pick($"应用到 S{_activeMixerStageIdx + 1}", $"Apply to S{_activeMixerStageIdx + 1}");
        ApplyWhatIfCandBtn.IsEnabled = exact.IsAchievable && exact.RequiredLoMhz.HasValue && warning == null;
        WhatIfPreviewBar.Visibility = Visibility.Visible;
    }

    private void UpdateSpurHighlight()
    {
        bool useGhz = UseGhz;
        double thr = _app.WhatIfThresholdDbc;
        string mixerKey = (_activeMixerStageIdx >= 0 && _activeMixerStageIdx < _app.Project.Stages.Count)
            ? _app.Project.Stages[_activeMixerStageIdx].Id
            : _activeMixerStageIdx.ToString(CultureInfo.InvariantCulture);
        SpurChart.CalloutContextKey = $"mix:{mixerKey}:{_app.SpurChartViewMode}";

        if (_app.SpurChartViewMode == SpurChartMode.WhatIf && _lastWhatIfResult != null)
            SpurChart.SetWhatIfChart(_lastWhatIfResult, _lastActiveIfMhz, useGhz, _candidateWhatIfMhz);
        else if (_app.SpurChartViewMode == SpurChartMode.SpurLines && _lastSpurResult != null)
            SpurChart.SetSpurChart(_lastSpurResult, _app.SelectedSpurFormula, useGhz, thr);
        else if (_app.SpurChartViewMode == SpurChartMode.Spectrum && _lastSpurResult != null)
            SpurChart.SetSpurSpectrumChart(_lastSpurResult, _app.SelectedSpurFormula, useGhz, thr);

        ClearSpurSelBtn.Visibility = (_app.FreqRightTab == FreqWorkbenchRightTab.SpurList
            && _app.SpurChartViewMode is SpurChartMode.Spectrum or SpurChartMode.SpurLines
            && _app.SelectedSpurFormula != null)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private SpurAnalysisConfig? ResolveActiveBaseCfg() =>
        (_activeMixerStageIdx >= 0 && _activeMixerStageIdx < _app.Project.Stages.Count)
            ? SpurAnalysisConfig.FromChainMixer(_app.Project, _app.GetCachedEval(), _activeMixerStageIdx)
            : null;

    private void UpdateManualOverrideFlags(SpurAnalysisConfig baseCfg)
    {
        _app.SpurManualBandOverride = Math.Abs(_app.SpurRfStartMhz - baseCfg.RfStartMhz) > 1e-7
            || Math.Abs(_app.SpurRfStopMhz - baseCfg.RfStopMhz) > 1e-7;
        _app.SpurManualBwOverride = Math.Abs(_app.SpurIfBwMhz - baseCfg.IfBwMhz) > 1e-7;
        _app.SpurManualPreRejOverride = Math.Abs(_app.SpurPreRejDb - baseCfg.RfFilterRejectionDb) > 0.05;
    }

    private bool TryParseBoxDouble(TextBox box, out double val) =>
        double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val) && double.IsFinite(val);

    private void CommitFreqParams(object? source = null)
    {
        if (_syncing) return;
        bool changed = false, startEdited = false, stopEdited = false;
        if (RfStartBox.Text != FormatBoxFreq(_app.SpurRfStartMhz) && TryParseUnitAwareFreqMhz(RfStartBox.Text, out double r1Mhz) && r1Mhz > 0.0)
        {
            r1Mhz = Math.Max(r1Mhz, 1e-4);
            if (Math.Abs(r1Mhz - _app.SpurRfStartMhz) > 1e-7)
            {
                _app.SpurRfStartMhz = r1Mhz;
                _app.SpurManualBandOverride = true;
                startEdited = changed = true;
            }
        }
        if (RfStopBox.Text != FormatBoxFreq(_app.SpurRfStopMhz) && TryParseUnitAwareFreqMhz(RfStopBox.Text, out double r2Mhz) && r2Mhz > 0.0)
        {
            r2Mhz = Math.Max(r2Mhz, 1e-4);
            if (Math.Abs(r2Mhz - _app.SpurRfStopMhz) > 1e-7)
            {
                _app.SpurRfStopMhz = r2Mhz;
                _app.SpurManualBandOverride = true;
                stopEdited = changed = true;
            }
        }
        if (IfBwBox.Text != FormatBoxFreq(_app.SpurIfBwMhz) && TryParseUnitAwareFreqMhz(IfBwBox.Text, out double bwMhz) && bwMhz > 0.0)
        {
            bwMhz = Math.Max(bwMhz, 1e-5);
            if (Math.Abs(bwMhz - _app.SpurIfBwMhz) > 1e-7)
            {
                _app.SpurIfBwMhz = bwMhz;
                _app.SpurManualBwOverride = true;
                changed = true;
            }
        }
        if (changed)
        {
            if (_app.SpurRfStopMhz < _app.SpurRfStartMhz)
            {
                if (ReferenceEquals(source, RfStartBox) && startEdited && !stopEdited)
                {
                    _app.SpurRfStopMhz = _app.SpurRfStartMhz + Math.Max(_app.SpurIfBwMhz, 1.0);
                    _syncing = true;
                    RfStopBox.Text = FormatBoxFreq(_app.SpurRfStopMhz);
                    if (RfStopBox.IsKeyboardFocused) RfStopBox.SelectAll();
                    _syncing = false;
                }
                else
                {
                    (_app.SpurRfStartMhz, _app.SpurRfStopMhz) = (_app.SpurRfStopMhz, _app.SpurRfStartMhz);
                }
            }
            if (ResolveActiveBaseCfg() is { } baseCfg)
                UpdateManualOverrideFlags(baseCfg);
            _app.ResetSpurViewportZoom(includeWhatIf: false);
            _app.MarkAnalysisSettingsChanged();
        }
    }

    private void FreqBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitFreqParams(sender);
            _syncing = true;
            Keyboard.ClearFocus();
            _syncing = false;
            Refresh();
        }
    }

    private void FreqBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_syncing) { CommitFreqParams(sender); Refresh(); }
    }

    private void CommitPowerParams()
    {
        if (_syncing) return;
        bool changed = false;
        if (RfPowerBox.Text != _app.SpurRfInputDbm.ToString("F1", CultureInfo.InvariantCulture) && TryParseBoxDouble(RfPowerBox, out double pin))
        {
            double clampedPin = Math.Clamp(pin, -120.0, 40.0);
            if (Math.Abs(clampedPin - _app.SpurRfInputDbm) > 1e-4)
            {
                _app.SpurRfInputDbm = clampedPin;
                _app.SpurManualPowerOverride = true;
                changed = true;
            }
        }
        if (PreRejBox.Text != _app.SpurPreRejDb.ToString("0.##", CultureInfo.InvariantCulture) && TryParseBoxDouble(PreRejBox, out double rej))
        {
            double clampedRej = Math.Clamp(rej, 0.0, 120.0);
            if (Math.Abs(clampedRej - _app.SpurPreRejDb) > 1e-4)
            {
                _app.SpurPreRejDb = clampedRej;
                _app.SpurManualPreRejOverride = true;
                changed = true;
            }
        }
        if (changed)
        {
            if (ResolveActiveBaseCfg() is { } baseCfg)
            {
                _app.SpurManualPowerOverride = Math.Abs(_app.SpurRfInputDbm - baseCfg.RfInputDbm) > 0.05;
                UpdateManualOverrideFlags(baseCfg);
            }
            _app.MarkAnalysisSettingsChanged();
        }
    }

    private void PowerBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitPowerParams();
            _syncing = true;
            Keyboard.ClearFocus();
            _syncing = false;
            Refresh();
        }
    }

    private void PowerBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_syncing) { CommitPowerParams(); Refresh(); }
    }

    private void ApplyLoDriveFromBox()
    {
        if (_syncing || _activeMixerStageIdx < 0) return;
        if (TryParseBoxDouble(LoDriveBox, out double ld))
            _app.SetMixerLoDriveDbm(_activeMixerStageIdx, ld);
    }

    private void LoDriveBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyLoDriveFromBox();
            _syncing = true;
            Keyboard.ClearFocus();
            _syncing = false;
            Refresh();
        }
    }

    private void LoDriveBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_syncing) { ApplyLoDriveFromBox(); Refresh(); }
    }

    private void CommitWhatIfRange()
    {
        if (_syncing) return;
        bool changed = false;
        if (WhatIfStartBox.Text != FormatBoxFreq(_app.WhatIfScanStartMhz)
            && TryParseUnitAwareFreqMhz(WhatIfStartBox.Text, out double s1Mhz) && s1Mhz > 0.0)
        {
            s1Mhz = Math.Max(s1Mhz, 1.0);
            if (Math.Abs(s1Mhz - _app.WhatIfScanStartMhz) > 1e-4)
            {
                _app.WhatIfScanStartMhz = s1Mhz;
                _app.WhatIfScanStopMhz = Math.Max(_app.WhatIfScanStopMhz, s1Mhz + SpurEngine.MinWhatIfScanSpanMhz);
                _app.WhatIfManualZoom = true;
                changed = true;
            }
        }
        if (WhatIfStopBox.Text != FormatBoxFreq(_app.WhatIfScanStopMhz)
            && TryParseUnitAwareFreqMhz(WhatIfStopBox.Text, out double s2Mhz) && s2Mhz > 0.0)
        {
            s2Mhz = Math.Max(s2Mhz, _app.WhatIfScanStartMhz + SpurEngine.MinWhatIfScanSpanMhz);
            if (Math.Abs(s2Mhz - _app.WhatIfScanStopMhz) > 1e-4)
            {
                _app.WhatIfScanStopMhz = s2Mhz;
                _app.WhatIfManualZoom = true;
                changed = true;
            }
        }
        if (changed)
        {
            if (ResolveActiveBaseCfg() is { } baseCfg)
            {
                _app.SpurManualPowerOverride = Math.Abs(_app.SpurRfInputDbm - baseCfg.RfInputDbm) > 0.05;
                UpdateManualOverrideFlags(baseCfg);
            }
            _app.MarkAnalysisSettingsChanged();
        }
    }

    private void WhatIfBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitWhatIfRange();
            _syncing = true;
            Keyboard.ClearFocus();
            _syncing = false;
            Refresh();
        }
    }

    private void WhatIfBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_syncing) { CommitWhatIfRange(); Refresh(); }
    }

    private void AssumptionsBtn_Click(object s, RoutedEventArgs e)
    {
        if (Helpers.UiHelpers.ConsumePopupToggleClose(AssumptionsPopup, AssumptionsBtn)) return;
        AssumptionsPopup.IsOpen = true;
    }

    private void SyncChain_Click(object s, RoutedEventArgs e)
    {
        bool hadOverrides = _app.SpurManualRangeOverride || _app.SpurManualPowerOverride || _app.WhatIfManualZoom;
        _app.SyncSpurFromActiveMixer();
        if (hadOverrides) _app.MarkAnalysisSettingsChanged();
        Refresh();
    }

    private void ShowOobSpurs_Click(object s, RoutedEventArgs e) { _showOutOfBandSpurs = ShowOobSpursCheck.IsChecked == true; Refresh(); }
    private void ExportSpurChart_Click(object s, RoutedEventArgs e) { if (s is FrameworkElement fe) SpurChart.OpenExportMenu(fe); }
    private void ResetZoom_Click(object s, RoutedEventArgs e) => ResetZoom();

    private void ResetZoom()
    {
        bool resetWhatIf = _app.SpurChartViewMode == SpurChartMode.WhatIf && _app.WhatIfManualZoom;
        _app.ResetSpurViewportZoom(includeWhatIf: resetWhatIf);
        if (resetWhatIf) _app.MarkAnalysisSettingsChanged();
        Refresh();
    }

    private void ClearSpurSel_Click(object s, RoutedEventArgs e)
    {
        _syncing = true;
        SpurTable.SelectedIndex = -1;
        _syncing = false;
        _app.SelectedSpurFormula = null;
        _selectedSpurOrderCell = null;
        UpdateSpurHighlight();
    }

    private void WhatIfBestWin_Click(object s, RoutedEventArgs e)
    {
        if (!_bestWhatIfTargetMhz.HasValue || _activeMixerStageIdx < 0) return;
        _candidateWhatIfMhz = _bestWhatIfTargetMhz.Value;
        UpdateWhatIfCandidateBanner();
        UpdateSpurHighlight();
    }

    private void ApplyWhatIfCandidate_Click(object s, RoutedEventArgs e)
    {
        if (!_candidateWhatIfMhz.HasValue || _activeMixerStageIdx < 0) return;
        double targetIf = _candidateWhatIfMhz.Value;
        _candidateWhatIfMhz = null;
        _syncing = true;
        Keyboard.ClearFocus();
        _syncing = false;
        _app.SetMixerTargetIfMhz(
            _activeMixerStageIdx,
            targetIf,
            _activeMixerRefRfMhz,
            rfStartMhz: _lastActiveSpurConfig?.RfStartMhz,
            rfStopMhz: _lastActiveSpurConfig?.RfStopMhz,
            ifBwMhz: _lastActiveSpurConfig?.IfBwMhz,
            autoTrackLoOverride: _lastActiveSpurConfig?.AutoTrackLo);
    }

    private void CancelWhatIfCandidate_Click(object s, RoutedEventArgs e)
    {
        _candidateWhatIfMhz = null;
        UpdateWhatIfCandidateBanner();
        UpdateSpurHighlight();
    }

    private void SpurTable_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (SpurTable.SelectedItem is SpurRowVm row)
        {
            if (row.IsDesired)
            {
                _app.SelectedSpurFormula = null;
                _selectedSpurOrderCell = null;
                UpdateSpurHighlight();
                return;
            }
            _app.SelectedSpurFormula = row.Formula;
            _selectedSpurOrderCell = (row.MOrder, row.NOrder);
            if (_app.SpurChartViewMode is SpurChartMode.WhatIf or SpurChartMode.FreqMap)
            {
                _app.SpurChartViewMode = SpurChartMode.Spectrum;
                Refresh();
                return;
            }
            UpdateSpurHighlight();
        }
    }
}
