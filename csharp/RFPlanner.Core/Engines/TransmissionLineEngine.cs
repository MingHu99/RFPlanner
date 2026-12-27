using System.Globalization;
using RFPlanner.Core.Localization;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public enum TransmissionLineKind
{
    Microstrip,
    CoupledMicrostrip,
    CoplanarWaveguideGrounded,
    Stripline
}

public sealed record SubstratePreset(
    string Id,
    string NameZh,
    string NameEn,
    double Er,
    double TanD,
    double HeightMm,
    double CopperUm,
    double RoughnessUm)
{
    public string DisplayName => Pick(NameZh, NameEn);
}

public sealed record ConductorPreset(
    string Id,
    string NameZh,
    string NameEn,
    double ConductivitySm)
{
    public string DisplayName => Pick(NameZh, NameEn);
}

public sealed class TransmissionLineInput
{
    public TransmissionLineKind Kind { get; set; } = TransmissionLineKind.Microstrip;
    /// <summary>Trace width W (mm).</summary>
    public double WidthMm { get; set; } = 1.11;
    /// <summary>Substrate thickness H (mm) for Microstrip/Coupled/CPWG, or total ground-to-ground spacing B (mm) for Stripline.</summary>
    public double HeightMm { get; set; } = 0.508;
    /// <summary>Copper conductor thickness T (mm). Default 0.035 mm (1 oz).</summary>
    public double ThicknessMm { get; set; } = 0.035;
    /// <summary>Edge-to-edge trace spacing S (mm) for Coupled Microstrip, or trace-to-coplanar-GND gap G (mm) for CPWG.</summary>
    public double GapMm { get; set; } = 0.25;
    /// <summary>Physical transmission line length L (mm).</summary>
    public double LengthMm { get; set; } = 10.0;
    /// <summary>Relative dielectric constant εr (>= 1.0).</summary>
    public double Er { get; set; } = 3.66;
    /// <summary>Dielectric loss tangent tanδ (>= 0).</summary>
    public double TanD { get; set; } = 0.0037;
    /// <summary>Conductor electrical conductivity σ (S/m). Annealed copper = 5.8e7.</summary>
    public double ConductivitySm { get; set; } = 5.8e7;
    /// <summary>Conductor RMS surface roughness Rq (µm) for Hammerstad-Bekkadal loss correction.</summary>
    public double RoughnessUm { get; set; } = 0.5;
    /// <summary>Operating frequency f (GHz).</summary>
    public double FreqGhz { get; set; } = 10.0;

    public TransmissionLineInput Clone() => (TransmissionLineInput)MemberwiseClone();
}

public sealed class TransmissionLineResult
{
    public TransmissionLineKind Kind { get; init; }
    public bool IsValid { get; init; } = true;
    public string? ErrorMessage { get; init; }
    public string? WarningMessage { get; init; }

    /// <summary>Primary characteristic impedance Z0 (Ω), or Zdiff (Ω) for Coupled Microstrip.</summary>
    public double Z0Ohm { get; init; }
    /// <summary>Quasi-static DC characteristic impedance Z0(0) (Ω).</summary>
    public double Z0StaticOhm { get; init; }
    /// <summary>Frequency-dependent effective dielectric constant ε_eff(f) (odd-mode for Coupled Microstrip).</summary>
    public double ErEff { get; init; }
    /// <summary>Quasi-static effective dielectric constant ε_eff(0).</summary>
    public double ErEffStatic { get; init; }

    // Coupled / Differential Microstrip metrics
    public double? Z0EvenOhm { get; init; }
    public double? Z0OddOhm { get; init; }
    public double? ZDiffOhm { get; init; }
    public double? ZCommonOhm { get; init; }
    public double? CouplingFactor { get; init; }
    public double? CouplingDb { get; init; }
    public double? ErEffEven { get; init; }
    public double? ErEffOdd { get; init; }

    // Guided propagation & electrical length
    public double WavelengthMm { get; init; }
    public double QuarterWaveMm { get; init; }
    public double PhaseVelocityRatio { get; init; }
    public double DelayPsPerMm { get; init; }
    public double TotalDelayPs { get; init; }
    public double ElectricalLengthDeg { get; init; }

    // Loss breakdown (attenuation positive in dB/cm and total dB)
    public double ConductorLossDbPerCm { get; init; }
    public double DielectricLossDbPerCm { get; init; }
    public double TotalLossDbPerCm { get; init; }
    public double TotalLossDb { get; init; }
    public double SkinDepthUm { get; init; }
    public double RoughnessFactor { get; init; }
    public double EffectiveWidthMm { get; init; }
    public double? Te1CutoffGhz { get; init; }
}

/// <summary>
/// Closed-form RF planar transmission line analysis &amp; synthesis engine:
/// - Single-ended Microstrip: Hammerstad-Jensen (1980) + finite-t + Kirschning-Jansen (1982) dispersion
/// - Edge-Coupled / Differential Microstrip: Kirschning-Jansen (1984) even/odd modes
/// - Grounded Coplanar Waveguide (CPWG / CBCPW): exact AGM complete elliptic-integral conformal mapping
/// - Symmetric Stripline: Wheeler (1978) / Cohn finite-thickness closed form (&lt;0.2% vs exact elliptic)
/// - Loss model: Wheeler incremental inductance + Hammerstad-Bekkadal RMS roughness + dielectric tanδ
/// </summary>
public static class TransmissionLineEngine
{
    private const double C0 = 299_792_458.0; // m/s
    private const double Mu0 = 4.0e-7 * Math.PI; // H/m
    private const double Eta0 = 376.730313668; // Ohm
    private const double NpToDb = 8.685889638065035; // 20 / ln(10)

