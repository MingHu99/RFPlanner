using System.Globalization;
using System.Windows;
using System.Windows.Media;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Controls;

/// <summary>
/// High-DPI IEEE / microwave RF schematic vector icon renderer shared by the Custom Diagram
/// Palette, Interactive Canvas, and 2x Retina PNG / Clipboard export.
/// </summary>
public static class CustomDiagramSymbols
{
    private static readonly Typeface SegoeBold = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Dictionary<uint, SolidColorBrush> BrushCache = new();
    private static readonly Dictionary<(uint Color, int W10, bool Dashed), Pen> PenCache = new();

    private static (byte R, byte G, byte B) AdaptColor(byte r, byte g, byte b, bool darkMode)
    {
        if (!darkMode) return (r, g, b);
        uint rgb = ((uint)r << 16) | ((uint)g << 8) | b;
        return rgb switch
        {
            // Pastel fills -> rich dark surfaces
            0xFFFFFF => (0x0F, 0x17, 0x2A),
            0xF8FAFC => (0x1E, 0x29, 0x3B),
            0xFEF2F2 => (0x3B, 0x1A, 0x1F),
            0xEFF6FF => (0x17, 0x25, 0x3B),
            0xF0F9FF => (0x0F, 0x29, 0x3D),
            0xE0F2FE => (0x16, 0x3A, 0x54),
            0xF5F3FF => (0x25, 0x1C, 0x3D),
            0xFFFBEB => (0x36, 0x28, 0x12),
            0xECFDF5 => (0x11, 0x30, 0x26),
            0xFFF7ED => (0x38, 0x22, 0x13),
            0xEEF2FF => (0x1F, 0x22, 0x42),
            0xF0FDFA => (0x12, 0x31, 0x30),
            // Dark neutral strokes & text -> luminous slate
            0x0F172A => (0xE2, 0xE8, 0xF0),
            0x334155 => (0xCB, 0xD5, 0xE1),
            0x475569 => (0x94, 0xA3, 0xB8),
            0x64748B => (0x94, 0xA3, 0xB8),
            // Accent strokes & labels -> vibrant high-contrast dark-mode accents
            0x1D4ED8 => (0x60, 0xA5, 0xFA),
            0x2563EB => (0x60, 0xA5, 0xFA),
            0x0284C7 => (0x38, 0xBD, 0xF8),
            0x0369A1 => (0x38, 0xBD, 0xF8),
            0xDC2626 => (0xF8, 0x71, 0x71),
            0xB91C1C => (0xFC, 0xA5, 0xA5),
            0x7C3AED => (0xA7, 0x8B, 0xFA),
            0x6D28D9 => (0xC4, 0xB5, 0xFD),
            0xD97706 => (0xFB, 0xBF, 0x24),
            0xB45309 => (0xFC, 0xD3, 0x4D),
            0xEA580C => (0xFB, 0x92, 0x3C),
            0xC2410C => (0xFD, 0xBA, 0x74),
            0x059669 => (0x34, 0xD3, 0x99),
            0x047857 => (0x6E, 0xE7, 0xB7),
            0x4F46E5 => (0x81, 0x8C, 0xF8),
            0x3730A3 => (0xA5, 0xB4, 0xFC),
            0x0D9488 => (0x2D, 0xD4, 0xBF),
            0x0F766E => (0x5E, 0xEA, 0xD4),
            _ => (r, g, b)
        };
    }

    private static SolidColorBrush GetBrush(byte r, byte g, byte b, bool darkMode)
    {
        (r, g, b) = AdaptColor(r, g, b, darkMode);
        uint key = ((uint)r << 16) | ((uint)g << 8) | b;
        if (!BrushCache.TryGetValue(key, out var br))
        {
            br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            BrushCache[key] = br;
        }
        return br;
    }

    private static Pen GetPen(byte r, byte g, byte b, double w, bool dashed, bool darkMode)
    {
        (r, g, b) = AdaptColor(r, g, b, darkMode);
        uint cKey = ((uint)r << 16) | ((uint)g << 8) | b;
        var key = (cKey, (int)Math.Round(w * 10.0), dashed);
        if (!PenCache.TryGetValue(key, out var pen))
        {
            pen = new Pen(GetBrush(r, g, b, darkMode: false), w)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            if (dashed) pen.DashStyle = new DashStyle([3.5, 2.5], 0);
            pen.Freeze();
            PenCache[key] = pen;
        }
        return pen;
    }

