using System.Numerics;
using System.Text.Json.Serialization;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public enum ModulationPreset
{
    QpskSc,
    Qam16Sc,
    Qam64Ofdm,
    Qam256Ofdm,
    Qam1024Ofdm,
    Qam4096Ofdm,
    Custom
}

public sealed class ModulationEvmConfig
{
    [JsonPropertyName("preset")]
    public ModulationPreset Preset { get; set; } = ModulationPreset.Qam256Ofdm;

    [JsonPropertyName("papr_db")]
    public double PaprDb { get; set; } = 10.5;

    [JsonPropertyName("target_evm_pct")]
    public double TargetEvmPct { get; set; } = 3.5;

    [JsonPropertyName("source_evm_pct")]
    public double SourceEvmPct { get; set; } = 0.5;

    [JsonPropertyName("am_pm_deg_per_db")]
    public double AmPmDegPerDb { get; set; } = 1.5;

    [JsonPropertyName("pn_low_offset_khz")]
    public double PnLowOffsetKhz { get; set; } = 30.0;

    [JsonPropertyName("equalizer_enabled")]
    public bool EqualizerEnabled { get; set; } = true;

    [JsonPropertyName("include_blocker_desense")]
    public bool IncludeBlockerDesense { get; set; }

    public static ModulationEvmConfig FromPreset(ModulationPreset preset, bool isTransmit = false)
    {
        var cfg = new ModulationEvmConfig { SourceEvmPct = isTransmit ? 0.5 : 0.0 };
        cfg.ApplyPreset(preset);
        return cfg;
    }

    public void ApplyPreset(ModulationPreset preset)
    {
        Preset = preset;
        switch (preset)
        {
            case ModulationPreset.QpskSc:
                PaprDb = 4.0; TargetEvmPct = 17.5; PnLowOffsetKhz = 10.0; break;
            case ModulationPreset.Qam16Sc:
                PaprDb = 6.5; TargetEvmPct = 12.5; PnLowOffsetKhz = 10.0; break;
            case ModulationPreset.Qam64Ofdm:
                PaprDb = 9.5; TargetEvmPct = 8.0; PnLowOffsetKhz = 30.0; break;
            case ModulationPreset.Qam256Ofdm:
                PaprDb = 10.5; TargetEvmPct = 3.5; PnLowOffsetKhz = 30.0; break;
            case ModulationPreset.Qam1024Ofdm:
                PaprDb = 11.0; TargetEvmPct = 1.58; PnLowOffsetKhz = 78.125; break;
            case ModulationPreset.Qam4096Ofdm:
                PaprDb = 11.5; TargetEvmPct = 1.26; PnLowOffsetKhz = 78.125; break;
        }
    }

    public void Sanitize()
    {
        if (!Enum.IsDefined(Preset)) Preset = ModulationPreset.Qam256Ofdm;
        PaprDb = double.IsFinite(PaprDb) ? Math.Clamp(PaprDb, 0.0, 18.0) : 10.5;
        TargetEvmPct = double.IsFinite(TargetEvmPct) ? Math.Clamp(TargetEvmPct, 0.05, 50.0) : 3.5;
        SourceEvmPct = double.IsFinite(SourceEvmPct) ? Math.Clamp(SourceEvmPct, 0.0, 30.0) : 0.5;
        AmPmDegPerDb = double.IsFinite(AmPmDegPerDb) ? Math.Clamp(AmPmDegPerDb, 0.0, 15.0) : 1.5;
        PnLowOffsetKhz = double.IsFinite(PnLowOffsetKhz) ? Math.Clamp(PnLowOffsetKhz, 0.01, 10000.0) : 30.0;
    }

    public ModulationEvmConfig Clone() => new()
    {
        Preset = Preset,
        PaprDb = PaprDb,
        TargetEvmPct = TargetEvmPct,
        SourceEvmPct = SourceEvmPct,
        AmPmDegPerDb = AmPmDegPerDb,
        PnLowOffsetKhz = PnLowOffsetKhz,
        EqualizerEnabled = EqualizerEnabled,
        IncludeBlockerDesense = IncludeBlockerDesense
    };
}

public sealed class EvmBreakdownItem
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public double EvmPct { get; init; }
    public double EvmDb { get; init; }
    public double PowerSharePct { get; init; }
    public string Detail { get; init; } = "";
}

public sealed class StageEvmPoint
{
    public int StageIndex { get; init; }
    public int StageNumber { get; init; }
    public string StageName { get; init; } = "";
    public double CumTotalEvmPct { get; init; }
    public double CumThermalEvmPct { get; init; }
    public double CumNonlinearEvmPct { get; init; }
    public double CumFloorEvmPct { get; init; }
    public double DeltaPowerSharePct { get; init; }
}

public sealed class EvmBathtubPoint
{
    public double PinDbm { get; init; }
    public double PoutDbm { get; init; }
    public double TotalEvmPct { get; init; }
    public double ThermalEvmPct { get; init; }
    public double NonlinearEvmPct { get; init; }
    public double FloorEvmPct { get; init; }
}

