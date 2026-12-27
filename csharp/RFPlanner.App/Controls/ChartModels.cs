using System.Windows.Media;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Controls;

public enum ChartLineStyle
{
    Solid,
    Dash,
    DashDot,
    Dot
}

public enum ChartMarkerShape
{
    Circle,
    Square,
    Diamond,
    TriangleUp,
    TriangleDown,
    Cross,
    None
}

public sealed class ChartSeries
{
    public string Name { get; init; } = "";
    public string? Unit { get; init; }
    public Color Color { get; init; } = Color.FromRgb(0x02, 0x84, 0xC7);
    public bool Dashed { get; init; }
    public ChartLineStyle LineStyle { get; init; } = ChartLineStyle.Solid;
    public ChartMarkerShape Marker { get; init; } = ChartMarkerShape.Circle;
    public bool FillArea { get; init; }
    public bool ShowValues { get; init; } = true;
    /// <summary>When true, plots on the independent right Y-axis in dual-axis line charts.</summary>
    public bool UseRightAxis { get; init; }
    /// <summary>When true, formats point values &amp; tooltips adaptively for linear/micro-scale units (mW/Vpp/K).</summary>
    public bool AdaptivePrecision { get; init; }
    /// <summary>Optional explanation displayed in hover tooltip when a stage has a null value (e.g., ideal linear passive).</summary>
    public string? NullTooltipText { get; init; }
    public double StrokeWidth { get; init; } = 2.2;
    public List<double?> Values { get; init; } = new();

    public ChartLineStyle EffectiveLineStyle =>
        LineStyle != ChartLineStyle.Solid ? LineStyle : (Dashed ? ChartLineStyle.Dash : ChartLineStyle.Solid);
}

public sealed class ChartReferenceLine
{
    public string Label { get; init; } = "";
    public double Value { get; init; }
    public Color Color { get; init; } = Color.FromRgb(0xDC, 0x26, 0x26);
    public bool UseRightAxis { get; init; }
}

public enum ChartAnnotationIcon
{
    Circle,
    CompressionDiamond,
    WarningTriangle
}

public sealed class ChartPointAnnotation
{
    public int XIndex { get; init; }
    public double YValue { get; init; }
    /// <summary>Optional ideal/reference Y value at the same XIndex to draw a vertical compression-drop bracket.</summary>
    public double? SecondaryYValue { get; init; }
    public string Badge { get; init; } = "";
    public string? TooltipDetail { get; init; }
    public Color Color { get; init; } = Color.FromRgb(0xDC, 0x26, 0x26);
    public ChartAnnotationIcon Icon { get; init; } = ChartAnnotationIcon.Circle;
    public bool ShadeColumn { get; init; } = true;
    public bool UseRightAxis { get; init; }
}

public sealed class ChartStageAxisItem
{
    public string ShortLabel { get; init; } = "";
    public StageKind Kind { get; init; }
    public FilterType FilterType { get; init; } = FilterType.BandPass;
    public SplitterType SplitterType { get; init; } = SplitterType.Way2;
    public SwitchType SwitchType { get; init; } = SwitchType.Spdt;
    public AttenuatorType AttenuatorType { get; init; } = AttenuatorType.Dsa;
    public int SfbBranchCount { get; init; } = 3;
    public int SfbActiveBranch { get; init; } = 1;
    public bool Bypassed { get; init; }
    public LevelStatus Status { get; init; } = LevelStatus.Normal;
    public bool Compressed { get; init; }
}

public sealed class BarCategoryItem
{
    public string Label { get; init; } = "";
    public double ValueA { get; init; }
    public double ValueB { get; init; }
    public string? SubLabel { get; init; }
}

public sealed class HistogramData
{
    public List<(double BinCenter, int Count)> Bins { get; init; } = new();
    public double Nominal { get; init; }
    public double P5 { get; init; }
    public double P95 { get; init; }
    public double? TargetLine { get; init; }
    /// <summary>True when TargetLine is an upper limit (e.g., NF <= Target); false when lower limit (Gain/IIP3/OIP3 >= Target).</summary>
    public bool TargetIsUpperBound { get; init; }
    public string Unit { get; init; } = "dB";
}
