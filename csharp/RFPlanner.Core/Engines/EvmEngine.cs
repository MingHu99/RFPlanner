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

    /// <summary>Optional decoupled square-QAM order (4/16/64/256/1024/4096) preserved across threshold/PAPR edits.</summary>
    [JsonPropertyName("explicit_modulation_order")]
    public int? ExplicitModulationOrder { get; set; }

    /// <summary>Optional decoupled SC vs OFDM waveform flag preserved across threshold/PAPR edits.</summary>
    [JsonPropertyName("explicit_single_carrier")]
    public bool? ExplicitSingleCarrier { get; set; }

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
                PaprDb = 4.0; TargetEvmPct = 17.5; PnLowOffsetKhz = 10.0; ExplicitModulationOrder = 4; ExplicitSingleCarrier = true; break;
            case ModulationPreset.Qam16Sc:
                PaprDb = 6.5; TargetEvmPct = 12.5; PnLowOffsetKhz = 10.0; ExplicitModulationOrder = 16; ExplicitSingleCarrier = true; break;
            case ModulationPreset.Qam64Ofdm:
                PaprDb = 9.5; TargetEvmPct = 8.0; PnLowOffsetKhz = 30.0; ExplicitModulationOrder = 64; ExplicitSingleCarrier = false; break;
            case ModulationPreset.Qam256Ofdm:
                PaprDb = 10.5; TargetEvmPct = 3.5; PnLowOffsetKhz = 30.0; ExplicitModulationOrder = 256; ExplicitSingleCarrier = false; break;
            case ModulationPreset.Qam1024Ofdm:
                PaprDb = 11.0; TargetEvmPct = 1.58; PnLowOffsetKhz = 78.125; ExplicitModulationOrder = 1024; ExplicitSingleCarrier = false; break;
            case ModulationPreset.Qam4096Ofdm:
                PaprDb = 11.5; TargetEvmPct = 1.26; PnLowOffsetKhz = 78.125; ExplicitModulationOrder = 4096; ExplicitSingleCarrier = false; break;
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
        if (ExplicitModulationOrder is int ord && ord is not (4 or 16 or 64 or 256 or 1024 or 4096))
            ExplicitModulationOrder = null;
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
        IncludeBlockerDesense = IncludeBlockerDesense,
        ExplicitModulationOrder = ExplicitModulationOrder,
        ExplicitSingleCarrier = ExplicitSingleCarrier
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

public enum EvmValidityStatus
{
    Valid,
    Incomplete,
    NoSignalPath,
    Overdrive,
    InvalidFrequencyPlan
}

public sealed class LinkEvmResult
{
    public ModulationEvmConfig Config { get; init; } = new();
    public EvmValidityStatus ValidityStatus { get; init; } = EvmValidityStatus.Valid;
    public string ValidityNote { get; init; } = "";
    public bool IsCompleteAndValid => ValidityStatus == EvmValidityStatus.Valid;
    public double TotalEvmPct { get; init; }
    public double TotalEvmDb { get; init; }
    public double LinkAddedEvmPct { get; init; }
    public double LinkAddedEvmDb { get; init; }
    public double LinkNetAddedEvmPct { get; init; }
    public double LinkNetAddedEvmDb { get; init; }
    public double InputThermalEvmPct { get; init; }
    public double InputBaselineEvmPct { get; init; }
    public double ThermalAddedEvmPct { get; init; }
    public double BlockerEvmPct { get; init; }
    public double EffectivePoutDbm { get; init; }
    public double TotalCompressionDb { get; init; }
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
    public List<string> S2pOutOfRangeWarnings { get; init; } = new();

    public List<EvmBreakdownItem> Breakdown { get; init; } = new();
    public List<StageEvmPoint> StageProgression { get; init; } = new();
}

public sealed class EvmBathtubResult
{
    public List<EvmBathtubPoint> Points { get; init; } = new();
    public List<(double MinPinDbm, double MaxPinDbm)> PassIntervals { get; init; } = new();
    public double BestPinDbm { get; init; }
    public double BestPoutDbm { get; init; }
    public double MinEvmPct { get; init; }
    public double? PassMinPinDbm { get; init; }
    public double? PassMaxPinDbm { get; init; }
    public double? PassMinPoutDbm { get; init; }
    public double? PassMaxPoutDbm { get; init; }
    public bool PassWindowTruncatedLow { get; init; }
    public bool PassWindowTruncatedHigh { get; init; }
    public double? NominalPinDbm { get; init; }
    public int NominalPointIndex { get; init; } = -1;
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
    private const double MaxPhaseNoiseRms = 1.4142135623730951; // sqrt(2) theoretical Gaussian phase-noise bound (141.42%)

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
        double evmIn = SanitizeRms(cfg.SourceEvmPct * 0.01);