    public static IReadOnlyList<SubstratePreset> SubstratePresets { get; } =
    [
        new("ro4350b_20", "Rogers RO4350B · 20 mil (0.508 mm)", "Rogers RO4350B · 20 mil (0.508 mm)", 3.66, 0.0037, 0.508, 35.0, 0.5),
        new("ro4350b_10", "Rogers RO4350B · 10 mil (0.254 mm)", "Rogers RO4350B · 10 mil (0.254 mm)", 3.66, 0.0037, 0.254, 35.0, 0.5),
        new("ro4003c_20", "Rogers RO4003C · 20 mil (0.508 mm)", "Rogers RO4003C · 20 mil (0.508 mm)", 3.55, 0.0027, 0.508, 35.0, 0.5),
        new("rt5880_20",  "Rogers RT/duroid 5880 · 20 mil (0.508 mm)", "Rogers RT/duroid 5880 · 20 mil (0.508 mm)", 2.20, 0.0009, 0.508, 17.5, 0.4),
        new("rt5880_10",  "Rogers RT/duroid 5880 · 10 mil (0.254 mm)", "Rogers RT/duroid 5880 · 10 mil (0.254 mm)", 2.20, 0.0009, 0.254, 17.5, 0.4),
        new("ro3003_10",  "Rogers RO3003 · 10 mil (0.254 mm)", "Rogers RO3003 · 10 mil (0.254 mm)", 3.00, 0.0010, 0.254, 17.5, 0.4),
        new("fr4_16",     "FR-4 标准板 · 1.6 mm (εr=4.4)", "FR-4 Standard · 1.6 mm (εr=4.4)", 4.40, 0.0200, 1.600, 35.0, 1.0),
        new("fr4_08",     "FR-4 多层板 · 0.8 mm (εr=4.4)", "FR-4 Multilayer · 0.8 mm (εr=4.4)", 4.40, 0.0200, 0.800, 35.0, 1.0),
        new("fr4_02",     "FR-4 表层介质 · 0.2 mm (εr=4.3)", "FR-4 Outer Prepreg · 0.2 mm (εr=4.3)", 4.30, 0.0180, 0.200, 35.0, 0.8),
        new("megtron6",   "Panasonic Megtron 6 · 0.25 mm (εr=3.4)", "Panasonic Megtron 6 · 0.25 mm (εr=3.4)", 3.40, 0.0020, 0.250, 17.5, 0.4),
        new("alumina",    "氧化铝陶瓷 Al2O3 99.6% · 0.254 mm", "Alumina 99.6% · 10 mil (0.254 mm)", 9.80, 0.0001, 0.254, 5.0, 0.1)
    ];

    public static IReadOnlyList<ConductorPreset> ConductorPresets { get; } =
    [
        new("cu_annealed", "退火铜 Copper (5.8×10⁷ S/m)", "Annealed Copper (5.8×10⁷ S/m)", 5.8e7),
        new("cu_ed",       "电解铜 ED Copper (4.5×10⁷ S/m)", "ED Copper (4.5×10⁷ S/m)", 4.5e7),
        new("au",          "金 Gold (4.1×10⁷ S/m)", "Gold (4.1×10⁷ S/m)", 4.1e7),
        new("ag",          "银 Silver (6.17×10⁷ S/m)", "Silver (6.17×10⁷ S/m)", 6.17e7),
        new("al",          "铝 Aluminum (3.54×10⁷ S/m)", "Aluminum (3.54×10⁷ S/m)", 3.54e7)
    ];

    public static string TopologyLabel(TransmissionLineKind kind) => kind switch
    {
        TransmissionLineKind.Microstrip => Loc.Get("TLine.Kind.Microstrip"),
        TransmissionLineKind.CoupledMicrostrip => Loc.Get("TLine.Kind.Coupled"),
        TransmissionLineKind.CoplanarWaveguideGrounded => Loc.Get("TLine.Kind.Cpwg"),
        TransmissionLineKind.Stripline => Loc.Get("TLine.Kind.Stripline"),
        _ => kind.ToString()
    };

