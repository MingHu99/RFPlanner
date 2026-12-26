using RFPlanner.Core.Localization;

namespace RFPlanner.Core.Models;

public enum StageKind
{
    Limiter,
    Filter,
    SwitchFilterBank,
    Amplifier,
    Equalizer,
    Attenuator,
    Switch,
    Splitter,
    Coupler,
    Mixer,
    Cable
}

public static class StageKindExtensions
{
    public static string ShortLabel(this StageKind kind) => kind switch
    {
        StageKind.Limiter => "LIM",
        StageKind.Filter => "FLT",
        StageKind.SwitchFilterBank => "SFB",
        StageKind.Amplifier => "AMP",
        StageKind.Equalizer => "EQ",
        StageKind.Attenuator => "ATT",
        StageKind.Switch => "SW",
        StageKind.Splitter => "DIV",
        StageKind.Coupler => "CPL",
        StageKind.Mixer => "MIX",
        StageKind.Cable => "CBL",
        _ => "RF"
    };

    public static string DisplayName(this StageKind kind) => kind switch
    {
        StageKind.Limiter => Loc.Get("Kind.Limiter"),
        StageKind.Filter => Loc.Get("Kind.Filter"),
        StageKind.SwitchFilterBank => Loc.Get("Kind.SwitchFilterBank"),
        StageKind.Amplifier => Loc.Get("Kind.Amplifier"),
        StageKind.Equalizer => Loc.Get("Kind.Equalizer"),
        StageKind.Attenuator => Loc.Get("Kind.Attenuator"),
        StageKind.Switch => Loc.Get("Kind.Switch"),
        StageKind.Splitter => Loc.Get("Kind.Splitter"),
        StageKind.Coupler => Loc.Get("Kind.Coupler"),
        StageKind.Mixer => Loc.Get("Kind.Mixer"),
        StageKind.Cable => Loc.Get("Kind.Cable"),
        _ => Loc.Get("Kind.Generic")
    };

    public static bool IsPassive(this StageKind kind) => kind is
        StageKind.Filter or StageKind.SwitchFilterBank or StageKind.Equalizer or StageKind.Attenuator or
        StageKind.Switch or StageKind.Splitter or StageKind.Coupler or StageKind.Cable or StageKind.Limiter;
}

public enum FilterType
{
    BandPass,
    LowPass,
    HighPass,
    BandStop
}

public static class FilterTypeExtensions
{
    public static string ShortLabel(this FilterType ft) => ft switch
    {
        FilterType.LowPass => "LPF",
        FilterType.HighPass => "HPF",
        FilterType.BandPass => "BPF",
        FilterType.BandStop => "BSF",
        _ => "BPF"
    };

    public static string DisplayName(this FilterType ft) => ft switch
    {
        FilterType.LowPass => Loc.Get("FilterType.LowPass"),
        FilterType.HighPass => Loc.Get("FilterType.HighPass"),
        FilterType.BandPass => Loc.Get("FilterType.BandPass"),
        FilterType.BandStop => Loc.Get("FilterType.BandStop"),
        _ => Loc.Get("FilterType.BandPass")
    };

    public static FilterType? InferFromText(string? name, string? partNumber)
    {
        string text = $"{name} {partNumber}";
        if (text.Contains("低通", StringComparison.OrdinalIgnoreCase)
            || text.Contains("LPF", StringComparison.OrdinalIgnoreCase)
            || text.Contains("LOWPASS", StringComparison.OrdinalIgnoreCase)
            || text.Contains("LOW-PASS", StringComparison.OrdinalIgnoreCase))
            return FilterType.LowPass;
        if (text.Contains("高通", StringComparison.OrdinalIgnoreCase)
            || text.Contains("HPF", StringComparison.OrdinalIgnoreCase)
            || text.Contains("HIGHPASS", StringComparison.OrdinalIgnoreCase)
            || text.Contains("HIGH-PASS", StringComparison.OrdinalIgnoreCase))
            return FilterType.HighPass;
        if (text.Contains("带阻", StringComparison.OrdinalIgnoreCase)
            || text.Contains("陷波", StringComparison.OrdinalIgnoreCase)
            || text.Contains("BSF", StringComparison.OrdinalIgnoreCase)
            || text.Contains("BRF", StringComparison.OrdinalIgnoreCase)
            || text.Contains("NOTCH", StringComparison.OrdinalIgnoreCase)
            || text.Contains("BANDSTOP", StringComparison.OrdinalIgnoreCase))
            return FilterType.BandStop;
        if (text.Contains("带通", StringComparison.OrdinalIgnoreCase)
            || text.Contains("BPF", StringComparison.OrdinalIgnoreCase)
            || text.Contains("BANDPASS", StringComparison.OrdinalIgnoreCase)
            || text.Contains("SAW", StringComparison.OrdinalIgnoreCase))
            return FilterType.BandPass;
        return null;
    }
}

