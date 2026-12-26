using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RFPlanner.Core.Engines;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

/// <summary>
/// Vector Smith Chart impedance/reflection renderer (constant-R circles, constant-X arcs, VSWR=2 ring,
/// S11 &amp; S22 Gamma(f) trajectories with interactive impedance/VSWR hover readout) + shared Export Menu helper.
/// </summary>
public sealed partial class RfChartCanvas
{
    private SParamSweepResult? _smithSweep;
    private bool _smithShowS11 = true;
    private bool _smithShowS22 = true;
    private string? _emptyTitle;
    private string? _emptyDetail;

    public void SetEmptyState(string title, string detail)
    {
        SwitchChartMode(Mode.None);
        _title = title;
        _emptyTitle = title;
        _emptyDetail = detail;
        Cursor = System.Windows.Input.Cursors.Arrow;
        InvalidateVisual();
    }

    private void RenderEmptyState(DrawingContext dc, double w, double h)
    {
        if (string.IsNullOrWhiteSpace(_emptyTitle) && string.IsNullOrWhiteSpace(_emptyDetail)) return;
        string heading = string.IsNullOrWhiteSpace(_emptyTitle) ? Pick("暂无可绘制曲线", "No plottable curves") : _emptyTitle;
        var hFt = MakeText(heading, 13.0, InkPrimaryBrush, bold: true);
        double cy = h * 0.5;
        if (!string.IsNullOrWhiteSpace(_emptyDetail))
        {
            var dFt = MakeText(_emptyDetail, 11.0, InkMutedBrush);
            dFt.MaxTextWidth = Math.Max(w - 48, 120);
            dFt.TextAlignment = TextAlignment.Center;
            double totalH = hFt.Height + 6 + dFt.Height;
            dc.DrawText(hFt, new Point((w - hFt.Width) * 0.5, cy - totalH * 0.5));
            dc.DrawText(dFt, new Point(Math.Max(24, (w - dFt.MaxTextWidth) * 0.5), cy - totalH * 0.5 + hFt.Height + 6));
        }
        else
        {
            dc.DrawText(hFt, new Point((w - hFt.Width) * 0.5, cy - hFt.Height * 0.5));
        }
    }

    public void SetSmithChart(string title, SParamSweepResult sweep, bool useGhz = false, bool showS11 = true, bool showS22 = true)
    {
        SwitchChartMode(Mode.Smith);
        _title = title;
        _smithSweep = sweep;
        _useGhz = useGhz;
        _smithShowS11 = showS11;
        _smithShowS22 = showS22;
        Cursor = System.Windows.Input.Cursors.Arrow;
        InvalidateVisual();
    }

