using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

/// <summary>
/// Lightweight vector S21 / S11 mini-curve preview for the Component Library detail drawer.
/// Supports Light/Dark precision themes, active operating-frequency hairline marker, and live hover readout.
/// </summary>
public sealed class S2pMiniPreviewCanvas : FrameworkElement
{
    private static readonly Typeface UiFont = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface UiBold = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private Touchstone2Port? _s2p;
    private double? _markerFreqMhz;
    private Point? _hoverPt;

    public S2pMiniPreviewCanvas()
    {
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        MouseMove += (_, e) => { _hoverPt = e.GetPosition(this); InvalidateVisual(); };
        MouseLeave += (_, _) => { _hoverPt = null; InvalidateVisual(); };
    }

    private void OnThemeChanged(AppThemeMode _) => InvalidateVisual();

    public void SetData(Touchstone2Port? s2p, double? operatingFreqMhz = null)
    {
        _s2p = s2p;
        _markerFreqMhz = operatingFreqMhz is double f && double.IsFinite(f) && f > 0.0 ? f : null;
        _hoverPt = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 80 || h < 60) return;

        bool dark = ThemeManager.IsDark;
        var bg = FreezeBrush(dark ? Color.FromRgb(0x11, 0x17, 0x22) : Color.FromRgb(0xF8, 0xFA, 0xFC));
        var borderPen = FreezePen(dark ? Color.FromRgb(0x28, 0x33, 0x47) : Color.FromRgb(0xE2, 0xE8, 0xF0), 1.0);
        var gridPen = FreezePen(dark ? Color.FromArgb(130, 0x33, 0x41, 0x55) : Color.FromArgb(160, 0xCB, 0xD5, 0xE1), 0.8);
        var ink = FreezeBrush(dark ? Color.FromRgb(0xE2, 0xE8, 0xF0) : Color.FromRgb(0x0F, 0x17, 0x2A));
        var muted = FreezeBrush(dark ? Color.FromRgb(0x94, 0xA3, 0xB8) : Color.FromRgb(0x47, 0x55, 0x69));
        Color s21Col = dark ? Color.FromRgb(0x38, 0xBD, 0xF8) : Color.FromRgb(0x02, 0x84, 0xC7);
        Color s11Col = dark ? Color.FromRgb(0xFB, 0xBF, 0x24) : Color.FromRgb(0xD9, 0x77, 0x06);
        Color opCol = dark ? Color.FromRgb(0x34, 0xD3, 0x99) : Color.FromRgb(0x05, 0x96, 0x69);

        dc.DrawRoundedRectangle(bg, borderPen, new Rect(0.5, 0.5, w - 1, h - 1), 6, 6);

        if (_s2p == null || _s2p.Points.Count < 2)
            return;

        var pts = _s2p.Points;
        double fMin = pts[0].FreqMhz;
        double fMax = pts[^1].FreqMhz;
        double fSpan = Math.Max(fMax - fMin, 1e-6);

        double padL = 34.0, padR = 8.0, padT = 20.0, padB = 18.0;
        double plotW = Math.Max(w - padL - padR, 20.0);
        double plotH = Math.Max(h - padT - padB, 20.0);

        double yMin = double.PositiveInfinity, yMax = double.NegativeInfinity;
        double s21Min = double.PositiveInfinity, s21Max = double.NegativeInfinity, s11Worst = double.NegativeInfinity;
        for (int i = 0; i < pts.Count; i++)
        {
            double g21 = S2pPoint.ComplexDb(pts[i].S21);
            double g11 = S2pPoint.ComplexDb(pts[i].S11);
            if (double.IsFinite(g21))
            {
                if (g21 < s21Min) s21Min = g21;
                if (g21 > s21Max) s21Max = g21;
                if (g21 < yMin) yMin = g21;
                if (g21 > yMax) yMax = g21;
            }
            if (double.IsFinite(g11))
            {
                if (g11 > s11Worst) s11Worst = g11;
                double clamped11 = Math.Max(g11, -45.0);
                if (clamped11 < yMin) yMin = clamped11;
                if (clamped11 > yMax) yMax = clamped11;
            }
        }
        if (!double.IsFinite(yMin) || !double.IsFinite(yMax)) return;
        if (yMax - yMin < 6.0) { yMin -= 3.0; yMax += 3.0; }
        else { double pad = (yMax - yMin) * 0.1; yMin -= pad; yMax += pad; }
        yMin = Math.Floor(yMin / 5.0) * 5.0;
        yMax = Math.Ceiling(yMax / 5.0) * 5.0;
        double ySpan = Math.Max(yMax - yMin, 1.0);

        double MapX(double fMhz) => padL + Math.Clamp((fMhz - fMin) / fSpan, 0.0, 1.0) * plotW;
        double MapY(double db) => padT + (1.0 - Math.Clamp((db - yMin) / ySpan, 0.0, 1.0)) * plotH;