        // A-P0-04: Compute a single unified physical compressed operating point across every active stage
        // regardless of display-level EnableCompressionPropagation so thermal SNR, IM3, AM-AM and AM-PM share one physical state.
        var (stageCompPout, effPoutDbm, totalCompDb) = ComputePhysicalCompressedTrajectory(
            eval.Stages, sum.EffectivePinDbm, project.Config.EnableLimiterClamping);

        // Input S0 thermal baseline (NF = 0 dB ideal input SNR before stage 1)
        double inputMdsDbm = 10.0 * Math.Log10(CascadeEngine.KBoltzmann * Math.Max(sum.EffectiveTempK, 1.0) * 1000.0)
            + 10.0 * Math.Log10(bwHz);
        double inputSnrDb = sum.EffectivePinDbm - inputMdsDbm;
        double inputThermalRms = SanitizeRms(Math.Pow(10.0, -inputSnrDb / 20.0));
        double inputBaselineRms = SanitizeRms(Math.Sqrt(evmIn * evmIn + inputThermalRms * inputThermalRms));

        // 1. Thermal noise (+ optional blocker desense) at unified physical operating point — unclamped above 100% when SNR < 0 dB
        double extraDesenseDb = cfg.IncludeBlockerDesense && blockerResult != null && double.IsFinite(blockerResult.TotalDesenseDb)
            ? Math.Max(blockerResult.TotalDesenseDb, 0.0)
            : 0.0;
        double thermalOnlySnrDb = effPoutDbm - (sum.MdsDbm + sum.TotalGainDb);
        double evmThermalOnly = SanitizeRms(Math.Pow(10.0, -thermalOnlySnrDb / 20.0));
        double effSnrDb = thermalOnlySnrDb - extraDesenseDb;
        double evmThermal = SanitizeRms(Math.Pow(10.0, -effSnrDb / 20.0));
        double evmBlockerOnly = SanitizeRms(Math.Sqrt(Math.Max(evmThermal * evmThermal - evmThermalOnly * evmThermalOnly, 0.0)));
        double evmThermalLinkAdded = SanitizeRms(Math.Sqrt(Math.Max(evmThermalOnly * evmThermalOnly - inputThermalRms * inputThermalRms, 0.0)));

        // 2. Nonlinear distortion: moment-based wideband IM3/NPR + composite Gauss-Legendre Bussgang PAPR clipping & AM-PM
        // Both evaluated at the unified compressed operating point effPoutDbm (A-P0-04).
        var (xGrid, wGrid, _, _) = BuildEnvelopePowerGrid(cfg.PaprDb);
        double evmIm3 = ComputeIm3Rms(sum.TotalOip3Dbm, effPoutDbm, xGrid, wGrid);
        var (evmClipAmAm, evmAmPm) = ComputeBussgangDistortion(
            eval.Stages, eval.Stages.Count, sum.EffectivePinDbm,
            project.Config.EnableLimiterClamping, cfg.AmPmDegPerDb, cfg.PaprDb, xGrid, wGrid);
        double evmNl = SanitizeRms(Math.Sqrt(Math.Max(evmIm3, evmClipAmAm) * Math.Max(evmIm3, evmClipAmAm) + evmAmPm * evmAmPm));

        // 3. Integrated LO phase noise over [PnLowOffsetKhz, BW/2] (returns exact per-mixer phase variance rad^2)
        var (evmPn, pnPerMixerPhaseVarRad2) = ComputePhaseNoiseEvm(project, eval, phaseNoiseProfiles, cfg.PnLowOffsetKhz * 1e3, bwHz * 0.5);

        // 4. In-band mixer spurs at final output reference plane (deduplicated across multi-mixer chains)
        var (evmSpur, spurPowerByStage) = ComputeInBandSpurEvm(project, eval, spurMaxOrder);

        // 5. Coherent baseband-aligned passband amplitude ripple & phase nonlinearity (true per-stage prefix S21 cascade)
        var (evmRipple, ampRmsDb, phaseRmsDeg, prefixRippleRms, s2pOorWarnings) = ComputePassbandRippleEvm(project, eval, s2pMap, cfg.EqualizerEnabled);

        double totalSq = evmIn * evmIn + evmThermal * evmThermal + evmNl * evmNl
            + evmPn * evmPn + evmSpur * evmSpur + evmRipple * evmRipple;
        double totalRms = SanitizeRms(Math.Sqrt(totalSq));
        double totalPct = totalRms * 100.0;
        double linkAddedRms = SanitizeRms(Math.Sqrt(Math.Max(totalSq - evmIn * evmIn, 0.0)));
        // A-P1-07: Net chain degradation excludes BOTH source baseline AND input kTB thermal noise (0% on ideal 0 dB thru)
        double linkNetAddedRms = SanitizeRms(Math.Sqrt(Math.Max(totalSq - inputBaselineRms * inputBaselineRms, 0.0)));
        double targetDb = PctToDb(cfg.TargetEvmPct);
        double totalDb = PctToDb(totalPct);

