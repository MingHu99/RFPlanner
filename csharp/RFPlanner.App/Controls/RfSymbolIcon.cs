using System.Windows;
using System.Windows.Media;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Controls;

public enum RfIconTone { Normal, Accent, Danger }

/// <summary>
/// Precision Trace scalable vector RF component glyphs (24x24 canonical master grid)
/// covering all 11 RF cascade stage kinds and their subtypes:
/// - Monochrome instrument-grade neutral stroke by default (hover/select -> Accent, fault -> Danger).
/// - Zero outer box clutter; automatic optical stroke weight compensation at small card sizes.
/// </summary>
public sealed class RfSymbolIcon : FrameworkElement
{
    public static readonly DependencyProperty MonochromeProperty = DependencyProperty.Register(
        nameof(Monochrome), typeof(bool), typeof(RfSymbolIcon),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(RfIconTone), typeof(RfSymbolIcon),
        new FrameworkPropertyMetadata(RfIconTone.Normal, FrameworkPropertyMetadataOptions.AffectsRender));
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

    public bool Monochrome
    {
        get => (bool)GetValue(MonochromeProperty);
        set => SetValue(MonochromeProperty, value);
    }

    public RfIconTone Tone
    {
        get => (RfIconTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public bool Bypassed
    {
        get => (bool)GetValue(BypassedProperty);
        set => SetValue(BypassedProperty, value);
    }

    private bool _themeDirty;

    public RfSymbolIcon()
    {
        Width = 26;
        Height = 24;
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

        double box = Math.Min(w, h);
        double dx = (w - box) * 0.5;
        double dy = (h - box) * 0.5;

        if (Bypassed) dc.PushOpacity(0.62);
        DrawGlyph24(dc, Kind, FilterType, SplitterType, SwitchType, SfbBranchCount, SfbActiveBranch,
            dx, dy, box, AttenuatorType, ThemeManager.IsDark, Monochrome ? Tone : null);
        if (Bypassed) dc.Pop();
    }

    // ─── Cached Frozen Brushes, Pens & 24x24 Master Geometries ──────────────────────────────
    private static readonly Dictionary<uint, SolidColorBrush> BrushCache = new();
    private static readonly Dictionary<(uint Argb, int WidthKey, bool Dotted), Pen> PenCache = new();
    private static readonly Dictionary<string, Geometry> GeoCache = new(StringComparer.Ordinal);

    private static SolidColorBrush B(byte a, byte r, byte g, byte b)
    {
        uint key = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
        if (!BrushCache.TryGetValue(key, out var brush))
        {
            brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            BrushCache[key] = brush;
        }
        return brush;
    }

    private static SolidColorBrush B(byte r, byte g, byte b) => B(0xFF, r, g, b);

    private static Pen P(byte a, byte r, byte g, byte b, double w, bool dotted = false)
    {
        uint keyCol = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
        int wKey = (int)Math.Round(w * 100.0);
        if (!PenCache.TryGetValue((keyCol, wKey, dotted), out var pen))
        {
            pen = new Pen(B(a, r, g, b), w)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            if (dotted)
            {
                pen.DashCap = PenLineCap.Round;
                pen.DashStyle = new DashStyle([0.0, 2.3], 0.0);
            }
            pen.Freeze();
            PenCache[(keyCol, wKey, dotted)] = pen;
        }
        return pen;
    }

    private static Pen P(byte r, byte g, byte b, double w, bool dotted = false) => P(0xFF, r, g, b, w, dotted);

    private static Geometry G(string pathData)
    {
        if (!GeoCache.TryGetValue(pathData, out var geo))
        {
            geo = Geometry.Parse(pathData);
            if (geo.CanFreeze) geo.Freeze();
            GeoCache[pathData] = geo;
        }
        return geo;
    }

    /// <summary>
    /// Legacy-compatible entry point (centered at cx, cy inside a ~50x38 canonical coordinate box,
    /// used by RfChartCanvas stage-axis thumbnails).
    /// </summary>
    public static void DrawSymbol(DrawingContext dc, StageKind kind, FilterType filterType, SplitterType splitterType, SwitchType switchType, int sfbBranches, int sfbActive, double cx, double cy, double dpi, AttenuatorType attenuatorType = AttenuatorType.Dsa, bool darkMode = false, RfIconTone? monochromeTone = null)
    {
        _ = dpi;
        const double box = 36.0;
        DrawGlyph24(dc, kind, filterType, splitterType, switchType, sfbBranches, sfbActive,
            cx - box * 0.5, cy - box * 0.5, box, attenuatorType, darkMode, monochromeTone);
    }

    /// <summary>
    /// Renders a Precision Trace 24x24 RF glyph scaled uniformly into the square (x, y, boxSize, boxSize).
    /// </summary>
    public static void DrawGlyph24(
        DrawingContext dc,
        StageKind kind,
        FilterType filterType,
        SplitterType splitterType,
        SwitchType switchType,
        int sfbBranches,
        int sfbActive,
        double x,
        double y,
        double boxSize,
        AttenuatorType attenuatorType = AttenuatorType.Dsa,
        bool darkMode = false,
        RfIconTone? monochromeTone = null)
    {
        if (boxSize <= 1.0) return;
        double scale = boxSize / 24.0;
        // Slight optical stroke boost at <= 22 px card thumbnails so 1.5/1.95 strokes stay crisp
        double k = boxSize <= 22.0 ? 1.07 : 1.0;

        // Precision Trace palette: monochrome instrument mode or semantic trace accents
        (byte R, byte G, byte B) ink = darkMode ? ((byte)0xDC, (byte)0xE4, (byte)0xEE) : ((byte)0x24, (byte)0x32, (byte)0x42);
        (byte R, byte G, byte B) dim = darkMode ? ((byte)0x64, (byte)0x74, (byte)0x8B) : ((byte)0x94, (byte)0xA3, (byte)0xB8);
        (byte R, byte G, byte B) amp, fil, mix, att, lim, rt;
        byte glowAlpha;
        if (monochromeTone is { } tone)
        {
            var mono = tone switch
            {
                RfIconTone.Accent => darkMode ? ((byte)0x7D, (byte)0xD3, (byte)0xFC) : ((byte)0x03, (byte)0x69, (byte)0xA1),
                RfIconTone.Danger => darkMode ? ((byte)0xFC, (byte)0xA5, (byte)0xA5) : ((byte)0xB9, (byte)0x1C, (byte)0x1C),
                _ => darkMode ? ((byte)0xCB, (byte)0xD5, (byte)0xE1) : ((byte)0x47, (byte)0x55, (byte)0x69)
            };
            ink = mono;
            amp = fil = mix = att = lim = rt = mono;
            glowAlpha = tone == RfIconTone.Normal
                ? (darkMode ? (byte)0x18 : (byte)0x14)
                : (darkMode ? (byte)0x28 : (byte)0x20);
        }
        else
        {
            amp = darkMode ? ((byte)0x4C, (byte)0x9D, (byte)0xFF) : ((byte)0x00, (byte)0x6F, (byte)0xE6);
            fil = darkMode ? ((byte)0x3C, (byte)0xDC, (byte)0xC6) : ((byte)0x00, (byte)0x86, (byte)0x7B);
            mix = darkMode ? ((byte)0xC4, (byte)0x8B, (byte)0xFF) : ((byte)0x8B, (byte)0x3F, (byte)0xD8);
            att = darkMode ? ((byte)0xF7, (byte)0xB4, (byte)0x48) : ((byte)0xC0, (byte)0x6B, (byte)0x00);
            lim = darkMode ? ((byte)0xFF, (byte)0x6E, (byte)0x64) : ((byte)0xD6, (byte)0x33, (byte)0x2A);
            rt = darkMode ? ((byte)0x38, (byte)0xBD, (byte)0xF8) : ((byte)0x02, (byte)0x84, (byte)0xC7);
            glowAlpha = darkMode ? (byte)0x2E : (byte)0x24;
        }

        var inkPen = P(ink.R, ink.G, ink.B, 1.5 * k);
        var inkBrush = B(ink.R, ink.G, ink.B);
        var dimPen = P(dim.R, dim.G, dim.B, 1.35 * k);
        var dimBrush = B(dim.R, dim.G, dim.B);

        dc.PushTransform(new TranslateTransform(x, y));
        dc.PushTransform(new ScaleTransform(scale, scale));
        try
        {
            switch (kind)
            {
                case StageKind.Amplifier:
                    {
                        dc.DrawGeometry(B(glowAlpha, amp.R, amp.G, amp.B), P(amp.R, amp.G, amp.B, 1.9 * k), G("M4.2,4.2 L20.4,12 L4.2,19.8 Z"));
                        dc.DrawLine(P(amp.R, amp.G, amp.B, 2.35 * k), new Point(4.2, 4.2), new Point(4.2, 19.8));
                        break;
                    }
                case StageKind.Filter:
                    {
                        var filFill = B(glowAlpha, fil.R, fil.G, fil.B);
                        var filPen = P(fil.R, fil.G, fil.B, 1.95 * k);
                        string fillPath = filterType switch
                        {
                            FilterType.LowPass => "M3.5,7 H10 C13.5,7 13,18.5 16.5,18.5 H3.5 Z",
                            FilterType.HighPass => "M20.5,7 H14 C10.5,7 11,18.5 7.5,18.5 H20.5 Z",
                            FilterType.BandStop => "M3.5,7 H6.8 C9.6,7 9.6,18.5 12,18.5 C14.4,18.5 14.4,7 17.2,7 H20.5 V18.5 H3.5 Z",
                            _ => "M5.5,18.5 C8.5,18.5 8,7 10.5,7 H13.5 C16,7 15.5,18.5 18.5,18.5 Z"
                        };
                        string tracePath = filterType switch
                        {
                            FilterType.LowPass => "M3.5,7 H10 C13.5,7 13,18.5 16.5,18.5 H20.5",
                            FilterType.HighPass => "M20.5,7 H14 C10.5,7 11,18.5 7.5,18.5 H3.5",
                            FilterType.BandStop => "M3.5,7 H6.8 C9.6,7 9.6,18.5 12,18.5 C14.4,18.5 14.4,7 17.2,7 H20.5",
                            _ => "M3.5,18.5 H5.5 C8.5,18.5 8,7 10.5,7 H13.5 C16,7 15.5,18.5 18.5,18.5 H20.5"
                        };
                        dc.DrawGeometry(filFill, null, G(fillPath));
                        dc.DrawLine(dimPen, new Point(3.5, 18.5), new Point(20.5, 18.5));
                        dc.DrawGeometry(null, filPen, G(tracePath));
                        break;
                    }
                case StageKind.SwitchFilterBank:
                    {
                        bool allOff = sfbBranches <= 0 || sfbActive < 0;
                        int n = Math.Clamp(sfbBranches <= 0 ? 3 : sfbBranches, 1, 5);
                        int actSlot = allOff ? -1 : Math.Clamp(sfbActive, 0, n - 1);
                        double[] ys = n switch
                        {
                            1 => [12.0],
                            2 => [7.6, 16.4],
                            3 => [5.4, 12.0, 18.6],
                            4 => [4.2, 9.4, 14.6, 19.8],
                            _ => [3.6, 7.8, 12.0, 16.2, 20.4]
                        };
                        double pillH = n switch
                        {
                            1 => 5.4,
                            2 => 4.4,
                            3 => 3.8,
                            4 => 3.1,
                            _ => 2.5
                        };
                        const double pillX = 7.8;
                        const double pillW = 8.4;
                        const double leftPoleX = 3.6;
                        const double rightPoleX = 20.4;
                        double rx = pillH * 0.5;

                        var filFill = B(glowAlpha, fil.R, fil.G, fil.B);
                        var filPen = P(fil.R, fil.G, fil.B, (n >= 4 ? 1.6 : 1.85) * k);
                        var inactivePen = P(dim.R, dim.G, dim.B, (n >= 4 ? 1.15 : 1.35) * k);

                        for (int b = 0; b < n; b++)
                        {
                            if (b == actSlot) continue;
                            var rect = new Rect(pillX, ys[b] - pillH * 0.5, pillW, pillH);
                            dc.DrawRoundedRectangle(null, inactivePen, rect, rx, rx);
                        }

                        if (actSlot >= 0)
                        {
                            double ay = ys[actSlot];
                            dc.DrawLine(filPen, new Point(leftPoleX, 12.0), new Point(pillX, ay));
                            dc.DrawLine(filPen, new Point(pillX + pillW, ay), new Point(rightPoleX, 12.0));
                            var actRect = new Rect(pillX, ay - pillH * 0.5, pillW, pillH);
                            dc.DrawRoundedRectangle(filFill, filPen, actRect, rx, rx);
                        }

                        var poleBrush = allOff ? B(lim.R, lim.G, lim.B) : inkBrush;
                        double pr = allOff ? 1.8 : 1.65;
                        dc.DrawEllipse(poleBrush, null, new Point(leftPoleX, 12.0), pr, pr);
                        dc.DrawEllipse(poleBrush, null, new Point(rightPoleX, 12.0), pr, pr);
                        break;
                    }
                case StageKind.Mixer:
                    {
                        dc.DrawEllipse(B(darkMode ? (byte)0x26 : (byte)0x1F, mix.R, mix.G, mix.B), P(mix.R, mix.G, mix.B, 1.85 * k), new Point(12, 12), 7.8, 7.8);
                        dc.DrawGeometry(null, P(mix.R, mix.G, mix.B, 2.0 * k), G("M8.4,8.4 L15.6,15.6 M15.6,8.4 L8.4,15.6"));
                        break;
                    }
                case StageKind.Attenuator:
                    {
                        var attPen = P(att.R, att.G, att.B, 1.95 * k);
                        if (attenuatorType.IsTunable())
                        {
                            dc.DrawGeometry(null, P(att.R, att.G, att.B, 1.9 * k), G("M4,15.2 L6.1,11.0 L10.0,19.4 L14.0,11.0 L17.9,19.4 L20,15.2"));
                            dc.DrawGeometry(null, P(att.R, att.G, att.B, 1.75 * k), G("M9.2,8.4 L16.8,2.4 M12.4,2.4 H16.8 V6.8"));
                        }
                        else
                        {
                            dc.DrawGeometry(null, attPen, G("M4,12 L6.1,7.2 L10.0,16.8 L14.0,7.2 L17.9,16.8 L20,12"));
                        }
                        break;
                    }
                case StageKind.Equalizer:
                    {
                        dc.DrawGeometry(B(glowAlpha, fil.R, fil.G, fil.B), null, G("M3.5,15.5 H6 L18,8 H20.5 V18.5 H3.5 Z"));
                        dc.DrawLine(dimPen, new Point(3.5, 18.5), new Point(20.5, 18.5));
                        dc.DrawGeometry(null, P(fil.R, fil.G, fil.B, 2.0 * k), G("M3.5,15.5 H6 L18,8 H20.5"));
                        break;
                    }
                case StageKind.Switch:
                    {
                        var rtPen = P(rt.R, rt.G, rt.B, 1.95 * k);
                        if (switchType == SwitchType.Spst)
                        {
                            dc.DrawLine(rtPen, new Point(4.8, 12), new Point(16.6, 6.8));
                            dc.DrawEllipse(inkBrush, null, new Point(4.8, 12), 1.95, 1.95);
                            dc.DrawEllipse(inkBrush, null, new Point(19.2, 12), 1.85, 1.85);
                        }
                        else
                        {
                            Point[] contacts = switchType switch
                            {
                                SwitchType.Sp4t => [new(16.6, 4.2), new(19.0, 9.2), new(19.0, 14.8), new(16.6, 19.8)],
                                SwitchType.Sp6t => [new(16.0, 3.6), new(18.0, 6.6), new(19.2, 10.2), new(19.2, 13.8), new(18.0, 17.4), new(16.0, 20.4)],
                                _ => [new(18.6, 6.5), new(18.6, 17.5)]
                            };
                            double cr = switchType switch
                            {
                                SwitchType.Sp6t => 1.25,
                                SwitchType.Sp4t => 1.5,
                                _ => 1.85
                            };
                            dc.DrawLine(rtPen, new Point(4.8, 12), contacts[0]);
                            dc.DrawEllipse(inkBrush, null, new Point(4.8, 12), 1.95, 1.95);
                            for (int i = 0; i < contacts.Length; i++)
                                dc.DrawEllipse(i == 0 ? inkBrush : dimBrush, null, contacts[i], cr, cr);
                        }
                        break;
                    }
                case StageKind.Splitter:
                    {
                        double sw = splitterType switch
                        {
                            SplitterType.Way8 => 1.55,
                            SplitterType.Way4 => 1.75,
                            _ => 1.95
                        };
                        var rtPen = P(rt.R, rt.G, rt.B, sw * k);
                        string branches = splitterType switch
                        {
                            SplitterType.Way3 => "M5,12 H20.5 M5,12 C10,12 10.5,5.5 15.5,5.5 H20.5 M5,12 C10,12 10.5,18.5 15.5,18.5 H20.5",
                            SplitterType.Way4 => "M5,12 C10,12 10.5,4.5 15.5,4.5 H20.5 M5,12 C10,12 10.5,9.5 15.5,9.5 H20.5 M5,12 C10,12 10.5,14.5 15.5,14.5 H20.5 M5,12 C10,12 10.5,19.5 15.5,19.5 H20.5",
                            SplitterType.Way8 => "M5,12 H20.5 M5,12 C10,12 10.5,4 15.5,4 H20.5 M5,12 C10,12 10.5,8 15.5,8 H20.5 M5,12 C10,12 10.5,16 15.5,16 H20.5 M5,12 C10,12 10.5,20 15.5,20 H20.5",
                            _ => "M5,12 C10,12 10.5,6.5 15.5,6.5 H20.5 M5,12 C10,12 10.5,17.5 15.5,17.5 H20.5"
                        };
                        dc.DrawGeometry(null, rtPen, G(branches));
                        dc.DrawEllipse(B(rt.R, rt.G, rt.B), null, new Point(5.0, 12), 2.0, 2.0);
                        break;
                    }
                case StageKind.Coupler:
                    {
                        dc.DrawLine(P(ink.R, ink.G, ink.B, 1.65 * k), new Point(3.5, 7.5), new Point(20.5, 7.5));
                        dc.DrawGeometry(null, P(ink.R, ink.G, ink.B, 1.45 * k), G("M17.5,14 V16.8 M15,16.8 H20 M16.3,19.2 H18.7"));
                        dc.DrawGeometry(null, P(rt.R, rt.G, rt.B, 1.95 * k), G("M4.6,18.5 L8.0,14 H17.5"));
                        dc.DrawEllipse(B(rt.R, rt.G, rt.B), null, new Point(4.6, 18.5), 1.85, 1.85);
                        break;
                    }
                case StageKind.Limiter:
                    {
                        var threshPen = P(dim.R, dim.G, dim.B, 1.4 * k, dotted: true);
                        dc.DrawLine(threshPen, new Point(3.5, 7), new Point(20.5, 7));
                        dc.DrawLine(threshPen, new Point(3.5, 17), new Point(20.5, 17));
                        dc.DrawGeometry(null, P(lim.R, lim.G, lim.B, 2.0 * k), G("M3.5,12 Q5,7 7,7 H9.2 C11.1,7 12.9,17 14.8,17 H17 Q19,17 20.5,12"));
                        break;
                    }
                case StageKind.Cable:
                    {
                        // Closed coaxial shield cylinder (Option B, no external protruding leads)
                        var shieldFill = B(darkMode ? (byte)0x1F : (byte)0x14, rt.R, rt.G, rt.B);
                        var faceFill = darkMode ? B(0x15, 0x1C, 0x28) : B(0xFF, 0xFF, 0xFF);
                        var shieldPen = P(ink.R, ink.G, ink.B, 1.6 * k);
                        dc.DrawGeometry(shieldFill, shieldPen, G("M6.4,6.8 H17.2 C19.0,6.8 20.0,9.1 20.0,12 C20.0,14.9 19.0,17.2 17.2,17.2 H6.4"));
                        dc.DrawEllipse(faceFill, shieldPen, new Point(6.4, 12.0), 2.7, 5.2);
                        dc.DrawEllipse(B(rt.R, rt.G, rt.B), null, new Point(6.4, 12.0), 1.6, 1.6);
                        break;
                    }
            }
        }
        finally
        {
            dc.Pop();
            dc.Pop();
        }
    }
}
