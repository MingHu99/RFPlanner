using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class PhaseNoiseView : UserControl
{
    private static readonly double[] StandardOffsetsHz = [100.0, 1_000.0, 10_000.0, 100_000.0, 1_000_000.0, 10_000_000.0];

    private static int FindOffsetPointIndex(IReadOnlyList<PhaseNoisePoint> pts, double targetHz)
    {
        double tol = Math.Max(targetHz * 0.01, 1e-3);
        for (int i = 0; i < pts.Count; i++)
        {
            if (Math.Abs(pts[i].OffsetHz - targetHz) <= tol)
                return i;
        }
        return -1;
    }

    private readonly AppController _app;
    private bool _syncing = true;
    private string _lastLoSig = "";
    private readonly List<Button> _loSingleButtons = new();
    private Button? _loDualButton;
    private bool _railOpen = true;
    private bool _userRailOverride;

    public PhaseNoiseView(AppController app, bool initialRefresh = true)
    {
        _app = app;
        InitializeComponent();
        _app.RegisterChartCalloutSync("phase_noise", () => PnChart.ExportPinnedCallouts("phase_noise"), PnChart.ImportPinnedCallouts);
        PnChart.PinnedCalloutsChanged += _app.NotifyChartCalloutsMutated;
        SizeChanged += (_, _) => ApplyResponsiveRail();
        _syncing = false;
        if (initialRefresh) Refresh();
    }

    private void ApplyResponsiveRail()
    {
        if (_userRailOverride || ActualWidth <= 200.0) return;
        bool shouldOpen = ActualWidth >= 860.0;
        if (shouldOpen == _railOpen) return;
        _railOpen = shouldOpen;
        PnRailCol.Width = _railOpen ? new GridLength(272) : new GridLength(0);
        PnRailGap.Width = _railOpen ? new GridLength(10) : new GridLength(0);
        PnRailCard.Visibility = _railOpen ? Visibility.Visible : Visibility.Collapsed;
        PnRailToggleBtn.Style = (Style)FindResource(_railOpen ? "CompactActivePillButton" : "CompactPillButton");
    }

    public void Refresh()
    {
        var eval = _app.GetCachedEval();
        var mixerLos = _app.Project.Stages
            .Select((s, i) => (Idx: i + 1, StageIdx: i, Name: s.Name, Lo: s.Mixer != null ? ((i < eval.Stages.Count ? eval.Stages[i].EffectiveLoFreqMhz : null) ?? s.Mixer.LoFreqMhz) : (double?)null))
            .Where(x => x.Lo.HasValue && (x.StageIdx >= eval.Stages.Count || !eval.Stages[x.StageIdx].Bypassed))
            .Select(x => (x.Idx, x.Name, LoMhz: x.Lo!.Value))
            .ToList();

        int activeLoIdx = mixerLos.Count > 0 ? Math.Clamp(_app.PnSelectedLoIdx, 0, mixerLos.Count - 1) : 0;
        _app.PnSelectedLoIdx = activeLoIdx;
        var activeProfile = _app.GetPhaseNoiseProfile(_app.PnLoMode == PhaseNoiseLoMode.CombinedDual && mixerLos.Count >= 2 ? 0 : activeLoIdx);
        var cfg = activeProfile.Clone();
        cfg.SignalBwMhz = eval.Summary.EffectiveBandwidthMhz;
        cfg.ThermalMdsDbm = eval.Summary.MdsDbm;

        List<PhaseNoiseConfig>? combinedLos = null;
        string desc;
        if (mixerLos.Count >= 2 && _app.PnLoMode == PhaseNoiseLoMode.CombinedDual)
        {
            cfg.CarrierFreqMhz = mixerLos[0].LoMhz;
            combinedLos = new List<PhaseNoiseConfig>(mixerLos.Count) { cfg };
            for (int mi = 1; mi < mixerLos.Count; mi++)
            {
                var loM = _app.GetPhaseNoiseProfile(mi).Clone();
                loM.CarrierFreqMhz = mixerLos[mi].LoMhz;
                loM.SignalBwMhz = eval.Summary.EffectiveBandwidthMhz;
                loM.ThermalMdsDbm = eval.Summary.MdsDbm;
                // Adopt the primary external RF blocker scenario (power & offset) while preserving each LO's own IF filter rejection
                loM.BlockerPowerDbm = cfg.BlockerPowerDbm;
                loM.BlockerOffsetKhz = cfg.BlockerOffsetKhz;
                combinedLos.Add(loM);
            }
            string loJoin = string.Join(" + ", mixerLos.Select((m, idx) => $"LO{idx + 1} ({CascadeEngine.FormatFreq(m.LoMhz)})"));
            desc = mixerLos.Count == 2
                ? Pick($"双本振合成：{loJoin}", $"Combined Dual-LO: {loJoin}")
                : Pick($"多本振合成（{mixerLos.Count} 路）：{loJoin}", $"Combined Multi-LO ({mixerLos.Count}): {loJoin}");
        }
        else if (mixerLos.Count > 0)
        {
            cfg.CarrierFreqMhz = mixerLos[activeLoIdx].LoMhz;
            desc = Pick(
                $"单本振 LO{activeLoIdx + 1}：S{mixerLos[activeLoIdx].Idx} {mixerLos[activeLoIdx].Name} ({CascadeEngine.FormatFreq(mixerLos[activeLoIdx].LoMhz)})",
                $"Single LO{activeLoIdx + 1}: S{mixerLos[activeLoIdx].Idx} {mixerLos[activeLoIdx].Name} ({CascadeEngine.FormatFreq(mixerLos[activeLoIdx].LoMhz)})");
        }
        else
        {
            cfg.CarrierFreqMhz = eval.Summary.EffectiveFreqMhz;
            desc = Pick($"参考载波：{CascadeEngine.FormatFreq(cfg.CarrierFreqMhz)}", $"Reference Carrier: {CascadeEngine.FormatFreq(cfg.CarrierFreqMhz)}");
        }

        // Segmented LO selector (cached; zero mid-click teardown!)
        var activeStyle = (Style)FindResource("SegmentedBtnActive");
        var miniStyle = (Style)FindResource("SegmentedBtn");
        string loSig = mixerLos.Count >= 2 ? $"{CurrentTag}|" + string.Join("|", mixerLos.Select(m => $"{m.Idx}:{m.Name}:{m.LoMhz:F4}")) : "";
        LoSwitchHost.Visibility = mixerLos.Count >= 2 ? Visibility.Visible : Visibility.Collapsed;
        if (_lastLoSig != loSig)
        {
            _lastLoSig = loSig;
            _loSingleButtons.Clear();
            _loDualButton = null;
            LoSwitchPanel.Children.Clear();

            if (mixerLos.Count >= 2)
            {
                for (int i = 0; i < mixerLos.Count; i++)
                {
                    int mi = i;
                    bool active = _app.PnLoMode == PhaseNoiseLoMode.Single && _app.PnSelectedLoIdx == mi;
                    var btn = new Button
                    {
                        Content = $"LO{mi + 1} · {CascadeEngine.FormatFreq(mixerLos[mi].LoMhz)}",
                        Style = active ? activeStyle : miniStyle,
                        ToolTip = Pick($"切换至 S{mixerLos[mi].Idx} {mixerLos[mi].Name} 本振", $"Switch to S{mixerLos[mi].Idx} {mixerLos[mi].Name} LO")
                    };
                    btn.Click += (_, _) =>
                    {
                        if (_app.PnLoMode == PhaseNoiseLoMode.Single && _app.PnSelectedLoIdx == mi) return;
                        _app.PnLoMode = PhaseNoiseLoMode.Single;
                        _app.PnSelectedLoIdx = mi;
                        _app.MarkAnalysisSettingsChanged();
                        Refresh();
                    };
                    _loSingleButtons.Add(btn);
                    LoSwitchPanel.Children.Add(btn);
                }
                _loDualButton = new Button
                {
                    Content = mixerLos.Count == 2 ? Pick("双本振合成", "Dual-LO RSS") : Pick($"多本振合成 ({mixerLos.Count})", $"Multi-LO ({mixerLos.Count})"),
                    Style = _app.PnLoMode == PhaseNoiseLoMode.CombinedDual ? activeStyle : miniStyle,
                    ToolTip = Pick("按功率叠加全部激活本振的相位噪声谱密度", "Power-sum SSB phase noise across all active LOs")
                };
                _loDualButton.Click += (_, _) =>
                {
                    if (_app.PnLoMode == PhaseNoiseLoMode.CombinedDual) return;
                    _app.PnLoMode = PhaseNoiseLoMode.CombinedDual;
                    _app.MarkAnalysisSettingsChanged();
                    Refresh();
                };
                LoSwitchPanel.Children.Add(_loDualButton);
            }
        }
        else if (mixerLos.Count >= 2)
        {
            for (int i = 0; i < _loSingleButtons.Count; i++)
            {
                bool active = _app.PnLoMode == PhaseNoiseLoMode.Single && _app.PnSelectedLoIdx == i;
                var target = active ? activeStyle : miniStyle;
                if (!ReferenceEquals(_loSingleButtons[i].Style, target))
                    _loSingleButtons[i].Style = target;
            }
            if (_loDualButton != null)
            {
                var target = _app.PnLoMode == PhaseNoiseLoMode.CombinedDual ? activeStyle : miniStyle;
                if (!ReferenceEquals(_loDualButton.Style, target))
                    _loDualButton.Style = target;
            }
        }

        var res = combinedLos != null
            ? PhaseNoiseEngine.EvaluateForChain(_app.Project, eval, combinedLos)
            : PhaseNoiseEngine.EvaluateForChain(_app.Project, eval, [cfg]);
        double jitterRefMhz = res.JitterReferenceFrequencyMhz > 0.0 ? res.JitterReferenceFrequencyMhz : cfg.CarrierFreqMhz;
        // R2-P1-18: Concise carrier & bandwidth chip (full detail in ToolTip instead of repeating LO button text)
        PnSubTitle.Text = Pick(
            $"载波 {CascadeEngine.FormatFreq(jitterRefMhz)} · BW {CascadeEngine.FormatFreq(cfg.SignalBwMhz)}",
            $"Carrier {CascadeEngine.FormatFreq(jitterRefMhz)} · BW {CascadeEngine.FormatFreq(cfg.SignalBwMhz)}");
        PnSubTitle.ToolTip = desc;

        PnRailCol.Width = _railOpen ? new GridLength(272) : new GridLength(0);
        PnRailGap.Width = _railOpen ? new GridLength(10) : new GridLength(0);
        PnRailCard.Visibility = _railOpen ? Visibility.Visible : Visibility.Collapsed;
        PnRailToggleBtn.Style = (Style)FindResource(_railOpen ? "CompactActivePillButton" : "CompactPillButton");

        PnIntVal.Text = $"{res.IntegratedDbc:F2} dBc";
        PnIntSub.Text = combinedLos != null
            ? $"SSB {res.IntegratedSsbDbc:F2} dBc · RSS"
            : $"SSB {res.IntegratedSsbDbc:F2} dBc · N×{20.0 * Math.Log10(Math.Max(cfg.MultiplierN, 1e-6)):+0.0;-0.0;0.0} dB";
        PnPhaseVal.Text = $"{res.RmsPhaseDeg:F3}°";
        PnPhaseSub.Text = $"{res.RmsPhaseRad:F4} rad";
        PnJitterVal.Text = $"{res.RmsJitterFs:F1} fs";
        // B-P1-08: Display exact carrier frequency used for timing jitter conversion (RF_out on multi-LO TX)
        PnJitterSub.Text = res.IsTransmit && combinedLos != null
            ? $"@ RF {CascadeEngine.FormatFreq(jitterRefMhz)}"
            : $"{CascadeEngine.FormatFreq(jitterRefMhz)}";
        PnEvmVal.Text = $"{res.EvmFloorPct:F2} %";
        double evmDb = 20.0 * Math.Log10(Math.Max(res.EvmFloorPct * 0.01, 1e-6));
        // B-P2-01: Share unified modulation threshold table with EvmEngine instead of divergent stricter thresholds
        string modSupport = EvmEngine.HighestSupportedModulation(res.EvmFloorPct);
        PnEvmSub.Text = Pick($"{evmDb:F1} dB · 单项≤{modSupport}", $"{evmDb:F1} dB · PN≤{modSupport}");
        if (res.IsTransmit)
        {
            PnDesenseLbl.Text = Pick($"带外相噪辐射 (@{cfg.BlockerOffsetKhz:0.#} kHz)", $"TX OOB Noise (@{cfg.BlockerOffsetKhz:0.#} kHz)");
            PnDesenseVal.Text = $"{res.TxTotalOutOfBandNoiseDbmHz:F1} dBm/Hz";
            PnDesenseVal.SetResourceReference(TextBlock.ForegroundProperty, res.TxTotalOutOfBandNoiseDbmHz > -110.0 ? "WarningTextBrush" : "AccentTextBrush");
            PnDesenseSub.Text = Pick(
                $"相噪 {res.TxOutOfBandPhaseNoiseDbmHz:F1} · 热噪 {res.TxThermalNoiseDensityDbmHz:F1}",
                $"PN {res.TxOutOfBandPhaseNoiseDbmHz:F1} · Th {res.TxThermalNoiseDensityDbmHz:F1}");
            PnDesenseSub.ToolTip = Pick(
                $"发射输出 Pout = {res.TxOutputPowerDbm:+0.0;-0.0;0.0} dBm，LO 相噪 = {res.LoPnAtBlockerDbcHz:F1} dBc/Hz，后级滤波抑制 = {res.TxPostFilterRejDb:F1} dB",
                $"TX Pout = {res.TxOutputPowerDbm:+0.0;-0.0;0.0} dBm, LO PN = {res.LoPnAtBlockerDbcHz:F1} dBc/Hz, Post-filter Rej = {res.TxPostFilterRejDb:F1} dB");
        }
        else
        {
            PnDesenseLbl.Text = RFPlanner.Core.Localization.Loc.Get("Pn.Kpi.Desense");
            PnDesenseVal.Text = $"+{res.DesensitizationDb:F2} dB";
            PnDesenseVal.SetResourceReference(TextBlock.ForegroundProperty, res.DesensitizationDb > 3.0 ? "DangerTextBrush" : res.DesensitizationDb > 1.0 ? "WarningTextBrush" : "SuccessTextBrush");
            PnDesenseSub.Text = res.BlockerInsidePassband
                ? Pick($"MDS {res.EffectiveMdsDbm:F1} dBm · 通带内", $"MDS {res.EffectiveMdsDbm:F1} dBm · In-Band")
                : $"MDS {res.EffectiveMdsDbm:F1} dBm";
            PnDesenseSub.ToolTip = res.BlockerWarning;
        }

        // Dynamic Logarithmic Frequency Axis covering [100 Hz..10 MHz] plus active IntStart/IntStop/Blocker offsets (10 Hz..1 GHz)
        double blockerHz = cfg.BlockerOffsetKhz * 1000.0;
        double minSpanHz = Math.Min(100.0, Math.Max(cfg.IntStartHz, 10.0));
        double maxSpanHz = Math.Max(10_000_000.0, Math.Max(cfg.IntStopHz, blockerHz > 0 ? blockerHz : 10_000_000.0));
        int minDec = Math.Clamp((int)Math.Floor(Math.Log10(Math.Max(minSpanHz, 10.0))), 1, 8);
        int maxDec = Math.Clamp((int)Math.Ceiling(Math.Log10(Math.Max(maxSpanHz, 100.0))), minDec + 1, 9);
        int logCount = Math.Max(81, (maxDec - minDec) * 16 + 1);
        var logFreqs = new double[logCount];
        for (int i = 0; i < logCount; i++)
            logFreqs[i] = Math.Pow(10.0, minDec + (double)(maxDec - minDec) * i / (logCount - 1));

        var logSeries = new List<RfChartCanvas.LogPnSeries>
        {
            new()
            {
                Name = combinedLos != null
                    ? (combinedLos.Count == 2 ? Pick("合成相噪 LO1+LO2", "Combined LO1+LO2") : Pick($"合成相噪 ({combinedLos.Count} 路 LO)", $"Combined ({combinedLos.Count} LOs)"))
                    : Pick("本振相噪 L(f)", "LO Phase Noise L(f)"),
                Color = Color.FromRgb(0x02, 0x84, 0xC7),
                Points = logFreqs.Select(f => (f, combinedLos != null
                    ? PhaseNoiseEngine.SampleCombinedDbcHz(combinedLos, f)
                    : cfg.SampleDbcHz(f))).ToList()
            }
        };
        if (combinedLos != null)
        {
            Color[] overlayPalette =
            [
                Color.FromRgb(0x05, 0x96, 0x69),
                Color.FromRgb(0xD9, 0x77, 0x06),
                Color.FromRgb(0x7C, 0x3A, 0xED),
                Color.FromRgb(0xDC, 0x26, 0x26)
            ];
            for (int mi = 0; mi < combinedLos.Count; mi++)
            {
                var loM = combinedLos[mi];
                logSeries.Add(new RfChartCanvas.LogPnSeries
                {
                    Name = $"LO{mi + 1} ({CascadeEngine.FormatFreq(loM.CarrierFreqMhz)})",
                    Color = overlayPalette[mi % overlayPalette.Length],
                    Dashed = true,
                    Points = logFreqs.Select(f => (f, loM.SampleDbcHz(f))).ToList()
                });
            }
        }
        bool isTx = res.IsTransmit;
        PnChart.CalloutContextKey = combinedLos != null ? "dual" : $"lo{activeLoIdx}";
        PnChart.SetLogPhaseNoiseChart(
            Pick("本振单边带相位噪声曲线 L(f)（dBc/Hz · 对数频偏轴）", "LO SSB Phase Noise L(f) (dBc/Hz vs. Log Offset)"),
            logSeries,
            cfg.IntStartHz,
            cfg.IntStopHz,
            blockerOffsetHz: blockerHz,
            blockerValDbcHz: combinedLos != null
                ? PhaseNoiseEngine.SampleCombinedDbcHz(combinedLos, blockerHz)
                : cfg.SampleDbcHz(blockerHz),
            offsetMarkerPrefix: isTx ? Pick("带外", "OOB") : null);

        // TX mode evaluates OOB phase noise emission at BlockerOffsetKhz using post-mixer RF filters;
        // hide RX-only Blocker Power & Preselector Rejection fields so users never edit no-op inputs.
        PnIntBlockerHeader.Text = isTx
            ? Pick("积分与发射带外频偏", "Integration & TX OOB Offset")
            : Loc.Get("Pn.Section.IntBlocker");
        PnOffsetLbl.Text = isTx
            ? Pick("带外频偏 (kHz)", "OOB Offset (kHz)")
            : Loc.Get("Pn.Lbl.Offset");
        PnBlockerDbmPanel.Visibility = isTx ? Visibility.Collapsed : Visibility.Visible;
        PnBlockerRejPanel.Visibility = isTx ? Visibility.Collapsed : Visibility.Visible;
        PnBlockerDbmCol.Width = isTx ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        PnBlockerGap1Col.Width = isTx ? new GridLength(0) : new GridLength(6);
        PnBlockerGap2Col.Width = isTx ? new GridLength(0) : new GridLength(6);
        PnBlockerRejCol.Width = isTx ? new GridLength(0) : new GridLength(1, GridUnitType.Star);

        bool isCombinedDual = mixerLos.Count >= 2 && _app.PnLoMode == PhaseNoiseLoMode.CombinedDual;
        PnDualReadOnlyHint.Visibility = isCombinedDual ? Visibility.Visible : Visibility.Collapsed;
        SetEditorPanelInteractive(!isCombinedDual);

        _syncing = true;
        SetIfDiff(MultNBox, activeProfile.MultiplierN.ToString("0.##", CultureInfo.InvariantCulture));
        SetIfDiff(IntStartBox, (activeProfile.IntStartHz / 1000.0).ToString("0.###", CultureInfo.InvariantCulture));
        SetIfDiff(IntStopBox, (activeProfile.IntStopHz / 1_000_000.0).ToString("0.###", CultureInfo.InvariantCulture));
        SetIfDiff(BlockerDbmBox, activeProfile.BlockerPowerDbm.ToString("0.##", CultureInfo.InvariantCulture));
        SetIfDiff(BlockerOffBox, activeProfile.BlockerOffsetKhz.ToString("0.##", CultureInfo.InvariantCulture));
        SetIfDiff(BlockerRejBox, activeProfile.BlockerRejectionDb.ToString("0.##", CultureInfo.InvariantCulture));

        TextBox[] profBoxes = [Pn100Box, Pn1kBox, Pn10kBox, Pn100kBox, Pn1mBox, Pn10mBox];
        for (int i = 0; i < profBoxes.Length; i++)
        {
            int matchIdx = FindOffsetPointIndex(activeProfile.Profile, StandardOffsetsHz[i]);
            double shownDbc = matchIdx >= 0
                ? activeProfile.Profile[matchIdx].DbcHz
                : activeProfile.SampleBaseDbcHz(StandardOffsetsHz[i]);
            SetIfDiff(profBoxes[i], shownDbc.ToString("0.##", CultureInfo.InvariantCulture));
        }
        _syncing = false;
    }

    private void TogglePnRail_Click(object s, RoutedEventArgs e)
    {
        _userRailOverride = true;
        _railOpen = !_railOpen;
        Refresh();
    }

    private void SetEditorPanelInteractive(bool enabled)
    {
        MultNBox.IsEnabled = enabled;
        IntStartBox.IsEnabled = enabled;
        IntStopBox.IsEnabled = enabled;
        BlockerDbmBox.IsEnabled = enabled;
        BlockerOffBox.IsEnabled = enabled;
        BlockerRejBox.IsEnabled = enabled;
        PnPresetButtonsPanel.IsEnabled = enabled;
        PresetOcxoBtn.IsEnabled = enabled;
        PresetPllBtn.IsEnabled = enabled;
        PresetYigBtn.IsEnabled = enabled;
        Pn100Box.IsEnabled = enabled;
        Pn1kBox.IsEnabled = enabled;
        Pn10kBox.IsEnabled = enabled;
        Pn100kBox.IsEnabled = enabled;
        Pn1mBox.IsEnabled = enabled;
        Pn10mBox.IsEnabled = enabled;
    }

    private static void SetIfDiff(TextBox box, string v)
    {
        if (!box.IsKeyboardFocused)
        {
            box.Tag = null;
            if (box.Text != v) box.Text = v;
        }
    }

    private void PnInput_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncing || sender is not TextBox tb) return;
        var profile = _app.PnConfig;
        string key = $"pn:{_app.PnLoMode}:{_app.PnSelectedLoIdx}:{tb.Name}";

        if (ReferenceEquals(tb, IntStartBox) || ReferenceEquals(tb, IntStopBox))
        {
            bool okStart = double.TryParse(IntStartBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double startKhz)
                && double.IsFinite(startKhz) && startKhz > 0.0;
            bool okStop = double.TryParse(IntStopBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double stopMhz)
                && double.IsFinite(stopMhz) && stopMhz > 0.0;
            double rawStartHz = okStart ? startKhz * 1000.0 : 0.0;
            double rawStopHz = okStop ? stopMhz * 1_000_000.0 : 0.0;
            double clampedStart = Math.Clamp(rawStartHz, 10.0, 5_000_000.0);
            double clampedStop = Math.Clamp(rawStopHz, 1_000.0, 100_000_000.0);
            bool orderOk = okStart && okStop && rawStartHz < rawStopHz && clampedStart < clampedStop;
            if (!orderOk)
            {
                IntStartBox.Tag = (!okStart || (okStop && (rawStartHz >= rawStopHz || clampedStart >= clampedStop))) ? "Invalid" : null;
                IntStopBox.Tag = (!okStop || (okStart && (rawStartHz >= rawStopHz || clampedStart >= clampedStop))) ? "Invalid" : null;
                return;
            }
            IntStartBox.Tag = Math.Abs(clampedStart - rawStartHz) > 1e-6 ? "Clamped" : null;
            IntStopBox.Tag = Math.Abs(clampedStop - rawStopHz) > 1e-6 ? "Clamped" : null;
            if (Math.Abs(clampedStart - profile.IntStartHz) <= 1e-3 && Math.Abs(clampedStop - profile.IntStopHz) <= 1e-3) return;
            _app.PushCoalescedUndo($"pn:{_app.PnLoMode}:{_app.PnSelectedLoIdx}:IntBand", affectsRfChain: false);
            _app.PnConfig.IntStartHz = clampedStart;
            _app.PnConfig.IntStopHz = clampedStop;
            Refresh();
            _app.NotifyShellMeta();
            return;
        }

        if (!double.TryParse(tb.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double val) || !double.IsFinite(val))
        {
            tb.Tag = "Invalid";
            return;
        }

        if (ReferenceEquals(tb, MultNBox))
        {
            double clamped = Math.Clamp(val, 0.1, 128.0);
            tb.Tag = Math.Abs(clamped - val) > 1e-9 ? "Clamped" : null;
            if (Math.Abs(clamped - profile.MultiplierN) <= 1e-6) return;
            _app.PushCoalescedUndo(key, affectsRfChain: false);
            _app.PnConfig.MultiplierN = clamped;
            Refresh();
            _app.NotifyShellMeta();
            return;
        }
        if (ReferenceEquals(tb, BlockerDbmBox))
        {
            double clamped = Math.Clamp(val, -140.0, 40.0);
            tb.Tag = Math.Abs(clamped - val) > 1e-9 ? "Clamped" : null;
            if (Math.Abs(clamped - profile.BlockerPowerDbm) <= 1e-6) return;
            _app.PushCoalescedUndo(key, affectsRfChain: false);
            _app.PnConfig.BlockerPowerDbm = clamped;
            Refresh();
            _app.NotifyShellMeta();
            return;
        }
        if (ReferenceEquals(tb, BlockerOffBox))
        {
            double clamped = Math.Clamp(val, 0.1, 1_000_000.0);
            tb.Tag = Math.Abs(clamped - val) > 1e-9 ? "Clamped" : null;
            if (Math.Abs(clamped - profile.BlockerOffsetKhz) <= 1e-6) return;
            _app.PushCoalescedUndo(key, affectsRfChain: false);
            _app.PnConfig.BlockerOffsetKhz = clamped;
            Refresh();
            _app.NotifyShellMeta();
            return;
        }
        if (ReferenceEquals(tb, BlockerRejBox))
        {
            double clamped = Math.Clamp(val, 0.0, 120.0);
            tb.Tag = Math.Abs(clamped - val) > 1e-9 ? "Clamped" : null;
            if (Math.Abs(clamped - profile.BlockerRejectionDb) <= 1e-6) return;
            _app.PushCoalescedUndo(key, affectsRfChain: false);
            _app.PnConfig.BlockerRejectionDb = clamped;
            Refresh();
            _app.NotifyShellMeta();
            return;
        }

        TextBox[] profBoxes = [Pn100Box, Pn1kBox, Pn10kBox, Pn100kBox, Pn1mBox, Pn10mBox];
        int profIdx = Array.IndexOf(profBoxes, tb);
        if (profIdx >= 0)
        {
            double targetOffsetHz = StandardOffsetsHz[profIdx];
            double clamped = Math.Clamp(val, -220.0, 0.0);
            tb.Tag = Math.Abs(clamped - val) > 1e-9 ? "Clamped" : null;
            int curIdx = FindOffsetPointIndex(profile.Profile, targetOffsetHz);
            if (curIdx >= 0 && Math.Abs(clamped - profile.Profile[curIdx].DbcHz) <= 1e-6) return;
            _app.PushCoalescedUndo(key, affectsRfChain: false);
            var targetProf = _app.PnConfig.Profile;
            int editIdx = FindOffsetPointIndex(targetProf, targetOffsetHz);
            if (editIdx >= 0)
            {
                targetProf[editIdx].DbcHz = clamped;
            }
            else
            {
                targetProf.Add(new PhaseNoisePoint(targetOffsetHz, clamped));
                targetProf.Sort((a, b) => a.OffsetHz.CompareTo(b.OffsetHz));
            }
            Refresh();
            _app.NotifyShellMeta();
        }
    }

    private void PnBox_LostFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if ((ReferenceEquals(sender, IntStartBox) || ReferenceEquals(sender, IntStopBox))
            && (ReferenceEquals(e.NewFocus, IntStartBox) || ReferenceEquals(e.NewFocus, IntStopBox)))
            return;
        if (sender is TextBox tb) tb.Tag = null;
        if (ReferenceEquals(sender, IntStartBox) || ReferenceEquals(sender, IntStopBox))
        {
            IntStartBox.Tag = null;
            IntStopBox.Tag = null;
        }
        if (!_syncing) Refresh();
    }

    private void ApplyLoPreset(List<PhaseNoisePoint> pts, string label)
    {
        if (_app.PnLoMode == PhaseNoiseLoMode.CombinedDual && _app.ActiveMixerCount() >= 2)
            return;
        _app.PushUndo(affectsRfChain: false);
        _app.PnConfig.Profile = pts;
        _app.StatusMessage = Pick($"已套用本振相噪模板至 LO{_app.PnSelectedLoIdx + 1}：{label}", $"Applied LO{_app.PnSelectedLoIdx + 1} phase noise preset: {label}");
        Refresh();
        _app.NotifyShellMeta();
    }

    private void ExportPn_Click(object s, RoutedEventArgs e) { if (s is FrameworkElement fe) PnChart.OpenExportMenu(fe); }
    private void PresetOcxo_Click(object s, RoutedEventArgs e) => ApplyLoPreset(PhaseNoiseConfig.PresetUltraLowNoiseOcxoPll(), Pick("超低相噪 OCXO+PLL", "Ultra-Low-Noise OCXO+PLL"));
    private void PresetPll_Click(object s, RoutedEventArgs e) => ApplyLoPreset(PhaseNoiseConfig.PresetBroadbandFracNPll(), Pick("宽带集成 PLL", "Wideband Frac-N PLL"));
    private void PresetYig_Click(object s, RoutedEventArgs e) => ApplyLoPreset(PhaseNoiseConfig.PresetBroadbandYig(), Pick("2-18 GHz YIG 调谐源", "2–18 GHz YIG Synthesizer"));
}