    public static TransmissionLineResult Analyze(TransmissionLineInput inp)
    {
        if (inp == null)
            return Error(TransmissionLineKind.Microstrip, Pick("参数为空", "Null input"));
        if (!double.IsFinite(inp.WidthMm) || inp.WidthMm <= 1e-4 || inp.WidthMm > 500.0)
            return Error(inp.Kind, Pick("线宽 W 须在 0.0001 ~ 500 mm 范围内", "Trace width W must be in 0.0001–500 mm"));
        if (!double.IsFinite(inp.HeightMm) || inp.HeightMm <= 1e-4 || inp.HeightMm > 200.0)
            return Error(inp.Kind, Pick("介质厚度 H/B 须在 0.0001 ~ 200 mm 范围内", "Dielectric height H/B must be in 0.0001–200 mm"));
        if (!double.IsFinite(inp.ThicknessMm) || inp.ThicknessMm < 0.0 || inp.ThicknessMm > 10.0)
            return Error(inp.Kind, Pick("铜厚 T 须在 0 ~ 10 mm 范围内", "Copper thickness T must be in 0–10 mm"));
        if (inp.Kind == TransmissionLineKind.Stripline && inp.ThicknessMm >= inp.HeightMm * 0.8)
            return Error(inp.Kind, Pick("带状线铜厚 T 须小于总介质厚度 B 的 80%", "Stripline copper T must be < 80% of total spacing B"));
        if (inp.Kind is TransmissionLineKind.CoupledMicrostrip or TransmissionLineKind.CoplanarWaveguideGrounded
            && (!double.IsFinite(inp.GapMm) || inp.GapMm <= 1e-4 || inp.GapMm > 500.0))
            return Error(inp.Kind, Pick("间距 S/G 须在 0.0001 ~ 500 mm 范围内", "Spacing/gap S or G must be in 0.0001–500 mm"));
        if (!double.IsFinite(inp.LengthMm) || inp.LengthMm <= 0.0 || inp.LengthMm > 100_000.0)
            return Error(inp.Kind, Pick("物理长度 L 须在 (0, 100000] mm 范围内", "Physical length L must be in (0, 100000] mm"));
        if (!double.IsFinite(inp.Er) || inp.Er < 1.0 || inp.Er > 128.0)
            return Error(inp.Kind, Pick("相对介电常数 εr 须在 1.0 ~ 128 范围内", "Dielectric constant εr must be in 1.0–128"));
        if (!double.IsFinite(inp.TanD) || inp.TanD < 0.0 || inp.TanD > 1.0)
            return Error(inp.Kind, Pick("损耗角正切 tanδ 须在 0 ~ 1 范围内", "Loss tangent tanδ must be in 0–1"));
        if (!double.IsFinite(inp.ConductivitySm) || inp.ConductivitySm < 1e4 || inp.ConductivitySm > 1e9)
            return Error(inp.Kind, Pick("电导率 σ 须在 10⁴ ~ 10⁹ S/m 范围内", "Conductivity σ must be in 10⁴–10⁹ S/m"));
        if (!double.IsFinite(inp.RoughnessUm) || inp.RoughnessUm < 0.0 || inp.RoughnessUm > 50.0)
            return Error(inp.Kind, Pick("表面粗糙度 Rq 须在 0 ~ 50 µm 范围内", "RMS roughness Rq must be in 0–50 µm"));
        if (!double.IsFinite(inp.FreqGhz) || inp.FreqGhz <= 1e-6 || inp.FreqGhz > 300.0)
            return Error(inp.Kind, Pick("频率 f 须在 1 kHz ~ 300 GHz 范围内", "Frequency f must be in 1 kHz–300 GHz"));

        double freqHz = inp.FreqGhz * 1e9;
        double skinDepthM = 1.0 / Math.Sqrt(Math.PI * freqHz * Mu0 * inp.ConductivitySm);
        double skinDepthUm = skinDepthM * 1e6;
        double rsOhm = Math.Sqrt(Math.PI * freqHz * Mu0 / inp.ConductivitySm);
        double rqRatio = skinDepthUm > 1e-12 ? inp.RoughnessUm / skinDepthUm : 0.0;
        double kRough = 1.0 + (2.0 / Math.PI) * Math.Atan(1.4 * rqRatio * rqRatio);
        double rsEff = rsOhm * kRough;

        // Finite metal thickness skin-depth correction (when T < ~3*delta, current fills full cross-section)
        double thinFactor = 1.0;
        if (inp.ThicknessMm > 1e-6)
        {
            double tOverDelta = (inp.ThicknessMm * 1e-3) / Math.Max(skinDepthM, 1e-12);
            if (tOverDelta < 5.0)
                thinFactor = 1.0 / Math.Max(Math.Tanh(Math.Max(tOverDelta, 0.05)), 0.05);
        }

        double z0, z0Static, erEff, erEffStatic, wEffMm, alphaCNpPerM, alphaDNpPerM;
        double? z0e = null, z0o = null, zDiff = null, zComm = null, kCpl = null, cplDb = null, erEven = null, erOdd = null;
        double? te1Ghz = null;
        string? warning = null;

        switch (inp.Kind)
        {
            case TransmissionLineKind.Microstrip:
            {
                var (zStat, eeStat, wEff, z01) = EvalMicrostripStatic(inp.WidthMm, inp.HeightMm, inp.ThicknessMm, inp.Er);
                var (zDisp, eeDisp) = ApplyKirschningJansenDispersion(zStat, eeStat, wEff / inp.HeightMm, inp.HeightMm, inp.Er, inp.FreqGhz);
                z0Static = zStat;
                erEffStatic = eeStat;
                z0 = zDisp;
                erEff = eeDisp;
                wEffMm = wEff;

                alphaDNpPerM = ComputeDielectricLossNpPerM(freqHz, inp.Er, erEff, inp.TanD);
                alphaCNpPerM = ComputeWheelerConductorLossNpPerM(
                    rsEff * thinFactor, z0, inp.WidthMm, inp.HeightMm, inp.ThicknessMm,
                    (w, h, t) => EvalMicrostripAirZ01(w, h, t));

                if (inp.Er > 1.001)
                {
                    double te1 = C0 / (4.0 * (inp.HeightMm * 1e-3) * Math.Sqrt(inp.Er - 1.0)) * 1e-9;
                    te1Ghz = te1;
                    if (inp.FreqGhz >= te1 * 0.75)
                        warning = Pick(
                            $"高频表面波预警：TE1 截止频率约 {te1:F1} GHz，当前 {inp.FreqGhz:0.##} GHz 建议减薄介质 H 或改用 CPWG",
                            $"High-freq surface-wave notice: TE1 cutoff ≈ {te1:F1} GHz; consider thinner H or CPWG at {inp.FreqGhz:0.##} GHz");
                }
                break;
            }

            case TransmissionLineKind.CoupledMicrostrip:
            {
                var cpl = EvalCoupledMicrostrip(inp.WidthMm, inp.GapMm, inp.HeightMm, inp.ThicknessMm, inp.Er, inp.FreqGhz);
                z0e = cpl.Z0e;
                z0o = cpl.Z0o;
                zDiff = 2.0 * cpl.Z0o;
                zComm = 0.5 * cpl.Z0e;
                kCpl = (cpl.Z0e - cpl.Z0o) / Math.Max(cpl.Z0e + cpl.Z0o, 1e-9);
                cplDb = kCpl > 1e-9 ? -20.0 * Math.Log10(kCpl.Value) : 120.0;
                erEven = cpl.ErEffEven;
                erOdd = cpl.ErEffOdd;

                z0Static = 2.0 * cpl.Z0oStatic;
                erEffStatic = cpl.ErEffOddStatic;
                z0 = zDiff.Value;
                erEff = cpl.ErEffOdd;
                wEffMm = cpl.WEffMm;

                alphaDNpPerM = ComputeDielectricLossNpPerM(freqHz, inp.Er, erEff, inp.TanD);
                alphaCNpPerM = ComputeWheelerConductorLossNpPerM(
                    rsEff * thinFactor, cpl.Z0o, inp.WidthMm, inp.HeightMm, inp.ThicknessMm,
                    (w, h, t) => EvalCoupledOddAirZ01(w, Math.Max(inp.GapMm + (inp.WidthMm - w), 1e-4), h, t));

                if (inp.Er > 1.001)
                {
                    double te1 = C0 / (4.0 * (inp.HeightMm * 1e-3) * Math.Sqrt(inp.Er - 1.0)) * 1e-9;
                    te1Ghz = te1;
                    if (inp.FreqGhz >= te1 * 0.75)
                        warning = Pick(
                            $"高频表面波预警：TE1 截止约 {te1:F1} GHz，奇偶模相速差可能导致共模转换",
                            $"Surface-wave notice: TE1 cutoff ≈ {te1:F1} GHz; even/odd velocity skew may increase mode conversion");
                }
                double uRatio = cpl.WEffMm / inp.HeightMm;
                double gRatio = inp.GapMm / inp.HeightMm;
                if (uRatio < 0.05 || uRatio > 20.0 || gRatio < 0.05)
                {
                    string domainWarn = Pick(
                        $"耦合微带 W/H={uRatio:0.##} 或 S/H={gRatio:0.##} 超出 Kirschning-Jansen 推荐范围 (0.05≤W/H≤20, S/H≥0.05)，结果仅供参考",
                        $"Coupled microstrip W/H={uRatio:0.##} or S/H={gRatio:0.##} is outside Kirschning-Jansen fit range (0.05≤W/H≤20, S/H≥0.05); approximate only");
                    warning = string.IsNullOrEmpty(warning) ? domainWarn : $"{warning}; {domainWarn}";
                }
                break;
            }

            case TransmissionLineKind.CoplanarWaveguideGrounded:
            {
                var (zStat, eeStat, wEff, _) = EvalCpwgStatic(inp.WidthMm, inp.GapMm, inp.HeightMm, inp.ThicknessMm, inp.Er);
                z0Static = zStat;
                erEffStatic = eeStat;
                z0 = zStat;
                erEff = eeStat;
                wEffMm = wEff;

                alphaDNpPerM = ComputeDielectricLossNpPerM(freqHz, inp.Er, erEff, inp.TanD);
                alphaCNpPerM = ComputeWheelerConductorLossNpPerM(
                    rsEff * thinFactor, z0, inp.WidthMm, inp.HeightMm, inp.ThicknessMm,
                    (w, h, t) => EvalCpwgAirZ01(w, Math.Max(inp.GapMm + (inp.WidthMm - w), 1e-4), h, t));

                double totalSlotMm = inp.WidthMm + 2.0 * inp.GapMm;
                double parPlateGhz = C0 / (2.0 * (totalSlotMm * 1e-3) * Math.Sqrt(inp.Er)) * 1e-9;
                te1Ghz = parPlateGhz;
                if (inp.FreqGhz >= parPlateGhz * 0.7)
                    warning = Pick(
                        $"CPWG 寄生模提示：W+2G={totalSlotMm:0.##} mm，建议共面地过孔间距 ≤ {0.25 * (C0 / (freqHz * Math.Sqrt(inp.Er)) * 1e3):0.##} mm (λg/4)",
                        $"CPWG parasitic-mode notice: keep via fence pitch ≤ {0.25 * (C0 / (freqHz * Math.Sqrt(inp.Er)) * 1e3):0.##} mm (λg/4)");
                break;
            }

            case TransmissionLineKind.Stripline:
            {
                var (zStat, wEff, _) = EvalStriplineStatic(inp.WidthMm, inp.HeightMm, inp.ThicknessMm, inp.Er);
                z0Static = zStat;
                erEffStatic = inp.Er;
                z0 = zStat;
                erEff = inp.Er;
                wEffMm = wEff;

                // Pure TEM in homogeneous dielectric: α_d = (π * f * √εr * tanδ) / c0
                alphaDNpPerM = (Math.PI * freqHz * Math.Sqrt(inp.Er) * inp.TanD) / C0;
                alphaCNpPerM = ComputeWheelerConductorLossNpPerM(
                    rsEff * thinFactor, z0, inp.WidthMm, inp.HeightMm, inp.ThicknessMm,
                    (w, b, t) => EvalStriplineAirZ01(w, b, t),
                    heightMultiplier: inp.ThicknessMm > 1e-6 ? 1.0 : 2.0); // Top/bottom GND recede dx/2 each (B->B+dx); T->T-dx adds the second dx unless T==0

                double te1 = C0 / (2.0 * (inp.HeightMm * 1e-3) * Math.Sqrt(inp.Er)) * 1e-9;
                te1Ghz = te1;
                if (inp.FreqGhz >= te1 * 0.75)
                    warning = Pick(
                        $"带状线高次模预警：TE 截止频率约 {te1:F1} GHz，建议减小层间距 B",
                        $"Stripline higher-order mode notice: TE cutoff ≈ {te1:F1} GHz; consider reducing ground spacing B");
                break;
            }

            default:
                return Error(inp.Kind, Pick("不支持的传输线类型", "Unsupported topology"));
        }

        double vpRatio = 1.0 / Math.Sqrt(Math.Max(erEff, 1.0));
        double lambdaGMm = (C0 / freqHz) * vpRatio * 1e3;
        double delayPsPerMm = (1e9 / (C0 * vpRatio)); // ps/mm = (1e-3 m / (c0*vp)) * 1e12 = 1e9 / (c0*vp)
        double totalDelayPs = delayPsPerMm * inp.LengthMm;
        double elecDeg = 360.0 * inp.LengthMm / Math.Max(lambdaGMm, 1e-12);

        double alphaCDbPerCm = Math.Max(alphaCNpPerM, 0.0) * NpToDb * 0.01;
        double alphaDDbPerCm = Math.Max(alphaDNpPerM, 0.0) * NpToDb * 0.01;
        double totalDbPerCm = alphaCDbPerCm + alphaDDbPerCm;
        double totalLossDb = totalDbPerCm * (inp.LengthMm * 0.1);

        return new TransmissionLineResult
        {
            Kind = inp.Kind,
            IsValid = true,
            WarningMessage = warning,
            Z0Ohm = z0,
            Z0StaticOhm = z0Static,
            ErEff = erEff,
            ErEffStatic = erEffStatic,
            Z0EvenOhm = z0e,
            Z0OddOhm = z0o,
            ZDiffOhm = zDiff,
            ZCommonOhm = zComm,
            CouplingFactor = kCpl,
            CouplingDb = cplDb,
            ErEffEven = erEven,
            ErEffOdd = erOdd,
            WavelengthMm = lambdaGMm,
            QuarterWaveMm = lambdaGMm * 0.25,
            PhaseVelocityRatio = vpRatio,
            DelayPsPerMm = delayPsPerMm,
            TotalDelayPs = totalDelayPs,
            ElectricalLengthDeg = elecDeg,
            ConductorLossDbPerCm = alphaCDbPerCm,
            DielectricLossDbPerCm = alphaDDbPerCm,
            TotalLossDbPerCm = totalDbPerCm,
            TotalLossDb = totalLossDb,
            SkinDepthUm = skinDepthUm,
            RoughnessFactor = kRough,
            EffectiveWidthMm = wEffMm,
            Te1CutoffGhz = te1Ghz
        };
    }

