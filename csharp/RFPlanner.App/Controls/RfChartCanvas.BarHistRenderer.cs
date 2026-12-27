using System.Globalization;
using System.Windows;
using System.Windows.Media;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

public sealed partial class RfChartCanvas
{
    private void RenderGroupedBars(DrawingContext dc, double w, double h)
    {
        if (_bars.Count == 0) return;
        bool useStageIcons = _stageAxisItems.Count > 0 && _stageAxisItems.Count == _bars.Count;
        double padL = 48, padR = 20, padT = _showPointValues ? 48 : 36;
        double plotW = Math.Max(w - padL - padR, 20);
        double slotW = plotW / _bars.Count;
        var (stageTier, stagePadB) = ResolveStageAxisLayout(slotW);
        double padB = useStageIcons ? stagePadB : 46;
        double plotH = Math.Max(h - padT - padB, 20);
        SetFramePlotBounds(new Rect(padL, padT, plotW, plotH));

        // Legend + non-overlapping Title
        var ftA = MakeText(_barALabel, 11, InkMutedBrush);
        var ftB = MakeText(_barBLabel, 11, InkMutedBrush);
        double legTotalW = ftA.Width + ftB.Width + 46;
        var titleFt = MakeText(_title, 12.5, InkPrimaryBrush, bold: true);
        titleFt.MaxTextWidth = Math.Max(w - padL - padR - legTotalW - 14, 60);
        titleFt.MaxLineCount = 1;
        titleFt.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(titleFt, new Point(padL, 7));

        Color colA = ThemeSeriesColor(_barAColor);
        Color colB = ThemeSeriesColor(_barBColor);
        var brushA = GetBrush(colA);
        var brushB = GetBrush(colB);

        double lx = w - padR;
        lx -= ftB.Width + 16;
        dc.DrawRoundedRectangle(brushB, null, new Rect(lx, 11, 10, 10), 2, 2);
        dc.DrawText(ftB, new Point(lx + 14, 8));
        lx -= 14;
        lx -= ftA.Width + 16;
        dc.DrawRoundedRectangle(brushA, null, new Rect(lx, 11, 10, 10), 2, 2);
        dc.DrawText(ftA, new Point(lx + 14, 8));

        static double SanBar(double v) => double.IsFinite(v) ? Math.Max(v, 0.0) : 0.0;
        double maxVal = Math.Max(_bars.Max(b => Math.Max(SanBar(b.ValueA), SanBar(b.ValueB))), 10.0);
        maxVal = Math.Ceiling(maxVal / 10.0) * 10.0;

        for (int t = 0; t <= 4; t++)
        {
            double v = maxVal * t / 4.0;
            double y = padT + plotH * (1.0 - v / maxVal);
            dc.DrawLine(GridPen, new Point(padL, y), new Point(padL + plotW, y));
            var ft = MakeText($"{v:F0}{_yUnit}", 10, InkMutedBrush, mono: true);
            bool isBottom = useStageIcons && t == 0;
            double ty = isBottom ? Math.Min(y - ft.Height * 0.5, padT + plotH - ft.Height + 1.0) : y - ft.Height * 0.5;
            dc.DrawText(ft, new Point(padL - ft.Width - 6, ty));
        }

        double barW = Math.Clamp(slotW * 0.34, 4, 22);
        int hovered = -1;
        double prevLblRight = double.NegativeInfinity;
        var valueLabelCandidates = _showPointValues ? new List<(double Value, double CenterX, double BarTopY, Brush Brush)>() : null;

        for (int i = 0; i < _bars.Count; i++)
        {
            double cx = padL + (i + 0.5) * slotW;
            if (_hoverPt is Point hp && hp.X >= padL + i * slotW && hp.X < padL + (i + 1) * slotW && hp.Y >= padT && hp.Y <= padT + plotH)
            {
                hovered = i;
                dc.DrawRectangle(HoverTintBrush, null, new Rect(padL + i * slotW, padT, slotW, plotH));
            }

            double vA = SanBar(_bars[i].ValueA), vB = SanBar(_bars[i].ValueB);
            double hA = plotH * Math.Clamp(vA / maxVal, 0, 1);
            double hB = plotH * Math.Clamp(vB / maxVal, 0, 1);
            dc.DrawRoundedRectangle(brushA, null, new Rect(cx - barW - 1, padT + plotH - hA, barW, hA), 3, 3);
            dc.DrawRoundedRectangle(brushB, null, new Rect(cx + 1, padT + plotH - hB, barW, hB), 3, 3);

            if (valueLabelCandidates != null)
            {
                if (vA >= 0.5)
                    valueLabelCandidates.Add((vA, cx - barW * 0.5 - 1, padT + plotH - hA, brushA));
                if (vB >= 0.5)
                    valueLabelCandidates.Add((vB, cx + barW * 0.5 + 1, padT + plotH - hB, brushB));
            }

            if (!useStageIcons)
            {
                var lbl = MakeText(_bars[i].Label, 10, InkMutedBrush);
                double lblLeft = Math.Clamp(cx - lbl.Width * 0.5, padL, Math.Max(padL, w - padR - lbl.Width));
                if (lblLeft >= prevLblRight + 6)
                {
                    dc.DrawText(lbl, new Point(lblLeft, padT + plotH + 6));
                    prevLblRight = lblLeft + lbl.Width;
                }
            }
        }

        if (valueLabelCandidates is { Count: > 0 })
        {
            // Place highest contributors first on crisp pill chips above each bar with collision protection
            var placedPills = new List<Rect>();
            double minLabelY = 24.0;
            foreach (var cand in valueLabelCandidates.OrderByDescending(c => c.Value))
            {
                var vFt = MakeText($"{cand.Value:F0}{_yUnit}", 10.0, cand.Brush, bold: true, mono: true);
                double pw = vFt.Width + 6.0;
                double ph = vFt.Height + 2.0;
                double px = Math.Clamp(cand.CenterX - pw * 0.5, padL + 1.0, Math.Max(padL + 1.0, padL + plotW - pw - 1.0));
                double py = Math.Max(minLabelY, cand.BarTopY - ph - 3.0);
                var pill = new Rect(px, py, pw, ph);
                if (placedPills.Any(r => r.IntersectsWith(pill)))
                {
                    double liftedY = py - ph - 2.0;
                    if (liftedY >= minLabelY)
                    {
                        var lifted = new Rect(px, liftedY, pw, ph);
                        if (!placedPills.Any(r => r.IntersectsWith(lifted)))
                            pill = lifted;
                        else
                            continue;
                    }
                    else
                    {
                        continue;
                    }
                }
                placedPills.Add(pill);
                dc.DrawRoundedRectangle(MarkerPillBgBrush, null, pill, 3, 3);
                dc.DrawText(vFt, new Point(pill.Left + 3.0, pill.Top + 1.0));
            }
        }

        if (useStageIcons)
        {
            DrawStageAxis(dc, _stageAxisItems, i => padL + (i + 0.5) * slotW, padL, padT, plotW, plotH, w, slotW, stageTier, hovered, drawTicks: false);
        }

        if (hovered >= 0)
        {
            var b = _bars[hovered];
            DrawGlassTooltip(dc, w, h, padL + (hovered + 0.5) * slotW, _hoverPt!.Value.Y, new()
            {
                ($"{b.Label} {b.SubLabel}", InkPrimaryColor),
                ($"{_barALabel}: {b.ValueA:F1}{_yUnit}", colA),
                ($"{_barBLabel}: {b.ValueB:F1}{_yUnit}", colB)
            });
        }
    }

