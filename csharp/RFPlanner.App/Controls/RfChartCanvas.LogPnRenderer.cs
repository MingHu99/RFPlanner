using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using RFPlanner.Core.Engines;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

/// <summary>
/// True Logarithmic X-Axis Phase Noise renderer (log10(offsetHz) from 100 Hz to 10 MHz with decade gridlines,
/// minor log ticks, shaded integration band [IntStart, IntStop], blocker offset marker, and log-snapping hover crosshair).
/// </summary>
public sealed partial class RfChartCanvas
{
    public sealed class LogPnSeries
    {
        public required string Name { get; init; }
        public required Color Color { get; init; }
        public required List<(double OffsetHz, double DbcHz)> Points { get; init; }
        public bool Dashed { get; init; }
    }

    private List<LogPnSeries> _logPnSeries = new();
    private double _logPnIntStartHz = 1000.0;
    private double _logPnIntStopHz = 10_000_000.0;
    private double? _logPnBlockerHz;
    private double? _logPnBlockerValDbcHz;
    private string? _logPnOffsetLabelPrefix;

    public void SetLogPhaseNoiseChart(
        string title,
        List<LogPnSeries> series,
        double intStartHz,
        double intStopHz,
        double? blockerOffsetHz = null,
        double? blockerValDbcHz = null,
        string? offsetMarkerPrefix = null)
    {
        SwitchChartMode(Mode.LogPhaseNoise);
        _title = title;
        _logPnSeries = series;
        double rawLo = Math.Min(intStartHz, intStopHz);
        double rawHi = Math.Max(intStartHz, intStopHz);
        // B-P1-09: Preserve exact integration bounds returned by engine (never expand narrowband [1.00, 1.01] MHz to 1.1x)
        _logPnIntStartHz = Math.Max(rawLo, 10.0);
        _logPnIntStopHz = Math.Max(rawHi, _logPnIntStartHz);
        _logPnBlockerHz = blockerOffsetHz;
        _logPnOffsetLabelPrefix = offsetMarkerPrefix;
        _logPnBlockerValDbcHz = blockerValDbcHz;
        Cursor = System.Windows.Input.Cursors.Arrow;
        InvalidateVisual();
    }

    private void AppendLogPnCsv(StringBuilder sb)
    {
        if (_logPnSeries.Count == 0) return;
        var inv = CultureInfo.InvariantCulture;
        sb.Append("Offset(Hz)");
        foreach (var sr in _logPnSeries) sb.Append(',').Append(CsvCell($"{sr.Name} (dBc/Hz)"));
        sb.AppendLine();
        var primary = _logPnSeries[0].Points;
        for (int i = 0; i < primary.Count; i++)
        {
            sb.Append(primary[i].OffsetHz.ToString("G6", inv));
            foreach (var sr in _logPnSeries)
            {
                sb.Append(',');
                if (i < sr.Points.Count) sb.Append(sr.Points[i].DbcHz.ToString("F2", inv));
            }
            sb.AppendLine();
        }
    }

    private static string FormatLogOffset(double hz) => hz switch
    {
        >= 1_000_000_000.0 => $"{hz / 1_000_000_000.0:0.##} GHz",
        >= 1_000_000.0 => $"{hz / 1_000_000.0:0.##} MHz",
        >= 1_000.0 => $"{hz / 1_000.0:0.##} kHz",
        _ => $"{hz:0.#} Hz"
    };