    /// <summary>Opens this chart's built-in Copy/PNG/CSV export ContextMenu anchored cleanly under a header Export button.</summary>
    public void OpenExportMenu(FrameworkElement anchor)
    {
        _contextHitCallout = null;
        _contextHoverSnapshot = null;
        _openedFromExportButton = true;
        var menu = ContextMenu ?? BuildExportContextMenu();
        if (ContextMenu == null) ContextMenu = menu;
        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>Lifts saturated light-mode series colors to crisp WCAG AA dark-mode tokens while preserving print export ink.</summary>
    public static Color AdaptSeriesColor(Color c, bool useDark)
    {
        if (!useDark) return c;
        return (c.R, c.G, c.B) switch
        {
            (0x02, 0x84, 0xC7) => Color.FromRgb(0x38, 0xBD, 0xF8), // Sky 600 -> Sky 400
            (0x03, 0x69, 0xA1) => Color.FromRgb(0x38, 0xBD, 0xF8),
            (0x05, 0x96, 0x69) => Color.FromRgb(0x34, 0xD3, 0x99), // Emerald 600 -> Emerald 400
            (0x04, 0x78, 0x57) => Color.FromRgb(0x34, 0xD3, 0x99),
            (0xD9, 0x77, 0x06) => Color.FromRgb(0xFB, 0xBF, 0x24), // Amber 600 -> Amber 400
            (0xB4, 0x53, 0x09) => Color.FromRgb(0xFB, 0xBF, 0x24),
            (0xDC, 0x26, 0x26) => Color.FromRgb(0xF8, 0x71, 0x71), // Red 600 -> Red 400
            (0xB9, 0x1C, 0x1C) => Color.FromRgb(0xF8, 0x71, 0x71),
            (0xBE, 0x12, 0x3C) => Color.FromRgb(0xFB, 0x71, 0x85), // Rose 700 -> Rose 400
            (0xE1, 0x1D, 0x48) => Color.FromRgb(0xFB, 0x71, 0x85), // Rose 600 -> Rose 400
            (0x7C, 0x3A, 0xED) => Color.FromRgb(0xA7, 0x8B, 0xFA), // Violet 600 -> Violet 400
            (0x43, 0x38, 0xCA) => Color.FromRgb(0x81, 0x8C, 0xF8), // Indigo 700 -> Indigo 400
            (0x37, 0x30, 0xA3) => Color.FromRgb(0xA5, 0xB4, 0xFC), // Indigo 800 -> Indigo 300
            (0x0D, 0x94, 0x88) => Color.FromRgb(0x2D, 0xD4, 0xBF), // Teal 600 -> Teal 400
            (0x0F, 0x76, 0x6E) => Color.FromRgb(0x2D, 0xD4, 0xBF),
            (0x25, 0x63, 0xEB) => Color.FromRgb(0x60, 0xA5, 0xFA), // Blue 600 -> Blue 400
            (0xDB, 0x27, 0x77) => Color.FromRgb(0xF4, 0x72, 0xB6), // Pink 600 -> Pink 400
            (0x0F, 0x17, 0x2A) => Color.FromRgb(0xE2, 0xE8, 0xF0),
            (0x64, 0x74, 0x8B) => Color.FromRgb(0x94, 0xA3, 0xB8),
            _ => c
        };
    }

    private Color ThemeSeriesColor(Color c) => AdaptSeriesColor(c, UseDarkPalette);

    private void AppendSmithCsv(StringBuilder sb)
    {
        if (_smithSweep == null) return;
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine("Freq(MHz),S11_Re,S11_Im,S11_dB,VSWR_In,S22_Re,S22_Im,S22_dB,VSWR_Out");
        foreach (var p in _smithSweep.Points)
        {
            sb.AppendLine($"{p.FreqMhz.ToString("F3", inv)},{p.S11Re.ToString("F5", inv)},{p.S11Im.ToString("F5", inv)},{p.S11Db.ToString("F3", inv)},{p.VswrIn.ToString("F3", inv)},{p.S22Re.ToString("F5", inv)},{p.S22Im.ToString("F5", inv)},{p.S22Db.ToString("F3", inv)},{p.VswrOut.ToString("F3", inv)}");
        }
    }

    private void RenderSmithChart(DrawingContext dc, double w, double h)
    {
        bool dark = UseDarkPalette;

        Color s11Col = dark ? Color.FromRgb(0x38, 0xBD, 0xF8) : Color.FromRgb(0x02, 0x84, 0xC7);
        Color s22Col = dark ? Color.FromRgb(0x34, 0xD3, 0x99) : Color.FromRgb(0x05, 0x96, 0x69);
        Color vswrCol = dark ? Color.FromRgb(0xFB, 0xBF, 0x24) : Color.FromRgb(0xD9, 0x77, 0x06);

        // Top-right legend first so title truncates cleanly without colliding or overflowing left at narrow widths
        bool compactLeg = w < 430.0;
        double legX = w - 14;
        void DrawLeg(string text, Color c)
        {
            var ft = MakeText(text, 10.5, InkMutedBrush);
            double itemW = ft.Width + 28;
            if (legX - itemW < 88.0) return;
            legX -= ft.Width;
            dc.DrawText(ft, new Point(legX, 10));
            legX -= 16;
            dc.DrawLine(GetPen(c, 2.2), new Point(legX, 16.5), new Point(legX + 12, 16.5));
            legX -= 12;
        }
        DrawLeg("VSWR=2", vswrCol);
        if (_smithShowS22) DrawLeg(compactLeg ? "S22" : Pick("S22 (输出端口)", "S22 (Output)"), s22Col);
        if (_smithShowS11) DrawLeg(compactLeg ? "S11" : Pick("S11 (输入端口)", "S11 (Input)"), s11Col);

        var titleFt = MakeText(_title, 12.5, InkPrimaryBrush, bold: true);
        titleFt.MaxTextWidth = Math.Max(legX - 18.0, 48.0);
        titleFt.MaxLineCount = 1;
        titleFt.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(titleFt, new Point(12, 8));

        double topM = 36.0;
        double botM = 18.0;
        double sideM = 28.0;
        double availW = Math.Max(w - sideM * 2, 120.0);
        double availH = Math.Max(h - topM - botM, 120.0);
        double rad = Math.Min(availW, availH) * 0.485;
        double cx = w * 0.5;
        double cy = topM + availH * 0.5;
        SetFramePlotBounds(new Rect(cx - rad, cy - rad, rad * 2.0, rad * 2.0), hasDataBounds: true, xMin: -1.0, xMax: 1.0, yMin: -1.0, yMax: 1.0);

        Point GToPt(double re, double im) => new(cx + re * rad, cy - im * rad);

        var unitBg = GetBrush(dark ? Color.FromRgb(0x11, 0x17, 0x22) : Color.FromRgb(0xFA, 0xFC, 0xFF));
        var outerPen = GetPen(dark ? Color.FromRgb(0x47, 0x55, 0x69) : Color.FromRgb(0x94, 0xA3, 0xB8), 1.4);
        var gridPenR = GetPen(dark ? Color.FromArgb(145, 0x33, 0x41, 0x55) : Color.FromArgb(175, 0xCB, 0xD5, 0xE1), 0.9);
        var gridPenMajor = GetPen(dark ? Color.FromArgb(185, 0x47, 0x55, 0x69) : Color.FromArgb(210, 0x94, 0xA3, 0xB8), 1.05);
        var vswrPen = GetPen(Color.FromArgb(145, vswrCol.R, vswrCol.G, vswrCol.B), 1.05, dashKind: 3);

        // Clip interior to unit circle |Gamma| <= 1
        var clipGeom = new EllipseGeometry(new Point(cx, cy), rad, rad);
        dc.DrawEllipse(unitBg, null, new Point(cx, cy), rad, rad);

        dc.PushClip(clipGeom);

        // Constant Resistance circles: r = 0.2, 0.5, 1.0, 2.0, 5.0
        double[] rVals = [0.2, 0.5, 1.0, 2.0, 5.0];
        foreach (double r in rVals)
        {
            double rc = r / (1.0 + r);
            double rr = 1.0 / (1.0 + r);
            dc.DrawEllipse(null, Math.Abs(r - 1.0) < 1e-3 ? gridPenMajor : gridPenR,
                new Point(cx + rc * rad, cy), rr * rad, rr * rad);
        }

        // Constant Reactance circles: x = ±0.2, ±0.5, ±1.0, ±2.0, ±5.0
        double[] xVals = [0.2, 0.5, 1.0, 2.0, 5.0];
        foreach (double x in xVals)
        {
            double xr = 1.0 / x;
            var p = Math.Abs(x - 1.0) < 1e-3 ? gridPenMajor : gridPenR;
            dc.DrawEllipse(null, p, new Point(cx + rad, cy - xr * rad), xr * rad, xr * rad);
            dc.DrawEllipse(null, p, new Point(cx + rad, cy + xr * rad), xr * rad, xr * rad);
        }

        // Horizontal real axis (x = 0)
        dc.DrawLine(gridPenMajor, new Point(cx - rad, cy), new Point(cx + rad, cy));

        // Constant VSWR = 2.0 reference circle (|Gamma| = 1/3)
        dc.DrawEllipse(null, vswrPen, new Point(cx, cy), rad / 3.0, rad / 3.0);

        // Center 50 Ohm match crosshair dot
        dc.DrawEllipse(InkMutedBrush, null, new Point(cx, cy), 2.5, 2.5);

        // Plot S11 & S22 trajectories inside unit circle (including single-point CW sweeps)
        var pts = _smithSweep?.Points;
        if (pts != null && pts.Count >= 1)
        {
            void DrawTrace(Func<SweepPoint, (double Re, double Im)> selector, Color col)
            {
                var geom = new StreamGeometry();
                Point? firstPt = null, lastPt = null;
                int validCount = 0;
                using (var ctx = geom.Open())
                {
                    bool started = false;
                    for (int i = 0; i < pts.Count; i++)
                    {
                        var (re, im) = selector(pts[i]);
                        if (!double.IsFinite(re) || !double.IsFinite(im)) { started = false; continue; }
                        var pt = GToPt(re, im);
                        validCount++;
                        firstPt ??= pt;
                        lastPt = pt;
                        if (!started) { ctx.BeginFigure(pt, false, false); started = true; }
                        else ctx.LineTo(pt, true, true);
                    }
                }
                geom.Freeze();
                if (!firstPt.HasValue || !lastPt.HasValue) return;
                if (validCount >= 2)
                    dc.DrawGeometry(null, GetPen(col, 2.2), geom);

                // Start (circle) & Stop (square) markers
                var p0 = firstPt.Value;
                var p1 = lastPt.Value;
                dc.DrawEllipse(GetBrush(col), WhiteDotRingPen, p0, 4.2, 4.2);
                if (validCount >= 2)
                    dc.DrawRectangle(GetBrush(col), WhiteDotRingPen, new Rect(p1.X - 3.8, p1.Y - 3.8, 7.6, 7.6));
            }

            if (_smithShowS22) DrawTrace(p => (p.S22Re, p.S22Im), s22Col);
            if (_smithShowS11) DrawTrace(p => (p.S11Re, p.S11Im), s11Col);
        }

        dc.Pop(); // end unit-circle clip

        // Crisp outer unit circle border
        dc.DrawEllipse(null, outerPen, new Point(cx, cy), rad, rad);

        // Resistance axis labels
        foreach (double r in new[] { 0.2, 0.5, 1.0, 2.0, 5.0 })
        {
            double re = (r - 1.0) / (r + 1.0);
            var ft = MakeText(r.ToString("0.#", CultureInfo.InvariantCulture), 10.0, InkMutedBrush, mono: true);
            dc.DrawText(ft, new Point(cx + re * rad - ft.Width * 0.5, cy + 2.5));
        }

        // Reactance perimeter labels
        foreach (double x in new[] { 0.5, 1.0, 2.0 })
        {
            double denom = x * x + 1.0;
            double re = (x * x - 1.0) / denom;
            double im = (2.0 * x) / denom;
            var ftPos = MakeText($"+j{x:0.#}", 10.0, InkMutedBrush, mono: true);
            var pPos = new Point(cx + re * (rad + 14) - ftPos.Width * 0.5, cy - im * (rad + 11) - ftPos.Height * 0.5);
            dc.DrawText(ftPos, pPos);
            var ftNeg = MakeText($"-j{x:0.#}", 10.0, InkMutedBrush, mono: true);
            var pNeg = new Point(cx + re * (rad + 14) - ftNeg.Width * 0.5, cy + im * (rad + 11) - ftNeg.Height * 0.5);
            dc.DrawText(ftNeg, pNeg);
        }

        var z0Ft = MakeText(Pick("Z₀ = 50 Ω  ·  ● 起点  ■ 终点", "Z₀ = 50 Ω  ·  ● Start  ■ Stop"), 10, InkMutedBrush);
        dc.DrawText(z0Ft, new Point(12, h - 18));

        // Interactive hover nearest frequency point readout
        if (_hoverPt is Point hp && pts != null && pts.Count > 0)
        {
            double distC = Math.Sqrt((hp.X - cx) * (hp.X - cx) + (hp.Y - cy) * (hp.Y - cy));
            if (distC <= rad + 18)
            {
                int bestIdx = -1;
                double bestD2 = double.PositiveInfinity;
                bool bestIsS22 = false;
                for (int i = 0; i < pts.Count; i++)
                {
                    if (_smithShowS11)
                    {
                        var p = GToPt(pts[i].S11Re, pts[i].S11Im);
                        double d2 = (p.X - hp.X) * (p.X - hp.X) + (p.Y - hp.Y) * (p.Y - hp.Y);
                        if (d2 < bestD2) { bestD2 = d2; bestIdx = i; bestIsS22 = false; }
                    }
                    if (_smithShowS22)
                    {
                        var p = GToPt(pts[i].S22Re, pts[i].S22Im);
                        double d2 = (p.X - hp.X) * (p.X - hp.X) + (p.Y - hp.Y) * (p.Y - hp.Y);
                        if (d2 < bestD2) { bestD2 = d2; bestIdx = i; bestIsS22 = true; }
                    }
                }
                if (bestIdx >= 0 && bestD2 <= 42.0 * 42.0)
                {
                    var pt = pts[bestIdx];
                    double aRe = bestIsS22 ? pt.S22Re : pt.S11Re;
                    double aIm = bestIsS22 ? pt.S22Im : pt.S11Im;
                    double aMag = Math.Sqrt(aRe * aRe + aIm * aIm);
                    if (aMag > 1.0 && double.IsFinite(aMag)) { aRe /= aMag; aIm /= aMag; }
                    var anchor = GToPt(aRe, aIm);
                    Color hitCol = bestIsS22 ? s22Col : s11Col;
                    dc.DrawEllipse(GetBrush(hitCol), WhiteDotRingPen, anchor, 5.5, 5.5);

                    static string FormatZ(double re, double im)
                    {
                        if (!double.IsFinite(re) || !double.IsFinite(im)) return "—";
                        // Z = 50 * (1 + Gamma) / (1 - Gamma)
                        double dr = 1.0 - re;
                        double di = -im;
                        double denRaw = dr * dr + di * di;
                        if (denRaw < 1e-8) return Pick("∞ Ω (开路)", "∞ Ω (Open)");
                        double rNorm = ((1.0 + re) * dr + im * di) / denRaw;
                        double xNorm = (im * dr - (1.0 + re) * di) / denRaw;
                        double rOhm = Math.Clamp(rNorm * 50.0, -9999.0, 9999.0);
                        double xOhm = Math.Clamp(xNorm * 50.0, -9999.0, 9999.0);
                        return $"{rOhm:F1} {(xOhm >= 0 ? "+" : "−")} j{Math.Abs(xOhm):F1} Ω";
                    }

                    bool ok11 = double.IsFinite(pt.S11Re) && double.IsFinite(pt.S11Im);
                    bool ok22 = double.IsFinite(pt.S22Re) && double.IsFinite(pt.S22Im);
                    double mag11 = ok11 ? Math.Sqrt(pt.S11Re * pt.S11Re + pt.S11Im * pt.S11Im) : double.NaN;
                    double ang11 = ok11 ? Math.Atan2(pt.S11Im, pt.S11Re) * 180.0 / Math.PI : double.NaN;
                    double mag22 = ok22 ? Math.Sqrt(pt.S22Re * pt.S22Re + pt.S22Im * pt.S22Im) : double.NaN;
                    double ang22 = ok22 ? Math.Atan2(pt.S22Im, pt.S22Re) * 180.0 / Math.PI : double.NaN;

                    var lines = new List<(string Text, Color Color)>
                    {
                        (Pick($"频点 {FormatReadoutFreq(pt.FreqMhz)}  (S21 {(double.IsFinite(pt.S21Db) ? pt.S21Db.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) : "—")} dB)", $"Freq {FormatReadoutFreq(pt.FreqMhz)}  (S21 {(double.IsFinite(pt.S21Db) ? pt.S21Db.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) : "—")} dB)"), InkPrimaryColor)
                    };
                    if (_smithShowS11 && ok11)
                    {
                        lines.Add(($"S11: {pt.S11Db:F1} dB  |Γ|={mag11:F3} ∠{ang11:F0}°  VSWR {pt.VswrIn:F2}", s11Col));
                        lines.Add(($"Z_in = {FormatZ(pt.S11Re, pt.S11Im)}", s11Col));
                    }
                    if (_smithShowS22 && ok22)
                    {
                        lines.Add(($"S22: {pt.S22Db:F1} dB  |Γ|={mag22:F3} ∠{ang22:F0}°  VSWR {pt.VswrOut:F2}", s22Col));
                        lines.Add(($"Z_out = {FormatZ(pt.S22Re, pt.S22Im)}", s22Col));
                    }
                    DrawGlassTooltip(dc, w, h, anchor.X, anchor.Y, lines);
                }
            }
        }
    }
}