    private void RenderHorizontalBars(DrawingContext dc, double w, double h)
    {
        if (_bars.Count == 0) return;
        bool useRange = _hbarBaselineMin.HasValue && _hbarAxisMax.HasValue && _hbarAxisMax.Value > _hbarBaselineMin.Value;
        double lo = useRange ? _hbarBaselineMin!.Value : 0.0;
        double SanHBar(double v) => double.IsFinite(v) ? (useRange ? v : Math.Max(v, 0.0)) : lo;
        double hi = useRange
            ? Math.Max(_hbarAxisMax!.Value, _bars.Max(b => SanHBar(b.ValueA)))
            : Math.Max(_bars.Max(b => SanHBar(b.ValueA)), 1.0);
        double span = Math.Max(hi - lo, 1e-6);

        string FormatVal(double v) => useRange ? $"{v:F1} {_yUnit}".Trim() : $"{v:F1}{_yUnit}";
        double maxValW = _bars.Max(b => MakeText(FormatVal(SanHBar(b.ValueA)), 10.5, InkPrimaryBrush, bold: true, mono: true).Width);
        double padR = Math.Clamp(maxValW + 14.0, 58.0, Math.Max(58.0, w * 0.30));
        double padL = Math.Clamp(Math.Min(148.0, w * 0.42), 78.0, 148.0);
        double padT = 32, padB = 14;
        double plotW = Math.Max(w - padL - padR, 28);
        double plotH = Math.Max(h - padT - padB, 20);

        var titleFt = MakeText(_title, 12.5, InkPrimaryBrush, bold: true);
        titleFt.MaxTextWidth = Math.Max(w - 24, 40);
        titleFt.MaxLineCount = 1;
        titleFt.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(titleFt, new Point(12, 6));

        double rowH = Math.Min(plotH / _bars.Count, 28.0);
        double usedH = Math.Max(rowH * _bars.Count, 20.0);
        SetFramePlotBounds(new Rect(padL, padT, plotW, usedH));

        int hoveredRow = -1;
        if (_hoverPt is Point hp && hp.X >= 8 && hp.X <= w - 8 && hp.Y >= padT && hp.Y <= padT + usedH)
            hoveredRow = Math.Clamp((int)((hp.Y - padT) / Math.Max(rowH, 1.0)), 0, _bars.Count - 1);

        var barCol = ThemeSeriesColor(_barAColor);
        var brush = GetBrush(barCol);
        var hoverBrush = GetBrush(Color.FromArgb(255, (byte)Math.Min(barCol.R + 22, 255), (byte)Math.Min(barCol.G + 22, 255), (byte)Math.Min(barCol.B + 22, 255)));

        for (int i = 0; i < _bars.Count; i++)
        {
            double valA = SanHBar(_bars[i].ValueA);
            double y = padT + i * rowH;
            double bh = Math.Clamp(rowH - 6.0, 5.0, Math.Max(rowH - 2.0, 5.0));
            double by = y + (rowH - bh) * 0.5;
            if (i == hoveredRow)
                dc.DrawRoundedRectangle(HoverTintBrush, null, new Rect(6, y + 1, Math.Max(w - 12, 40), Math.Max(rowH - 2, 4)), 4, 4);

            double lblSize = rowH < 16.0 ? 9.5 : 11.0;
            var lbl = MakeText(_bars[i].Label, lblSize, InkPrimaryBrush, bold: i == hoveredRow);
            lbl.MaxTextWidth = Math.Max(padL - 18, 40);
            lbl.MaxLineCount = 1;
            lbl.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(lbl, new Point(12, y + (rowH - lbl.Height) * 0.5));

            dc.DrawRoundedRectangle(TrackBrush, null, new Rect(padL, by, plotW, bh), 3.5, 3.5);
            double frac = Math.Clamp((valA - lo) / span, 0.0, 1.0);
            double bw = plotW * frac;
            // B-P2-03: Zero-contribution bars render zero fill width (never forced 2 DIP ghost bars)
            if (bw > 0.25)
                dc.DrawRoundedRectangle(i == hoveredRow ? hoverBrush : brush, null, new Rect(padL, by, bw, bh), 3.5, 3.5);

            var valTxt = MakeText(FormatVal(valA), rowH < 16.0 ? 9.5 : 10.5, i == hoveredRow ? InkPrimaryBrush : InkMutedBrush, bold: i == hoveredRow, mono: true);
            dc.DrawText(valTxt, new Point(Math.Min(padL + plotW + 6, w - valTxt.Width - 4), y + (rowH - valTxt.Height) * 0.5));
        }

        if (hoveredRow >= 0 && _hoverPt is Point hpTip)
        {
            var b = _bars[hoveredRow];
            double valA = SanHBar(b.ValueA);
            double bwTip = plotW * Math.Clamp((valA - lo) / span, 0.0, 1.0);
            double anchorX = padL + Math.Max(bwTip, 6.0);
            double anchorY = padT + hoveredRow * rowH + rowH * 0.5;
            _snappedHoverAnchor = new Point(anchorX, anchorY);
            var tipLines = new List<(string Text, Color Color)> { (string.IsNullOrWhiteSpace(b.SubLabel) ? b.Label : $"{b.Label} · {b.SubLabel}", InkPrimaryColor) };
            string metricLbl = _hbarTooltipLabel ?? Pick("单因素敏感度估算占比", "Single-Factor Sensitivity Share");
            tipLines.Add(($"{metricLbl}: {FormatVal(valA)}", barCol));
            DrawGlassTooltip(dc, w, h, hpTip.X, anchorY, tipLines);
        }
    }

