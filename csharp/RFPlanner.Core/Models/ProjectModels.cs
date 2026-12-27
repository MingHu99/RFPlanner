using System.Text.Json.Serialization;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;

namespace RFPlanner.Core.Models;

public sealed class OperatingState
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "st-nom";

    [JsonPropertyName("name")]
    public string Name { get; set; } = AppLanguage.Pick("标称状态", "Nominal");

    [JsonPropertyName("input_power_dbm")]
    public double? InputPowerDbm { get; set; }

    [JsonPropertyName("center_freq_mhz")]
    public double? CenterFreqMhz { get; set; }

    [JsonPropertyName("bandwidth_mhz")]
    public double? BandwidthMhz { get; set; }

    [JsonPropertyName("temperature_k")]
    public double? TemperatureK { get; set; }

    [JsonPropertyName("stage_gain_deltas")]
    public Dictionary<string, double> StageGainDeltas { get; set; } = new();

    [JsonPropertyName("stage_nf_deltas")]
    public Dictionary<string, double> StageNfDeltas { get; set; } = new();

    [JsonPropertyName("stage_bypass_overrides")]
    public Dictionary<string, bool> StageBypassOverrides { get; set; } = new();

    [JsonPropertyName("stage_channel_overrides")]
    public Dictionary<string, int> StageChannelOverrides { get; set; } = new();

    [JsonPropertyName("stage_lo_overrides")]
    public Dictionary<string, double> StageLoOverrides { get; set; } = new();

    public static OperatingState Nominal(string id, string name) => new() { Id = id, Name = name };

    public void CopyStageOverrides(string sourceId, string targetId)
    {
        void Copy<T>(Dictionary<string, T> values)
        {
            if (values.TryGetValue(sourceId, out var value)) values[targetId] = value;
            else values.Remove(targetId);
        }

        Copy(StageGainDeltas);
        Copy(StageNfDeltas);
        Copy(StageBypassOverrides);
        Copy(StageChannelOverrides);
        Copy(StageLoOverrides);
    }

    public OperatingState Clone() => new()
    {
        Id = Id,
        Name = Name,
        InputPowerDbm = InputPowerDbm,
        CenterFreqMhz = CenterFreqMhz,
        BandwidthMhz = BandwidthMhz,
        TemperatureK = TemperatureK,
        StageGainDeltas = StageGainDeltas != null ? new Dictionary<string, double>(StageGainDeltas) : new Dictionary<string, double>(),
        StageNfDeltas = StageNfDeltas != null ? new Dictionary<string, double>(StageNfDeltas) : new Dictionary<string, double>(),
        StageBypassOverrides = StageBypassOverrides != null ? new Dictionary<string, bool>(StageBypassOverrides) : new Dictionary<string, bool>(),
        StageChannelOverrides = StageChannelOverrides != null ? new Dictionary<string, int>(StageChannelOverrides) : new Dictionary<string, int>(),
        StageLoOverrides = StageLoOverrides != null ? new Dictionary<string, double>(StageLoOverrides) : new Dictionary<string, double>()
    };
}

