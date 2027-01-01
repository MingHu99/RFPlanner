using System.Text.Json.Serialization;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;

namespace RFPlanner.Core.Models;

/// <summary>
/// Per-subband differentiated system specification override (e.g. stricter NF in 2-6 GHz vs relaxed NF in 6-18 GHz).
/// Null fields fall back to global <see cref="SystemConfig"/> targets.
/// </summary>
public sealed class BandSpecRule
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..6];

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("freq_start_mhz")]
    public double FreqStartMhz { get; set; }

    [JsonPropertyName("freq_stop_mhz")]
    public double FreqStopMhz { get; set; }

    [JsonPropertyName("min_gain_db")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinGainDb { get; set; }

    [JsonPropertyName("max_gain_db")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxGainDb { get; set; }

    [JsonPropertyName("max_flatness_db")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxFlatnessDb { get; set; }

    [JsonPropertyName("max_nf_db")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxNfDb { get; set; }

    [JsonPropertyName("min_iip3_dbm")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinIip3Dbm { get; set; }

    [JsonPropertyName("min_oip3_dbm")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinOip3Dbm { get; set; }

    [JsonPropertyName("min_op1db_dbm")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinOp1dbDbm { get; set; }

    [JsonPropertyName("min_pout_dbm")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinPoutDbm { get; set; }

    [JsonPropertyName("min_sfdr_db")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinSfdrDb { get; set; }

    public bool Covers(double freqMhz)
    {
        double lo = Math.Min(FreqStartMhz, FreqStopMhz);
        double hi = Math.Max(FreqStartMhz, FreqStopMhz);
        return hi > lo && freqMhz >= lo - 1e-6 && freqMhz <= hi + 1e-6;
    }

    public BandSpecRule Clone() => new()
    {
        Id = Id,
        Name = Name,
        FreqStartMhz = FreqStartMhz,
        FreqStopMhz = FreqStopMhz,
        MinGainDb = MinGainDb,
        MaxGainDb = MaxGainDb,
        MaxFlatnessDb = MaxFlatnessDb,
        MaxNfDb = MaxNfDb,
        MinIip3Dbm = MinIip3Dbm,
        MinOip3Dbm = MinOip3Dbm,
        MinOp1dbDbm = MinOp1dbDbm,
        MinPoutDbm = MinPoutDbm,
        MinSfdrDb = MinSfdrDb
    };
}

public sealed record EffectiveSpecTargets(
    string? MatchedBandName,
    double? MinGainDb,
    double? MaxGainDb,
    double? MaxFlatnessDb,
    double? MaxNfDb,
    double? MinIip3Dbm,
    double? MinOip3Dbm,
    double? MinOp1dbDbm,
    double? MinPoutDbm,
    double? MinSfdrDb,
    double? MaxVswr,
    double? MaxDcPowerW,
    double? MaxSpurDbc);

public sealed partial class SystemConfig
{
    /// <summary>Optional upper gain bound (dB) to prevent downstream saturation / ADC overload.</summary>
    [JsonPropertyName("target_max_gain_db")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TargetMaxGainDb { get; set; }

    /// <summary>Optional peak-to-peak in-band gain flatness bound (dB, max(G) - min(G) &lt;= limit).</summary>
    [JsonPropertyName("target_max_gain_flatness_db")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TargetMaxGainFlatnessDb { get; set; }

    /// <summary>Optional per-subband spec overrides (first covering rule wins).</summary>
    [JsonPropertyName("band_spec_rules")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<BandSpecRule>? BandSpecRules { get; set; }

    public EffectiveSpecTargets ResolveTargetsAt(double freqMhz)
    {
        var rule = BandSpecRules?.FirstOrDefault(r => r != null && r.Covers(freqMhz));
        return new EffectiveSpecTargets(
            MatchedBandName: rule != null && !string.IsNullOrWhiteSpace(rule.Name) ? rule.Name : null,
            MinGainDb: rule?.MinGainDb ?? TargetMinGainDb,
            MaxGainDb: rule?.MaxGainDb ?? TargetMaxGainDb,
            MaxFlatnessDb: rule?.MaxFlatnessDb ?? TargetMaxGainFlatnessDb,
            MaxNfDb: rule?.MaxNfDb ?? TargetMaxNfDb,
            MinIip3Dbm: rule?.MinIip3Dbm ?? TargetMinIip3Dbm,
            MinOip3Dbm: rule?.MinOip3Dbm ?? TargetMinOip3Dbm,
            MinOp1dbDbm: rule?.MinOp1dbDbm ?? TargetMinOp1dbDbm,
            MinPoutDbm: rule?.MinPoutDbm ?? TargetMinPoutDbm,
            MinSfdrDb: rule?.MinSfdrDb ?? TargetMinSfdrDb,
            MaxVswr: TargetMaxVswr,
            MaxDcPowerW: TargetMaxDcPowerW,
            MaxSpurDbc: TargetMaxSpurDbc);
    }

    private void CopyV130FieldsTo(SystemConfig target)
    {
        target.TargetMaxGainDb = TargetMaxGainDb;
        target.TargetMaxGainFlatnessDb = TargetMaxGainFlatnessDb;
        target.BandSpecRules = BandSpecRules?.Where(r => r != null).Select(r => r.Clone()).ToList();
    }
}

/// <summary>
/// Pinned design baseline KPI snapshot so engineers can track live ΔGain / ΔNF / ΔIIP3 / ΔOP1dB / ΔEVM / ΔBOM / ΔDC
/// while iterating on stages, attenuators, or topologies.
/// </summary>
public sealed class DesignBaselineSnapshot
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = AppLanguage.Pick("设计基线", "Baseline");

    [JsonPropertyName("created_utc")]
    public string CreatedUtc { get; set; } = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm");

    [JsonPropertyName("direction")]
    public ChainDirection Direction { get; set; } = ChainDirection.Receive;

    [JsonPropertyName("stage_count")]
    public int StageCount { get; set; }

    [JsonPropertyName("total_gain_db")]
    public double TotalGainDb { get; set; }

    [JsonPropertyName("total_nf_db")]
    public double TotalNfDb { get; set; }

    [JsonPropertyName("total_iip3_dbm")]
    public double? TotalIip3Dbm { get; set; }

    [JsonPropertyName("total_oip3_dbm")]
    public double? TotalOip3Dbm { get; set; }

    [JsonPropertyName("total_op1db_dbm")]
    public double? TotalOp1dbDbm { get; set; }

    [JsonPropertyName("output_power_dbm")]
    public double OutputPowerDbm { get; set; }

    [JsonPropertyName("total_dc_power_w")]
    public double TotalDcPowerW { get; set; }

    [JsonPropertyName("total_bom_cost")]
    public double TotalBomCost { get; set; }

    [JsonPropertyName("total_evm_pct")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TotalEvmPct { get; set; }

    public static DesignBaselineSnapshot FromEvaluation(EvaluationResult eval, string? name = null, double? evmPct = null)
    {
        var s = eval.Summary;
        return new DesignBaselineSnapshot
        {
            Name = string.IsNullOrWhiteSpace(name) ? AppLanguage.Pick("设计基线", "Baseline") : name.Trim(),
            CreatedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm"),
            Direction = s.Direction,
            StageCount = eval.Stages.Count,
            TotalGainDb = s.TotalGainDb,
            TotalNfDb = s.TotalNfDb,
            TotalIip3Dbm = s.TotalIip3Dbm,
            TotalOip3Dbm = s.TotalOip3Dbm,
            TotalOp1dbDbm = s.TotalOp1dbDbm,
            OutputPowerDbm = s.OutputPowerDbm,
            TotalDcPowerW = s.TotalDcPowerW,
            TotalBomCost = s.TotalBomCost,
            TotalEvmPct = evmPct is double e && double.IsFinite(e) ? e : null
        };
    }

    public DesignBaselineSnapshot Clone() => new()
    {
        Name = Name,
        CreatedUtc = CreatedUtc,
        Direction = Direction,
        StageCount = StageCount,
        TotalGainDb = TotalGainDb,
        TotalNfDb = TotalNfDb,
        TotalIip3Dbm = TotalIip3Dbm,
        TotalOip3Dbm = TotalOip3Dbm,
        TotalOp1dbDbm = TotalOp1dbDbm,
        OutputPowerDbm = OutputPowerDbm,
        TotalDcPowerW = TotalDcPowerW,
        TotalBomCost = TotalBomCost,
        TotalEvmPct = TotalEvmPct
    };
}

/// <summary>
/// Independent RF architecture variant stored inside a single project for side-by-side trade-study comparison
/// (e.g. Single-Conversion vs Dual-Conversion vs High-IP3 Front-End).
/// </summary>
public sealed class ProjectVariant
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = $"var-{Guid.NewGuid().ToString("N")[..6]}";

    [JsonPropertyName("name")]
    public string Name { get; set; } = AppLanguage.Pick("方案 A", "Variant A");

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = "";

    [JsonPropertyName("config")]
    public SystemConfig Config { get; set; } = new();

    [JsonPropertyName("stages")]
    public List<Stage> Stages { get; set; } = new();

    [JsonPropertyName("states")]
    public List<OperatingState> States { get; set; } = new();

    [JsonPropertyName("active_state")]
    public int ActiveState { get; set; }

    [JsonPropertyName("analysis_settings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProjectAnalysisSettings? AnalysisSettings { get; set; }

    [JsonPropertyName("phase_noise_profiles")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<PhaseNoiseConfig>? PhaseNoiseProfiles { get; set; }

    public ChainProject ToStandaloneProject() => new()
    {
        Config = Config?.Clone() ?? new SystemConfig(),
        Stages = Stages?.Where(s => s != null).Select(s => s.Clone()).ToList() ?? new List<Stage>(),
        States = States?.Where(s => s != null).Select(s => s.Clone()).ToList() ?? new List<OperatingState>(),
        ActiveState = ActiveState,
        AnalysisSettings = AnalysisSettings?.Clone(),
        PhaseNoiseProfiles = PhaseNoiseProfiles?.Where(p => p != null).Select(p => p.Clone()).ToList()
    };

    public static ProjectVariant FromProject(ChainProject proj, string name, string? id = null, string notes = "") => new()
    {
        Id = string.IsNullOrWhiteSpace(id) ? $"var-{Guid.NewGuid().ToString("N")[..6]}" : id,
        Name = name,
        Notes = notes,
        Config = proj.Config.Clone(),
        Stages = proj.Stages.Select(s => s.Clone()).ToList(),
        States = proj.States.Select(s => s.Clone()).ToList(),
        ActiveState = proj.ActiveState,
        AnalysisSettings = proj.AnalysisSettings?.Clone(),
        PhaseNoiseProfiles = proj.PhaseNoiseProfiles?.Where(p => p != null).Select(p => p.Clone()).ToList()
    };

    public ProjectVariant Clone() => new()
    {
        Id = Id,
        Name = Name,
        Notes = Notes,
        Config = Config?.Clone() ?? new SystemConfig(),
        Stages = Stages?.Where(s => s != null).Select(s => s.Clone()).ToList() ?? new List<Stage>(),
        States = States?.Where(s => s != null).Select(s => s.Clone()).ToList() ?? new List<OperatingState>(),
        ActiveState = ActiveState,
        AnalysisSettings = AnalysisSettings?.Clone(),
        PhaseNoiseProfiles = PhaseNoiseProfiles?.Where(p => p != null).Select(p => p.Clone()).ToList()
    };
}

public sealed partial class ChainProject
{
    /// <summary>Optional pinned design baseline snapshot for real-time Δ comparison.</summary>
    [JsonPropertyName("baseline")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DesignBaselineSnapshot? Baseline { get; set; }

    /// <summary>Optional independent architecture variants stored inside this project for trade-study comparison.</summary>
    [JsonPropertyName("variants")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ProjectVariant>? Variants { get; set; }

    /// <summary>ID of the currently active variant when <see cref="Variants"/> is populated.</summary>
    [JsonPropertyName("active_variant_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActiveVariantId { get; set; }

    private void CopyV130FieldsTo(ChainProject target)
    {
        target.Baseline = Baseline?.Clone();
        target.Variants = Variants?.Where(v => v != null).Select(v => v.Clone()).ToList();
        target.ActiveVariantId = ActiveVariantId;
    }
}