public sealed class LinkEvmResult
{
    public ModulationEvmConfig Config { get; init; } = new();
    public double TotalEvmPct { get; init; }
    public double TotalEvmDb { get; init; }
    public double LinkAddedEvmPct { get; init; }
    public double LinkAddedEvmDb { get; init; }
    public double TargetEvmPct { get; init; }
    public double TargetEvmDb { get; init; }
    public bool Passed { get; init; }
    public double MarginDb { get; init; }
    public string HighestModulation { get; init; } = "";

    public double SourceEvmPct { get; init; }
    public double ThermalEvmPct { get; init; }
    public double Im3EvmPct { get; init; }
    public double ClipAmAmEvmPct { get; init; }
    public double AmPmEvmPct { get; init; }
    public double NonlinearEvmPct { get; init; }
    public double PhaseNoiseEvmPct { get; init; }
    public double SpurEvmPct { get; init; }
    public double RippleGdEvmPct { get; init; }

    public double InBandAmpRippleRmsDb { get; init; }
    public double InBandPhaseErrRmsDeg { get; init; }
    public int DominantStageNumber { get; init; }
    public string DominantStageName { get; init; } = "";
    public string DominantSourceKey { get; init; } = "";
    public string DominantSourceLabel { get; init; } = "";

    public List<EvmBreakdownItem> Breakdown { get; init; } = new();
    public List<StageEvmPoint> StageProgression { get; init; } = new();
}

public sealed class EvmBathtubResult
{
    public List<EvmBathtubPoint> Points { get; init; } = new();
    public double BestPinDbm { get; init; }
    public double BestPoutDbm { get; init; }
    public double MinEvmPct { get; init; }
    public double? PassMinPinDbm { get; init; }
    public double? PassMaxPinDbm { get; init; }
    public double PassWindowDb => PassMinPinDbm.HasValue && PassMaxPinDbm.HasValue
        ? Math.Max(PassMaxPinDbm.Value - PassMinPinDbm.Value, 0.0)
        : 0.0;
}

/// <summary>
/// Quasi-static RF system link EVM degradation budget engine.
/// Combines thermal noise, wideband 3rd-order IM3/NPR, Bussgang PAPR compression/clipping + AM-PM,
/// integrated LO phase noise, single/cascaded in-band spurs, and passband S21 amplitude/phase ripple via RSS.
/// </summary>
public static partial class EvmEngine
{
    private const double MaxRms = 1.4142135623730951; // sqrt(2) theoretical Gaussian phase bound (141.42%)
    private const int QuadratureCount = 64;

    public static string PresetDisplayName(ModulationPreset preset) => preset switch
    {
        ModulationPreset.QpskSc => Pick("QPSK (单载波)", "QPSK (SC)"),
        ModulationPreset.Qam16Sc => Pick("16-QAM (单载波)", "16-QAM (SC)"),
        ModulationPreset.Qam64Ofdm => "64-QAM (OFDM)",
        ModulationPreset.Qam256Ofdm => "256-QAM (OFDM)",
        ModulationPreset.Qam1024Ofdm => "1024-QAM (OFDM)",
        ModulationPreset.Qam4096Ofdm => "4096-QAM (OFDM)",
        _ => Pick("自定义波形", "Custom")
    };

    public static double PctToDb(double evmPct) => 20.0 * Math.Log10(Math.Max(evmPct * 0.01, 1e-6));

    public static string HighestSupportedModulation(double evmPct) =>
        evmPct <= 1.26 ? "4096-QAM"
        : evmPct <= 1.58 ? "1024-QAM"
        : evmPct <= 3.50 ? "256-QAM"
        : evmPct <= 8.00 ? "64-QAM"
        : evmPct <= 12.50 ? "16-QAM"
        : evmPct <= 17.50 ? "QPSK"
        : "< QPSK";