    /// <summary>
    /// Synthesizes trace width W (mm) for a target Z0 (or differential impedance Zdiff for Coupled Microstrip)
    /// and optionally physical length L (mm) for a target electrical length θ (degrees), by inverting the exact forward model.
    /// </summary>
    public static (bool Ok, double WidthMm, double LengthMm, TransmissionLineResult Result, string? Error) Synthesize(
        TransmissionLineInput template,
        double targetZOhm,
        double? targetElecDeg = null)
    {
        if (template == null)
            return (false, 0, 0, Error(TransmissionLineKind.Microstrip, Pick("参数为空", "Null input")), Pick("参数为空", "Null input"));
        if (!double.IsFinite(targetZOhm) || targetZOhm < 5.0 || targetZOhm > 300.0)
        {
            string msg = Pick("目标阻抗须在 5 ~ 300 Ω 范围内", "Target impedance must be in 5–300 Ω");
            return (false, template.WidthMm, template.LengthMm, Error(template.Kind, msg), msg);
        }
        if (targetElecDeg.HasValue && (!double.IsFinite(targetElecDeg.Value) || targetElecDeg.Value <= 0.0 || targetElecDeg.Value > 36000.0))
        {
            string msg = Pick("目标电长度须在 0 ~ 36000° 范围内", "Target electrical length must be in 0–36000°");
            return (false, template.WidthMm, template.LengthMm, Error(template.Kind, msg), msg);
        }

        const double HardMinW = 0.0001;
        const double HardMaxW = 500.0;
        double wMin = Math.Clamp(Math.Max(template.HeightMm * 1e-3, 0.002), HardMinW, HardMaxW);
        double wMax = Math.Clamp(Math.Min(Math.Max(template.HeightMm * 40.0, 40.0), 400.0), wMin * 2.0, HardMaxW);

        double EvalZ(double w)
        {
            var probe = template.Clone();
            probe.WidthMm = w;
            var r = Analyze(probe);
            return r.IsValid ? r.Z0Ohm : double.NaN;
        }

        double zAtMin = EvalZ(wMin);
        double zAtMax = EvalZ(wMax);
        if (!double.IsFinite(zAtMin) || !double.IsFinite(zAtMax))
        {
            var baseCheck = Analyze(template);
            string err = baseCheck.ErrorMessage ?? Pick("请先修正介质/频率参数后再综合反算", "Fix substrate/frequency inputs before synthesizing");
            return (false, template.WidthMm, template.LengthMm, Error(template.Kind, err), err);
        }

        // Expand geometrically up to forward-analysis physical bounds [HardMinW, HardMaxW] when initial bracket doesn't cover targetZOhm
        while (targetZOhm > zAtMin && wMin > HardMinW + 1e-12)
        {
            double nextW = Math.Max(wMin * 0.25, HardMinW);
            double nextZ = EvalZ(nextW);
            if (!double.IsFinite(nextZ)) break;
            wMin = nextW;
            zAtMin = nextZ;
            if (wMin <= HardMinW + 1e-12) break;
        }
        while (targetZOhm < zAtMax && wMax < HardMaxW - 1e-9)
        {
            double nextW = Math.Min(wMax * 2.0, HardMaxW);
            double nextZ = EvalZ(nextW);
            if (!double.IsFinite(nextZ)) break;
            wMax = nextW;
            zAtMax = nextZ;
            if (wMax >= HardMaxW - 1e-9) break;
        }

        // Z0 decreases monotonically as W increases (zAtMin > zAtMax)
        if (targetZOhm > zAtMin || targetZOhm < zAtMax)
        {
            string err = Pick(
                $"当前叠层下可实现阻抗范围为 {zAtMax:F1} ~ {zAtMin:F1} Ω，目标 {targetZOhm:F1} Ω 超出范围（请调整 H/B、εr 或间距）",
                $"Achievable impedance for this stackup is {zAtMax:F1}–{zAtMin:F1} Ω; target {targetZOhm:F1} Ω is out of range");
            return (false, template.WidthMm, template.LengthMm, Error(template.Kind, err), err);
        }

        // Geometric bisection in log(W) space for fast, rock-solid convergence across 5 decades of W/H
        double lo = Math.Log(wMin);
        double hi = Math.Log(wMax);
        double wBest = template.WidthMm;
        for (int iter = 0; iter < 64; iter++)
        {
            double mid = 0.5 * (lo + hi);
            wBest = Math.Exp(mid);
            double zMid = EvalZ(wBest);
            if (!double.IsFinite(zMid)) break;
            if (Math.Abs(zMid - targetZOhm) < 1e-5) break;
            if (zMid > targetZOhm) lo = mid;
            else hi = mid;
        }

        var finalInp = template.Clone();
        finalInp.WidthMm = wBest;
        var res = Analyze(finalInp);
        double synthLen = template.LengthMm;
        if (res.IsValid && targetElecDeg.HasValue && res.WavelengthMm > 1e-9)
        {
            synthLen = res.WavelengthMm * (targetElecDeg.Value / 360.0);
            if (synthLen > 100_000.0)
            {
                string lenErr = Pick(
                    $"当前频率下 {targetElecDeg.Value:0.#}° 对应物理长度 {synthLen:F1} mm 超出上限 (100,000 mm)",
                    $"At this frequency, {targetElecDeg.Value:0.#}° corresponds to L = {synthLen:F1} mm, exceeding the 100,000 mm limit");
                return (false, wBest, synthLen, Error(template.Kind, lenErr), lenErr);
            }
            finalInp.LengthMm = synthLen;
            res = Analyze(finalInp);
        }

        return (res.IsValid, wBest, synthLen, res, res.ErrorMessage);
    }