        // A-P0-05: Strict physical validity gate — never mark Pass when signal path is open/empty,
        // frequency architecture is invalid, device input rating is exceeded, or active stages lack OIP3/OP1dB.
        var (validityStatus, validityNote) = ResolveValidityStatus(project, eval, totalCompDb);

        // 6. Per-stage cumulative EVM progression (S0 baseline -> S1..SN, strict bypass=0, true prefix ripple/blocker/PN variance)
        var progression = BuildStageProgression(
            project, eval, cfg, extraDesenseDb, blockerResult, stageCompPout, inputBaselineRms,
            xGrid, wGrid, pnPerMixerPhaseVarRad2, spurPowerByStage, prefixRippleRms);

        // Identify dominant stage by largest positive incremental EVM² (0 when no stage adds degradation)
        int domStageNum = 0;
        string domStageName = "";
        double bestDelta = 0.0;
        foreach (var sp in progression)
        {
            if (sp.DeltaPowerSharePct > bestDelta + 1e-9)
            {
                bestDelta = sp.DeltaPowerSharePct;
                domStageNum = sp.StageNumber;
                domStageName = sp.StageName;
            }
        }

        // 7. Build 6-way breakdown (sorted by contribution share)
        double denomSq = Math.Max(totalSq, 1e-18);
        bool blockerDominatesThermal = extraDesenseDb > 0.2 && evmBlockerOnly > evmThermalOnly * 0.7;
        string thermalLbl = blockerDominatesThermal
            ? Pick("阻塞压敏 + 热噪声", "Blocker Desense + Thermal")
            : Pick("热噪声 (NF/SNR)", "Thermal Noise (NF/SNR)");
        string thermalDetail = extraDesenseDb > 0.05
            ? Pick($"输出 SNR {effSnrDb:F1} dB（纯热噪 {evmThermalOnly * 100:F2}% · 阻塞附加 {evmBlockerOnly * 100:F2}% / -{extraDesenseDb:F1} dB）",
                   $"Out SNR {effSnrDb:F1} dB (Thermal {evmThermalOnly * 100:F2}% · Blocker +{evmBlockerOnly * 100:F2}% / -{extraDesenseDb:F1} dB)")
            : Pick($"输出 SNR {effSnrDb:F1} dB（输入底噪 {inputThermalRms * 100:F2}% · 链路附加 {evmThermalLinkAdded * 100:F2}%）",
                   $"Out SNR {effSnrDb:F1} dB (Input kTB {inputThermalRms * 100:F2}% · Chain NF +{evmThermalLinkAdded * 100:F2}%)");
        string rippleDetail = Pick(
            $"幅度 RMS {ampRmsDb:F2} dB · 相位 RMS {phaseRmsDeg:F2}°{(cfg.EqualizerEnabled ? "（理想 EQ ×0.12 / −18.4 dB）" : "")}{(s2pOorWarnings.Count > 0 ? $" · ⚠ {s2pOorWarnings.Count} 级 S2P 超范围" : "")}",
            $"Amp RMS {ampRmsDb:F2} dB · Phase RMS {phaseRmsDeg:F2}°{(cfg.EqualizerEnabled ? " (ideal EQ ×0.12 / −18.4 dB)" : "")}{(s2pOorWarnings.Count > 0 ? $" · ⚠ {s2pOorWarnings.Count} S2P out-of-range" : "")}");

        var breakdown = new List<EvmBreakdownItem>
        {
            MakeBreakdown("thermal", thermalLbl, evmThermal, denomSq, thermalDetail),
            MakeBreakdown("nonlinear", Pick("非线性 (IM3/削波/AM-PM)", "Nonlinear (IM3/Clip/AM-PM)"), evmNl, denomSq,
                Pick($"IM3 {evmIm3 * 100:F2}% · 削波 {evmClipAmAm * 100:F2}% · AM-PM {evmAmPm * 100:F2}%",
                     $"IM3 {evmIm3 * 100:F2}% · Clip {evmClipAmAm * 100:F2}% · AM-PM {evmAmPm * 100:F2}%")),
            MakeBreakdown("phasenoise", Pick("本振相噪 (LO PN)", "LO Phase Noise"), evmPn, denomSq,
                Pick($"积分区间 {cfg.PnLowOffsetKhz:0.##} kHz ~ {CascadeEngine.FormatFreq(sum.EffectiveBandwidthMhz * 0.5)}",
                     $"Integrated {cfg.PnLowOffsetKhz:0.##} kHz – {CascadeEngine.FormatFreq(sum.EffectiveBandwidthMhz * 0.5)}")),
            MakeBreakdown("spur", Pick("带内混频杂散", "In-Band Spurs"), evmSpur, denomSq,
                evmSpur > 1e-5 ? Pick($"等效杂散总电平 {PctToDb(evmSpur * 100):F1} dBc", $"Total in-band spurs {PctToDb(evmSpur * 100):F1} dBc")
                               : Pick("通带内无有效杂散", "No in-band spurs")),
            MakeBreakdown("ripple", Pick("带内幅相纹波", "Passband Ripple & GD"), evmRipple, denomSq, rippleDetail),
            MakeBreakdown("source", Pick("输入源本底", "Source Floor"), evmIn, denomSq,
                Pick($"源固有 EVM {cfg.SourceEvmPct:F2}%", $"Source baseline {cfg.SourceEvmPct:F2}%"))
        };
        var domSrc = breakdown.OrderByDescending(b => b.PowerSharePct).First();