public enum SplitterType
{
    Way2,
    Way3,
    Way4,
    Way8
}

public static class SplitterTypeExtensions
{
    public static string ShortLabel(this SplitterType st) => st switch
    {
        SplitterType.Way2 => "1:2",
        SplitterType.Way3 => "1:3",
        SplitterType.Way4 => "1:4",
        SplitterType.Way8 => "1:8",
        _ => "1:2"
    };

    public static string DisplayName(this SplitterType st) => st switch
    {
        SplitterType.Way2 => Loc.Get("Splitter.Way2"),
        SplitterType.Way3 => Loc.Get("Splitter.Way3"),
        SplitterType.Way4 => Loc.Get("Splitter.Way4"),
        SplitterType.Way8 => Loc.Get("Splitter.Way8"),
        _ => Loc.Get("Splitter.Way2")
    };

    public static double TypicalLossDb(this SplitterType st) => st switch
    {
        SplitterType.Way2 => -3.5,
        SplitterType.Way3 => -5.4,
        SplitterType.Way4 => -6.8,
        SplitterType.Way8 => -10.2,
        _ => -3.5
    };

    public static SplitterType? InferFromText(string? name, string? partNumber)
    {
        string t = $"{name} {partNumber}";
        if (t.Contains("1分8", StringComparison.OrdinalIgnoreCase) || t.Contains("一分八", StringComparison.OrdinalIgnoreCase) || t.Contains("1X8", StringComparison.OrdinalIgnoreCase) || t.Contains("1:8", StringComparison.OrdinalIgnoreCase))
            return SplitterType.Way8;
        if (t.Contains("1分4", StringComparison.OrdinalIgnoreCase) || t.Contains("一分四", StringComparison.OrdinalIgnoreCase) || t.Contains("1X4", StringComparison.OrdinalIgnoreCase) || t.Contains("1:4", StringComparison.OrdinalIgnoreCase) || t.Contains("EP4", StringComparison.OrdinalIgnoreCase))
            return SplitterType.Way4;
        if (t.Contains("1分3", StringComparison.OrdinalIgnoreCase) || t.Contains("一分三", StringComparison.OrdinalIgnoreCase) || t.Contains("1X3", StringComparison.OrdinalIgnoreCase) || t.Contains("1:3", StringComparison.OrdinalIgnoreCase))
            return SplitterType.Way3;
        if (t.Contains("1分2", StringComparison.OrdinalIgnoreCase) || t.Contains("一分二", StringComparison.OrdinalIgnoreCase) || t.Contains("1X2", StringComparison.OrdinalIgnoreCase) || t.Contains("1:2", StringComparison.OrdinalIgnoreCase) || t.Contains("EP2", StringComparison.OrdinalIgnoreCase))
            return SplitterType.Way2;
        return null;
    }
}

public enum SwitchType
{
    Spst,
    Spdt,
    Sp4t,
    Sp6t
}

public static class SwitchTypeExtensions
{
    public static string ShortLabel(this SwitchType sw) => sw switch
    {
        SwitchType.Spst => "SPST",
        SwitchType.Spdt => "SPDT",
        SwitchType.Sp4t => "SP4T",
        SwitchType.Sp6t => "SP6T",
        _ => "SPDT"
    };

    public static string DisplayName(this SwitchType sw) => sw switch
    {
        SwitchType.Spst => Loc.Get("Switch.Spst"),
        SwitchType.Spdt => Loc.Get("Switch.Spdt"),
        SwitchType.Sp4t => Loc.Get("Switch.Sp4t"),
        SwitchType.Sp6t => Loc.Get("Switch.Sp6t"),
        _ => Loc.Get("Switch.Spdt")
    };

    public static double TypicalLossDb(this SwitchType sw) => sw switch
    {
        SwitchType.Spst => -1.2,
        SwitchType.Spdt => -1.6,
        SwitchType.Sp4t => -2.4,
        SwitchType.Sp6t => -3.0,
        _ => -1.6
    };

    public static SwitchType? InferFromText(string? name, string? partNumber)
    {
        string t = $"{name} {partNumber}";
        if (t.Contains("SPST", StringComparison.OrdinalIgnoreCase) || t.Contains("单刀单掷", StringComparison.OrdinalIgnoreCase))
            return SwitchType.Spst;
        if (t.Contains("SP6T", StringComparison.OrdinalIgnoreCase) || t.Contains("单刀六掷", StringComparison.OrdinalIgnoreCase))
            return SwitchType.Sp6t;
        if (t.Contains("SP4T", StringComparison.OrdinalIgnoreCase) || t.Contains("单刀四掷", StringComparison.OrdinalIgnoreCase) || t.Contains("5044", StringComparison.OrdinalIgnoreCase) || t.Contains("四选一", StringComparison.OrdinalIgnoreCase))
            return SwitchType.Sp4t;
        if (t.Contains("SPDT", StringComparison.OrdinalIgnoreCase) || t.Contains("单刀双掷", StringComparison.OrdinalIgnoreCase) || t.Contains("5020", StringComparison.OrdinalIgnoreCase))
            return SwitchType.Spdt;
        return null;
    }
}

