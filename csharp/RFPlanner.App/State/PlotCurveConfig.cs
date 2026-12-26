using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;

namespace RFPlanner.App.State;

public enum PlotUnitKind
{
    Power,        // dBm, dBW, dBμV, mW, Vpp, Vrms
    LogPower,     // dBm, dBW, dBμV
    Gain,         // dB, V/V, W/W
    NoiseFigure,  // dB, K, F
    SParamMag,    // dB, |S|
    GroupDelay,   // ns, ps
    FixedDb,      // dB
    FixedVswr,    // :1
    Dimensionless // —
}

/// <summary>
/// Configurable curve row (AWR RF Planner / VSS RF Budget style):
/// toggle visibility independently and select its engineering unit per row.
/// </summary>
public sealed class PlotCurveOption
{
    private readonly string _displayName = "";
    private readonly string? _tooltip;

    public string Key { get; init; } = "";
    public string? DisplayNameKey { get; init; }
    public string DisplayName
    {
        get => !string.IsNullOrEmpty(DisplayNameKey) ? Loc.Get(DisplayNameKey) : _displayName;
        init => _displayName = value;
    }
    public Color Color { get; init; } = Color.FromRgb(0x02, 0x84, 0xC7);
    public bool Dashed { get; init; }
    public ChartLineStyle LineStyle { get; init; } = ChartLineStyle.Solid;
    public ChartMarkerShape Marker { get; init; } = ChartMarkerShape.Circle;
    public bool FillArea { get; init; }
    public bool ShowValues { get; init; } = true;
    public double StrokeWidth { get; init; } = 2.2;
    public PlotUnitKind UnitKind { get; init; }
    public bool Enabled { get; set; }
    public int UnitIndex { get; set; }
    public string? TooltipKey { get; init; }
    public string? Tooltip
    {
        get => !string.IsNullOrEmpty(TooltipKey) ? Loc.Get(TooltipKey) : _tooltip;
        init => _tooltip = value;
    }

    public ChartLineStyle EffectiveLineStyle =>
        LineStyle != ChartLineStyle.Solid ? LineStyle : (Dashed ? ChartLineStyle.Dash : ChartLineStyle.Solid);

    public IReadOnlyList<string> UnitLabels => UnitKind switch
    {
        PlotUnitKind.Power => ["dBm", "dBW", "dBμV", "mW", "Vpp", "Vrms"],
        PlotUnitKind.LogPower => ["dBm", "dBW", "dBμV"],
        PlotUnitKind.Gain => ["dB", "V/V", "W/W"],
        PlotUnitKind.NoiseFigure => ["dB", "K", "F"],
        PlotUnitKind.SParamMag => ["dB", "|S|"],
        PlotUnitKind.GroupDelay => ["ns", "ps"],
        PlotUnitKind.FixedDb => ["dB"],
        PlotUnitKind.FixedVswr => [":1"],
        _ => [Loc.Get("PlotCurve.Unitless")]
    };

    public string ActiveUnitLabel
    {
        get
        {
            var labels = UnitLabels;
            int idx = Math.Clamp(UnitIndex, 0, labels.Count - 1);
            return labels[idx];
        }
    }

    public string ChartUnitLabel => UnitKind == PlotUnitKind.Dimensionless ? "" : ActiveUnitLabel;

    public bool IsAdaptivePrecision => UnitKind switch
    {
        PlotUnitKind.Power => PowerUnit.IsLinear(),
        PlotUnitKind.Gain => GainUnit.IsLinear(),
        PlotUnitKind.NoiseFigure => NfUnit.IsLinear(),
        PlotUnitKind.SParamMag => SParamUnit.IsLinear(),
        PlotUnitKind.GroupDelay => GdUnit == GroupDelayUnit.Ps,
        PlotUnitKind.Dimensionless => true,
        _ => false
    };

    public PowerPlotUnit PowerUnit =>
        (PowerPlotUnit)Math.Clamp(UnitIndex, 0, UnitKind == PlotUnitKind.LogPower ? 2 : 5);

    public GainPlotUnit GainUnit => (GainPlotUnit)Math.Clamp(UnitIndex, 0, 2);
    public NfPlotUnit NfUnit => (NfPlotUnit)Math.Clamp(UnitIndex, 0, 2);
    public SParamMagUnit SParamUnit => (SParamMagUnit)Math.Clamp(UnitIndex, 0, 1);
    public GroupDelayUnit GdUnit => (GroupDelayUnit)Math.Clamp(UnitIndex, 0, 1);
}

