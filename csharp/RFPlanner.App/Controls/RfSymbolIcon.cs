using System.Globalization;
using System.Windows;
using System.Windows.Media;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Controls;

/// <summary>
/// Crisp scalable IEEE / GB RF schematic vector symbol for all 10 RF stage kinds,
/// with automatic LowPass / HighPass / BandPass / BandStop wave-slashing for Filters.
/// Designed on a canonical 52x36 coordinate space and scaled cleanly to any DPI/size.
/// </summary>
public sealed class RfSymbolIcon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(StageKind), typeof(RfSymbolIcon),
        new FrameworkPropertyMetadata(StageKind.Amplifier, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FilterTypeProperty = DependencyProperty.Register(
        nameof(FilterType), typeof(FilterType), typeof(RfSymbolIcon),
        new FrameworkPropertyMetadata(FilterType.BandPass, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SplitterTypeProperty = DependencyProperty.Register(
        nameof(SplitterType), typeof(SplitterType), typeof(RfSymbolIcon),
        new FrameworkPropertyMetadata(SplitterType.Way2, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SwitchTypeProperty = DependencyProperty.Register(
        nameof(SwitchType), typeof(SwitchType), typeof(RfSymbolIcon),
        new FrameworkPropertyMetadata(SwitchType.Spdt, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AttenuatorTypeProperty = DependencyProperty.Register(
        nameof(AttenuatorType), typeof(AttenuatorType), typeof(RfSymbolIcon),
        new FrameworkPropertyMetadata(AttenuatorType.Dsa, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SfbBranchCountProperty = DependencyProperty.Register(
        nameof(SfbBranchCount), typeof(int), typeof(RfSymbolIcon),
        new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SfbActiveBranchProperty = DependencyProperty.Register(
        nameof(SfbActiveBranch), typeof(int), typeof(RfSymbolIcon),
        new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BypassedProperty = DependencyProperty.Register(
        nameof(Bypassed), typeof(bool), typeof(RfSymbolIcon),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public StageKind Kind
    {
        get => (StageKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public FilterType FilterType
    {
        get => (FilterType)GetValue(FilterTypeProperty);
        set => SetValue(FilterTypeProperty, value);
    }

    public SplitterType SplitterType
    {
        get => (SplitterType)GetValue(SplitterTypeProperty);
        set => SetValue(SplitterTypeProperty, value);
    }

    public SwitchType SwitchType
    {
        get => (SwitchType)GetValue(SwitchTypeProperty);
        set => SetValue(SwitchTypeProperty, value);
    }

    public AttenuatorType AttenuatorType
    {
        get => (AttenuatorType)GetValue(AttenuatorTypeProperty);
        set => SetValue(AttenuatorTypeProperty, value);
    }

    public int SfbBranchCount
    {
        get => (int)GetValue(SfbBranchCountProperty);
        set => SetValue(SfbBranchCountProperty, value);
    }

    public int SfbActiveBranch
    {
        get => (int)GetValue(SfbActiveBranchProperty);
        set => SetValue(SfbActiveBranchProperty, value);
    }

    public bool Bypassed
    {
        get => (bool)GetValue(BypassedProperty);
        set => SetValue(BypassedProperty, value);
    }

    private static readonly Typeface BadgeFont = new(
        new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private bool _themeDirty;

    public RfSymbolIcon()
    {
        Width = 38;
        Height = 26;
        SnapsToDevicePixels = false;
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
            if (_themeDirty && IsVisible) { _themeDirty = false; InvalidateVisual(); }
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _themeDirty) { _themeDirty = false; InvalidateVisual(); }
        };
    }

    private void OnThemeChanged(AppThemeMode _)
    {
        if (IsVisible) { _themeDirty = false; InvalidateVisual(); }
        else _themeDirty = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        if (!double.IsFinite(w) || !double.IsFinite(h) || w <= 2 || h <= 2) return;

        double scale = Math.Min(w / 50.0, h / 38.0);
        double dx = (w - 50.0 * scale) * 0.5;
        double dy = (h - 38.0 * scale) * 0.5;

        dc.PushTransform(new TranslateTransform(dx, dy));
        dc.PushTransform(new ScaleTransform(scale, scale));
        if (Bypassed) dc.PushOpacity(0.45);

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        DrawSymbol(dc, Kind, FilterType, SplitterType, SwitchType, SfbBranchCount, SfbActiveBranch, 25.0, 19.0, dpi, AttenuatorType, ThemeManager.IsDark);

        if (Bypassed) dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private static readonly Dictionary<uint, SolidColorBrush> BrushCache = new();
    private static readonly Dictionary<(uint Color, int WidthKey), Pen> PenCache = new();

    private static SolidColorBrush B(byte r, byte g, byte b)
    {
        uint key = ((uint)r << 16) | ((uint)g << 8) | b;
        if (!BrushCache.TryGetValue(key, out var brush))
        {
            brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            BrushCache[key] = brush;
        }
        return brush;
    }

    private static Pen P(byte r, byte g, byte b, double w = 1.8)
    {
        uint cKey = ((uint)r << 16) | ((uint)g << 8) | b;
        int wKey = (int)Math.Round(w * 100.0);
        if (!PenCache.TryGetValue((cKey, wKey), out var pen))
        {
            pen = new Pen(B(r, g, b), w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            PenCache[(cKey, wKey)] = pen;
        }
        return pen;
    }

    public static void DrawSymbol(DrawingContext dc, StageKind kind, FilterType filterType, SplitterType splitterType, SwitchType switchType, int sfbBranches, int sfbActive, double cx, double cy, double dpi, AttenuatorType attenuatorType = AttenuatorType.Dsa, bool darkMode = false)
    {
        // Adaptive fills & strokes for Apple Daylight (Light) vs Linear Dark Precision (Dark)
        var neutralFill = darkMode ? B(0x1E, 0x29, 0x3B) : B(0xF8, 0xFA, 0xFC);
        var neutralBoxPen = darkMode ? P(0x94, 0xA3, 0xB8, 1.8) : P(0x33, 0x41, 0x55, 1.8);
        var strongBoxPen = darkMode ? P(0xCB, 0xD5, 0xE1, 1.8) : P(0x0F, 0x17, 0x2A, 1.8);
        var accentBlue = darkMode ? P(0x38, 0xBD, 0xF8, 2.0) : P(0x02, 0x84, 0xC7, 2.0);
        var accentBlue18 = darkMode ? P(0x38, 0xBD, 0xF8, 1.85) : P(0x02, 0x84, 0xC7, 1.85);
        var accentFill = darkMode ? B(0x0E, 0x2C, 0x47) : B(0xE0, 0xF2, 0xFE);
        var accentNode = darkMode ? B(0x38, 0xBD, 0xF8) : B(0x02, 0x84, 0xC7);

        switch (kind)
        {
            case StageKind.Amplifier:
                {
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 20, cy - 16), true, true);
                        ctx.LineTo(new Point(cx + 20, cy), true, false);
                        ctx.LineTo(new Point(cx - 20, cy + 16), true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(darkMode ? B(0x13, 0x29, 0x4B) : B(0xEF, 0xF6, 0xFF), darkMode ? P(0x60, 0xA5, 0xFA, 2.0) : P(0x1D, 0x4E, 0xD8, 2.0), geo);
                    break;
                }
            case StageKind.Filter:
                {
                    dc.DrawRoundedRectangle(neutralFill, strongBoxPen, new Rect(cx - 21, cy - 16, 42, 32), 5, 5);
                    bool passTop = filterType is FilterType.HighPass or FilterType.BandStop;
                    bool passMid = filterType is FilterType.BandPass;
                    bool passBot = filterType is FilterType.LowPass or FilterType.BandStop;

                    void DrawWave(double wy, bool pass)
                    {
                        var pen = pass ? accentBlue : (darkMode ? P(0x64, 0x74, 0x8B, 1.35) : P(0x94, 0xA3, 0xB8, 1.35));
                        var geo = new StreamGeometry();
                        using (var ctx = geo.Open())
                        {
                            ctx.BeginFigure(new Point(cx - 14, wy), false, false);
                            ctx.QuadraticBezierTo(new Point(cx - 7, wy - 4.4), new Point(cx, wy), true, false);
                            ctx.QuadraticBezierTo(new Point(cx + 7, wy + 4.4), new Point(cx + 14, wy), true, false);
                        }
                        geo.Freeze();
                        dc.DrawGeometry(null, pen, geo);
                        if (!pass)
                            dc.DrawLine(darkMode ? P(0x94, 0xA3, 0xB8, 1.5) : P(0x64, 0x74, 0x8B, 1.5), new Point(cx - 4.5, wy + 3.0), new Point(cx + 4.5, wy - 3.0));
                    }

                    DrawWave(cy - 8.5, passTop);
                    DrawWave(cy, passMid);
                    DrawWave(cy + 8.5, passBot);
                    break;
                }
            case StageKind.SwitchFilterBank:
                {
                    bool allOff = sfbBranches <= 0 || sfbActive < 0;
                    var sfbBorder = allOff ? (darkMode ? P(0xF8, 0x71, 0x71, 1.8) : P(0xDC, 0x26, 0x26, 1.8)) : strongBoxPen;
                    dc.DrawRoundedRectangle(neutralFill, sfbBorder, new Rect(cx - 22, cy - 16, 44, 32), 5, 5);
                    var actPen = accentBlue18;
                    var dimPen = darkMode ? P(0x64, 0x74, 0x8B, 1.1) : P(0x94, 0xA3, 0xB8, 1.1);
                    var nodeBrush = allOff ? (darkMode ? B(0xF8, 0x71, 0x71) : B(0xDC, 0x26, 0x26)) : accentNode;
                    dc.DrawEllipse(nodeBrush, null, new Point(cx - 16.5, cy), 2.1, 2.1);
                    dc.DrawEllipse(nodeBrush, null, new Point(cx + 16.5, cy), 2.1, 2.1);

                    int n = Math.Clamp(sfbBranches <= 0 ? 3 : sfbBranches, 1, 5);
                    double boxH = n switch { 1 => 10.0, 2 => 8.5, 3 => 6.4, 4 => 5.0, _ => 4.1 };
                    double span = n == 1 ? 0.0 : (n <= 3 ? 19.0 : 22.0);
                    double y0 = cy - span * 0.5;
                    double step = n == 1 ? 0.0 : span / (n - 1);
                    int actSlot = allOff ? -1 : Math.Clamp(sfbActive, 0, n - 1);

                    var inactiveBoxFill = darkMode ? B(0x15, 0x1B, 0x26) : Brushes.White;
                    for (int b = 0; b < n; b++)
                    {
                        if (b == actSlot) continue;
                        double by = y0 + b * step;
                        dc.DrawLine(dimPen, new Point(cx - 16.5, cy), new Point(cx - 8, by));
                        dc.DrawLine(dimPen, new Point(cx + 8, by), new Point(cx + 16.5, cy));
                        dc.DrawRoundedRectangle(inactiveBoxFill, dimPen, new Rect(cx - 8, by - boxH * 0.5, 16, boxH), 1.4, 1.4);
                    }
                    if (actSlot >= 0)
                    {
                        double by = y0 + actSlot * step;
                        dc.DrawLine(actPen, new Point(cx - 16.5, cy), new Point(cx - 8, by));
                        dc.DrawLine(actPen, new Point(cx + 8, by), new Point(cx + 16.5, cy));
                        dc.DrawRoundedRectangle(accentFill, actPen, new Rect(cx - 8, by - boxH * 0.5, 16, boxH), 1.5, 1.5);
                    }
                    break;
                }
            case StageKind.Mixer:
                {
                    const double r = 15.5, d = 10.8;
                    dc.DrawEllipse(darkMode ? B(0x0E, 0x2C, 0x47) : B(0xF0, 0xF9, 0xFF), accentBlue, new Point(cx, cy), r, r);
                    dc.DrawLine(accentBlue18, new Point(cx - d, cy - d), new Point(cx + d, cy + d));
                    dc.DrawLine(accentBlue18, new Point(cx - d, cy + d), new Point(cx + d, cy - d));
                    break;
                }
            case StageKind.Attenuator:
                {
                    dc.DrawRoundedRectangle(darkMode ? B(0x33, 0x25, 0x0B) : B(0xFF, 0xFB, 0xEB), darkMode ? P(0xFB, 0xBF, 0x24, 1.8) : P(0xD9, 0x77, 0x06, 1.8), new Rect(cx - 21, cy - 15, 42, 30), 5, 5);
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 15, cy), false, false);
                        ctx.PolyLineTo([
                            new Point(cx - 9.5, cy - 6.5), new Point(cx - 3.5, cy + 6.5),
                            new Point(cx + 2.5, cy - 6.5), new Point(cx + 8.5, cy + 6.5), new Point(cx + 15, cy)
                        ], true, false);
                    }
                    geo.Freeze();
                    var zigPen = darkMode ? P(0xFB, 0xBF, 0x24, 1.8) : P(0xB4, 0x53, 0x09, 1.8);
                    dc.DrawGeometry(null, zigPen, geo);
                    if (attenuatorType.IsTunable())
                    {
                        var arrPen = darkMode ? P(0xFD, 0xE6, 0x8A, 1.45) : P(0xB4, 0x53, 0x09, 1.45);
                        dc.DrawLine(arrPen, new Point(cx - 11, cy + 11), new Point(cx + 11, cy - 11));
                        dc.DrawLine(arrPen, new Point(cx + 11, cy - 11), new Point(cx + 5.5, cy - 10));
                        dc.DrawLine(arrPen, new Point(cx + 11, cy - 11), new Point(cx + 10, cy - 5.5));
                    }
                    break;
                }
            case StageKind.Equalizer:
                {
                    dc.DrawRoundedRectangle(neutralFill, neutralBoxPen, new Rect(cx - 21, cy - 15, 42, 30), 5, 5);
                    var gridP = darkMode ? P(0x47, 0x55, 0x69, 1.0) : P(0xCB, 0xD5, 0xE1, 1.0);
                    dc.DrawLine(gridP, new Point(cx - 15, cy + 9), new Point(cx + 15, cy + 9));
                    dc.DrawLine(gridP, new Point(cx - 15, cy - 9), new Point(cx - 15, cy + 9));
                    dc.DrawLine(darkMode ? P(0x38, 0xBD, 0xF8, 2.2) : P(0x02, 0x84, 0xC7, 2.2), new Point(cx - 13, cy + 7), new Point(cx + 13, cy - 7));
                    break;
                }
            case StageKind.Switch:
                {
                    dc.DrawRoundedRectangle(neutralFill, neutralBoxPen, new Rect(cx - 21, cy - 15, 42, 30), 5, 5);
                    dc.DrawEllipse(accentNode, null, new Point(cx - 11, cy), 2.7, 2.7);
                    if (switchType == SwitchType.Spst)
                    {
                        dc.DrawEllipse(accentNode, null, new Point(cx + 11, cy), 2.7, 2.7);
                        dc.DrawLine(accentBlue, new Point(cx - 11, cy), new Point(cx + 9.5, cy - 6.0));
                    }
                    else
                    {
                        double[] ys = switchType switch
                        {
                            SwitchType.Sp4t => [cy - 9.5, cy - 3.2, cy + 3.2, cy + 9.5],
                            SwitchType.Sp6t => [cy - 10.0, cy - 6.0, cy - 2.0, cy + 2.0, cy + 6.0, cy + 10.0],
                            _ => [cy - 6.5, cy + 6.5]
                        };
                        double r = ys.Length >= 4 ? 1.9 : 2.6;
                        for (int i = 0; i < ys.Length; i++)
                            dc.DrawEllipse(i == 0 ? accentNode : B(0x94, 0xA3, 0xB8), null, new Point(cx + 11, ys[i]), r, r);
                        dc.DrawLine(accentBlue, new Point(cx - 11, cy), new Point(cx + 11, ys[0]));
                    }
                    break;
                }
            case StageKind.Splitter:
                {
                    dc.DrawRoundedRectangle(neutralFill, neutralBoxPen, new Rect(cx - 21, cy - 15, 42, 30), 5, 5);
                    var spPen = accentBlue18;
                    dc.DrawLine(spPen, new Point(cx - 14, cy), new Point(cx - 2, cy));
                    double[] ys = splitterType switch
                    {
                        SplitterType.Way3 => [cy - 8.5, cy, cy + 8.5],
                        SplitterType.Way4 => [cy - 9.5, cy - 3.2, cy + 3.2, cy + 9.5],
                        SplitterType.Way8 => [cy - 10.0, cy - 5.0, cy, cy + 5.0, cy + 10.0],
                        _ => [cy - 8.0, cy + 8.0]
                    };
                    foreach (double y in ys)
                        dc.DrawLine(spPen, new Point(cx - 2, cy), new Point(cx + 13, y));
                    break;
                }
            case StageKind.Coupler:
                {
                    dc.DrawRoundedRectangle(neutralFill, neutralBoxPen, new Rect(cx - 21, cy - 15, 42, 30), 5, 5);
                    dc.DrawLine(darkMode ? P(0xE2, 0xE8, 0xF0, 2.0) : P(0x0F, 0x17, 0x2A, 2.0), new Point(cx - 14, cy - 4.5), new Point(cx + 14, cy - 4.5));
                    var cp = accentBlue18;
                    dc.DrawLine(cp, new Point(cx - 14, cy + 6.5), new Point(cx + 14, cy + 6.5));
                    var diag = darkMode ? P(0x38, 0xBD, 0xF8, 1.4) : P(0x02, 0x84, 0xC7, 1.4);
                    dc.DrawLine(diag, new Point(cx - 5.5, cy - 4.5), new Point(cx - 0.5, cy + 6.5));
                    dc.DrawLine(diag, new Point(cx + 0.5, cy - 4.5), new Point(cx + 5.5, cy + 6.5));
                    break;
                }
            case StageKind.Limiter:
                {
                    var limPen = darkMode ? P(0xF8, 0x71, 0x71, 1.8) : P(0xDC, 0x26, 0x26, 1.8);
                    dc.DrawRoundedRectangle(darkMode ? B(0x36, 0x15, 0x19) : B(0xFE, 0xF2, 0xF2), limPen, new Rect(cx - 21, cy - 15, 42, 30), 5, 5);
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 14, cy + 7.5), false, false);
                        ctx.PolyLineTo([new Point(cx - 5.5, cy + 7.5), new Point(cx + 5.5, cy - 7.5), new Point(cx + 14, cy - 7.5)], true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, darkMode ? P(0xF8, 0x71, 0x71, 2.1) : P(0xDC, 0x26, 0x26, 2.1), geo);
                    break;
                }
            case StageKind.Cable:
                {
                    dc.DrawRoundedRectangle(darkMode ? B(0x1E, 0x29, 0x3B) : B(0xF1, 0xF5, 0xF9), neutralBoxPen, new Rect(cx - 21, cy - 8, 42, 16), 8, 8);
                    dc.DrawLine(darkMode ? P(0xE2, 0xE8, 0xF0, 1.7) : P(0x0F, 0x17, 0x2A, 1.7), new Point(cx - 14, cy), new Point(cx + 19, cy));
                    dc.DrawEllipse(darkMode ? B(0x33, 0x41, 0x55) : B(0xE2, 0xE8, 0xF0), darkMode ? P(0x94, 0xA3, 0xB8, 1.3) : P(0x47, 0x55, 0x69, 1.3), new Point(cx - 14, cy), 3.2, 6.5);
                    break;
                }
        }
    }
}