public sealed partial class SystemConfig
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = AppLanguage.Pick("新建射频链路", "New RF Chain");

    [JsonPropertyName("direction")]
    public ChainDirection Direction { get; set; } = ChainDirection.Receive;

    [JsonPropertyName("input_power_dbm")]
    public double InputPowerDbm { get; set; } = -50.0;

    [JsonPropertyName("center_freq_mhz")]
    public double CenterFreqMhz { get; set; } = 10000.0;

    [JsonPropertyName("bandwidth_mhz")]
    public double BandwidthMhz { get; set; } = 500.0;

    [JsonPropertyName("work_frequency_start_mhz")]
    public double? WorkFrequencyStartMhz { get; set; }
    [JsonPropertyName("work_frequency_stop_mhz")]
    public double? WorkFrequencyStopMhz { get; set; }
    [JsonPropertyName("min_input_power_dbm")]
    public double? MinInputPowerDbm { get; set; }
    [JsonPropertyName("typical_input_power_dbm")]
    public double? TypicalInputPowerDbm { get; set; }
    [JsonPropertyName("max_input_power_dbm")]
    public double? MaxInputPowerDbm { get; set; }
    [JsonPropertyName("min_temperature_c")]
    public double? MinTemperatureC { get; set; }
    [JsonPropertyName("max_temperature_c")]
    public double? MaxTemperatureC { get; set; }
    [JsonPropertyName("reference_impedance_ohm")]
    public double? ReferenceImpedanceOhm { get; set; }

    public double PlotImpedanceOhm() => ReferenceImpedanceOhm is double z && z > 0 && double.IsFinite(z) ? z : 50;

    public string WorkBandLabel() => WorkFrequencyStartMhz is double low && WorkFrequencyStopMhz is double high
        ? FormattableString.Invariant($"{low:0.######}–{high:0.######} MHz")
        : Loc.Get("Project.WorkBandPending");

    public string OperatingPointWarning(double frequencyMhz, double pinDbm, double temperatureK, double? rfOutputFreqMhz = null)
    {
        var outside = new List<string>();
        double checkFreqMhz = Direction == ChainDirection.Transmit && rfOutputFreqMhz.HasValue && double.IsFinite(rfOutputFreqMhz.Value)
            ? rfOutputFreqMhz.Value
            : frequencyMhz;
        if (checkFreqMhz < WorkFrequencyStartMhz || checkFreqMhz > WorkFrequencyStopMhz) outside.Add(Loc.Get("Project.OutOfRange.Freq"));
        if (pinDbm < MinInputPowerDbm || pinDbm > MaxInputPowerDbm) outside.Add(Loc.Get("Project.OutOfRange.Pin"));
        if (temperatureK < MinTemperatureC + 273.15 || temperatureK > MaxTemperatureC + 273.15) outside.Add(Loc.Get("Project.OutOfRange.Temp"));
        return outside.Count == 0 ? "" : Loc.Format("Project.OutOfRange.Suffix", string.Join(Loc.Get("Project.OutOfRange.Sep"), outside));
    }

    [JsonPropertyName("temperature_k")]
    public double TemperatureK { get; set; } = CascadeEngine.DefaultAmbientTempK;

    [JsonPropertyName("required_snr_db")]
    public double RequiredSnrDb { get; set; } = 10.0;

    [JsonPropertyName("iip3_method")]
    public Iip3Method Iip3Method { get; set; } = Iip3Method.CoherentVoltage;

    [JsonPropertyName("enable_limiter_clamping")]
    public bool EnableLimiterClamping { get; set; } = true;

    [JsonPropertyName("enable_compression_propagation")]
    public bool EnableCompressionPropagation { get; set; }

    [JsonPropertyName("follow_s2p_in_cascade")]
    public bool FollowS2pInCascade { get; set; } = true;

    // Persisted System Requirement Targets (used by Sidebar, Monte Carlo, and Engineering Proposal Compliance Matrix)
    [JsonPropertyName("target_min_gain_db")]
    public double? TargetMinGainDb { get; set; } = 15.0;

    [JsonPropertyName("target_max_nf_db")]
    public double? TargetMaxNfDb { get; set; } = 6.5;

    [JsonPropertyName("target_min_op1db_dbm")]
    public double? TargetMinOp1dbDbm { get; set; }

    [JsonPropertyName("target_min_iip3_dbm")]
    public double? TargetMinIip3Dbm { get; set; } = -10.0;

    [JsonPropertyName("target_min_oip3_dbm")]
    public double? TargetMinOip3Dbm { get; set; }

    [JsonPropertyName("target_min_sfdr_db")]
    public double? TargetMinSfdrDb { get; set; }

    [JsonPropertyName("target_max_vswr")]
    public double? TargetMaxVswr { get; set; }

    [JsonPropertyName("target_max_dc_power_w")]
    public double? TargetMaxDcPowerW { get; set; }

    [JsonPropertyName("target_min_pout_dbm")]
    public double? TargetMinPoutDbm { get; set; }

    [JsonPropertyName("target_max_spur_dbc")]
    public double? TargetMaxSpurDbc { get; set; } = -65.0;
    public double? MirrorInterfererDbm { get; set; }
    public double? MirrorWantedSignalDbm { get; set; }
    public double? MirrorAllowedDbc { get; set; }
    public double? MirrorIntrinsicRejectionDb { get; set; }

    public double? RequiredImageFilterRejectionDb()
    {
        if (MirrorAllowedDbc is not double limit || limit > 0
            || MirrorIntrinsicRejectionDb is not double intrinsic || intrinsic < 0)
            return null;
        if (Direction == ChainDirection.Transmit && (!MirrorInterfererDbm.HasValue || !MirrorWantedSignalDbm.HasValue))
        {
            // In TX upconversion, wanted and unwanted sidebands are generated at equal mixer-port level (0 dBc delta).
            double txReq = -limit - intrinsic;
            return double.IsFinite(txReq) ? Math.Max(0, txReq) : null;
        }
        if (MirrorInterfererDbm is not double image || MirrorWantedSignalDbm is not double wanted)
            return null;
        double required = image - wanted - limit - intrinsic;
        return double.IsFinite(required) ? Math.Max(0, required) : null;
    }

    // Proposal Document Metadata
    [JsonPropertyName("doc_number")]
    public string DocNumber { get; set; } = "";

    [JsonPropertyName("doc_revision")]
    public string DocRevision { get; set; } = "V1.0";

    [JsonPropertyName("author")]
    public string Author { get; set; } = "";

    [JsonPropertyName("design_notes")]
    public string DesignNotes { get; set; } = "";

    public SystemConfig Clone()
    {
        var copy = new SystemConfig
        {
            Name = Name,
        Direction = Direction,
        WorkFrequencyStartMhz = WorkFrequencyStartMhz,
        WorkFrequencyStopMhz = WorkFrequencyStopMhz,
        MinInputPowerDbm = MinInputPowerDbm,
        TypicalInputPowerDbm = TypicalInputPowerDbm,
        MaxInputPowerDbm = MaxInputPowerDbm,
        MinTemperatureC = MinTemperatureC,
        MaxTemperatureC = MaxTemperatureC,
        ReferenceImpedanceOhm = ReferenceImpedanceOhm,
        InputPowerDbm = InputPowerDbm,
        CenterFreqMhz = CenterFreqMhz,
        BandwidthMhz = BandwidthMhz,
        TemperatureK = TemperatureK,
        RequiredSnrDb = RequiredSnrDb,
        Iip3Method = Iip3Method,
        EnableLimiterClamping = EnableLimiterClamping,
        EnableCompressionPropagation = EnableCompressionPropagation,
        FollowS2pInCascade = FollowS2pInCascade,
        TargetMinGainDb = TargetMinGainDb,
        TargetMaxNfDb = TargetMaxNfDb,
        TargetMinOp1dbDbm = TargetMinOp1dbDbm,
        TargetMinIip3Dbm = TargetMinIip3Dbm,
        TargetMinOip3Dbm = TargetMinOip3Dbm,
        TargetMinSfdrDb = TargetMinSfdrDb,
        TargetMaxVswr = TargetMaxVswr,
        TargetMaxDcPowerW = TargetMaxDcPowerW,
        TargetMinPoutDbm = TargetMinPoutDbm,
        TargetMaxSpurDbc = TargetMaxSpurDbc,
        MirrorInterfererDbm = MirrorInterfererDbm,
        MirrorWantedSignalDbm = MirrorWantedSignalDbm,
        MirrorAllowedDbc = MirrorAllowedDbc,
        MirrorIntrinsicRejectionDb = MirrorIntrinsicRejectionDb,
        DocNumber = DocNumber,
        DocRevision = DocRevision,
        Author = Author,
        DesignNotes = DesignNotes
        };
        CopyV130FieldsTo(copy);
        return copy;
    }
}