    /// <summary>Evaluates complete link EVM budget, 6-way decomposition, and per-stage cumulative progression.</summary>
    public static LinkEvmResult EvaluateLink(
        ChainProject project,
        EvaluationResult eval,
        ModulationEvmConfig rawCfg,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        IReadOnlyList<PhaseNoiseConfig>? phaseNoiseProfiles = null,
        BlockerAnalysisResult? blockerResult = null,
        int spurMaxOrder = 7)
    {
        var cfg = (rawCfg ?? new ModulationEvmConfig()).Clone();
        cfg.Sanitize();

        var sum = eval.Summary;
        double bwHz = Math.Max(sum.EffectiveBandwidthMhz * 1e6, 1.0);
        double evmIn = Math.Min(cfg.SourceEvmPct * 0.01, MaxRms);

        // 1. Thermal noise (+ optional blocker desense)
        double extraDesenseDb = cfg.IncludeBlockerDesense && blockerResult != null && double.IsFinite(blockerResult.TotalDesenseDb)
            ? Math.Max(blockerResult.TotalDesenseDb, 0.0)
            : 0.0;
        double effSnrDb = sum.SnrOutDb - extraDesenseDb;
        double evmThermal = ClampRms(Math.Pow(10.0, -effSnrDb / 20.0));

        // 2. Nonlinear distortion: wideband IM3/NPR + Bussgang PAPR Rapp/Limiter + AM-PM
        var (xGrid, wGrid) = BuildEnvelopePowerGrid(cfg.PaprDb);
        double evmIm3 = ComputeIm3Rms(sum.TotalOip3Dbm, sum.OutputPowerDbm, cfg.PaprDb);
        var (evmClipAmAm, evmAmPm) = ComputeBussgangDistortion(
            eval.Stages, eval.Stages.Count, sum.EffectivePinDbm,
            project.Config.EnableLimiterClamping, cfg.AmPmDegPerDb, xGrid, wGrid);
        double evmNl = ClampRms(Math.Sqrt(Math.Max(evmIm3, evmClipAmAm) * Math.Max(evmIm3, evmClipAmAm) + evmAmPm * evmAmPm));

        // 3. Integrated LO phase noise over [PnLowOffsetKhz, BW/2]
        var (evmPn, pnPerMixerStage) = ComputePhaseNoiseEvm(project, eval, phaseNoiseProfiles, cfg.PnLowOffsetKhz * 1e3, Math.Max(bwHz * 0.5, cfg.PnLowOffsetKhz * 1e3 * 1.1));

        // 4. In-band mixer spurs (single-stage + cascaded multi-mixer)
        var (evmSpur, spurPowerByStage) = ComputeInBandSpurEvm(project, eval, spurMaxOrder);

        // 5. Passband amplitude ripple & phase nonlinearity (group delay distortion)
        var (evmRipple, ampRmsDb, phaseRmsDeg) = ComputePassbandRippleEvm(project, eval, s2pMap, cfg.EqualizerEnabled);

        double totalSq = evmIn * evmIn + evmThermal * evmThermal + evmNl * evmNl
            + evmPn * evmPn + evmSpur * evmSpur + evmRipple * evmRipple;
        double totalRms = ClampRms(Math.Sqrt(totalSq));
        double totalPct = totalRms * 100.0;
        double linkAddedRms = ClampRms(Math.Sqrt(Math.Max(totalSq - evmIn * evmIn, 0.0)));
        double targetDb = PctToDb(cfg.TargetEvmPct);
        double totalDb = PctToDb(totalPct);

        // 6. Per-stage cumulative EVM progression (S1 -> SN)
        var progression = BuildStageProgression(
            project, eval, cfg, extraDesenseDb, xGrid, wGrid, pnPerMixerStage, spurPowerByStage, evmRipple);

        // Identify dominant stage by largest positive incremental EVM²
        int domStageNum = 0;
        string domStageName = "";
        double bestDelta = -1.0;
        foreach (var sp in progression)
        {
            if (sp.DeltaPowerSharePct > bestDelta)
            {
                bestDelta = sp.DeltaPowerSharePct;
                domStageNum = sp.StageNumber;
                domStageName = sp.StageName;
            }
        }

        // 7. Build 6-way breakdown (sorted by contribution share)
        double denomSq = Math.Max(totalSq, 1e-18);
        var breakdown = new List<EvmBreakdownItem>
        {
            MakeBreakdown("thermal", Pick("热噪声 (NF/SNR)", "Thermal Noise (NF/SNR)"), evmThermal, denomSq,
                Pick($"输出 SNR {effSnrDb:F1} dB{(extraDesenseDb > 0.05 ? $"（含阻塞压敏 -{extraDesenseDb:F1} dB）" : "")}",
                     $"Out SNR {effSnrDb:F1} dB{(extraDesenseDb > 0.05 ? $" (incl. -{extraDesenseDb:F1} dB desense)" : "")}")),
            MakeBreakdown("nonlinear", Pick("非线性 (IM3/削波/AM-PM)", "Nonlinear (IM3/Clip/AM-PM)"), evmNl, denomSq,
                Pick($"IM3 {evmIm3 * 100:F2}% · 削波 {evmClipAmAm * 100:F2}% · AM-PM {evmAmPm * 100:F2}%",
                     $"IM3 {evmIm3 * 100:F2}% · Clip {evmClipAmAm * 100:F2}% · AM-PM {evmAmPm * 100:F2}%")),
            MakeBreakdown("phasenoise", Pick("本振相噪 (LO PN)", "LO Phase Noise"), evmPn, denomSq,
                Pick($"积分区间 {cfg.PnLowOffsetKhz:0.##} kHz ~ {CascadeEngine.FormatFreq(sum.EffectiveBandwidthMhz * 0.5)}",
                     $"Integrated {cfg.PnLowOffsetKhz:0.##} kHz – {CascadeEngine.FormatFreq(sum.EffectiveBandwidthMhz * 0.5)}")),
            MakeBreakdown("spur", Pick("带内混频杂散", "In-Band Spurs"), evmSpur, denomSq,
                evmSpur > 1e-5 ? Pick($"等效杂散总电平 {PctToDb(evmSpur * 100):F1} dBc", $"Total in-band spurs {PctToDb(evmSpur * 100):F1} dBc")
                               : Pick("通带内无有效杂散", "No in-band spurs")),
            MakeBreakdown("ripple", Pick("带内幅相纹波", "Passband Ripple & GD"), evmRipple, denomSq,
                Pick($"幅度 RMS {ampRmsDb:F2} dB · 相位 RMS {phaseRmsDeg:F2}°{(cfg.EqualizerEnabled ? "（EQ 补偿后）" : "")}",
                     $"Amp RMS {ampRmsDb:F2} dB · Phase RMS {phaseRmsDeg:F2}°{(cfg.EqualizerEnabled ? " (post-EQ)" : "")}")),
            MakeBreakdown("source", Pick("输入源本底", "Source Floor"), evmIn, denomSq,
                Pick($"源固有 EVM {cfg.SourceEvmPct:F2}%", $"Source baseline {cfg.SourceEvmPct:F2}%"))
        };
        var domSrc = breakdown.OrderByDescending(b => b.PowerSharePct).First();

        return new LinkEvmResult
        {
            Config = cfg,
            TotalEvmPct = totalPct,
            TotalEvmDb = totalDb,
            LinkAddedEvmPct = linkAddedRms * 100.0,
            LinkAddedEvmDb = PctToDb(linkAddedRms * 100.0),
            TargetEvmPct = cfg.TargetEvmPct,
            TargetEvmDb = targetDb,
            Passed = totalPct <= cfg.TargetEvmPct + 1e-9,
            MarginDb = targetDb - totalDb, // Positive means better than limit (lower EVM dB)
            HighestModulation = HighestSupportedModulation(totalPct),
            SourceEvmPct = evmIn * 100.0,
            ThermalEvmPct = evmThermal * 100.0,
            Im3EvmPct = evmIm3 * 100.0,
            ClipAmAmEvmPct = evmClipAmAm * 100.0,
            AmPmEvmPct = evmAmPm * 100.0,
            NonlinearEvmPct = evmNl * 100.0,
            PhaseNoiseEvmPct = evmPn * 100.0,
            SpurEvmPct = evmSpur * 100.0,
            RippleGdEvmPct = evmRipple * 100.0,
            InBandAmpRippleRmsDb = ampRmsDb,
            InBandPhaseErrRmsDeg = phaseRmsDeg,
            DominantStageNumber = domStageNum,
            DominantStageName = domStageName,
            DominantSourceKey = domSrc.Key,
            DominantSourceLabel = domSrc.Label,
            Breakdown = breakdown,
            StageProgression = progression
        };
    }