        // Subtle horizontal grid (top, mid, bottom)
        double yMid = 0.5 * (yMin + yMax);
        foreach (double yv in new[] { yMax, yMid, yMin })
        {
            double py = MapY(yv);
            dc.DrawLine(gridPen, new Point(padL, py), new Point(padL + plotW, py));
            var yFt = MakeText(yv.ToString("0", CultureInfo.InvariantCulture), 10.0, muted);
            dc.DrawText(yFt, new Point(Math.Max(2, padL - yFt.Width - 4), py - yFt.Height * 0.5));
        }

        // Operating point vertical hairline marker
        if (_markerFreqMhz is double fOp && fOp >= fMin && fOp <= fMax)
        {
            double mx = MapX(fOp);
            var mPen = FreezePen(opCol, 1.1, dashed: true);
            dc.DrawLine(mPen, new Point(mx, padT), new Point(mx, padT + plotH));
        }

        // Downsample smoothly to <= 120 points for fast UI rendering
        int step = Math.Max(1, pts.Count / 120);
        void DrawCurve(Func<S2pPoint, double> valSelector, Color col, double width, bool dashed)
        {
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                bool started = false;
                for (int i = 0; i < pts.Count; i += step)
                {
                    double v = valSelector(pts[i]);
                    if (!double.IsFinite(v)) { started = false; continue; }
                    var p = new Point(MapX(pts[i].FreqMhz), MapY(v));
                    if (!started) { ctx.BeginFigure(p, false, false); started = true; }
                    else ctx.LineTo(p, true, false);
                }
                if ((pts.Count - 1) % step != 0)
                {
                    double vLast = valSelector(pts[^1]);
                    if (double.IsFinite(vLast) && started)
                        ctx.LineTo(new Point(MapX(pts[^1].FreqMhz), MapY(vLast)), true, false);
                }
            }
            geo.Freeze();
            dc.DrawGeometry(null, FreezePen(col, width, dashed), geo);
        }

        DrawCurve(p => S2pPoint.ComplexDb(p.S11), s11Col, 1.35, dashed: true);
        DrawCurve(p => S2pPoint.ComplexDb(p.S21), s21Col, 1.8, dashed: false);

        // Frequency endpoints
        var fLoFt = MakeText(CascadeEngine.FormatFreq(fMin), 10.0, muted);
        var fHiFt = MakeText(CascadeEngine.FormatFreq(fMax), 10.0, muted);
        dc.DrawText(fLoFt, new Point(padL, padT + plotH + 2));
        dc.DrawText(fHiFt, new Point(padL + plotW - fHiFt.Width, padT + plotH + 2));

        // Header readout: live hover or summary
        string header;
        if (_hoverPt is Point hp && hp.X >= padL && hp.X <= padL + plotW && hp.Y >= padT && hp.Y <= padT + plotH)
        {
            double hf = fMin + ((hp.X - padL) / plotW) * fSpan;
            var sample = _s2p.SampleAt(hf);
            double s21Db = S2pPoint.ComplexDb(sample.S21);
            double s11Db = S2pPoint.ComplexDb(sample.S11);
            double hx = MapX(hf);
            dc.DrawLine(FreezePen(s21Col, 0.9, dashed: true), new Point(hx, padT), new Point(hx, padT + plotH));
            dc.DrawEllipse(FreezeBrush(s21Col), null, new Point(hx, MapY(s21Db)), 3.0, 3.0);
            dc.DrawEllipse(FreezeBrush(s11Col), null, new Point(hx, MapY(s11Db)), 2.8, 2.8);
            double gamma = Math.Min(sample.S11.Magnitude, 0.999);
            double vswr = (1.0 + gamma) / Math.Max(1.0 - gamma, 1e-4);
            header = $"{CascadeEngine.FormatFreq(hf)} · S21 {s21Db:+0.0;-0.0;0.0} · S11 {s11Db:0.0} dB (VSWR {vswr:0.00})";
            var hFt = MakeText(header, 10.0, ink, bold: true);
            hFt.MaxTextWidth = Math.Max(w - 14, 40);
            hFt.MaxLineCount = 1;
            hFt.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(hFt, new Point(7, 3));
        }
        else
        {
            var l21 = MakeText($"S21 {s21Min:+0.0;-0.0;0.0}~{s21Max:+0.0;-0.0;0.0} dB", 10.0, FreezeBrush(s21Col), bold: true);
            dc.DrawText(l21, new Point(7, 3));
            if (double.IsFinite(s11Worst))
            {
                var l11 = MakeText($"S11 ≤ {s11Worst:0.0} dB", 10.0, FreezeBrush(s11Col), bold: true);
                double x11 = Math.Max(7 + l21.Width + 10, w - l11.Width - 7);
                if (x11 + l11.Width <= w - 4)
                    dc.DrawText(l11, new Point(x11, 3));
            }
        }
    }

    private FormattedText MakeText(string text, double size, Brush brush, bool bold = false)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            bold ? UiBold : UiFont, Math.Ceiling(size - 1e-6), brush, null, TextFormattingMode.Display, dpi);
    }

    private static SolidColorBrush FreezeBrush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static Pen FreezePen(Color c, double w, bool dashed = false)
    {
        var p = new Pen(FreezeBrush(c), w) { DashStyle = dashed ? DashStyles.Dash : DashStyles.Solid };
        p.Freeze();
        return p;
    }
}