    private void RenderLogPhaseNoiseChart(DrawingContext dc, double w, double h)
    {
        bool dark = UseDarkPalette;

        double leftPad = 56.0;
        double rightPad = 20.0;
        double topPad = 50.0;
        double bottomPad = 38.0;
        double plotW = Math.Max(w - leftPad - rightPad, 120.0);
        double plotH = Math.Max(h - topPad - bottomPad, 80.0);

        // Priority legend top-right: always retain primary series (index 0: combined/active LO) first
        double minLegLeft = leftPad + 110.0;
        double legBudget = Math.Max((w - rightPad) - minLegLeft, 0.0);
        var keptPnLeg = new List<(LogPnSeries Sr, FormattedText Ft, double ItemW)>();
        double pnLegTotalW = 0.0;
        for (int i = 0; i < _logPnSeries.Count; i++)
        {
            var sr = _logPnSeries[i];
            var ft = MakeText(sr.Name, 10.5, InkMutedBrush);
            double itemW = ft.Width + 16.0;
            double nextW = pnLegTotalW + (keptPnLeg.Count > 0 ? 12.0 : 0.0) + itemW;
            if (keptPnLeg.Count > 0 && nextW > legBudget) break;
            if (keptPnLeg.Count == 0 && itemW > legBudget) break;
            keptPnLeg.Add((sr, ft, itemW));
            pnLegTotalW = nextW;
        }
        double legStartX = (w - rightPad) - pnLegTotalW;
        double drawLegX = legStartX;
        foreach (var (sr, ft, itemW) in keptPnLeg)
        {
            Color col = ThemeSeriesColor(sr.Color);
            dc.DrawLine(GetPen(col, sr.Dashed ? 1.6 : 2.3, dashKind: sr.Dashed ? 1 : 0),
                new Point(drawLegX, 16.5), new Point(drawLegX + 12, 16.5));
            dc.DrawText(ft, new Point(drawLegX + 16, 10));
            drawLegX += itemW + 12.0;
        }
        var titleFt = MakeText(_title, 12.5, InkPrimaryBrush, bold: true);
        double maxTitleW = Math.Max(legStartX - 18.0, 48.0);
        if (titleFt.Width > maxTitleW)
        {
            titleFt.MaxTextWidth = maxTitleW;
            titleFt.MaxLineCount = 1;
            titleFt.Trimming = TextTrimming.CharacterEllipsis;
        }
        dc.DrawText(titleFt, new Point(12, 8));

        if (_logPnSeries.Count == 0 || _logPnSeries[0].Points.Count < 2)
        {
            var emp = MakeText(Pick("暂无相位噪声曲线数据", "No phase noise curve data"), 12, InkMutedBrush);
            dc.DrawText(emp, new Point(leftPad + (plotW - emp.Width) * 0.5, topPad + (plotH - emp.Height) * 0.5));
            return;
        }

        double fLoHz = Math.Max(_logPnSeries[0].Points[0].OffsetHz, 10.0);
        double fHiHz = Math.Max(_logPnSeries[0].Points[^1].OffsetHz, fLoHz * 10.0);
        int minDec = Math.Clamp((int)Math.Floor(Math.Log10(fLoHz)), 1, 8);
        int maxDec = Math.Clamp((int)Math.Ceiling(Math.Log10(fHiHz)), minDec + 1, 9);
        double logMin = minDec;
        double logMax = maxDec;
        double LogX(double hz) => leftPad + Math.Clamp((Math.Log10(Math.Max(hz, 1.0)) - logMin) / (logMax - logMin), 0.0, 1.0) * plotW;

        double yMinRaw = double.PositiveInfinity, yMaxRaw = double.NegativeInfinity;
        foreach (var sr in _logPnSeries)
        {
            foreach (var (_, y) in sr.Points)
            {
                if (!double.IsFinite(y)) continue;
                if (y < yMinRaw) yMinRaw = y;
                if (y > yMaxRaw) yMaxRaw = y;
            }
        }
        if (!double.IsFinite(yMinRaw) || !double.IsFinite(yMaxRaw))
        {
            yMinRaw = -160.0;
            yMaxRaw = -60.0;
        }
        yMinRaw = Math.Clamp(yMinRaw, -240.0, 20.0);
        yMaxRaw = Math.Clamp(yMaxRaw, -240.0, 20.0);
        double yMin = Math.Floor((yMinRaw - 6.0) / 10.0) * 10.0;
        double yMax = Math.Ceiling((yMaxRaw + 6.0) / 10.0) * 10.0;
        if (yMax - yMin < 30.0) yMin = yMax - 30.0;
        SetFramePlotBounds(new Rect(leftPad, topPad, plotW, plotH), hasDataBounds: true, xMin: logMin, xMax: logMax, yMin: yMin, yMax: yMax);
        double YToPx(double v) => topPad + (1.0 - Math.Clamp((v - yMin) / (yMax - yMin), 0.0, 1.0)) * plotH;

        // Shaded integration band [IntStartHz, IntStopHz] — draw true span (with >=2px minimum visual hairline on narrow bands)
        double intX1 = LogX(_logPnIntStartHz);
        double intX2 = LogX(_logPnIntStopHz);
        if (_logPnIntStopHz > _logPnIntStartHz)
        {
            double drawW = Math.Max(intX2 - intX1, 2.0);
            var shade = GetBrush(dark ? Color.FromArgb(34, 0x38, 0xBD, 0xF8) : Color.FromArgb(26, 0x02, 0x84, 0xC7));
            var edgePen = GetPen(dark ? Color.FromArgb(130, 0x38, 0xBD, 0xF8) : Color.FromArgb(120, 0x02, 0x84, 0xC7), 1.1, dashKind: 3);
            dc.DrawRectangle(shade, null, new Rect(intX1, topPad, drawW, plotH));
            dc.DrawLine(edgePen, new Point(intX1, topPad), new Point(intX1, topPad + plotH));
            if (intX2 - intX1 >= 2.0)
                dc.DrawLine(edgePen, new Point(intX2, topPad), new Point(intX2, topPad + plotH));
            var bandLbl = MakeText(Pick($"积分带 {FormatLogOffset(_logPnIntStartHz)} ~ {FormatLogOffset(_logPnIntStopHz)}", $"Integration {FormatLogOffset(_logPnIntStartHz)} ~ {FormatLogOffset(_logPnIntStopHz)}"),
                10.0, GetBrush(dark ? Color.FromRgb(0x7D, 0xD3, 0xFC) : Color.FromRgb(0x03, 0x69, 0xA1)), bold: true);
            double blx = Math.Clamp(0.5 * (intX1 + intX1 + drawW) - bandLbl.Width * 0.5, leftPad + 4, Math.Max(leftPad + 4, leftPad + plotW - bandLbl.Width - 4));
            dc.DrawText(bandLbl, new Point(blx, topPad + 4));
        }

        // Minor log gridlines (2,3,5 per decade) + Major decade gridlines with collision guard on narrow widths
        var minorPen = GetPen(dark ? Color.FromArgb(65, 0x33, 0x41, 0x55) : Color.FromArgb(80, 0xCB, 0xD5, 0xE1), 0.7);
        var lastDecFt = MakeText(FormatLogOffset(Math.Pow(10.0, maxDec)), 10.0, InkMutedBrush, mono: true);
        double lastDecTx = Math.Clamp(Math.Round(LogX(Math.Pow(10.0, maxDec))) + 0.5 - lastDecFt.Width * 0.5, leftPad, Math.Max(leftPad, leftPad + plotW - lastDecFt.Width));
        double prevTickRight = double.NegativeInfinity;
        for (int dec = minDec; dec <= maxDec; dec++)
        {
            double fDec = Math.Pow(10.0, dec);
            double xDec = Math.Round(LogX(fDec)) + 0.5;
            dc.DrawLine(GridPen, new Point(xDec, topPad), new Point(xDec, topPad + plotH));
            var tickFt = dec == maxDec ? lastDecFt : MakeText(FormatLogOffset(fDec), 10.0, InkMutedBrush, mono: true);
            double tx = Math.Clamp(xDec - tickFt.Width * 0.5, leftPad, Math.Max(leftPad, leftPad + plotW - tickFt.Width));
            bool canDraw = dec == maxDec
                ? (tx >= prevTickRight + 4.0 || minDec == maxDec)
                : (tx >= prevTickRight + 6.0 && tx + tickFt.Width + 6.0 <= lastDecTx);
            if (canDraw)
            {
                dc.DrawText(tickFt, new Point(tx, topPad + plotH + 6));
                prevTickRight = tx + tickFt.Width;
            }
            if (dec < maxDec)
            {
                foreach (int m in new[] { 2, 3, 5 })
                {
                    double xm = Math.Round(LogX(fDec * m)) + 0.5;
                    dc.DrawLine(minorPen, new Point(xm, topPad), new Point(xm, topPad + plotH));
                }
            }
        }

        // Y horizontal gridlines (bounded dynamic step prevents UI freeze on extreme inputs)
        double yStep = Math.Max(10.0, Math.Ceiling((yMax - yMin) / 8.0 / 10.0) * 10.0);
        int yGuard = 0;
        for (double v = yMin; v <= yMax + 1e-6 && yGuard++ < 24; v += yStep)
        {
            double y = Math.Round(YToPx(v)) + 0.5;
            dc.DrawLine(GridPen, new Point(leftPad, y), new Point(leftPad + plotW, y));
            var yFt = MakeText($"{v:0}", 10.0, InkMutedBrush, mono: true);
            dc.DrawText(yFt, new Point(leftPad - yFt.Width - 7, y - yFt.Height * 0.5));
        }

        // Axes & axis titles
        dc.DrawLine(AxisPen, new Point(leftPad, topPad), new Point(leftPad, topPad + plotH));
        dc.DrawLine(AxisPen, new Point(leftPad, topPad + plotH), new Point(leftPad + plotW, topPad + plotH));
        var yUnitFt = MakeText("L(f) dBc/Hz", 10.0, InkMutedBrush, bold: true);
        dc.DrawText(yUnitFt, new Point(6, Math.Max(25.0, topPad - yUnitFt.Height - 9.0)));
        var xUnitFt = MakeText(Pick("偏置频率 Δf (对数刻度)", "Offset Frequency Δf (Log Scale)"), 10.0, InkMutedBrush);
        dc.DrawText(xUnitFt, new Point(leftPad + (plotW - xUnitFt.Width) * 0.5, h - 16));

        // Optional blocker offset marker
        double axisMinHz = Math.Pow(10.0, minDec);
        double axisMaxHz = Math.Pow(10.0, maxDec);
        if (_logPnBlockerHz is double bHz && bHz >= axisMinHz && bHz <= axisMaxHz)
        {
            double bx = Math.Round(LogX(bHz)) + 0.5;
            Color bCol = dark ? Color.FromRgb(0xF8, 0x71, 0x71) : Color.FromRgb(0xDC, 0x26, 0x26);
            dc.DrawLine(GetPen(bCol, 1.3, dashKind: 1), new Point(bx, topPad), new Point(bx, topPad + plotH));
            string offPrefix = string.IsNullOrEmpty(_logPnOffsetLabelPrefix) ? Pick("阻塞", "Blocker") : _logPnOffsetLabelPrefix;
            var bFt = MakeText($"{offPrefix} {FormatLogOffset(bHz)}", 10.0, GetBrush(bCol), bold: true);
            double blx = Math.Clamp(bx + 4, leftPad + 4, Math.Max(leftPad + 4, leftPad + plotW - bFt.Width - 4));
            dc.DrawText(bFt, new Point(blx, topPad + 20));
            if (_logPnBlockerValDbcHz is double bv)
                dc.DrawEllipse(GetBrush(bCol), WhiteDotRingPen, new Point(bx, YToPx(bv)), 4.2, 4.2);
        }

        // Plot curves (back to front so primary curve sits on top)
        for (int sIdx = _logPnSeries.Count - 1; sIdx >= 0; sIdx--)
        {
            var sr = _logPnSeries[sIdx];
            if (sr.Points.Count < 2) continue;
            var geom = new StreamGeometry();
            using (var ctx = geom.Open())
            {
                bool started = false;
                for (int i = 0; i < sr.Points.Count; i++)
                {
                    var (fHz, yDb) = sr.Points[i];
                    if (!double.IsFinite(fHz) || !double.IsFinite(yDb)) continue;
                    var p = new Point(LogX(fHz), YToPx(yDb));
                    if (!started)
                    {
                        ctx.BeginFigure(p, false, false);
                        started = true;
                    }
                    else
                    {
                        ctx.LineTo(p, true, true);
                    }
                }
            }
            geom.Freeze();
            dc.DrawGeometry(null, GetPen(ThemeSeriesColor(sr.Color), sr.Dashed ? 1.7 : 2.4, dashKind: sr.Dashed ? 1 : 0), geom);
        }

        // Interactive hover crosshair snapped in log-frequency space
        if (_hoverPt is Point hp && hp.X >= leftPad && hp.X <= leftPad + plotW && hp.Y >= topPad && hp.Y <= topPad + plotH)
        {
            double hoverLog = logMin + ((hp.X - leftPad) / plotW) * (logMax - logMin);
            double hoverHz = Math.Pow(10.0, hoverLog);
            var basePts = _logPnSeries[0].Points;
            int bestI = 0;
            double bestDiff = double.PositiveInfinity;
            for (int i = 0; i < basePts.Count; i++)
            {
                double d = Math.Abs(Math.Log10(Math.Max(basePts[i].OffsetHz, 10.0)) - hoverLog);
                if (d < bestDiff) { bestDiff = d; bestI = i; }
            }
            double snapHz = basePts[bestI].OffsetHz;
            double sx = Math.Round(LogX(snapHz)) + 0.5;
            dc.DrawLine(CrosshairPen, new Point(sx, topPad), new Point(sx, topPad + plotH));

            var lines = new List<(string Text, Color Color)>
            {
                (Pick($"频偏 Δf = {FormatLogOffset(snapHz)}", $"Offset Δf = {FormatLogOffset(snapHz)}"), InkPrimaryColor)
            };
            foreach (var sr in _logPnSeries)
            {
                if (bestI < sr.Points.Count)
                {
                    double v = sr.Points[bestI].DbcHz;
                    if (!double.IsFinite(v)) continue;
                    Color col = ThemeSeriesColor(sr.Color);
                    dc.DrawEllipse(GetBrush(col), WhiteDotRingPen, new Point(sx, YToPx(v)), 4.5, 4.5);
                    lines.Add(($"{sr.Name}: {v:F1} dBc/Hz", col));
                }
            }
            if (double.IsFinite(basePts[bestI].DbcHz))
                DrawGlassTooltip(dc, w, h, sx, YToPx(basePts[bestI].DbcHz), lines);
        }
    }
}