public readonly record struct PlotAxisAssignment(
    string LeftUnit,
    string? RightUnit,
    Dictionary<string, bool> UseRightByKey,
    int DistinctUnitCount)
{
    public bool IsDualAxis => !string.IsNullOrEmpty(RightUnit) || UseRightByKey.Values.Any(v => v);
}

/// <summary>
/// Automatically maps checked curves to Left / Right Y-axes by unit so curves sharing the same
/// physical unit always compare on a common scale while mismatched units cleanly split across dual Y-axes.
/// </summary>
public static class PlotAxisResolver
{
    public static PlotAxisAssignment AssignAxes(IEnumerable<PlotCurveOption> options, IReadOnlySet<string>? keysWithData = null)
    {
        var enabled = options
            .Where(o => o.Enabled && (keysWithData == null || keysWithData.Contains(o.Key)))
            .ToList();
        var map = new Dictionary<string, bool>(enabled.Count);
        if (enabled.Count == 0)
            return new PlotAxisAssignment("", null, map, 0);

        string leftKey = enabled[0].ActiveUnitLabel;
        string leftChartUnit = enabled[0].ChartUnitLabel;
        var rightKeys = new List<string>();
        var rightChartUnits = new List<string>();

        foreach (var opt in enabled)
        {
            string uKey = opt.ActiveUnitLabel;
            if (uKey == leftKey)
            {
                map[opt.Key] = false;
            }
            else
            {
                map[opt.Key] = true;
                if (!rightKeys.Contains(uKey))
                {
                    rightKeys.Add(uKey);
                    rightChartUnits.Add(string.IsNullOrEmpty(opt.ChartUnitLabel) ? uKey : opt.ChartUnitLabel);
                }
            }
        }

        string? rightUnit = rightChartUnits.Count > 0 ? string.Join(" / ", rightChartUnits) : null;
        return new PlotAxisAssignment(leftChartUnit, rightUnit, map, 1 + rightKeys.Count);
    }

    /// <summary>
    /// Enforces a crisp 2-axis physical unit ceiling (Left Y + Right Y): if activating or re-unitizing
    /// <paramref name="changed"/> would introduce a 3rd incompatible physical unit, preserves the
    /// primary Left-axis unit group and cleanly replaces the displaced Right-axis unit group so curves
    /// with wildly different scales (e.g. :1 VSWR vs ns Group Delay vs dB) are never squashed flat.
    /// </summary>
    public static void EnforceTwoAxisLimit(IReadOnlyList<PlotCurveOption> options, PlotCurveOption changed)
    {
        if (!changed.Enabled) return;
        string newUnit = changed.ActiveUnitLabel;
        var otherUnits = new List<string>();
        foreach (var opt in options)
        {
            if (ReferenceEquals(opt, changed) || !opt.Enabled) continue;
            string u = opt.ActiveUnitLabel;
            if (!otherUnits.Contains(u))
                otherUnits.Add(u);
        }

        if (otherUnits.Count < 2 || otherUnits.Contains(newUnit))
            return;

        // Keep primary Left-axis unit group (otherUnits[0]) + newly requested unit; step off displaced Right-axis unit(s)
        string keepLeft = otherUnits[0];
        foreach (var opt in options)
        {
            if (ReferenceEquals(opt, changed) || !opt.Enabled) continue;
            if (opt.ActiveUnitLabel != keepLeft && opt.ActiveUnitLabel != newUnit)
                opt.Enabled = false;
        }
    }

