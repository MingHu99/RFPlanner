using RFPlanner.Core.Localization;

namespace RFPlanner.Core.Models;

public sealed class StageResult
{
    public int Index { get; init; }
    public string Id { get; init; } = "";
    public string Group { get; init; } = "";
    public string Name { get; init; } = "";
    public string PartNumber { get; init; } = "";
    public string Vendor { get; init; } = "";
    public StageKind Kind { get; init; }
    public FilterType EffectiveFilterType { get; init; }
    public SplitterType EffectiveSplitterType { get; init; }
    public SwitchType EffectiveSwitchType { get; init; }
    public AttenuatorType EffectiveAttenuatorType { get; init; }
    public double AttenStepDb { get; init; } = 1.0;
    public double? VvaControlVoltageV { get; init; }
    public bool VvaOutOfCurveRange { get; init; }
    public int ActiveSfbChannelIndex { get; init; } = -1;
    public string? ActiveSfbChannelName { get; init; }
    public string? ActiveSfbChannelRange { get; init; }
    public int SfbTotalChannels { get; init; }
    public int SfbEnabledChannels { get; init; }
    public bool SfbOutOfBand { get; init; }
    public bool SfbAllDisabled { get; init; }
    public double? ActiveSfbRejectionDb { get; init; }
    public bool Bypassed { get; init; }
    public double StageGainDb { get; init; }
    public double StageNfDb { get; init; }
    public double? StageOip3Dbm { get; init; }
    public double? StageOip2Dbm { get; init; }
    public double? StageOp1dbDbm { get; init; }
    public double FreqInMhz { get; init; }
    public double FreqOutMhz { get; init; }
    public double? EffectiveLoFreqMhz { get; init; }
    public string? ArchitectureWarning { get; init; }
    public double PinDbm { get; init; }
    public double PoutDbm { get; init; }
    public double PoutLinearDbm { get; init; }
    public bool LimiterClamped { get; init; }
    public double DcPowerW { get; init; }
    public double UnitCost { get; init; }
    public double? BackoffToP1db { get; init; }
    public double CumGainDb { get; init; }
    public double CumNfDb { get; init; }
    public double? CumIip3Dbm { get; init; }
    public double? CumOip3Dbm { get; init; }
    public double? CumIip2Dbm { get; init; }
    public double? CumOip2Dbm { get; init; }
    public double? CumIp1dbDbm { get; init; }
    public double? CumOp1dbDbm { get; init; }
    public double NfContributionPct { get; set; }
    public double NfContributionDb { get; set; }
    public double Iip3ContributionPct { get; set; }
    public LevelStatus Status { get; init; }
    public string? StatusReason { get; init; }
    public StageDataProvenance EffectiveProvenance { get; init; } = StageDataProvenance.Estimated;
    public double TempDriftAppliedGainDb { get; init; }
    public bool UsedFreqParamTable { get; init; }
}

public sealed class PinSweepPoint
{
    public double PinDbm { get; init; }
    public double PoutLinearDbm { get; init; }
    public double PoutCompressedDbm { get; init; }
    public double? Im3OutDbm { get; init; }
    public double NoiseOutDbm { get; init; }
    public double SnrOutDb { get; init; }
    public double? Im3SuppressionDbc { get; init; }
}

public sealed class AgcSweepPoint
{
    public double AttenuationDb { get; init; }
    public double? ControlVoltageV { get; init; }
    public double TotalGainDb { get; init; }
    public double TotalNfDb { get; init; }
    public double? TotalIip3Dbm { get; init; }
    public double? TotalOip3Dbm { get; init; }
    public double? SfdrDb { get; init; }
    public double OutputPowerDbm { get; init; }
    public double SensitivityDbm { get; init; }
    public double? PaePct { get; init; }
}