        bool passed = validityStatus == EvmValidityStatus.Valid && totalPct <= cfg.TargetEvmPct + 1e-9;
        string highestMod = validityStatus == EvmValidityStatus.NoSignalPath
            ? "—"
            : HighestSupportedModulation(totalPct);

        return new LinkEvmResult
        {
            Config = cfg,
            ValidityStatus = validityStatus,
            ValidityNote = validityNote,
            TotalEvmPct = totalPct,
            TotalEvmDb = totalDb,
            LinkAddedEvmPct = linkAddedRms * 100.0,
            LinkAddedEvmDb = PctToDb(linkAddedRms * 100.0),
            LinkNetAddedEvmPct = linkNetAddedRms * 100.0,
            LinkNetAddedEvmDb = PctToDb(linkNetAddedRms * 100.0),
            InputThermalEvmPct = inputThermalRms * 100.0,
            InputBaselineEvmPct = inputBaselineRms * 100.0,
            ThermalAddedEvmPct = evmThermalLinkAdded * 100.0,
            BlockerEvmPct = evmBlockerOnly * 100.0,
            EffectivePoutDbm = effPoutDbm,
            TotalCompressionDb = totalCompDb,
            TargetEvmPct = cfg.TargetEvmPct,
            TargetEvmDb = targetDb,
            Passed = passed,
            MarginDb = targetDb - totalDb, // Positive means better than limit (lower EVM dB)
            HighestModulation = highestMod,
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
            S2pOutOfRangeWarnings = s2pOorWarnings,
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
        int spurMaxOrder = 7,
        bool includeNominalPin = false)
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
        double evmIn = SanitizeRms(cfg.SourceEvmPct * 0.01);
        double extraDesenseDb = cfg.IncludeBlockerDesense && blockerResult != null && double.IsFinite(blockerResult.TotalDesenseDb)
            ? Math.Max(blockerResult.TotalDesenseDb, 0.0)
            : 0.0;

        var (evmPn, _) = ComputePhaseNoiseEvm(project, nominalEval, phaseNoiseProfiles, cfg.PnLowOffsetKhz * 1e3, bwHz * 0.5);
        var (evmRipple, _, _, _, _) = ComputePassbandRippleEvm(project, nominalEval, s2pMap, cfg.EqualizerEnabled);
        double baseFloorSq = evmIn * evmIn + evmPn * evmPn + evmRipple * evmRipple;

        var activeMixerIndices = new List<int>();
        for (int si = 0; si < project.Stages.Count && si < nominalEval.Stages.Count; si++)
        {
            if (project.Stages[si].Mixer != null && !nominalEval.Stages[si].Bypassed)
                activeMixerIndices.Add(si);
        }

        var (xGrid, wGrid, _, _) = BuildEnvelopePowerGrid(cfg.PaprDb);
        double mdsDbm = sum.MdsDbm + extraDesenseDb;
        var mixerRfOverrides = activeMixerIndices.Count > 0 ? new Dictionary<int, double>(activeMixerIndices.Count) : null;

        // Precompute Pin-independent in-band spur frequency/filter geometry ONCE before the 50~120 Pin sweep points.
        // Only spur amplitude depends on mixer RF input power, which is re-evaluated exactly via EvaluateOperatingDbc/HendersonSpurDbc.
        var cachedSpurTemplates = activeMixerIndices.Count > 0
            ? BuildPinnedSpurTemplates(project, nominalEval, activeMixerIndices, spurMaxOrder)
            : null;

