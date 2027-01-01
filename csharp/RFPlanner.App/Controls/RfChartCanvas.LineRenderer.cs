using System.Globalization;
using System.Windows;
using System.Windows.Media;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

public sealed partial class RfChartCanvas
{
    private double? _lineYMinOverride;
    private double? _lineYMaxOverride;
    private double? _lineYStepOverride;

    private void RenderLineChart(DrawingContext dc, double w, double h)
    {
        if (_xLabels.Count == 0)
        {
            if (!string.IsNullOrEmpty(_title))
                dc.DrawText(MakeText(_title, 12.5, InkPrimaryBrush, bold: true), new Point(18, 10));
            return;
        }

        if (_series.Count == 0)
        {
            if (!string.IsNullOrEmpty(_title))
            {
                var tFt = MakeText(_title, 12.5, InkPrimaryBrush, bold: true);
                dc.DrawText(tFt, new Point(18, 10));
            }
            var emptyFt = MakeText(Pick("请在右侧勾选至少一条需要显示的曲线", "Select at least one curve on the right to display"), 12, InkMutedBrush);
            dc.DrawText(emptyFt, new Point((w - emptyFt.Width) * 0.5, (h - emptyFt.Height) * 0.5));
            return;
        }

        var visibleSeries = _series.Where(sr => !_hiddenSeriesNames.Contains(sr.Name)).ToList();
        if (visibleSeries.Count == 0) visibleSeries = _series;

        bool hasLeftData = visibleSeries.Any(sr => !sr.UseRightAxis && sr.Values.Any(v => v.HasValue && double.IsFinite(v.Value)));
        bool hasRightData = visibleSeries.Any(sr => sr.UseRightAxis && sr.Values.Any(v => v.HasValue && double.IsFinite(v.Value)));
        if (!hasLeftData && !hasRightData)
        {
            if (!string.IsNullOrEmpty(_title))
                dc.DrawText(MakeText(_title, 12.5, InkPrimaryBrush, bold: true), new Point(18, 10));
            string emptyMsg = _series.Select(s => s.NullTooltipText).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))
                ?? Pick("当前所选曲线暂无有效数据", "No valid data for selected curves");
            var emptyFt = MakeText(emptyMsg, 12, InkMutedBrush);
            dc.DrawText(emptyFt, new Point(Math.Max(18, (w - emptyFt.Width) * 0.5), Math.Max(34, (h - emptyFt.Height) * 0.5)));
            return;
        }
        bool dualAxis = hasLeftData && hasRightData;
        bool IsRight(bool flag) => dualAxis && flag;
        bool HasAxisData(bool right) => right ? hasRightData : hasLeftData;
        bool ShouldIncludeOverlay(bool right) => (!hasLeftData && !hasRightData) || HasAxisData(right);

        string effLeftUnit = (!hasLeftData && hasRightData && !string.IsNullOrEmpty(_rightYUnit)) ? _rightYUnit : _yUnit;
        string effRightUnit = dualAxis ? _rightYUnit : "";

        // Compute clean engineering Left & (optional) Right Y ticks first so padL / padR fit every label cleanly
        double rawMinL = double.PositiveInfinity, rawMaxL = double.NegativeInfinity;
        double rawMinR = double.PositiveInfinity, rawMaxR = double.NegativeInfinity;

        void Accum(double v, bool right)
        {
            if (!double.IsFinite(v)) return;
            if (right)
            {
                if (v < rawMinR) rawMinR = v;
                if (v > rawMaxR) rawMaxR = v;
            }
            else
            {
                if (v < rawMinL) rawMinL = v;
                if (v > rawMaxL) rawMaxL = v;
            }
        }

        foreach (var sr in visibleSeries)
        {
            bool r = IsRight(sr.UseRightAxis);
            foreach (var v in sr.Values)
                if (v.HasValue) Accum(v.Value, r);
        }
        foreach (var rl in _refLines)
            if (ShouldIncludeOverlay(rl.UseRightAxis))
                Accum(rl.Value, IsRight(rl.UseRightAxis));
        foreach (var ann in _pointAnnotations)
        {
            if (!ShouldIncludeOverlay(ann.UseRightAxis)) continue;
            bool r = IsRight(ann.UseRightAxis);
            Accum(ann.YValue, r);
            if (ann.SecondaryYValue is double sy) Accum(sy, r);
        }

        var (yMinL, yMaxL, yStepL) = (_lineYMinOverride.HasValue && _lineYMaxOverride.HasValue && _lineYMaxOverride.Value > _lineYMinOverride.Value)
            ? (_lineYMinOverride.Value, _lineYMaxOverride.Value, _lineYStepOverride ?? Math.Max((_lineYMaxOverride.Value - _lineYMinOverride.Value) / 4.0, 1e-6))
            : ComputeNiceRange(rawMinL, rawMaxL, 5);
        var yTicksL = new List<(double Val, FormattedText Ft)>();
        double maxYLabelWL = 28;
        int guard = 0;
        for (double v = yMinL; v <= yMaxL + yStepL * 0.25 && guard++ < 16; v += yStepL)
        {
            var ft = MakeText(FormatTick(v, yStepL), 11.5, InkMutedBrush, mono: true);
            if (ft.Width > maxYLabelWL) maxYLabelWL = ft.Width;
            yTicksL.Add((v, ft));
        }
        FormattedText? yUnitFtL = string.IsNullOrEmpty(effLeftUnit) ? null : MakeText(effLeftUnit, 11.0, InkMutedBrush, bold: dualAxis);
        if (yUnitFtL != null && yUnitFtL.Width > maxYLabelWL) maxYLabelWL = yUnitFtL.Width;

        double yMinR = 0, yMaxR = 1, yStepR = 0.2;
        var yTicksR = new List<(double Val, FormattedText Ft)>();
        FormattedText? yUnitFtR = null;
        double maxYLabelWR = 0;
        Color rightAccentColor = InkPrimaryColor;
        if (dualAxis)
        {
            var rightSeriesList = visibleSeries.Where(sr => sr.UseRightAxis && sr.Values.Any(v => v.HasValue && double.IsFinite(v.Value))).ToList();
            // Tint right-axis unit only when a single series owns the right axis; use clean neutral ink when shared
            if (rightSeriesList.Count == 1)
                rightAccentColor = ThemeSeriesColor(rightSeriesList[0].Color);
            var rightInkBrush = InkMutedBrush;
            var rightUnitBrush = GetBrush(rightAccentColor);

            (yMinR, yMaxR, yStepR) = ComputeNiceRange(rawMinR, rawMaxR, 5);
            maxYLabelWR = 28;
            int guardR = 0;
            for (double v = yMinR; v <= yMaxR + yStepR * 0.25 && guardR++ < 16; v += yStepR)
            {
                var ft = MakeText(FormatTick(v, yStepR), 11.5, rightInkBrush, mono: true);
                if (ft.Width > maxYLabelWR) maxYLabelWR = ft.Width;
                yTicksR.Add((v, ft));
            }
            if (!string.IsNullOrEmpty(effRightUnit))
            {
                yUnitFtR = MakeText(effRightUnit, 11.0, rightUnitBrush, bold: true);
                if (yUnitFtR.Width > maxYLabelWR) maxYLabelWR = yUnitFtR.Width;
            }
        }

        bool useStageIcons = _stageAxisItems.Count > 0 && _stageAxisItems.Count == _xLabels.Count;
        double padL = Math.Max(54, Math.Ceiling(maxYLabelWL + 14));
        double padR = dualAxis
            ? Math.Max(54, Math.Ceiling(maxYLabelWR + 16))
            : (useStageIcons ? 24 : 20);

        // Title + interactive clickable wrapping Legend (P2-3: click any series to toggle visibility live)
        FormattedText? titleFt = string.IsNullOrEmpty(_title) ? null : MakeText(_title, 12.5, InkPrimaryBrush, bold: true);
        var legendEntries = new List<(double Width, Action<double, double> Draw)>();
        foreach (var sr in _series)
        {
            string lbl = dualAxis && sr.UseRightAxis ? $"{sr.Name} [{Pick("右", "R")}]" : sr.Name;
            bool isHidden = _hiddenSeriesNames.Contains(sr.Name);
            var ft = MakeText(lbl, 11.5, InkMutedBrush);
            var localSr = sr;
            double itemW = ft.Width + 28;
            legendEntries.Add((itemW, (x, y) =>
            {
                var hitRect = new Rect(x - 4, y - 2, itemW + 6, ft.Height + 4);
                _legendHitRects.Add((hitRect, localSr.Name));
                if (_hoverPt is Point hpLeg && hitRect.Contains(hpLeg))
                    dc.DrawRoundedRectangle(HoverTintBrush, null, hitRect, 4, 4);
                if (isHidden) dc.PushOpacity(0.38);
                double lineY = y + ft.Height * 0.5;
                int dk = SeriesDashKind(localSr.EffectiveLineStyle, forLegend: true);
                Color col = ThemeSeriesColor(localSr.Color);
                dc.DrawLine(GetPen(col, 2.2, dk), new Point(x, lineY), new Point(x + 20, lineY));
                if (localSr.Marker != ChartMarkerShape.None)
                    DrawSeriesMarker(dc, new Point(x + 10, lineY), col, localSr.Marker, radius: 3.1, filled: false);
                dc.DrawText(ft, new Point(x + 24, y));
                if (isHidden)
                {
                    dc.DrawLine(GetPen(InkMutedColor, 1.1), new Point(x + 24, lineY), new Point(x + 24 + ft.Width, lineY));
                    dc.Pop();
                }
            }));
        }
        bool hasCompDiamond = _pointAnnotations.Any(a => a.Icon == ChartAnnotationIcon.CompressionDiamond);
        bool hasWarnTri = _pointAnnotations.Any(a => a.Icon == ChartAnnotationIcon.WarningTriangle);
        if (hasCompDiamond)
        {
            var ft = MakeText(Pick("压缩", "Compressed"), 10.5, InkMutedBrush);
            legendEntries.Add((ft.Width + 16, (x, y) =>
            {
                DrawMiniLegendIcon(dc, new Point(x + 5, y + ft.Height * 0.5), Color.FromRgb(0xDC, 0x26, 0x26), ChartAnnotationIcon.CompressionDiamond);
                dc.DrawText(ft, new Point(x + 14, y + 0.5));
            }));
        }
        if (hasWarnTri)
        {
            var ft = MakeText(Pick("临近压缩", "Near P1dB"), 10.5, InkMutedBrush);
            legendEntries.Add((ft.Width + 16, (x, y) =>
            {
                DrawMiniLegendIcon(dc, new Point(x + 5, y + ft.Height * 0.5), Color.FromRgb(0xD9, 0x77, 0x06), ChartAnnotationIcon.WarningTriangle);
                dc.DrawText(ft, new Point(x + 14, y + 0.5));
            }));
        }

        const double legGap = 10.0;
        double totalLegW = legendEntries.Count > 0
            ? legendEntries.Sum(e => e.Width) + legGap * (legendEntries.Count - 1)
            : 0.0;
        double availRowW = Math.Max(w - padL - padR, 80);
        bool fitsInline = titleFt == null
            ? totalLegW <= availRowW
            : (titleFt.Width + 18 + totalLegW <= availRowW);

        int legendRows = 1;
        if (!fitsInline && legendEntries.Count > 0)
        {
            double curRowW = 0;
            legendRows = 1;
            foreach (var entry in legendEntries)
            {
                if (curRowW > 0 && curRowW + legGap + entry.Width > availRowW)
                {
                    legendRows++;
                    curRowW = entry.Width;
                }
                else
                {
                    curRowW = curRowW > 0 ? curRowW + legGap + entry.Width : entry.Width;
                }
            }
        }

        double padT = fitsInline ? 38 : (26 + legendRows * 18 + 8);
        double plotW = Math.Max(w - padL - padR, 20);
        int n = _xLabels.Count;
        double stageSlotW = n <= 1 ? plotW : plotW / (n - 1);
        var (stageTier, stagePadB) = ResolveStageAxisLayout(stageSlotW);
        bool hasXAxisTitle = !useStageIcons && !string.IsNullOrEmpty(_xAxisTitle);
        double padB = useStageIcons ? stagePadB : (hasXAxisTitle ? 44 : 34);

        if (titleFt != null)
        {
            titleFt.MaxTextWidth = Math.Max(availRowW - (fitsInline ? totalLegW + 16 : 0), 40);
            titleFt.MaxLineCount = 1;
            titleFt.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(titleFt, new Point(padL, 6));
        }

        if (fitsInline)
        {
            double lx = w - padR - totalLegW;
            foreach (var entry in legendEntries)
            {
                entry.Draw(lx, 8);
                lx += entry.Width + legGap;
            }
        }
        else if (legendEntries.Count > 0)
        {
            double lx = padL;
            double ly = 26;
            foreach (var entry in legendEntries)
            {
                if (lx > padL && lx + entry.Width > padL + availRowW)
                {
                    lx = padL;
                    ly += 18;
                }
                entry.Draw(lx, ly);
                lx += entry.Width + legGap;
            }
        }

        double plotH = Math.Max(h - padT - padB, 20);
        ResolveLineChartXBounds(_xLabels, out double dataXMin, out double dataXMax);
        bool hasDataY = double.IsFinite(yMinL) && double.IsFinite(yMaxL) && yMaxL > yMinL;
        bool hasDataYR = dualAxis && double.IsFinite(yMinR) && double.IsFinite(yMaxR) && yMaxR > yMinR;
        static string NormUnitTok(string u) => u == "无量纲" ? "Unitless" : u;
        string xUnitTok = "";
        if (!string.IsNullOrEmpty(_xAxisTitle))
        {
            int lp = _xAxisTitle.LastIndexOf('('), rp = _xAxisTitle.LastIndexOf(')');
            if (lp >= 0 && rp > lp + 1) xUnitTok = _xAxisTitle.Substring(lp + 1, rp - lp - 1);
        }
        string axisUnitSig = $"{xUnitTok}|{NormUnitTok(effLeftUnit)}|{NormUnitTok(effRightUnit)}";
        SetFramePlotBounds(new Rect(padL, padT, plotW, plotH), hasDataBounds: hasDataY, dataXMin, dataXMax, yMinL, yMaxL,
            hasRightDataBounds: hasDataYR, yMinR: yMinR, yMaxR: yMaxR, axisUnitSig: axisUnitSig);

        int hoveredIdx = -1;
        if (_hoverPt is Point hpCheck && hpCheck.X >= padL && hpCheck.X <= padL + plotW && hpCheck.Y >= padT && hpCheck.Y <= padT + plotH)
        {
            hoveredIdx = n <= 1
                ? 0
                : Math.Clamp((int)Math.Round((hpCheck.X - padL) / plotW * (n - 1)), 0, n - 1);
        }

        double MapX(int i) => _xLabels.Count <= 1 ? padL + plotW * 0.5 : padL + (plotW * i) / (_xLabels.Count - 1);
        double MapYL(double v) => padT + plotH * (1.0 - (v - yMinL) / Math.Max(yMaxL - yMinL, 1e-18));
        double MapYR(double v) => padT + plotH * (1.0 - (v - yMinR) / Math.Max(yMaxR - yMinR, 1e-18));
        double MapY(double v, bool right) => right ? MapYR(v) : MapYL(v);

        // Horizontal grid & Left Y labels (lift bottom tick slightly when stage icons are shown so S1 never touches bottom-left label)
        foreach (var (val, ft) in yTicksL)
        {
            double y = MapYL(val);
            if (y < padT - 1 || y > padT + plotH + 1) continue;
            dc.DrawLine(GridPen, new Point(padL, y), new Point(padL + plotW, y));
            bool isBottom = useStageIcons && Math.Abs(y - (padT + plotH)) < 1.5;
            double ty = isBottom ? Math.Min(y - ft.Height * 0.5, padT + plotH - ft.Height + 1.0) : y - ft.Height * 0.5;
            dc.DrawText(ft, new Point(padL - ft.Width - 6, ty));
        }
        if (yUnitFtL != null)
            dc.DrawText(yUnitFtL, new Point(Math.Max(6, padL - yUnitFtL.Width - 6), Math.Max(4, padT - yUnitFtL.Height - 5)));

        // Right Y axis spine, ticks & unit label when dual-axis is active (lift bottom tick so S_last icon never touches it)
        if (dualAxis)
        {
            double rxAxis = padL + plotW;
            var rightSpinePen = GetPen(Color.FromArgb(170, rightAccentColor.R, rightAccentColor.G, rightAccentColor.B), 1.2);
            dc.DrawLine(rightSpinePen, new Point(rxAxis, padT), new Point(rxAxis, padT + plotH));
            foreach (var (val, ft) in yTicksR)
            {
                double y = MapYR(val);
                if (y < padT - 1 || y > padT + plotH + 1) continue;
                dc.DrawLine(rightSpinePen, new Point(rxAxis, y), new Point(rxAxis + 3.5, y));
                bool isBottom = useStageIcons && Math.Abs(y - (padT + plotH)) < 1.5;
                double ty = isBottom ? Math.Min(y - ft.Height * 0.5, padT + plotH - ft.Height + 1.0) : y - ft.Height * 0.5;
                dc.DrawText(ft, new Point(rxAxis + 6, ty));
            }
            if (yUnitFtR != null)
            {
                double ux = Math.Clamp(rxAxis + 6, rxAxis + 2, Math.Max(rxAxis + 2, w - yUnitFtR.Width - 4));
                dc.DrawText(yUnitFtR, new Point(ux, Math.Max(4, padT - yUnitFtR.Height - 5)));
            }
        }

        dc.DrawLine(AxisPen, new Point(padL, padT), new Point(padL, padT + plotH));
        dc.DrawLine(AxisPen, new Point(padL, padT + plotH), new Point(padL + plotW, padT + plotH));

        // X axis: adaptive 3-tier RF stage schematic icons + S* index (for cascade plots) or clean unit-deduplicated ticks
        if (useStageIcons)
        {
            DrawStageAxis(dc, _stageAxisItems, MapX, padL, padT, plotW, plotH, w, stageSlotW, stageTier, hoveredIdx, drawTicks: true);
        }
        else if (n == 1)
        {
            double x = MapX(0);
            dc.DrawLine(AxisPen, new Point(x, padT + plotH), new Point(x, padT + plotH + 4));
            var ft = MakeText(_xLabels[0], 10, InkMutedBrush);
            ft.MaxTextWidth = Math.Min(plotW, 130);
            ft.MaxLineCount = 1;
            ft.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(ft, new Point(Math.Clamp(x - ft.Width * 0.5, padL, Math.Max(padL, w - padR - ft.Width)), padT + plotH + 6));
        }
        else if (n >= 2)
        {
            const double minGap = 10.0;
            double maxPerLabelW = Math.Clamp(plotW / Math.Min(n, 8) - 6, 48, 118);

            FormattedText MakeXLabel(int idx)
            {
                var ft = MakeText(_xLabels[idx], 11.5, InkMutedBrush);
                ft.MaxTextWidth = Math.Min(maxPerLabelW, plotW);
                ft.MaxLineCount = 1;
                ft.Trimming = TextTrimming.CharacterEllipsis;
                return ft;
            }

            // Always draw first anchor so narrow widths never lose both endpoint labels
            var firstFt = MakeXLabel(0);
            double firstX = MapX(0);
            double firstLeft = Math.Clamp(firstX - firstFt.Width * 0.5, padL, Math.Max(padL, w - padR - firstFt.Width));
            dc.DrawLine(AxisPen, new Point(firstX, padT + plotH), new Point(firstX, padT + plotH + 4));
            dc.DrawText(firstFt, new Point(firstLeft, padT + plotH + 6));
            double prevRight = firstLeft + firstFt.Width;

            var lastFt = MakeXLabel(n - 1);
            double lastX = MapX(n - 1);
            double lastLeft = Math.Clamp(lastX - lastFt.Width * 0.5, padL, Math.Max(padL, w - padR - lastFt.Width));

            int maxLabels = Math.Max((int)(plotW / 72), 2);
            int step = Math.Max(1, (int)Math.Ceiling((double)(n - 1) / Math.Max(maxLabels - 1, 1)));

            for (int i = step; i < n - 1; i += step)
            {
                double x = MapX(i);
                var ft = MakeXLabel(i);
                double lx = Math.Clamp(x - ft.Width * 0.5, padL, Math.Max(padL, w - padR - ft.Width));
                double rx = lx + ft.Width;
                if (lx < prevRight + minGap) continue;
                if (rx + minGap > lastLeft) continue;
                dc.DrawLine(AxisPen, new Point(x, padT + plotH), new Point(x, padT + plotH + 4));
                dc.DrawText(ft, new Point(lx, padT + plotH + 6));
                prevRight = rx;
            }

            if (lastLeft >= prevRight + minGap * 0.8)
            {
                dc.DrawLine(AxisPen, new Point(lastX, padT + plotH), new Point(lastX, padT + plotH + 4));
                dc.DrawText(lastFt, new Point(lastLeft, padT + plotH + 6));
            }
        }

        if (hasXAxisTitle)
        {
            var xTitleFt = MakeText(_xAxisTitle, 11.0, InkMutedBrush);
            dc.DrawText(xTitleFt, new Point(padL + (plotW - xTitleFt.Width) * 0.5, padT + plotH + 23));
        }

        // Cross-view selected-stage calm vertical highlight band (P2-3)
        if (useStageIcons && _selectedStageIndex >= 0 && _selectedStageIndex < _xLabels.Count)
        {
            double selX = MapX(_selectedStageIndex);
            double selHalfW = _xLabels.Count <= 1
                ? Math.Min(plotW * 0.12, 28.0)
                : Math.Clamp((plotW / Math.Max(_xLabels.Count - 1, 1)) * 0.34, 10.0, 26.0);
            double xL = Math.Max(padL, selX - selHalfW);
            double xR = Math.Min(padL + plotW, selX + selHalfW);
            if (xR > xL + 1.0)
            {
                var accCol = ThemeSeriesColor(Color.FromRgb(0x02, 0x84, 0xC7));
                dc.DrawRectangle(GetBrush(Color.FromArgb(22, accCol.R, accCol.G, accCol.B)), null, new Rect(xL, padT, xR - xL, plotH));
                dc.DrawLine(GetPen(Color.FromArgb(115, accCol.R, accCol.G, accCol.B), 1.0, dashKind: 4), new Point(selX, padT), new Point(selX, padT + plotH));
            }
        }

        // Highlight shaded columns behind annotated stages (e.g., compressed / near-compression stages) BEFORE lines
        if (_pointAnnotations.Count > 0)
        {
            double colHalfW = _xLabels.Count <= 1
                ? Math.Min(plotW * 0.14, 34.0)
                : Math.Clamp((plotW / Math.Max(_xLabels.Count - 1, 1)) * 0.28, 10.0, 32.0);
            foreach (var ann in _pointAnnotations)
            {
                if (!ann.ShadeColumn || ann.XIndex < 0 || ann.XIndex >= _xLabels.Count) continue;
                double ax = MapX(ann.XIndex);
                double xL = Math.Max(padL, ax - colHalfW);
                double xR = Math.Min(padL + plotW, ax + colHalfW);
                if (xR > xL + 1.0)
                {
                    dc.DrawRectangle(
                        GetBrush(Color.FromArgb(26, ann.Color.R, ann.Color.G, ann.Color.B)),
                        null,
                        new Rect(xL, padT, xR - xL, plotH));
                    dc.DrawLine(
                        GetPen(Color.FromArgb(95, ann.Color.R, ann.Color.G, ann.Color.B), 1.0, dashKind: 4),
                        new Point(ax, padT), new Point(ax, padT + plotH));
                }
            }
        }

        // Draw visible series (clipped strictly to plot box so overridden Y ranges never spill outside axes)
        dc.PushClip(new RectangleGeometry(new Rect(padL, padT, plotW, plotH)));
        foreach (var sr in visibleSeries)
        {
            int dk = SeriesDashKind(sr.EffectiveLineStyle, forLegend: false);
            Color srCol = ThemeSeriesColor(sr.Color);
            var pen = GetPen(srCol, sr.StrokeWidth, dk, round: true);
            bool r = IsRight(sr.UseRightAxis);

            var pts = new List<(int Idx, Point Pt)>();
            for (int i = 0; i < sr.Values.Count && i < _xLabels.Count; i++)
            {
                if (sr.Values[i] is double val && double.IsFinite(val))
                    pts.Add((i, new Point(MapX(i), MapY(val, r))));
            }
            if (pts.Count == 0) continue;

            if (sr.FillArea && pts.Count >= 2)
            {
                // Fill each contiguous non-null segment independently so missing/infeasible gaps are never bridged
                int segStart = 0;
                while (segStart < pts.Count)
                {
                    int segEnd = segStart;
                    while (segEnd + 1 < pts.Count && pts[segEnd + 1].Idx == pts[segEnd].Idx + 1)
                        segEnd++;
                    if (segEnd > segStart)
                    {
                        var geo = new StreamGeometry();
                        using (var ctx = geo.Open())
                        {
                            ctx.BeginFigure(new Point(pts[segStart].Pt.X, padT + plotH), true, true);
                            for (int k = segStart; k <= segEnd; k++) ctx.LineTo(pts[k].Pt, false, false);
                            ctx.LineTo(new Point(pts[segEnd].Pt.X, padT + plotH), false, false);
                        }
                        geo.Freeze();
                        dc.DrawGeometry(GetAreaGradient(srCol), null, geo);
                    }
                    segStart = segEnd + 1;
                }
            }

            for (int k = 1; k < pts.Count; k++)
            {
                // Do not bridge straight across null/missing stages (e.g., linear passive stages without single-stage OP1dB)
                if (pts[k].Idx == pts[k - 1].Idx + 1)
                    dc.DrawLine(pen, pts[k - 1].Pt, pts[k].Pt);
            }

            // Always draw a crisp marker for isolated single points even when Marker == None
            if (sr.Marker == ChartMarkerShape.None)
            {
                for (int k = 0; k < pts.Count; k++)
                {
                    bool prevConn = k > 0 && pts[k].Idx == pts[k - 1].Idx + 1;
                    bool nextConn = k + 1 < pts.Count && pts[k + 1].Idx == pts[k].Idx + 1;
                    if (!prevConn && !nextConn)
                        DrawSeriesMarker(dc, pts[k].Pt, srCol, ChartMarkerShape.Circle, radius: 3.2, filled: true);
                }
            }

            if (sr.Marker != ChartMarkerShape.None)
            {
                int markerStride = pts.Count <= 28 ? 1 : Math.Max(4, pts.Count / 8);
                for (int k = 0; k < pts.Count; k++)
                {
                    if (markerStride > 1 && k != 0 && k != pts.Count - 1 && (k % markerStride) != 0)
                        continue;
                    DrawSeriesMarker(dc, pts[k].Pt, srCol, sr.Marker, radius: pts.Count <= 28 ? 3.8 : 3.4, filled: false);
                }
            }
        }
        dc.Pop();

        // Optional per-point numeric data labels (P2-3: priority collision avoidance — selected/annotated/extrema first!)
        if (_showPointValues)
        {
            var placedValBoxes = new List<Rect>();
            var annotatedSet = new HashSet<int>(_pointAnnotations.Select(a => a.XIndex));
            for (int si = 0; si < visibleSeries.Count; si++)
            {
                var sr = visibleSeries[si];
                if (!sr.ShowValues) continue;
                bool isPrimary = si == 0;
                bool r = IsRight(sr.UseRightAxis);
                int minIdx = -1, maxIdx = -1;
                double minV = double.PositiveInfinity, maxV = double.NegativeInfinity;
                int totalValid = 0;
                for (int i = 0; i < sr.Values.Count && i < _xLabels.Count; i++)
                {
                    if (sr.Values[i] is double vv && double.IsFinite(vv))
                    {
                        totalValid++;
                        if (vv < minV) { minV = vv; minIdx = i; }
                        if (vv > maxV) { maxV = vv; maxIdx = i; }
                    }
                }
                int stride = totalValid <= 20 ? 1 : Math.Max(1, (int)Math.Ceiling(totalValid / 10.0));
                var orderedIndices = Enumerable.Range(0, Math.Min(sr.Values.Count, _xLabels.Count))
                    .Where(i => sr.Values[i] is double vv && double.IsFinite(vv)
                        && (stride == 1 || i == 0 || i == _xLabels.Count - 1 || i == minIdx || i == maxIdx || i == _selectedStageIndex || annotatedSet.Contains(i) || (i % stride) == 0))
                    .OrderBy(i => i == _selectedStageIndex || annotatedSet.Contains(i) ? 0
                        : (i == minIdx || i == maxIdx || i == 0 || i == _xLabels.Count - 1) ? 1 : 2)
                    .ToList();

                foreach (int i in orderedIndices)
                {
                    double val = sr.Values[i]!.Value;
                    double px = MapX(i);
                    double py = MapY(val, r);
                    string txt = RfUnits.FormatPointValue(val, sr.AdaptivePrecision);
                    var ft = MakeText(txt, 11.0, GetBrush(ThemeSeriesColor(sr.Color)), bold: isPrimary || i == _selectedStageIndex, mono: true);
                    double bw = ft.Width + 6;
                    double bh = ft.Height + 2;
                    double bx = Math.Clamp(px - bw * 0.5, padL + 2, Math.Max(padL + 2, padL + plotW - bw - 2));

                    double byAbove = py - bh - 7;
                    double byBelow = py + 8;
                    double byHigh = py - bh * 2 - 11;
                    double[] candYs = (si % 2 == 0) ? [byAbove, byBelow, byHigh] : [byBelow, byAbove, byHigh];
                    Rect? chosen = null;
                    foreach (double candY in candYs)
                    {
                        if (candY < padT + 1 || candY + bh > padT + plotH - 1) continue;
                        var boxCand = new Rect(bx - 1.5, candY - 1.0, bw + 3.0, bh + 2.0);
                        if (!placedValBoxes.Any(prev => prev.IntersectsWith(boxCand)))
                        {
                            chosen = new Rect(bx, candY, bw, bh);
                            placedValBoxes.Add(boxCand);
                            break;
                        }
                    }
                    if (chosen is Rect box)
                    {
                        dc.DrawRoundedRectangle(MarkerPillBgBrush, null, box, 3, 3);
                        dc.DrawText(ft, new Point(box.X + 3, box.Y + 1));
                    }
                }
            }
        }

        // Spec limit / threshold reference lines (Keysight ADS / AWR VSS style) with subtle alpha so data curves stay dominant
        var usedRefBands = new List<(double Top, double Bottom)>();
        foreach (var rl in _refLines)
        {
            if (!double.IsFinite(rl.Value) || !ShouldIncludeOverlay(rl.UseRightAxis)) continue;
            double ry = MapY(rl.Value, IsRight(rl.UseRightAxis));
            if (ry < padT - 2 || ry > padT + plotH + 2) continue;
            Color rlCol = ThemeSeriesColor(rl.Color);
            var softLineCol = Color.FromArgb(165, rlCol.R, rlCol.G, rlCol.B);
            dc.DrawLine(GetPen(softLineCol, 1.2, dashKind: 4), new Point(padL, ry), new Point(padL + plotW, ry));
            if (!string.IsNullOrWhiteSpace(rl.Label))
            {
                var rFt = MakeText(rl.Label, 10.0, GetBrush(rlCol), bold: true);
                double pillH = rFt.Height + 2;
                double rx = Math.Max(padL + 6, padL + plotW - rFt.Width - 8);
                double labelY = ry - rFt.Height - 3 >= padT + 2 ? ry - rFt.Height - 3 : ry + 3;
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    bool overlap = false;
                    foreach (var b in usedRefBands)
                    {
                        if (labelY < b.Bottom + 2 && labelY + pillH > b.Top - 2)
                        {
                            overlap = true;
                            labelY = labelY + pillH + 3 <= padT + plotH - 2 ? b.Bottom + 3 : b.Top - pillH - 3;
                            break;
                        }
                    }
                    if (!overlap) break;
                }
                labelY = Math.Clamp(labelY, padT + 2, Math.Max(padT + 2, padT + plotH - pillH - 2));
                usedRefBands.Add((labelY, labelY + pillH));
                dc.DrawRoundedRectangle(MarkerPillBgBrush, null,
                    new Rect(rx - 4, labelY - 1, rFt.Width + 8, pillH), 3, 3);
                dc.DrawText(rFt, new Point(rx, labelY));
            }
        }

        // Point annotations (e.g., stage compression brackets & iconic markers)
        if (_pointAnnotations.Count > 0)
        {
            var placedAnnBoxes = new List<Rect>();
            foreach (var ann in _pointAnnotations)
            {
                if (ann.XIndex < 0 || ann.XIndex >= _xLabels.Count || !double.IsFinite(ann.YValue) || !ShouldIncludeOverlay(ann.UseRightAxis)) continue;
                bool r = IsRight(ann.UseRightAxis);
                double ax = MapX(ann.XIndex);
                double ay = MapY(ann.YValue, r);

                Color annCol = ThemeSeriesColor(ann.Color);
                // Vertical compression-drop bracket between ideal linear level and actual compressed Pout
                if (ann.SecondaryYValue is double syVal && double.IsFinite(syVal))
                {
                    double sy = MapY(syVal, r);
                    if (Math.Abs(ay - sy) > 2.5)
                    {
                        var dropPen = GetPen(annCol, 2.0);
                        dc.DrawLine(dropPen, new Point(ax, sy), new Point(ax, ay));
                        dc.DrawLine(dropPen, new Point(ax - 4.5, sy), new Point(ax + 4.5, sy));
                        if (ay - sy > 8.0)
                        {
                            dc.DrawLine(dropPen, new Point(ax - 3.5, ay - 6.0), new Point(ax, ay - 1.5));
                            dc.DrawLine(dropPen, new Point(ax + 3.5, ay - 6.0), new Point(ax, ay - 1.5));
                        }
                    }
                }

                // Distinct iconic marker (no floating text unless Badge is explicitly provided)
                DrawAnnotationIconMarker(dc, new Point(ax, ay), annCol, ann.Icon);

                if (!string.IsNullOrWhiteSpace(ann.Badge))
                {
                    var bFt = MakeText(ann.Badge, 10.0, GetBrush(annCol), bold: true);
                    double bw = bFt.Width + 10;
                    double bh = bFt.Height + 3;
                    double bx = Math.Clamp(ax - bw * 0.5, padL + 4, Math.Max(padL + 4, padL + plotW - bw - 4));
                    double anchorTopY = ann.SecondaryYValue is double sy2 && double.IsFinite(sy2) ? Math.Min(ay, MapY(sy2, r)) : ay;
                    double by = anchorTopY - bh - 8;
                    if (by < padT + 4) by = ay + 12;
                    by = Math.Clamp(by, padT + 4, Math.Max(padT + 4, padT + plotH - bh - 4));

                    var box = new Rect(bx, by, bw, bh);
                    for (int tries = 0; tries < 5 && placedAnnBoxes.Any(prev => prev.IntersectsWith(box)); tries++)
                    {
                        by += bh + 4;
                        if (by + bh > padT + plotH - 4) by = Math.Max(padT + 4, anchorTopY - bh - 8 - (tries + 1) * (bh + 3));
                        box = new Rect(bx, by, bw, bh);
                    }
                    placedAnnBoxes.Add(box);
                    dc.DrawRoundedRectangle(MarkerPillBgBrush, GetPen(annCol, 1.2), box, 4, 4);
                    dc.DrawText(bFt, new Point(bx + 5, by + 1.5));
                }
            }
        }

        // P2-4: Optional interactive draggable operating point handle
        if (DraggablePointEnabled && DraggablePointData is { } dp && hasDataY && dataXMax > dataXMin)
        {
            double nx = Math.Clamp((dp.X - dataXMin) / (dataXMax - dataXMin), 0.0, 1.0);
            double dpx = padL + nx * plotW;
            double dpy = Math.Clamp(MapYL(dp.Y), padT, padT + plotH);
            _draggablePointScreenPos = new Point(dpx, dpy);
            bool hoverHandle = _isDraggingPoint || (_hoverPt is Point hpD && (hpD - _draggablePointScreenPos.Value).Length <= 15.0);
            var hCol = ThemeSeriesColor(Color.FromRgb(0x02, 0x84, 0xC7));
            dc.DrawLine(GetPen(Color.FromArgb(110, hCol.R, hCol.G, hCol.B), 1.0, dashKind: 4), new Point(dpx, padT), new Point(dpx, padT + plotH));
            dc.DrawLine(GetPen(Color.FromArgb(110, hCol.R, hCol.G, hCol.B), 1.0, dashKind: 4), new Point(padL, dpy), new Point(padL + plotW, dpy));
            dc.DrawEllipse(GetBrush(Color.FromArgb(hoverHandle ? (byte)64 : (byte)36, hCol.R, hCol.G, hCol.B)),
                GetPen(hCol, hoverHandle ? 2.0 : 1.4), _draggablePointScreenPos.Value, hoverHandle ? 12.0 : 10.0, hoverHandle ? 12.0 : 10.0);
            dc.DrawEllipse(GetBrush(hCol), WhiteDotRingPen, _draggablePointScreenPos.Value, 5.2, 5.2);
            if (_isDraggingPoint)
            {
                var dragFt = MakeText($"Gain {dp.X:+0.0;-0.0;0.0} dB · NF {dp.Y:F2} dB", 11.5, GetBrush(hCol), bold: true);
                double dtx = Math.Clamp(dpx - dragFt.Width * 0.5, padL + 6, Math.Max(padL + 6, padL + plotW - dragFt.Width - 6));
                double dty = dpy - dragFt.Height - 16 >= padT + 4 ? dpy - dragFt.Height - 16 : dpy + 16;
                dc.DrawRoundedRectangle(TooltipBgBrush, GetPen(hCol, 1.2), new Rect(dtx - 6, dty - 3, dragFt.Width + 12, dragFt.Height + 6), 4, 4);
                dc.DrawText(dragFt, new Point(dtx, dty));
            }
        }

        // Hover crosshair & glass tooltip (snap pinned callout dot directly onto nearest active curve point)
        if (!_isDraggingPoint && hoveredIdx >= 0 && _hoverPt is Point hp)
        {
            int idx = hoveredIdx;
            double cx = MapX(idx);
            dc.DrawLine(CrosshairPen, new Point(cx, padT), new Point(cx, padT + plotH));

            string xTip = (_xTooltipLabels != null && idx < _xTooltipLabels.Count) ? _xTooltipLabels[idx] : _xLabels[idx];
            var lines = new List<(string Text, Color Color)> { (xTip, InkPrimaryColor) };
            double bestCurveDist = double.PositiveInfinity;
            double snapY = hp.Y;
            bool snapRight = false;
            foreach (var sr in visibleSeries)
            {
                bool r = IsRight(sr.UseRightAxis);
                if (idx < sr.Values.Count && sr.Values[idx] is double v && double.IsFinite(v))
                {
                    double cy = MapY(v, r);
                    double distY = Math.Abs(cy - hp.Y);
                    if (distY < bestCurveDist) { bestCurveDist = distY; snapY = cy; snapRight = r; }
                    Color srCol = ThemeSeriesColor(sr.Color);
                    DrawSeriesMarker(dc, new Point(cx, cy), srCol, sr.Marker == ChartMarkerShape.None ? ChartMarkerShape.Circle : sr.Marker, radius: 5.0, filled: true);
                    string unit = string.IsNullOrWhiteSpace(sr.Unit) ? (r ? effRightUnit : effLeftUnit) : sr.Unit!;
                    string valStr = RfUnits.FormatTooltipValue(v, sr.AdaptivePrecision);
                    lines.Add(($"{sr.Name}: {valStr}{(string.IsNullOrWhiteSpace(unit) ? "" : " " + unit)}", srCol));
                }
                else if (!string.IsNullOrWhiteSpace(sr.NullTooltipText))
                {
                    lines.Add(($"{sr.Name}: {sr.NullTooltipText}", InkMutedColor));
                }
            }
            foreach (var ann in _pointAnnotations)
            {
                if (ann.XIndex == idx && !string.IsNullOrWhiteSpace(ann.TooltipDetail))
                    lines.Add((ann.TooltipDetail, ThemeSeriesColor(ann.Color)));
            }
            _snappedHoverAnchor = new Point(cx, snapY);
            _snappedHoverUseRightAxis = snapRight;
            DrawGlassTooltip(dc, w, h, cx, hp.Y, lines);
        }
    }
}