    public static List<PlotCurveOption> CreateDefaultCascadeCurves() =>
    [
        new() { Key = "pout", DisplayNameKey = "Curve.Pout.Name", Color = Color.FromRgb(0x02, 0x84, 0xC7), LineStyle = ChartLineStyle.Solid, Marker = ChartMarkerShape.Circle, FillArea = true, ShowValues = true, StrokeWidth = 2.4, UnitKind = PlotUnitKind.Power, Enabled = true, TooltipKey = "Curve.Pout.Tip" },
        new() { Key = "cum_op1", DisplayNameKey = "Curve.CumOp1.Name", Color = Color.FromRgb(0xD9, 0x77, 0x06), LineStyle = ChartLineStyle.Dash, Marker = ChartMarkerShape.Diamond, ShowValues = true, StrokeWidth = 2.0, UnitKind = PlotUnitKind.Power, Enabled = true, TooltipKey = "Curve.CumOp1.Tip" },
        new() { Key = "cum_gain", DisplayNameKey = "Curve.CumGain.Name", Color = Color.FromRgb(0x7C, 0x3A, 0xED), LineStyle = ChartLineStyle.Solid, Marker = ChartMarkerShape.Square, ShowValues = true, StrokeWidth = 2.2, UnitKind = PlotUnitKind.Gain, Enabled = false, TooltipKey = "Curve.CumGain.Tip" },
        new() { Key = "cum_nf", DisplayNameKey = "Curve.CumNf.Name", Color = Color.FromRgb(0x05, 0x96, 0x69), LineStyle = ChartLineStyle.DashDot, Marker = ChartMarkerShape.TriangleUp, ShowValues = true, StrokeWidth = 2.2, UnitKind = PlotUnitKind.NoiseFigure, Enabled = false, TooltipKey = "Curve.CumNf.Tip" },
        new() { Key = "cum_oip3", DisplayNameKey = "Curve.CumOip3.Name", Color = Color.FromRgb(0x43, 0x38, 0xCA), LineStyle = ChartLineStyle.Solid, Marker = ChartMarkerShape.Diamond, ShowValues = true, StrokeWidth = 2.1, UnitKind = PlotUnitKind.LogPower, Enabled = false, TooltipKey = "Curve.CumOip3.Tip" },
        new() { Key = "cum_iip3", DisplayNameKey = "Curve.CumIip3.Name", Color = Color.FromRgb(0xE1, 0x1D, 0x48), LineStyle = ChartLineStyle.Dash, Marker = ChartMarkerShape.Square, ShowValues = true, StrokeWidth = 2.0, UnitKind = PlotUnitKind.LogPower, Enabled = false, TooltipKey = "Curve.CumIip3.Tip" },
        new() { Key = "noise_out", DisplayNameKey = "Curve.NoiseOut.Name", Color = Color.FromRgb(0x64, 0x74, 0x8B), LineStyle = ChartLineStyle.Dot, Marker = ChartMarkerShape.Square, ShowValues = false, StrokeWidth = 2.0, UnitKind = PlotUnitKind.Power, Enabled = false, TooltipKey = "Curve.NoiseOut.Tip" }
    ];

    public static List<PlotCurveOption> CreateDefaultPinSweepCurves() =>
    [
        new() { Key = "pout_comp", DisplayNameKey = "Curve.PoutComp.Name", Color = Color.FromRgb(0x02, 0x84, 0xC7), LineStyle = ChartLineStyle.Solid, Marker = ChartMarkerShape.Circle, ShowValues = true, StrokeWidth = 2.5, UnitKind = PlotUnitKind.Power, Enabled = true, TooltipKey = "Curve.PoutComp.Tip" },
        new() { Key = "pout_lin", DisplayNameKey = "Curve.PoutLin.Name", Color = Color.FromRgb(0x94, 0xA3, 0xB8), LineStyle = ChartLineStyle.Dot, Marker = ChartMarkerShape.None, ShowValues = false, StrokeWidth = 1.7, UnitKind = PlotUnitKind.Power, Enabled = true, TooltipKey = "Curve.PoutLin.Tip" },
        new() { Key = "im3_out", DisplayNameKey = "Curve.Im3Out.Name", Color = Color.FromRgb(0xDC, 0x26, 0x26), LineStyle = ChartLineStyle.Dash, Marker = ChartMarkerShape.TriangleUp, ShowValues = false, StrokeWidth = 2.0, UnitKind = PlotUnitKind.Power, Enabled = true, TooltipKey = "Curve.Im3Out.Tip" },
        new() { Key = "noise_out", DisplayNameKey = "Curve.NoiseOut.Name", Color = Color.FromRgb(0x05, 0x96, 0x69), LineStyle = ChartLineStyle.DashDot, Marker = ChartMarkerShape.Square, ShowValues = false, StrokeWidth = 1.9, UnitKind = PlotUnitKind.Power, Enabled = true, TooltipKey = "Curve.SysNoiseOut.Tip" },
        new() { Key = "snr_out", DisplayNameKey = "Curve.SnrOut.Name", Color = Color.FromRgb(0x7C, 0x3A, 0xED), LineStyle = ChartLineStyle.Solid, Marker = ChartMarkerShape.Diamond, ShowValues = false, StrokeWidth = 2.0, UnitKind = PlotUnitKind.FixedDb, Enabled = false, TooltipKey = "Curve.SnrOut.Tip" }
    ];

