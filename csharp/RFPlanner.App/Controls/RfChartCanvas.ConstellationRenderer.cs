using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using RFPlanner.Core.Engines;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

/// <summary>
/// High-DPI 1:1 square vector I/Q Constellation renderer with batched frozen StreamGeometry clouds,
/// adaptive QAM decision grid, error-symbol highlighting, hover cluster EVM inspection, and print-white PNG/CSV export.
/// </summary>
public sealed partial class RfChartCanvas
{
    private ConstellationResult? _constellation;
    private bool _constellationShowIdeal = true;
    private bool _constellationUseDbUnit;

    // Cached frozen geometries keyed by (data reference, square rect quantized to 0.1px, showIdeal)
    private ConstellationResult? _constGeomData;
    private double _constGeomLeft, _constGeomTop, _constGeomSide;
    private bool _constGeomShowIdeal;
    private StreamGeometry? _constOkGeom;
    private StreamGeometry? _constErrGeom;
    private StreamGeometry? _constIdealGeom;
    private int _constClippedCount;

    public void SetConstellationChart(string title, ConstellationResult data, bool showIdealMarkers = true, bool useDbUnit = false)
    {
        ArgumentNullException.ThrowIfNull(data);
        SwitchChartMode(Mode.Constellation);
        _title = title;
        _constellation = data;
        _constellationShowIdeal = showIdealMarkers;
        _constellationUseDbUnit = useDbUnit;
        Cursor = System.Windows.Input.Cursors.Arrow;
        InvalidateVisual();
    }