    /// <summary>Sweeps Pin across [startPinDbm, stopPinDbm] to generate the classic EVM bathtub curve and pass window.</summary>
    public static EvmBathtubResult SweepEvmVsPin(
        ChainProject project,
        EvaluationResult nominalEval,
        ModulationEvmConfig rawCfg,
        double startPinDbm,
        double stopPinDbm,
        int steps = 41,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        IReadOnlyList<PhaseNoiseConfig>? phaseNoiseProfiles = null,
        BlockerAnalysisResult? blockerResult = null,
        int spurMaxOrder = 7)
    {
        var cfg = (rawCfg ?? new ModulationEvmConfig()).Clone();
        cfg.Sanitize();

        double lo = Math.Min(startPinDbm, stopPinDbm);
        double hi = Math.Max(startPinDbm, stopPinDbm);
        if (Math.Abs(hi - lo) < 0.5) hi = lo + 20.0;
        int n = Math.Clamp(steps, 11, 101);
        double dPin = (hi - lo) / (n - 1);

        var sum = nominalEval.Summary;
        double bwHz = Math.Max(sum.EffectiveBandwidthMhz * 1e6, 1.0);
        double evmIn = Math.Min(cfg.SourceEvmPct * 0.01, MaxRms);
        double extraDesenseDb = cfg.IncludeBlockerDesense && blockerResult != null && double.IsFinite(blockerResult.TotalDesenseDb)
            ? Math.Max(blockerResult.TotalDesenseDb, 0.0)
            : 0.0;

        // Pin-invariant EVM floor components (source + LO PN + passband ripple; spurs evaluated once at nominal)
        var (evmPn, _) = ComputePhaseNoiseEvm(project, nominalEval, phaseNoiseProfiles, cfg.PnLowOffsetKhz * 1e3, Math.Max(bwHz * 0.5, cfg.PnLowOffsetKhz * 1e3 * 1.1));
        var (evmSpur, _) = ComputeInBandSpurEvm(project, nominalEval, spurMaxOrder);
        var (evmRipple, _, _) = ComputePassbandRippleEvm(project, nominalEval, s2pMap, cfg.EqualizerEnabled);
        double floorSq = evmIn * evmIn + evmPn * evmPn + evmSpur * evmSpur + evmRipple * evmRipple;
        double floorPct = ClampRms(Math.Sqrt(floorSq)) * 100.0;

        var (xGrid, wGrid) = BuildEnvelopePowerGrid(cfg.PaprDb);
        double mdsDbm = sum.MdsDbm + extraDesenseDb;

        var pts = new List<EvmBathtubPoint>(n);
        double bestEvm = double.PositiveInfinity;
        double bestPin = lo, bestPout = lo + sum.TotalGainDb;
        double? passMin = null, passMax = null;

        for (int i = 0; i < n; i++)
        {
            double pin = lo + i * dPin;
            double pout = pin;
            for (int si = 0; si < nominalEval.Stages.Count; si++)
            {
                var st = nominalEval.Stages[si];
                if (st.Bypassed) continue;
                pout = CascadeEngine.ComputeStageCompressedOutputDbm(
                    st.Kind, pout + st.StageGainDb, st.StageOp1dbDbm,
                    project.Config.EnableLimiterClamping, project.Config.EnableCompressionPropagation, out _);
            }

            double snrDb = pin - mdsDbm;
            double evmTh = ClampRms(Math.Pow(10.0, -snrDb / 20.0));
            double evmIm3 = ComputeIm3Rms(sum.TotalOip3Dbm, pout, cfg.PaprDb);
            var (evmAmAm, evmAmPm) = ComputeBussgangDistortion(
                nominalEval.Stages, nominalEval.Stages.Count, pin,
                project.Config.EnableLimiterClamping, cfg.AmPmDegPerDb, xGrid, wGrid);
            double evmNl = ClampRms(Math.Sqrt(Math.Max(evmIm3, evmAmAm) * Math.Max(evmIm3, evmAmAm) + evmAmPm * evmAmPm));
            double totRms = ClampRms(Math.Sqrt(floorSq + evmTh * evmTh + evmNl * evmNl));
            double totPct = totRms * 100.0;

            pts.Add(new EvmBathtubPoint
            {
                PinDbm = pin,
                PoutDbm = pout,
                TotalEvmPct = totPct,
                ThermalEvmPct = evmTh * 100.0,
                NonlinearEvmPct = evmNl * 100.0,
                FloorEvmPct = floorPct
            });

            if (totPct < bestEvm)
            {
                bestEvm = totPct;
                bestPin = pin;
                bestPout = pout;
            }
            if (totPct <= cfg.TargetEvmPct + 1e-9)
            {
                passMin ??= pin;
                passMax = pin;
            }
        }

        return new EvmBathtubResult
        {
            Points = pts,
            BestPinDbm = bestPin,
            BestPoutDbm = bestPout,
            MinEvmPct = bestEvm,
            PassMinPinDbm = passMin,
            PassMaxPinDbm = passMax
        };
    }

