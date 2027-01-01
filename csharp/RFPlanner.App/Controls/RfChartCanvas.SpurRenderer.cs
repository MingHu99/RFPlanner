using System.Globalization;
using System.Windows;
using System.Windows.Media;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

public sealed partial class RfChartCanvas
{
    private (int M, int AbsN, string Formula)? _lastHoveredSpurHit;

    private void TryDispatchSpurClick()
    {
        if (_lastHoveredSpurHit is { } hit)
            SpurClicked?.Invoke(hit.M, hit.AbsN, hit.Formula);
    }

    private void RenderSpurSpectrumChart(DrawingContext dc, double w, double h)
    {
        _lastHoveredSpurHit = null;
        if (_spur == null) return;
        double padL = 56, padR = 20, padT = 36, padB = 42;
        double plotW = Math.Max(w - padL - padR, 20);
        double plotH = Math.Max(h - padT - padB, 20);

        double fLo = _spur.SpectrumMinMhz;
        double fHi = Math.Max(_spur.SpectrumMaxMhz, fLo + 1.0);
        double fSpan = fHi - fLo;
        double maxVisDbc = 0.0;
        double minVisDbc = -100.0;
        foreach (var sp in _spur.SpectrumSpurs)
        {
            if (sp.SpurMaxMhz < fLo || sp.SpurMinMhz > fHi || !double.IsFinite(sp.LevelDbc)) continue;
            if (sp.LevelDbc > maxVisDbc) maxVisDbc = sp.LevelDbc;
            if (sp.LevelDbc < minVisDbc) minVisDbc = sp.LevelDbc;
        }
        double yMax = Math.Max(7.0, Math.Min(Math.Ceiling(maxVisDbc / 10.0) * 10.0 + 7.0, 87.0));
        double yMin = Math.Min(-105.0, Math.Max(Math.Floor((Math.Min(_spurSpecThresholdDbc, minVisDbc) - 5.0) / 10.0) * 10.0, -155.0));

        double MapX(double f) => padL + plotW * ((f - fLo) / fSpan);
        double MapY(double dbc) => padT + plotH * (1.0 - (dbc - yMin) / (yMax - yMin));

        bool isUp = _spur.Config.Mode.IsUpConversion();
        string outWord = isUp ? Pick("输出射频 RF", "Output RF") : Pick("输出中频 IF", "Output IF");

        // Genesys-style clean ice-blue plot canvas (adapts cleanly to Dark mode)
        dc.DrawRectangle(
            UseDarkPalette ? GetBrush(Color.FromRgb(0x11, 0x17, 0x22)) : GetBrush(Color.FromRgb(0xF3, 0xF7, 0xFE)),
            null,
            new Rect(padL, padT, plotW, plotH));

        // Title + concise priority right-aligned color legend (always retains index 0 "期望主信号" first)
        var titleFt = MakeText(Pick($"混频器输出杂散频谱 · 主信号 {FormatReadoutFreq(_spur.Config.IfCenterMhz)} (0 dBc)", $"Mixer Spur Spectrum · Desired {FormatReadoutFreq(_spur.Config.IfCenterMhz)} (0 dBc)"), 12, InkPrimaryBrush, bold: true);

        double critThr = _spurSpecThresholdDbc;
        double warnThr = _spurSpecThresholdDbc - 10.0;
        var legendItems = new (string Label, Color Fill, Color Border)[]
        {
            (Pick("期望主信号", "Desired"), Color.FromRgb(0xF5, 0x9E, 0x0B), Color.FromRgb(0xD9, 0x77, 0x06)),
            (Pick($"超标 >{critThr:F0}", $"Fail >{critThr:F0}"), Color.FromRgb(0xF8, 0x71, 0x71), Color.FromRgb(0xB9, 0x1C, 0x1C)),
            (Pick($"临界 {warnThr:F0}~{critThr:F0}", $"Near {warnThr:F0}~{critThr:F0}"), Color.FromRgb(0xFB, 0xBF, 0x24), Color.FromRgb(0xB4, 0x53, 0x09)),
            (Pick("带外杂散", "OOB"), Color.FromRgb(0x81, 0x8C, 0xF8), Color.FromRgb(0x37, 0x30, 0xA3))
        };
        var keptSpecLeg = new List<(FormattedText Ft, Color Fill, Color Border, double ItemW)>();
        if (titleFt.Width + 90 > plotW)
            titleFt = MakeText(Pick($"输出频谱 · 主信号 {FormatReadoutFreq(_spur.Config.IfCenterMhz)} (0 dBc)", $"Spectrum · Desired {FormatReadoutFreq(_spur.Config.IfCenterMhz)} (0 dBc)"), 12, InkPrimaryBrush, bold: true);
        double specLegBudget = Math.Max(plotW - titleFt.Width - 16.0, 0.0);
        double specLegTotalW = 0.0;
        for (int li = 0; li < legendItems.Length; li++)
        {
            var (lbl, fillCol, bdCol) = legendItems[li];
            var ft = MakeText(lbl, 10.0, InkMutedBrush);
            double itemW = ft.Width + 17.0;
            double nextW = specLegTotalW + (keptSpecLeg.Count > 0 ? 7.0 : 0.0) + itemW;
            if (keptSpecLeg.Count > 0 && nextW > specLegBudget) break;
            if (keptSpecLeg.Count == 0 && itemW > specLegBudget) break;
            keptSpecLeg.Add((ft, fillCol, bdCol, itemW));
            specLegTotalW = nextW;
        }
        double maxSpecTitleW = Math.Max(plotW - (specLegTotalW > 0 ? specLegTotalW + 14.0 : 0.0), 60.0);
        if (titleFt.Width > maxSpecTitleW)
        {
            titleFt.MaxTextWidth = maxSpecTitleW;
            titleFt.MaxLineCount = 1;
            titleFt.Trimming = TextTrimming.CharacterEllipsis;
        }
        dc.DrawText(titleFt, new Point(padL, 6));
        double lx = padL + plotW - specLegTotalW;
        foreach (var (ft, fillCol, bdCol, itemW) in keptSpecLeg)
        {
            dc.DrawRectangle(GetBrush(fillCol), GetPen(bdCol, 0.9), new Rect(lx, 10.5, 10, 6));
            dc.DrawText(ft, new Point(lx + 13, 7.5));
            lx += itemW + 7.0;
        }

        // Dynamic Y-axis grid (10 or 20 dB/div depending on LO leakage / deep spec threshold range)
        double yTickStep = (yMax - yMin) > 150.0 ? 20.0 : 10.0;
        double tickStart = Math.Ceiling(yMin / yTickStep) * yTickStep;
        double tickEnd = Math.Floor(yMax / yTickStep) * yTickStep;
        var majorGridPen = AxisPen;
        var minorGridPen = GridPen;
        for (double val = tickStart; val <= tickEnd + 0.01; val += yTickStep)
        {
            double y = MapY(val);
            bool isZero = Math.Abs(val) < 0.01;
            bool isMajor = ((int)Math.Round(val) % 20) == 0;
            Color zeroCol = ThemeSeriesColor(Color.FromRgb(0x02, 0x84, 0xC7));
            var pen = isZero ? GetPen(Color.FromArgb(165, zeroCol.R, zeroCol.G, zeroCol.B), 1.2) : (isMajor ? majorGridPen : minorGridPen);
            dc.DrawLine(pen, new Point(padL, y), new Point(padL + plotW, y));
            var ft = MakeText($"{val:F0}", 11.5, isZero ? GetBrush(zeroCol) : InkMutedBrush, bold: isZero, mono: true);
            dc.DrawText(ft, new Point(padL - ft.Width - 6, y - ft.Height * 0.5));
        }
        dc.DrawText(MakeText("dBc", 11.0, InkMutedBrush), new Point(8, padT - 15));

        // X-axis grid: nice rounded engineering ticks in selected MHz or GHz unit (P2-1)
        double xUnitScale = _useGhz ? 0.001 : 1.0;
        var specXTicks = ComputeNiceLinearTicks(fLo, fHi, 6, xUnitScale);
        double prevSpecXRight = double.NegativeInfinity;
        foreach (double fx in specXTicks)
        {
            double x = MapX(fx);
            dc.DrawLine(majorGridPen, new Point(x, padT), new Point(x, padT + plotH));
            var ftx = MakeText(FormatAxisFreq(fx, fSpan), 11.5, InkMutedBrush, mono: true);
            double tx = Math.Clamp(x - ftx.Width * 0.5, padL, Math.Max(padL, w - padR - ftx.Width));
            if (tx >= prevSpecXRight + 6.0)
            {
                dc.DrawText(ftx, new Point(tx, padT + plotH + 4));
                prevSpecXRight = tx + ftx.Width;
            }
        }
        double xAxisLblY = padT + plotH + 22;
        var xAxisLbl = MakeText($"{outWord} ({FreqUnitLabel})", 11.0, InkMutedBrush);
        dc.DrawText(xAxisLbl, new Point(padL + (plotW - xAxisLbl.Width) * 0.5, xAxisLblY));
        SetFramePlotBounds(new Rect(padL, padT, plotW, plotH), hasDataBounds: true, fLo, fHi, yMin, yMax);

        // Pre-hit-test hovered floating spur block (or main signal block) for crisp highlight + pure distribution tooltip
        SpurProduct? hoveredSpur = null;
        bool hoveredMain = false;
        double yZero = MapY(0.0);
        if (!_isPanning && _hoverPt is Point hp0 && hp0.X >= padL && hp0.X <= padL + plotW && hp0.Y >= padT && hp0.Y <= padT + plotH)
        {
            double bestDist = 15.0;
            foreach (var sp in _spur.SpectrumSpurs)
            {
                if (sp.LevelDbc < yMin) continue;
                double sx1 = MapX(sp.SpurMinMhz);
                double sx2 = MapX(sp.SpurMaxMhz);
                if (sx2 < padL - 10 || sx1 > padL + plotW + 10) continue;
                double drawX = (sx2 - sx1) < 5.0 ? 0.5 * (sx1 + sx2) - 2.5 : sx1;
                double drawW = Math.Max(sx2 - sx1, 5.0);
                double sy = MapY(sp.LevelDbc);
                double dx = hp0.X < drawX ? drawX - hp0.X : (hp0.X > drawX + drawW ? hp0.X - (drawX + drawW) : 0.0);
                double dy = Math.Abs(hp0.Y - sy);
                double dist = double.Hypot(dx, dy);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    hoveredSpur = sp;
                }
            }
            if (hoveredSpur != null)
                _lastHoveredSpurHit = (hoveredSpur.M, Math.Abs(hoveredSpur.N), hoveredSpur.Formula);

            if (hoveredSpur == null && _spur.IfHighMhz >= fLo && _spur.IfLowMhz <= fHi)
            {
                double xIfL0 = MapX(_spur.IfLowMhz);
                double xIfR0 = MapX(_spur.IfHighMhz);
                double mainW0 = Math.Max(xIfR0 - xIfL0, 6.0);
                double mainX0 = (xIfR0 - xIfL0) < 6.0 ? 0.5 * (xIfL0 + xIfR0) - 3.0 : xIfL0;
                double dxMain = hp0.X < mainX0 ? mainX0 - hp0.X : (hp0.X > mainX0 + mainW0 ? hp0.X - (mainX0 + mainW0) : 0.0);
                if (dxMain <= 10.0 && Math.Abs(hp0.Y - yZero) <= 16.0)
                    hoveredMain = true;
            }
        }