public sealed class FreqSweepPoint
{
    public int ArchitectureWarningCount { get; init; }
    public bool IsFeasible { get; init; } = true;
    public double FreqMhz { get; init; }
    public double? ActualFreqMhz { get; init; }
    public string? InfeasibleReason { get; init; }
    public double TotalGainDb { get; init; }
    public double TotalNfDb { get; init; }
    public double? TotalIip3Dbm { get; init; }
    public double? TotalOip3Dbm { get; init; }
    public double? SfdrDb { get; init; }
    public double OutputPowerDbm { get; init; }
    public double? PaePct { get; init; }
    public string? ActiveBandSummary { get; init; }
}

public sealed class ChainSummary
{
    public string? ActiveStateId { get; init; }
    public int? ActiveStateIndex { get; init; }
    public string ActiveStateName { get; init; } = AppLanguage.Pick("默认状态", "Default State");
    public ChainDirection Direction { get; init; } = ChainDirection.Receive;
    public double EffectivePinDbm { get; init; }
    public double EffectiveFreqMhz { get; init; }
    public double EffectiveBandwidthMhz { get; init; } = 500.0;
    public double EffectiveTempK { get; init; }
    public double TotalGainDb { get; init; }
    public double TotalNfDb { get; init; }
    public double? TotalIip3Dbm { get; init; }
    public double? TotalOip3Dbm { get; init; }
    public double? TotalIip2Dbm { get; init; }
    public double? TotalOip2Dbm { get; init; }
    public double? TotalIp1dbDbm { get; init; }
    public double? TotalOp1dbDbm { get; init; }
    public double OutputPowerDbm { get; init; }
    public double InputNoiseFloorDbm { get; init; }
    public double OutputNoiseFloorDbm { get; init; }
    public double OutputNoiseDensityDbmHz { get; init; }
    public double MdsDbm { get; init; }
    public double SensitivityDbm { get; init; }
    public double SnrOutDb { get; init; }
    public double? SfdrDb { get; init; }
    public double? Sfdr2Db { get; init; }
    public double FinalFreqMhz { get; init; }
    public double TotalDcPowerW { get; init; }
    public double TotalBomCost { get; init; }
    public double? PaePct { get; init; }
    public int WarningCount { get; init; }
    public int ArchitectureWarningCount { get; init; }
    public bool HasIncompleteOip3Data { get; init; }
    public List<string> MissingOip3StageIds { get; init; } = new();
    public bool HasIncompleteOip2Data { get; init; }
    public List<string> MissingOip2StageIds { get; init; } = new();
    public bool HasIncompleteOp1dbData { get; init; }
    public List<string> MissingOp1dbStageIds { get; init; } = new();
    public int MeasuredOrDatasheetCount { get; init; }
    public int EstimatedCount { get; init; }
    public int PlaceholderCount { get; init; }
    public double MaturityPct { get; init; }
}

public enum SpecMetric { Gain, GainMax, GainFlatness, NoiseFigure, Compression, Iip3, Oip3, Pout, Vswr, Spur, Sfdr, DcPower }

public sealed class SpecCheckItem
{
    public SpecMetric Metric { get; init; }
    public bool MissingData { get; init; }
    public string Name { get; init; } = "";
    public string RequirementText { get; init; } = "";
    public string ActualText { get; init; } = "";
    public string MarginText { get; init; } = "";
    public bool Passed { get; init; }
}

public sealed class EvaluationResult
{
    public List<StageResult> Stages { get; init; } = new();
    public ChainSummary Summary { get; init; } = new();
}

public sealed class BriefBlock
{
    public string GroupName { get; init; } = "";
    public int StageCount { get; init; }
    public List<string> StageNames { get; init; } = new();
    public double BlockGainDb { get; init; }
    public double BlockNfDb { get; init; }
    public double FreqInMhz { get; init; }
    public double FreqOutMhz { get; init; }
    public double PoutDbm { get; init; }
    public bool HasMixer { get; init; }
    public bool HasWarning { get; init; }
}