    private static double ClampRms(double v) => double.IsFinite(v) ? Math.Clamp(v, 0.0, MaxRms) : MaxRms;

    private static EvmBreakdownItem MakeBreakdown(string key, string label, double rms, double denomSq, string detail) => new()
    {
        Key = key,
        Label = label,
        EvmPct = rms * 100.0,
        EvmDb = PctToDb(rms * 100.0),
        PowerSharePct = Math.Clamp((rms * rms / denomSq) * 100.0, 0.0, 100.0),
        Detail = detail
    };

    private static double ComputeIm3Rms(double? totalOip3Dbm, double avgPoutDbm, double paprDb)
    {
        if (!totalOip3Dbm.HasValue || !double.IsFinite(totalOip3Dbm.Value)) return 0.0;
        // Wideband 3rd-order NPR / EVM kurtosis correction (C_mod ~ 3.9 dB for QPSK 4 dB PAPR, ~8.5 dB for OFDM 10.5 dB PAPR)
        double cMod = Math.Clamp(1.0 + 0.72 * paprDb, 1.0, 9.5);
        double ci3Db = 2.0 * (totalOip3Dbm.Value - avgPoutDbm) - cMod;
        return ClampRms(Math.Pow(10.0, -ci3Db / 20.0));
    }

    /// <summary>
    /// Builds a normalized 64-point deterministic envelope-power quadrature grid (E[x] = 1) whose 99.99% CCDF peak
    /// matches 10^(paprDb/10). At PAPR = 9.64 dB, beta = 1.0 yields the exact Rayleigh/OFDM exponential power distribution.
    /// </summary>
    private static (double[] X, double[] W) BuildEnvelopePowerGrid(double paprDb)
    {
        if (paprDb <= 0.3)
            return ([1.0], [1.0]);

        double targetPeak = Math.Pow(10.0, paprDb / 10.0);
        // Solve shape exponent beta so (9.21034^beta) / Gamma(1 + beta) == targetPeak (monotonic for beta in [0.05, 2.2])
        double loB = 0.05, hiB = 2.2;
        const double u9999 = 9.210340371976184; // -ln(1e-4)
        for (int iter = 0; iter < 28; iter++)
        {
            double mid = 0.5 * (loB + hiB);
            double mean = ApproxGamma(1.0 + mid);
            double peak = Math.Pow(u9999, mid) / mean;
            if (peak < targetPeak) loB = mid;
            else hiB = mid;
        }
        double beta = 0.5 * (loB + hiB);

        var x = new double[QuadratureCount];
        var w = new double[QuadratureCount];
        double sumW = 0.0, sumWX = 0.0;
        for (int k = 0; k < QuadratureCount; k++)
        {
            // Stratified probability quantiles up to 99.995% CCDF so rare OFDM peaks are always resolved cleanly
            double p = (k + 0.5) / QuadratureCount;
            double u = -Math.Log(Math.Max(1.0 - p * 0.99995, 1e-6));
            double xk = Math.Pow(u, beta);
            double wk = 1.0 / QuadratureCount;
            x[k] = xk;
            w[k] = wk;
            sumW += wk;
            sumWX += wk * xk;
        }
        double meanX = Math.Max(sumWX / sumW, 1e-12);
        for (int k = 0; k < QuadratureCount; k++)
        {
            x[k] /= meanX;
            w[k] /= sumW;
        }
        return (x, w);
    }