        dc.PushClip(new RectangleGeometry(new Rect(padL, padT, plotW, plotH)));

        double yBase = padT + plotH;

        // 1. Genesys-style Desired IF vertical band + crisp 0 dBc Main Signal block
        if (_spur.IfHighMhz >= fLo && _spur.IfLowMhz <= fHi)
        {
            double xIfL = MapX(_spur.IfLowMhz);
            double xIfR = MapX(_spur.IfHighMhz);
            double rawIfW = xIfR - xIfL;
            double drawIfW = Math.Max(rawIfW, 3.0);
            double drawIfX = rawIfW < 3.0 ? 0.5 * (xIfL + xIfR) - 1.5 : xIfL;

            // Golden-amber vertical Desired IF zone (instantly recognizable Genesys WhatIF look)
            dc.DrawRectangle(GetBrush(Color.FromArgb(40, 0xF5, 0x9E, 0x0B)), null, new Rect(drawIfX, padT, drawIfW, plotH));
            var desiredEdgePen = GetPen(Color.FromRgb(0xF5, 0x9E, 0x0B), 1.3);
            dc.DrawLine(desiredEdgePen, new Point(drawIfX, padT), new Point(drawIfX, yBase));
            if (rawIfW >= 3.0)
                dc.DrawLine(desiredEdgePen, new Point(drawIfX + drawIfW, padT), new Point(drawIfX + drawIfW, yBase));

            // 0 dBc Desired Main Signal floating block right on 0 dBc line
            var mainColor = Color.FromRgb(0x02, 0x84, 0xC7);
            double mainBlockW = Math.Max(drawIfW, 6.0);
            double mainBlockX = drawIfW < 6.0 ? 0.5 * (xIfL + xIfR) - 3.0 : drawIfX;
            dc.DrawRectangle(GetBrush(Color.FromRgb(0x38, 0xBD, 0xF8)), GetPen(Color.FromRgb(0x03, 0x69, 0xA1), 1.5),
                new Rect(mainBlockX, yZero - 3.5, mainBlockW, 7.0));

            double xMainCenter = Math.Clamp(MapX(_spur.Config.IfCenterMhz), padL + 8, padL + plotW - 8);
            var mainTag = MakeText(Pick($"★ 主信号 {_spur.DesiredFormula} (0 dBc)", $"★ Desired {_spur.DesiredFormula} (0 dBc)"), 10.0, MainPillFgBrush, bold: true);
            double mtx = xMainCenter + mainTag.Width + 14 <= padL + plotW
                ? xMainCenter + 8
                : Math.Max(padL + 6, xMainCenter - mainTag.Width - 10);
            double mty = Math.Max(padT + 3, yZero + 7);
            dc.DrawRoundedRectangle(MainPillBgBrush, GetPen(mainColor, 1.0),
                new Rect(mtx - 4, mty - 1.5, mainTag.Width + 8, mainTag.Height + 3), 3.5, 3.5);
            dc.DrawText(mainTag, new Point(mtx, mty));
        }

        // 1b. Unified SpurSpec horizontal dashed threshold line on Spectrum chart
        if (critThr >= yMin && critThr <= yMax)
        {
            double thrY = MapY(critThr);
            var thrCol = ThemeSeriesColor(Color.FromRgb(0xDC, 0x26, 0x26));
            dc.DrawLine(GetPen(thrCol, 1.3, dashKind: 4), new Point(padL, thrY), new Point(padL + plotW, thrY));
            var thrFt = MakeText(Pick($"门限 {critThr:F0} dBc", $"Limit {critThr:F0} dBc"), 10.0, GetBrush(thrCol), bold: true);
            double tlx = Math.Max(padL + 6, padL + plotW - thrFt.Width - 8);
            double tly = thrY - thrFt.Height - 2 >= padT + 2 ? thrY - thrFt.Height - 2 : thrY + 3;
            dc.DrawRoundedRectangle(MarkerPillBgBrush, null, new Rect(tlx - 3, tly - 1, thrFt.Width + 6, thrFt.Height + 2), 3, 3);
            dc.DrawText(thrFt, new Point(tlx, tly));
        }

        // 2. Genesys-style Floating Horizontal Spur Blocks (unified critThr / warnThr coloring)
        var orderedSpurs = _spur.SpectrumSpurs
            .OrderBy(s => ReferenceEquals(s, hoveredSpur) ? 3 : (_selectedSpurFormula != null && s.Formula == _selectedSpurFormula ? 2 : (s.InIfBand ? 1 : 0)))
            .ThenBy(s => s.LevelDbc)
            .ToList();