    // =========================================================================
    // 1. Single-Ended Microstrip (Hammerstad-Jensen 1980 + Kirschning-Jansen 1982)
    // =========================================================================
    private static double HammerstadZ01(double u)
    {
        u = Math.Max(u, 1e-6);
        double f = 6.0 + (2.0 * Math.PI - 6.0) * Math.Exp(-Math.Pow(30.666 / u, 0.7528));
        return (Eta0 / (2.0 * Math.PI)) * Math.Log(f / u + Math.Sqrt(1.0 + (2.0 / u) * (2.0 / u)));
    }

    private static double HammerstadErEff0(double u, double er)
    {
        u = Math.Max(u, 1e-6);
        double u4 = Math.Pow(u, 4.0);
        double a = 1.0
            + (1.0 / 49.0) * Math.Log((u4 + Math.Pow(u / 52.0, 2.0)) / (u4 + 0.432))
            + (1.0 / 18.7) * Math.Log(1.0 + Math.Pow(u / 18.1, 3.0));
        double b = 0.564 * Math.Pow((er - 0.9) / (er + 3.0), 0.053);
        return 0.5 * (er + 1.0) + 0.5 * (er - 1.0) * Math.Pow(1.0 + 10.0 / u, -a * b);
    }

    private static (double U1, double Ur) MicrostripThicknessAdjustedU(double wMm, double hMm, double tMm, double er)
    {
        double u = Math.Max(wMm / hMm, 1e-6);
        double th = Math.Max(tMm / hMm, 0.0);
        if (th <= 1e-9) return (u, u);
        double arg = Math.Sqrt(6.517 * u);
        double coth = arg > 20.0 ? 1.0 : Math.Cosh(arg) / Math.Sinh(arg);
        double du1 = (th / Math.PI) * Math.Log(1.0 + (4.0 * Math.E) / (th * coth * coth));
        double dur = 0.5 * (1.0 + 1.0 / Math.Cosh(Math.Sqrt(Math.Max(er - 1.0, 0.0)))) * du1;
        return (u + du1, u + dur);
    }