        EvmBathtubPoint EvalAtPin(double pin)
        {
            double pout = pin;
            mixerRfOverrides?.Clear();
            for (int si = 0; si < nominalEval.Stages.Count; si++)
            {
                var st = nominalEval.Stages[si];
                if (st.Bypassed) continue;
                if (mixerRfOverrides != null && si < project.Stages.Count && project.Stages[si].Mixer != null)
                    mixerRfOverrides[si] = pout;
                pout = CascadeEngine.ComputeStageCompressedOutputDbm(
                    st.Kind, pout + st.StageGainDb, st.StageOp1dbDbm,
                    project.Config.EnableLimiterClamping, enableCompression: true, out _);
            }

            double snrDb = pout - (mdsDbm + sum.TotalGainDb);
            double evmTh = SanitizeRms(Math.Pow(10.0, -snrDb / 20.0));
            double evmIm3 = ComputeIm3Rms(sum.TotalOip3Dbm, pout, xGrid, wGrid);
            var (evmAmAm, evmAmPm) = ComputeBussgangDistortion(
                nominalEval.Stages, nominalEval.Stages.Count, pin,
                project.Config.EnableLimiterClamping, cfg.AmPmDegPerDb, cfg.PaprDb, xGrid, wGrid);
            double evmNl = SanitizeRms(Math.Sqrt(Math.Max(evmIm3, evmAmAm) * Math.Max(evmIm3, evmAmAm) + evmAmPm * evmAmPm));

            double evmSpurAtPin = (cachedSpurTemplates != null && cachedSpurTemplates.Count > 0 && mixerRfOverrides != null)
                ? EvaluateSpurTemplatesAtPin(cachedSpurTemplates, mixerRfOverrides)
                : 0.0;
            double floorSq = baseFloorSq + evmSpurAtPin * evmSpurAtPin;
            double floorPct = SanitizeRms(Math.Sqrt(floorSq)) * 100.0;
            double totRms = SanitizeRms(Math.Sqrt(floorSq + evmTh * evmTh + evmNl * evmNl));
            return new EvmBathtubPoint
            {
                PinDbm = pin,
                PoutDbm = pout,
                TotalEvmPct = totRms * 100.0,
                ThermalEvmPct = evmTh * 100.0,
                NonlinearEvmPct = evmNl * 100.0,
                FloorEvmPct = floorPct
            };
        }

        // Build Pin grid (optionally injecting the exact nominal Pin so Active Pin marker lies directly on the curve: A-P1-05)
        var pinGrid = new List<double>(n + 1);
        for (int i = 0; i < n; i++) pinGrid.Add(lo + i * dPin);
        double nomPin = sum.EffectivePinDbm;
        if (includeNominalPin && double.IsFinite(nomPin) && nomPin >= lo && nomPin <= hi
            && !pinGrid.Any(p => Math.Abs(p - nomPin) < 1e-4))
        {
            pinGrid.Add(nomPin);
            pinGrid.Sort();
        }

        var pts = new List<EvmBathtubPoint>(pinGrid.Count);
        double bestEvm = double.PositiveInfinity;
        double bestPin = lo, bestPout = lo + sum.TotalGainDb;
        int nomPointIdx = -1;

        for (int i = 0; i < pinGrid.Count; i++)
        {
            var pt = EvalAtPin(pinGrid[i]);
            pts.Add(pt);
            if (Math.Abs(pt.PinDbm - nomPin) < 1e-4) nomPointIdx = i;
            if (pt.TotalEvmPct < bestEvm)
            {
                bestEvm = pt.TotalEvmPct;
                bestPin = pt.PinDbm;
                bestPout = pt.PoutDbm;
            }
        }

        // A-P1-04: Extract contiguous passing intervals with bisection-refined threshold crossings (never merge disjoint islands)
        double target = cfg.TargetEvmPct;
        bool Passes(double evmPct) => evmPct <= target + 1e-9;

        double RefineCrossing(double pinA, bool passA, double pinB)
        {
            double a = pinA, b = pinB;
            for (int iter = 0; iter < 8; iter++)
            {
                double mid = 0.5 * (a + b);
                if (Passes(EvalAtPin(mid).TotalEvmPct) == passA) a = mid;
                else b = mid;
            }
            return 0.5 * (a + b);
        }

        var intervals = new List<(double MinPinDbm, double MaxPinDbm)>();
        double? curStart = null;
        for (int i = 0; i < pts.Count; i++)
        {
            bool ok = Passes(pts[i].TotalEvmPct);
            if (ok && !curStart.HasValue)
            {
                curStart = i == 0 ? pts[0].PinDbm : RefineCrossing(pts[i - 1].PinDbm, false, pts[i].PinDbm);
            }
            else if (!ok && curStart.HasValue)
            {
                double endPin = RefineCrossing(pts[i - 1].PinDbm, true, pts[i].PinDbm);
                intervals.Add((curStart.Value, endPin));
                curStart = null;
            }
        }
        if (curStart.HasValue)
            intervals.Add((curStart.Value, pts[^1].PinDbm));