    private static double ApproxGamma(double z)
    {
        // Lanczos approximation (accurate < 1e-12 for z > 0.5)
        double[] p = [676.5203681218851, -1259.1392167224028, 771.32342877765313,
            -176.61502916214059, 12.507343278686905, -0.13857109526572012,
            9.9843695780195716e-6, 1.5056327351493116e-7];
        z -= 1.0;
        double a = 0.99999999999980993;
        for (int i = 0; i < p.Length; i++) a += p[i] / (z + i + 1);
        double t = z + p.Length - 0.5;
        return Math.Sqrt(2.0 * Math.PI) * Math.Pow(t, z + 0.5) * Math.Exp(-t) * a;
    }

    private static (double AmAmRms, double AmPmRms) ComputeBussgangDistortion(
        IReadOnlyList<StageResult> stages,
        int prefixCount,
        double avgPinDbm,
        bool enableLimiterClamping,
        double amPmDegPerDb,
        double[] xGrid,
        double[] wGrid)
    {
        bool hasAnyOp1 = false;
        double totalGainDb = 0.0;
        for (int i = 0; i < prefixCount && i < stages.Count; i++)
        {
            var st = stages[i];
            if (st.Bypassed) continue;
            totalGainDb += st.StageGainDb;
            if (st.StageOp1dbDbm.HasValue) hasAnyOp1 = true;
        }
        if (!hasAnyOp1) return (0.0, 0.0);

        double refOutDbm = avgPinDbm + totalGainDb;
        int n = xGrid.Length;
        var r = new double[n];
        var ampOut = new double[n];
        var phOut = new double[n];
        double sumR2 = 0.0;
        double sumRAmp = 0.0;
        Complex sumRY = Complex.Zero;

        for (int k = 0; k < n; k++)
        {
            double xk = xGrid[k];
            double wk = wGrid[k];
            double rk = Math.Sqrt(xk);
            r[k] = rk;

            double p = avgPinDbm + 10.0 * Math.Log10(Math.Max(xk, 1e-12));
            double phaseRad = 0.0;
            for (int i = 0; i < prefixCount && i < stages.Count; i++)
            {
                var st = stages[i];
                if (st.Bypassed) continue;
                double pLin = p + st.StageGainDb;
                double pComp = CascadeEngine.ComputeStageCompressedOutputDbm(
                    st.Kind, pLin, st.StageOp1dbDbm, enableLimiterClamping, enableCompression: true, out _);
                double compDb = Math.Max(pLin - pComp, 0.0);
                if (amPmDegPerDb > 0.0 && compDb > 1e-6 && st.Kind != StageKind.Limiter)
                    phaseRad += compDb * amPmDegPerDb * (Math.PI / 180.0);
                p = pComp;
            }

            double aOut = Math.Pow(10.0, (p - refOutDbm) / 20.0);
            ampOut[k] = aOut;
            phOut[k] = phaseRad;
            sumR2 += wk * rk * rk;
            sumRAmp += wk * rk * aOut;
            sumRY += wk * rk * Complex.FromPolarCoordinates(aOut, phaseRad);
        }

        if (sumR2 < 1e-24) return (0.0, 0.0);
        double alphaAmp = sumRAmp / sumR2;
        Complex alphaC = sumRY / sumR2;
        if (alphaAmp < 1e-12 || alphaC.Magnitude < 1e-12) return (MaxRms, 0.0);

        double errAmpSq = 0.0;
        double errTotSq = 0.0;
        for (int k = 0; k < n; k++)
        {
            double wk = wGrid[k];
            double rk = r[k];
            double da = ampOut[k] - alphaAmp * rk;
            errAmpSq += wk * da * da;
            Complex dy = Complex.FromPolarCoordinates(ampOut[k], phOut[k]) - alphaC * rk;
            errTotSq += wk * dy.Magnitude * dy.Magnitude;
        }

        double amAmRms = ClampRms(Math.Sqrt(errAmpSq / (alphaAmp * alphaAmp * sumR2)));
        double totRms = ClampRms(Math.Sqrt(errTotSq / (alphaC.Magnitude * alphaC.Magnitude * sumR2)));
        double amPmRms = ClampRms(Math.Sqrt(Math.Max(totRms * totRms - amAmRms * amAmRms, 0.0)));
        return (amAmRms, amPmRms);
    }