        foreach (var sp in orderedSpurs)
        {
            if (sp.LevelDbc < yMin) continue;
            double x1 = MapX(sp.SpurMinMhz);
            double x2 = MapX(sp.SpurMaxMhz);
            if (x2 < padL - 20 || x1 > padL + plotW + 20) continue;

            bool isSel = _selectedSpurFormula != null && sp.Formula == _selectedSpurFormula;
            bool isHov = ReferenceEquals(sp, hoveredSpur);
            double minW = isHov ? 8.0 : 6.0;
            double drawX = (x2 - x1) < minW ? 0.5 * (x1 + x2) - minW * 0.5 : x1;
            double drawW = Math.Max(x2 - x1, minW);
            double blockH = (isSel || isHov) ? 9.0 : (sp.InIfBand ? 7.0 : 6.0);
            double yMid = MapY(sp.LevelDbc);

            bool spFail = !SpurEngine.IsSpurPassing(sp.LevelDbc, critThr);
            (Color fillCol, Color bdCol) = isSel
                ? (Color.FromRgb(0xFB, 0x71, 0x85), Color.FromRgb(0xBE, 0x12, 0x3C))
                : !sp.InIfBand
                    ? (Color.FromArgb(205, 0x81, 0x8C, 0xF8), Color.FromRgb(0x37, 0x30, 0xA3))
                    : spFail
                        ? (Color.FromRgb(0xF8, 0x71, 0x71), Color.FromRgb(0xB9, 0x1C, 0x1C))
                        : sp.LevelDbc >= warnThr
                            ? (Color.FromRgb(0xFB, 0xBF, 0x24), Color.FromRgb(0xB4, 0x53, 0x09))
                            : (Color.FromRgb(0x34, 0xD3, 0x99), Color.FromRgb(0x04, 0x78, 0x57));

            var pen = isHov
                ? GetPen(InkPrimaryColor, 1.8)
                : GetPen(bdCol, isSel ? 1.7 : 1.0);

            dc.DrawRectangle(GetBrush(fillCol), pen, new Rect(drawX, yMid - blockH * 0.5, drawW, blockH));
        }

        // 3. Non-overlapping callout badges for selected spur (in-band OR out-of-band) + top-4 worst visible in-band spurs
        var placedLabels = new List<Rect>();
        int labeledCount = 0;
        var labelCandidates = new List<SpurProduct>(6);
        if (_selectedSpurFormula != null)
        {
            var selMatch = _spur.SpectrumSpurs.FirstOrDefault(s =>
                s.Formula == _selectedSpurFormula && s.SpurMaxMhz >= fLo && s.SpurMinMhz <= fHi && s.LevelDbc >= yMin);
            if (selMatch != null)
                labelCandidates.Add(selMatch);
        }
        foreach (var spIn in _spur.InBandSpurs
            .Where(s => s.SpurMaxMhz >= fLo && s.SpurMinMhz <= fHi && s.LevelDbc >= yMin)
            .OrderByDescending(s => s.LevelDbc))
        {
            if (labelCandidates.Any(x => x.Formula == spIn.Formula)) continue;
            labelCandidates.Add(spIn);
            if (labelCandidates.Count >= 5) break;
        }
        foreach (var sp in labelCandidates)
        {
            bool isSel = _selectedSpurFormula != null && sp.Formula == _selectedSpurFormula;
            if (!isSel && labeledCount >= 4) continue;
            double cx = Math.Clamp(MapX(sp.SpurCenterMhz), padL + 10, padL + plotW - 10);
            double yMid = MapY(sp.LevelDbc);
            bool spLblFail = !SpurEngine.IsSpurPassing(sp.LevelDbc, critThr);
            Color col = ThemeSeriesColor(isSel ? Color.FromRgb(0xBE, 0x12, 0x3C)
                : spLblFail ? Color.FromRgb(0xDC, 0x26, 0x26)
                : sp.LevelDbc >= warnThr ? Color.FromRgb(0xB4, 0x53, 0x09)
                : Color.FromRgb(0x04, 0x78, 0x57));

            string shortF = sp.Formula.Replace("·fRF", "RF").Replace("·fIF", "IF").Replace("·fLO", "LO").Replace(" ", "");
            var ft = MakeText($"{shortF} ({sp.LevelDbc:F0}dBc)", 10.0, GetBrush(col), bold: isSel || spLblFail);
            double bx = Math.Clamp(cx - ft.Width * 0.5, padL + 4, Math.Max(padL + 4, padL + plotW - ft.Width - 6));
            double by = Math.Clamp(yMid - ft.Height - 6, padT + 4, Math.Max(padT + 4, yBase - ft.Height - 4));
            var box = new Rect(bx - 3, by - 1, ft.Width + 6, ft.Height + 2);

            for (int tries = 0; tries < 4 && placedLabels.Any(r => r.IntersectsWith(box)); tries++)
            {
                by += ft.Height + 4;
                if (by + ft.Height > yBase - 4) break;
                box = new Rect(bx - 3, by - 1, ft.Width + 6, ft.Height + 2);
            }
            if (!isSel && placedLabels.Any(r => r.IntersectsWith(box))) continue;

            dc.DrawRoundedRectangle(MarkerPillBgBrush, GetPen(Color.FromArgb(145, col.R, col.G, col.B), isSel ? 1.2 : 0.8), box, 3, 3);
            dc.DrawText(ft, new Point(bx, by));
            placedLabels.Add(box);
            labeledCount++;
        }

        dc.Pop();
        dc.DrawRectangle(null, AxisPen, new Rect(padL, padT, plotW, plotH));

