using System.Globalization;
using System.Text;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;

namespace RFPlanner.Core.Export;

/// <summary>Vector SVG &amp; Draw.io (.drawio) exporter for user-editable Custom RF Block Diagrams.</summary>
public static class CustomDiagramExporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string Esc(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (char.IsHighSurrogate(ch))
            {
                if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    sb.Append(ch);
                    sb.Append(s[++i]);
                }
                continue;
            }
            if (char.IsLowSurrogate(ch) || ch == '\uFFFE' || ch == '\uFFFF') continue;
            if (ch < 0x20 && ch != '\t' && ch != '\r' && ch != '\n') continue;
            sb.Append(ch switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&apos;",
                _ => ch.ToString()
            });
        }
        return sb.ToString();
    }

    private static string DrawioAttrEsc(string? s) =>
        Esc(s).Replace("\r\n", "&#xa;").Replace("\n", "&#xa;").Replace("\r", "&#xa;");

    private static string F(double v) => double.IsFinite(v) ? v.ToString("0.#", Inv) : "0";

    private static double SafeCoord(double v) => double.IsFinite(v) ? v : 0.0;

    private static double SafeSize(double v) => double.IsFinite(v) ? Math.Max(v, 0.0) : 0.0;

    public static (double MinX, double MinY, double Width, double Height) ComputeContentRect(CustomDiagramDocument doc)
    {
        if (doc.Nodes.Count == 0 && doc.Groups.Count == 0) return (0.0, 0.0, 1080.0, 560.0);
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        if (doc.Nodes.Count > 0)
        {
            bool includeInferredGroupMargin = doc.ShowGroups && doc.Groups.Count == 0;
            foreach (var n in doc.Nodes)
            {
                if (n == null || !double.IsFinite(n.X) || !double.IsFinite(n.Y)) continue;
                double w = SafeSize(n.Width);
                double h = SafeSize(n.Height);
                bool hasGrp = includeInferredGroupMargin && !string.IsNullOrWhiteSpace(n.Group);
                double nx1 = hasGrp ? n.X - 20.0 : n.X;
                double ny1 = hasGrp ? n.Y - 32.0 : n.Y;
                double nx2 = hasGrp ? n.X + w + 20.0 : n.X + w;
                double ny2 = hasGrp ? n.Y + h + 18.0 : n.Y + h;
                if (nx1 < minX) minX = nx1;
                if (ny1 < minY) minY = ny1;
                if (nx2 > maxX) maxX = nx2;
                if (ny2 > maxY) maxY = ny2;
            }
        }
        if (doc.ShowGroups && doc.Groups.Count > 0)
        {
            foreach (var g in doc.Groups)
            {
                if (g == null || !double.IsFinite(g.X) || !double.IsFinite(g.Y)) continue;
                double gw = SafeSize(g.Width);
                double gh = SafeSize(g.Height);
                if (g.X < minX) minX = g.X;
                if (g.Y < minY) minY = g.Y;
                if (g.X + gw > maxX) maxX = g.X + gw;
                if (g.Y + gh > maxY) maxY = g.Y + gh;
            }
        }
        if (!double.IsFinite(minX) || !double.IsFinite(minY) || !double.IsFinite(maxX) || !double.IsFinite(maxY))
            return (0.0, 0.0, 1080.0, 560.0);

        double originX = minX < 28.0 ? Math.Floor(minX - 40.0) : 0.0;
        // Reserve 84 px header band above the highest node/group so Title & Subtitle never overlap diagram content
        double originY = minY < 84.0 ? Math.Floor(minY - 84.0) : 0.0;
        double width = Math.Max(maxX + 84.0 - originX, 980.0);
        double height = Math.Max(maxY + 84.0 - originY, 520.0);
        return (originX, originY, width, height);
    }

    public static (double Width, double Height) ComputeBounds(CustomDiagramDocument doc)
    {
        var (_, _, w, h) = ComputeContentRect(doc);
        return (w, h);
    }

    private static (string Fill, string Stroke, string TitleFg) GroupSvgColors(string colorKey) => colorKey switch
    {
        "blue" => ("#F0F9FF", "#7DD3FC", "#0369A1"),
        "green" => ("#F0FDF4", "#86EFAC", "#15803D"),
        "violet" => ("#F5F3FF", "#C4B5FD", "#6D28D9"),
        "amber" => ("#FFFBEB", "#FCD34D", "#B45309"),
        "red" => ("#FEF2F2", "#FCA5A5", "#B91C1C"),
        "teal" => ("#F0FDFA", "#5EEAD4", "#0F766E"),
        "indigo" => ("#EEF2FF", "#A5B4FC", "#4338CA"),
        "rose" => ("#FFF1F2", "#FDA4AF", "#BE123C"),
        "emerald" => ("#ECFDF5", "#6EE7B7", "#047857"),
        _ => ("#F8FAFC", "#CBD5E1", "#475569")
    };

    public static string RenderSvg(CustomDiagramDocument doc)
    {
        var (minX, minY, w, h) = ComputeContentRect(doc);
        var sb = new StringBuilder(8192);
        sb.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(w)}\" height=\"{F(h)}\" viewBox=\"{F(minX)} {F(minY)} {F(w)} {F(h)}\" style=\"background:#F8FAFC;font-family:'Microsoft YaHei UI','Segoe UI',sans-serif;\">");
        sb.AppendLine("  <defs>");
        sb.AppendLine("    <marker id=\"arr-rf\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto-start-reverse\"><path d=\"M0,1 L9,5 L0,9 z\" fill=\"#334155\"/></marker>");
        sb.AppendLine("    <marker id=\"arr-lo\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto-start-reverse\"><path d=\"M0,1 L9,5 L0,9 z\" fill=\"#0284C7\"/></marker>");
        sb.AppendLine("    <marker id=\"arr-ctrl\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto-start-reverse\"><path d=\"M0,1 L9,5 L0,9 z\" fill=\"#D97706\"/></marker>");
        sb.AppendLine("    <marker id=\"arr-pwr\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto-start-reverse\"><path d=\"M0,1 L9,5 L0,9 z\" fill=\"#DC2626\"/></marker>");
        sb.AppendLine("  </defs>");
        sb.AppendLine($"  <rect x=\"{F(minX + 14)}\" y=\"{F(minY + 14)}\" width=\"{F(w - 28)}\" height=\"{F(h - 28)}\" rx=\"14\" fill=\"#FFFFFF\" stroke=\"#E2E8F0\" stroke-width=\"1.2\"/>");
        sb.AppendLine($"  <text x=\"{F(minX + 36)}\" y=\"{F(minY + 46)}\" font-size=\"18\" font-weight=\"700\" fill=\"#0F172A\">{Esc(doc.Title)}</text>");
        if (!string.IsNullOrWhiteSpace(doc.Subtitle))
            sb.AppendLine($"  <text x=\"{F(minX + 36)}\" y=\"{F(minY + 67)}\" font-size=\"11.5\" fill=\"#64748B\">{Esc(doc.Subtitle)}</text>");

        // Explicit editable dashed group boxes (fallback to node.Group if legacy doc)
        if (doc.ShowGroups)
        {
            if (doc.Groups.Count > 0)
            {
                foreach (var g in doc.Groups)
                {
                    if (g == null) continue;
                    double gx = SafeCoord(g.X), gy = SafeCoord(g.Y);
                    double gw = SafeSize(g.Width), gh = SafeSize(g.Height);
                    var (fill, stroke, fg) = GroupSvgColors(g.ColorKey);
                    sb.AppendLine($"  <rect x=\"{F(gx)}\" y=\"{F(gy)}\" width=\"{F(gw)}\" height=\"{F(gh)}\" rx=\"10\" fill=\"{fill}\" stroke=\"{stroke}\" stroke-width=\"1.3\" stroke-dasharray=\"6,4\"/>");
                    sb.AppendLine($"  <text x=\"{F(gx + gw * 0.5)}\" y=\"{F(gy + 18)}\" text-anchor=\"middle\" font-size=\"11\" font-weight=\"700\" fill=\"{fg}\">{Esc(g.Title)}</text>");
                }
            }
            else
            {
                foreach (var grp in doc.Nodes.Where(n => n != null && double.IsFinite(n.X) && double.IsFinite(n.Y) && !string.IsNullOrWhiteSpace(n.Group)).GroupBy(n => n.Group.Trim()))
                {
                    double gx1 = grp.Min(n => n.X) - 18;
                    double gy1 = grp.Min(n => n.Y) - 28;
                    double gx2 = grp.Max(n => n.X + SafeSize(n.Width)) + 18;
                    double gy2 = grp.Max(n => n.Y + SafeSize(n.Height)) + 16;
                    sb.AppendLine($"  <rect x=\"{F(gx1)}\" y=\"{F(gy1)}\" width=\"{F(SafeSize(gx2 - gx1))}\" height=\"{F(SafeSize(gy2 - gy1))}\" rx=\"10\" fill=\"#F8FAFC\" stroke=\"#CBD5E1\" stroke-width=\"1.2\" stroke-dasharray=\"6,4\"/>");
                    sb.AppendLine($"  <text x=\"{F((gx1 + gx2) * 0.5)}\" y=\"{F(gy1 + 17)}\" text-anchor=\"middle\" font-size=\"11\" font-weight=\"700\" fill=\"#475569\">{Esc(grp.Key)}</text>");
                }
            }
        }

        var nodeById = new Dictionary<string, DiagramNode>(StringComparer.Ordinal);
        foreach (var n in doc.Nodes)
            if (n != null && !string.IsNullOrEmpty(n.Id))
                nodeById.TryAdd(n.Id, n);
        foreach (var wire in doc.Wires)
        {
            if (wire == null || string.IsNullOrEmpty(wire.FromNodeId) || string.IsNullOrEmpty(wire.ToNodeId))
                continue;
            if (!nodeById.TryGetValue(wire.FromNodeId, out var fn) || !nodeById.TryGetValue(wire.ToNodeId, out var tn))
                continue;
            if (!double.IsFinite(fn.X) || !double.IsFinite(fn.Y) || !double.IsFinite(tn.X) || !double.IsFinite(tn.Y))
                continue;
            var pts = CustomDiagramEngine.ComputeWirePolyline(fn, wire.FromPort, tn, wire.ToPort, wire.Orthogonal);
            if (pts.Count < 2 || pts.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)))
                continue;
            string ptStr = string.Join(" ", pts.Select(p => $"{F(p.X)},{F(p.Y)}"));
            string stroke = wire.Kind switch
            {
                DiagramWireKind.LoFeed => "#0284C7",
                DiagramWireKind.Control => "#D97706",
                DiagramWireKind.PowerRail => "#DC2626",
                _ => "#334155"
            };
            string dash = wire.Kind switch
            {
                DiagramWireKind.LoFeed => " stroke-dasharray=\"6,4\"",
                DiagramWireKind.Control => " stroke-dasharray=\"3,3\"",
                _ => ""
            };
            string markerEnd = wire.Kind switch
            {
                DiagramWireKind.LoFeed => "url(#arr-lo)",
                DiagramWireKind.Control => "url(#arr-ctrl)",
                DiagramWireKind.PowerRail => "url(#arr-pwr)",
                _ => "url(#arr-rf)"
            };
            string strokeW = wire.Kind == DiagramWireKind.PowerRail ? "2.1" : "1.8";
            string markerStart = wire.Kind == DiagramWireKind.Bidirectional ? $" marker-start=\"{markerEnd}\"" : "";
            sb.AppendLine($"  <polyline points=\"{ptStr}\" fill=\"none\" stroke=\"{stroke}\" stroke-width=\"{strokeW}\"{dash}{markerStart} marker-end=\"{markerEnd}\"/>");

            if (!string.IsNullOrWhiteSpace(wire.Label) && pts.Count >= 2)
            {
                int mid = pts.Count / 2;
                double lx = (pts[mid - 1].X + pts[mid].X) * 0.5;
                double ly = (pts[mid - 1].Y + pts[mid].Y) * 0.5 - 6;
                sb.AppendLine($"  <text x=\"{F(lx)}\" y=\"{F(ly)}\" text-anchor=\"middle\" font-size=\"10\" font-weight=\"600\" fill=\"{stroke}\">{Esc(wire.Label)}</text>");
            }
        }

        foreach (var n in doc.Nodes)
            if (n != null) AppendNodeSvg(sb, n);

        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    private static string TruncSvgText(string? s, double maxPx, double fontSize)
    {
        if (string.IsNullOrEmpty(s)) return "";
        double budget = Math.Max(maxPx, fontSize * 2.0);
        double used = 0.0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            double cw = c > 127 ? fontSize * 0.98 : fontSize * 0.58;
            if (used + cw > budget)
            {
                int cut = Math.Max(1, i - 1);
                if (cut < s.Length && char.IsHighSurrogate(s[cut - 1])) cut = Math.Max(0, cut - 1);
                return s[..cut] + "…";
            }
            used += cw;
        }
        return s;
    }

    private static void AppendNodeSvg(StringBuilder sb, DiagramNode n)
    {
        double nx = SafeCoord(n.X), ny = SafeCoord(n.Y);
        double nw = SafeSize(n.Width), nh = SafeSize(n.Height);
        double cx = nx + nw * 0.5;
        double cy = ny + nh * 0.5;
        double textMaxW = Math.Max(nw - 10.0, 24.0);
        if (n.Symbol == DiagramSymbolKind.Note)
        {
            sb.AppendLine($"  <rect x=\"{F(nx)}\" y=\"{F(ny)}\" width=\"{F(nw)}\" height=\"{F(nh)}\" rx=\"6\" fill=\"#FFFBEB\" stroke=\"#FCD34D\" stroke-width=\"1.1\"/>");
            sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(cy + 4)}\" text-anchor=\"middle\" font-size=\"11\" fill=\"#78350F\">{Esc(TruncSvgText(n.Title, textMaxW, 11.0))}</text>");
            return;
        }
        if (n.Symbol == DiagramSymbolKind.RfPort)
        {
            bool isOut = IsOutputPortNode(n);
            string fill = isOut ? "#F0FDF4" : "#EFF6FF";
            string stroke = isOut ? "#16A34A" : "#3B82F6";
            string fg = isOut ? "#15803D" : "#1D4ED8";
            sb.AppendLine($"  <rect x=\"{F(nx)}\" y=\"{F(ny)}\" width=\"{F(nw)}\" height=\"{F(nh)}\" rx=\"9\" fill=\"{fill}\" stroke=\"{stroke}\" stroke-width=\"1.6\"/>");
            sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(ny + 19)}\" text-anchor=\"middle\" font-size=\"11.5\" font-weight=\"700\" fill=\"{fg}\">{Esc(TruncSvgText(n.Title, textMaxW, 11.5))}</text>");
            if (!string.IsNullOrWhiteSpace(n.Subtitle))
                sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(ny + 34)}\" text-anchor=\"middle\" font-size=\"9.5\" fill=\"#334155\">{Esc(TruncSvgText(n.Subtitle, textMaxW, 9.5))}</text>");
            if (!string.IsNullOrWhiteSpace(n.ParamText))
                sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(ny + 46)}\" text-anchor=\"middle\" font-size=\"9\" fill=\"#64748B\">{Esc(TruncSvgText(n.ParamText, textMaxW, 9.0))}</text>");
            return;
        }
        if (n.Symbol == DiagramSymbolKind.SubBlock)
        {
            bool hasSub = !string.IsNullOrWhiteSpace(n.Subtitle);
            bool hasParam = !string.IsNullOrWhiteSpace(n.ParamText);
            double titleY = (hasSub && hasParam) ? cy - 10 : (hasSub || hasParam) ? cy - 3 : cy + 4;
            sb.AppendLine($"  <rect x=\"{F(nx)}\" y=\"{F(ny)}\" width=\"{F(nw)}\" height=\"{F(nh)}\" rx=\"10\" fill=\"#F0F9FF\" stroke=\"#0284C7\" stroke-width=\"1.6\"/>");
            sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(titleY)}\" text-anchor=\"middle\" font-size=\"12\" font-weight=\"700\" fill=\"#0F172A\">{Esc(TruncSvgText(n.Title, textMaxW, 12.0))}</text>");
            if (hasSub)
                sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(hasParam ? cy + 5 : cy + 14)}\" text-anchor=\"middle\" font-size=\"10\" fill=\"#475569\">{Esc(TruncSvgText(n.Subtitle, textMaxW, 10.0))}</text>");
            if (hasParam)
                sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(hasSub ? cy + 19 : cy + 14)}\" text-anchor=\"middle\" font-size=\"9.5\" fill=\"#0369A1\">{Esc(TruncSvgText(n.ParamText, textMaxW, 9.5))}</text>");
            return;
        }

        // Standard IEEE RF icon card
        sb.AppendLine($"  <rect x=\"{F(nx)}\" y=\"{F(ny)}\" width=\"{F(nw)}\" height=\"{F(nh)}\" rx=\"9\" fill=\"#FFFFFF\" stroke=\"#CBD5E1\" stroke-width=\"1.2\"/>");
        double symCy = ny + 26;
        AppendSymbolGlyphSvg(sb, n.Symbol, cx, symCy, n.FlipHorizontal);
        sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(ny + nh - 20)}\" text-anchor=\"middle\" font-size=\"11\" font-weight=\"700\" fill=\"#0F172A\">{Esc(TruncSvgText(n.Title, textMaxW, 11.0))}</text>");
        string sub = !string.IsNullOrWhiteSpace(n.ParamText) ? n.ParamText : n.Subtitle;
        if (!string.IsNullOrWhiteSpace(sub))
            sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(ny + nh - 7)}\" text-anchor=\"middle\" font-size=\"9.5\" fill=\"#64748B\">{Esc(TruncSvgText(sub, textMaxW, 9.5))}</text>");
    }

    private static void AppendSymbolGlyphSvg(StringBuilder sb, DiagramSymbolKind sym, double cx, double cy, bool flip)
    {
        // Only mirror directional geometric glyphs; never mirror text labels (DC, LDO, MCU, FPGA, PLL, EQ, etc.)!
        bool canMirrorGlyph = sym is DiagramSymbolKind.Lna or DiagramSymbolKind.Pa or DiagramSymbolKind.Vga
            or DiagramSymbolKind.Isolator or DiagramSymbolKind.Circulator or DiagramSymbolKind.Switch
            or DiagramSymbolKind.Splitter or DiagramSymbolKind.Coupler
            or DiagramSymbolKind.PowerDist or DiagramSymbolKind.Detector;
        bool applyFlip = flip && canMirrorGlyph;
        if (applyFlip) sb.AppendLine($"  <g transform=\"translate({F(cx)},{F(cy)}) scale(-1,1) translate({F(-cx)},{F(-cy)})\">");

        void FilterWaves(bool slashTop, bool slashMid, bool slashBot)
        {
            sb.AppendLine($"  <rect x=\"{F(cx - 18)}\" y=\"{F(cy - 13)}\" width=\"36\" height=\"26\" rx=\"4\" fill=\"#F8FAFC\" stroke=\"#0F172A\" stroke-width=\"1.6\"/>");
            double[] ys = [cy - 6.5, cy, cy + 6.5];
            bool[] sl = [slashTop, slashMid, slashBot];
            for (int i = 0; i < 3; i++)
            {
                double wy = ys[i];
                sb.AppendLine($"  <path d=\"M{F(cx - 12)},{F(wy)} Q{F(cx - 6)},{F(wy - 4.2)} {F(cx)},{F(wy)} T{F(cx + 12)},{F(wy)}\" fill=\"none\" stroke=\"#0284C7\" stroke-width=\"1.4\"/>");
                if (sl[i])
                    sb.AppendLine($"  <line x1=\"{F(cx - 5)}\" y1=\"{F(wy + 3.2)}\" x2=\"{F(cx + 5)}\" y2=\"{F(wy - 3.2)}\" stroke=\"#0F172A\" stroke-width=\"1.3\"/>");
            }
        }

        switch (sym)
        {
            case DiagramSymbolKind.Lna:
            case DiagramSymbolKind.Pa:
            case DiagramSymbolKind.Vga:
                string fill = sym == DiagramSymbolKind.Pa ? "#FEF2F2" : "#EFF6FF";
                string stroke = sym == DiagramSymbolKind.Pa ? "#DC2626" : "#1D4ED8";
                sb.AppendLine($"  <polygon points=\"{F(cx - 17)},{F(cy - 14)} {F(cx + 19)},{F(cy)} {F(cx - 17)},{F(cy + 14)}\" fill=\"{fill}\" stroke=\"{stroke}\" stroke-width=\"1.8\"/>");
                if (sym == DiagramSymbolKind.Pa)
                {
                    if (applyFlip)
                        sb.AppendLine($"  <text x=\"{F(cx - 4)}\" y=\"{F(cy + 3.5)}\" transform=\"translate({F(cx - 4)},{F(cy)}) scale(-1,1) translate({F(-(cx - 4))},{F(-cy)})\" text-anchor=\"middle\" font-size=\"8.5\" font-weight=\"700\" fill=\"#DC2626\">PA</text>");
                    else
                        sb.AppendLine($"  <text x=\"{F(cx - 4)}\" y=\"{F(cy + 3.5)}\" text-anchor=\"middle\" font-size=\"8.5\" font-weight=\"700\" fill=\"#DC2626\">PA</text>");
                }
                if (sym == DiagramSymbolKind.Vga)
                {
                    sb.AppendLine($"  <line x1=\"{F(cx - 12)}\" y1=\"{F(cy + 13)}\" x2=\"{F(cx + 12)}\" y2=\"{F(cy - 13)}\" stroke=\"#0284C7\" stroke-width=\"1.5\"/>");
                    sb.AppendLine($"  <polygon points=\"{F(cx + 12)},{F(cy - 13)} {F(cx + 6.5)},{F(cy - 11.2)} {F(cx + 10.6)},{F(cy - 7.3)}\" fill=\"#0284C7\"/>");
                }
                break;
            case DiagramSymbolKind.Mixer:
                sb.AppendLine($"  <circle cx=\"{F(cx)}\" cy=\"{F(cy)}\" r=\"14\" fill=\"#F0F9FF\" stroke=\"#0284C7\" stroke-width=\"1.8\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx - 10)}\" y1=\"{F(cy - 10)}\" x2=\"{F(cx + 10)}\" y2=\"{F(cy + 10)}\" stroke=\"#0284C7\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx - 10)}\" y1=\"{F(cy + 10)}\" x2=\"{F(cx + 10)}\" y2=\"{F(cy - 10)}\" stroke=\"#0284C7\" stroke-width=\"1.6\"/>");
                break;
            case DiagramSymbolKind.LoSource:
                sb.AppendLine($"  <circle cx=\"{F(cx)}\" cy=\"{F(cy)}\" r=\"14\" fill=\"#EFF6FF\" stroke=\"#0284C7\" stroke-width=\"1.8\"/>");
                sb.AppendLine($"  <path d=\"M{F(cx - 9)},{F(cy)} Q{F(cx - 4.5)},{F(cy - 8)} {F(cx)},{F(cy)} T{F(cx + 9)},{F(cy)}\" fill=\"none\" stroke=\"#0284C7\" stroke-width=\"1.8\"/>");
                break;
            case DiagramSymbolKind.Bpf: FilterWaves(true, false, true); break;
            case DiagramSymbolKind.Lpf: FilterWaves(true, true, false); break;
            case DiagramSymbolKind.Hpf: FilterWaves(false, true, true); break;
            case DiagramSymbolKind.SwitchFilterBank:
                sb.AppendLine($"  <rect x=\"{F(cx - 20)}\" y=\"{F(cy - 14)}\" width=\"40\" height=\"28\" rx=\"4\" fill=\"#F0F9FF\" stroke=\"#0284C7\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <path d=\"M{F(cx - 15)},{F(cy)} L{F(cx - 9)},{F(cy - 8)} L{F(cx + 9)},{F(cy - 8)} L{F(cx + 15)},{F(cy)} M{F(cx - 15)},{F(cy)} L{F(cx + 15)},{F(cy)} M{F(cx - 15)},{F(cy)} L{F(cx - 9)},{F(cy + 8)} L{F(cx + 9)},{F(cy + 8)} L{F(cx + 15)},{F(cy)}\" fill=\"none\" stroke=\"#0284C7\" stroke-width=\"1.4\"/>");
                sb.AppendLine($"  <rect x=\"{F(cx - 6)}\" y=\"{F(cy - 10.5)}\" width=\"12\" height=\"5\" rx=\"1.5\" fill=\"#FFFFFF\" stroke=\"#0284C7\" stroke-width=\"1.2\"/>");
                sb.AppendLine($"  <rect x=\"{F(cx - 6)}\" y=\"{F(cy - 2.5)}\" width=\"12\" height=\"5\" rx=\"1.5\" fill=\"#0284C7\" stroke=\"#0284C7\" stroke-width=\"1.2\"/>");
                sb.AppendLine($"  <rect x=\"{F(cx - 6)}\" y=\"{F(cy + 5.5)}\" width=\"12\" height=\"5\" rx=\"1.5\" fill=\"#FFFFFF\" stroke=\"#0284C7\" stroke-width=\"1.2\"/>");
                break;
            case DiagramSymbolKind.Attenuator:
            case DiagramSymbolKind.Dsa:
                sb.AppendLine($"  <rect x=\"{F(cx - 18)}\" y=\"{F(cy - 12)}\" width=\"36\" height=\"24\" rx=\"4\" fill=\"#FFFBEB\" stroke=\"#D97706\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <polyline points=\"{F(cx - 14)},{F(cy)} {F(cx - 9)},{F(cy - 6)} {F(cx - 3)},{F(cy + 6)} {F(cx + 3)},{F(cy - 6)} {F(cx + 9)},{F(cy + 6)} {F(cx + 14)},{F(cy)}\" fill=\"none\" stroke=\"#D97706\" stroke-width=\"1.6\"/>");
                if (sym == DiagramSymbolKind.Dsa)
                    sb.AppendLine($"  <line x1=\"{F(cx - 11)}\" y1=\"{F(cy + 10)}\" x2=\"{F(cx + 11)}\" y2=\"{F(cy - 10)}\" stroke=\"#0284C7\" stroke-width=\"1.5\" marker-end=\"url(#arr-lo)\"/>");
                break;
            case DiagramSymbolKind.Switch:
                sb.AppendLine($"  <rect x=\"{F(cx - 18)}\" y=\"{F(cy - 13)}\" width=\"36\" height=\"26\" rx=\"4\" fill=\"#F8FAFC\" stroke=\"#334155\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <circle cx=\"{F(cx - 11)}\" cy=\"{F(cy)}\" r=\"2.4\" fill=\"#0284C7\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx - 11)}\" y1=\"{F(cy)}\" x2=\"{F(cx + 9)}\" y2=\"{F(cy - 7)}\" stroke=\"#0284C7\" stroke-width=\"1.8\"/>");
                sb.AppendLine($"  <circle cx=\"{F(cx + 10)}\" cy=\"{F(cy - 7)}\" r=\"2.2\" fill=\"#0284C7\"/>");
                sb.AppendLine($"  <circle cx=\"{F(cx + 10)}\" cy=\"{F(cy + 7)}\" r=\"2.2\" fill=\"#64748B\"/>");
                break;
            case DiagramSymbolKind.Splitter:
                sb.AppendLine($"  <rect x=\"{F(cx - 18)}\" y=\"{F(cy - 13)}\" width=\"36\" height=\"26\" rx=\"4\" fill=\"#F8FAFC\" stroke=\"#334155\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <path d=\"M{F(cx - 13)},{F(cy)} L{F(cx - 2)},{F(cy)} L{F(cx + 11)},{F(cy - 7)} M{F(cx - 2)},{F(cy)} L{F(cx + 11)},{F(cy + 7)}\" fill=\"none\" stroke=\"#0284C7\" stroke-width=\"1.8\"/>");
                break;
            case DiagramSymbolKind.Coupler:
                sb.AppendLine($"  <rect x=\"{F(cx - 18)}\" y=\"{F(cy - 13)}\" width=\"36\" height=\"26\" rx=\"4\" fill=\"#F8FAFC\" stroke=\"#334155\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx - 13)}\" y1=\"{F(cy - 5)}\" x2=\"{F(cx + 13)}\" y2=\"{F(cy - 5)}\" stroke=\"#0F172A\" stroke-width=\"1.8\"/>");
                sb.AppendLine($"  <path d=\"M{F(cx - 11)},{F(cy + 6)} Q{F(cx)},{F(cy - 1)} {F(cx + 11)},{F(cy + 6)}\" fill=\"none\" stroke=\"#0284C7\" stroke-width=\"1.6\"/>");
                break;
            case DiagramSymbolKind.Equalizer:
                sb.AppendLine($"  <rect x=\"{F(cx - 18)}\" y=\"{F(cy - 13)}\" width=\"36\" height=\"26\" rx=\"4\" fill=\"#F8FAFC\" stroke=\"#334155\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx - 12)}\" y1=\"{F(cy + 6)}\" x2=\"{F(cx + 12)}\" y2=\"{F(cy - 7)}\" stroke=\"#0284C7\" stroke-width=\"1.8\"/>");
                sb.AppendLine($"  <text x=\"{F(cx + 7)}\" y=\"{F(cy + 9)}\" text-anchor=\"middle\" font-size=\"7.5\" font-weight=\"700\" fill=\"#475569\">EQ</text>");
                break;
            case DiagramSymbolKind.Limiter:
                sb.AppendLine($"  <rect x=\"{F(cx - 18)}\" y=\"{F(cy - 13)}\" width=\"36\" height=\"26\" rx=\"4\" fill=\"#FEF2F2\" stroke=\"#DC2626\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <polyline points=\"{F(cx - 12)},{F(cy + 7)} {F(cx - 5)},{F(cy + 7)} {F(cx + 5)},{F(cy - 7)} {F(cx + 12)},{F(cy - 7)}\" fill=\"none\" stroke=\"#DC2626\" stroke-width=\"1.8\"/>");
                break;
            case DiagramSymbolKind.PhaseShifter:
                sb.AppendLine($"  <rect x=\"{F(cx - 18)}\" y=\"{F(cy - 13)}\" width=\"36\" height=\"26\" rx=\"4\" fill=\"#F5F3FF\" stroke=\"#7C3AED\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(cy + 4)}\" text-anchor=\"middle\" font-size=\"11\" font-weight=\"700\" fill=\"#7C3AED\">Δφ</text>");
                break;
            case DiagramSymbolKind.Multiplier:
                sb.AppendLine($"  <circle cx=\"{F(cx)}\" cy=\"{F(cy)}\" r=\"14\" fill=\"#F5F3FF\" stroke=\"#7C3AED\" stroke-width=\"1.7\"/>");
                sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(cy + 4)}\" text-anchor=\"middle\" font-size=\"10\" font-weight=\"700\" fill=\"#7C3AED\">×N</text>");
                break;
            case DiagramSymbolKind.Divider:
                sb.AppendLine($"  <circle cx=\"{F(cx)}\" cy=\"{F(cy)}\" r=\"14\" fill=\"#F5F3FF\" stroke=\"#7C3AED\" stroke-width=\"1.7\"/>");
                sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(cy + 4)}\" text-anchor=\"middle\" font-size=\"10\" font-weight=\"700\" fill=\"#7C3AED\">÷N</text>");
                break;
            case DiagramSymbolKind.Detector:
                sb.AppendLine($"  <rect x=\"{F(cx - 18)}\" y=\"{F(cy - 13)}\" width=\"36\" height=\"26\" rx=\"4\" fill=\"#ECFDF5\" stroke=\"#059669\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <polygon points=\"{F(cx - 7)},{F(cy - 6)} {F(cx + 4)},{F(cy)} {F(cx - 7)},{F(cy + 6)}\" fill=\"#059669\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx + 5)}\" y1=\"{F(cy - 6)}\" x2=\"{F(cx + 5)}\" y2=\"{F(cy + 6)}\" stroke=\"#059669\" stroke-width=\"1.8\"/>");
                break;
            case DiagramSymbolKind.CrystalRef:
                sb.AppendLine($"  <rect x=\"{F(cx - 18)}\" y=\"{F(cy - 13)}\" width=\"36\" height=\"26\" rx=\"4\" fill=\"#EFF6FF\" stroke=\"#0284C7\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx - 12)}\" y1=\"{F(cy)}\" x2=\"{F(cx - 6)}\" y2=\"{F(cy)}\" stroke=\"#0284C7\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx - 6)}\" y1=\"{F(cy - 7)}\" x2=\"{F(cx - 6)}\" y2=\"{F(cy + 7)}\" stroke=\"#0284C7\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <rect x=\"{F(cx - 3.5)}\" y=\"{F(cy - 6)}\" width=\"7\" height=\"12\" fill=\"none\" stroke=\"#0284C7\" stroke-width=\"1.5\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx + 6)}\" y1=\"{F(cy - 7)}\" x2=\"{F(cx + 6)}\" y2=\"{F(cy + 7)}\" stroke=\"#0284C7\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx + 6)}\" y1=\"{F(cy)}\" x2=\"{F(cx + 12)}\" y2=\"{F(cy)}\" stroke=\"#0284C7\" stroke-width=\"1.6\"/>");
                break;
            case DiagramSymbolKind.Load50:
                sb.AppendLine($"  <line x1=\"{F(cx - 12)}\" y1=\"{F(cy)}\" x2=\"{F(cx - 5)}\" y2=\"{F(cy)}\" stroke=\"#334155\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <rect x=\"{F(cx - 5)}\" y=\"{F(cy - 5)}\" width=\"14\" height=\"10\" rx=\"2\" fill=\"#F8FAFC\" stroke=\"#334155\" stroke-width=\"1.5\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx + 9)}\" y1=\"{F(cy)}\" x2=\"{F(cx + 13)}\" y2=\"{F(cy)}\" stroke=\"#334155\" stroke-width=\"1.5\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx + 13)}\" y1=\"{F(cy - 6)}\" x2=\"{F(cx + 13)}\" y2=\"{F(cy + 6)}\" stroke=\"#334155\" stroke-width=\"1.8\"/>");
                break;
            case DiagramSymbolKind.Isolator:
                sb.AppendLine($"  <rect x=\"{F(cx - 19)}\" y=\"{F(cy - 12.5)}\" width=\"38\" height=\"23\" rx=\"4.5\" fill=\"#F8FAFC\" stroke=\"#0F172A\" stroke-width=\"1.7\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx - 12)}\" y1=\"{F(cy - 1)}\" x2=\"{F(cx + 12)}\" y2=\"{F(cy - 1)}\" stroke=\"#0284C7\" stroke-width=\"2.0\" marker-end=\"url(#arr-lo)\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx)}\" y1=\"{F(cy + 10.5)}\" x2=\"{F(cx)}\" y2=\"{F(cy + 14.5)}\" stroke=\"#475569\" stroke-width=\"1.4\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx - 5.5)}\" y1=\"{F(cy + 14.5)}\" x2=\"{F(cx + 5.5)}\" y2=\"{F(cy + 14.5)}\" stroke=\"#475569\" stroke-width=\"1.4\"/>");
                break;
            case DiagramSymbolKind.Circulator:
                sb.AppendLine($"  <circle cx=\"{F(cx)}\" cy=\"{F(cy)}\" r=\"14\" fill=\"#F8FAFC\" stroke=\"#0F172A\" stroke-width=\"1.7\"/>");
                sb.AppendLine($"  <path d=\"M{F(cx - 5.3)},{F(cy + 5.3)} A7.5,7.5 0 1,1 {F(cx + 5.3)},{F(cy + 5.3)}\" fill=\"none\" stroke=\"#0284C7\" stroke-width=\"1.8\" marker-end=\"url(#arr-lo)\"/>");
                break;
            case DiagramSymbolKind.PowerDist:
                sb.AppendLine($"  <rect x=\"{F(cx - 19)}\" y=\"{F(cy - 13)}\" width=\"38\" height=\"26\" rx=\"5\" fill=\"#FEF2F2\" stroke=\"#DC2626\" stroke-width=\"1.7\"/>");
                sb.AppendLine($"  <path d=\"M{F(cx - 13)},{F(cy)} L{F(cx - 3)},{F(cy)} M{F(cx - 3)},{F(cy - 7)} L{F(cx - 3)},{F(cy + 7)} M{F(cx - 3)},{F(cy - 7)} L{F(cx + 12)},{F(cy - 7)} M{F(cx - 3)},{F(cy)} L{F(cx + 12)},{F(cy)} M{F(cx - 3)},{F(cy + 7)} L{F(cx + 12)},{F(cy + 7)}\" fill=\"none\" stroke=\"#B91C1C\" stroke-width=\"1.6\"/>");
                break;
            case DiagramSymbolKind.DcDcConv:
                sb.AppendLine($"  <rect x=\"{F(cx - 19)}\" y=\"{F(cy - 13)}\" width=\"38\" height=\"26\" rx=\"5\" fill=\"#FFF7ED\" stroke=\"#EA580C\" stroke-width=\"1.7\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx - 14)}\" y1=\"{F(cy + 9.5)}\" x2=\"{F(cx + 14)}\" y2=\"{F(cy - 9.5)}\" stroke=\"#EA580C\" stroke-width=\"1.3\"/>");
                sb.AppendLine($"  <text x=\"{F(cx - 8.5)}\" y=\"{F(cy - 2.5)}\" text-anchor=\"middle\" font-size=\"7.5\" font-weight=\"700\" fill=\"#C2410C\">DC</text>");
                sb.AppendLine($"  <text x=\"{F(cx + 8.5)}\" y=\"{F(cy + 8.5)}\" text-anchor=\"middle\" font-size=\"7.5\" font-weight=\"700\" fill=\"#C2410C\">DC</text>");
                break;
            case DiagramSymbolKind.LdoReg:
                sb.AppendLine($"  <rect x=\"{F(cx - 19)}\" y=\"{F(cy - 13)}\" width=\"38\" height=\"26\" rx=\"5\" fill=\"#FFFBEB\" stroke=\"#D97706\" stroke-width=\"1.7\"/>");
                sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(cy + 2)}\" text-anchor=\"middle\" font-size=\"9.2\" font-weight=\"700\" fill=\"#B45309\">LDO</text>");
                sb.AppendLine($"  <line x1=\"{F(cx - 11)}\" y1=\"{F(cy + 7)}\" x2=\"{F(cx + 11)}\" y2=\"{F(cy + 7)}\" stroke=\"#D97706\" stroke-width=\"1.4\"/>");
                break;
            case DiagramSymbolKind.PowerMonitor:
                sb.AppendLine($"  <rect x=\"{F(cx - 19)}\" y=\"{F(cy - 13)}\" width=\"38\" height=\"26\" rx=\"5\" fill=\"#ECFDF5\" stroke=\"#059669\" stroke-width=\"1.7\"/>");
                sb.AppendLine($"  <polyline points=\"{F(cx - 13)},{F(cy + 1)} {F(cx - 7)},{F(cy + 1)} {F(cx - 4)},{F(cy - 7)} {F(cx + 1)},{F(cy + 6)} {F(cx + 5)},{F(cy - 3)} {F(cx + 8)},{F(cy + 1)} {F(cx + 13)},{F(cy + 1)}\" fill=\"none\" stroke=\"#059669\" stroke-width=\"1.6\"/>");
                break;
            case DiagramSymbolKind.McuCtrl:
                sb.AppendLine($"  <rect x=\"{F(cx - 13)}\" y=\"{F(cy - 11)}\" width=\"26\" height=\"22\" rx=\"3.5\" fill=\"#EEF2FF\" stroke=\"#4F46E5\" stroke-width=\"1.7\"/>");
                sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(cy + 3)}\" text-anchor=\"middle\" font-size=\"8.2\" font-weight=\"700\" fill=\"#3730A3\">MCU</text>");
                break;
            case DiagramSymbolKind.FpgaCtrl:
                sb.AppendLine($"  <rect x=\"{F(cx - 14)}\" y=\"{F(cy - 11)}\" width=\"28\" height=\"22\" rx=\"3.5\" fill=\"#F0FDFA\" stroke=\"#0D9488\" stroke-width=\"1.7\"/>");
                sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(cy + 3)}\" text-anchor=\"middle\" font-size=\"7.6\" font-weight=\"700\" fill=\"#0F766E\">FPGA</text>");
                break;
            case DiagramSymbolKind.PllSynth:
                sb.AppendLine($"  <rect x=\"{F(cx - 19)}\" y=\"{F(cy - 13)}\" width=\"38\" height=\"26\" rx=\"5\" fill=\"#F5F3FF\" stroke=\"#7C3AED\" stroke-width=\"1.7\"/>");
                sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(cy + 1)}\" text-anchor=\"middle\" font-size=\"9\" font-weight=\"700\" fill=\"#6D28D9\">PLL</text>");
                sb.AppendLine($"  <path d=\"M{F(cx - 9)},{F(cy + 7)} Q{F(cx - 4.5)},{F(cy + 3)} {F(cx)},{F(cy + 7)} T{F(cx + 9)},{F(cy + 7)}\" fill=\"none\" stroke=\"#7C3AED\" stroke-width=\"1.4\"/>");
                break;
            case DiagramSymbolKind.CommBus:
                sb.AppendLine($"  <rect x=\"{F(cx - 19)}\" y=\"{F(cy - 13)}\" width=\"38\" height=\"26\" rx=\"5\" fill=\"#EFF6FF\" stroke=\"#2563EB\" stroke-width=\"1.7\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx - 12)}\" y1=\"{F(cy - 4.5)}\" x2=\"{F(cx + 12)}\" y2=\"{F(cy - 4.5)}\" stroke=\"#2563EB\" stroke-width=\"1.6\" marker-end=\"url(#arr-lo)\"/>");
                sb.AppendLine($"  <line x1=\"{F(cx + 12)}\" y1=\"{F(cy + 4.5)}\" x2=\"{F(cx - 12)}\" y2=\"{F(cy + 4.5)}\" stroke=\"#2563EB\" stroke-width=\"1.6\" marker-end=\"url(#arr-lo)\"/>");
                break;
            case DiagramSymbolKind.Antenna:
                sb.AppendLine($"  <line x1=\"{F(cx)}\" y1=\"{F(cy + 14)}\" x2=\"{F(cx)}\" y2=\"{F(cy - 12)}\" stroke=\"#0F172A\" stroke-width=\"1.8\"/>");
                sb.AppendLine($"  <polyline points=\"{F(cx - 12)},{F(cy - 12)} {F(cx)},{F(cy + 2)} {F(cx + 12)},{F(cy - 12)}\" fill=\"none\" stroke=\"#0284C7\" stroke-width=\"1.8\"/>");
                break;
            default:
                sb.AppendLine($"  <rect x=\"{F(cx - 18)}\" y=\"{F(cy - 13)}\" width=\"36\" height=\"26\" rx=\"4\" fill=\"#F8FAFC\" stroke=\"#334155\" stroke-width=\"1.6\"/>");
                sb.AppendLine($"  <text x=\"{F(cx)}\" y=\"{F(cy + 4)}\" text-anchor=\"middle\" font-size=\"9.5\" font-weight=\"700\" fill=\"#0284C7\">{Esc(DiagramSymbolCatalog.Get(sym).DefaultSubtitle)}</text>");
                break;
        }
        if (applyFlip) sb.AppendLine("  </g>");
    }

    public static string RenderDrawioXml(CustomDiagramDocument doc)
    {
        var (minX, minY, pageW, pageH) = ComputeContentRect(doc);
        double shiftX = minX < 0.0 ? -minX : 0.0;
        double shiftY = minY < 0.0 ? -minY : 0.0;

        var sb = new StringBuilder(4096);
        sb.AppendLine($"<mxfile host=\"RFPlanner\"><diagram name=\"{DrawioAttrEsc(string.IsNullOrWhiteSpace(doc.Title) ? RFPlanner.Core.Localization.AppLanguage.Pick("自定义射频原理框图", "Custom RF Block Diagram") : doc.Title)}\" id=\"rf-custom-diagram\">");
        sb.AppendLine($"  <mxGraphModel dx=\"1200\" dy=\"760\" grid=\"1\" gridSize=\"10\" guides=\"1\" tooltips=\"1\" connect=\"1\" arrows=\"1\" fold=\"1\" page=\"1\" pageScale=\"1\" pageWidth=\"{F(Math.Max(pageW, 1200.0))}\" pageHeight=\"{F(Math.Max(pageH, 760.0))}\">");
        sb.AppendLine("    <root><mxCell id=\"0\"/><mxCell id=\"1\" parent=\"0\"/>");

        int cid = 10;
        var cellIdByNode = new Dictionary<string, int>(StringComparer.Ordinal);

        if (doc.ShowGroups)
        {
            if (doc.Groups.Count > 0)
            {
                foreach (var g in doc.Groups)
                {
                    if (g == null) continue;
                    var (fill, stroke, fg) = GroupSvgColors(g.ColorKey);
                    sb.AppendLine($"      <mxCell id=\"{cid++}\" value=\"{DrawioAttrEsc(g.Title)}\" style=\"rounded=1;whiteSpace=wrap;html=0;dashed=1;fillColor={fill};strokeColor={stroke};verticalAlign=top;fontStyle=1;fontColor={fg};\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"{F(SafeCoord(g.X) + shiftX)}\" y=\"{F(SafeCoord(g.Y) + shiftY)}\" width=\"{F(SafeSize(g.Width))}\" height=\"{F(SafeSize(g.Height))}\" as=\"geometry\"/></mxCell>");
                }
            }
            else
            {
                foreach (var grp in doc.Nodes.Where(n => n != null && double.IsFinite(n.X) && double.IsFinite(n.Y) && !string.IsNullOrWhiteSpace(n.Group)).GroupBy(n => n.Group.Trim()))
                {
                    double gx1 = grp.Min(n => n.X) - 18 + shiftX;
                    double gy1 = grp.Min(n => n.Y) - 28 + shiftY;
                    double gx2 = grp.Max(n => n.X + SafeSize(n.Width)) + 18 + shiftX;
                    double gy2 = grp.Max(n => n.Y + SafeSize(n.Height)) + 16 + shiftY;
                    sb.AppendLine($"      <mxCell id=\"{cid++}\" value=\"{DrawioAttrEsc(grp.Key)}\" style=\"rounded=1;whiteSpace=wrap;html=0;dashed=1;fillColor=#F8FAFC;strokeColor=#CBD5E1;verticalAlign=top;fontStyle=1;fontColor=#475569;\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"{F(gx1)}\" y=\"{F(gy1)}\" width=\"{F(SafeSize(gx2 - gx1))}\" height=\"{F(SafeSize(gy2 - gy1))}\" as=\"geometry\"/></mxCell>");
                }
            }
        }

        foreach (var n in doc.Nodes)
        {
            if (n == null) continue;
            int id = cid++;
            if (!string.IsNullOrEmpty(n.Id))
                cellIdByNode.TryAdd(n.Id, id);
            var labelParts = new List<string>(3) { DrawioAttrEsc(n.Title) };
            if (!string.IsNullOrWhiteSpace(n.Subtitle))
                labelParts.Add(DrawioAttrEsc(n.Subtitle));
            if (!string.IsNullOrWhiteSpace(n.ParamText))
                labelParts.Add(DrawioAttrEsc(n.ParamText));
            string escapedLabel = string.Join("&#xa;", labelParts);

            string style = n.Symbol switch
            {
                DiagramSymbolKind.Lna or DiagramSymbolKind.Vga => "shape=triangle;whiteSpace=wrap;html=0;fillColor=#EFF6FF;strokeColor=#1D4ED8;fontStyle=1;",
                DiagramSymbolKind.Pa => "shape=triangle;whiteSpace=wrap;html=0;fillColor=#FEF2F2;strokeColor=#DC2626;fontStyle=1;",
                DiagramSymbolKind.Mixer or DiagramSymbolKind.LoSource or DiagramSymbolKind.Circulator => "ellipse;whiteSpace=wrap;html=0;fillColor=#F0F9FF;strokeColor=#0284C7;fontStyle=1;",
                DiagramSymbolKind.PowerDist or DiagramSymbolKind.DcDcConv or DiagramSymbolKind.LdoReg => "rounded=1;whiteSpace=wrap;html=0;fillColor=#FEF2F2;strokeColor=#DC2626;fontStyle=1;",
                DiagramSymbolKind.PowerMonitor => "rounded=1;whiteSpace=wrap;html=0;fillColor=#ECFDF5;strokeColor=#059669;fontStyle=1;",
                DiagramSymbolKind.McuCtrl or DiagramSymbolKind.FpgaCtrl or DiagramSymbolKind.CommBus => "rounded=1;whiteSpace=wrap;html=0;fillColor=#EEF2FF;strokeColor=#4F46E5;fontStyle=1;",
                DiagramSymbolKind.PllSynth => "rounded=1;whiteSpace=wrap;html=0;fillColor=#F5F3FF;strokeColor=#7C3AED;fontStyle=1;",
                DiagramSymbolKind.RfPort => IsOutputPortNode(n)
                    ? "rounded=1;whiteSpace=wrap;html=0;fillColor=#F0FDF4;strokeColor=#16A34A;fontColor=#15803D;fontStyle=1;"
                    : "rounded=1;whiteSpace=wrap;html=0;fillColor=#EFF6FF;strokeColor=#3B82F6;fontColor=#1D4ED8;fontStyle=1;",
                DiagramSymbolKind.Note => "rounded=1;whiteSpace=wrap;html=0;fillColor=#FFFBEB;strokeColor=#FCD34D;fontColor=#78350F;",
                _ => "rounded=1;whiteSpace=wrap;html=0;fillColor=#FFFFFF;strokeColor=#334155;fontStyle=1;"
            };
            if (n.FlipHorizontal) style += "flipH=1;";
            sb.AppendLine($"      <mxCell id=\"{id}\" value=\"{escapedLabel}\" style=\"{style}\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"{F(SafeCoord(n.X) + shiftX)}\" y=\"{F(SafeCoord(n.Y) + shiftY)}\" width=\"{F(SafeSize(n.Width))}\" height=\"{F(SafeSize(n.Height))}\" as=\"geometry\"/></mxCell>");
        }

        static (string X, string Y) PortAnchor(DiagramPortSide side) => side switch
        {
            DiagramPortSide.Left => ("0", "0.5"),
            DiagramPortSide.Right => ("1", "0.5"),
            DiagramPortSide.Top => ("0.5", "0"),
            DiagramPortSide.Bottom => ("0.5", "1"),
            _ => ("1", "0.5")
        };

        var nodeById = new Dictionary<string, DiagramNode>(StringComparer.Ordinal);
        foreach (var n in doc.Nodes)
            if (n != null && !string.IsNullOrEmpty(n.Id))
                nodeById.TryAdd(n.Id, n);

        foreach (var w in doc.Wires)
        {
            if (w == null || string.IsNullOrEmpty(w.FromNodeId) || string.IsNullOrEmpty(w.ToNodeId))
                continue;
            if (!cellIdByNode.TryGetValue(w.FromNodeId, out int sId) || !cellIdByNode.TryGetValue(w.ToNodeId, out int tId))
                continue;
            if (!nodeById.TryGetValue(w.FromNodeId, out var fn) || !nodeById.TryGetValue(w.ToNodeId, out var tn)
                || !double.IsFinite(fn.X) || !double.IsFinite(fn.Y) || !double.IsFinite(tn.X) || !double.IsFinite(tn.Y))
                continue;
            string stroke = w.Kind switch
            {
                DiagramWireKind.LoFeed => "#0284C7;dashed=1",
                DiagramWireKind.Control => "#D97706;dashed=1",
                DiagramWireKind.PowerRail => "#DC2626",
                _ => "#334155"
            };
            string edgeStyle = w.Orthogonal ? "edgeStyle=orthogonalEdgeStyle;rounded=1;" : "";
            string arrows = w.Kind == DiagramWireKind.Bidirectional ? "startArrow=classic;endArrow=classic;" : "endArrow=classic;";
            var (ex, ey) = PortAnchor(w.FromPort);
            var (nx, ny) = PortAnchor(w.ToPort);
            string portConstraints = $"exitX={ex};exitY={ey};exitDx=0;exitDy=0;entryX={nx};entryY={ny};entryDx=0;entryDy=0;";
            sb.AppendLine($"      <mxCell id=\"{cid++}\" value=\"{DrawioAttrEsc(w.Label)}\" style=\"{edgeStyle}{portConstraints}{arrows}html=0;strokeWidth=1.8;strokeColor={stroke};\" edge=\"1\" parent=\"1\" source=\"{sId}\" target=\"{tId}\"><mxGeometry relative=\"1\" as=\"geometry\"/></mxCell>");
        }

        sb.AppendLine("    </root></mxGraphModel></diagram></mxfile>");
        return sb.ToString();
    }

    private static bool IsOutputPortNode(DiagramNode n)
    {
        if (string.Equals(n.StageId, "__OUT__", StringComparison.Ordinal)) return true;
        string t = n.Title ?? "";
        return t.Contains("OUT", StringComparison.OrdinalIgnoreCase) || t.Contains("输出", StringComparison.Ordinal);
    }
}