    private void RenderHistogram(DrawingContext dc, double w, double h)
    {
        if (_hist == null || _hist.Bins.Count == 0) return;
        bool hasHistUnit = !string.IsNullOrWhiteSpace(_hist.Unit);
        double padL = 46, padR = 20, padT = 36, padB = hasHistUnit ? 44 : 38;
        double plotW = Math.Max(w - padL - padR, 20);
        double plotH = Math.Max(h - padT - padB, 20);

        var titleFt = MakeText(_title, 12.5, InkPrimaryBrush, bold: true);
        titleFt.MaxTextWidth = Math.Max(plotW, 40);
        titleFt.MaxLineCount = 1;
        titleFt.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(titleFt, new Point(padL, 8));

        double minX = _hist.Bins[0].BinCenter;
        double maxX = _hist.Bins[^1].BinCenter;
        if (!double.IsFinite(minX) || !double.IsFinite(maxX)) return;
        double rawStep = _hist.Bins.Count > 1 ? Math.Abs(_hist.Bins[1].BinCenter - _hist.Bins[0].BinCenter) : 0.0;
        bool degenerate = rawStep <= 1e-6 || Math.Abs(maxX - minX) <= 1e-6;
        double stepX = degenerate ? 1.0 : rawStep;
        double loX = minX - stepX * 0.5;
        double hiX = maxX + stepX * 0.5;
        double distSpanX = Math.Max(hiX - loX, stepX);
        bool targetOffLeft = false, targetOffRight = false, axisExpandedForTarget = false;
        if (_hist.TargetLine is double tVal && double.IsFinite(tVal))
        {
            double maxReach = distSpanX * 1.5;
            if (tVal < loX - maxReach)
                targetOffLeft = true;
            else if (tVal > hiX + maxReach)
                targetOffRight = true;
            else
            {
                double prevLo = loX, prevHi = hiX;
                loX = Math.Min(loX, tVal - stepX);
                hiX = Math.Max(hiX, tVal + stepX);
                axisExpandedForTarget = loX < prevLo - 1e-9 || hiX > prevHi + 1e-9;
            }
        }
        double spanX = Math.Max(hiX - loX, 1e-4);
        int maxCount = Math.Max(_hist.Bins.Max(b => b.Count), 1);
        SetFramePlotBounds(new Rect(padL, padT, plotW, plotH), hasDataBounds: true, xMin: loX, xMax: hiX, yMin: 0, yMax: maxCount);

        double MapX(double v) => padL + plotW * ((v - loX) / spanX);

        for (int t = 0; t <= 4; t++)
        {
            double y = padT + plotH * (1.0 - t / 4.0);
            dc.DrawLine(GridPen, new Point(padL, y), new Point(padL + plotW, y));
            var ft = MakeText($"{(int)(maxCount * t / 4.0)}", 10, InkMutedBrush, mono: true);
            dc.DrawText(ft, new Point(padL - ft.Width - 6, y - ft.Height * 0.5));
        }

        double binSlotW = plotW * (stepX / spanX);
        double barW = degenerate
            ? Math.Clamp(plotW * 0.14, 16.0, 56.0)
            : Math.Clamp(binSlotW - 1.5, 1.5, Math.Max(binSlotW, 4.0));
        int hovered = -1;
        if (_hoverPt is Point hpPre && hpPre.X >= padL && hpPre.X <= padL + plotW && hpPre.Y >= padT && hpPre.Y <= padT + plotH)
        {
            double bestDist = Math.Max(barW * 0.5 + 3.0, 6.0);
            for (int i = 0; i < _hist.Bins.Count; i++)
            {
                if (degenerate && _hist.Bins[i].Count <= 0) continue;
                double cx = Math.Clamp(MapX(_hist.Bins[i].BinCenter), padL + 1.0, padL + plotW - 1.0);
                double d = Math.Abs(hpPre.X - cx);
                if (d < bestDist)
                {
                    bestDist = d;
                    hovered = i;
                }
            }
        }

        string tickFmt = spanX < 1.5 ? "F2" : "F1";
        var lastHistLbl = MakeText(_hist.Bins[^1].BinCenter.ToString(tickFmt, CultureInfo.InvariantCulture), 10.0, InkMutedBrush, mono: true);
        double lastHistLeft = Math.Clamp(MapX(_hist.Bins[^1].BinCenter) - lastHistLbl.Width * 0.5, padL, Math.Max(padL, w - padR - lastHistLbl.Width));
        double prevHistRight = double.NegativeInfinity;

        for (int i = 0; i < _hist.Bins.Count; i++)
        {
            var (center, count) = _hist.Bins[i];
            if (degenerate && count <= 0) continue;
            double x = Math.Clamp(MapX(center) - barW * 0.5, padL + 1.0, Math.Max(padL + 1.0, padL + plotW - barW - 1.0));
            double bh = plotH * (count / (double)maxCount);
            var rect = new Rect(x, padT + plotH - bh, Math.Min(barW, Math.Max(plotW - 2.0, 1.5)), bh);
            double cornerR = barW >= 5.0 ? 3.0 : 1.0;
            dc.DrawRoundedRectangle(i == hovered ? HistBarHoverBrush : HistBarBrush, null, rect, cornerR, cornerR);

            if (!axisExpandedForTarget && i < _hist.Bins.Count - 1)
            {
                var lbl = MakeText(center.ToString(tickFmt, CultureInfo.InvariantCulture), 10.0, InkMutedBrush, mono: true);
                double lx = Math.Clamp(x + barW * 0.5 - lbl.Width * 0.5, padL, Math.Max(padL, w - padR - lbl.Width));
                if (i == 0 || (lx >= prevHistRight + 10 && lx + lbl.Width + 10 <= lastHistLeft))
                {
                    dc.DrawText(lbl, new Point(lx, padT + plotH + 6));
                    prevHistRight = lx + lbl.Width;
                }
            }
        }
        if (axisExpandedForTarget)
        {
            var (tMin, tMax, tStep) = ComputeNiceRange(loX, hiX, 6);
            double prevTickR = double.NegativeInfinity;
            int tGuard = 0;
            for (double v = tMin; v <= tMax + tStep * 0.25 && tGuard++ < 16; v += tStep)
            {
                if (v < loX - tStep * 0.05 || v > hiX + tStep * 0.05) continue;
                var lbl = MakeText(FormatTick(v, tStep), 10.0, InkMutedBrush, mono: true);
                double lx = Math.Clamp(MapX(v) - lbl.Width * 0.5, padL, Math.Max(padL, w - padR - lbl.Width));
                if (lx >= prevTickR + 10.0)
                {
                    dc.DrawText(lbl, new Point(lx, padT + plotH + 6));
                    prevTickR = lx + lbl.Width;
                }
            }
        }
        else if (lastHistLeft >= prevHistRight + 8 || _hist.Bins.Count == 1)
            dc.DrawText(lastHistLbl, new Point(lastHistLeft, padT + plotH + 6));
        if (hasHistUnit)
        {
            var histUnitFt = MakeText($"({_hist.Unit})", 10, InkMutedBrush);
            dc.DrawText(histUnitFt, new Point(padL + (plotW - histUnitFt.Width) * 0.5, padT + plotH + 23));
        }

        // Markers: P5, Nominal, P95, Target (with subtle pill background + smart edge flip + off-axis Spec indicator)
        void DrawMarker(double val, Color col, string tag, double yOff)
        {
            if (!double.IsFinite(val)) return;
            Color tc = ThemeSeriesColor(col);
            double mx = Math.Clamp(MapX(val), padL, padL + plotW);
            dc.DrawLine(GetPen(tc, 1.6, dashKind: 4), new Point(mx, padT), new Point(mx, padT + plotH));
            var ft = MakeText($"{tag} {val:F2}", 10.0, GetBrush(tc), bold: true);
            double tx = mx + ft.Width + 8 <= w - padR ? mx + 4 : Math.Max(padL + 2, mx - ft.Width - 6);
            dc.DrawRoundedRectangle(MarkerPillBgBrush, null,
                new Rect(tx - 3, padT + yOff - 1, ft.Width + 6, ft.Height + 2), 3, 3);
            dc.DrawText(ft, new Point(tx, padT + yOff));
        }

        DrawMarker(_hist.P5, Color.FromRgb(0xD9, 0x77, 0x06), "P5", 2);
        DrawMarker(_hist.Nominal, Color.FromRgb(0x05, 0x96, 0x69), "Nom", 16);
        DrawMarker(_hist.P95, Color.FromRgb(0xD9, 0x77, 0x06), "P95", 30);
        if (_hist.TargetLine is double tgt && double.IsFinite(tgt))
        {
            string opSym = _hist.TargetIsUpperBound ? "≤" : "≥";
            if (targetOffLeft || targetOffRight)
            {
                Color tc = ThemeSeriesColor(Color.FromRgb(0xDC, 0x26, 0x26));
                string arrowTxt = targetOffLeft ? $"◀ Spec {opSym} {tgt:F2}" : $"Spec {opSym} {tgt:F2} ▶";
                var ft = MakeText(arrowTxt, 10.0, GetBrush(tc), bold: true);
                double tx = targetOffLeft ? padL + 6 : Math.Max(padL + 6, padL + plotW - ft.Width - 6);
                dc.DrawRoundedRectangle(MarkerPillBgBrush, GetPen(tc, 1.0),
                    new Rect(tx - 4, padT + 44 - 1, ft.Width + 8, ft.Height + 2), 4, 4);
                dc.DrawText(ft, new Point(tx, padT + 44));
            }
            else
            {
                // B-P2-04: Shade the failing region beside Spec threshold so Pass/Fail side is unmistakable
                double mx = Math.Clamp(MapX(tgt), padL, padL + plotW);
                var failShade = GetBrush(Color.FromArgb(20, 0xDC, 0x26, 0x26));
                if (_hist.TargetIsUpperBound && mx < padL + plotW - 1.0)
                    dc.DrawRectangle(failShade, null, new Rect(mx, padT, padL + plotW - mx, plotH));
                else if (!_hist.TargetIsUpperBound && mx > padL + 1.0)
                    dc.DrawRectangle(failShade, null, new Rect(padL, padT, mx - padL, plotH));
                DrawMarker(tgt, Color.FromRgb(0xDC, 0x26, 0x26), $"Spec {opSym}", 44);
            }
        }

        if (hovered >= 0)
        {
            var (c, cnt) = _hist.Bins[hovered];
            DrawGlassTooltip(dc, w, h, MapX(c), _hoverPt!.Value.Y, new()
            {
                (Pick($"区间中心: {c:F2} {_hist.Unit}", $"Bin Center: {c:F2} {_hist.Unit}"), InkPrimaryColor),
                (Pick($"样本次数: {cnt}", $"Samples: {cnt}"), ThemeSeriesColor(Color.FromRgb(0x02, 0x84, 0xC7)))
            });
        }
    }
}