    private static void DrawCenteredText(DrawingContext dc, string text, double cx, double cy, double size, Brush brush, double dpi, bool counterFlipH = false)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, SegoeBold, Math.Ceiling(size - 1e-6), brush, null, TextFormattingMode.Display, dpi);
        if (counterFlipH)
            dc.PushTransform(new ScaleTransform(-1.0, 1.0, cx, cy));
        dc.DrawText(ft, new Point(cx - ft.Width * 0.5, cy - ft.Height * 0.5));
        if (counterFlipH)
            dc.Pop();
    }

    private static void DrawSmallArrow(DrawingContext dc, Point from, Point to, Pen pen)
    {
        dc.DrawLine(pen, from, to);
        Vector v = to - from;
        if (v.Length < 1e-3) return;
        v.Normalize();
        Vector perp = new(-v.Y, v.X);
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(to, true, true);
            ctx.LineTo(to - v * 5.2 + perp * 2.7, false, false);
            ctx.LineTo(to - v * 5.2 - perp * 2.7, false, false);
        }
        geo.Freeze();
        dc.DrawGeometry(pen.Brush, null, geo);
    }

    /// <summary>Draws any standard RF symbol centered at (cx, cy) inside a ~44x32 logical coordinate box.</summary>
    public static void DrawSymbol(DrawingContext dc, DiagramSymbolKind sym, double cx, double cy, double dpi, double scale = 1.0, bool flipH = false, bool darkMode = false)
    {
        SolidColorBrush B(byte r, byte g, byte b) => GetBrush(r, g, b, darkMode);
        Pen P(byte r, byte g, byte b, double w = 1.6, bool dashed = false) => GetPen(r, g, b, w, dashed, darkMode);

        bool hasTx = Math.Abs(scale - 1.0) > 1e-3 || flipH;
        if (hasTx)
        {
            dc.PushTransform(new TranslateTransform(cx, cy));
            dc.PushTransform(new ScaleTransform(flipH ? -scale : scale, scale));
            cx = 0;
            cy = 0;
        }

        switch (sym)
        {
            case DiagramSymbolKind.Lna:
            case DiagramSymbolKind.Pa:
            case DiagramSymbolKind.Vga:
                {
                    bool isPa = sym == DiagramSymbolKind.Pa;
                    var fill = isPa ? B(0xFE, 0xF2, 0xF2) : B(0xEF, 0xF6, 0xFF);
                    var pen = isPa ? P(0xDC, 0x26, 0x26, 1.9) : P(0x1D, 0x4E, 0xD8, 1.9);
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 17, cy - 14), true, true);
                        ctx.LineTo(new Point(cx + 19, cy), true, false);
                        ctx.LineTo(new Point(cx - 17, cy + 14), true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(fill, pen, geo);
                    if (isPa)
                        DrawCenteredText(dc, "PA", cx - 5, cy, 8.2, B(0xDC, 0x26, 0x26), dpi, flipH);
                    if (sym == DiagramSymbolKind.Vga)
                        DrawSmallArrow(dc, new Point(cx - 12, cy + 13), new Point(cx + 12, cy - 13), P(0x02, 0x84, 0xC7, 1.5));
                    break;
                }

            case DiagramSymbolKind.Mixer:
                {
                    const double r = 14.5, d = 10.2;
                    dc.DrawEllipse(B(0xF0, 0xF9, 0xFF), P(0x02, 0x84, 0xC7, 1.9), new Point(cx, cy), r, r);
                    var xPen = P(0x02, 0x84, 0xC7, 1.7);
                    dc.DrawLine(xPen, new Point(cx - d, cy - d), new Point(cx + d, cy + d));
                    dc.DrawLine(xPen, new Point(cx - d, cy + d), new Point(cx + d, cy - d));
                    break;
                }

            case DiagramSymbolKind.Multiplier:
                {
                    dc.DrawRoundedRectangle(B(0xF0, 0xF9, 0xFF), P(0x02, 0x84, 0xC7, 1.8), new Rect(cx - 18, cy - 13, 36, 26), 5, 5);
                    DrawCenteredText(dc, "×N", cx, cy, 11.0, B(0x02, 0x84, 0xC7), dpi, flipH);
                    break;
                }

            case DiagramSymbolKind.Divider:
                {
                    dc.DrawRoundedRectangle(B(0xF5, 0xF3, 0xFF), P(0x7C, 0x3A, 0xED, 1.8), new Rect(cx - 18, cy - 13, 36, 26), 5, 5);
                    DrawCenteredText(dc, "÷N", cx, cy, 11.0, B(0x7C, 0x3A, 0xED), dpi, flipH);
                    break;
                }

            case DiagramSymbolKind.Detector:
                {
                    dc.DrawRoundedRectangle(B(0xF8, 0xFA, 0xFC), P(0x33, 0x41, 0x55, 1.7), new Rect(cx - 19, cy - 13, 38, 26), 5, 5);
                    var dPen = P(0x02, 0x84, 0xC7, 1.7);
                    dc.DrawLine(dPen, new Point(cx - 13, cy), new Point(cx - 6, cy));
                    dc.DrawLine(dPen, new Point(cx + 6, cy), new Point(cx + 13, cy));
                    var tri = new StreamGeometry();
                    using (var ctx = tri.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 6, cy - 6.5), true, true);
                        ctx.LineTo(new Point(cx + 5, cy), true, false);
                        ctx.LineTo(new Point(cx - 6, cy + 6.5), true, false);
                    }
                    tri.Freeze();
                    dc.DrawGeometry(B(0xE0, 0xF2, 0xFE), dPen, tri);
                    dc.DrawLine(dPen, new Point(cx + 6, cy - 6.5), new Point(cx + 6, cy + 6.5));
                    break;
                }

            case DiagramSymbolKind.Bpf:
            case DiagramSymbolKind.Lpf:
            case DiagramSymbolKind.Hpf:
                {
                    dc.DrawRoundedRectangle(B(0xF8, 0xFA, 0xFC), P(0x0F, 0x17, 0x2A, 1.7), new Rect(cx - 19, cy - 14, 38, 28), 4.5, 4.5);
                    bool passTop = sym == DiagramSymbolKind.Hpf;
                    bool passMid = sym == DiagramSymbolKind.Bpf;
                    bool passBot = sym == DiagramSymbolKind.Lpf;
                    void Wave(double wy, bool pass)
                    {
                        var pen = pass ? P(0x02, 0x84, 0xC7, 1.75) : P(0x94, 0xA3, 0xB8, 1.2);
                        var geo = new StreamGeometry();
                        using (var ctx = geo.Open())
                        {
                            ctx.BeginFigure(new Point(cx - 12, wy), false, false);
                            ctx.QuadraticBezierTo(new Point(cx - 6, wy - 3.8), new Point(cx, wy), true, false);
                            ctx.QuadraticBezierTo(new Point(cx + 6, wy + 3.8), new Point(cx + 12, wy), true, false);
                        }
                        geo.Freeze();
                        dc.DrawGeometry(null, pen, geo);
                        if (!pass)
                            dc.DrawLine(P(0x64, 0x74, 0x8B, 1.3), new Point(cx - 3.6, wy + 2.6), new Point(cx + 3.6, wy - 2.6));
                    }
                    Wave(cy - 7, passTop);
                    Wave(cy, passMid);
                    Wave(cy + 7, passBot);
                    break;
                }

            case DiagramSymbolKind.SwitchFilterBank:
                {
                    dc.DrawRoundedRectangle(B(0xF8, 0xFA, 0xFC), P(0x0F, 0x17, 0x2A, 1.7), new Rect(cx - 20, cy - 14, 40, 28), 4.5, 4.5);
                    var actPen = P(0x02, 0x84, 0xC7, 1.65);
                    var dimPen = P(0x94, 0xA3, 0xB8, 1.1);
                    dc.DrawEllipse(B(0x02, 0x84, 0xC7), null, new Point(cx - 14.5, cy), 2.0, 2.0);
                    dc.DrawEllipse(B(0x02, 0x84, 0xC7), null, new Point(cx + 14.5, cy), 2.0, 2.0);
                    double[] ys = [cy - 7.5, cy, cy + 7.5];
                    for (int i = 0; i < 3; i++)
                    {
                        var p = i == 1 ? actPen : dimPen;
                        dc.DrawLine(p, new Point(cx - 14.5, cy), new Point(cx - 7, ys[i]));
                        dc.DrawLine(p, new Point(cx + 7, ys[i]), new Point(cx + 14.5, cy));
                        dc.DrawRoundedRectangle(i == 1 ? B(0xE0, 0xF2, 0xFE) : B(0xFF, 0xFF, 0xFF), p, new Rect(cx - 7, ys[i] - 2.6, 14, 5.2), 1.4, 1.4);
                    }
                    break;
                }

            case DiagramSymbolKind.Attenuator:
            case DiagramSymbolKind.Dsa:
                {
                    dc.DrawRoundedRectangle(B(0xFF, 0xFB, 0xEB), P(0xD9, 0x77, 0x06, 1.7), new Rect(cx - 19, cy - 13, 38, 26), 4.5, 4.5);
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 13, cy), false, false);
                        ctx.PolyLineTo([
                            new Point(cx - 8, cy - 5.5), new Point(cx - 3, cy + 5.5),
                            new Point(cx + 2, cy - 5.5), new Point(cx + 7, cy + 5.5), new Point(cx + 13, cy)
                        ], true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, P(0xB4, 0x53, 0x09, 1.65), geo);
                    if (sym == DiagramSymbolKind.Dsa)
                        DrawSmallArrow(dc, new Point(cx - 10, cy + 10.5), new Point(cx + 10, cy - 10.5), P(0xB4, 0x53, 0x09, 1.4));
                    break;
                }

            case DiagramSymbolKind.Switch:
                {
                    dc.DrawRoundedRectangle(B(0xF8, 0xFA, 0xFC), P(0x33, 0x41, 0x55, 1.7), new Rect(cx - 19, cy - 13, 38, 26), 4.5, 4.5);
                    dc.DrawEllipse(B(0x02, 0x84, 0xC7), null, new Point(cx - 10, cy), 2.4, 2.4);
                    dc.DrawEllipse(B(0x02, 0x84, 0xC7), null, new Point(cx + 10, cy - 5.5), 2.4, 2.4);
                    dc.DrawEllipse(B(0x94, 0xA3, 0xB8), null, new Point(cx + 10, cy + 5.5), 2.4, 2.4);
                    dc.DrawLine(P(0x02, 0x84, 0xC7, 1.8), new Point(cx - 10, cy), new Point(cx + 10, cy - 5.5));
                    break;
                }

            case DiagramSymbolKind.Splitter:
                {
                    dc.DrawRoundedRectangle(B(0xF8, 0xFA, 0xFC), P(0x33, 0x41, 0x55, 1.7), new Rect(cx - 19, cy - 13, 38, 26), 4.5, 4.5);
                    var spPen = P(0x02, 0x84, 0xC7, 1.75);
                    dc.DrawLine(spPen, new Point(cx - 13, cy), new Point(cx - 2, cy));
                    dc.DrawLine(spPen, new Point(cx - 2, cy), new Point(cx + 12, cy - 7));
                    dc.DrawLine(spPen, new Point(cx - 2, cy), new Point(cx + 12, cy + 7));
                    break;
                }

            case DiagramSymbolKind.Coupler:
                {
                    dc.DrawRoundedRectangle(B(0xF8, 0xFA, 0xFC), P(0x33, 0x41, 0x55, 1.7), new Rect(cx - 19, cy - 13, 38, 26), 4.5, 4.5);
                    dc.DrawLine(P(0x0F, 0x17, 0x2A, 1.8), new Point(cx - 13, cy - 4.5), new Point(cx + 13, cy - 4.5));
                    dc.DrawLine(P(0x02, 0x84, 0xC7, 1.65), new Point(cx - 13, cy + 5.5), new Point(cx + 13, cy + 5.5));
                    var diag = P(0x02, 0x84, 0xC7, 1.3);
                    dc.DrawLine(diag, new Point(cx - 5, cy - 4.5), new Point(cx - 1, cy + 5.5));
                    dc.DrawLine(diag, new Point(cx + 1, cy - 4.5), new Point(cx + 5, cy + 5.5));
                    break;
                }

            case DiagramSymbolKind.Isolator:
                {
                    // IEEE standard microwave isolator: unidirectional arrow block + bottom 50Ω matched load stub
                    dc.DrawRoundedRectangle(B(0xF8, 0xFA, 0xFC), P(0x0F, 0x17, 0x2A, 1.75), new Rect(cx - 19, cy - 12.5, 38, 23), 4.5, 4.5);
                    DrawSmallArrow(dc, new Point(cx - 12.5, cy - 1.0), new Point(cx + 12.5, cy - 1.0), P(0x02, 0x84, 0xC7, 2.0));
                    // 50Ω matched termination port stub at bottom center
                    var termPen = P(0x47, 0x55, 0x69, 1.45);
                    dc.DrawLine(termPen, new Point(cx, cy + 10.5), new Point(cx, cy + 14.5));
                    dc.DrawLine(termPen, new Point(cx - 5.5, cy + 14.5), new Point(cx + 5.5, cy + 14.5));
                    dc.DrawLine(termPen, new Point(cx - 3.0, cy + 16.8), new Point(cx + 3.0, cy + 16.8));
                    break;
                }

            case DiagramSymbolKind.Circulator:
                {
                    // IEEE standard 3-port circulator: concentric 270° clockwise arc strictly inside outer circle
                    const double rOuter = 14.0;
                    const double rArc = 7.5;
                    dc.DrawEllipse(B(0xF8, 0xFA, 0xFC), P(0x0F, 0x17, 0x2A, 1.75), new Point(cx, cy), rOuter, rOuter);
                    var arcPen = P(0x02, 0x84, 0xC7, 1.85);
                    // Exact concentric arc from +135° (lower-left) clockwise 270° through top to +45° (lower-right)
                    double d45 = rArc * 0.70710678;
                    var startPt = new Point(cx - d45, cy + d45);
                    var endPt = new Point(cx + d45, cy + d45);
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(startPt, false, false);
                        ctx.ArcTo(endPt, new Size(rArc, rArc), 0, isLargeArc: true, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, arcPen, geo);
                    // Clockwise tangent arrowhead at +45° pointing down-left along circle tangent
                    DrawSmallArrow(dc, new Point(endPt.X + 2.0, endPt.Y - 2.0), new Point(endPt.X - 1.2, endPt.Y + 1.2), arcPen);
                    break;
                }

            case DiagramSymbolKind.Equalizer:
                {
                    dc.DrawRoundedRectangle(B(0xF8, 0xFA, 0xFC), P(0x33, 0x41, 0x55, 1.7), new Rect(cx - 19, cy - 13, 38, 26), 4.5, 4.5);
                    dc.DrawLine(P(0x02, 0x84, 0xC7, 1.8), new Point(cx - 11, cy + 6), new Point(cx + 11, cy - 6));
                    DrawCenteredText(dc, "EQ", cx + 5, cy + 6.5, 7.5, B(0x47, 0x55, 0x69), dpi, flipH);
                    break;
                }

            case DiagramSymbolKind.Limiter:
                {
                    dc.DrawRoundedRectangle(B(0xFE, 0xF2, 0xF2), P(0xDC, 0x26, 0x26, 1.7), new Rect(cx - 19, cy - 13, 38, 26), 4.5, 4.5);
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 12, cy + 6.5), false, false);
                        ctx.PolyLineTo([new Point(cx - 5, cy + 6.5), new Point(cx + 5, cy - 6.5), new Point(cx + 12, cy - 6.5)], true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, P(0xDC, 0x26, 0x26, 1.8), geo);
                    break;
                }

            case DiagramSymbolKind.PhaseShifter:
                {
                    dc.DrawEllipse(B(0xF5, 0xF3, 0xFF), P(0x7C, 0x3A, 0xED, 1.8), new Point(cx, cy), 13.5, 13.5);
                    DrawCenteredText(dc, "φ", cx, cy - 1, 13.5, B(0x6D, 0x28, 0xD9), dpi, flipH);
                    DrawSmallArrow(dc, new Point(cx - 11, cy + 11), new Point(cx + 11, cy - 11), P(0x7C, 0x3A, 0xED, 1.4));
                    break;
                }

            case DiagramSymbolKind.Antenna:
                {
                    var mastPen = P(0x0F, 0x17, 0x2A, 1.8);
                    var radPen = P(0x02, 0x84, 0xC7, 1.9);
                    dc.DrawLine(mastPen, new Point(cx, cy + 13), new Point(cx, cy - 12));
                    dc.DrawLine(radPen, new Point(cx - 12, cy - 12), new Point(cx, cy + 1));
                    dc.DrawLine(radPen, new Point(cx + 12, cy - 12), new Point(cx, cy + 1));
                    dc.DrawLine(radPen, new Point(cx - 12, cy - 12), new Point(cx + 12, cy - 12));
                    break;
                }

            case DiagramSymbolKind.LoSource:
                {
                    dc.DrawEllipse(B(0xEF, 0xF6, 0xFF), P(0x02, 0x84, 0xC7, 1.85), new Point(cx, cy), 14.0, 14.0);
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 8.5, cy), false, false);
                        ctx.QuadraticBezierTo(new Point(cx - 4.2, cy - 7.5), new Point(cx, cy), true, false);
                        ctx.QuadraticBezierTo(new Point(cx + 4.2, cy + 7.5), new Point(cx + 8.5, cy), true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, P(0x02, 0x84, 0xC7, 1.85), geo);
                    break;
                }

            case DiagramSymbolKind.CrystalRef:
                {
                    var p = P(0x05, 0x96, 0x69, 1.75);
                    dc.DrawLine(p, new Point(cx - 16, cy), new Point(cx - 8, cy));
                    dc.DrawLine(p, new Point(cx + 8, cy), new Point(cx + 16, cy));
                    dc.DrawLine(p, new Point(cx - 8, cy - 9), new Point(cx - 8, cy + 9));
                    dc.DrawLine(p, new Point(cx + 8, cy - 9), new Point(cx + 8, cy + 9));
                    dc.DrawRoundedRectangle(B(0xEC, 0xFD, 0xF5), p, new Rect(cx - 4.5, cy - 10, 9, 20), 1.5, 1.5);
                    break;
                }

            case DiagramSymbolKind.RfPort:
                {
                    dc.DrawRoundedRectangle(B(0xEF, 0xF6, 0xFF), P(0x3B, 0x82, 0xF6, 1.6), new Rect(cx - 18, cy - 10, 36, 20), 6, 6);
                    DrawCenteredText(dc, "PORT", cx, cy, 8.5, B(0x1D, 0x4E, 0xD8), dpi, flipH);
                    break;
                }

            case DiagramSymbolKind.Load50:
                {
                    var p = P(0x33, 0x41, 0x55, 1.65);
                    dc.DrawLine(p, new Point(cx, cy - 13), new Point(cx, cy - 8));
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(cx, cy - 8), false, false);
                        ctx.PolyLineTo([
                            new Point(cx + 4.5, cy - 5.5), new Point(cx - 4.5, cy - 2),
                            new Point(cx + 4.5, cy + 1.5), new Point(cx - 4.5, cy + 5), new Point(cx, cy + 7.5)
                        ], true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, p, geo);
                    dc.DrawLine(p, new Point(cx, cy + 7.5), new Point(cx, cy + 10));
                    dc.DrawLine(p, new Point(cx - 8, cy + 10), new Point(cx + 8, cy + 10));
                    dc.DrawLine(p, new Point(cx - 5, cy + 13), new Point(cx + 5, cy + 13));
                    break;
                }

            case DiagramSymbolKind.SubBlock:
                {
                    dc.DrawRoundedRectangle(B(0xF0, 0xF9, 0xFF), P(0x02, 0x84, 0xC7, 1.7), new Rect(cx - 19, cy - 12, 38, 24), 6, 6);
                    DrawCenteredText(dc, "BLK", cx, cy, 8.5, B(0x03, 0x69, 0xA1), dpi, flipH);
                    break;
                }

            case DiagramSymbolKind.Note:
                {
                    dc.DrawRoundedRectangle(B(0xFF, 0xFB, 0xEB), P(0xD9, 0x77, 0x06, 1.5), new Rect(cx - 18, cy - 11, 36, 22), 5, 5);
                    DrawCenteredText(dc, "Aa", cx, cy, 10.5, B(0xB4, 0x53, 0x09), dpi, flipH);
                    break;
                }

            case DiagramSymbolKind.PowerDist:
                {
                    // Power distribution bus bar with 3 output branches + lightning accent
                    dc.DrawRoundedRectangle(B(0xFE, 0xF2, 0xF2), P(0xDC, 0x26, 0x26, 1.75), new Rect(cx - 19, cy - 13, 38, 26), 5, 5);
                    var p = P(0xB9, 0x1C, 0x1C, 1.65);
                    dc.DrawLine(p, new Point(cx - 13, cy), new Point(cx - 3, cy));
                    dc.DrawLine(p, new Point(cx - 3, cy - 7), new Point(cx - 3, cy + 7));
                    dc.DrawLine(p, new Point(cx - 3, cy - 7), new Point(cx + 12, cy - 7));
                    dc.DrawLine(p, new Point(cx - 3, cy), new Point(cx + 12, cy));
                    dc.DrawLine(p, new Point(cx - 3, cy + 7), new Point(cx + 12, cy + 7));
                    dc.DrawEllipse(B(0xDC, 0x26, 0x26), null, new Point(cx - 3, cy), 2.2, 2.2);
                    dc.DrawEllipse(B(0xDC, 0x26, 0x26), null, new Point(cx + 12, cy - 7), 1.8, 1.8);
                    dc.DrawEllipse(B(0xDC, 0x26, 0x26), null, new Point(cx + 12, cy), 1.8, 1.8);
                    dc.DrawEllipse(B(0xDC, 0x26, 0x26), null, new Point(cx + 12, cy + 7), 1.8, 1.8);
                    break;
                }

            case DiagramSymbolKind.DcDcConv:
                {
                    // Standard power-electronics DC/DC converter block with diagonal split
                    dc.DrawRoundedRectangle(B(0xFF, 0xF7, 0xED), P(0xEA, 0x58, 0x0C, 1.75), new Rect(cx - 19, cy - 13, 38, 26), 5, 5);
                    dc.DrawLine(P(0xEA, 0x58, 0x0C, 1.3), new Point(cx - 14, cy + 9.5), new Point(cx + 14, cy - 9.5));
                    DrawCenteredText(dc, "DC", cx - 8.5, cy - 5.5, 7.6, B(0xC2, 0x41, 0x0C), dpi, flipH);
                    DrawCenteredText(dc, "DC", cx + 8.5, cy + 5.5, 7.6, B(0xC2, 0x41, 0x0C), dpi, flipH);
                    break;
                }

            case DiagramSymbolKind.LdoReg:
                {
                    // Linear low-dropout regulator icon
                    dc.DrawRoundedRectangle(B(0xFF, 0xFB, 0xEB), P(0xD9, 0x77, 0x06, 1.75), new Rect(cx - 19, cy - 13, 38, 26), 5, 5);
                    DrawCenteredText(dc, "LDO", cx, cy - 1.5, 9.2, B(0xB4, 0x53, 0x09), dpi, flipH);
                    var rail = P(0xD9, 0x77, 0x06, 1.4);
                    dc.DrawLine(rail, new Point(cx - 11, cy + 7), new Point(cx + 11, cy + 7));
                    break;
                }

            case DiagramSymbolKind.PowerMonitor:
                {
                    // Voltage / Current / Temperature telemetry monitor
                    dc.DrawRoundedRectangle(B(0xEC, 0xFD, 0xF5), P(0x05, 0x96, 0x69, 1.75), new Rect(cx - 19, cy - 13, 38, 26), 5, 5);
                    var wave = new StreamGeometry();
                    using (var ctx = wave.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 13, cy + 1), false, false);
                        ctx.PolyLineTo([
                            new Point(cx - 7, cy + 1), new Point(cx - 4, cy - 7),
                            new Point(cx + 1, cy + 6), new Point(cx + 5, cy - 3),
                            new Point(cx + 8, cy + 1), new Point(cx + 13, cy + 1)
                        ], true, false);
                    }
                    wave.Freeze();
                    dc.DrawGeometry(null, P(0x05, 0x96, 0x69, 1.65), wave);
                    DrawCenteredText(dc, "V/I/T", cx, cy + 8.5, 6.2, B(0x04, 0x78, 0x57), dpi, flipH);
                    break;
                }

            case DiagramSymbolKind.McuCtrl:
                {
                    // QFP Microcontroller IC package with perimeter pins
                    var pinPen = P(0x4F, 0x46, 0xE5, 1.35);
                    for (int i = -1; i <= 1; i++)
                    {
                        double off = i * 6.0;
                        dc.DrawLine(pinPen, new Point(cx + off, cy - 15), new Point(cx + off, cy - 10.5));
                        dc.DrawLine(pinPen, new Point(cx + off, cy + 10.5), new Point(cx + off, cy + 15));
                        dc.DrawLine(pinPen, new Point(cx - 17, cy + off * 0.8), new Point(cx - 12.5, cy + off * 0.8));
                        dc.DrawLine(pinPen, new Point(cx + 12.5, cy + off * 0.8), new Point(cx + 17, cy + off * 0.8));
                    }
                    dc.DrawRoundedRectangle(B(0xEE, 0xF2, 0xFF), P(0x4F, 0x46, 0xE5, 1.75), new Rect(cx - 12.5, cy - 10.5, 25, 21), 3.5, 3.5);
                    DrawCenteredText(dc, "MCU", cx, cy, 8.2, B(0x37, 0x30, 0xA3), dpi, flipH);
                    break;
                }

            case DiagramSymbolKind.FpgaCtrl:
                {
                    // High-pin-count FPGA IC package with dense pins
                    var pinPen = P(0x0D, 0x94, 0x88, 1.25);
                    double[] offs = [-7.5, -2.5, 2.5, 7.5];
                    foreach (double off in offs)
                    {
                        dc.DrawLine(pinPen, new Point(cx + off, cy - 15), new Point(cx + off, cy - 10.5));
                        dc.DrawLine(pinPen, new Point(cx + off, cy + 10.5), new Point(cx + off, cy + 15));
                    }
                    for (int i = -1; i <= 1; i++)
                    {
                        double yOff = i * 5.0;
                        dc.DrawLine(pinPen, new Point(cx - 17.5, cy + yOff), new Point(cx - 13.5, cy + yOff));
                        dc.DrawLine(pinPen, new Point(cx + 13.5, cy + yOff), new Point(cx + 17.5, cy + yOff));
                    }
                    dc.DrawRoundedRectangle(B(0xF0, 0xFD, 0xFA), P(0x0D, 0x94, 0x88, 1.75), new Rect(cx - 13.5, cy - 10.5, 27, 21), 3.5, 3.5);
                    DrawCenteredText(dc, "FPGA", cx, cy, 7.6, B(0x0F, 0x76, 0x6E), dpi, flipH);
                    break;
                }

            case DiagramSymbolKind.PllSynth:
                {
                    // Phase-Locked Loop frequency synthesizer block
                    dc.DrawRoundedRectangle(B(0xF5, 0xF3, 0xFF), P(0x7C, 0x3A, 0xED, 1.75), new Rect(cx - 19, cy - 13, 38, 26), 5, 5);
                    DrawCenteredText(dc, "PLL", cx, cy - 3.0, 9.2, B(0x6D, 0x28, 0xD9), dpi, flipH);
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 9, cy + 6.5), false, false);
                        ctx.QuadraticBezierTo(new Point(cx - 4.5, cy + 2.5), new Point(cx, cy + 6.5), true, false);
                        ctx.QuadraticBezierTo(new Point(cx + 4.5, cy + 10.5), new Point(cx + 9, cy + 6.5), true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, P(0x7C, 0x3A, 0xED, 1.5), geo);
                    break;
                }

            case DiagramSymbolKind.CommBus:
                {
                    // Bidirectional digital communication interface (SPI / CAN / RS422 / ETH)
                    dc.DrawRoundedRectangle(B(0xEF, 0xF6, 0xFF), P(0x25, 0x63, 0xEB, 1.75), new Rect(cx - 19, cy - 13, 38, 26), 5, 5);
                    var busPen = P(0x25, 0x63, 0xEB, 1.55);
                    DrawSmallArrow(dc, new Point(cx - 12, cy - 4.5), new Point(cx + 12, cy - 4.5), busPen);
                    DrawSmallArrow(dc, new Point(cx + 12, cy + 4.5), new Point(cx - 12, cy + 4.5), busPen);
                    break;
                }
        }

        if (hasTx)
        {
            dc.Pop();
            dc.Pop();
        }
    }
}

/// <summary>Compact vector thumbnail control for the Standard RF Symbol Palette.</summary>
public sealed class CustomSymbolThumb : FrameworkElement
{
    public DiagramSymbolKind Symbol { get; init; }

    public CustomSymbolThumb()
    {
        Width = 36;
        Height = 26;
        IsHitTestVisible = false;
        Loaded += (_, _) =>
        {
            Helpers.ThemeManager.ThemeChanged -= OnThemeChanged;
            Helpers.ThemeManager.ThemeChanged += OnThemeChanged;
        };
        Unloaded += (_, _) => Helpers.ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(Helpers.AppThemeMode _) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        CustomDiagramSymbols.DrawSymbol(dc, Symbol, ActualWidth * 0.5, ActualHeight * 0.5, dpi, scale: 0.72, darkMode: Helpers.ThemeManager.IsDark);
    }
}