    private static (double TotalPnRms, Dictionary<int, double> PerMixerPnSq) ComputePhaseNoiseEvm(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyList<PhaseNoiseConfig>? profiles,
        double lowOffsetHz,
        double highOffsetHz)
    {
        var perMixerSq = new Dictionary<int, double>();
        var activeMixers = new List<int>();
        for (int i = 0; i < project.Stages.Count && i < eval.Stages.Count; i++)
        {
            if (project.Stages[i].Mixer != null && !eval.Stages[i].Bypassed)
                activeMixers.Add(i);
        }
        if (activeMixers.Count == 0) return (0.0, perMixerSq);

        var srcProfiles = profiles ?? project.PhaseNoiseProfiles;
        var cfgs = new List<PhaseNoiseConfig>(activeMixers.Count);
        for (int k = 0; k < activeMixers.Count; k++)
        {
            int mxIdx = activeMixers[k];
            double loFreq = eval.Stages[mxIdx].EffectiveLoFreqMhz ?? project.Stages[mxIdx].Mixer!.LoFreqMhz;
            double? primaryLo = cfgs.Count > 0 ? cfgs[0].CarrierFreqMhz : null;
            var pnCfg = PhaseNoiseEngine.ResolveClonedMixerProfile(project, eval, mxIdx, k, loFreq, srcProfiles, primaryLo);
            pnCfg.IntStartHz = Math.Max(lowOffsetHz, 10.0);
            pnCfg.IntStopHz = Math.Max(highOffsetHz, pnCfg.IntStartHz * 1.1);
            cfgs.Add(pnCfg);

            var singleRes = PhaseNoiseEngine.Evaluate(pnCfg);
            double singleRms = ClampRms(singleRes.EvmFloorPct * 0.01);
            perMixerSq[mxIdx] = singleRms * singleRms;
        }

        var combRes = PhaseNoiseEngine.EvaluateForChain(project, eval, cfgs);
        return (ClampRms(combRes.EvmFloorPct * 0.01), perMixerSq);
    }

    private static (double TotalSpurRms, Dictionary<int, double> SpurPowerByStage) ComputeInBandSpurEvm(
        ChainProject project,
        EvaluationResult eval,
        int maxOrder)
    {
        var byStage = new Dictionary<int, double>();
        double totalLin = 0.0;
        int ord = Math.Clamp(maxOrder, 3, 9);

        for (int i = 0; i < project.Stages.Count && i < eval.Stages.Count; i++)
        {
            if (project.Stages[i].Mixer == null || eval.Stages[i].Bypassed) continue;
            var scfg = SpurAnalysisConfig.FromChainMixer(project, eval, i);
            if (scfg == null) continue;
            scfg.MaxM = ord;
            scfg.MaxN = ord;
            var sres = SpurEngine.AnalyzeSpurs(scfg, includeCleanWindows: false);
            double stLin = 0.0;
            foreach (var sp in sres.InBandSpurs)
            {
                if (sp.M == 1 && Math.Abs(sp.N) == 1 && Math.Abs(sp.LevelDbc) < 1e-6) continue;
                stLin += Math.Pow(10.0, sp.LevelDbc / 10.0);
            }
            if (stLin > 0.0)
            {
                byStage[i] = byStage.TryGetValue(i, out double prev) ? prev + stLin : stLin;
                totalLin += stLin;
            }
        }

        var cascHits = SpurEngine.AnalyzeCascadedChainSpurs(project, eval, ord);
        foreach (var h in cascHits)
        {
            if (!h.InFinalPassband) continue;
            double lin = Math.Pow(10.0, h.LevelDbc / 10.0);
            byStage[h.TargetStageIndex] = byStage.TryGetValue(h.TargetStageIndex, out double prev) ? prev + lin : lin;
            totalLin += lin;
        }

        return (ClampRms(Math.Sqrt(totalLin)), byStage);
    }

    private static (double RippleRms, double AmpRmsDb, double PhaseRmsDeg) ComputePassbandRippleEvm(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap,
        bool equalizerEnabled)
    {
        if (eval.Stages.Count == 0) return (0.0, 0.0, 0.0);
        var segs = SParamEngine.DetectSegments(project, eval);
        if (segs.Count == 0) return (0.0, 0.0, 0.0);

        double bwMhz = Math.Max(eval.Summary.EffectiveBandwidthMhz, 0.01);
        double ampVarSum = 0.0;
        double phaseVarSum = 0.0;

        var safeS2p = s2pMap ?? new Dictionary<string, Touchstone2Port>();
        foreach (var seg in segs)
        {
            double fStart = Math.Max(seg.CenterFreqMhz - bwMhz * 0.5, 1e-4);
            double fStop = seg.CenterFreqMhz + bwMhz * 0.5;
            if (fStop <= fStart + 1e-6) continue;

            var sw = SParamEngine.SweepSParameters(project, eval, safeS2p, seg, fStart, fStop, 17);
            if (sw.Points.Count < 3) continue;

            int n = sw.Points.Count;
            double meanAmp = sw.Points.Average(p => p.S21Db);
            double sumAmpSq = 0.0;
            // Best-fit linear phase regression y = a + b * x (deviation from linear phase = group-delay distortion)
            double meanX = 0.0, meanY = 0.0;
            for (int i = 0; i < n; i++)
            {
                meanX += sw.Points[i].FreqMhz;
                meanY += sw.Points[i].PhaseDeg;
                double da = sw.Points[i].S21Db - meanAmp;
                sumAmpSq += da * da;
            }
            meanX /= n;
            meanY /= n;
            double sxx = 0.0, sxy = 0.0;
            for (int i = 0; i < n; i++)
            {
                double dx = sw.Points[i].FreqMhz - meanX;
                sxx += dx * dx;
                sxy += dx * (sw.Points[i].PhaseDeg - meanY);
            }
            double slope = sxx > 1e-18 ? sxy / sxx : 0.0;
            double sumPhSq = 0.0;
            for (int i = 0; i < n; i++)
            {
                double dx = sw.Points[i].FreqMhz - meanX;
                double fit = meanY + slope * dx;
                double dp = sw.Points[i].PhaseDeg - fit;
                sumPhSq += dp * dp;
            }
            ampVarSum += sumAmpSq / n;
            phaseVarSum += sumPhSq / n;
        }

        double ampRmsDb = Math.Sqrt(ampVarSum);
        double phaseRmsDeg = Math.Sqrt(phaseVarSum);
        double phaseRmsRad = phaseRmsDeg * (Math.PI / 180.0);
        // Small-perturbation identity: dA/A = (ln(10)/20) * dA_dB = 0.115129 * dA_dB
        double rawRms = Math.Sqrt((0.11512925465 * ampRmsDb) * (0.11512925465 * ampRmsDb) + phaseRmsRad * phaseRmsRad);
        double eqFactor = equalizerEnabled ? 0.12 : 1.0;
        return (ClampRms(rawRms * eqFactor), ampRmsDb, phaseRmsDeg);
    }

