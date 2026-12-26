using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

public sealed partial class CustomDiagramCanvas
{
    private static readonly DrawingBrush LightDotGridBrush = CreateDotGridBrush(DotBrush);
    private static readonly DrawingBrush DarkDotGridBrush = CreateDotGridBrush(DarkDotBrush);

    private static DrawingBrush CreateDotGridBrush(Brush dotBrush)
    {
        double step = CustomDiagramEngine.GridStep;
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, step, step))));
        group.Children.Add(new GeometryDrawing(dotBrush, null, new RectangleGeometry(new Rect(0, 0, 1.5, 1.5))));
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.None,
            AlignmentX = AlignmentX.Left,
            AlignmentY = AlignmentY.Top,
            Viewbox = new Rect(0, 0, step, step),
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(40.0 - 0.75, 90.0 - 0.75, step, step),
            ViewportUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        RenderDiagram(dc, _logicalSize.Width, _logicalSize.Height, dpi, exportClean: false);
    }

    /// <summary>Renders a crisp, clean presentation-ready 2x Retina PNG BitmapSource without grid or selection chrome.</summary>
    public static BitmapSource RenderToBitmap(CustomDiagramDocument doc, double scale = 2.0)
    {
        var snap = doc.Clone();
        CustomDiagramEngine.EnsureExplicitGroups(snap);
        var (minX, minY, w, h) = CustomDiagramExporter.ComputeContentRect(snap);
        double offsetX = minX < 0.0 ? -minX : 0.0;
        double offsetY = minY < 0.0 ? -minY : 0.0;
        int pxW = Math.Max(1, (int)Math.Ceiling(w * scale));
        int pxH = Math.Max(1, (int)Math.Ceiling(h * scale));

        var helper = new CustomDiagramCanvas { _doc = snap };
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            helper.RenderDiagram(dc, w, h, scale, exportClean: true, offsetX: offsetX, offsetY: offsetY);

        var rtb = new RenderTargetBitmap(pxW, pxH, 96.0 * scale, 96.0 * scale, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    public static byte[] RenderToPngBytes(CustomDiagramDocument doc, double scale = 2.0)
    {
        var bmp = RenderToBitmap(doc, scale);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    public static void SaveAsPng(string path, CustomDiagramDocument doc, double scale = 2.0)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, RenderToPngBytes(doc, scale));
    }

    public static void CopyToClipboard(CustomDiagramDocument doc, double scale = 2.0) =>
        Clipboard.SetImage(RenderToBitmap(doc, scale));

    private static FormattedText MakeText(string? s, double size, Brush brush, double dpi, Typeface? tf = null, double maxW = 0)
    {
        var ft = new FormattedText(s ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf ?? YaHei, Math.Ceiling(size - 1e-6), brush, null, TextFormattingMode.Display, dpi);
        if (maxW > 0)
        {
            ft.MaxTextWidth = maxW;
            ft.MaxLineCount = 1;
            ft.Trimming = TextTrimming.CharacterEllipsis;
        }
        return ft;
    }

    private static void DrawCentered(DrawingContext dc, string? s, double cx, double y, double size, Brush brush, double dpi, Typeface? tf = null, double maxW = 0)
    {
        var ft = MakeText(s, size, brush, dpi, tf, maxW);
        dc.DrawText(ft, new Point(cx - ft.Width * 0.5, y - ft.Baseline));
    }

    private static void DrawArrowHead(DrawingContext dc, Point from, Point to, Brush brush)
    {
        Vector v = to - from;
        if (v.Length < 1e-3) return;
        v.Normalize();
        Vector perp = new(-v.Y, v.X);
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(to, true, true);
            ctx.LineTo(to - v * 7.8 + perp * 3.8, false, false);
            ctx.LineTo(to - v * 7.8 - perp * 3.8, false, false);
        }
        geo.Freeze();
        dc.DrawGeometry(brush, null, geo);
    }

    private void OnThemeChanged(AppThemeMode _) => InvalidateVisual();

    private void RenderDiagram(DrawingContext dc, double w, double h, double dpi, bool exportClean, double offsetX = 0.0, double offsetY = 0.0)
    {
        bool dark = !exportClean && ThemeManager.IsDark;
        Brush bgBr = dark ? DarkBgBrush : BgBrush;
        Brush sheetBr = dark ? DarkSheetBrush : Brushes.White;
        Pen sheetPen = dark ? DarkSheetBorderPen : SheetBorderPen;
        Brush dotBr = dark ? DarkDotBrush : DotBrush;
        Brush priInk = dark ? DarkPrimaryInk : PrimaryInk;
        Brush secInk = dark ? DarkSecondaryInk : SecondaryInk;
        Brush mutInk = dark ? DarkMutedInk : MutedInk;
        Brush lblPill = dark ? DarkLabelPillBg : LabelPillBg;
        Brush portFill = dark ? DarkPortFillBrush : PortFillBrush;

        dc.DrawRectangle(bgBr, null, new Rect(0, 0, w, h));
        dc.DrawRoundedRectangle(sheetBr, sheetPen, new Rect(14, 14, w - 28, h - 28), 14, 14);

        // Subtle CAD dot grid (editor only) — single tiled GPU fill instead of 2,200+ DrawRectangle calls
        if (!exportClean && _doc.ShowGrid && w > 66 && h > 116)
        {
            dc.DrawRectangle(dark ? DarkDotGridBrush : LightDotGridBrush, null,
                new Rect(39.25, 89.25, w - 63.25, h - 113.25));
        }

        // Title & subtitle
        var titleFt = MakeText(string.IsNullOrWhiteSpace(_doc.Title) ? Pick("自定义射频原理框图", "Custom RF Block Diagram") : _doc.Title, 17.5, priInk, dpi, YaHeiBold, w - 80);
        dc.DrawText(titleFt, new Point(36, 26));
        if (!string.IsNullOrWhiteSpace(_doc.Subtitle))
        {
            var subFt = MakeText(_doc.Subtitle, 11.5, mutInk, dpi, YaHei, w - 80);
            dc.DrawText(subFt, new Point(36, 51));
        }

        // Empty canvas watermark (editor only)
        if (!exportClean && _doc.Nodes.Count == 0 && _doc.Groups.Count == 0)
        {
            DrawCentered(dc, Pick("空白原理框图画布", "Empty Block Diagram Canvas"), w * 0.5, h * 0.45, 16, secInk, dpi, YaHeiBold);
            return;
        }

        bool pushedOffset = Math.Abs(offsetX) > 1e-9 || Math.Abs(offsetY) > 1e-9;
        if (pushedOffset) dc.PushTransform(new TranslateTransform(offsetX, offsetY));

        // Editable dashed subsystem group frames
        if (_doc.ShowGroups)
        {
            foreach (var g in _doc.Groups)
            {
                bool sel = !exportClean && g.Id == _selectedGroupId;
                bool hov = !exportClean && g.Id == _hoveredGroupId;
                var (fill, basePen, titleFg) = g.ColorKey switch
                {
                    "blue" => (dark ? DarkGroupBlueBg : GroupBlueBg, GroupBluePen, dark ? DarkGroupBlueFg : GroupBlueFg),
                    "green" => (dark ? DarkGroupGreenBg : GroupGreenBg, GroupGreenPen, dark ? DarkGroupGreenFg : GroupGreenFg),
                    "violet" => (dark ? DarkGroupVioletBg : GroupVioletBg, GroupVioletPen, dark ? DarkGroupVioletFg : GroupVioletFg),
                    "amber" => (dark ? DarkGroupAmberBg : GroupAmberBg, GroupAmberPen, dark ? DarkGroupAmberFg : GroupAmberFg),
                    "red" => (dark ? DarkGroupRedBg : GroupRedBg, GroupRedPen, dark ? DarkGroupRedFg : GroupRedFg),
                    "teal" => (dark ? DarkGroupTealBg : GroupTealBg, GroupTealPen, dark ? DarkGroupTealFg : GroupTealFg),
                    "indigo" => (dark ? DarkGroupIndigoBg : GroupIndigoBg, GroupIndigoPen, dark ? DarkGroupIndigoFg : GroupIndigoFg),
                    "rose" => (dark ? DarkGroupRoseBg : GroupRoseBg, GroupRosePen, dark ? DarkGroupRoseFg : GroupRoseFg),
                    "emerald" => (dark ? DarkGroupEmeraldBg : GroupEmeraldBg, GroupEmeraldPen, dark ? DarkGroupEmeraldFg : GroupEmeraldFg),
                    _ => (dark ? DarkGroupBgBrush : GroupBgBrush, GroupBorderPen, secInk)
                };
                Pen pen = sel ? GroupSelectPen : hov ? GroupHoverPen : basePen;
                dc.DrawRoundedRectangle(fill, pen, new Rect(g.X, g.Y, g.Width, g.Height), 10, 10);
                DrawCentered(dc, string.IsNullOrWhiteSpace(g.Title) ? Pick("未命名分区", "Untitled Region") : g.Title,
                    g.X + g.Width * 0.5, g.Y + 18, 11.5, titleFg, dpi, YaHeiBold, Math.Max(g.Width - 20, 40));

                if (sel)
                {
                    foreach (var (_, hp) in GetGroupResizeHandles(g))
                        dc.DrawRoundedRectangle(sheetBr, PortPen, new Rect(hp.X - 4.0, hp.Y - 4.0, 8.0, 8.0), 1.5, 1.5);
                }
            }
        }

        // Smart alignment guides while dragging
        if (!exportClean && _isDraggingNodes)
        {
            if (_guideX is double gx) dc.DrawLine(GuidePen, new Point(gx, 80), new Point(gx, h - 24));
            if (_guideY is double gy) dc.DrawLine(GuidePen, new Point(24, gy), new Point(w - 24, gy));
        }

        // Wires
        var byId = new Dictionary<string, DiagramNode>(StringComparer.Ordinal);
        foreach (var n in _doc.Nodes)
            if (n != null && !string.IsNullOrEmpty(n.Id))
                byId.TryAdd(n.Id, n);
        foreach (var wire in _doc.Wires)
        {
            if (!byId.TryGetValue(wire.FromNodeId, out var fn) || !byId.TryGetValue(wire.ToNodeId, out var tn))
                continue;
            var pts = CustomDiagramEngine.ComputeWirePolyline(fn, wire.FromPort, tn, wire.ToPort, wire.Orthogonal);
            if (pts.Count < 2) continue;

            bool selected = !exportClean && wire.Id == _selectedWireId;
            bool hovered = !exportClean && wire.Id == _hoveredWireId;
            Pen pen = selected ? (dark ? DarkWireSelectPen : WireSelectPen) : wire.Kind switch
            {
                DiagramWireKind.LoFeed => dark ? DarkWireLoPen : WireLoPen,
                DiagramWireKind.Control => dark ? DarkWireCtrlPen : WireCtrlPen,
                DiagramWireKind.PowerRail => dark ? DarkWirePowerPen : WirePowerPen,
                _ => dark ? DarkWireRfPen : WireRfPen
            };
            if (hovered && !selected) pen = NodeHoverPen;

            for (int k = 1; k < pts.Count; k++)
                dc.DrawLine(pen, new Point(pts[k - 1].X, pts[k - 1].Y), new Point(pts[k].X, pts[k].Y));

            var endFrom = new Point(pts[^2].X, pts[^2].Y);
            var endTo = new Point(pts[^1].X, pts[^1].Y);
            DrawArrowHead(dc, endFrom, endTo, pen.Brush);
            if (wire.Kind == DiagramWireKind.Bidirectional)
                DrawArrowHead(dc, new Point(pts[1].X, pts[1].Y), new Point(pts[0].X, pts[0].Y), pen.Brush);

            if (!string.IsNullOrWhiteSpace(wire.Label))
            {
                int mid = pts.Count / 2;
                double lx = (pts[mid - 1].X + pts[mid].X) * 0.5;
                double ly = (pts[mid - 1].Y + pts[mid].Y) * 0.5;
                var lft = MakeText(wire.Label, 10, pen.Brush, dpi, YaHeiBold);
                var pill = new Rect(lx - lft.Width * 0.5 - 5, ly - lft.Height - 5, lft.Width + 10, lft.Height + 3);
                dc.DrawRoundedRectangle(lblPill, null, pill, 4, 4);
                dc.DrawText(lft, new Point(pill.X + 5, pill.Y + 1.5));
            }
        }

        // Nodes
        foreach (var n in _doc.Nodes)
        {
            bool sel = !exportClean && _selectedNodeIds.Contains(n.Id);
            bool hov = !exportClean && n.Id == _hoveredNodeId;
            DrawNode(dc, n, sel, hov, dpi, dark);

            if (!exportClean && (hov || sel || ConnectToolActive || _isWiring))
            {
                foreach (DiagramPortSide side in new[] { DiagramPortSide.Left, DiagramPortSide.Right, DiagramPortSide.Top, DiagramPortSide.Bottom })
                {
                    var p = CustomDiagramEngine.GetPortPoint(n, side);
                    bool hot = (n.Id == _hoveredNodeId && _hoveredPort == side)
                            || (n.Id == _wireSnapTargetId && _wireSnapTargetPort == side);
                    double r = hot ? 5.6 : 4.2;
                    dc.DrawEllipse(hot ? AccentBrush : portFill, PortPen, new Point(p.X, p.Y), r, r);
                }
            }
        }

        // Live wire preview
        if (!exportClean && _isWiring && _wireFromId != null && byId.TryGetValue(_wireFromId, out var fromN))
        {
            var start = CustomDiagramEngine.GetPortPoint(fromN, _wireFromPort);
            Point end = _wireSnapTargetId != null && byId.TryGetValue(_wireSnapTargetId, out var snapN)
                ? new Point(CustomDiagramEngine.GetPortPoint(snapN, _wireSnapTargetPort).X, CustomDiagramEngine.GetPortPoint(snapN, _wireSnapTargetPort).Y)
                : _wireCurrentPt;
            dc.DrawLine(WirePreviewPen, new Point(start.X, start.Y), end);
            DrawArrowHead(dc, new Point(start.X, start.Y), end, AccentBrush);
        }

        // Rubber-band marquee
        if (!exportClean && _isMarquee)
        {
            var rect = new Rect(_marqueeStart, _marqueeCurrent);
            dc.DrawRectangle(SelectFillBrush, MarqueePen, rect);
        }

        if (pushedOffset) dc.Pop();
    }

    private void DrawNode(DrawingContext dc, DiagramNode n, bool selected, bool hovered, double dpi, bool dark)
    {
        var rect = new Rect(n.X, n.Y, n.Width, n.Height);
        double cx = n.X + n.Width * 0.5;
        double cy = n.Y + n.Height * 0.5;
        Brush priInk = dark ? DarkPrimaryInk : PrimaryInk;
        Brush secInk = dark ? DarkSecondaryInk : SecondaryInk;
        Brush mutInk = dark ? DarkMutedInk : MutedInk;
        Brush accInk = dark ? DarkAccentBrush : AccentBrush;

        if (n.Symbol == DiagramSymbolKind.Note)
        {
            dc.DrawRoundedRectangle(dark ? DarkNoteBgBrush : NoteBgBrush, selected ? NodeSelectPen : hovered ? NodeHoverPen : NoteBorderPen, rect, 7, 7);
            DrawCentered(dc, n.Title, cx, cy + 4, 11.5, dark ? DarkNoteFgBrush : NoteFgBrush, dpi, YaHei, n.Width - 14);
            return;
        }

        if (n.Symbol == DiagramSymbolKind.RfPort)
        {
            string portTitle = n.Title ?? "";
            bool isOut = string.Equals(n.StageId, "__OUT__", StringComparison.Ordinal)
                || portTitle.Contains("OUT", StringComparison.OrdinalIgnoreCase)
                || portTitle.Contains("输出", StringComparison.Ordinal);
            Brush fill = isOut ? (dark ? DarkPortOutBg : PortOutBg) : (dark ? DarkPortInBg : PortInBg);
            Pen pen = selected ? NodeSelectPen : hovered ? NodeHoverPen : (isOut ? PortOutPen : PortInPen);
            Brush fg = isOut ? (dark ? DarkPortOutFg : PortOutFg) : (dark ? DarkPortInFg : PortInFg);
            dc.DrawRoundedRectangle(fill, pen, rect, 9, 9);
            dc.PushClip(new RectangleGeometry(rect, 9, 9));
            bool hasSub = !string.IsNullOrWhiteSpace(n.Subtitle);
            bool hasParam = !string.IsNullOrWhiteSpace(n.ParamText);
            if (!hasSub && !hasParam)
            {
                DrawCentered(dc, n.Title, cx, cy + 4, 11.5, fg, dpi, SegoeBold, n.Width - 10);
            }
            else if (n.Height < 46.0)
            {
                DrawCentered(dc, n.Title, cx, n.Y + n.Height * 0.42, 10.5, fg, dpi, SegoeBold, n.Width - 10);
                DrawCentered(dc, hasSub ? n.Subtitle : n.ParamText, cx, n.Y + n.Height * 0.80, 10.0, secInk, dpi, Segoe, n.Width - 10);
            }
            else
            {
                DrawCentered(dc, n.Title, cx, n.Y + 18, 11.5, fg, dpi, SegoeBold, n.Width - 10);
                if (hasSub)
                    DrawCentered(dc, n.Subtitle, cx, n.Y + 33, 10.0, secInk, dpi, Segoe, n.Width - 10);
                if (hasParam && n.Height >= 50.0)
                    DrawCentered(dc, n.ParamText, cx, n.Y + 46, 10.0, mutInk, dpi, Segoe, n.Width - 10);
            }
            dc.Pop();
            return;
        }

        if (n.Symbol == DiagramSymbolKind.SubBlock)
        {
            dc.DrawRoundedRectangle(dark ? DarkSubBlockBg : SubBlockBg, selected ? NodeSelectPen : hovered ? NodeHoverPen : SubBlockPen, rect, 10, 10);
            dc.PushClip(new RectangleGeometry(rect, 10, 10));
            bool hasSub = !string.IsNullOrWhiteSpace(n.Subtitle);
            bool hasParam = !string.IsNullOrWhiteSpace(n.ParamText);
            double titleY = hasSub && hasParam ? n.Y + 20 : (hasSub || hasParam ? cy - 2 : cy + 4);
            DrawCentered(dc, n.Title, cx, titleY, 12, priInk, dpi, YaHeiBold, n.Width - 14);
            if (hasSub && n.Height >= 42.0)
                DrawCentered(dc, n.Subtitle, cx, titleY + 16, 10, secInk, dpi, YaHei, n.Width - 14);
            if (hasParam && n.Height >= (hasSub ? 56.0 : 42.0))
                DrawCentered(dc, n.ParamText, cx, titleY + (hasSub ? 30 : 16), 10.0, accInk, dpi, SegoeBold, n.Width - 14);
            dc.Pop();
            return;
        }

        // Standard IEEE RF Component Block (clips cleanly & scales symbol gracefully if legacy doc has compact height)
        Pen borderPen = selected ? NodeSelectPen : hovered ? NodeHoverPen : (dark ? DarkNodeBorderPen : NodeBorderPen);
        dc.DrawRoundedRectangle(dark ? DarkNodeBrush : Brushes.White, borderPen, rect, 9, 9);
        if (selected)
            dc.DrawRoundedRectangle(SelectFillBrush, null, rect, 9, 9);

        dc.PushClip(new RectangleGeometry(rect, 9, 9));
        string subLine = !string.IsNullOrWhiteSpace(n.ParamText) ? n.ParamText : n.Subtitle;
        bool showSub = !string.IsNullOrWhiteSpace(subLine) && n.Height >= 58.0;
        double textZoneH = showSub ? 32.0 : 18.0;
        double symAreaH = Math.Max(n.Height - textZoneH - 4.0, 16.0);
        double symScale = Math.Clamp(symAreaH / 40.0, 0.55, 1.0);
        double symCy = n.Y + Math.Max(14.0, symAreaH * 0.5 + 3.0);
        CustomDiagramSymbols.DrawSymbol(dc, n.Symbol, cx, symCy, dpi, scale: symScale, flipH: n.FlipHorizontal, darkMode: dark);

        DrawCentered(dc, n.Title, cx, showSub ? n.Y + n.Height - 20 : n.Y + n.Height - 7, 11, priInk, dpi, YaHeiBold, n.Width - 10);
        if (showSub)
            DrawCentered(dc, subLine, cx, n.Y + n.Height - 7, 10.0, mutInk, dpi, Segoe, n.Width - 10);
        dc.Pop();
    }
}
