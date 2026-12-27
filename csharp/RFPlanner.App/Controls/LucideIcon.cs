using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RFPlanner.App.Controls;

public enum LucideIconKind
{
    RadioTower,
    Activity,
    ChartLine,
    Workflow,
    Radar,
    Waves,
    Clock,
    ChartBar,
    Cpu,
    Layers,
    Save,
    FolderOpen,
    FileText,
    Table,
    Undo,
    Redo,
    Plus,
    Pencil,
    Trash,
    Copy,
    Download,
    PanelLeft,
    PanelRight,
    Settings,
    Sliders,
    Sun,
    Moon,
    ArrowLeft,
    ArrowRight,
    Ruler,
    ShieldCheck
}

/// <summary>
/// Crisp 24x24 vector stroke icon sourced from official Lucide Icons SVG geometry
/// (ISC License; portions derived from Feather Icons under MIT License — see THIRD_PARTY_NOTICES.md).
/// Automatically inherits Foreground when StrokeBrush is unset and scales crisply at any DPI.
/// </summary>
public sealed class LucideIcon : FrameworkElement
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(LucideIconKind), typeof(LucideIcon),
        new FrameworkPropertyMetadata(LucideIconKind.Activity, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(LucideIcon),
        new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeBrushProperty = DependencyProperty.Register(
        nameof(StrokeBrush), typeof(Brush), typeof(LucideIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(LucideIcon),
        new FrameworkPropertyMetadata(1.9, FrameworkPropertyMetadataOptions.AffectsRender));

    public LucideIconKind Icon { get => (LucideIconKind)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public Brush? StrokeBrush { get => (Brush?)GetValue(StrokeBrushProperty); set => SetValue(StrokeBrushProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }

    private static readonly Dictionary<LucideIconKind, Geometry> Cache = new();
    private static readonly Dictionary<(Color Color, int OpacityMilli, int ThicknessHundredths), Pen> PenCache = new();

    public LucideIcon()
    {
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        SnapsToDevicePixels = false;
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    private static Pen GetCachedPen(Brush brush, double thickness)
    {
        if (brush is SolidColorBrush scb)
        {
            var key = (scb.Color, (int)Math.Round(scb.Opacity * 1000.0), (int)Math.Round(thickness * 100.0));
            if (PenCache.TryGetValue(key, out var cached)) return cached;

            var frozenBrush = new SolidColorBrush(scb.Color) { Opacity = scb.Opacity };
            frozenBrush.Freeze();
            var pen = new Pen(frozenBrush, thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();
            PenCache[key] = pen;
            return pen;
        }

        return new Pen(brush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var brush = StrokeBrush ?? (GetValue(Control.ForegroundProperty) as Brush) ?? Brushes.SlateGray;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double scale = Size / 24.0;
        double ox = Math.Round(((ActualWidth - Size) * 0.5) * dpi) / dpi;
        double oy = Math.Round(((ActualHeight - Size) * 0.5 + 0.5) * dpi) / dpi;
        var pen = GetCachedPen(brush, StrokeThickness);

        dc.PushTransform(new TranslateTransform(ox, oy));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(null, pen, GetGeometry(Icon));
        dc.Pop();
        dc.Pop();
    }

    public static Geometry GetGeometry(LucideIconKind kind)
    {
        if (Cache.TryGetValue(kind, out var g)) return g;
        string pathData = kind switch
        {
            LucideIconKind.RadioTower =>
                "M4.9 16.1C1 12.2 1 5.8 4.9 1.9 M7.8 4.7a6.14 6.14 0 0 0-.8 7.5 M14 9a2 2 0 1 1-4 0a2 2 0 1 1 4 0 M16.2 4.8c2 2 2.26 5.11.8 7.47 M19.1 1.9a9.96 9.96 0 0 1 0 14.1 M9.5 18h5 M8 22l4-11l4 11",
            LucideIconKind.Activity =>
                "M22 12h-2.48a2 2 0 0 0-1.93 1.46l-2.35 8.36a.25.25 0 0 1-.48 0L9.24 2.18a.25.25 0 0 0-.48 0l-2.35 8.36A2 2 0 0 1 4.49 12H2",
            LucideIconKind.ChartLine =>
                "M3 3v16a2 2 0 0 0 2 2h16 M19 9l-5 5l-4-4l-3 3",
            LucideIconKind.Workflow =>
                "M5 3h4a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2z M15 13h4a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2h-4a2 2 0 0 1-2-2v-4a2 2 0 0 1 2-2z M7 11v4a2 2 0 0 0 2 2h4",
            LucideIconKind.Radar =>
                "M12 18h.01 M13.41 10.59l5.66-5.66 M16.24 7.76a6 6 0 1 0-8.01 8.91 M17.99 11.66a6 6 0 0 1-2.22 5.01 M19.07 4.93A10 10 0 0 0 6.99 3.34 M2.29 9.62a10 10 0 1 0 19.02-1.27 M14 12a2 2 0 1 1-4 0a2 2 0 1 1 4 0",
            LucideIconKind.Waves =>
                "M2 6c.6.5 1.2 1 2.5 1C7 7 7 5 9.5 5c2.6 0 2.4 2 5 2c2.5 0 2.5-2 5-2c1.3 0 1.9.5 2.5 1 M2 12c.6.5 1.2 1 2.5 1c2.5 0 2.5-2 5-2c2.6 0 2.4 2 5 2c2.5 0 2.5-2 5-2c1.3 0 1.9.5 2.5 1 M2 18c.6.5 1.2 1 2.5 1c2.5 0 2.5-2 5-2c2.6 0 2.4 2 5 2c2.5 0 2.5-2 5-2c1.3 0 1.9.5 2.5 1",
            LucideIconKind.Clock =>
                "M22 12A10 10 0 1 1 2 12A10 10 0 1 1 22 12 M12 6v6l4 2",
            LucideIconKind.ChartBar =>
                "M3 3v16a2 2 0 0 0 2 2h16 M8 13h8a1 1 0 0 1 1 1v2a1 1 0 0 1-1 1H8a1 1 0 0 1-1-1v-2a1 1 0 0 1 1-1z M8 7h12a1 1 0 0 1 1 1v2a1 1 0 0 1-1 1H8a1 1 0 0 1-1-1V8a1 1 0 0 1 1-1z",
            LucideIconKind.Cpu =>
                "M6 4h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2z M9 8h6a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1H9a1 1 0 0 1-1-1V9a1 1 0 0 1 1-1z M12 2v2 M17 2v2 M7 2v2 M12 20v2 M17 20v2 M7 20v2 M2 12h2 M2 17h2 M2 7h2 M20 12h2 M20 17h2 M20 7h2",
            LucideIconKind.Layers =>
                "M12.83 2.18a2 2 0 0 0-1.66 0L2.6 6.08a1 1 0 0 0 0 1.83l8.58 3.91a2 2 0 0 0 1.66 0l8.58-3.9a1 1 0 0 0 0-1.83z M2 12a1 1 0 0 0 .58.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58-3.9A1 1 0 0 0 22 12 M2 17a1 1 0 0 0 .58.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58-3.9A1 1 0 0 0 22 17",
            LucideIconKind.Save =>
                "M15.2 3a2 2 0 0 1 1.4.6l3.8 3.8a2 2 0 0 1 .6 1.4V19a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2z M17 21v-7a1 1 0 0 0-1-1H8a1 1 0 0 0-1 1v7 M7 3v4a1 1 0 0 0 1 1h7",
            LucideIconKind.FolderOpen =>
                "M6 14l1.5-2.9A2 2 0 0 1 9.24 10H20a2 2 0 0 1 1.94 2.5l-1.54 6a2 2 0 0 1-1.95 1.5H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h3.9a2 2 0 0 1 1.69.9l.81 1.2a2 2 0 0 0 1.67.9H18a2 2 0 0 1 2 2v2",
            LucideIconKind.FileText =>
                "M15 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7Z M14 2v4a2 2 0 0 0 2 2h4 M10 9H8 M16 13H8 M16 17H8",
            LucideIconKind.Table =>
                "M9 3H5a2 2 0 0 0-2 2v4 M9 3h10a2 2 0 0 1 2 2v4 M9 3v18 M9 21h10a2 2 0 0 0 2-2V9 M9 21H5a2 2 0 0 1-2-2V9 M3 9h18",
            LucideIconKind.Undo =>
                "M9 14L4 9l5-5 M4 9h10.5a5.5 5.5 0 0 1 5.5 5.5a5.5 5.5 0 0 1-5.5 5.5H11",
            LucideIconKind.Redo =>
                "M15 14l5-5l-5-5 M20 9H9.5A5.5 5.5 0 0 0 4 14.5A5.5 5.5 0 0 0 9.5 20H13",
            LucideIconKind.Plus =>
                "M5 12h14 M12 5v14",
            LucideIconKind.Pencil =>
                "M17 3a2.85 2.83 0 1 1 4 4L7.5 20.5L2 22l1.5-5.5Z M15 5l4 4",
            LucideIconKind.Trash =>
                "M3 6h18 M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6 M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2 M10 11v6 M14 11v6",
            LucideIconKind.Copy =>
                "M10 8h10a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H10a2 2 0 0 1-2-2V10a2 2 0 0 1 2-2z M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2",
            LucideIconKind.Download =>
                "M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4 M7 10l5 5l5-5 M12 15V3",
            LucideIconKind.PanelLeft =>
                "M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2z M9 3v18",
            LucideIconKind.PanelRight =>
                "M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2z M15 3v18",
            LucideIconKind.Settings =>
                "M20 7h-9 M14 17H5 M20 7a3 3 0 1 1-6 0a3 3 0 1 1 6 0 M10 17a3 3 0 1 1-6 0a3 3 0 1 1 6 0",
            LucideIconKind.Sliders =>
                "M10 5H3 M12 19H3 M14 3v4 M16 17v4 M21 12h-9 M21 19h-5 M21 5h-7 M8 10v4 M8 12H3",
            LucideIconKind.Sun =>
                "M12 16a4 4 0 1 0 0-8a4 4 0 0 0 0 8z M12 2v2 M12 20v2 M4.93 4.93l1.41 1.41 M17.66 17.66l1.41 1.41 M2 12h2 M20 12h2 M6.34 17.66l-1.41 1.41 M19.07 4.93l-1.41 1.41",
            LucideIconKind.Moon =>
                "M12 3a6 6 0 0 0 9 9a9 9 0 1 1-9-9Z",
            LucideIconKind.ArrowLeft =>
                "M19 12H5 M12 19l-7-7 7-7",
            LucideIconKind.ArrowRight =>
                "M5 12h14 M12 5l7 7-7 7",
            LucideIconKind.Ruler =>
                "M21.3 15.3a2.4 2.4 0 0 1 0 3.4l-2.6 2.6a2.4 2.4 0 0 1-3.4 0L2.7 8.7a2.41 2.41 0 0 1 0-3.4l2.6-2.6a2.41 2.41 0 0 1 3.4 0Z M14.5 12.5l2-2 M11.5 9.5l2-2 M8.5 6.5l2-2 M17.5 15.5l2-2",
            LucideIconKind.ShieldCheck =>
                "M20 13c0 5-3.5 7.5-7.66 8.95a1 1 0 0 1-.67-.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.24-2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z M9 12l2 2 4-4",
            _ => "M5 12h14"
        };

        var parsed = Geometry.Parse(pathData);
        parsed.Freeze();
        Cache[kind] = parsed;
        return parsed;
    }
}