    private static double EvalMicrostripAirZ01(double wMm, double hMm, double tMm)
    {
        var (u1, _) = MicrostripThicknessAdjustedU(wMm, hMm, tMm, 1.0);
        return HammerstadZ01(u1);
    }

    private static (double Z0Static, double ErEffStatic, double WEffMm, double Z01) EvalMicrostripStatic(
        double wMm, double hMm, double tMm, double er)
    {
        var (u1, ur) = MicrostripThicknessAdjustedU(wMm, hMm, tMm, er);
        double z01Ur = HammerstadZ01(ur);
        double z01U1 = HammerstadZ01(u1);
        double ee0 = HammerstadErEff0(ur, er);
        double z0Static = z01Ur / Math.Sqrt(ee0);
        double ratio = z01Ur > 1e-9 ? z01U1 / z01Ur : 1.0;
        double eeT = Math.Clamp(ee0 * ratio * ratio, 1.0, er);
        return (z0Static, eeT, ur * hMm, z01U1);
    }

    private static (double Z0f, double ErEffF) ApplyKirschningJansenDispersion(
        double z0Static, double erEffStatic, double ur, double hMm, double er, double freqGhz)
    {
        if (er <= 1.0001 || erEffStatic <= 1.0 + 1e-6) return (z0Static, erEffStatic);
        double fn = freqGhz * hMm; // GHz * mm
        // Kirschning-Jansen (1982) permittivity dispersion: 0.0157 for fn in GHz*mm (0.157 was GHz*cm)
        double p1 = 0.27488
            + (0.6315 + 0.525 / Math.Pow(1.0 + 0.0157 * fn, 20.0)) * ur
            - 0.065683 * Math.Exp(-8.7513 * ur);
        double p2 = 0.33622 * (1.0 - Math.Exp(-0.03442 * er));
        double p3 = 0.0363 * Math.Exp(-4.6 * ur) * (1.0 - Math.Exp(-Math.Pow(fn / 38.7, 4.97)));
        double p4 = 1.0 + 2.751 * (1.0 - Math.Exp(-Math.Pow(er / 15.916, 8.0)));
        double p = Math.Max(p1 * p2 * Math.Pow((0.1844 + p3 * p4) * fn, 1.5763), 0.0);

        double erEffF = er - (er - erEffStatic) / (1.0 + p);

        // Full Jansen-Kirschning (1983) characteristic impedance dispersion (R1..R17)
        double r1 = 0.03891 * Math.Pow(er, 1.4);
        double r2 = 0.267 * Math.Pow(Math.Min(ur, 10.0), 7.0);
        double r3 = 4.766 * Math.Exp(-3.228 * Math.Pow(ur, 0.641));
        double r4 = 0.016 + Math.Pow(0.0514 * er, 4.524);
        double fn28 = fn / 28.843;
        double r5Frac = fn28 <= 1.0
            ? Math.Pow(fn28, 12.0) / (1.0 + 1.2992 * Math.Pow(fn28, 12.0))
            : 1.0 / (1.2992 + Math.Pow(1.0 / fn28, 12.0));
        double r6 = 22.20 * Math.Pow(Math.Min(ur, 20.0), 1.92);
        double r7 = 1.206 - 0.3144 * Math.Exp(-r1) * (1.0 - Math.Exp(-Math.Min(r2, 100.0)));
        double r8 = 1.0 + 1.275 * (1.0 - Math.Exp(-0.004625 * r3 * Math.Pow(er, 1.674) * Math.Pow(fn / 18.365, 2.745)));
        double erM1Pow6 = Math.Pow(er - 1.0, 6.0);
        double erTerm = double.IsFinite(erM1Pow6) ? erM1Pow6 / (1.0 + 10.0 * erM1Pow6) : 0.1;
        double r9 = 5.086 * r4 * (1.0 / (0.3838 + 0.386 * r4)) * Math.Exp(-Math.Min(r6, 100.0)) * r5Frac * erTerm;
        double r10 = 0.00044 * Math.Pow(er, 2.136) + 0.0184;
        double fn19 = fn / 19.47;
        double r11 = fn19 <= 1.0
            ? Math.Pow(fn19, 6.0) / (1.0 + 0.0962 * Math.Pow(fn19, 6.0))
            : 1.0 / (0.0962 + Math.Pow(1.0 / fn19, 6.0));
        double r12 = 1.0 / (1.0 + 0.00245 * ur * ur);
        double r13 = 0.9408 * Math.Pow(erEffF, r8) - 0.9603;
        double r14 = (0.9408 - r9) * Math.Pow(erEffStatic, r8) - 0.9603;
        double r15 = 0.707 * r10 * Math.Pow(fn / 12.3, 1.097);
        double r16 = 1.0 + 0.0503 * er * er * r11 * (1.0 - Math.Exp(-Math.Pow(Math.Min(ur / 15.0, 10.0), 6.0)));
        double r17 = r7 * (1.0 - 1.1241 * (r12 / r16) * Math.Exp(-0.026 * Math.Pow(fn, 1.15656) - r15));

        double z0f = (r13 > 1e-9 && r14 > 1e-9)
            ? z0Static * Math.Pow(r13 / r14, r17)
            : z0Static;
        return (z0f, erEffF);
    }

    // =========================================================================
    // 2. Edge-Coupled / Differential Microstrip (Kirschning-Jansen 1984)
    // =========================================================================
    private static double SafePow10Frac(double g, double c)
    {
        // Numerically overflow-safe evaluation of g^10 / (1 + (g/c)^10) = c^10 / (1 + (c/g)^10)
        if (g <= c)
        {
            double g10 = Math.Pow(g, 10.0);
            return g10 / (1.0 + Math.Pow(g / c, 10.0));
        }
        return Math.Pow(c, 10.0) / (1.0 + Math.Pow(c / g, 10.0));
    }