public sealed class PinnedCalloutLine
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    [JsonPropertyName("color_hex")]
    public string ColorHex { get; set; } = "#FF0F172A";

    public PinnedCalloutLine Clone() => new() { Text = Text, ColorHex = ColorHex };
}

public sealed class PinnedCalloutRecord
{
    [JsonPropertyName("chart_key")]
    public string ChartKey { get; set; } = "";

    [JsonPropertyName("chart_mode")]
    public string ChartMode { get; set; } = "";

    [JsonPropertyName("context_key")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string ContextKey { get; set; } = "";

    [JsonPropertyName("norm_x")]
    public double NormX { get; set; }

    [JsonPropertyName("norm_y")]
    public double NormY { get; set; }

    [JsonPropertyName("has_data_coords")]
    public bool HasDataCoords { get; set; }

    [JsonPropertyName("data_x")]
    public double DataX { get; set; }

    [JsonPropertyName("data_y")]
    public double DataY { get; set; }

    [JsonPropertyName("offset_x")]
    public double OffsetX { get; set; }

    [JsonPropertyName("offset_y")]
    public double OffsetY { get; set; }

    [JsonPropertyName("use_right_axis")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseRightAxis { get; set; }

    [JsonPropertyName("axis_unit_sig")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string AxisUnitSig { get; set; } = "";

    [JsonPropertyName("lines")]
    public List<PinnedCalloutLine> Lines { get; set; } = new();

    public PinnedCalloutRecord Clone() => new()
    {
        ChartKey = ChartKey,
        ChartMode = ChartMode,
        ContextKey = ContextKey,
        NormX = NormX,
        NormY = NormY,
        HasDataCoords = HasDataCoords,
        DataX = DataX,
        DataY = DataY,
        OffsetX = OffsetX,
        OffsetY = OffsetY,
        UseRightAxis = UseRightAxis,
        AxisUnitSig = AxisUnitSig,
        Lines = Lines?.Where(l => l != null).Select(l => l.Clone()).ToList() ?? new List<PinnedCalloutLine>()
    };
}

/// <summary>
/// Persisted engineering analysis setup (spur/WhatIF rules, sweep ranges, dual-LO mode, and pinned chart annotations).
/// Personal workspace preferences (theme, units, window size) are intentionally stored locally in user_settings.json.
/// </summary>
public sealed class ProjectAnalysisSettings
{
    [JsonPropertyName("selected_mixer_idx")]
    public int SelectedMixerListIdx { get; set; }

    [JsonPropertyName("spur_max_order")]
    public int SpurMaxOrder { get; set; } = 7;

    [JsonPropertyName("whatif_threshold_dbc")]
    public double WhatIfThresholdDbc { get; set; } = -65.0;

    [JsonPropertyName("whatif_manual_zoom")]
    public bool WhatIfManualZoom { get; set; }

    [JsonPropertyName("whatif_scan_start_mhz")]
    public double? WhatIfScanStartMhz { get; set; }

    [JsonPropertyName("whatif_scan_stop_mhz")]
    public double? WhatIfScanStopMhz { get; set; }

    [JsonPropertyName("spur_manual_range_override")]
    public bool SpurManualRangeOverride { get; set; }

    [JsonPropertyName("spur_rf_start_mhz")]
    public double? SpurRfStartMhz { get; set; }

    [JsonPropertyName("spur_rf_stop_mhz")]
    public double? SpurRfStopMhz { get; set; }

    [JsonPropertyName("spur_if_center_mhz")]
    public double? SpurIfCenterMhz { get; set; }

    [JsonPropertyName("spur_if_bw_mhz")]
    public double? SpurIfBwMhz { get; set; }

    [JsonPropertyName("spur_manual_power_override")]
    public bool SpurManualPowerOverride { get; set; }

    [JsonPropertyName("spur_rf_input_dbm")]
    public double? SpurRfInputDbm { get; set; }

    [JsonPropertyName("spur_lo_drive_dbm")]
    public double? SpurLoDriveDbm { get; set; }

    [JsonPropertyName("spur_pre_rej_db")]
    public double? SpurPreRejDb { get; set; }

    [JsonPropertyName("pin_sweep_start_dbm")]
    public double PinSweepStartDbm { get; set; } = -80.0;

    [JsonPropertyName("pin_sweep_stop_dbm")]
    public double PinSweepStopDbm { get; set; } = 0.0;

    [JsonPropertyName("freq_sweep_start_mhz")]
    public double? FreqSweepStartMhz { get; set; }

    [JsonPropertyName("freq_sweep_stop_mhz")]
    public double? FreqSweepStopMhz { get; set; }

    [JsonPropertyName("agc_max_atten_db")]
    public double AgcMaxAttenDb { get; set; } = 30.0;

    [JsonPropertyName("agc_stage_idx")]
    public int? AgcStageIdx { get; set; }

    [JsonPropertyName("sparam_segment_idx")]
    public int SParamSegmentIdx { get; set; }

    [JsonPropertyName("sparam_sweep_start_mhz")]
    public double? SParamSweepStartMhz { get; set; }

    [JsonPropertyName("sparam_sweep_stop_mhz")]
    public double? SParamSweepStopMhz { get; set; }

    [JsonPropertyName("pn_lo_mode")]
    public string PnLoMode { get; set; } = "Single";

    [JsonPropertyName("pn_selected_lo_idx")]
    public int PnSelectedLoIdx { get; set; }

    [JsonPropertyName("enable_cascaded_images")]
    public bool EnableCascadedImages { get; set; }

    [JsonPropertyName("mc_use_temp_targets")]
    public bool McUseTempTargets { get; set; }

    [JsonPropertyName("pinned_callouts")]
    public List<PinnedCalloutRecord> PinnedCallouts { get; set; } = new();

    [JsonPropertyName("blockers")]
    public List<BlockerSource>? Blockers { get; set; }

    [JsonPropertyName("modulation_evm")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ModulationEvmConfig? ModulationEvm { get; set; }

    public ProjectAnalysisSettings Clone() => new()
    {
        SelectedMixerListIdx = SelectedMixerListIdx,
        SpurMaxOrder = SpurMaxOrder,
        WhatIfThresholdDbc = WhatIfThresholdDbc,
        WhatIfManualZoom = WhatIfManualZoom,
        WhatIfScanStartMhz = WhatIfScanStartMhz,
        WhatIfScanStopMhz = WhatIfScanStopMhz,
        SpurManualRangeOverride = SpurManualRangeOverride,
        SpurRfStartMhz = SpurRfStartMhz,
        SpurRfStopMhz = SpurRfStopMhz,
        SpurIfCenterMhz = SpurIfCenterMhz,
        SpurIfBwMhz = SpurIfBwMhz,
        SpurManualPowerOverride = SpurManualPowerOverride,
        SpurRfInputDbm = SpurRfInputDbm,
        SpurLoDriveDbm = SpurLoDriveDbm,
        SpurPreRejDb = SpurPreRejDb,
        PinSweepStartDbm = PinSweepStartDbm,
        PinSweepStopDbm = PinSweepStopDbm,
        FreqSweepStartMhz = FreqSweepStartMhz,
        FreqSweepStopMhz = FreqSweepStopMhz,
        AgcMaxAttenDb = AgcMaxAttenDb,
        AgcStageIdx = AgcStageIdx,
        SParamSegmentIdx = SParamSegmentIdx,
        SParamSweepStartMhz = SParamSweepStartMhz,
        SParamSweepStopMhz = SParamSweepStopMhz,
        PnLoMode = PnLoMode,
        PnSelectedLoIdx = PnSelectedLoIdx,
        EnableCascadedImages = EnableCascadedImages,
        McUseTempTargets = McUseTempTargets,
        PinnedCallouts = PinnedCallouts?.Where(c => c != null).Select(c => c.Clone()).ToList() ?? new List<PinnedCalloutRecord>(),
        Blockers = Blockers?.Where(b => b != null).Select(b => b.Clone()).ToList(),
        ModulationEvm = ModulationEvm?.Clone()
    };
}

public sealed partial class ChainProject
{
    public const int CurrentSchemaVersion = 2;

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    [JsonPropertyName("config")]
    public SystemConfig Config { get; set; } = new();

    [JsonPropertyName("stages")]
    public List<Stage> Stages { get; set; } = new();

    [JsonPropertyName("states")]
    public List<OperatingState> States { get; set; } = new();

    [JsonPropertyName("active_state")]
    public int ActiveState { get; set; }

    /// <summary>Independent LO phase-noise profiles persisted with the project (index 0 = LO1, index 1 = LO2, ...).</summary>
    [JsonPropertyName("phase_noise_profiles")]
    public List<PhaseNoiseConfig>? PhaseNoiseProfiles { get; set; }

    /// <summary>Monte Carlo configuration persisted with the project.</summary>
    [JsonPropertyName("monte_carlo")]
    public MonteCarloConfig? MonteCarlo { get; set; }

    /// <summary>User-editable freeform RF block diagram persisted with the project.</summary>
    [JsonPropertyName("custom_diagram")]
    public CustomDiagramDocument? CustomDiagram { get; set; }

    /// <summary>Engineering analysis rules, sweep windows, dual-LO selection, and pinned chart callouts.</summary>
    [JsonPropertyName("analysis_settings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProjectAnalysisSettings? AnalysisSettings { get; set; }

    /// <summary>Monotonic high-water mark for generated stage/state IDs so deleted IDs are never recycled across reloads.</summary>
    [JsonPropertyName("next_id_seq")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long NextIdSeq { get; set; }

    public SystemConfig EffectiveConfig(int? stateIdx)
    {
        var cfg = Config.Clone();
        if (stateIdx is int idx && idx >= 0 && idx < States.Count)
        {
            var st = States[idx];
            if (st.InputPowerDbm is double pin && double.IsFinite(pin)) cfg.InputPowerDbm = pin;
            if (st.CenterFreqMhz is double f && double.IsFinite(f)) cfg.CenterFreqMhz = f;
            if (st.BandwidthMhz is double bw && double.IsFinite(bw)) cfg.BandwidthMhz = bw;
            if (st.TemperatureK is double tk && double.IsFinite(tk)) cfg.TemperatureK = tk;
        }
        return cfg;
    }

    public ChainProject Clone()
    {
        var copy = new ChainProject
        {
            SchemaVersion = SchemaVersion,
        Config = Config?.Clone() ?? new SystemConfig(),
        Stages = Stages?.Where(s => s != null).Select(s => s.Clone()).ToList() ?? new List<Stage>(),
        States = States?.Where(s => s != null).Select(s => s.Clone()).ToList() ?? new List<OperatingState>(),
        ActiveState = ActiveState,
        PhaseNoiseProfiles = PhaseNoiseProfiles?.Where(p => p != null).Select(p => p.Clone()).ToList(),
        MonteCarlo = MonteCarlo?.Clone(),
        CustomDiagram = CustomDiagram?.Clone(),
        AnalysisSettings = AnalysisSettings?.Clone(),
        NextIdSeq = NextIdSeq
        };
        CopyV130FieldsTo(copy);
        return copy;
    }
}