    public static List<PlotCurveOption> CreateDefaultFreqSweepCurves() =>
    [
        new() { Key = "gain", DisplayNameKey = "Curve.TotalGain.Name", Color = Color.FromRgb(0x02, 0x84, 0xC7), LineStyle = ChartLineStyle.Solid, Marker = ChartMarkerShape.Circle, ShowValues = true, StrokeWidth = 2.4, UnitKind = PlotUnitKind.Gain, Enabled = true, TooltipKey = "Curve.FreqGain.Tip" },
        new() { Key = "nf", DisplayNameKey = "Curve.CascadeNf.Name", Color = Color.FromRgb(0x05, 0x96, 0x69), LineStyle = ChartLineStyle.DashDot, Marker = ChartMarkerShape.TriangleUp, ShowValues = true, StrokeWidth = 2.2, UnitKind = PlotUnitKind.NoiseFigure, Enabled = true, TooltipKey = "Curve.FreqNf.Tip" },
        new() { Key = "iip3", DisplayNameKey = "Curve.SysIip3.Name", Color = Color.FromRgb(0xD9, 0x77, 0x06), LineStyle = ChartLineStyle.Dash, Marker = ChartMarkerShape.Diamond, ShowValues = false, StrokeWidth = 2.1, UnitKind = PlotUnitKind.LogPower, Enabled = true, TooltipKey = "Curve.FreqIip3.Tip" },
        new() { Key = "oip3", DisplayNameKey = "Curve.SysOip3.Name", Color = Color.FromRgb(0x43, 0x38, 0xCA), LineStyle = ChartLineStyle.Dash, Marker = ChartMarkerShape.Diamond, ShowValues = false, StrokeWidth = 2.1, UnitKind = PlotUnitKind.LogPower, Enabled = false, TooltipKey = "Curve.FreqOip3.Tip" },
        new() { Key = "pout", DisplayNameKey = "Curve.Pout.Name", Color = Color.FromRgb(0x7C, 0x3A, 0xED), LineStyle = ChartLineStyle.Dot, Marker = ChartMarkerShape.Square, ShowValues = false, StrokeWidth = 2.1, UnitKind = PlotUnitKind.Power, Enabled = false, TooltipKey = "Curve.FreqPout.Tip" }
    ];

    public static List<PlotCurveOption> CreateDefaultAgcSweepCurves() =>
    [
        new() { Key = "gain", DisplayNameKey = "Curve.TotalGain.Name", Color = Color.FromRgb(0x02, 0x84, 0xC7), LineStyle = ChartLineStyle.Solid, Marker = ChartMarkerShape.Circle, ShowValues = true, StrokeWidth = 2.4, UnitKind = PlotUnitKind.Gain, Enabled = true, TooltipKey = "Curve.AgcGain.Tip" },
        new() { Key = "nf", DisplayNameKey = "Curve.CascadeNf.Name", Color = Color.FromRgb(0x05, 0x96, 0x69), LineStyle = ChartLineStyle.DashDot, Marker = ChartMarkerShape.TriangleUp, ShowValues = true, StrokeWidth = 2.2, UnitKind = PlotUnitKind.NoiseFigure, Enabled = true, TooltipKey = "Curve.AgcNf.Tip" },
        new() { Key = "iip3", DisplayNameKey = "Curve.SysIip3.Name", Color = Color.FromRgb(0xD9, 0x77, 0x06), LineStyle = ChartLineStyle.Dash, Marker = ChartMarkerShape.Diamond, ShowValues = false, StrokeWidth = 2.2, UnitKind = PlotUnitKind.LogPower, Enabled = true, TooltipKey = "Curve.AgcIip3.Tip" },
        new() { Key = "oip3", DisplayNameKey = "Curve.SysOip3.Name", Color = Color.FromRgb(0x43, 0x38, 0xCA), LineStyle = ChartLineStyle.Dash, Marker = ChartMarkerShape.Diamond, ShowValues = false, StrokeWidth = 2.1, UnitKind = PlotUnitKind.LogPower, Enabled = false, TooltipKey = "Curve.AgcOip3.Tip" },
        new() { Key = "sfdr", DisplayNameKey = "Curve.Sfdr.Name", Color = Color.FromRgb(0x7C, 0x3A, 0xED), LineStyle = ChartLineStyle.Solid, Marker = ChartMarkerShape.Square, ShowValues = false, StrokeWidth = 2.0, UnitKind = PlotUnitKind.FixedDb, Enabled = false, TooltipKey = "Curve.AgcSfdr.Tip" },
        new() { Key = "pout", DisplayNameKey = "Curve.Pout.Name", Color = Color.FromRgb(0xDB, 0x27, 0x77), LineStyle = ChartLineStyle.Dot, Marker = ChartMarkerShape.TriangleDown, ShowValues = false, StrokeWidth = 2.0, UnitKind = PlotUnitKind.Power, Enabled = false, TooltipKey = "Curve.AgcPout.Tip" }
    ];

