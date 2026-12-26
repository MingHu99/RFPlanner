using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class RfToolsView
{
    private const double MmPerMil = 0.0254;
    private bool _tlSyncing;
    private bool _tlUseMils;
    private bool _tlHeightAutoDoubledForStripline;
    private TransmissionLineKind _tlKind = TransmissionLineKind.Microstrip;
    private double _tlConductivity = 5.8e7;

    private static readonly TransmissionLineKind[] AllTopologies =
    [
        TransmissionLineKind.Microstrip,
        TransmissionLineKind.CoupledMicrostrip,
        TransmissionLineKind.CoplanarWaveguideGrounded,
        TransmissionLineKind.Stripline
    ];

    private void InitTLineControls()
    {
        PopulateTLineCombos(preserveSelection: false);
        TLineKindCombo.SelectedIndex = 0;
        TLinePresetCombo.SelectedIndex = 0;
        TLineMetalCombo.SelectedIndex = 0;
        SyncTLineFieldLabels();
    }

    private void PopulateTLineCombos(bool preserveSelection)
    {
        int prevKind = preserveSelection ? Math.Max(TLineKindCombo.SelectedIndex, 0) : 0;
        int prevPreset = preserveSelection ? Math.Max(TLinePresetCombo.SelectedIndex, 0) : 0;
        int prevMetal = preserveSelection ? Math.Max(TLineMetalCombo.SelectedIndex, 0) : 0;

        _tlSyncing = true;
        try
        {
            TLineKindCombo.ItemsSource = AllTopologies.Select(TransmissionLineEngine.TopologyLabel).ToList();
            TLineKindCombo.SelectedIndex = Math.Clamp(prevKind, 0, AllTopologies.Length - 1);

            var presetNames = TransmissionLineEngine.SubstratePresets.Select(p => p.DisplayName).ToList();
            presetNames.Add(Loc.Get("TLine.Preset.Custom"));
            TLinePresetCombo.ItemsSource = presetNames;
            TLinePresetCombo.SelectedIndex = Math.Clamp(prevPreset, 0, presetNames.Count - 1);

            TLineMetalCombo.ItemsSource = TransmissionLineEngine.ConductorPresets.Select(m => m.DisplayName).ToList();
            TLineMetalCombo.SelectedIndex = Math.Clamp(prevMetal, 0, TransmissionLineEngine.ConductorPresets.Count - 1);
        }
        finally { _tlSyncing = false; }
        SyncTLineFieldLabels();
    }

    private string DimUnit => _tlUseMils ? "mil" : "mm";

    private double ParseDimToMm(TextBox box, out bool ok)
    {
        ok = TryParse(box, out double v);
        return ok ? (_tlUseMils ? v * MmPerMil : v) : double.NaN;
    }

    private string FormatDimFromMm(double mm) =>
        (_tlUseMils ? mm / MmPerMil : mm).ToString(_tlUseMils ? "0.###" : "0.####", CultureInfo.InvariantCulture);

    private void SyncTLineFieldLabels()
    {
        string u = $" ({DimUnit})";
        TlHeightLbl.Text = (_tlKind == TransmissionLineKind.Stripline ? Loc.Get("TLine.StriplineB") : Loc.Get("TLine.Height")) + u;
        TlCopperLbl.Text = Loc.Get("TLine.CopperT") + u;
        TlWidthLbl.Text = Loc.Get("TLine.Width") + u;
        TlLengthLbl.Text = Loc.Get("TLine.Length") + u;
        TlGapHost.Visibility = _tlKind is TransmissionLineKind.CoupledMicrostrip or TransmissionLineKind.CoplanarWaveguideGrounded
            ? Visibility.Visible
            : Visibility.Collapsed;
        TlGapLbl.Text = (_tlKind == TransmissionLineKind.CoplanarWaveguideGrounded ? Loc.Get("TLine.Gap") : Loc.Get("TLine.Spacing")) + u;
        TlTargetZLbl.Text = _tlKind == TransmissionLineKind.CoupledMicrostrip ? Loc.Get("TLine.TargetZDiff") : Loc.Get("TLine.TargetZ");
        KpiZLbl.Text = _tlKind == TransmissionLineKind.CoupledMicrostrip ? Loc.Get("TLine.Kpi.ZDiff") : Loc.Get("TLine.Kpi.Z0");
        TlTopoBadgeText.Text = TransmissionLineEngine.TopologyLabel(_tlKind);

        UnitMmBtn.Style = (Style)FindResource(!_tlUseMils ? "ActivePillButton" : "MiniPillButton");
        UnitMilBtn.Style = (Style)FindResource(_tlUseMils ? "ActivePillButton" : "MiniPillButton");
    }

    private void ConvertDimensionBoxes(bool toMils)
    {
        if (_tlUseMils == toMils) return;
        double factor = toMils ? (1.0 / MmPerMil) : MmPerMil;
        _tlSyncing = true;
        try
        {
            foreach (var box in new[] { TlHeightBox, TlThicknessBox, TlWidthBox, TlGapBox, TlLengthBox })
            {
                if (TryParse(box, out double v))
                    box.Text = (v * factor).ToString(toMils ? "0.###" : "0.####", CultureInfo.InvariantCulture);
            }
            _tlUseMils = toMils;
            SyncTLineFieldLabels();
        }
        finally { _tlSyncing = false; }
        ClearTlSynthBanner();
        RecomputeTLine();
    }

    private void ClearTlSynthBanner()
    {
        TlStatusText.Visibility = Visibility.Collapsed;
        TlTargetZBox.Tag = null;
        TlTargetDegBox.Tag = null;
    }

    private void UnitMm_Click(object s, RoutedEventArgs e) => ConvertDimensionBoxes(false);
    private void UnitMil_Click(object s, RoutedEventArgs e) => ConvertDimensionBoxes(true);

    private void SetCopperUm(double um)
    {
        _tlSyncing = true;
        try { TlThicknessBox.Text = FormatDimFromMm(um * 0.001); }
        finally { _tlSyncing = false; }
        ClearTlSynthBanner();
        RecomputeTLine();
    }

    private void Cu05Oz_Click(object s, RoutedEventArgs e) => SetCopperUm(17.5);
    private void Cu1Oz_Click(object s, RoutedEventArgs e) => SetCopperUm(35.0);
    private void Cu2Oz_Click(object s, RoutedEventArgs e) => SetCopperUm(70.0);

    private void TLineKind_Changed(object s, SelectionChangedEventArgs e)
    {
        if (!_ready || _tlSyncing || TLineKindCombo.SelectedIndex < 0) return;
        var prevKind = _tlKind;
        _tlKind = AllTopologies[Math.Clamp(TLineKindCombo.SelectedIndex, 0, AllTopologies.Length - 1)];
        _tlSyncing = true;
        try
        {
            // Sensible default target Z0 when switching to/from Coupled Differential Microstrip
            if (_tlKind == TransmissionLineKind.CoupledMicrostrip)
            {
                if (TryParse(TlTargetZBox, out double z) && z < 70.0) TlTargetZBox.Text = "100.0";
            }
            else if (TryParse(TlTargetZBox, out double z) && Math.Abs(z - 100.0) < 0.1)
            {
                TlTargetZBox.Text = "50.0";
            }

            // Reversibly adjust H <-> B = 2H when entering/leaving Stripline without compounding
            bool enteringStripline = prevKind != TransmissionLineKind.Stripline && _tlKind == TransmissionLineKind.Stripline;
            bool leavingStripline = prevKind == TransmissionLineKind.Stripline && _tlKind != TransmissionLineKind.Stripline;
            int presetIdx = TLinePresetCombo.SelectedIndex;
            if (presetIdx >= 0 && presetIdx < TransmissionLineEngine.SubstratePresets.Count)
            {
                var p = TransmissionLineEngine.SubstratePresets[presetIdx];
                TlHeightBox.Text = FormatDimFromMm(_tlKind == TransmissionLineKind.Stripline ? p.HeightMm * 2.0 : p.HeightMm);
                _tlHeightAutoDoubledForStripline = _tlKind == TransmissionLineKind.Stripline;
            }
            else if (enteringStripline && ParseDimToMm(TlHeightBox, out bool hOk) is double hMm && hOk && hMm < 0.6)
            {
                TlHeightBox.Text = FormatDimFromMm(hMm * 2.0);
                _tlHeightAutoDoubledForStripline = true;
            }
            else if (leavingStripline && _tlHeightAutoDoubledForStripline && ParseDimToMm(TlHeightBox, out bool bOk) is double bMm && bOk && bMm > 0.001)
            {
                TlHeightBox.Text = FormatDimFromMm(bMm * 0.5);
                _tlHeightAutoDoubledForStripline = false;
            }
        }
        finally { _tlSyncing = false; }
        ClearTlSynthBanner();
        SyncTLineFieldLabels();
        RecomputeTLine();
    }

    private void TLinePreset_Changed(object s, SelectionChangedEventArgs e)
    {
        if (!_ready || _tlSyncing) return;
        int idx = TLinePresetCombo.SelectedIndex;
        if (idx < 0 || idx >= TransmissionLineEngine.SubstratePresets.Count) return;
        var p = TransmissionLineEngine.SubstratePresets[idx];
        _tlSyncing = true;
        try
        {
            TlErBox.Text = p.Er.ToString("0.###", CultureInfo.InvariantCulture);
            TlTanDBox.Text = p.TanD.ToString("0.#####", CultureInfo.InvariantCulture);
            double hMm = _tlKind == TransmissionLineKind.Stripline ? p.HeightMm * 2.0 : p.HeightMm;
            _tlHeightAutoDoubledForStripline = _tlKind == TransmissionLineKind.Stripline;
            TlHeightBox.Text = FormatDimFromMm(hMm);
            TlThicknessBox.Text = FormatDimFromMm(p.CopperUm * 0.001);
            TlRoughBox.Text = p.RoughnessUm.ToString("0.##", CultureInfo.InvariantCulture);
        }
        finally { _tlSyncing = false; }
        ClearTlSynthBanner();
        // Auto-synthesize nominal width for the newly selected substrate even if W is currently blank/invalid
        if (TryBuildInput(out var inp, ignoreWidth: true))
        {
            double targetZ = TryParse(TlTargetZBox, out double tz) && tz >= 5.0 && tz <= 300.0
                ? tz
                : (_tlKind == TransmissionLineKind.CoupledMicrostrip ? 100.0 : 50.0);
            var syn = TransmissionLineEngine.Synthesize(inp, targetZ);
            if (syn.Ok)
            {
                _tlSyncing = true;
                try { TlWidthBox.Text = FormatDimFromMm(syn.WidthMm); }
                finally { _tlSyncing = false; }
            }
        }
        RecomputeTLine();
    }

    private void TLineMetal_Changed(object s, SelectionChangedEventArgs e)
    {
        if (!_ready || _tlSyncing) return;
        int idx = TLineMetalCombo.SelectedIndex;
        if (idx >= 0 && idx < TransmissionLineEngine.ConductorPresets.Count)
        {
            _tlConductivity = TransmissionLineEngine.ConductorPresets[idx].ConductivitySm;
            ClearTlSynthBanner();
            RecomputeTLine();
        }
    }

    private void TlTarget_Changed(object s, TextChangedEventArgs e)
    {
        if (!_ready || _tlSyncing) return;
        if (s is TextBox tb) tb.Tag = null;
        TlStatusText.Visibility = Visibility.Collapsed;
    }

    private void TlInput_Changed(object s, TextChangedEventArgs e)
    {
        if (!_ready || _tlSyncing) return;
        if (ReferenceEquals(s, TlHeightBox))
            _tlHeightAutoDoubledForStripline = false;
        if (ReferenceEquals(s, TlErBox) || ReferenceEquals(s, TlTanDBox) || ReferenceEquals(s, TlHeightBox))
        {
            // Switch preset dropdown to "Custom" if user manually edits substrate stackup
            int customIdx = TransmissionLineEngine.SubstratePresets.Count;
            if (TLinePresetCombo.SelectedIndex != customIdx)
            {
                _tlSyncing = true;
                try { TLinePresetCombo.SelectedIndex = customIdx; }
                finally { _tlSyncing = false; }
            }
        }
        TlStatusText.Visibility = Visibility.Collapsed;
        RecomputeTLine();
    }

    private void QuickZ50_Click(object s, RoutedEventArgs e) { TlTargetZBox.Text = "50.0"; Synthesize_Click(s, e); }
    private void QuickZ75_Click(object s, RoutedEventArgs e) { TlTargetZBox.Text = "75.0"; Synthesize_Click(s, e); }
    private void QuickZ100_Click(object s, RoutedEventArgs e) { TlTargetZBox.Text = "100.0"; Synthesize_Click(s, e); }
    private void QuickDeg90_Click(object s, RoutedEventArgs e) { TlTargetDegBox.Text = "90"; Synthesize_Click(s, e); }
    private void QuickDeg180_Click(object s, RoutedEventArgs e) { TlTargetDegBox.Text = "180"; Synthesize_Click(s, e); }

    private void Synthesize_Click(object s, RoutedEventArgs e)
    {
        bool zOk = TryParse(TlTargetZBox, out double targetZ) && targetZ >= 5.0 && targetZ <= 300.0;
        TlTargetZBox.Tag = zOk ? null : "Invalid";
        double? targetDeg = null;
        if (!string.IsNullOrWhiteSpace(TlTargetDegBox.Text))
        {
            if (TryParse(TlTargetDegBox, out double deg) && deg > 0.0 && deg <= 36000.0)
            {
                targetDeg = deg;
                TlTargetDegBox.Tag = null;
            }
            else
            {
                TlTargetDegBox.Tag = "Invalid";
                ShowTlStatus(Pick("目标电长度须在 (0, 36000]° 范围内", "Target electrical length must be in (0, 36000]°"), isErr: true);
                return;
            }
        }
        else TlTargetDegBox.Tag = null;

        if (!zOk)
        {
            ShowTlStatus(Pick("目标阻抗须在 5 ~ 300 Ω 范围内", "Target impedance must be in 5–300 Ω"), isErr: true);
            return;
        }

        if (!TryBuildInput(out var inp, ignoreWidth: true, ignoreLength: targetDeg.HasValue))
        {
            ShowTlStatus(Pick("请先修正上方标红的叠层或频率参数", "Fix highlighted stackup or frequency fields first"), isErr: true);
            return;
        }

        var syn = TransmissionLineEngine.Synthesize(inp, targetZ, targetDeg);
        if (!syn.Ok)
        {
            ShowTlStatus(syn.Error ?? Pick("综合反算超出可实现范围", "Synthesis out of achievable range"), isErr: true);
            return;
        }

        _tlSyncing = true;
        try
        {
            TlWidthBox.Text = FormatDimFromMm(syn.WidthMm);
            if (targetDeg.HasValue)
                TlLengthBox.Text = FormatDimFromMm(syn.LengthMm);
        }
        finally { _tlSyncing = false; }

        RecomputeTLine();
        string lenNote = targetDeg.HasValue ? $", L = {FormatDimFromMm(syn.LengthMm)} {DimUnit}" : "";
        ShowTlStatus(Pick(
            $"✓ 综合完成：W = {FormatDimFromMm(syn.WidthMm)} {DimUnit}{lenNote} → {syn.Result.Z0Ohm:F2} Ω",
            $"✓ Synthesized: W = {FormatDimFromMm(syn.WidthMm)} {DimUnit}{lenNote} → {syn.Result.Z0Ohm:F2} Ω"), isErr: false);
    }

    private void ShowTlStatus(string msg, bool isErr)
    {
        TlStatusText.Text = msg;
        TlStatusText.SetResourceReference(TextBlock.ForegroundProperty, isErr ? "DangerTextBrush" : "SuccessTextBrush");
        TlStatusText.Visibility = Visibility.Visible;
    }

    private bool TryBuildInput(out TransmissionLineInput inp, bool ignoreWidth = false, bool ignoreLength = false)
    {
        bool erOk = TryParse(TlErBox, out double er) && er >= 1.0 && er <= 128.0;
        bool tdOk = TryParse(TlTanDBox, out double tanD) && tanD >= 0.0 && tanD <= 1.0;
        double hMm = ParseDimToMm(TlHeightBox, out bool hOk); hOk = hOk && hMm > 1e-4 && hMm <= 200.0;
        double tMm = ParseDimToMm(TlThicknessBox, out bool tOk); tOk = tOk && tMm >= 0.0 && tMm <= 10.0;
        bool rqOk = TryParse(TlRoughBox, out double rq) && rq >= 0.0 && rq <= 50.0;
        double wMm = ParseDimToMm(TlWidthBox, out bool wOk); wOk = ignoreWidth || (wOk && wMm > 1e-4 && wMm <= 500.0);
        double gMm = ParseDimToMm(TlGapBox, out bool gOk);
        bool needGap = _tlKind is TransmissionLineKind.CoupledMicrostrip or TransmissionLineKind.CoplanarWaveguideGrounded;
        gOk = !needGap || (gOk && gMm > 1e-4 && gMm <= 500.0);
        double lMm = ParseDimToMm(TlLengthBox, out bool lOk); lOk = ignoreLength || (lOk && lMm > 0.0 && lMm <= 100_000.0);
        bool fOk = TryParse(TlFreqBox, out double fGhz) && fGhz > 1e-6 && fGhz <= 300.0;

        if (_tlKind == TransmissionLineKind.Stripline && hOk && tOk && tMm >= hMm * 0.8) tOk = false;

        TlErBox.Tag = erOk ? null : "Invalid";
        TlTanDBox.Tag = tdOk ? null : "Invalid";
        TlHeightBox.Tag = hOk ? null : "Invalid";
        TlThicknessBox.Tag = tOk ? null : "Invalid";
        TlRoughBox.Tag = rqOk ? null : "Invalid";
        if (!ignoreWidth) TlWidthBox.Tag = wOk ? null : "Invalid";
        TlGapBox.Tag = gOk ? null : "Invalid";
        if (!ignoreLength) TlLengthBox.Tag = lOk ? null : "Invalid";
        TlFreqBox.Tag = fOk ? null : "Invalid";

        inp = new TransmissionLineInput
        {
            Kind = _tlKind,
            Er = erOk ? er : 3.66,
            TanD = tdOk ? tanD : 0.0037,
            HeightMm = hOk ? hMm : 0.508,
            ThicknessMm = tOk ? tMm : 0.035,
            RoughnessUm = rqOk ? rq : 0.5,
            ConductivitySm = _tlConductivity,
            WidthMm = (!ignoreWidth && wOk) ? wMm : 1.11,
            GapMm = gOk && needGap ? gMm : 0.25,
            LengthMm = (!ignoreLength && lOk) ? lMm : 10.0,
            FreqGhz = fOk ? fGhz : 10.0
        };
        return erOk && tdOk && hOk && tOk && rqOk && wOk && gOk && lOk && fOk;
    }

    private void ClearTLineReadouts()
    {
        KpiZVal.Text = KpiErVal.Text = KpiWaveVal.Text = KpiElecVal.Text = KpiLossVal.Text = KpiSkinVal.Text = "—";
        KpiZSub.Text = KpiErSub.Text = KpiWaveSub.Text = KpiElecSub.Text = KpiLossSub.Text = KpiSkinSub.Text = "";
        TlDetailRowsPanel.Children.Clear();
    }

    private void RecomputeTLine()
    {
        bool validInput = TryBuildInput(out var inp);
        if (!validInput)
        {
            TlCrossSectionCanvas.UpdateModel(inp, null, _tlUseMils);
            ShowBanner(Pick("存在无效输入参数，请检查上方标红字段", "Invalid geometry or material parameter; fix highlighted fields"), isError: true);
            ClearTLineReadouts();
            return;
        }

        var res = TransmissionLineEngine.Analyze(inp);
        TlCrossSectionCanvas.UpdateModel(inp, res, _tlUseMils);
        if (!res.IsValid)
        {
            ShowBanner(res.ErrorMessage ?? Pick("计算无效", "Invalid calculation"), isError: true);
            ClearTLineReadouts();
            return;
        }

        if (!string.IsNullOrEmpty(res.WarningMessage)) ShowBanner(res.WarningMessage, isError: false);
        else TlBannerBorder.Visibility = Visibility.Collapsed;

        // Primary 6 KPI cards
        KpiZVal.Text = $"{res.Z0Ohm:F2} Ω";
        KpiZSub.Text = _tlKind == TransmissionLineKind.CoupledMicrostrip
            ? $"Z0e {res.Z0EvenOhm:F1} / Z0o {res.Z0OddOhm:F1} Ω"
            : $"DC {res.Z0StaticOhm:F2} Ω (Δ {res.Z0Ohm - res.Z0StaticOhm:+0.00;-0.00;0.00})";

        KpiErVal.Text = $"{res.ErEff:F3}";
        KpiErSub.Text = _tlKind == TransmissionLineKind.CoupledMicrostrip
            ? $"εe {res.ErEffEven:F3} / εo {res.ErEffOdd:F3}"
            : $"DC {res.ErEffStatic:F3} · εr {inp.Er:0.##}";

        KpiWaveVal.Text = _tlUseMils ? $"{res.WavelengthMm / MmPerMil:F1} mil" : $"{res.WavelengthMm:F2} mm";
        KpiWaveSub.Text = _tlUseMils
            ? $"λg/4 = {res.QuarterWaveMm / MmPerMil:F1} mil"
            : $"λg/4 = {res.QuarterWaveMm:F2} mm";

        KpiElecVal.Text = $"{res.ElectricalLengthDeg:F1}°";
        KpiElecSub.Text = $"{res.TotalDelayPs:F1} ps ({res.DelayPsPerMm:F2} ps/mm)";

        KpiLossVal.Text = $"{res.TotalLossDb:F3} dB";
        KpiLossSub.Text = $"{res.TotalLossDbPerCm:F3} dB/cm ({res.TotalLossDbPerCm * 2.54:F3} dB/in)";

        KpiSkinVal.Text = $"{res.SkinDepthUm:F2} µm";
        KpiSkinSub.Text = $"Weff {FormatDimFromMm(res.EffectiveWidthMm)} {DimUnit} · Kr {res.RoughnessFactor:F2}×";

        // Detailed breakdown rows
        var rows = new List<(string Key, string Val)>
        {
            (Loc.Get("TLine.Row.Z0Static"), $"{res.Z0StaticOhm:F2} Ω  (ΔZ = {res.Z0Ohm - res.Z0StaticOhm:+0.00;-0.00;0.00} Ω @ {inp.FreqGhz:0.##} GHz)")
        };
        if (_tlKind == TransmissionLineKind.CoupledMicrostrip)
        {
            rows.Add((Loc.Get("TLine.Row.EvenOdd"), $"Z0e = {res.Z0EvenOhm:F2} Ω   |   Z0o = {res.Z0OddOhm:F2} Ω"));
            rows.Add((Loc.Get("TLine.Row.CommCpl"), $"Zcomm = {res.ZCommonOhm:F2} Ω   |   k = {res.CouplingFactor:F4} ({res.CouplingDb:F1} dB)"));
            rows.Add((Loc.Get("TLine.Row.ErModes"), $"ε_eff,e = {res.ErEffEven:F3}   |   ε_eff,o = {res.ErEffOdd:F3}"));
        }
        rows.Add((Loc.Get("TLine.Row.QuarterWave"), $"{res.QuarterWaveMm:F3} mm  ({res.QuarterWaveMm / MmPerMil:F1} mil)"));
        rows.Add((Loc.Get("TLine.Row.VpDelay"), $"{res.PhaseVelocityRatio:F3} c   |   {res.DelayPsPerMm:F2} ps/mm  ({res.DelayPsPerMm * 25.4:F1} ps/in)"));
        rows.Add((Loc.Get("TLine.Row.LossBreakdown"), $"αc = {res.ConductorLossDbPerCm:F4} dB/cm   |   αd = {res.DielectricLossDbPerCm:F4} dB/cm"));
        rows.Add((Loc.Get("TLine.Row.TotalAtten"), $"{res.TotalLossDbPerCm:F4} dB/cm  ({res.TotalLossDbPerCm * 2.54:F4} dB/in)  →  {res.TotalLossDb:F3} dB @ {FormatDimFromMm(inp.LengthMm)} {DimUnit}"));
        if (res.Te1CutoffGhz is double fc)
            rows.Add((Loc.Get("TLine.Row.Cutoff"), $"{fc:F1} GHz"));

        TlDetailRowsPanel.Children.Clear();
        for (int i = 0; i < rows.Count; i++)
        {
            var border = new Border
            {
                BorderThickness = i > 0 ? new Thickness(0, 1, 0, 0) : new Thickness(0),
                Padding = new Thickness(0, 5, 0, 5)
            };
            border.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
            var dock = new DockPanel();
            var valTb = new TextBlock
            {
                Text = rows[i].Val,
                ToolTip = rows[i].Val,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(12, 0, 0, 0)
            };
            Typography.SetNumeralAlignment(valTb, FontNumeralAlignment.Tabular);
            valTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            DockPanel.SetDock(valTb, Dock.Right);
            dock.Children.Add(valTb);

            var keyTb = new TextBlock
            {
                Text = rows[i].Key,
                ToolTip = rows[i].Key,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            keyTb.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            dock.Children.Add(keyTb);
            border.Child = dock;
            TlDetailRowsPanel.Children.Add(border);
        }
    }

    private void ShowBanner(string msg, bool isError)
    {
        TlBannerText.Text = msg;
        TlBannerText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "DangerTextBrush" : "WarningTextBrush");
        TlBannerBorder.SetResourceReference(Border.BackgroundProperty, isError ? "DangerSoftBrush" : "WarningSoftBrush");
        TlBannerBorder.SetResourceReference(Border.BorderBrushProperty, isError ? "DangerBorderBrush" : "WarningBorderBrush");
        TlBannerBorder.Visibility = Visibility.Visible;
    }
}