    private static (double Z0e, double Z0o, double Z0oStatic, double ErEffEven, double ErEffOdd, double ErEffOddStatic, double WEffMm)
        EvalCoupledMicrostrip(double wMm, double sMm, double hMm, double tMm, double er, double freqGhz)
    {
        var (z0L, ee0, wEffMm, _) = EvalMicrostripStatic(wMm, hMm, tMm, er);
        double u = Math.Max(wEffMm / hMm, 1e-4);
        double g = Math.Max(sMm / hMm, 1e-4);

        // Even-mode static ε_eff
        double v = u * (20.0 + g * g) / (10.0 + g * g) + g * Math.Exp(-g);
        double eeEven0 = HammerstadErEff0(v, er);

        // Odd-mode static ε_eff
        double aO = 0.7287 * (ee0 - 0.5 * (er + 1.0)) * (1.0 - Math.Exp(-0.179 * u));
        double bO = (0.747 * er) / (0.15 + er);
        double cO = bO - (bO - 0.207) * Math.Exp(-0.414 * u);
        double dO = 0.593 + 0.694 * Math.Exp(-0.562 * u);
        double eeOdd0 = Math.Clamp((0.5 * (er + 1.0) + aO - ee0) * Math.Exp(-cO * Math.Pow(g, dO)) + ee0, 1.0, er);

        // Even & odd impedances (Kirschning-Jansen 1984)
        double q1 = 0.8695 * Math.Pow(u, 0.194);
        double q2 = 1.0 + 0.7519 * g + 0.189 * Math.Pow(g, 2.31);
        double q3 = 0.1975 + Math.Pow(16.6 + Math.Pow(8.4 / g, 6.0), -0.387) + (1.0 / 241.0) * Math.Log(Math.Max(SafePow10Frac(g, 3.4), 1e-30));
        double expNegG = Math.Exp(-g);
        double q4 = (2.0 * q1) / (q2 * (expNegG * Math.Pow(u, q3) + (2.0 - expNegG) * Math.Pow(u, -q3)));

        double q5 = 1.794 + 1.14 * Math.Log(1.0 + 0.638 / (g + 0.517 * Math.Pow(g, 2.43)));
        double q6 = 0.2305
            + (1.0 / 281.3) * Math.Log(Math.Max(SafePow10Frac(g, 5.8), 1e-30))
            + (1.0 / 5.1) * Math.Log(1.0 + 0.598 * Math.Pow(g, 1.154));
        double q7 = (10.0 + 190.0 * g * g) / (1.0 + 82.3 * g * g * g);
        double gRatio5 = g > 20.0 ? 1e6 : Math.Pow(g / 0.15, 5.0);
        double q8 = Math.Exp(-6.5 - 0.95 * Math.Log(g) - gRatio5);
        double q9 = Math.Log(Math.Max(q7, 1e-12)) * (q8 + 1.0 / 16.5);
        double q10 = Math.Min((q2 * q4 - q5 * Math.Exp(Math.Log(u) * q6 * Math.Pow(u, -q9))) / q2, q4);

        double sqrtEe0 = Math.Sqrt(ee0);
        double zFactor = (z0L * sqrtEe0) / Eta0;
        double z0e0 = z0L * Math.Sqrt(ee0 / eeEven0) / Math.Max(1.0 - zFactor * q4, 0.05);
        double z0o0 = Math.Min(z0L * Math.Sqrt(ee0 / eeOdd0) / Math.Max(1.0 - zFactor * q10, 0.05), z0e0);

        // Apply Kirschning-Jansen dispersion smoothly to both modes
        var (z0eF, eeEvenF) = ApplyKirschningJansenDispersion(z0e0, eeEven0, v, hMm, er, freqGhz);
        var (z0oF, eeOddF) = ApplyKirschningJansenDispersion(z0o0, eeOdd0, u, hMm, er, freqGhz);
        if (z0oF > z0eF) z0oF = z0eF;
        return (z0eF, z0oF, z0o0, eeEvenF, eeOddF, eeOdd0, wEffMm);
    }

    private static double EvalCoupledOddAirZ01(double wMm, double sMm, double hMm, double tMm)
    {
        var r = EvalCoupledMicrostrip(wMm, sMm, hMm, tMm, er: 1.0, freqGhz: 0.001);
        return r.Z0oStatic;
    }

    // =========================================================================
    // 3. Grounded Coplanar Waveguide / CBCPW (Exact AGM Elliptic Conformal Mapping)
    // =========================================================================
    /// <summary>Computes exact ratio K(k) / K'(k) to 15 significant digits via Arithmetic-Geometric Mean.</summary>
    public static double EllipticRatioKOverKp(double k)
    {
        k = Math.Clamp(k, 1e-12, 1.0 - 1e-12);
        double kp = Math.Sqrt(Math.Max(1.0 - k * k, 1e-24));
        return Agm(1.0, k) / Agm(1.0, kp);
    }

    private static double Agm(double a, double b)
    {
        for (int i = 0; i < 12; i++)
        {
            double nextA = 0.5 * (a + b);
            double nextB = Math.Sqrt(a * b);
            if (Math.Abs(nextA - nextB) <= 1e-15 * nextA) return nextA;
            a = nextA;
            b = nextB;
        }
        return 0.5 * (a + b);
    }

    private static (double WEff, double GEff) CpwgThicknessAdjust(double wMm, double gMm, double tMm)
    {
        if (tMm <= 1e-9) return (wMm, gMm);
        double delta = (1.25 * tMm / Math.PI) * (1.0 + Math.Log(Math.Max(4.0 * Math.PI * wMm / tMm, 1.0)));
        delta = Math.Min(delta, gMm * 0.45);
        return (wMm + delta, Math.Max(gMm - delta, 1e-4));
    }

