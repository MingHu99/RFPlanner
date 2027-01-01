using System.Windows;
using System.Windows.Media;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Controls;

public sealed partial class RfChartCanvas
{
    private void DrawSeriesMarker(DrawingContext dc, Point center, Color color, ChartMarkerShape shape, double radius, bool filled)
    {
        if (shape == ChartMarkerShape.None) return;
        Brush fill = filled ? GetBrush(color) : SurfaceFillBrush;
        Pen pen = filled ? WhiteDotRingPen : GetPen(color, 1.85, round: true);

        switch (shape)
        {
            case ChartMarkerShape.Square:
                {
                    double s = radius * 0.92;
                    dc.DrawRoundedRectangle(fill, pen, new Rect(center.X - s, center.Y - s, s * 2, s * 2), 1.0, 1.0);
                    break;
                }
            case ChartMarkerShape.Diamond:
                {
                    double d = radius * 1.18;
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(center.X, center.Y - d), true, true);
                        ctx.LineTo(new Point(center.X + d, center.Y), true, false);
                        ctx.LineTo(new Point(center.X, center.Y + d), true, false);
                        ctx.LineTo(new Point(center.X - d, center.Y), true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(fill, pen, geo);
                    break;
                }
            case ChartMarkerShape.TriangleUp:
                {
                    double h = radius * 1.15;
                    double w = radius * 1.12;
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(center.X, center.Y - h), true, true);
                        ctx.LineTo(new Point(center.X + w, center.Y + h * 0.72), true, false);
                        ctx.LineTo(new Point(center.X - w, center.Y + h * 0.72), true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(fill, pen, geo);
                    break;
                }
            case ChartMarkerShape.TriangleDown:
                {
                    double h = radius * 1.15;
                    double w = radius * 1.12;
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(center.X - w, center.Y - h * 0.72), true, true);
                        ctx.LineTo(new Point(center.X + w, center.Y - h * 0.72), true, false);
                        ctx.LineTo(new Point(center.X, center.Y + h), true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(fill, pen, geo);
                    break;
                }
            case ChartMarkerShape.Cross:
                {
                    double c = radius * 0.95;
                    var cp = GetPen(color, filled ? 2.4 : 1.9, round: true);
                    if (filled)
                        dc.DrawEllipse(SurfaceFillBrush, null, center, radius + 1.2, radius + 1.2);
                    dc.DrawLine(cp, new Point(center.X - c, center.Y), new Point(center.X + c, center.Y));
                    dc.DrawLine(cp, new Point(center.X, center.Y - c), new Point(center.X, center.Y + c));
                    break;
                }
            default:
                dc.DrawEllipse(fill, pen, center, radius, radius);
                break;
        }
    }

    private void DrawAnnotationIconMarker(DrawingContext dc, Point center, Color color, ChartAnnotationIcon icon)
    {
        dc.DrawEllipse(GetBrush(Color.FromArgb(50, color.R, color.G, color.B)), null, center, 10.5, 10.5);
        switch (icon)
        {
            case ChartAnnotationIcon.CompressionDiamond:
                {
                    const double r = 6.6;
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(center.X, center.Y - r), true, true);
                        ctx.LineTo(new Point(center.X + r, center.Y), true, false);
                        ctx.LineTo(new Point(center.X, center.Y + r), true, false);
                        ctx.LineTo(new Point(center.X - r, center.Y), true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(GetBrush(color), GetPen(Colors.White, 1.6, round: true), geo);
                    dc.DrawEllipse(Brushes.White, null, center, 1.7, 1.7);
                    break;
                }
            case ChartAnnotationIcon.WarningTriangle:
                {
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(center.X, center.Y - 6.8), true, true);
                        ctx.LineTo(new Point(center.X + 6.4, center.Y + 4.8), true, false);
                        ctx.LineTo(new Point(center.X - 6.4, center.Y + 4.8), true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(GetBrush(color), GetPen(Colors.White, 1.5, round: true), geo);
                    dc.DrawEllipse(Brushes.White, null, new Point(center.X, center.Y + 1.2), 1.3, 1.3);
                    break;
                }
            default:
                dc.DrawEllipse(GetBrush(color), WhiteDotRingPen, center, 5.2, 5.2);
                break;
        }
    }