public enum AttenuatorType
{
    Dsa,
    Vva,
    Fixed
}

public static class AttenuatorTypeExtensions
{
    public static string ShortLabel(this AttenuatorType at) => at switch
    {
        AttenuatorType.Dsa => "DSA",
        AttenuatorType.Vva => "VVA",
        AttenuatorType.Fixed => "ATT",
        _ => "DSA"
    };

    public static string DisplayName(this AttenuatorType at) => at switch
    {
        AttenuatorType.Dsa => Loc.Get("Atten.Dsa"),
        AttenuatorType.Vva => Loc.Get("Atten.Vva"),
        AttenuatorType.Fixed => Loc.Get("Atten.Fixed"),
        _ => Loc.Get("Atten.Dsa")
    };

    public static bool IsTunable(this AttenuatorType at) =>
        at is AttenuatorType.Dsa or AttenuatorType.Vva;

    public static AttenuatorType? InferFromText(string? name, string? partNumber)
    {
        string t = $"{name} {partNumber}";
        if (t.Contains("固定", StringComparison.OrdinalIgnoreCase)
            || t.Contains("定值", StringComparison.OrdinalIgnoreCase)
            || t.Contains("匹配衰减", StringComparison.OrdinalIgnoreCase)
            || t.Contains("GAT-", StringComparison.OrdinalIgnoreCase)
            || t.Contains("VAT-", StringComparison.OrdinalIgnoreCase)
            || t.Contains("FIXED", StringComparison.OrdinalIgnoreCase)
            || t.Contains("PAD", StringComparison.OrdinalIgnoreCase))
            return AttenuatorType.Fixed;
        if (t.Contains("压控", StringComparison.OrdinalIgnoreCase)
            || t.Contains("电调", StringComparison.OrdinalIgnoreCase)
            || t.Contains("VVA", StringComparison.OrdinalIgnoreCase)
            || t.Contains("HMC346", StringComparison.OrdinalIgnoreCase)
            || t.Contains("HMC712", StringComparison.OrdinalIgnoreCase))
            return AttenuatorType.Vva;
        if (t.Contains("数控", StringComparison.OrdinalIgnoreCase)
            || t.Contains("步进", StringComparison.OrdinalIgnoreCase)
            || t.Contains("DSA", StringComparison.OrdinalIgnoreCase)
            || t.Contains("HMC1119", StringComparison.OrdinalIgnoreCase)
            || t.Contains("HMC624", StringComparison.OrdinalIgnoreCase)
            || t.Contains("PE43", StringComparison.OrdinalIgnoreCase))
            return AttenuatorType.Dsa;
        return null;
    }
}

public enum MixerMode
{
    HighSideDown,
    LowSideDown,
    UpConvert,
    UpConvertDiff
}

public static class MixerModeExtensions
{
    public static bool IsUpConversion(this MixerMode mode) =>
        mode is MixerMode.UpConvert or MixerMode.UpConvertDiff;

    public static string Label(this MixerMode mode) => mode switch
    {
        MixerMode.HighSideDown => Loc.Get("MixerMode.HighSideDown"),
        MixerMode.LowSideDown => Loc.Get("MixerMode.LowSideDown"),
        MixerMode.UpConvert => Loc.Get("MixerMode.UpConvert"),
        MixerMode.UpConvertDiff => Loc.Get("MixerMode.UpConvertDiff"),
        _ => mode.ToString()
    };
}

public enum MixerNfMode
{
    Ssb,
    DsbToSsb
}

public static class MixerNfModeExtensions
{
    public static string Label(this MixerNfMode mode) => mode switch
    {
        MixerNfMode.Ssb => Loc.Get("MixerNf.Ssb"),
        MixerNfMode.DsbToSsb => Loc.Get("MixerNf.DsbToSsb"),
        _ => mode.ToString()
    };
}

public enum Iip3Method
{
    CoherentVoltage,
    NonCoherentPower
}

public static class Iip3MethodExtensions
{
    public static string Label(this Iip3Method method) => method switch
    {
        Iip3Method.CoherentVoltage => Loc.Get("Iip3Method.Coherent"),
        Iip3Method.NonCoherentPower => Loc.Get("Iip3Method.Rss"),
        _ => method.ToString()
    };
}

public enum LevelStatus
{
    Normal,
    NearCompression,
    Overloaded
}

public enum ChainDirection
{
    Receive,
    Transmit
}

public static class ChainDirectionExtensions
{
    public static string Label(this ChainDirection dir) => dir switch
    {
        ChainDirection.Transmit => Loc.Get("Direction.Transmit"),
        _ => Loc.Get("Direction.Receive")
    };
}