    private void AppendConstellationCsv(StringBuilder sb)
    {
        if (_constellation == null || _constellation.Samples.Count == 0) return;
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine("SampleIndex,Ideal_I,Ideal_Q,Rx_I,Rx_Q,Err_I,Err_Q,Err_Mag,SymbolError");
        var pts = _constellation.Samples;
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i];
            double eI = p.RxI - p.IdealI;
            double eQ = p.RxQ - p.IdealQ;
            double eMag = Math.Sqrt(eI * eI + eQ * eQ);
            sb.AppendLine($"{i},{p.IdealI.ToString("F6", inv)},{p.IdealQ.ToString("F6", inv)},{p.RxI.ToString("F6", inv)},{p.RxQ.ToString("F6", inv)},{eI.ToString("F6", inv)},{eQ.ToString("F6", inv)},{eMag.ToString("F6", inv)},{(p.SymbolError ? 1 : 0)}");
        }
    }

    private void EnsureConstellationGeometries(ConstellationResult data, Rect sqRect, bool showIdeal)
    {
        if (ReferenceEquals(_constGeomData, data)
            && Math.Abs(_constGeomLeft - sqRect.Left) < 0.05
            && Math.Abs(_constGeomTop - sqRect.Top) < 0.05
            && Math.Abs(_constGeomSide - sqRect.Width) < 0.05
            && _constGeomShowIdeal == showIdeal
            && _constOkGeom != null)
            return;

        double ext = Math.Max(data.PlotExtent, 0.5);
        double half = sqRect.Width * 0.5;
        double cx = sqRect.Left + half;
        double cy = sqRect.Top + half;

        double cellPx = (data.SymbolStep / ext) * half;
        double dotR = data.Order switch
        {
            <= 4 => 2.55,
            <= 16 => 2.25,
            <= 64 => 1.85,
            <= 256 => 1.50,
            <= 1024 => 1.25,
            _ => 1.05
        };
        // A-P2-03: Scale dot radius proportionally to symbol spacing so 1024/4096-QAM symbols never merge into solid blocks
        if (sqRect.Width < 260.0) dotR = Math.Max(dotR * (sqRect.Width / 260.0), 0.75);
        if (data.Order >= 1024) dotR = Math.Clamp(Math.Min(dotR, cellPx * 0.28), 0.65, 1.25);
        bool useCircles = data.Order <= 256;

        static void AddDot(StreamGeometryContext ctx, double px, double py, double r, bool circle)
        {
            if (circle)
            {
                ctx.BeginFigure(new Point(px - r, py), isFilled: true, isClosed: true);
                ctx.ArcTo(new Point(px + r, py), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                ctx.ArcTo(new Point(px - r, py), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
            }
            else
            {
                ctx.BeginFigure(new Point(px - r, py - r), isFilled: true, isClosed: true);
                ctx.LineTo(new Point(px + r, py - r), false, false);
                ctx.LineTo(new Point(px + r, py + r), false, false);
                ctx.LineTo(new Point(px - r, py + r), false, false);
            }
        }

        var okGeom = new StreamGeometry { FillRule = FillRule.Nonzero };
        var errGeom = new StreamGeometry { FillRule = FillRule.Nonzero };
        int clippedCount = 0;
        using (var okCtx = okGeom.Open())
        using (var errCtx = errGeom.Open())
        {
            double clipLim = ext * 1.04;
            var samples = data.Samples;
            for (int i = 0; i < samples.Count; i++)
            {
                var p = samples[i];
                if (!double.IsFinite(p.RxI) || !double.IsFinite(p.RxQ)) continue;
                if (Math.Abs(p.RxI) > clipLim || Math.Abs(p.RxQ) > clipLim) { clippedCount++; continue; }
                double px = cx + (p.RxI / ext) * half;
                double py = cy - (p.RxQ / ext) * half;
                AddDot(p.SymbolError ? errCtx : okCtx, px, py, dotR, useCircles);
            }
        }
        okGeom.Freeze();
        errGeom.Freeze();

        StreamGeometry? idealGeom = null;
        if (showIdeal && data.IdealSymbols.Count > 0)
        {
            double arm = data.Order switch
            {
                <= 16 => 4.0,
                <= 64 => 3.1,
                <= 256 => 2.1,
                <= 1024 => Math.Min(1.4, Math.Max(cellPx * 0.24, 0.75)),
                _ => Math.Min(1.0, Math.Max(cellPx * 0.22, 0.55))
            };
            idealGeom = new StreamGeometry();
            using (var ctx = idealGeom.Open())
            {
                var ideals = data.IdealSymbols;
                for (int i = 0; i < ideals.Count; i++)
                {
                    var (si, sq) = ideals[i];
                    double px = cx + (si / ext) * half;
                    double py = cy - (sq / ext) * half;
                    ctx.BeginFigure(new Point(px - arm, py), false, false);
                    ctx.LineTo(new Point(px + arm, py), true, false);
                    ctx.BeginFigure(new Point(px, py - arm), false, false);
                    ctx.LineTo(new Point(px, py + arm), true, false);
                }
            }
            idealGeom.Freeze();
        }

        _constGeomData = data;
        _constGeomLeft = sqRect.Left;
        _constGeomTop = sqRect.Top;
        _constGeomSide = sqRect.Width;
        _constGeomShowIdeal = showIdeal;
        _constOkGeom = okGeom;
        _constErrGeom = errGeom;
        _constIdealGeom = idealGeom;
        _constClippedCount = clippedCount;
    }

    private void RenderConstellationChart(DrawingContext dc, double w, double h)
    {
        var data = _constellation;
        if (data == null || data.Samples.Count == 0)
        {
            RenderEmptyState(dc, w, h);
            return;
        }

        bool dark = UseDarkPalette;
        Color rxCol = dark ? Color.FromRgb(0x38, 0xBD, 0xF8) : Color.FromRgb(0x02, 0x84, 0xC7);
        Color errCol = dark ? Color.FromRgb(0xFB, 0x71, 0x85) : Color.FromRgb(0xDC, 0x26, 0x26);
        Color idealCol = dark ? Color.FromRgb(0xFB, 0xBF, 0x24) : Color.FromRgb(0xB4, 0x53, 0x09);

        // Top-right compact legend first so title truncates cleanly without collision
        double legX = w - 14.0;
        void DrawLegendDot(string text, Color c, bool isCross = false)
        {
            var ft = MakeText(text, 10.5, InkMutedBrush);
            double itemW = ft.Width + 24.0;
            if (legX - itemW < 96.0) return;
            legX -= ft.Width;
            dc.DrawText(ft, new Point(legX, 10));
            legX -= 13.0;
            if (isCross)
            {
                var p = GetPen(c, 1.5);
                dc.DrawLine(p, new Point(legX - 3.5, 16.5), new Point(legX + 3.5, 16.5));
                dc.DrawLine(p, new Point(legX, 13.0), new Point(legX, 20.0));
            }
            else
            {
                dc.DrawEllipse(GetBrush(c), null, new Point(legX, 16.5), 3.4, 3.4);
            }
            legX -= 12.0;
        }

        if (_constellationShowIdeal) DrawLegendDot(Pick("理想点", "Ideal"), idealCol, isCross: true);
        if (data.ErrorCount > 0) DrawLegendDot(Pick($"错判 ({data.ErrorCount})", $"Err ({data.ErrorCount})"), errCol);
        DrawLegendDot(Pick($"实仿 ({data.Samples.Count})", $"Rx ({data.Samples.Count})"), rxCol);

        var titleFt = MakeText(_title, 12.5, InkPrimaryBrush, bold: true);
        titleFt.MaxTextWidth = Math.Max(legX - 18.0, 48.0);
        titleFt.MaxLineCount = 1;
        titleFt.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(titleFt, new Point(12, 8));

        // 1:1 strictly square I/Q coordinate system
        double topM = 34.0;
        double botM = 46.0;
        double sideM = 46.0;
        double availW = Math.Max(w - sideM * 2.0, 120.0);
        double availH = Math.Max(h - topM - botM, 120.0);
        double side = Math.Min(availW, availH);
        double sqLeft = (w - side) * 0.5;
        double sqTop = topM + (availH - side) * 0.5;
        var sqRect = new Rect(sqLeft, sqTop, side, side);

        double ext = Math.Max(data.PlotExtent, 0.5);
        double half = side * 0.5;
        double cx = sqLeft + half;
        double cy = sqTop + half;
        SetFramePlotBounds(sqRect, hasDataBounds: true, xMin: -ext, xMax: ext, yMin: -ext, yMax: ext);

        Point IqToPt(double i, double q) => new(cx + (i / ext) * half, cy - (q / ext) * half);

        var plotBg = GetBrush(dark ? Color.FromRgb(0x11, 0x17, 0x22) : Color.FromRgb(0xFA, 0xFC, 0xFF));
        var borderPen = GetPen(dark ? Color.FromRgb(0x47, 0x55, 0x69) : Color.FromRgb(0x94, 0xA3, 0xB8), 1.2);
        var axisPen = GetPen(dark ? Color.FromArgb(190, 0x64, 0x74, 0x8B) : Color.FromArgb(200, 0x94, 0xA3, 0xB8), 1.05);

        dc.DrawRectangle(plotBg, null, sqRect);
        dc.PushClip(new RectangleGeometry(sqRect));

        // 1. Adaptive decision boundary grid (crisp for <=64-QAM, subtle for 256-QAM, hidden for >=1024-QAM)
        if (data.Order <= 64 || (data.Order == 256 && side >= 260.0))
        {
            byte alpha = data.Order <= 16 ? (dark ? (byte)110 : (byte)135)
                : data.Order <= 64 ? (dark ? (byte)75 : (byte)95)
                : (dark ? (byte)36 : (byte)48);
            var decPen = GetPen(dark ? Color.FromArgb(alpha, 0x47, 0x55, 0x69) : Color.FromArgb(alpha, 0x94, 0xA3, 0xB8),
                0.85, dashKind: data.Order <= 16 ? 3 : 0);

            int gridSide = data.GridSide;
            double halfBoundary = (gridSide - 2) * 0.5;
            for (int b = 0; b < gridSide - 1; b++)
            {
                double v = (b - halfBoundary) * data.SymbolStep;
                if (Math.Abs(v) < 1e-6) continue; // Center I=0 / Q=0 drawn as major axis
                double x = cx + (v / ext) * half;
                double y = cy - (v / ext) * half;
                dc.DrawLine(decPen, new Point(x, sqRect.Top), new Point(x, sqRect.Bottom));
                dc.DrawLine(decPen, new Point(sqRect.Left, y), new Point(sqRect.Right, y));
            }
        }

        // Unit average-energy circle |s| = 1.0 (visual anchor for phase-noise arcs & compression)
        if (data.Order <= 64)
        {
            double unitPx = (1.0 / ext) * half;
            var ringPen = GetPen(dark ? Color.FromArgb(75, 0x64, 0x74, 0x8B) : Color.FromArgb(85, 0x94, 0xA3, 0xB8), 0.9, dashKind: 4);
            dc.DrawEllipse(null, ringPen, new Point(cx, cy), unitPx, unitPx);
        }

        // Major symmetric I=0 / Q=0 axes
        dc.DrawLine(axisPen, new Point(sqRect.Left, cy), new Point(sqRect.Right, cy));
        dc.DrawLine(axisPen, new Point(cx, sqRect.Top), new Point(cx, sqRect.Bottom));

        // 2. Batched symbol clouds (in-bounds & out-of-bounds error bucket)
        EnsureConstellationGeometries(data, sqRect, _constellationShowIdeal);

        byte rxAlpha = data.Order switch
        {
            <= 4 => 145,
            <= 16 => 165,
            <= 64 => 185,
            <= 256 => 205,
            _ => 225
        };
        if (_constOkGeom != null)
            dc.DrawGeometry(GetBrush(Color.FromArgb(rxAlpha, rxCol.R, rxCol.G, rxCol.B)), null, _constOkGeom);
        if (_constErrGeom != null && data.ErrorCount > 0)
            dc.DrawGeometry(GetBrush(Color.FromArgb(225, errCol.R, errCol.G, errCol.B)), null, _constErrGeom);

        // 3. Ideal reference crosses on top
        if (_constellationShowIdeal && _constIdealGeom != null)
        {
            byte idealAlpha = data.Order <= 64 ? (byte)225 : data.Order <= 256 ? (byte)185 : (byte)125;
            double idealWidth = data.Order <= 64 ? 1.35 : data.Order <= 256 ? 1.05 : 0.85;
            dc.DrawGeometry(null, GetPen(Color.FromArgb(idealAlpha, idealCol.R, idealCol.G, idealCol.B), idealWidth), _constIdealGeom);
        }

        dc.Pop(); // end square clip
        dc.DrawRectangle(null, borderPen, sqRect);

        // 4. Symmetric I & Q numeric ticks outside the square frame
        double tickStep = ext <= 1.35 ? 0.5 : ext <= 2.4 ? 1.0 : 1.5;
        int maxTickIdx = (int)Math.Floor((ext * 0.98) / tickStep);
        for (int ti = -maxTickIdx; ti <= maxTickIdx; ti++)
        {
            double val = ti * tickStep;
            string lbl = Math.Abs(val) < 1e-6 ? "0" : val.ToString("0.#", CultureInfo.InvariantCulture);
            double x = cx + (val / ext) * half;
            double y = cy - (val / ext) * half;

            dc.DrawLine(borderPen, new Point(x, sqRect.Bottom), new Point(x, sqRect.Bottom + 3.5));
            var xFt = MakeText(lbl, 10.0, InkMutedBrush, mono: true);
            dc.DrawText(xFt, new Point(x - xFt.Width * 0.5, sqRect.Bottom + 4.5));

            dc.DrawLine(borderPen, new Point(sqRect.Left - 3.5, y), new Point(sqRect.Left, y));
            var yFt = MakeText(lbl, 10.0, InkMutedBrush, mono: true);
            dc.DrawText(yFt, new Point(sqRect.Left - yFt.Width - 6.0, y - yFt.Height * 0.5));
        }

        // Concise I & Q axis labels (placed outside right of I-axis and inside top margin of Q-axis to never collide with header)
        var iLbl = MakeText("I", 10.5, InkMutedBrush, bold: true);
        dc.DrawText(iLbl, new Point(sqRect.Right + 7.0, cy - iLbl.Height * 0.5));
        var qLbl = MakeText("Q", 10.5, InkMutedBrush, bold: true);
        dc.DrawText(qLbl, new Point(cx + 5.0, sqRect.Top + 3.0));

        // 5. Compact bottom engineering HUD (A-P2-02 clipped count + A-P2-05 sample count clarity)
        string evmTxt = _constellationUseDbUnit
            ? $"{data.AnalyticalEvmDb:F2} dB ({data.AnalyticalEvmPct:F2}%)"
            : $"{data.AnalyticalEvmPct:F2}% ({data.AnalyticalEvmDb:F1} dB)";
        string serTxt = data.ErrorCount == 0
            ? $"{EvmEngine.FormatSerDisplay(data, includeCount: false)} [0/{data.Samples.Count}]"
            : EvmEngine.FormatSerDisplay(data, includeCount: true);
        string clipNote = _constClippedCount > 0
            ? Pick($"  ·  ⚠ {_constClippedCount}/{data.Samples.Count} 点超视野", $"  ·  ⚠ {_constClippedCount}/{data.Samples.Count} clipped")
            : "";
        string hudText = $"{data.OrderLabel}  ·  EVM {evmTxt}  ·  MER {data.MerDb:F1} dB  ·  {serTxt}  ·  {data.DominantDistortionLabel}{clipNote}";
        var hudFt = MakeText(hudText, 10.5, InkMutedBrush);
        hudFt.MaxTextWidth = Math.Max(w - 24.0, 100.0);
        hudFt.MaxLineCount = 1;
        hudFt.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(hudFt, new Point(Math.Max(12.0, (w - hudFt.Width) * 0.5), h - 20.0));

        // 6. Interactive hover: snap to nearest ideal QAM symbol & display local cluster EVM
        if (_hoverPt is Point hp && sqRect.Contains(hp))
        {
            double hovI = ((hp.X - cx) / half) * ext;
            double hovQ = ((cy - hp.Y) / half) * ext;
            int gSide = data.GridSide;
            double halfSpan = (gSide - 1) * 0.5;
            int ii = Math.Clamp((int)Math.Round(hovI / data.SymbolStep + halfSpan), 0, gSide - 1);
            int qi = Math.Clamp((int)Math.Round(hovQ / data.SymbolStep + halfSpan), 0, gSide - 1);
            int symIdx = qi * gSide + ii;
            if (symIdx >= 0 && symIdx < data.IdealSymbols.Count)
            {
                var (sI, sQ) = data.IdealSymbols[symIdx];
                var anchor = IqToPt(sI, sQ);

                // Highlight hovered ideal symbol cell (scale hover ring cleanly to symbol spacing on high-order QAM)
                double cellPx = (data.SymbolStep / ext) * half;
                if (data.Order <= 256)
                {
                    var cellRect = new Rect(anchor.X - cellPx * 0.5, anchor.Y - cellPx * 0.5, cellPx, cellPx);
                    cellRect.Intersect(sqRect);
                    dc.DrawRectangle(HoverTintBrush, GetPen(rxCol, 1.0, dashKind: 3), cellRect);
                }
                double hoverRingR = data.Order >= 1024 ? Math.Clamp(cellPx * 0.65, 2.2, 4.0) : 5.5;
                dc.DrawEllipse(null, GetPen(idealCol, data.Order >= 1024 ? 1.3 : 1.8), anchor, hoverRingR, hoverRingR);

                int perSym = data.Samples.Count / Math.Max(data.Order, 1);
                int start = symIdx * perSym;
                int end = Math.Min(start + perSym, data.Samples.Count);
                int cnt = 0, errs = 0;
                double errSq = 0.0;
                for (int k = start; k < end; k++)
                {
                    var sp = data.Samples[k];
                    double dI = sp.RxI - sp.IdealI;
                    double dQ = sp.RxQ - sp.IdealQ;
                    errSq += dI * dI + dQ * dQ;
                    if (sp.SymbolError) errs++;
                    cnt++;
                }
                double localRmsPct = cnt > 0 ? Math.Sqrt(errSq / cnt) * 100.0 : 0.0;
                double localDb = EvmEngine.PctToDb(localRmsPct);

                var lines = new List<(string Text, Color Color)>
                {
                    (Pick($"理想符号 ({sI:+0.000;-0.000;0.000}, {sQ:+0.000;-0.000;0.000})",
                          $"Ideal ({sI:+0.000;-0.000;0.000}, {sQ:+0.000;-0.000;0.000})"), InkPrimaryColor),
                    (Pick($"局部 RMS EVM: {localRmsPct:F2}% ({localDb:F1} dB) · 样本 {cnt}",
                          $"Local RMS EVM: {localRmsPct:F2}% ({localDb:F1} dB) · n={cnt}"), rxCol),
                    (Pick($"硬判决错判: {errs} / {cnt}", $"Hard-Decision Errors: {errs} / {cnt}"), errs > 0 ? errCol : InkMutedColor),
                    (data.ModelTag, InkMutedColor)
                };
                DrawGlassTooltip(dc, w, h, anchor.X, anchor.Y, lines);
            }
        }
    }
}