    private static void DrawMiniLegendIcon(DrawingContext dc, Point center, Color color, ChartAnnotationIcon icon)
    {
        if (icon == ChartAnnotationIcon.CompressionDiamond)
        {
            const double r = 4.5;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(center.X, center.Y - r), true, true);
                ctx.LineTo(new Point(center.X + r, center.Y), true, false);
                ctx.LineTo(new Point(center.X, center.Y + r), true, false);
                ctx.LineTo(new Point(center.X - r, center.Y), true, false);
            }
            geo.Freeze();
            dc.DrawGeometry(GetBrush(color), null, geo);
        }
        else if (icon == ChartAnnotationIcon.WarningTriangle)
        {
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(center.X, center.Y - 4.4), true, true);
                ctx.LineTo(new Point(center.X + 4.4, center.Y + 3.6), true, false);
                ctx.LineTo(new Point(center.X - 4.4, center.Y + 3.6), true, false);
            }
            geo.Freeze();
            dc.DrawGeometry(GetBrush(color), null, geo);
        }
    }

    private enum StageAxisTier { SingleRow, StaggeredTwoRow, CompactNumeric }

    private static (StageAxisTier Tier, double PadB) ResolveStageAxisLayout(double slotW)
    {
        if (slotW >= 32.0) return (StageAxisTier.SingleRow, 52.0);
        if (slotW >= 16.0) return (StageAxisTier.StaggeredTwoRow, 84.0);
        return (StageAxisTier.CompactNumeric, 36.0);
    }

    private void DrawStageAxis(
        DrawingContext dc,
        IReadOnlyList<ChartStageAxisItem> items,
        Func<int, double> mapX,
        double padL,
        double padT,
        double plotW,
        double plotH,
        double canvasW,
        double slotW,
        StageAxisTier tier,
        int hoveredIdx,
        bool drawTicks)
    {
        int n = items.Count;
        if (n == 0) return;

        double axisY = padT + plotH;
        double minX = Math.Max(4.0, padL - 14.0);
        double maxX = canvasW - 4.0;

        if (tier == StageAxisTier.CompactNumeric)
        {
            // Dense 50+ stage chains: clean thinned S* ticks + crisp colored status dots + hovered badge
            var dangerCol = ThemeSeriesColor(Color.FromRgb(0xDC, 0x26, 0x26));
            var warnCol = ThemeSeriesColor(Color.FromRgb(0xD9, 0x77, 0x06));
            var accentCol = ThemeSeriesColor(Color.FromRgb(0x02, 0x84, 0xC7));
            var lastFt = MakeText(items[n - 1].ShortLabel, 10.0, InkMutedBrush);
            double lastX = mapX(n - 1);
            double lastLeft = Math.Clamp(lastX - lastFt.Width * 0.5, minX, Math.Max(minX, maxX - lastFt.Width));
            double prevRight = double.NegativeInfinity;

            for (int i = 0; i < n; i++)
            {
                var it = items[i];
                double x = mapX(i);
                bool isDanger = it.Compressed || it.Status == LevelStatus.Overloaded;
                bool isWarn = !isDanger && it.Status == LevelStatus.NearCompression;
                bool isSel = i == _selectedStageIndex;
                bool isHov = i == hoveredIdx || isSel;
                _stageAxisHitRects.Add((new Rect(x - Math.Max(slotW * 0.5, 8.0), axisY, Math.Max(slotW, 16.0), 34.0), i));

                if (drawTicks)
                    dc.DrawLine(AxisPen, new Point(x, axisY), new Point(x, axisY + (isHov ? 5 : 3)));

                if (isDanger || isWarn)
                {
                    var dotCol = isDanger ? dangerCol : warnCol;
                    dc.DrawEllipse(GetBrush(dotCol), null, new Point(x, axisY + 7), 2.8, 2.8);
                }

                Brush lblBrush = isDanger ? GetBrush(dangerCol)
                    : isWarn ? GetBrush(warnCol)
                    : isHov ? GetBrush(accentCol)
                    : InkMutedBrush;
                var ft = MakeText(it.ShortLabel, 11.0, lblBrush, bold: isDanger || isWarn || isHov);
                double lx = Math.Clamp(x - ft.Width * 0.5, minX, Math.Max(minX, maxX - ft.Width));
                bool isEndpoint = i == 0 || i == n - 1;
                if (i == n - 1)
                {
                    if (lx >= prevRight + 4.0 || n == 1)
                        dc.DrawText(ft, new Point(lx, axisY + 12));
                }
                else if (isEndpoint || (lx >= prevRight + 6.0 && lx + ft.Width + 6.0 <= lastLeft))
                {
                    if (isHov)
                    {
                        dc.DrawRoundedRectangle(GetBrush(Color.FromArgb(26, accentCol.R, accentCol.G, accentCol.B)),
                            GetPen(Color.FromArgb(145, accentCol.R, accentCol.G, accentCol.B), 1.0),
                            new Rect(lx - 3, axisY + 10.5, ft.Width + 6, ft.Height + 2), 3, 3);
                    }
                    dc.DrawText(ft, new Point(lx, axisY + 12));
                    prevRight = lx + ft.Width;
                }
            }
            return;
        }

        double dpi = _exportDpiOverride ?? VisualTreeHelper.GetDpi(this).PixelsPerDip;
        bool staggered = tier == StageAxisTier.StaggeredTwoRow;
        double effectivePitch = staggered ? slotW * 2.0 : slotW;
        double maxIconW = staggered
            ? Math.Clamp(effectivePitch - 8.0, 20.0, 26.0)
            : Math.Clamp(effectivePitch - 6.0, 22.0, 30.0);
        double maxIconH = staggered ? 17.0 : 19.0;
        double row0Y = axisY + 7.0;
        double row1Y = axisY + 43.0;
        var stemPen = GetPen(Color.FromArgb(115, InkMutedColor.R, InkMutedColor.G, InkMutedColor.B), 1.0);

        double prevRightRow0 = double.NegativeInfinity;
        double prevRightRow1 = double.NegativeInfinity;

        for (int i = 0; i < n; i++)
        {
            double x = mapX(i);
            bool oddRow = staggered && (i % 2 == 1);
            if (oddRow)
            {
                dc.DrawLine(stemPen, new Point(x, axisY), new Point(x, row1Y - 2.0));
            }
            else if (drawTicks)
            {
                dc.DrawLine(AxisPen, new Point(x, axisY), new Point(x, axisY + 3.5));
            }

            if (oddRow)
                prevRightRow1 = DrawStageAxisSlot(dc, items[i], i, x, row1Y, maxIconW, maxIconH, dpi, prevRightRow1, minX, maxX, i == hoveredIdx, i == _selectedStageIndex);
            else
                prevRightRow0 = DrawStageAxisSlot(dc, items[i], i, x, row0Y, maxIconW, maxIconH, dpi, prevRightRow0, minX, maxX, i == hoveredIdx, i == _selectedStageIndex);
        }
    }

    private double DrawStageAxisSlot(
        DrawingContext dc,
        ChartStageAxisItem item,
        int stageIndex,
        double cx,
        double topY,
        double maxIconW,
        double maxIconH,
        double dpi,
        double prevTextRight,
        double minX,
        double maxX,
        bool isHovered,
        bool isSelected)
    {
        double scale = Math.Min(maxIconW / 50.0, maxIconH / 38.0);
        double iconW = 50.0 * scale;
        double iconH = 38.0 * scale;
        double iconCy = topY + maxIconH * 0.5;
        _stageAxisHitRects.Add((new Rect(cx - iconW * 0.5 - 5, topY - 3, iconW + 10, maxIconH + 20), stageIndex));

        bool isDanger = item.Compressed || item.Status == LevelStatus.Overloaded;
        bool isWarn = !isDanger && item.Status == LevelStatus.NearCompression;
        bool isHighlighted = isHovered || isSelected;
        var dangerCol = ThemeSeriesColor(Color.FromRgb(0xDC, 0x26, 0x26));
        var warnCol = ThemeSeriesColor(Color.FromRgb(0xD9, 0x77, 0x06));
        var accentCol = ThemeSeriesColor(Color.FromRgb(0x02, 0x84, 0xC7));
        if (isDanger || isWarn || isHighlighted)
        {
            var hlCol = isDanger ? dangerCol
                : isWarn ? warnCol
                : accentCol;
            byte fillAlpha = (byte)(isHighlighted && !isDanger && !isWarn ? (isSelected ? 34 : 24) : 30);
            dc.DrawRoundedRectangle(
                GetBrush(Color.FromArgb(fillAlpha, hlCol.R, hlCol.G, hlCol.B)),
                GetPen(Color.FromArgb(isSelected ? (byte)210 : (byte)165, hlCol.R, hlCol.G, hlCol.B), isSelected ? 1.5 : (isHovered ? 1.2 : 1.0)),
                new Rect(cx - iconW * 0.5 - 3, iconCy - iconH * 0.5 - 2, iconW + 6, iconH + 4),
                4, 4);
        }

        var iconTone = isDanger ? RfIconTone.Danger : isHighlighted ? RfIconTone.Accent : RfIconTone.Normal;
        dc.PushTransform(new TranslateTransform(cx - iconW * 0.5, iconCy - iconH * 0.5));
        dc.PushTransform(new ScaleTransform(scale, scale));
        if (item.Bypassed) dc.PushOpacity(0.42);
        RfSymbolIcon.DrawSymbol(
            dc,
            item.Kind,
            item.FilterType,
            item.SplitterType,
            item.SwitchType,
            item.SfbBranchCount,
            item.SfbActiveBranch,
            25.0, 19.0,
            dpi,
            item.AttenuatorType,
            UseDarkPalette,
            monochromeTone: iconTone);
        if (item.Bypassed) dc.Pop();
        dc.Pop();
        dc.Pop();

        Brush lblBrush = isDanger
            ? GetBrush(dangerCol)
            : isWarn
                ? GetBrush(warnCol)
                : isHighlighted
                    ? GetBrush(accentCol)
                    : InkMutedBrush;
        var lbl = MakeText(item.ShortLabel, 11.0, lblBrush, bold: isDanger || isWarn || isHighlighted);
        double lblLeft = Math.Clamp(cx - lbl.Width * 0.5, minX, Math.Max(minX, maxX - lbl.Width));
        if (lblLeft >= prevTextRight + 2.5)
        {
            dc.DrawText(lbl, new Point(lblLeft, topY + maxIconH + 2.5));
            return lblLeft + lbl.Width;
        }
        return prevTextRight;
    }
}