        double? passMin = null, passMax = null;
        double? passMinPout = null, passMaxPout = null;
        if (intervals.Count > 0)
        {
            var bestWin = intervals.OrderByDescending(iv => iv.MaxPinDbm - iv.MinPinDbm).First();
            passMin = bestWin.MinPinDbm;
            passMax = bestWin.MaxPinDbm;
            passMinPout = EvalAtPin(bestWin.MinPinDbm).PoutDbm;
            passMaxPout = EvalAtPin(bestWin.MaxPinDbm).PoutDbm;
        }

        return new EvmBathtubResult
        {
            Points = pts,
            PassIntervals = intervals,
            BestPinDbm = bestPin,
            BestPoutDbm = bestPout,
            MinEvmPct = bestEvm,
            PassMinPinDbm = passMin,
            PassMaxPinDbm = passMax,
            PassMinPoutDbm = passMinPout,
            PassMaxPoutDbm = passMaxPout,
            PassWindowTruncatedLow = pts.Count > 0 && Passes(pts[0].TotalEvmPct),
            PassWindowTruncatedHigh = pts.Count > 0 && Passes(pts[^1].TotalEvmPct),
            NominalPinDbm = double.IsFinite(nomPin) ? nomPin : null,
            NominalPointIndex = nomPointIdx
        };
    }

    internal static double SanitizeRms(double v) => double.IsFinite(v) ? Math.Clamp(v, 0.0, 1e4) : 1e4;
    internal static double ClampPhaseRms(double v) => double.IsFinite(v) ? Math.Clamp(v, 0.0, MaxPhaseNoiseRms) : MaxPhaseNoiseRms;

    private static EvmBreakdownItem MakeBreakdown(string key, string label, double rms, double denomSq, string detail) => new()
    {
        Key = key,
        Label = label,
        EvmPct = rms * 100.0,
        EvmDb = PctToDb(rms * 100.0),
        PowerSharePct = Math.Clamp((rms * rms / denomSq) * 100.0, 0.0, 100.0),
        Detail = detail
    };

    private static (double TotalPnRms, Dictionary<int, double> PerMixerPhaseVarRad2) ComputePhaseNoiseEvm(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyList<PhaseNoiseConfig>? profiles,
        double lowOffsetHz,
        double highOffsetHz)
    {
        var perMixerVar = new Dictionary<int, double>();
        double effLow = Math.Max(lowOffsetHz, 10.0);
        if (!double.IsFinite(highOffsetHz) || highOffsetHz <= effLow)
            return (0.0, perMixerVar);

        var activeMixers = new List<int>();
        for (int i = 0; i < project.Stages.Count && i < eval.Stages.Count; i++)
        {
            if (project.Stages[i].Mixer != null && !eval.Stages[i].Bypassed)
                activeMixers.Add(i);
        }
        if (activeMixers.Count == 0) return (0.0, perMixerVar);

        var srcProfiles = profiles ?? project.PhaseNoiseProfiles;
        var cfgs = new List<PhaseNoiseConfig>(activeMixers.Count);
        for (int k = 0; k < activeMixers.Count; k++)
        {
            int mxIdx = activeMixers[k];
            double loFreq = eval.Stages[mxIdx].EffectiveLoFreqMhz ?? project.Stages[mxIdx].Mixer!.LoFreqMhz;
            double? primaryLo = cfgs.Count > 0 ? cfgs[0].CarrierFreqMhz : null;
            var pnCfg = PhaseNoiseEngine.ResolveClonedMixerProfile(project, eval, mxIdx, k, loFreq, srcProfiles, primaryLo);
            pnCfg.IntStartHz = effLow;
            pnCfg.IntStopHz = highOffsetHz;
            cfgs.Add(pnCfg);

            var singleRes = PhaseNoiseEngine.Evaluate(pnCfg);
            // A-P1-08: Store exact phase variance sigma_phi^2 (rad^2) so multi-LO prefix accumulation closes strictly with EvaluateForChain.
            perMixerVar[mxIdx] = singleRes.RmsPhaseRad * singleRes.RmsPhaseRad;
        }

        var combRes = PhaseNoiseEngine.EvaluateForChain(project, eval, cfgs);
        return (ClampPhaseRms(combRes.EvmFloorPct * 0.01), perMixerVar);
    }

    private static (double TotalSpurRms, Dictionary<int, double> SpurPowerByStage) ComputeInBandSpurEvm(
        ChainProject project,
        EvaluationResult eval,
        int maxOrder,
        IReadOnlyDictionary<int, double>? mixerRfInputOverrides = null)
    {
        var byStage = new Dictionary<int, double>();
        double totalLin = 0.0;
        int ord = Math.Clamp(maxOrder, 3, 9);

        var activeMixers = new List<int>();
        for (int i = 0; i < project.Stages.Count && i < eval.Stages.Count; i++)
        {
            if (project.Stages[i].Mixer != null && !eval.Stages[i].Bypassed)
                activeMixers.Add(i);
        }
        if (activeMixers.Count == 0) return (0.0, byStage);

        // Evaluate single-stage in-band spurs ONLY at the final active mixer so upstream in-band spurs
        // translated by AnalyzeCascadedChainSpurs into the final passband are never double-counted (+3 dB).
        int lastMxIdx = activeMixers[^1];
        var lastCfg = SpurAnalysisConfig.FromChainMixer(project, eval, lastMxIdx);
        if (lastCfg != null)
        {
            if (mixerRfInputOverrides != null && mixerRfInputOverrides.TryGetValue(lastMxIdx, out double rfOverride) && double.IsFinite(rfOverride))
                lastCfg.RfInputDbm = rfOverride;
            lastCfg.MaxM = ord;
            lastCfg.MaxN = ord;
            var sres = SpurEngine.AnalyzeSpurs(lastCfg, includeCleanWindows: false);
            double stLin = 0.0;
            foreach (var sp in sres.InBandSpurs)
            {
                if (sp.M == 1 && Math.Abs(sp.N) == 1 && Math.Abs(sp.LevelDbc) < 1e-6) continue;
                // A-P1-09: Weight wideband spurs by their fractional passband energy overlap instead of 100% full-power billing on edge grazing
                double spWidth = sp.SpurMaxMhz - sp.SpurMinMhz;
                double overlapFrac = 1.0;
                if (spWidth > 1e-6)
                {
                    double ovLo = Math.Max(sp.SpurMinMhz, sres.IfLowMhz);
                    double ovHi = Math.Min(sp.SpurMaxMhz, sres.IfHighMhz);
                    overlapFrac = Math.Clamp((ovHi - ovLo) / spWidth, 0.0, 1.0);
                }
                stLin += Math.Pow(10.0, sp.LevelDbc / 10.0) * overlapFrac;
            }
            if (stLin > 0.0)
            {
                byStage[lastMxIdx] = stLin;
                totalLin += stLin;
            }
        }

        if (activeMixers.Count >= 2)
        {
            double finalLo = eval.Summary.FinalFreqMhz - eval.Summary.EffectiveBandwidthMhz * 0.5;
            double finalHi = eval.Summary.FinalFreqMhz + eval.Summary.EffectiveBandwidthMhz * 0.5;
            var cascHits = SpurEngine.AnalyzeCascadedChainSpurs(project, eval, ord, mixerRfInputOverrides: mixerRfInputOverrides);
            foreach (var h in cascHits)
            {
                if (!h.InFinalPassband) continue;
                double w = h.SpurHighMhz - h.SpurLowMhz;
                double frac = w > 1e-6
                    ? Math.Clamp((Math.Min(h.SpurHighMhz, finalHi) - Math.Max(h.SpurLowMhz, finalLo)) / w, 0.0, 1.0)
                    : 1.0;
                double lin = Math.Pow(10.0, h.LevelDbc / 10.0) * frac;
                byStage[h.SourceStageIndex] = byStage.TryGetValue(h.SourceStageIndex, out double prev) ? prev + lin : lin;
                totalLin += lin;
            }
        }

        return (SanitizeRms(Math.Sqrt(totalLin)), byStage);
    }

    private readonly record struct PinnedSpurTemplate(
        int SourceMixerStageIdx,
        int M,
        int N,
        bool Is1x1Image,
        double OverlapFrac,
        double FixedPathDeltaDb,
        MixerSpurTable? SpurTable,
        double LoDriveDbm,
        double ConversionGainDb);

    private static List<PinnedSpurTemplate> BuildPinnedSpurTemplates(
        ChainProject project,
        EvaluationResult eval,
        List<int> activeMixers,
        int maxOrder)
    {
        var templates = new List<PinnedSpurTemplate>();
        if (activeMixers.Count == 0) return templates;
        int ord = Math.Clamp(maxOrder, 3, 9);

        // Cache per-mixer SpurAnalysisConfig once
        var cfgs = new Dictionary<int, SpurAnalysisConfig>(activeMixers.Count);
        foreach (int mxIdx in activeMixers)
        {
            var c = SpurAnalysisConfig.FromChainMixer(project, eval, mxIdx);
            if (c != null)
            {
                c.MaxM = ord;
                c.MaxN = ord;
                cfgs[mxIdx] = c;
            }
        }

        int lastMxIdx = activeMixers[^1];
        if (cfgs.TryGetValue(lastMxIdx, out var lastCfg))
        {
            var sres = SpurEngine.AnalyzeSpurs(lastCfg, includeCleanWindows: false);
            foreach (var sp in sres.InBandSpurs)
            {
                int mAbs = Math.Abs(sp.M);
                int nAbs = Math.Abs(sp.N);
                if (mAbs == 1 && nAbs == 1 && Math.Abs(sp.LevelDbc) < 1e-6) continue;
                double spWidth = sp.SpurMaxMhz - sp.SpurMinMhz;
                double overlapFrac = 1.0;
                if (spWidth > 1e-6)
                {
                    double ovLo = Math.Max(sp.SpurMinMhz, sres.IfLowMhz);
                    double ovHi = Math.Min(sp.SpurMaxMhz, sres.IfHighMhz);
                    overlapFrac = Math.Clamp((ovHi - ovLo) / spWidth, 0.0, 1.0);
                }
                double baseEval = (mAbs == 1 && nAbs == 1)
                    ? 0.0
                    : (lastCfg.SpurTable != null
                        ? lastCfg.SpurTable.EvaluateOperatingDbc(mAbs, nAbs, lastCfg.RfInputDbm, lastCfg.LoDriveDbm, lastCfg.ConversionGainDb)
                        : SpurEngine.HendersonSpurDbc(mAbs, nAbs, lastCfg.RfInputDbm, lastCfg.LoDriveDbm, lastCfg.ConversionGainDb));
                templates.Add(new PinnedSpurTemplate(
                    lastMxIdx, mAbs, nAbs, mAbs == 1 && nAbs == 1, overlapFrac,
                    sp.LevelDbc - baseEval, lastCfg.SpurTable, lastCfg.LoDriveDbm, lastCfg.ConversionGainDb));
            }
        }

        if (activeMixers.Count >= 2)
        {
            double finalLo = eval.Summary.FinalFreqMhz - eval.Summary.EffectiveBandwidthMhz * 0.5;
            double finalHi = eval.Summary.FinalFreqMhz + eval.Summary.EffectiveBandwidthMhz * 0.5;
            var cascHits = SpurEngine.AnalyzeCascadedChainSpurs(project, eval, ord);
            foreach (var h in cascHits)
            {
                if (!h.InFinalPassband) continue;
                if (!cfgs.TryGetValue(h.SourceStageIndex, out var srcCfg)) continue;
                double w = h.SpurHighMhz - h.SpurLowMhz;
                double frac = w > 1e-6
                    ? Math.Clamp((Math.Min(h.SpurHighMhz, finalHi) - Math.Max(h.SpurLowMhz, finalLo)) / w, 0.0, 1.0)
                    : 1.0;
                int mAbs = Math.Abs(h.SourceM);
                int nAbs = Math.Abs(h.SourceN);
                bool is1x1 = mAbs == 1 && nAbs == 1;
                double srcNom = is1x1
                    ? 0.0
                    : (srcCfg.SpurTable != null
                        ? srcCfg.SpurTable.EvaluateOperatingDbc(mAbs, nAbs, srcCfg.RfInputDbm, srcCfg.LoDriveDbm, srcCfg.ConversionGainDb)
                        : SpurEngine.HendersonSpurDbc(mAbs, nAbs, srcCfg.RfInputDbm, srcCfg.LoDriveDbm, srcCfg.ConversionGainDb));
                templates.Add(new PinnedSpurTemplate(
                    h.SourceStageIndex, mAbs, nAbs, is1x1, frac,
                    h.LevelDbc - srcNom, srcCfg.SpurTable, srcCfg.LoDriveDbm, srcCfg.ConversionGainDb));
            }
        }
        return templates;
    }

    private static double EvaluateSpurTemplatesAtPin(
        List<PinnedSpurTemplate> templates,
        Dictionary<int, double> mixerRfOverrides)
    {
        double totalLin = 0.0;
        for (int i = 0; i < templates.Count; i++)
        {
            var t = templates[i];
            double rfIn = mixerRfOverrides.TryGetValue(t.SourceMixerStageIdx, out double ov) ? ov : -30.0;
            double srcDbc = t.Is1x1Image
                ? 0.0
                : (t.SpurTable != null
                    ? t.SpurTable.EvaluateOperatingDbc(t.M, t.N, rfIn, t.LoDriveDbm, t.ConversionGainDb)
                    : SpurEngine.HendersonSpurDbc(t.M, t.N, rfIn, t.LoDriveDbm, t.ConversionGainDb));
            double levelDbc = srcDbc + t.FixedPathDeltaDb;
            totalLin += Math.Pow(10.0, levelDbc / 10.0) * t.OverlapFrac;
        }
        return SanitizeRms(Math.Sqrt(totalLin));
    }
}