    public static List<PlotCurveOption> CreateDefaultSParamCurves() =>
    [
        new() { Key = "s21", DisplayNameKey = "Curve.S21.Name", Color = Color.FromRgb(0x02, 0x84, 0xC7), LineStyle = ChartLineStyle.Solid, Marker = ChartMarkerShape.Circle, FillArea = true, ShowValues = false, StrokeWidth = 2.3, UnitKind = PlotUnitKind.SParamMag, Enabled = true, TooltipKey = "Curve.S21.Tip" },
        new() { Key = "s11", DisplayNameKey = "Curve.S11.Name", Color = Color.FromRgb(0xDC, 0x26, 0x26), LineStyle = ChartLineStyle.Dash, Marker = ChartMarkerShape.Square, ShowValues = false, StrokeWidth = 2.0, UnitKind = PlotUnitKind.SParamMag, Enabled = true, TooltipKey = "Curve.S11.Tip" },
        new() { Key = "s22", DisplayNameKey = "Curve.S22.Name", Color = Color.FromRgb(0xD9, 0x77, 0x06), LineStyle = ChartLineStyle.Dot, Marker = ChartMarkerShape.Diamond, ShowValues = false, StrokeWidth = 2.0, UnitKind = PlotUnitKind.SParamMag, Enabled = false, TooltipKey = "Curve.S22.Tip" },
        new() { Key = "vswr_in", DisplayNameKey = "Curve.VswrIn.Name", Color = Color.FromRgb(0x43, 0x38, 0xCA), LineStyle = ChartLineStyle.Solid, Marker = ChartMarkerShape.TriangleUp, ShowValues = false, StrokeWidth = 2.0, UnitKind = PlotUnitKind.FixedVswr, Enabled = false, TooltipKey = "Curve.VswrIn.Tip" },
        new() { Key = "vswr_out", DisplayNameKey = "Curve.VswrOut.Name", Color = Color.FromRgb(0xDB, 0x27, 0x77), LineStyle = ChartLineStyle.Dash, Marker = ChartMarkerShape.TriangleDown, ShowValues = false, StrokeWidth = 1.9, UnitKind = PlotUnitKind.FixedVswr, Enabled = false, TooltipKey = "Curve.VswrOut.Tip" },
        new() { Key = "gd", DisplayNameKey = "Curve.Gd.Name", Color = Color.FromRgb(0x05, 0x96, 0x69), LineStyle = ChartLineStyle.DashDot, Marker = ChartMarkerShape.Diamond, ShowValues = false, StrokeWidth = 2.1, UnitKind = PlotUnitKind.GroupDelay, Enabled = false, TooltipKey = "Curve.Gd.Tip" },
        new() { Key = "mu", DisplayNameKey = "Curve.Mu.Name", Color = Color.FromRgb(0x7C, 0x3A, 0xED), LineStyle = ChartLineStyle.Solid, Marker = ChartMarkerShape.Square, ShowValues = false, StrokeWidth = 2.1, UnitKind = PlotUnitKind.Dimensionless, Enabled = false, TooltipKey = "Curve.Mu.Tip" }
    ];
}