    private static List<StageEvmPoint> BuildStageProgression(
        ChainProject project,
        EvaluationResult eval,
        ModulationEvmConfig cfg,
        double extraDesenseDb,
        double[] xGrid,
        double[] wGrid,
        Dictionary<int, double> pnPerMixerSq,
        Dictionary<int, double> spurPowerByStage,
        double totalRippleRms)
    {
        var list = new List<StageEvmPoint>(eval.Stages.Count);
        double evmInSq = Math.Min(cfg.SourceEvmPct * 0.01, MaxRms);
        evmInSq *= evmInSq;
        double bwHz = Math.Max(eval.Summary.EffectiveBandwidthMhz * 1e6, 1.0);
        double cumPnSq = 0.0;
        double cumSpurSq = 0.0;
        double prevTotalSq = evmInSq;
        int activeCount = Math.Max(eval.Stages.Count(s => !s.Bypassed), 1);
        int activeSeen = 0;

        var rawDeltas = new double[eval.Stages.Count];
        for (int i = 0; i < eval.Stages.Count; i++)
        {
            var st = eval.Stages[i];
            if (!st.Bypassed) activeSeen++;
            if (pnPerMixerSq.TryGetValue(i, out double pSq)) cumPnSq += pSq;
            if (spurPowerByStage.TryGetValue(i, out double sSq)) cumSpurSq += sSq;

            // Prefix thermal SNR up to stage i
            double fLin = Math.Pow(10.0, st.CumNfDb / 10.0);
            double tSys = eval.Summary.EffectiveTempK + Math.Max(fLin - 1.0, 0.0) * CascadeEngine.T0Kelvin;
            double mdsI = 10.0 * Math.Log10(CascadeEngine.KBoltzmann * tSys * 1000.0) + 10.0 * Math.Log10(bwHz) + extraDesenseDb;
            double snrI = eval.Summary.EffectivePinDbm - mdsI;
            double thRms = ClampRms(Math.Pow(10.0, -snrI / 20.0));

            double im3Rms = ComputeIm3Rms(st.CumOip3Dbm, st.PoutDbm, cfg.PaprDb);
            var (amAmRms, amPmRms) = ComputeBussgangDistortion(
                eval.Stages, i + 1, eval.Summary.EffectivePinDbm,
                project.Config.EnableLimiterClamping, cfg.AmPmDegPerDb, xGrid, wGrid);
            double nlRms = ClampRms(Math.Sqrt(Math.Max(im3Rms, amAmRms) * Math.Max(im3Rms, amAmRms) + amPmRms * amPmRms));

            double ripFrac = totalRippleRms * totalRippleRms * (activeSeen / (double)activeCount);
            double floorSq = evmInSq + cumPnSq + cumSpurSq + ripFrac;
            double totSq = floorSq + thRms * thRms + nlRms * nlRms;
            rawDeltas[i] = Math.Max(totSq - prevTotalSq, 0.0);
            prevTotalSq = totSq;

            list.Add(new StageEvmPoint
            {
                StageIndex = i,
                StageNumber = st.Index,
                StageName = st.Name,
                CumTotalEvmPct = ClampRms(Math.Sqrt(totSq)) * 100.0,
                CumThermalEvmPct = thRms * 100.0,
                CumNonlinearEvmPct = nlRms * 100.0,
                CumFloorEvmPct = ClampRms(Math.Sqrt(floorSq)) * 100.0
            });
        }

        double deltaSum = Math.Max(rawDeltas.Sum(), 1e-18);
        for (int i = 0; i < list.Count; i++)
        {
            var p = list[i];
            list[i] = new StageEvmPoint
            {
                StageIndex = p.StageIndex,
                StageNumber = p.StageNumber,
                StageName = p.StageName,
                CumTotalEvmPct = p.CumTotalEvmPct,
                CumThermalEvmPct = p.CumThermalEvmPct,
                CumNonlinearEvmPct = p.CumNonlinearEvmPct,
                CumFloorEvmPct = p.CumFloorEvmPct,
                DeltaPowerSharePct = (rawDeltas[i] / deltaSum) * 100.0
            };
        }

        return list;
    }
}
