using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.Core.Engines;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class RfToolsView
{
    private static bool TryParse(TextBox box, out double value) =>
        double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static void SetBox(TextBox box, string text, TextBox? source)
    {
        if (ReferenceEquals(box, source)) return;
        if (box.Text != text) box.Text = text;
    }

    private static void ClearTags(params TextBox[] boxes)
    {
        foreach (var b in boxes) b.Tag = null;
    }

    // =========================================================================
    // 1. Bidirectional Power & Voltage Converter (dBm <-> dBW <-> W <-> mW <-> Vrms <-> Vpp)
    // =========================================================================
    private void SetPowerImpedance(double z0)
    {
        _powerZ0 = z0;
        Z50Btn.Style = (Style)FindResource(Math.Abs(_powerZ0 - 50.0) < 0.1 ? "ActivePillButton" : "MiniPillButton");
        Z75Btn.Style = (Style)FindResource(Math.Abs(_powerZ0 - 75.0) < 0.1 ? "ActivePillButton" : "MiniPillButton");
        Z100Btn.Style = (Style)FindResource(Math.Abs(_powerZ0 - 100.0) < 0.1 ? "ActivePillButton" : "MiniPillButton");
        if (TryParse(CalcDbmBox, out double dbm) && dbm >= -220.0 && dbm <= 150.0)
        {
            ClearTags(CalcDbmBox, CalcDbwBox, CalcWattBox, CalcMwBox, CalcVrmsBox, CalcVppBox);
            SyncPowerFromDbm(dbm, null);
        }
    }

    private void SetZ50_Click(object s, RoutedEventArgs e) => SetPowerImpedance(50.0);
    private void SetZ75_Click(object s, RoutedEventArgs e) => SetPowerImpedance(75.0);
    private void SetZ100_Click(object s, RoutedEventArgs e) => SetPowerImpedance(100.0);

    private void PowerField_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _calcSyncing || sender is not TextBox src) return;
        bool valid = TryParse(src, out double val);
        double dbm = double.NaN;
        if (valid)
        {
            if (ReferenceEquals(src, CalcDbmBox)) dbm = val;
            else if (ReferenceEquals(src, CalcDbwBox)) dbm = val + 30.0;
            else if (ReferenceEquals(src, CalcWattBox)) { if (val > 0) dbm = CascadeEngine.WattsToDbm(val); else valid = false; }
            else if (ReferenceEquals(src, CalcMwBox)) { if (val > 0) dbm = CascadeEngine.MwToDbm(val); else valid = false; }
            else if (ReferenceEquals(src, CalcVrmsBox)) { if (val > 0) dbm = CascadeEngine.VrmsToDbm(val, _powerZ0); else valid = false; }
            else if (ReferenceEquals(src, CalcVppBox)) { if (val > 0) dbm = CascadeEngine.VppToDbm(val, _powerZ0); else valid = false; }
            else return;
        }
        if (!valid || !double.IsFinite(dbm) || dbm < -220.0 || dbm > 150.0)
        {
            src.Tag = "Invalid";
            CalcPowerResult.Text = Pick("—（输入无效或超出换算范围：-220 ~ +150 dBm）", "— (Invalid or out of range: -220 to +150 dBm)");
            return;
        }
        ClearTags(CalcDbmBox, CalcDbwBox, CalcWattBox, CalcMwBox, CalcVrmsBox, CalcVppBox);
        SyncPowerFromDbm(dbm, src);
    }

    private void SyncPowerFromDbm(double dbm, TextBox? src)
    {
        _calcSyncing = true;
        try
        {
            dbm = Math.Clamp(dbm, -220.0, 150.0);
            double dbw = dbm - 30.0;
            double mw = CascadeEngine.DbmToMw(dbm);
            double watts = mw / 1000.0;
            double vrms = CascadeEngine.DbmToVrms(dbm, _powerZ0);
            double vpp = vrms * 2.0 * Math.Sqrt(2.0);
            double dbuv = 20.0 * Math.Log10(Math.Max(vrms, 1e-18) * 1e6);
            double irmsMa = (vrms / Math.Max(_powerZ0, 1e-6)) * 1000.0;

            SetBox(CalcDbmBox, dbm.ToString("F2", CultureInfo.InvariantCulture), src);
            SetBox(CalcDbwBox, dbw.ToString("F2", CultureInfo.InvariantCulture), src);
            SetBox(CalcWattBox, watts.ToString("G5", CultureInfo.InvariantCulture), src);
            SetBox(CalcMwBox, mw.ToString("G5", CultureInfo.InvariantCulture), src);
            SetBox(CalcVrmsBox, vrms.ToString("G5", CultureInfo.InvariantCulture), src);
            SetBox(CalcVppBox, vpp.ToString("G5", CultureInfo.InvariantCulture), src);

            CalcPowerResult.Text = Pick($"参考阻抗 {_powerZ0:F0} Ω：电平 {dbuv:F2} dBμV   |   有效电流 Irms = {irmsMa:G4} mA", $"Z0 = {_powerZ0:F0} Ω: {dbuv:F2} dBμV   |   Irms = {irmsMa:G4} mA");
        }
        finally { _calcSyncing = false; }
    }

    // =========================================================================
    // 2. Bidirectional VSWR <-> RL <-> |Gamma| <-> Mismatch Loss
    // =========================================================================
    private void MatchField_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _calcSyncing || sender is not TextBox src) return;
        if (!TryParse(src, out double val))
        {
            src.Tag = "Invalid";
            CalcVswrResult.Text = Pick("—（输入无效，请输入合法数值）", "— (Invalid input; enter a finite number)");
            return;
        }

        if ((ReferenceEquals(src, CalcRlBox) && Math.Abs(val) <= 1e-9)
            || (ReferenceEquals(src, CalcGammaBox) && Math.Abs(val - 1.0) <= 1e-9))
        {
            ClearTags(CalcVswrBox, CalcRlBox, CalcGammaBox, CalcMlBox);
            _calcSyncing = true;
            try
            {
                SetBox(CalcVswrBox, "∞", src);
                SetBox(CalcRlBox, "0.00", src);
                SetBox(CalcGammaBox, "1.0000", src);
                SetBox(CalcMlBox, "∞", src);
                CalcVswrResult.Text = Pick("S11 = 0.00 dB（全反射）  |  反射功率 100.00%  |  传输效率 0.00%", "S11 = 0.00 dB (Total Reflection)  |  Refl 100.00%  |  Trans 0.00%");
            }
            finally { _calcSyncing = false; }
            return;
        }

        double vswr;
        bool valid = true;
        if (ReferenceEquals(src, CalcVswrBox))
        {
            if (val < 1.0 || val > 20000.0) valid = false;
            vswr = val;
        }
        else if (ReferenceEquals(src, CalcRlBox))
        {
            if (val < 0.0 || val > 120.0) valid = false;
            vswr = valid ? CascadeEngine.ReturnLossDbToVswr(val) : 0.0;
        }
        else if (ReferenceEquals(src, CalcGammaBox))
        {
            if (val < 0.0 || val >= 1.0) valid = false;
            vswr = valid ? CascadeEngine.GammaToVswr(Math.Min(val, 0.9999)) : 0.0;
        }
        else if (ReferenceEquals(src, CalcMlBox))
        {
            if (val < 0.0 || 1.0 - Math.Pow(10.0, -val / 10.0) >= 0.9998) valid = false;
            double g = valid ? CascadeEngine.MismatchLossDbToGamma(val) : 1.0;
            vswr = valid ? CascadeEngine.GammaToVswr(g) : 0.0;
        }
        else return;

        if (!valid || !double.IsFinite(vswr) || vswr < 1.0)
        {
            src.Tag = "Invalid";
            CalcVswrResult.Text = Pick("—（输入超出物理范围：VSWR 1~20000、RL 0~120 dB、|Γ| 0~1、ML 0~36.98 dB）", "— (Out of range: VSWR 1–20000, RL 0–120 dB, |Γ| 0–1, ML 0–36.98 dB)");
            return;
        }
        ClearTags(CalcVswrBox, CalcRlBox, CalcGammaBox, CalcMlBox);
        SyncMatchFromVswr(Math.Min(vswr, 20000.0), src);
    }

    private void SyncMatchFromVswr(double vswr, TextBox? src)
    {
        _calcSyncing = true;
        try
        {
            double gamma = CascadeEngine.VswrToGamma(vswr);
            double rl = CascadeEngine.VswrToReturnLossDb(vswr);
            double ml = CascadeEngine.VswrToMismatchLossDb(vswr);
            double reflPct = gamma * gamma * 100.0;
            double transPct = Math.Max(100.0 - reflPct, 0.0);

            SetBox(CalcVswrBox, vswr.ToString("F3", CultureInfo.InvariantCulture), src);
            SetBox(CalcRlBox, rl.ToString("F2", CultureInfo.InvariantCulture), src);
            SetBox(CalcGammaBox, gamma.ToString("F4", CultureInfo.InvariantCulture), src);
            SetBox(CalcMlBox, ml.ToString("F3", CultureInfo.InvariantCulture), src);

            CalcVswrResult.Text = Pick($"S11 = -{rl:F2} dB   |   反射功率 {reflPct:F2}%   |   传输效率 {transPct:F2}%", $"S11 = -{rl:F2} dB   |   Reflected {reflPct:F2}%   |   Transmitted {transPct:F2}%");
        }
        finally { _calcSyncing = false; }
    }

    // =========================================================================
    // 3. Bidirectional FSPL & Wavelength (f <-> lambda, d <-> FSPL)
    // =========================================================================
    private void FsplField_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _calcSyncing || sender is not TextBox src) return;
        if (!TryParse(src, out double val))
        {
            src.Tag = "Invalid";
            CalcFsplResult.Text = Pick("—（输入无效，请输入合法正数）", "— (Invalid input; enter a positive number)");
            return;
        }

        bool hasValidFreq = TryParse(CalcFreqGhzBox, out double fParsed) && fParsed > 0.0 && fParsed <= 10000.0;
        bool hasValidDist = TryParse(CalcDistKmBox, out double dParsed) && dParsed > 0.0 && dParsed <= 1e9;
        double fGhz = hasValidFreq ? fParsed : double.NaN;
        double dKm = hasValidDist ? dParsed : double.NaN;
        bool valid = true;
        bool siblingInvalid = false;

        if (ReferenceEquals(src, CalcFreqGhzBox))
        {
            if (val <= 0 || val > 10000.0) valid = false;
            else { fGhz = val; siblingInvalid = !hasValidDist; }
        }
        else if (ReferenceEquals(src, CalcWaveMmBox))
        {
            if (val <= 0 || val > 1e9) valid = false;
            else
            {
                fGhz = 299.792458 / val;
                if (fGhz <= 0 || fGhz > 10000.0) valid = false;
                else siblingInvalid = !hasValidDist;
            }
        }
        else if (ReferenceEquals(src, CalcDistKmBox))
        {
            if (val <= 0 || val > 1e9) valid = false;
            else { dKm = val; siblingInvalid = !hasValidFreq; }
        }
        else if (ReferenceEquals(src, CalcFsplBox))
        {
            if (val < -50.0 || val > 400.0) valid = false;
            else if (!hasValidFreq) siblingInvalid = true;
            else
            {
                dKm = CascadeEngine.FsplToDistanceKm(val, fGhz);
                if (!double.IsFinite(dKm) || dKm < 1e-12 || dKm > 1e9) valid = false;
            }
        }

        if (!valid)
        {
            src.Tag = "Invalid";
            CalcFsplResult.Text = Pick("—（输入超出范围：频率/距离须 > 0，FSPL -50~400 dB）", "— (Out of range: freq/dist > 0, FSPL -50 to 400 dB)");
            return;
        }
        if (siblingInvalid || !double.IsFinite(fGhz) || !double.IsFinite(dKm) || fGhz <= 0 || dKm <= 0)
        {
            src.Tag = null;
            CalcFsplResult.Text = Pick("—（请先修正另一项标红的频率/距离输入）", "— (Fix the other highlighted frequency/distance field first)");
            return;
        }
        ClearTags(CalcFreqGhzBox, CalcWaveMmBox, CalcDistKmBox, CalcFsplBox);
        UpdateFsplFromFreqDist(fGhz, dKm, src);
    }

    private void UpdateFsplFromFreqDist(double fGhz, double dKm, TextBox? src)
    {
        _calcSyncing = true;
        try
        {
            double waveMm = 299.792458 / Math.Max(fGhz, 1e-12);
            double fspl = CascadeEngine.FsplDb(fGhz, dKm);
            if (!double.IsFinite(waveMm) || !double.IsFinite(fspl)) return;

            SetBox(CalcFreqGhzBox, fGhz.ToString("G5", CultureInfo.InvariantCulture), src);
            SetBox(CalcWaveMmBox, waveMm.ToString("G5", CultureInfo.InvariantCulture), src);
            SetBox(CalcDistKmBox, dKm.ToString("G5", CultureInfo.InvariantCulture), src);
            SetBox(CalcFsplBox, fspl.ToString("F2", CultureInfo.InvariantCulture), src);

            CalcFsplResult.Text = $"λ/4 = {waveMm * 0.25:G4} mm   |   λ/2 = {waveMm * 0.5:G4} mm   |   FSPL = {fspl:F2} dB";
        }
        finally { _calcSyncing = false; }
    }

    // =========================================================================
    // 4. Thermal Noise Floor & Receiver Sensitivity
    // =========================================================================
    private void NoiseField_Changed(object sender, TextChangedEventArgs e) { if (_ready) UpdateNoiseCalc(); }

    private void UpdateNoiseCalc()
    {
        bool bwOk = TryParse(CalcBwBox, out double b) && b > 0.0 && b <= 1e6;
        bool tOk = TryParse(CalcTempKBox, out double t) && t >= 1.0 && t <= 1e5;
        bool nfOk = TryParse(CalcNfBox, out double n) && n >= 0.0 && n <= 100.0;
        bool snrOk = TryParse(CalcSnrBox, out double s) && s >= -60.0 && s <= 120.0;
        CalcBwBox.Tag = bwOk ? null : "Invalid";
        CalcTempKBox.Tag = tOk ? null : "Invalid";
        CalcNfBox.Tag = nfOk ? null : "Invalid";
        CalcSnrBox.Tag = snrOk ? null : "Invalid";
        if (!bwOk || !tOk || !nfOk || !snrOk)
        {
            CalcNoiseResult.Text = Pick("—（输入无效，请检查带宽/温度/NF/SNR 范围）", "— (Invalid input; check BW / Temp / NF / SNR ranges)");
            return;
        }

        double n0 = CascadeEngine.ThermalNoiseDensityDbmHz(t);
        double ktb = n0 + 10.0 * Math.Log10(b * 1e6);
        double fLin = CascadeEngine.DbToLin(n);
        double tSys = t + Math.Max(fLin - 1.0, 0.0) * CascadeEngine.T0Kelvin;
        double mds = 10.0 * Math.Log10(CascadeEngine.KBoltzmann * tSys * b * 1e6 * 1000.0);
        double sens = mds + s;
        CalcNoiseResult.Text = Pick($"kTB = {ktb:F2} dBm（T_sys {tSys:F0} K）  |  MDS = {mds:F2} dBm  |  灵敏度 = {sens:F2} dBm", $"kTB = {ktb:F2} dBm (T_sys {tSys:F0} K)  |  MDS = {mds:F2} dBm  |  Sens = {sens:F2} dBm");
    }

    // =========================================================================
    // 5. Matched Pi / Tee Resistive Attenuator Network
    // =========================================================================
    private void AttField_Changed(object sender, TextChangedEventArgs e) { if (_ready) UpdateAttCalc(); }

    private void UpdateAttCalc()
    {
        bool aOk = TryParse(CalcAttDbBox, out double attDb) && attDb >= 0.05 && attDb <= 80.0;
        bool zOk = TryParse(CalcAttZ0Box, out double z0) && z0 >= 1.0 && z0 <= 1000.0;
        CalcAttDbBox.Tag = aOk ? null : "Invalid";
        CalcAttZ0Box.Tag = zOk ? null : "Invalid";
        if (!aOk || !zOk)
        {
            CalcAttResult.Text = Pick("—（输入无效：衰减量 0.05~80 dB，阻抗 1~1000 Ω）", "— (Invalid: Atten 0.05–80 dB, Z0 1–1000 Ω)");
            return;
        }
        var (piShunt, piSeries) = CascadeEngine.CalcPiAttenuator(attDb, z0);
        var (teeSeries, teeShunt) = CascadeEngine.CalcTeeAttenuator(attDb, z0);
        CalcAttResult.Text = Pick(
            $"π 型网络：并联电阻 R1 = {piShunt:F2} Ω (×2)   |   串联电阻 R2 = {piSeries:F2} Ω\nT 型网络：串联电阻 R1 = {teeSeries:F2} Ω (×2)   |   并联电阻 R2 = {teeShunt:F2} Ω",
            $"Pi Pad: Shunt R1 = {piShunt:F2} Ω (×2)   |   Series R2 = {piSeries:F2} Ω\nTee Pad: Series R1 = {teeSeries:F2} Ω (×2)   |   Shunt R2 = {teeShunt:F2} Ω");
    }

    // =========================================================================
    // 6. IM3 Suppression & SFDR
    // =========================================================================
    private void Im3Field_Changed(object sender, TextChangedEventArgs e) { if (_ready) UpdateIm3Calc(); }

    private void UpdateIm3Calc()
    {
        bool pOk = TryParse(CalcImPoutBox, out double pout) && pout >= -220.0 && pout <= 150.0;
        bool oOk = TryParse(CalcImOip3Box, out double oip3) && oip3 >= -220.0 && oip3 <= 150.0;
        bool nOk = TryParse(CalcImNoiseBox, out double nout) && nout >= -250.0 && nout <= 100.0;
        CalcImPoutBox.Tag = pOk ? null : "Invalid";
        CalcImOip3Box.Tag = oOk ? null : "Invalid";
        CalcImNoiseBox.Tag = nOk ? null : "Invalid";
        if (!pOk || !oOk || !nOk)
        {
            CalcIm3Result.Text = Pick("—（输入无效或超范围：电平 -220~+150 dBm，噪底 -250~+100 dBm）", "— (Invalid/out of range: power -220 to +150 dBm, noise -250 to +100 dBm)");
            return;
        }
        double im3RelDbc = 2.0 * (pout - oip3);
        double im3Dbm = pout + im3RelDbc;
        double sfdr = (2.0 / 3.0) * (oip3 - nout);
        if (!double.IsFinite(im3RelDbc) || !double.IsFinite(im3Dbm) || !double.IsFinite(sfdr))
        {
            CalcIm3Result.Text = Pick("—（数值溢出，请检查输入范围）", "— (Numeric overflow; check input ranges)");
            return;
        }
        CalcIm3Result.Text = Pick(
            $"三阶互调相对电平 IM3 = {im3RelDbc:+0.0;-0.0;0.0} dBc   |   互调电平 = {im3Dbm:F1} dBm\n无杂散动态范围 SFDR = {sfdr:F2} dB",
            $"IM3 Suppression = {im3RelDbc:+0.0;-0.0;0.0} dBc   |   IM3 Tone = {im3Dbm:F1} dBm\nSFDR = {sfdr:F2} dB");
    }

    // =========================================================================
    // 7. Noise Temperature (Te) & Quick 2-Stage Friis Cascade
    // =========================================================================
    private void FriisField_Changed(object sender, TextChangedEventArgs e) { if (_ready) UpdateFriisCalc(); }

    private void UpdateFriisCalc()
    {
        bool n1Ok = TryParse(CalcFriisNf1Box, out double nf1) && nf1 >= 0.0 && nf1 <= 60.0;
        bool g1Ok = TryParse(CalcFriisG1Box, out double g1) && g1 >= -60.0 && g1 <= 80.0;
        bool n2Ok = TryParse(CalcFriisNf2Box, out double nf2) && nf2 >= 0.0 && nf2 <= 60.0;
        CalcFriisNf1Box.Tag = n1Ok ? null : "Invalid";
        CalcFriisG1Box.Tag = g1Ok ? null : "Invalid";
        CalcFriisNf2Box.Tag = n2Ok ? null : "Invalid";
        if (!n1Ok || !g1Ok || !n2Ok)
        {
            CalcFriisResult.Text = Pick("—（输入无效：NF 0~60 dB，增益 -60~80 dB）", "— (Invalid: NF 0–60 dB, Gain -60 to 80 dB)");
            return;
        }

        double f1 = CascadeEngine.DbToLin(nf1);
        double g1Lin = CascadeEngine.DbToLin(g1);
        double f2 = CascadeEngine.DbToLin(nf2);
        double fTot = f1 + (f2 - 1.0) / Math.Max(g1Lin, 1e-12);
        double nfTot = CascadeEngine.LinToDb(fTot);
        double te1 = (f1 - 1.0) * CascadeEngine.T0Kelvin;
        double teTot = (fTot - 1.0) * CascadeEngine.T0Kelvin;
        CalcFriisResult.Text = Pick(
            $"两级总 NF = {nfTot:F2} dB（后级引入恶化 +{Math.Max(nfTot - nf1, 0.0):F2} dB）\n等效噪声温度：一级 Te1 = {te1:F1} K   |   级联总 Te = {teTot:F1} K",
            $"2-Stage NF = {nfTot:F2} dB (Stage 2 degradation +{Math.Max(nfTot - nf1, 0.0):F2} dB)\nNoise Temp: Te1 = {te1:F1} K   |   Cascade Te = {teTot:F1} K");
    }

    // =========================================================================
    // 8. Guided Wavelength (lambda_g) & Copper Skin Depth
    // =========================================================================
    private void WaveSkinField_Changed(object sender, TextChangedEventArgs e) { if (_ready) UpdateWaveSkinCalc(); }

    private void UpdateWaveSkinCalc()
    {
        bool fOk = TryParse(CalcWaveFreqBox, out double fGhz) && fGhz >= 1e-4 && fGhz <= 1000.0;
        bool eOk = TryParse(CalcEpsEffBox, out double epsEff) && epsEff >= 1.0 && epsEff <= 100.0;
        CalcWaveFreqBox.Tag = fOk ? null : "Invalid";
        CalcEpsEffBox.Tag = eOk ? null : "Invalid";
        if (!fOk || !eOk)
        {
            CalcWaveSkinResult.Text = Pick("—（输入无效：频率 0.0001~1000 GHz，εeff 1~100）", "— (Invalid: Freq 0.0001–1000 GHz, ε_eff 1–100)");
            return;
        }

        double lambda0Mm = 299.792458 / fGhz;
        double lambdaGMm = lambda0Mm / Math.Sqrt(epsEff);
        double fHz = fGhz * 1e9;
        double skinUm = 1e6 / Math.Sqrt(Math.PI * fHz * 4e-7 * Math.PI * 5.8e7);
        double degPerMm = 360.0 / Math.Max(lambdaGMm, 1e-9);
        CalcWaveSkinResult.Text = Pick(
            $"导波波长 λg = {lambdaGMm:F2} mm   |   λg/4 = {lambdaGMm * 0.25:F2} mm   |   λg/2 = {lambdaGMm * 0.5:F2} mm\n相位常数 {degPerMm:F1} °/mm   |   纯铜趋肤深度 δ = {skinUm:F3} μm（3δ = {skinUm * 3.0:F2} μm）",
            $"Guided λg = {lambdaGMm:F2} mm   |   λg/4 = {lambdaGMm * 0.25:F2} mm   |   λg/2 = {lambdaGMm * 0.5:F2} mm\nPhase {degPerMm:F1} °/mm   |   Cu Skin Depth δ = {skinUm:F3} μm (3δ = {skinUm * 3.0:F2} μm)");
    }

    private void RefreshAllCalculators()
    {
        // Re-localize even invalid or total-reflection ("∞") states when switching ZH <-> EN live
        if (new[] { CalcDbmBox, CalcDbwBox, CalcWattBox, CalcMwBox, CalcVrmsBox, CalcVppBox }.Any(b => b.Tag != null))
            CalcPowerResult.Text = Pick("—（输入无效或超出换算范围：-220 ~ +150 dBm）", "— (Invalid or out of range: -220 to +150 dBm)");
        else if (TryParse(CalcDbmBox, out double dbm) && dbm >= -220.0 && dbm <= 150.0)
            SyncPowerFromDbm(dbm, null);

        if (new[] { CalcVswrBox, CalcRlBox, CalcGammaBox, CalcMlBox }.Any(b => b.Tag != null))
            CalcVswrResult.Text = Pick("—（输入超出物理范围：VSWR 1~20000、RL 0~120 dB、|Γ| 0~1、ML 0~36.98 dB）", "— (Out of range: VSWR 1–20000, RL 0–120 dB, |Γ| 0–1, ML 0–36.98 dB)");
        else if (CalcVswrBox.Text.Trim() == "∞")
            CalcVswrResult.Text = Pick("S11 = 0.00 dB（全反射）  |  反射功率 100.00%  |  传输效率 0.00%", "S11 = 0.00 dB (Total Reflection)  |  Refl 100.00%  |  Trans 0.00%");
        else if (TryParse(CalcVswrBox, out double vswr) && vswr >= 1.0 && vswr <= 20000.0)
            SyncMatchFromVswr(vswr, null);

        if (new[] { CalcFreqGhzBox, CalcWaveMmBox, CalcDistKmBox, CalcFsplBox }.Any(b => b.Tag != null))
            CalcFsplResult.Text = Pick("—（输入超出范围：频率/距离须 > 0，FSPL -50~400 dB）", "— (Out of range: freq/dist > 0, FSPL -50 to 400 dB)");
        else if (TryParse(CalcFreqGhzBox, out double f) && f > 0 && TryParse(CalcDistKmBox, out double d) && d > 0)
            UpdateFsplFromFreqDist(f, d, null);

        UpdateNoiseCalc();
        UpdateAttCalc();
        UpdateIm3Calc();
        UpdateFriisCalc();
        UpdateWaveSkinCalc();
    }
}