        // 4. Interactive Spur / Main-Signal Distribution Tooltip (only on actual spur/signal hits; no raw mouse coordinates)
        if (!_isPanning && _hoverPt is Point hp && hp.X >= padL && hp.X <= padL + plotW && hp.Y >= padT && hp.Y <= padT + plotH)
        {
            if (hoveredSpur != null)
            {
                double sxMid = Math.Clamp(MapX(0.5 * (hoveredSpur.SpurMinMhz + hoveredSpur.SpurMaxMhz)), padL, padL + plotW);
                double syMid = MapY(hoveredSpur.LevelDbc);
                _snappedHoverAnchor = new Point(sxMid, syMid);
                Color hc = ThemeSeriesColor(!hoveredSpur.InIfBand ? Color.FromRgb(0x37, 0x30, 0xA3)
                    : !SpurEngine.IsSpurPassing(hoveredSpur.LevelDbc, critThr) ? Color.FromRgb(0xDC, 0x26, 0x26)
                    : hoveredSpur.LevelDbc >= warnThr ? Color.FromRgb(0xD9, 0x77, 0x06)
                    : Color.FromRgb(0x04, 0x78, 0x57));
                string tag = hoveredSpur.InIfBand ? Pick("带内", "In-Band") : Pick("带外", "OOB");
                var lines = new List<(string Text, Color Color)>
                {
                    ($"[{tag}] {hoveredSpur.Formula} ({hoveredSpur.Category})", hc),
                    (Pick($"频段: {FormatReadoutFreq(hoveredSpur.SpurMinMhz)} ~ {FormatReadoutFreq(hoveredSpur.SpurMaxMhz)}", $"Band: {FormatReadoutFreq(hoveredSpur.SpurMinMhz)} ~ {FormatReadoutFreq(hoveredSpur.SpurMaxMhz)}"), InkMutedColor),
                    (Pick($"电平: {hoveredSpur.LevelDbc:F1} dBc ({hoveredSpur.LevelDbm:+0.0;-0.0;0.0} dBm)", $"Level: {hoveredSpur.LevelDbc:F1} dBc ({hoveredSpur.LevelDbm:+0.0;-0.0;0.0} dBm)"), hc)
                };
                DrawGlassTooltip(dc, w, h, sxMid, syMid, lines);
            }
            else if (hoveredMain)
            {
                double mxMid = Math.Clamp(MapX(_spur.Config.IfCenterMhz), padL, padL + plotW);
                _snappedHoverAnchor = new Point(mxMid, yZero);
                var mainCol = ThemeSeriesColor(Color.FromRgb(0x02, 0x84, 0xC7));
                var lines = new List<(string Text, Color Color)>
                {
                    (Pick($"★ 主信号 {_spur.DesiredFormula}", $"★ Desired {_spur.DesiredFormula}"), mainCol),
                    (Pick($"频段: {FormatReadoutFreq(_spur.IfLowMhz)} ~ {FormatReadoutFreq(_spur.IfHighMhz)}", $"Band: {FormatReadoutFreq(_spur.IfLowMhz)} ~ {FormatReadoutFreq(_spur.IfHighMhz)}"), InkMutedColor),
                    (Pick($"电平: 0.0 dBc ({_spur.DesiredIfDbm:+0.0;-0.0;0.0} dBm)", $"Level: 0.0 dBc ({_spur.DesiredIfDbm:+0.0;-0.0;0.0} dBm)"), mainCol)
                };
                DrawGlassTooltip(dc, w, h, mxMid, yZero, lines);
            }
        }
    }

    private void RenderSpurChart(DrawingContext dc, double w, double h)
    {
        _lastHoveredSpurHit = null;
        if (_spur == null) return;

        double rfLo = _spur.ChartRfMinMhz;
        double rfHi = Math.Max(_spur.ChartRfMaxMhz, rfLo + 1.0);
        double rfSpan = rfHi - rfLo;

        double cfgRfLo = Math.Min(_spur.Config.RfStartMhz, _spur.Config.RfStopMhz);
        double cfgRfHi = Math.Max(_spur.Config.RfStartMhz, _spur.Config.RfStopMhz);
        double cfgRfMid = 0.5 * (cfgRfLo + cfgRfHi);

        double ifMin = _spur.ChartIfMinMhz;
        double ifMax = Math.Max(_spur.ChartIfMaxMhz, ifMin + 1.0);
        double ifSpan = ifMax - ifMin;

        var yTickTexts = new FormattedText[5];
        double maxYTickW = 0.0;
        for (int t = 0; t <= 4; t++)
        {
            double fy = ifMin + ifSpan * t / 4.0;
            var ft = MakeText(FormatAxisFreq(fy, ifSpan), 10.0, InkMutedBrush, mono: true);
            yTickTexts[t] = ft;
            if (ft.Width > maxYTickW) maxYTickW = ft.Width;
        }

        double padL = Math.Max(56.0, Math.Ceiling(maxYTickW + 14.0)), padR = 20, padT = 44, padB = 42;
        double plotW = Math.Max(w - padL - padR, 20);
        double plotH = Math.Max(h - padT - padB, 20);

        double MapX(double rf) => padL + plotW * ((rf - rfLo) / rfSpan);
        double MapY(double fIf) => padT + plotH * (1.0 - (fIf - ifMin) / ifSpan);
        SetFramePlotBounds(new Rect(padL, padT, plotW, plotH), hasDataBounds: true, rfLo, rfHi, ifMin, ifMax);

        bool isUp = _spur.Config.Mode.IsUpConversion();
        var spurTitle = MakeText(Pick("m×n 杂散轨迹（粗蓝线=主信号 0 dBc）", "m×n Spur Lines (Bold Blue = Desired 0 dBc)"), 12, InkPrimaryBrush, bold: true);

        // Top-right priority legend driven by unified SpurSpec threshold (keeps index 0 "主信号" first)
        double critThr = _spurSpecThresholdDbc;
        double warnThr = _spurSpecThresholdDbc - 10.0;
        var legendItems = new (string Label, Color Col, bool IsMain)[]
        {
            (Pick("主信号", "Desired"), ThemeSeriesColor(Color.FromRgb(0x02, 0x84, 0xC7)), true),
            (Pick($"超标 >{critThr:F0}", $"Fail >{critThr:F0}"), ThemeSeriesColor(Color.FromRgb(0xDC, 0x26, 0x26)), false),
            (Pick($"临界 {warnThr:F0}~{critThr:F0}", $"Near {warnThr:F0}~{critThr:F0}"), ThemeSeriesColor(Color.FromRgb(0xD9, 0x77, 0x06)), false),
            (Pick($"达标 <{warnThr:F0}", $"Pass <{warnThr:F0}"), InkMutedColor, false)
        };
        var keptSpurLeg = new List<(FormattedText Ft, Color Col, bool IsMain, double ItemW)>();
        double spurLegBudget = Math.Max(plotW - spurTitle.Width - 14.0, 0.0);
        double spurLegTotalW = 0.0;
        for (int li = 0; li < legendItems.Length; li++)
        {
            var (lbl, col, isMain) = legendItems[li];
            var ft = MakeText(lbl, 10.0, InkMutedBrush);
            double itemW = ft.Width + 16.0;
            double nextW = spurLegTotalW + (keptSpurLeg.Count > 0 ? 7.0 : 0.0) + itemW;
            if (keptSpurLeg.Count > 0 && nextW > spurLegBudget) break;
            if (keptSpurLeg.Count == 0 && itemW > spurLegBudget) break;
            keptSpurLeg.Add((ft, col, isMain, itemW));
            spurLegTotalW = nextW;
        }
        double maxSpurTitleW = Math.Max(plotW - (spurLegTotalW > 0 ? spurLegTotalW + 12.0 : 0.0), 60.0);
        if (spurTitle.Width > maxSpurTitleW)
        {
            spurTitle.MaxTextWidth = maxSpurTitleW;
            spurTitle.MaxLineCount = 1;
            spurTitle.Trimming = TextTrimming.CharacterEllipsis;
        }
        dc.DrawText(spurTitle, new Point(padL, 6));
        double lx = padL + plotW - spurLegTotalW;
        foreach (var (ft, col, isMain, itemW) in keptSpurLeg)
        {
            dc.DrawLine(GetPen(col, isMain ? 2.6 : 1.8), new Point(lx, 13.5), new Point(lx + 11, 13.5));
            dc.DrawText(ft, new Point(lx + 14, 7.5));
            lx += itemW + 7.0;
        }

        // Grid: nice rounded engineering ticks in selected MHz or GHz unit (P2-1)
        for (int t = 0; t <= 4; t++)
        {
            double fy = ifMin + ifSpan * t / 4.0;
            double y = MapY(fy);
            dc.DrawLine(GridPen, new Point(padL, y), new Point(padL + plotW, y));
            var ft = yTickTexts[t];
            dc.DrawText(ft, new Point(padL - ft.Width - 6, y - ft.Height * 0.5));
        }
        double trXScale = _useGhz ? 0.001 : 1.0;
        double prevTrXRight = double.NegativeInfinity;
        foreach (double fx in ComputeNiceLinearTicks(rfLo, rfHi, 5, trXScale))
        {
            double x = MapX(fx);
            dc.DrawLine(GridPen, new Point(x, padT), new Point(x, padT + plotH));
            var ftx = MakeText(FormatAxisFreq(fx, rfSpan), 11.5, InkMutedBrush, mono: true);
            double tx = Math.Clamp(x - ftx.Width * 0.5, padL, Math.Max(padL, w - padR - ftx.Width));
            if (tx >= prevTrXRight + 6.0)
            {
                dc.DrawText(ftx, new Point(tx, padT + plotH + 4));
                prevTrXRight = tx + ftx.Width;
            }
        }
        var yUnitFt = MakeText(FreqUnitLabel, 11.0, InkMutedBrush);
        dc.DrawText(yUnitFt, new Point(8, Math.Max(4.0, padT - yUnitFt.Height - 9.0)));
        var xLbl = MakeText($"{(isUp ? Pick("输入中频 IF", "Input IF") : Pick("输入射频 RF", "Input RF"))} ({FreqUnitLabel})", 11.0, InkMutedBrush);
        dc.DrawText(xLbl, new Point(padL + (plotW - xLbl.Width) * 0.5, padT + plotH + 22));

        // Find nearest hovered line BEFORE drawing so we can highlight it crisply & snap tooltip/callout onto the trajectory
        SpurChartLine? hoveredLine = null;
        Point hoveredLinePt = default;
        if (!_isPanning && _hoverPt is Point hp0 && hp0.X >= padL && hp0.X <= padL + plotW && hp0.Y >= padT && hp0.Y <= padT + plotH)
        {
            double bestDist = 12.0;
            static (double Dist, Point Proj) DistToSeg(Point p, Point a, Point b)
            {
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double lenSq = dx * dx + dy * dy;
                double t = lenSq > 1e-6 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq, 0.0, 1.0) : 0.0;
                double px = a.X + t * dx, py = a.Y + t * dy;
                return (double.Hypot(p.X - px, p.Y - py), new Point(px, py));
            }
            foreach (var line in _spur.ChartLines)
            {
                (double d, Point proj) res;
                if (line.ZeroCrossRfMhz is double rfZ && rfZ > rfLo && rfZ < rfHi)
                {
                    var pA = new Point(MapX(rfLo), MapY(line.FIfAtRfStart));
                    var pZ = new Point(MapX(rfZ), MapY(0));
                    var pB = new Point(MapX(rfHi), MapY(line.FIfAtRfStop));
                    var r1 = DistToSeg(hp0, pA, pZ);
                    var r2 = DistToSeg(hp0, pZ, pB);
                    res = r1.Dist <= r2.Dist ? r1 : r2;
                }
                else
                {
                    res = DistToSeg(hp0, new Point(MapX(rfLo), MapY(line.FIfAtRfStart)), new Point(MapX(rfHi), MapY(line.FIfAtRfStop)));
                }
                double weighted = line.IsDesired ? res.d * 0.85 : res.d;
                if (weighted < bestDist)
                {
                    bestDist = weighted;
                    hoveredLine = line;
                    hoveredLinePt = res.proj;
                }
            }
            if (hoveredLine != null && !hoveredLine.IsDesired)
                _lastHoveredSpurHit = (hoveredLine.M, Math.Abs(hoveredLine.N), hoveredLine.Formula);
        }

        // Clip plot area
        dc.PushClip(new RectangleGeometry(new Rect(padL, padT, plotW, plotH)));

        // Subtle vertical highlight of the true configured RF span when zoomed out wider than it
        if (cfgRfLo > rfLo + 0.5 || cfgRfHi < rfHi - 0.5)
        {
            double xCfgL = MapX(cfgRfLo);
            double xCfgR = MapX(cfgRfHi);
            dc.DrawRectangle(GetBrush(Color.FromArgb(20, 0x02, 0x84, 0xC7)), null,
                new Rect(xCfgL, padT, Math.Max(xCfgR - xCfgL, 2.0), plotH));
            var rfEdgePen = GetPen(Color.FromArgb(115, 0x02, 0x84, 0xC7), 1.0, dashKind: 4);
            dc.DrawLine(rfEdgePen, new Point(xCfgL, padT), new Point(xCfgL, padT + plotH));
            dc.DrawLine(rfEdgePen, new Point(xCfgR, padT), new Point(xCfgR, padT + plotH));
        }

        // Shaded IF Passband + right-edge label
        double yIfTop = MapY(_spur.IfHighMhz);
        double yIfBot = MapY(_spur.IfLowMhz);
        dc.DrawRectangle(
            IfPassbandFillBrush,
            IfPassbandBorderPen,
            new Rect(padL, yIfTop, plotW, Math.Max(yIfBot - yIfTop, 2)));
        if (yIfTop <= padT + plotH && yIfBot >= padT)
        {
            var bandFt = MakeText(isUp ? Pick("输出 RF 通带", "Output RF Band") : Pick("目标 IF 通带", "Target IF Band"), 10.0, GetBrush(ThemeSeriesColor(Color.FromRgb(0x03, 0x69, 0xA1))), bold: true);
            dc.DrawText(bandFt, new Point(padL + plotW - bandFt.Width - 6, Math.Clamp(yIfTop + 2, padT + 2, Math.Max(padT + 2, padT + plotH - bandFt.Height - 2))));
        }

        // Vertical dashed reference at true configured RF center
        double xRfMid = MapX(cfgRfMid);
        dc.DrawLine(GetPen(Color.FromArgb(90, 0x02, 0x84, 0xC7), 1.0, dashKind: 4), new Point(xRfMid, padT), new Point(xRfMid, padT + plotH));

        // Draw spur lines + prominent Desired Main Signal on top
        foreach (var line in _spur.ChartLines)
        {
            bool isSel = _selectedSpurFormula != null && line.Formula == _selectedSpurFormula;
            bool isHov = ReferenceEquals(line, hoveredLine);

            if (line.IsDesired)
            {
                var mainCol = ThemeSeriesColor(Color.FromRgb(0x02, 0x84, 0xC7));
                var haloPen = GetPen(Color.FromArgb(65, mainCol.R, mainCol.G, mainCol.B), 6.5, round: true);
                var mainPen = GetPen(mainCol, isHov ? 3.5 : 2.8, round: true);
                if (line.ZeroCrossRfMhz is double rfZ && rfZ > rfLo && rfZ < rfHi)
                {
                    var pA = new Point(MapX(rfLo), MapY(line.FIfAtRfStart));
                    var pZ = new Point(MapX(rfZ), MapY(0));
                    var pB = new Point(MapX(rfHi), MapY(line.FIfAtRfStop));
                    dc.DrawLine(haloPen, pA, pZ); dc.DrawLine(haloPen, pZ, pB);
                    dc.DrawLine(mainPen, pA, pZ); dc.DrawLine(mainPen, pZ, pB);
                }
                else
                {
                    var pA = new Point(MapX(rfLo), MapY(line.FIfAtRfStart));
                    var pB = new Point(MapX(rfHi), MapY(line.FIfAtRfStop));
                    dc.DrawLine(haloPen, pA, pB);
                    dc.DrawLine(mainPen, pA, pB);
                }
                continue;
            }

            var failCol = ThemeSeriesColor(Color.FromRgb(0xDC, 0x26, 0x26));
            var warnCol = ThemeSeriesColor(Color.FromRgb(0xD9, 0x77, 0x06));
            Color col = isSel
                ? (UseDarkPalette ? Color.FromRgb(0xFB, 0x71, 0x85) : Color.FromRgb(0xE1, 0x1D, 0x48))
                : isHov
                    ? InkPrimaryColor
                    : !SpurEngine.IsSpurPassing(line.LevelDbc, critThr)
                        ? Color.FromArgb(220, failCol.R, failCol.G, failCol.B)
                        : line.LevelDbc >= warnThr
                            ? Color.FromArgb(200, warnCol.R, warnCol.G, warnCol.B)
                            : Color.FromArgb(120, InkMutedColor.R, InkMutedColor.G, InkMutedColor.B);
            double stroke = isSel ? 3.2 : isHov ? 2.6 : (line.InIfBand ? 1.85 : 1.0);
            var pen = GetPen(col, stroke);

            if (line.ZeroCrossRfMhz is double rfZero && rfZero > rfLo && rfZero < rfHi)
            {
                dc.DrawLine(pen, new Point(MapX(rfLo), MapY(line.FIfAtRfStart)), new Point(MapX(rfZero), MapY(0)));
                dc.DrawLine(pen, new Point(MapX(rfZero), MapY(0)), new Point(MapX(rfHi), MapY(line.FIfAtRfStop)));
                continue;
            }
            dc.DrawLine(pen, new Point(MapX(rfLo), MapY(line.FIfAtRfStart)), new Point(MapX(rfHi), MapY(line.FIfAtRfStop)));
        }

        // Operating point dot & clear Main Signal badge at (cfgRfMid, IfCenter) when visible in viewport
        var placedLineLabels = new List<Rect>();
        double yIfMid = MapY(_spur.Config.IfCenterMhz);
        if (cfgRfMid >= rfLo && cfgRfMid <= rfHi && _spur.Config.IfCenterMhz >= ifMin && _spur.Config.IfCenterMhz <= ifMax)
        {
            var mainDotCol = ThemeSeriesColor(Color.FromRgb(0x02, 0x84, 0xC7));
            dc.DrawEllipse(GetBrush(mainDotCol), WhiteDotRingPen, new Point(xRfMid, yIfMid), 5.2, 5.2);
            var mainPill = MakeText(Pick($"★ 主信号 {_spur.DesiredFormula} (0 dBc)", $"★ Desired {_spur.DesiredFormula} (0 dBc)"), 10.0, MainPillFgBrush, bold: true);
            double mpx = xRfMid + 10 + mainPill.Width < padL + plotW - 6 ? xRfMid + 10 : Math.Max(padL + 6, xRfMid - mainPill.Width - 10);
            double mpy = Math.Clamp(yIfMid - mainPill.Height - 6, padT + 4, Math.Max(padT + 4, padT + plotH - mainPill.Height - 4));
            var mainRect = new Rect(mpx - 4, mpy - 1.5, mainPill.Width + 8, mainPill.Height + 3);
            dc.DrawRoundedRectangle(MainPillBgBrush, GetPen(mainDotCol, 1.2), mainRect, 4, 4);
            dc.DrawText(mainPill, new Point(mpx, mpy));
            placedLineLabels.Add(mainRect);
        }

        // Direct on-chart labels for top-4 worst in-band spur trajectories (non-overlapping)
        var topSpurLines = _spur.ChartLines
            .Where(l => !l.IsDesired && l.InIfBand)
            .OrderByDescending(l => _selectedSpurFormula != null && l.Formula == _selectedSpurFormula ? 1 : 0)
            .ThenByDescending(l => l.LevelDbc)
            .Take(5);
        foreach (var sl in topSpurLines)
        {
            bool isSel = _selectedSpurFormula != null && sl.Formula == _selectedSpurFormula;
            double lxPos = padL + plotW * 0.22 + (placedLineLabels.Count % 3) * (plotW * 0.24);
            double fracX = (lxPos - padL) / plotW;
            double rfAtX = rfLo + fracX * rfSpan;
            double fAtX;
            if (sl.ZeroCrossRfMhz is double rfZ && rfZ > rfLo && rfZ < rfHi)
            {
                fAtX = rfAtX <= rfZ
                    ? sl.FIfAtRfStart * ((rfZ - rfAtX) / Math.Max(rfZ - rfLo, 1e-6))
                    : sl.FIfAtRfStop * ((rfAtX - rfZ) / Math.Max(rfHi - rfZ, 1e-6));
            }
            else
            {
                fAtX = sl.FIfAtRfStart + fracX * (sl.FIfAtRfStop - sl.FIfAtRfStart);
            }
            if (fAtX < ifMin || fAtX > ifMax) continue;
            double lyPos = Math.Clamp(MapY(fAtX), padT + 4, Math.Max(padT + 4, padT + plotH - 18));
            Color sc = ThemeSeriesColor(isSel ? Color.FromRgb(0xBE, 0x12, 0x3C)
                : !SpurEngine.IsSpurPassing(sl.LevelDbc, critThr) ? Color.FromRgb(0xDC, 0x26, 0x26)
                : sl.LevelDbc >= warnThr ? Color.FromRgb(0xB4, 0x53, 0x09)
                : InkMutedColor);
            string shortF = sl.Formula.Replace("·fRF", "RF").Replace("·fIF", "IF").Replace("·fLO", "LO").Replace(" ", "");
            var ft = MakeText($"{shortF} ({sl.LevelDbc:F0}dBc)", 10.0, GetBrush(sc), bold: isSel);
            double bx = Math.Clamp(lxPos - ft.Width * 0.5, padL + 4, Math.Max(padL + 4, padL + plotW - ft.Width - 6));
            var r = new Rect(bx - 3, lyPos - 1, ft.Width + 6, ft.Height + 2);
            if (!isSel && placedLineLabels.Any(x => x.IntersectsWith(r))) continue;
            dc.DrawRoundedRectangle(MarkerPillBgBrush, GetPen(Color.FromArgb(130, sc.R, sc.G, sc.B), 0.9), r, 3, 3);
            dc.DrawText(ft, new Point(bx, lyPos));
            placedLineLabels.Add(r);
        }

        dc.Pop();

        // Plot border
        dc.DrawRectangle(null, AxisPen, new Rect(padL, padT, plotW, plotH));

        // Hovered trajectory readout (only when hovering an actual spur/main line; snapped onto the line)
        if (!_isPanning && hoveredLine != null)
        {
            double rfOnLine = rfLo + ((hoveredLinePt.X - padL) / plotW) * rfSpan;
            double ifOnLine = ifMin + (1.0 - (hoveredLinePt.Y - padT) / plotH) * ifSpan;
            _snappedHoverAnchor = hoveredLinePt;

            var tipLines = new List<(string Text, Color Color)>();
            if (hoveredLine.IsDesired)
            {
                var mainCol = ThemeSeriesColor(Color.FromRgb(0x02, 0x84, 0xC7));
                tipLines.Add((Pick($"★ 主信号 {hoveredLine.Formula}", $"★ Desired {hoveredLine.Formula}"), mainCol));
                tipLines.Add((Pick($"频点: {(isUp ? "IF" : "RF")} {FormatReadoutFreq(rfOnLine)} → {(isUp ? "RF" : "IF")} {FormatReadoutFreq(ifOnLine)}", $"Freq: {(isUp ? "IF" : "RF")} {FormatReadoutFreq(rfOnLine)} → {(isUp ? "RF" : "IF")} {FormatReadoutFreq(ifOnLine)}"), InkMutedColor));
                tipLines.Add((Pick($"电平: 0.0 dBc ({_spur.DesiredIfDbm:+0.0;-0.0;0.0} dBm)", $"Level: 0.0 dBc ({_spur.DesiredIfDbm:+0.0;-0.0;0.0} dBm)"), mainCol));
            }
            else
            {
                Color hc = ThemeSeriesColor(!SpurEngine.IsSpurPassing(hoveredLine.LevelDbc, critThr) ? Color.FromRgb(0xDC, 0x26, 0x26)
                    : hoveredLine.LevelDbc >= warnThr ? Color.FromRgb(0xD9, 0x77, 0x06)
                    : Color.FromRgb(0x37, 0x30, 0xA3));
                string tag = hoveredLine.InIfBand ? Pick("带内", "In-Band") : Pick("带外", "OOB");
                tipLines.Add(($"[{tag}] {hoveredLine.Formula}", hc));
                tipLines.Add((Pick($"轨迹: {(isUp ? "IF" : "RF")} {FormatReadoutFreq(rfOnLine)} → {(isUp ? "RF" : "IF")} {FormatReadoutFreq(ifOnLine)}", $"Track: {(isUp ? "IF" : "RF")} {FormatReadoutFreq(rfOnLine)} → {(isUp ? "RF" : "IF")} {FormatReadoutFreq(ifOnLine)}"), InkMutedColor));
                tipLines.Add((Pick($"电平: {hoveredLine.LevelDbc:F1} dBc", $"Level: {hoveredLine.LevelDbc:F1} dBc"), hc));
            }
            DrawGlassTooltip(dc, w, h, hoveredLinePt.X, hoveredLinePt.Y, tipLines);
        }
    }

    private void RenderWhatIfChart(DrawingContext dc, double w, double h)
    {
        if (_whatIf == null || _whatIf.Bins.Count == 0) return;
        double padL = 56, padR = 20, padT = 36, padB = 42;
        double plotW = Math.Max(w - padL - padR, 20);
        double plotH = Math.Max(h - padT - padB, 20);

        double fLo = _whatIf.ScanStartMhz;
        double fHi = Math.Max(_whatIf.ScanStopMhz, fLo + 1.0);
        double fSpan = fHi - fLo;
        double yMin = Math.Min(-120.0, Math.Max(Math.Floor((_whatIf.ThresholdDbc - 10.0) / 20.0) * 20.0, -160.0));
        // B-P1-13: Expand What-If Y-axis ceiling dynamically when strong LO leakage exceeds +8 dBc
        double maxAchDbc = 0.0;
        foreach (var b in _whatIf.Bins)
            if (b.IsAchievable && b.InBandSpurCount > 0 && double.IsFinite(b.WorstSpurDbc) && b.WorstSpurDbc > maxAchDbc)
                maxAchDbc = b.WorstSpurDbc;
        double yMax = maxAchDbc > 4.0 ? Math.Ceiling((maxAchDbc + 6.0) / 10.0) * 10.0 : 8.0;

        double MapX(double freqMhz) => padL + plotW * Math.Clamp((freqMhz - fLo) / fSpan, 0.0, 1.0);
        double MapY(double dbc) => padT + plotH * (1.0 - Math.Clamp((dbc - yMin) / (yMax - yMin), 0.0, 1.0));
        SetFramePlotBounds(new Rect(padL, padT, plotW, plotH), hasDataBounds: true, fLo, fHi, yMin, yMax);

        string outTag = _whatIf.Mode.IsUpConversion() ? "RF" : "IF";
        string modeTag = _whatIf.Mode switch
        {
            RFPlanner.Core.Models.MixerMode.HighSideDown => Pick("高本振", "High LO"),
            RFPlanner.Core.Models.MixerMode.LowSideDown => Pick("低本振", "Low LO"),
            RFPlanner.Core.Models.MixerMode.UpConvert => Pick("低本振上变频", "Low-LO Up"),
            RFPlanner.Core.Models.MixerMode.UpConvertDiff => Pick("高本振上变频", "High-LO Up"),
            _ => ""
        };
        string loTrackTag = _whatIf.UsedSweptLo ? Pick("跟踪LO", "Swept LO") : Pick("定频LO", "Fixed LO");
        var titleFt = MakeText(Pick($"WhatIF {(outTag == "RF" ? "射频" : "中频")}规划 · {modeTag} / {loTrackTag}", $"WhatIF {outTag} Plan · {modeTag} / {loTrackTag}"), 12, InkPrimaryBrush, bold: true);

        // Right-aligned WhatIF sideband clean-window summary (keeps shared top KPI bar 100% static!)
        string compTxt = Pick(
            $"高本振 {_whatIf.HighSideCleanWindowCount} 窗({FormatReadoutFreq(_whatIf.HighSideTotalCleanMhz)}) vs 低本振 {_whatIf.LowSideCleanWindowCount} 窗({FormatReadoutFreq(_whatIf.LowSideTotalCleanMhz)})",
            $"High LO {_whatIf.HighSideCleanWindowCount} ({FormatReadoutFreq(_whatIf.HighSideTotalCleanMhz)}) vs Low LO {_whatIf.LowSideCleanWindowCount} ({FormatReadoutFreq(_whatIf.LowSideTotalCleanMhz)})");
        var compFt = MakeText(compTxt, 10.0, InkMutedBrush);
        double compX = padL + plotW - compFt.Width;
        bool showComp = compX > padL + titleFt.Width + 14.0;
        double maxWhatIfTitleW = Math.Max(plotW - (showComp ? compFt.Width + 14.0 : 0.0), 60.0);
        if (titleFt.Width > maxWhatIfTitleW)
        {
            titleFt.MaxTextWidth = maxWhatIfTitleW;
            titleFt.MaxLineCount = 1;
            titleFt.Trimming = TextTrimming.CharacterEllipsis;
        }
        dc.DrawText(titleFt, new Point(padL, 6));
        if (showComp)
            dc.DrawText(compFt, new Point(compX, 8));

        // Y-axis ticks (dBc relative to 0 dBc Main Signal; expands cleanly for deep thresholds down to -160 dBc and strong >0 dBc LO leakage)
        Color zeroAccent = ThemeSeriesColor(Color.FromRgb(0x02, 0x84, 0xC7));
        double yTickStep = (yMax - yMin) > 160.0 ? 40.0 : 20.0;
        for (double val = yMin; val <= yMax + 0.01; val += yTickStep)
        {
            double y = MapY(val);
            bool isZero = Math.Abs(val) < 0.01;
            var pen = isZero ? GetPen(Color.FromArgb(165, zeroAccent.R, zeroAccent.G, zeroAccent.B), 1.4, dashKind: 4) : GridPen;
            dc.DrawLine(pen, new Point(padL, y), new Point(padL + plotW, y));
            var ft = MakeText($"{val:F0}", 11.5, isZero ? GetBrush(zeroAccent) : InkMutedBrush, bold: isZero, mono: true);
            dc.DrawText(ft, new Point(padL - ft.Width - 6, y - ft.Height * 0.5));
        }
        var unitFt = MakeText("dBc", 11.0, InkMutedBrush);
        dc.DrawText(unitFt, new Point(6, padT - 15));

        // X-axis ticks: nice rounded engineering ticks in selected MHz or GHz unit (P2-1)
        double wiScale = _useGhz ? 0.001 : 1.0;
        double prevWiXRight = double.NegativeInfinity;
        foreach (double fx in ComputeNiceLinearTicks(fLo, fHi, 6, wiScale))
        {
            double x = MapX(fx);
            dc.DrawLine(GridPen, new Point(x, padT), new Point(x, padT + plotH));
            var ftx = MakeText(FormatAxisFreq(fx, fSpan), 11.5, InkMutedBrush, mono: true);
            double tx = Math.Clamp(x - ftx.Width * 0.5, padL, Math.Max(padL, w - padR - ftx.Width));
            if (tx >= prevWiXRight + 6.0)
            {
                dc.DrawText(ftx, new Point(tx, padT + plotH + 4));
                prevWiXRight = tx + ftx.Width;
            }
        }
        var xAxisFt = MakeText($"{(_whatIf.Mode.IsUpConversion() ? Pick("候选输出射频 RF 中心", "Candidate Output RF Center") : Pick("候选输出中频 IF 中心", "Candidate Output IF Center"))} ({FreqUnitLabel})", 11.0, InkMutedBrush);
        dc.DrawText(xAxisFt, new Point(padL + (plotW - xAxisFt.Width) * 0.5, padT + plotH + 22));

        dc.PushClip(new RectangleGeometry(new Rect(padL, padT, plotW, plotH)));

        // 1. Highlight green Spur-Free Windows across full plot height
        var cleanBandBrush = GetBrush(Color.FromArgb(36, 0x05, 0x96, 0x69));
        var cleanBorderPen = GetPen(Color.FromArgb(110, 0x05, 0x96, 0x69), 1.0);
        foreach (var win in _whatIf.SpurFreeWindows)
        {
            double x1 = MapX(win.IfStartMhz);
            double x2 = MapX(win.IfStopMhz);
            if (x2 > x1 + 1.0)
                dc.DrawRectangle(cleanBandBrush, cleanBorderPen, new Rect(x1, padT, x2 - x1, plotH));
        }

        // 2. Render per-bin worst-spur envelope bars (and gray shading for unachievable regions)
        int n = _whatIf.Bins.Count;
        double binW = Math.Max(plotW / Math.Max(n - 1, 1), 1.2);
        var unachBrush = GetBrush(Color.FromArgb(38, 0x94, 0xA3, 0xB8));
        var okBarBrush = GetBrush(Color.FromArgb(135, 0x05, 0x96, 0x69));
        var warnBarBrush = GetBrush(Color.FromArgb(170, 0xD9, 0x77, 0x06));
        var critBarBrush = GetBrush(Color.FromArgb(185, 0xDC, 0x26, 0x26));

        for (int i = 0; i < n; i++)
        {
            var b = _whatIf.Bins[i];
            double cxBin = MapX(b.IfCenterMhz);
            double x0 = Math.Max(padL, cxBin - binW * 0.5);
            double x1 = Math.Min(padL + plotW, cxBin + binW * 0.5);
            double drawW = Math.Max(x1 - x0 - 0.3, 1.0);
            if (!b.IsAchievable)
            {
                dc.DrawRectangle(unachBrush, null, new Rect(x0, padT, Math.Max(x1 - x0 + 0.5, 1.0), plotH));
                continue;
            }
            double yTop = MapY(b.WorstSpurDbc);
            double barH = Math.Max(padT + plotH - yTop, 1.0);
            // Unified 3-tier coloring matching SpurEngine.IsSpurPassing: fail red, >= thr-10 amber, < thr-10 green
            var br = !SpurEngine.IsSpurPassing(b.WorstSpurDbc, _whatIf.ThresholdDbc)
                ? critBarBrush
                : (b.WorstSpurDbc >= _whatIf.ThresholdDbc - 10.0 ? warnBarBrush : okBarBrush);
            dc.DrawRectangle(br, null, new Rect(x0, yTop, drawW, barH));
        }

        // Candidate preview cursor marker when user clicks WhatIF bar/window before applying (P0-07)
        double activePillL = double.PositiveInfinity, activePillR = double.NegativeInfinity;
        if (_whatIfActiveIfMhz >= fLo && _whatIfActiveIfMhz <= fHi)
        {
            double axTmp = MapX(_whatIfActiveIfMhz);
            var actMeasure = MakeText(Pick($"★ 当前主信号 {outTag} {FormatReadoutFreq(_whatIfActiveIfMhz)}", $"★ Active {outTag} {FormatReadoutFreq(_whatIfActiveIfMhz)}"), 10.0, MainPillFgBrush, bold: true);
            double alxTmp = axTmp + actMeasure.Width + 10 <= padL + plotW ? axTmp + 6 : Math.Max(padL + 4, axTmp - actMeasure.Width - 8);
            activePillL = alxTmp - 4;
            activePillR = alxTmp + actMeasure.Width + 4;
        }
        if (_whatIfCandidateIfMhz is double candIf && candIf >= fLo && candIf <= fHi)
        {
            double cxCand = MapX(candIf);
            Color candCol = ThemeSeriesColor(Color.FromRgb(0x0D, 0x94, 0x88));
            var candPen = GetPen(candCol, 2.0, dashKind: 4);
            dc.DrawLine(candPen, new Point(cxCand, padT), new Point(cxCand, padT + plotH));
            var candFt = MakeText(Pick($"候选 {FormatAxisFreq(candIf, fSpan)}{FreqUnitLabel}", $"Cand {FormatAxisFreq(candIf, fSpan)}{FreqUnitLabel}"), 10.0, GetBrush(ThemeSeriesColor(Color.FromRgb(0x0F, 0x76, 0x6E))), bold: true);
            double bxC = Math.Clamp(cxCand - candFt.Width * 0.5, padL + 4, Math.Max(padL + 4, padL + plotW - candFt.Width - 6));
            bool overlapsActive = (bxC - 4) <= activePillR + 4 && (bxC + candFt.Width + 4) >= activePillL - 4;
            double candPillY = overlapsActive ? padT + 54 : padT + 30;
            dc.DrawRoundedRectangle(MarkerPillBgBrush, GetPen(candCol, 1.1),
                new Rect(bxC - 4, candPillY, candFt.Width + 8, candFt.Height + 3), 4, 4);
            dc.DrawText(candFt, new Point(bxC, candPillY + 1.5));
        }

        // 0 dBc Main Signal Reference Label (avoid active blue dot at left edge)
        var zeroRefFt = MakeText(Pick("主信号基准 0 dBc", "Desired Ref 0 dBc"), 10.0, GetBrush(zeroAccent), bold: true);
        double actXCheck = (_whatIfActiveIfMhz >= fLo && _whatIfActiveIfMhz <= fHi) ? MapX(_whatIfActiveIfMhz) : double.PositiveInfinity;
        double zeroRefX = actXCheck < padL + zeroRefFt.Width + 22 ? Math.Max(padL + 6, padL + plotW - zeroRefFt.Width - 6) : padL + 6;
        dc.DrawText(zeroRefFt, new Point(zeroRefX, Math.Max(padT + 1, MapY(0.0) - zeroRefFt.Height - 2)));

        // 3. Top-3 widest Clean Window callout badges
        double lastBadgeRight = zeroRefX == padL + 6 ? padL + zeroRefFt.Width + 16 : padL + 6;
        Color cleanTextCol = ThemeSeriesColor(Color.FromRgb(0x04, 0x78, 0x57));
        foreach (var win in _whatIf.SpurFreeWindows.Take(3).OrderBy(x => x.CenterMhz))
        {
            double cx = MapX(win.CenterMhz);
            string winTxt = _useGhz
                ? Pick($"洁净 {win.IfStartMhz * 0.001:0.##}~{win.IfStopMhz * 0.001:0.##}G", $"Clean {win.IfStartMhz * 0.001:0.##}~{win.IfStopMhz * 0.001:0.##}G")
                : Pick($"洁净 {win.IfStartMhz:F0}~{win.IfStopMhz:F0}M", $"Clean {win.IfStartMhz:F0}~{win.IfStopMhz:F0}M");
            var bFt = MakeText(winTxt, 10.0, GetBrush(cleanTextCol), bold: true);
            double bx = Math.Clamp(cx - bFt.Width * 0.5, padL + 4, Math.Max(padL + 4, padL + plotW - bFt.Width - 6));
            if (bx < lastBadgeRight + 8) continue;
            dc.DrawRoundedRectangle(MarkerPillBgBrush, cleanBorderPen, new Rect(bx - 3, padT + 14, bFt.Width + 6, bFt.Height + 2), 3, 3);
            dc.DrawText(bFt, new Point(bx, padT + 15));
            lastBadgeRight = bx + bFt.Width + 6;
        }

        // 4. Horizontal red dashed Spur Threshold Line
        double thrY = MapY(_whatIf.ThresholdDbc);
        var thrColor = ThemeSeriesColor(Color.FromRgb(0xDC, 0x26, 0x26));
        dc.DrawLine(GetPen(thrColor, 1.5, dashKind: 4), new Point(padL, thrY), new Point(padL + plotW, thrY));
        var thrFt = MakeText(Pick($"杂散门限 {_whatIf.ThresholdDbc:F0} dBc", $"Spur Limit {_whatIf.ThresholdDbc:F0} dBc"), 10.0, GetBrush(thrColor), bold: true);
        double thrLx = Math.Max(padL + 6, padL + plotW - thrFt.Width - 8);
        double thrLy = thrY - thrFt.Height - 3 >= padT + 30 ? thrY - thrFt.Height - 3 : thrY + 3;
        dc.DrawRoundedRectangle(MarkerPillBgBrush, null, new Rect(thrLx - 4, thrLy - 1, thrFt.Width + 8, thrFt.Height + 2), 3, 3);
        dc.DrawText(thrFt, new Point(thrLx, thrLy));

        // 5. Prominent vertical blue cursor & marker for current active Main Signal IF
        if (_whatIfActiveIfMhz >= fLo && _whatIfActiveIfMhz <= fHi)
        {
            double ax = MapX(_whatIfActiveIfMhz);
            var actColor = zeroAccent;
            dc.DrawLine(GetPen(actColor, 2.2), new Point(ax, padT), new Point(ax, padT + plotH));
            dc.DrawEllipse(GetBrush(actColor), WhiteDotRingPen, new Point(ax, MapY(0.0)), 4.6, 4.6);
            var actFt = MakeText(Pick($"★ 当前主信号 {outTag} {FormatReadoutFreq(_whatIfActiveIfMhz)}", $"★ Active {outTag} {FormatReadoutFreq(_whatIfActiveIfMhz)}"), 10.0, MainPillFgBrush, bold: true);
            double alx = ax + actFt.Width + 10 <= padL + plotW ? ax + 6 : Math.Max(padL + 4, ax - actFt.Width - 8);
            dc.DrawRoundedRectangle(MainPillBgBrush, GetPen(actColor, 1.15),
                new Rect(alx - 4, padT + 34, actFt.Width + 8, actFt.Height + 2), 4, 4);
            dc.DrawText(actFt, new Point(alx, padT + 35));
        }

        dc.Pop();

        dc.DrawRectangle(null, AxisPen, new Rect(padL, padT, plotW, plotH));

        // 6. Interactive hover crosshair & rich WhatIF glass tooltip
        if (!_isPanning && _hoverPt is Point hp && hp.X >= padL && hp.X <= padL + plotW && hp.Y >= padT && hp.Y <= padT + plotH)
        {
            double frac = Math.Clamp((hp.X - padL) / plotW, 0.0, 1.0);
            int idx = Math.Clamp((int)Math.Round(frac * (n - 1)), 0, n - 1);
            var bin = _whatIf.Bins[idx];
            double cx = MapX(bin.IfCenterMhz);
            double cySnap = bin.IsAchievable ? MapY(bin.WorstSpurDbc) : MapY(0.0);
            _snappedHoverAnchor = new Point(cx, cySnap);
            dc.DrawLine(CrosshairPen, new Point(cx, padT), new Point(cx, padT + plotH));

            var lines = new List<(string Text, Color Color)>
            {
                (Pick($"候选 {outTag}: {FormatReadoutFreq(bin.IfCenterMhz)}", $"Candidate {outTag}: {FormatReadoutFreq(bin.IfCenterMhz)}"), InkPrimaryColor)
            };
            if (!bin.IsAchievable)
            {
                lines.Add((Pick("当前变频模式下不可实现（请切换高/低本振或上变频）", "Infeasible in current mixing mode (switch High/Low LO or Up-Conv)"), ThemeSeriesColor(Color.FromRgb(0xDC, 0x26, 0x26))));
            }
            else
            {
                lines.Add((Pick($"所需本振 LO: {FormatReadoutFreq(bin.RequiredLoMhz!.Value)}", $"Required LO: {FormatReadoutFreq(bin.RequiredLoMhz!.Value)}"), zeroAccent));
                if (bin.InBandSpurCount == 0)
                    lines.Add((Pick("带内无检出杂散 ✓（全洁净窗）", "No in-band spurs ✓ (Spur-Free Window)"), ThemeSeriesColor(Color.FromRgb(0x05, 0x96, 0x69))));
                else if (bin.HasBinEnvelopeSpur)
                {
                    lines.Add((Pick($"扫描区间最差杂散: {bin.WorstSpurDbc:F1} dBc（{bin.WorstFormula} · 含区间内窄带杂散）", $"Bin Worst Spur: {bin.WorstSpurDbc:F1} dBc ({bin.WorstFormula} · intra-bin spur)"),
                        ThemeSeriesColor(bin.IsSpurFree ? Color.FromRgb(0x05, 0x96, 0x69) : Color.FromRgb(0xDC, 0x26, 0x26))));
                    string centerTxt = bin.CenterWorstSpurDbc.HasValue
                        ? Pick($"中心频点精算: {bin.CenterWorstSpurDbc.Value:F1} dBc（共 {bin.CenterInBandSpurCount} 条）", $"Exact Center: {bin.CenterWorstSpurDbc.Value:F1} dBc ({bin.CenterInBandSpurCount} spurs)")
                        : Pick("中心频点精算: 无检出杂散 ✓（点击将预览中心点）", "Exact Center: Clean ✓ (click previews center)");
                    lines.Add((centerTxt, ThemeSeriesColor(bin.CenterIsSpurFree ? Color.FromRgb(0x05, 0x96, 0x69) : Color.FromRgb(0xD9, 0x77, 0x06))));
                }
                else
                    lines.Add((Pick($"最差带内杂散: {bin.WorstSpurDbc:F1} dBc（{bin.WorstFormula} · 共 {bin.InBandSpurCount} 条）", $"Worst In-Band Spur: {bin.WorstSpurDbc:F1} dBc ({bin.WorstFormula} · {bin.InBandSpurCount} total)"),
                        ThemeSeriesColor(bin.IsSpurFree ? Color.FromRgb(0x05, 0x96, 0x69) : Color.FromRgb(0xDC, 0x26, 0x26))));
                lines.Add((Pick($"单击预览该候选 {outTag} / LO 频点", $"Click to preview candidate {outTag} / LO"), InkMutedColor));
            }
            DrawGlassTooltip(dc, w, h, cx, hp.Y, lines);
        }
    }
}