    private static (double Z0, double ErEff, double WEffMm, double Z01) EvalCpwgStatic(
        double wMm, double gMm, double hMm, double tMm, double er)
    {
        var (we, ge) = CpwgThicknessAdjust(wMm, gMm, tMm);
        double k0 = we / (we + 2.0 * ge);
        double argA = (Math.PI * we) / (4.0 * hMm);
        double argB = (Math.PI * (we + 2.0 * ge)) / (4.0 * hMm);
        double r0 = EllipticRatioKOverKp(k0);
        double r1;
        if (argA > 8.0)
        {
            // Asymptotic complementary-modulus identity prevents tanh(argA) saturation to 1.0 for W/H > 18
            double expTerm = Math.Exp(-2.0 * Math.Max(argB - argA, 0.0));
            r1 = (2.0 / Math.PI) * (Math.Log(2.0) + argA - 0.5 * Math.Log(Math.Max(1.0 - expTerm, 1e-30)));
        }
        else
        {
            double k1 = argB > 18.0 ? Math.Tanh(argA) : Math.Tanh(argA) / Math.Tanh(argB);
            r1 = EllipticRatioKOverKp(Math.Clamp(k1, 1e-12, 1.0 - 1e-12));
        }
        double qFill = r1 / Math.Max(r0, 1e-12);
        double erEff = (1.0 + er * qFill) / (1.0 + qFill);
        double z01 = (0.5 * Eta0) / Math.Max(r0 + r1, 1e-12);
        double z0 = z01 / Math.Sqrt(erEff);
        return (z0, erEff, we, z01);
    }

    private static double EvalCpwgAirZ01(double wMm, double gMm, double hMm, double tMm) =>
        EvalCpwgStatic(wMm, gMm, hMm, tMm, 1.0).Z01;

    // =========================================================================
    // 4. Symmetric Stripline (Exact Elliptic Zero-t Limit + Wheeler Finite-t Factor)
    // =========================================================================
    private static double EvalStriplineExactZeroThicknessAirZ01(double wMm, double bMm)
    {
        double arg = (Math.PI * wMm) / (2.0 * bMm);
        double kOverKp = arg > 8.0
            ? (2.0 / Math.PI) * (Math.Log(2.0) + arg)
            : EllipticRatioKOverKp(Math.Tanh(arg));
        return (0.25 * Eta0) / Math.Max(kOverKp, 1e-12);
    }

    private static (double Z0, double WEffMm, double Z01) EvalStriplineStatic(
        double wMm, double bMm, double tMm, double er)
    {
        double z01Exact0 = EvalStriplineExactZeroThicknessAirZ01(wMm, bMm);
        if (tMm <= 1e-9)
            return (z01Exact0 / Math.Sqrt(er), wMm, z01Exact0);

        double bEff = Math.Max(bMm - tMm, 1e-5);
        double m = 2.0 / (1.0 + (2.0 * tMm) / (3.0 * bEff));
        double term1 = Math.Pow(tMm / Math.Max(2.0 * bMm - tMm, 1e-5), 2.0);
        double term2 = Math.Pow((0.0796 * tMm) / Math.Max(wMm + 1.1 * tMm, 1e-5), m);
        double dw = (tMm / Math.PI) * (1.0 - 0.5 * Math.Log(Math.Max(term1 + term2, 1e-24)));
        double wEff = Math.Max(wMm + dw, 1e-5);

        // Anchor Wheeler finite-t ratio smoothly onto the 15-digit exact t=0 elliptic integral limit
        double xT = (8.0 * bEff) / (Math.PI * wEff);
        double z01WheelerT = (Eta0 / (4.0 * Math.PI)) * Math.Log(1.0 + 0.5 * xT * (xT + Math.Sqrt(xT * xT + 6.27)));
        double x0 = (8.0 * bMm) / (Math.PI * wMm);
        double z01Wheeler0 = (Eta0 / (4.0 * Math.PI)) * Math.Log(1.0 + 0.5 * x0 * (x0 + Math.Sqrt(x0 * x0 + 6.27)));
        double z01 = z01Exact0 * (z01WheelerT / Math.Max(z01Wheeler0, 1e-12));
        double z0 = z01 / Math.Sqrt(er);
        return (z0, wEff, z01);
    }

    private static double EvalStriplineAirZ01(double wMm, double bMm, double tMm) =>
        EvalStriplineStatic(wMm, bMm, tMm, 1.0).Z01;

    // =========================================================================
    // 5. Loss Helpers (Dielectric + Wheeler Incremental Inductance Rule)
    // =========================================================================
    private static double ComputeDielectricLossNpPerM(double freqHz, double er, double erEff, double tanD)
    {
        if (er <= 1.0001 || tanD <= 0.0) return 0.0;
        return (Math.PI * freqHz / C0) * (er * (erEff - 1.0)) / (Math.Sqrt(erEff) * (er - 1.0)) * tanD;
    }

    private static double ComputeWheelerConductorLossNpPerM(
        double rsOhm,
        double z0Ohm,
        double wMm,
        double hMm,
        double tMm,
        Func<double, double, double, double> evalAirZ01,
        double heightMultiplier = 1.0)
    {
        // Wheeler's exact incremental inductance rule:
        // α_c [Np/m] = (Rs / (η0 * Z0)) * dZ01/dx|_{x=0} where every metal surface recesses by x/2
        // (W -> W - x, H -> H + heightMultiplier*x, T -> T - x).
        double dxMm = Math.Min(wMm, hMm) * 1e-4;
        if (tMm > 1e-6) dxMm = Math.Min(dxMm, tMm * 0.05);
        dxMm = Math.Max(dxMm, 1e-7);

        double tPlus = tMm > 1e-6 ? Math.Max(tMm - dxMm, 1e-8) : 0.0;
        double tMinus = tMm > 1e-6 ? tMm + dxMm : 0.0;
        double zPlus = evalAirZ01(Math.Max(wMm - dxMm, 1e-6), hMm + heightMultiplier * dxMm, tPlus);
        double zMinus = evalAirZ01(wMm + dxMm, Math.Max(hMm - heightMultiplier * dxMm, 1e-6), tMinus);
        double dZ01dXPerMeter = (zPlus - zMinus) / (2.0 * dxMm * 1e-3);
        if (!double.IsFinite(dZ01dXPerMeter) || dZ01dXPerMeter < 0.0)
            return rsOhm / Math.Max(z0Ohm * (wMm * 1e-3), 1e-12);
        return (rsOhm / Math.Max(Eta0 * z0Ohm, 1e-9)) * dZ01dXPerMeter;
    }

    private static TransmissionLineResult Error(TransmissionLineKind kind, string msg) => new()
    {
        Kind = kind,
        IsValid = false,
        ErrorMessage = msg
    };
}
