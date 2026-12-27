using System.Globalization;
using System.Text;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Export;

public static class DiagramExporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string XmlEscape(string? s)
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
        XmlEscape(s).Replace("\r\n", "&#xa;").Replace("\n", "&#xa;").Replace("\r", "&#xa;");

    private static string I(FormattableString fs) => FormattableString.Invariant(fs);

    private static string FmtFreq(double mhz) =>
        !double.IsFinite(mhz) ? "—"
        : mhz >= 1000.0
            ? string.Format(Inv, "{0:0.####} GHz", mhz / 1000.0)
            : mhz < 1.0
                ? string.Format(Inv, "{0:0.######} MHz", mhz)
                : string.Format(Inv, "{0:0.####} MHz", mhz);

    private static string FmtOpt(double? v) =>
        v.HasValue && double.IsFinite(v.Value) ? string.Format(Inv, "{0:+0.0;-0.0;0.0}", v.Value) : "—";

    private static string FmtOptUnit(double? v, string unit) =>
        v.HasValue && double.IsFinite(v.Value) ? string.Format(Inv, "{0:+0.0;-0.0;0.0} {1}", v.Value, unit) : "—";

    private static string Truncate(string? s, int maxLen)
    {
        if (string.IsNullOrEmpty(s) || s.Length <= maxLen) return s ?? "";
        int cut = Math.Max(1, maxLen - 1);
        if (cut < s.Length && char.IsHighSurrogate(s[cut - 1]))
            cut = Math.Max(0, cut - 1);
        return s[..cut] + "…";
    }

    private static string F1(double v) => v.ToString("0.0", Inv);
    private static string F0(double v) => v.ToString("0", Inv);

    public static string RenderBriefDiagramSvg(ChainProject project, EvaluationResult eval, string idPrefix = "")
    {
        var blocks = CascadeEngine.BuildBriefBlocks(eval);
        const double blockW = 222.0, blockH = 114.0, gap = 42.0, portW = 88.0, padX = 40.0;
        string arrowId = $"{idPrefix}arrow";
        string shadowId = $"{idPrefix}cardShadow";

        int n = Math.Max(blocks.Count, 1);
        const double totalH = 340.0, cy = 158.0;
        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;
        string inPortLabel = isTx ? "TX IN" : "RF IN";
        string outPortLabel = isTx ? "RF OUT" : "OUTPUT";
        static string FmtBanner(double? val, string unit, bool incomplete, string tag, string fmt = "+0.0;-0.0;0.0") =>
            incomplete
                ? (val.HasValue ? $"{string.Format(Inv, "{0:" + fmt + "} {1}", val.Value, unit)} ({Pick($"缺 {tag}", $"missing {tag}")})" : Pick($"未知 (缺 {tag})", $"Unknown (missing {tag})"))
                : (val.HasValue ? string.Format(Inv, "{0:" + fmt + "} {1}", val.Value, unit) : "—");
        string sfdrStr = FmtBanner(sum.SfdrDb, "dB", sum.HasIncompleteOip3Data, "OIP3", "0.0");
        string oip3Str = FmtBanner(sum.TotalOip3Dbm, "dBm", sum.HasIncompleteOip3Data, "OIP3");
        string iip3Str = FmtBanner(sum.TotalIip3Dbm, "dBm", sum.HasIncompleteOip3Data, "OIP3");
        string op1Str = FmtBanner(sum.TotalOp1dbDbm, "dBm", sum.HasIncompleteOp1dbData, "OP1dB");
        string kpiText = isTx
            ? string.Format(Inv, Pick(
                "系统指标汇总：  总增益 {0:+0.00;-0.00;0.00} dB   |   Pout {1:+0.0;-0.0;0.0} dBm   |   OIP3 {2}   |   OP1dB {3}   |   SFDR {4}   |   DC {5:0.00} W{6}",
                "System Summary:  Gain {0:+0.00;-0.00;0.00} dB   |   Pout {1:+0.0;-0.0;0.0} dBm   |   OIP3 {2}   |   OP1dB {3}   |   SFDR {4}   |   DC {5:0.00} W{6}"),
                sum.TotalGainDb, sum.OutputPowerDbm, oip3Str, op1Str, sfdrStr, sum.TotalDcPowerW,
                sum.PaePct.HasValue ? string.Format(Inv, "   |   PAE {0:0.0}%", sum.PaePct.Value) : "")
            : string.Format(Inv, Pick(
                "系统指标汇总：  总增益 {0:+0.00;-0.00;0.00} dB   |   级联 NF {1:0.00} dB   |   IIP3 {2}   |   IIP2 {3}   |   OP1dB {4}   |   SFDR {5}   |   灵敏度 {6:0.0} dBm",
                "System Summary:  Gain {0:+0.00;-0.00;0.00} dB   |   NF {1:0.00} dB   |   IIP3 {2}   |   IIP2 {3}   |   OP1dB {4}   |   SFDR {5}   |   Sensitivity {6:0.0} dBm"),
                sum.TotalGainDb, sum.TotalNfDb, iip3Str, FmtOptUnit(sum.TotalIip2Dbm, "dBm"), op1Str, sfdrStr, sum.SensitivityDbm);
        double minKpiWidth = Math.Max(1240.0, 120.0 + kpiText.Length * 9.5);
        double totalW = Math.Max(padX * 2.0 + portW * 2.0 + gap * (n + 1) + blockW * n, minKpiWidth);

        var sb = new StringBuilder(4096);
        sb.Append(string.Format(Inv,
            """
            <svg xmlns="http://www.w3.org/2000/svg" width="{0:0}" height="{1:0}" viewBox="0 0 {0:0} {1:0}">
            <defs>
              <marker id="{10}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
                <path d="M 0 1 L 10 5 L 0 9 z" fill="#475569"/>
              </marker>
              <filter id="{11}" x="-10%" y="-10%" width="120%" height="130%">
                <feDropShadow dx="0" dy="3" stdDeviation="4" flood-color="#0f172a" flood-opacity="0.08"/>
              </filter>
            </defs>
            <rect width="100%" height="100%" fill="#f8fafc"/>
            <rect x="14" y="14" width="{2:0}" height="{3:0}" rx="14" fill="#ffffff" stroke="#e2e8f0" stroke-width="1.2"/>
            <text x="38" y="48" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="18" font-weight="700" fill="#0f172a">{4} — {12}</text>
            <text x="38" y="69" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="12" fill="#64748b">{5}  |  {6} → {7}  |  BW {8:0.######} MHz  |  Pin {9:+0.0;-0.0;0.0} dBm</text>

            """,
            totalW, totalH, totalW - 28.0, totalH - 28.0,
            XmlEscape(project.Config.Name), XmlEscape(sum.ActiveStateName),
            FmtFreq(sum.EffectiveFreqMhz), FmtFreq(sum.FinalFreqMhz), sum.EffectiveBandwidthMhz, sum.EffectivePinDbm,
            arrowId, shadowId, Pick("简要原理框图", "Brief Block Diagram")));

        double x = padX;
        sb.Append(string.Format(Inv,
            """
            <rect x="{0:0.0}" y="{1:0.0}" width="{2:0.0}" height="64" rx="10" fill="#eff6ff" stroke="#3b82f6" stroke-width="1.5"/>
            <text x="{3:0.0}" y="{4:0.0}" text-anchor="middle" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="12" font-weight="700" fill="#1d4ed8">{9}</text>
            <text x="{3:0.0}" y="{5:0.0}" text-anchor="middle" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="11" fill="#334155">{6}</text>
            <text x="{3:0.0}" y="{7:0.0}" text-anchor="middle" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="10.5" fill="#64748b">{8:+0.0;-0.0;0.0} dBm</text>

            """,
            x, cy - 32.0, portW, x + portW * 0.5, cy - 12.0, cy + 6.0, FmtFreq(sum.EffectiveFreqMhz), cy + 22.0, sum.EffectivePinDbm, inPortLabel));

        double lineX1 = x + portW;
        x += portW + gap;
        sb.Append($"<line x1=\"{F1(lineX1)}\" y1=\"{F1(cy)}\" x2=\"{F1(x)}\" y2=\"{F1(cy)}\" stroke=\"#475569\" stroke-width=\"1.8\" marker-end=\"url(#{arrowId})\"/>\n");

        foreach (var b in blocks)
        {
            string stroke = b.HasWarning ? "#e11d48" : b.HasMixer ? "#2563eb" : "#cbd5e1";
            string fill = b.HasMixer ? "#f0f9ff" : "#ffffff";
            string members = Truncate(string.Join(" · ", b.StageNames), IsEnglish ? 26 : 16);
            string freqLine = Math.Abs(b.FreqInMhz - b.FreqOutMhz) > 1e-6
                ? $"{FmtFreq(b.FreqInMhz)}→{FmtFreq(b.FreqOutMhz)}"
                : FmtFreq(b.FreqOutMhz);

            sb.Append(string.Format(Inv,
                """
                <g filter="url(#{20})">
                  <rect x="{0:0.0}" y="{1:0.0}" width="{2:0.0}" height="{3:0.0}" rx="12" fill="{4}" stroke="{5}" stroke-width="1.5"/>
                </g>
                <text x="{6:0.0}" y="{7:0.0}" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="14" font-weight="700" fill="#0f172a">{8}</text>
                <text x="{9:0.0}" y="{7:0.0}" text-anchor="end" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="11" fill="#64748b">{10}</text>
                <text x="{6:0.0}" y="{11:0.0}" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="11" fill="#475569">{12}</text>
                <line x1="{6:0.0}" y1="{13:0.0}" x2="{9:0.0}" y2="{13:0.0}" stroke="#e2e8f0" stroke-width="1"/>
                <text x="{6:0.0}" y="{14:0.0}" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="12" font-weight="600" fill="#0284c7">Gain {15:+0.0;-0.0;0.0} dB</text>
                <text x="{9:0.0}" y="{14:0.0}" text-anchor="end" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="12" fill="#334155">NF {16:0.0} dB</text>
                <text x="{6:0.0}" y="{17:0.0}" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="11" fill="#64748b">{18}</text>
                <text x="{9:0.0}" y="{17:0.0}" text-anchor="end" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="11" fill="#475569">{19:+0.0;-0.0;0.0} dBm</text>

                """,
                x, cy - blockH * 0.5, blockW, blockH, fill, stroke,
                x + 14.0, cy - 30.0, XmlEscape(Truncate(b.GroupName, IsEnglish ? 18 : 10)), x + blockW - 14.0, Pick(I($"{b.StageCount} 级"), I($"{b.StageCount} stg")),
                cy - 10.0, XmlEscape(members), cy + 2.0, cy + 22.0, b.BlockGainDb, b.BlockNfDb,
                cy + 42.0, XmlEscape(freqLine), b.PoutDbm, shadowId));

            double ax1 = x + blockW;
            x += blockW + gap;
            sb.Append($"<line x1=\"{F1(ax1)}\" y1=\"{F1(cy)}\" x2=\"{F1(x)}\" y2=\"{F1(cy)}\" stroke=\"#475569\" stroke-width=\"1.8\" marker-end=\"url(#{arrowId})\"/>\n");
        }

        sb.Append(string.Format(Inv,
            """
            <rect x="{0:0.0}" y="{1:0.0}" width="{2:0.0}" height="64" rx="10" fill="#f0fdf4" stroke="#16a34a" stroke-width="1.5"/>
            <text x="{3:0.0}" y="{4:0.0}" text-anchor="middle" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="12" font-weight="700" fill="#15803d">{9}</text>
            <text x="{3:0.0}" y="{5:0.0}" text-anchor="middle" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="11" fill="#334155">{6}</text>
            <text x="{3:0.0}" y="{7:0.0}" text-anchor="middle" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="10.5" fill="#64748b">{8:+0.0;-0.0;0.0} dBm</text>

            """,
            x, cy - 32.0, portW, x + portW * 0.5, cy - 12.0, cy + 6.0, FmtFreq(sum.FinalFreqMhz), cy + 22.0, sum.OutputPowerDbm, outPortLabel));

        double kpiY = totalH - 68.0;
        sb.Append(string.Format(Inv,
            """
            <rect x="38" y="{0:0.0}" width="{1:0.0}" height="38" rx="9" fill="#f1f5f9" stroke="#e2e8f0" stroke-width="1"/>
            <text x="56" y="{2:0.0}" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="12" font-weight="600" fill="#0f172a">{3}</text>
            </svg>
            """,
            kpiY, totalW - 76.0, kpiY + 23.0, XmlEscape(kpiText)));

        return sb.ToString();
    }

    internal static string BuildPrecisionTraceGlyph24Svg(
        StageKind kind, FilterType filterType, SplitterType splitterType, SwitchType switchType,
        AttenuatorType attenuatorType, int sfbBranches, int sfbActive,
        double cx, double cy, double boxSize)
    {
        double s = boxSize / 24.0;
        double ox = cx - boxSize * 0.5;
        double oy = cy - boxSize * 0.5;
        var body = new StringBuilder();
        switch (kind)
        {
            case StageKind.Amplifier:
                body.Append("<path d=\"M4.2 4.2L20.4 12L4.2 19.8Z\" fill=\"#006FE6\" fill-opacity=\"0.14\" stroke=\"#006FE6\" stroke-width=\"1.9\"/>");
                body.Append("<path d=\"M4.2 4.2V19.8\" stroke=\"#006FE6\" stroke-width=\"2.35\"/>");
                break;
            case StageKind.Filter:
                string fFill = filterType switch
                {
                    FilterType.LowPass => "M3.5 7H10C13.5 7 13 18.5 16.5 18.5H3.5Z",
                    FilterType.HighPass => "M20.5 7H14C10.5 7 11 18.5 7.5 18.5H20.5Z",
                    FilterType.BandStop => "M3.5 7H6.8C9.6 7 9.6 18.5 12 18.5C14.4 18.5 14.4 7 17.2 7H20.5V18.5H3.5Z",
                    _ => "M5.5 18.5C8.5 18.5 8 7 10.5 7H13.5C16 7 15.5 18.5 18.5 18.5Z"
                };
                string fTrace = filterType switch
                {
                    FilterType.LowPass => "M3.5 7H10C13.5 7 13 18.5 16.5 18.5H20.5",
                    FilterType.HighPass => "M20.5 7H14C10.5 7 11 18.5 7.5 18.5H3.5",
                    FilterType.BandStop => "M3.5 7H6.8C9.6 7 9.6 18.5 12 18.5C14.4 18.5 14.4 7 17.2 7H20.5",
                    _ => "M3.5 18.5H5.5C8.5 18.5 8 7 10.5 7H13.5C16 7 15.5 18.5 18.5 18.5H20.5"
                };
                body.Append($"<path d=\"{fFill}\" fill=\"#00867B\" fill-opacity=\"0.14\" stroke=\"none\"/>");
                body.Append("<path d=\"M3.5 18.5H20.5\" stroke=\"#94A3B8\" stroke-width=\"1.3\"/>");
                body.Append($"<path d=\"{fTrace}\" stroke=\"#00867B\" stroke-width=\"1.95\"/>");
                break;
            case StageKind.SwitchFilterBank:
                bool allOff = sfbBranches <= 0 || sfbActive < 0;
                int n = Math.Clamp(sfbBranches <= 0 ? 3 : sfbBranches, 1, 5);
                int actSlot = allOff ? -1 : Math.Clamp(sfbActive, 0, n - 1);
                double[] ys = n switch
                {
                    1 => [12.0],
                    2 => [7.6, 16.4],
                    3 => [5.4, 12.0, 18.6],
                    4 => [4.2, 9.4, 14.6, 19.8],
                    _ => [3.6, 7.8, 12.0, 16.2, 20.4]
                };
                double pillH = n switch
                {
                    1 => 5.4,
                    2 => 4.4,
                    3 => 3.8,
                    4 => 3.1,
                    _ => 2.5
                };
                double rx = pillH * 0.5;
                string actSw = n >= 4 ? "1.6" : "1.85";
                string dimSw = n >= 4 ? "1.15" : "1.35";

                for (int b = 0; b < n; b++)
                {
                    if (b == actSlot) continue;
                    body.AppendFormat(Inv,
                        "<rect x=\"7.8\" y=\"{0:0.##}\" width=\"8.4\" height=\"{1:0.##}\" rx=\"{2:0.##}\" stroke=\"#94A3B8\" stroke-width=\"{3}\"/>",
                        ys[b] - rx, pillH, rx, dimSw);
                }
                if (actSlot >= 0)
                {
                    double ay = ys[actSlot];
                    body.AppendFormat(Inv,
                        "<path d=\"M3.6 12L7.8 {0:0.##}M16.2 {0:0.##}L20.4 12\" stroke=\"#00867B\" stroke-width=\"{1}\"/>",
                        ay, actSw);
                    body.AppendFormat(Inv,
                        "<rect x=\"7.8\" y=\"{0:0.##}\" width=\"8.4\" height=\"{1:0.##}\" rx=\"{2:0.##}\" fill=\"#00867B\" fill-opacity=\"0.14\" stroke=\"#00867B\" stroke-width=\"{3}\"/>",
                        ay - rx, pillH, rx, actSw);
                }
                string poleCol = allOff ? "#D6332A" : "#243242";
                string poleR = allOff ? "1.8" : "1.65";
                body.Append($"<circle cx=\"3.6\" cy=\"12\" r=\"{poleR}\" fill=\"{poleCol}\" stroke=\"none\"/>");
                body.Append($"<circle cx=\"20.4\" cy=\"12\" r=\"{poleR}\" fill=\"{poleCol}\" stroke=\"none\"/>");
                break;
            case StageKind.Mixer:
                body.Append("<circle cx=\"12\" cy=\"12\" r=\"7.8\" fill=\"#8B3FD8\" fill-opacity=\"0.12\" stroke=\"#8B3FD8\" stroke-width=\"1.85\"/>");
                body.Append("<path d=\"M8.4 8.4L15.6 15.6M15.6 8.4L8.4 15.6\" stroke=\"#8B3FD8\" stroke-width=\"2\"/>");
                break;
            case StageKind.Attenuator:
                if (attenuatorType.IsTunable())
                {
                    body.Append("<path d=\"M4 15.2L6.1 11L10 19.4L14 11L17.9 19.4L20 15.2\" stroke=\"#C06B00\" stroke-width=\"1.9\"/>");
                    body.Append("<path data-dsa-arrow=\"1\" d=\"M9.2 8.4L16.8 2.4M12.4 2.4H16.8V6.8\" stroke=\"#C06B00\" stroke-width=\"1.75\"/>");
                }
                else
                {
                    body.Append("<path d=\"M4 12L6.1 7.2L10 16.8L14 7.2L17.9 16.8L20 12\" stroke=\"#C06B00\" stroke-width=\"1.95\"/>");
                }
                break;
            case StageKind.Equalizer:
                body.Append("<path d=\"M3.5 15.5H6L18 8H20.5V18.5H3.5Z\" fill=\"#00867B\" fill-opacity=\"0.14\" stroke=\"none\"/>");
                body.Append("<path d=\"M3.5 18.5H20.5\" stroke=\"#94A3B8\" stroke-width=\"1.3\"/>");
                body.Append("<path d=\"M3.5 15.5H6L18 8H20.5\" stroke=\"#00867B\" stroke-width=\"2\"/>");
                break;
            case StageKind.Switch:
                if (switchType == SwitchType.Spst)
                {
                    body.Append("<path d=\"M4.8 12L16.6 6.8\" stroke=\"#0284C7\" stroke-width=\"1.95\"/>");
                    body.Append("<circle cx=\"4.8\" cy=\"12\" r=\"1.95\" fill=\"#243242\" stroke=\"none\"/><circle cx=\"19.2\" cy=\"12\" r=\"1.85\" fill=\"#243242\" stroke=\"none\"/>");
                }
                else
                {
                    (double X, double Y)[] contacts = switchType switch
                    {
                        SwitchType.Sp4t => [(16.6, 4.2), (19.0, 9.2), (19.0, 14.8), (16.6, 19.8)],
                        SwitchType.Sp6t => [(16.0, 3.6), (18.0, 6.6), (19.2, 10.2), (19.2, 13.8), (18.0, 17.4), (16.0, 20.4)],
                        _ => [(18.6, 6.5), (18.6, 17.5)]
                    };
                    double cr = switchType == SwitchType.Sp6t ? 1.25 : switchType == SwitchType.Sp4t ? 1.5 : 1.85;
                    body.AppendFormat(Inv, "<path d=\"M4.8 12L{0:0.0} {1:0.0}\" stroke=\"#0284C7\" stroke-width=\"1.95\"/>", contacts[0].X, contacts[0].Y);
                    body.Append("<circle cx=\"4.8\" cy=\"12\" r=\"1.95\" fill=\"#243242\" stroke=\"none\"/>");
                    for (int i = 0; i < contacts.Length; i++)
                        body.AppendFormat(Inv, "<circle cx=\"{0:0.0}\" cy=\"{1:0.0}\" r=\"{2:0.##}\" fill=\"{3}\" stroke=\"none\"/>",
                            contacts[i].X, contacts[i].Y, cr, i == 0 ? "#243242" : "#CBD5E1");
                }
                break;
            case StageKind.Splitter:
                string swWidth = splitterType == SplitterType.Way8 ? "1.55" : splitterType == SplitterType.Way4 ? "1.75" : "1.95";
                string spPath = splitterType switch
                {
                    SplitterType.Way3 => "M5 12H20.5M5 12C10 12 10.5 5.5 15.5 5.5H20.5M5 12C10 12 10.5 18.5 15.5 18.5H20.5",
                    SplitterType.Way4 => "M5 12C10 12 10.5 4.5 15.5 4.5H20.5M5 12C10 12 10.5 9.5 15.5 9.5H20.5M5 12C10 12 10.5 14.5 15.5 14.5H20.5M5 12C10 12 10.5 19.5 15.5 19.5H20.5",
                    SplitterType.Way8 => "M5 12H20.5M5 12C10 12 10.5 4 15.5 4H20.5M5 12C10 12 10.5 8 15.5 8H20.5M5 12C10 12 10.5 16 15.5 16H20.5M5 12C10 12 10.5 20 15.5 20H20.5",
                    _ => "M5 12C10 12 10.5 6.5 15.5 6.5H20.5M5 12C10 12 10.5 17.5 15.5 17.5H20.5"
                };
                body.Append($"<path d=\"{spPath}\" stroke=\"#0284C7\" stroke-width=\"{swWidth}\"/>");
                body.Append("<circle cx=\"5\" cy=\"12\" r=\"2\" fill=\"#0284C7\" stroke=\"none\"/>");
                break;
            case StageKind.Coupler:
                body.Append("<path d=\"M3.5 7.5H20.5\" stroke=\"#243242\" stroke-width=\"1.65\"/>");
                body.Append("<path d=\"M17.5 14V16.8M15 16.8H20M16.3 19.2H18.7\" stroke=\"#243242\" stroke-width=\"1.45\"/>");
                body.Append("<path d=\"M4.6 18.5L8 14H17.5\" stroke=\"#0284C7\" stroke-width=\"1.95\"/>");
                body.Append("<circle cx=\"4.6\" cy=\"18.5\" r=\"1.85\" fill=\"#0284C7\" stroke=\"none\"/>");
                break;
            case StageKind.Limiter:
                body.Append("<path d=\"M3.5 7H20.5M3.5 17H20.5\" stroke=\"#94A3B8\" stroke-width=\"1.4\" stroke-dasharray=\"1.2 3\"/>");
                body.Append("<path d=\"M3.5 12Q5 7 7 7H9.2C11.1 7 12.9 17 14.8 17H17Q19 17 20.5 12\" stroke=\"#D6332A\" stroke-width=\"2\"/>");
                break;
            case StageKind.Cable:
                body.Append("<path d=\"M6.4 6.8H17.2C19 6.8 20 9.1 20 12C20 14.9 19 17.2 17.2 17.2H6.4\" fill=\"#0284C7\" fill-opacity=\"0.08\" stroke=\"#243242\" stroke-width=\"1.6\"/>");
                body.Append("<ellipse cx=\"6.4\" cy=\"12\" rx=\"2.7\" ry=\"5.2\" fill=\"#FFFFFF\" stroke=\"#243242\" stroke-width=\"1.6\"/>");
                body.Append("<circle cx=\"6.4\" cy=\"12\" r=\"1.6\" fill=\"#0284C7\" stroke=\"none\"/>");
                break;
        }
        return string.Format(Inv,
            "<g transform=\"translate({0:0.0} {1:0.0}) scale({2:0.###})\" fill=\"none\" stroke-linecap=\"round\" stroke-linejoin=\"round\">{3}</g>",
            ox, oy, s, body);
    }

    private static string SvgRfSymbol(StageKind kind, FilterType filterType, SplitterType splitterType, SwitchType switchType, AttenuatorType attenuatorType, int sfbBranches, int sfbActive, double cx, double cy, string? loLabel, string? sfbLabel, string arrowId = "arrow")
    {
        if (kind == StageKind.Amplifier)
        {
            return string.Format(Inv,
                "<polygon points=\"{0:0.0},{1:0.0} {2:0.0},{3:0.0} {0:0.0},{4:0.0}\" fill=\"#EFF6FF\" stroke=\"#006FE6\" stroke-width=\"2\" stroke-linejoin=\"round\"/>\n" +
                "<line x1=\"{0:0.0}\" y1=\"{1:0.0}\" x2=\"{0:0.0}\" y2=\"{4:0.0}\" stroke=\"#006FE6\" stroke-width=\"2.6\" stroke-linecap=\"round\"/>",
                cx - 22.0, cy - 18.5, cx + 23.0, cy, cy + 18.5);
        }
        if (kind == StageKind.Mixer)
        {
            const double r = 19.0, d = 9.5;
            string mixSvg = string.Format(Inv,
                "<circle cx=\"{0:0.0}\" cy=\"{1:0.0}\" r=\"{2:0.0}\" fill=\"#F5F3FF\" stroke=\"#8B3FD8\" stroke-width=\"2\"/>\n" +
                "<line x1=\"{3:0.0}\" y1=\"{4:0.0}\" x2=\"{5:0.0}\" y2=\"{6:0.0}\" stroke=\"#8B3FD8\" stroke-width=\"2\" stroke-linecap=\"round\"/>\n" +
                "<line x1=\"{3:0.0}\" y1=\"{6:0.0}\" x2=\"{5:0.0}\" y2=\"{4:0.0}\" stroke=\"#8B3FD8\" stroke-width=\"2\" stroke-linecap=\"round\"/>",
                cx, cy, r, cx - d, cy - d, cx + d, cy + d);
            if (loLabel != null)
            {
                mixSvg += string.Format(Inv,
                    "\n<line x1=\"{0:0.0}\" y1=\"{1:0.0}\" x2=\"{0:0.0}\" y2=\"{2:0.0}\" stroke=\"#8B3FD8\" stroke-width=\"1.6\" marker-end=\"url(#{5})\"/>\n" +
                    "<text x=\"{0:0.0}\" y=\"{3:0.0}\" text-anchor=\"middle\" font-family=\"Microsoft YaHei, Segoe UI, sans-serif\" font-size=\"10\" font-weight=\"600\" fill=\"#8B3FD8\">LO {4}</text>",
                    cx, cy + r + 25.0, cy + r + 1.0, cy + r + 37.0, XmlEscape(loLabel), arrowId);
            }
            return mixSvg;
        }

        string frameFill = kind == StageKind.Limiter ? "#FEF2F2" : "#FFFFFF";
        string frameStroke = kind == StageKind.Limiter ? "#D6332A" : "#64748B";
        string frameSvg = string.Format(Inv,
            "<rect x=\"{0:0.0}\" y=\"{1:0.0}\" width=\"52\" height=\"38\" rx=\"7\" fill=\"{2}\" stroke=\"{3}\" stroke-width=\"1.5\"/>\n",
            cx - 26.0, cy - 19.0, frameFill, frameStroke);
        string glyph = frameSvg + BuildPrecisionTraceGlyph24Svg(kind, filterType, splitterType, switchType, attenuatorType, sfbBranches, sfbActive, cx, cy, 30.0);
        if (kind == StageKind.SwitchFilterBank && !string.IsNullOrEmpty(sfbLabel))
        {
            bool allOff = sfbBranches <= 0 || sfbActive < 0;
            glyph += string.Format(Inv,
                "\n<text x=\"{0:0.0}\" y=\"{1:0.0}\" text-anchor=\"middle\" font-family=\"Microsoft YaHei, Segoe UI, sans-serif\" font-size=\"9.5\" font-weight=\"600\" fill=\"{2}\">{3}</text>",
                cx, cy + 30.0, allOff ? "#D6332A" : "#00867B", XmlEscape(sfbLabel));
        }
        return glyph;
    }

    public static string RenderDetailedDiagramSvg(ChainProject project, EvaluationResult eval, string idPrefix = "")
    {
        string arrowId = $"{idPrefix}arrow";
        int n = eval.Stages.Count;
        if (n == 0)
        {
            bool emptyTx = eval.Summary.Direction == ChainDirection.Transmit;
            return $"""
                <svg xmlns="http://www.w3.org/2000/svg" width="840" height="240" viewBox="0 0 840 240">
                <defs>
                  <marker id="{arrowId}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="6.5" markerHeight="6.5" orient="auto-start-reverse">
                    <path d="M 0 1 L 10 5 L 0 9 z" fill="#475569"/>
                  </marker>
                </defs>
                <rect width="100%" height="100%" fill="#f8fafc"/>
                <rect x="14" y="14" width="812" height="212" rx="14" fill="#ffffff" stroke="#e2e8f0" stroke-width="1.2"/>
                <text x="36" y="46" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="18" font-weight="700" fill="#0f172a">{XmlEscape(project.Config.Name)} — {Pick("详细工程原理框图", "Detailed Engineering Block Diagram")}</text>
                <text x="36" y="67" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="12" fill="#64748b">{Pick("当前链路暂无器件（0 级直通）", "No stages in current chain (0-stage thru)")}</text>
                <rect x="64" y="106" width="88" height="48" rx="8" fill="#eff6ff" stroke="#3b82f6" stroke-width="1.4"/>
                <text x="108" y="135" text-anchor="middle" font-family="Segoe UI, sans-serif" font-size="12" font-weight="700" fill="#1d4ed8">{(emptyTx ? "TX IN" : "RF IN")}</text>
                <line x1="152" y1="130" x2="684" y2="130" stroke="#94a3b8" stroke-width="1.6" stroke-dasharray="6,4" marker-end="url(#{arrowId})"/>
                <text x="418" y="120" text-anchor="middle" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="12" fill="#64748b">{Pick("0 级空链路（请添加射频器件）", "Empty 0-stage chain (add RF stages)")}</text>
                <rect x="688" y="106" width="88" height="48" rx="8" fill="#f0fdf4" stroke="#16a34a" stroke-width="1.4"/>
                <text x="732" y="135" text-anchor="middle" font-family="Segoe UI, sans-serif" font-size="12" font-weight="700" fill="#15803d">{(emptyTx ? "RF OUT" : "OUT")}</text>
                </svg>
                """;
        }

        int maxPerRow = n <= 8 ? n : 7;
        int rowCount = (n + maxPerRow - 1) / maxPerRow;
        const double colW = 154.0, padX = 56.0, startX = padX + 78.0, rowPitch = 294.0;
        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;
        static string FmtDet(double? val, string unit, bool incomplete, string tag, string fmt = "+0.0;-0.0;0.0") =>
            incomplete
                ? (val.HasValue ? $"{string.Format(Inv, "{0:" + fmt + "} {1}", val.Value, unit)} ({Pick($"缺 {tag}", $"missing {tag}")})" : Pick($"未知 (缺 {tag})", $"Unknown (missing {tag})"))
                : (val.HasValue ? string.Format(Inv, "{0:" + fmt + "} {1}", val.Value, unit) : "—");
        string detSfdr = FmtDet(sum.SfdrDb, "dB", sum.HasIncompleteOip3Data, "OIP3", "0.0");
        string detOip3 = FmtDet(sum.TotalOip3Dbm, "dBm", sum.HasIncompleteOip3Data, "OIP3");
        string detIip3 = FmtDet(sum.TotalIip3Dbm, "dBm", sum.HasIncompleteOip3Data, "OIP3");
        string detOp1 = FmtDet(sum.TotalOp1dbDbm, "dBm", sum.HasIncompleteOp1dbData, "OP1dB");
        string detKpi = isTx
            ? string.Format(Inv, Pick(
                "级联结果：Gain {0:+0.00;-0.00;0.00} dB  |  Pout {1:+0.0;-0.0;0.0} dBm  |  OIP3 {2}  |  OP1dB {3}  |  SFDR {4}  |  DC {5:0.00} W{6}",
                "Cascade Result: Gain {0:+0.00;-0.00;0.00} dB  |  Pout {1:+0.0;-0.0;0.0} dBm  |  OIP3 {2}  |  OP1dB {3}  |  SFDR {4}  |  DC {5:0.00} W{6}"),
                sum.TotalGainDb, sum.OutputPowerDbm, detOip3, detOp1, detSfdr, sum.TotalDcPowerW,
                sum.PaePct.HasValue ? string.Format(Inv, "  |  PAE {0:0.0}%", sum.PaePct.Value) : "")
            : string.Format(Inv, Pick(
                "级联结果：Gain {0:+0.00;-0.00;0.00} dB  |  NF {1:0.00} dB  |  IIP3 {2}  |  IIP2 {3}  |  OP1dB {4}  |  SNR {5:0.0} dB  |  SFDR {6}",
                "Cascade Result: Gain {0:+0.00;-0.00;0.00} dB  |  NF {1:0.00} dB  |  IIP3 {2}  |  IIP2 {3}  |  OP1dB {4}  |  SNR {5:0.0} dB  |  SFDR {6}"),
                sum.TotalGainDb, sum.TotalNfDb, detIip3, FmtOptUnit(sum.TotalIip2Dbm, "dBm"), detOp1, sum.SnrOutDb, detSfdr);
        double minDetKpiW = Math.Max(1140.0, 120.0 + detKpi.Length * 8.5);
        double totalW = Math.Max(startX + colW * maxPerRow + 136.0, minDetKpiW);
        double totalH = 154.0 + rowCount * rowPitch;

        var sb = new StringBuilder(8192);
        sb.Append(string.Format(Inv,
            """
            <svg xmlns="http://www.w3.org/2000/svg" width="{0:0}" height="{1:0}" viewBox="0 0 {0:0} {1:0}">
            <defs>
              <marker id="{10}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="6.5" markerHeight="6.5" orient="auto-start-reverse">
                <path d="M 0 1 L 10 5 L 0 9 z" fill="#475569"/>
              </marker>
            </defs>
            <rect width="100%" height="100%" fill="#f8fafc"/>
            <rect x="14" y="14" width="{2:0}" height="{3:0}" rx="14" fill="#ffffff" stroke="#e2e8f0" stroke-width="1.2"/>
            <text x="36" y="46" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="18" font-weight="700" fill="#0f172a">{4} — {11}</text>
            <text x="36" y="67" font-family="Microsoft YaHei, Segoe UI, sans-serif" font-size="12" fill="#64748b">{5}  |  {6} → {7}  |  BW {8:0.######} MHz  |  Pin {9:+0.0;-0.0;0.0} dBm</text>

            """,
            totalW, totalH, totalW - 28.0, totalH - 28.0,
            XmlEscape(project.Config.Name), XmlEscape(sum.ActiveStateName),
            FmtFreq(sum.EffectiveFreqMhz), FmtFreq(sum.FinalFreqMhz), sum.EffectiveBandwidthMhz, sum.EffectivePinDbm, arrowId,
            Pick("详细工程原理框图", "Detailed Engineering Block Diagram")));

        for (int row = 0; row < rowCount; row++)
        {
            int rowStart = row * maxPerRow;
            int rowEnd = Math.Min((row + 1) * maxPerRow, n);
            double rowTop = 92.0 + row * rowPitch;
            double symCy = rowTop + 92.0;

            int gIdx = rowStart;
            while (gIdx < rowEnd)
            {
                string gName = eval.Stages[gIdx].Group;
                int gStart = gIdx;
                while (gIdx < rowEnd && eval.Stages[gIdx].Group == gName) gIdx++;
                int localStart = gStart - rowStart;
                int localEnd = gIdx - rowStart;
                double gx1 = startX + localStart * colW - 8.0;
                double gx2 = startX + localEnd * colW - 18.0;
                double gw = Math.Max(gx2 - gx1, 110.0);
                sb.Append(string.Format(Inv,
                    "<rect x=\"{0:0.0}\" y=\"{1:0.0}\" width=\"{2:0.0}\" height=\"262\" rx=\"10\" fill=\"#f8fafc\" stroke=\"#cbd5e1\" stroke-width=\"1.1\" stroke-dasharray=\"5,4\"/>\n" +
                    "<text x=\"{3:0.0}\" y=\"{4:0.0}\" text-anchor=\"middle\" font-family=\"Microsoft YaHei, Segoe UI, sans-serif\" font-size=\"11.5\" font-weight=\"700\" fill=\"#475569\">{5}</text>\n",
                    gx1, rowTop, gw, gx1 + gw * 0.5, rowTop + 18.0, XmlEscape(string.IsNullOrEmpty(gName) ? Pick("未分组", "Ungrouped") : gName)));
            }

            if (row == 0)
            {
                sb.Append(string.Format(Inv,
                    "<rect x=\"34\" y=\"{0:0.0}\" width=\"66\" height=\"44\" rx=\"8\" fill=\"#eff6ff\" stroke=\"#3b82f6\" stroke-width=\"1.4\"/>\n" +
                    "<text x=\"67\" y=\"{1:0.0}\" text-anchor=\"middle\" font-family=\"Segoe UI, sans-serif\" font-size=\"11\" font-weight=\"700\" fill=\"#1d4ed8\">{4}</text>\n" +
                    "<text x=\"67\" y=\"{2:0.0}\" text-anchor=\"middle\" font-family=\"Segoe UI, sans-serif\" font-size=\"10\" fill=\"#475569\">{3:+0.0;-0.0;0.0}dBm</text>\n",
                    symCy - 22.0, symCy - 4.0, symCy + 12.0, sum.EffectivePinDbm, isTx ? "TX IN" : "RF IN"));
            }
            else
            {
                sb.Append(string.Format(Inv,
                    "<rect x=\"34\" y=\"{0:0.0}\" width=\"66\" height=\"36\" rx=\"18\" fill=\"#f1f5f9\" stroke=\"#94a3b8\" stroke-width=\"1.2\"/>\n" +
                    "<text x=\"67\" y=\"{1:0.0}\" text-anchor=\"middle\" font-family=\"Microsoft YaHei, Segoe UI, sans-serif\" font-size=\"10\" font-weight=\"600\" fill=\"#475569\">{2}</text>\n",
                    symCy - 18.0, symCy + 4.0, Pick(I($"接 S{rowStart}"), I($"From S{rowStart}"))));
            }

            double prevX = 100.0;
            for (int localI = 0, i = rowStart; i < rowEnd; localI++, i++)
            {
                var s = eval.Stages[i];
                double cx = startX + localI * colW + 64.0;
                double leftPin = s.Kind switch
                {
                    StageKind.Amplifier => cx - 22.0,
                    StageKind.Mixer => cx - 19.0,
                    _ => cx - 26.0
                };
                double rightPin = s.Kind switch
                {
                    StageKind.Amplifier => cx + 23.0,
                    StageKind.Mixer => cx + 19.0,
                    _ => cx + 26.0
                };

                string titleShort = Truncate($"S{s.Index} {s.Name}", IsEnglish ? 20 : 14);
                string pnShort = Truncate(s.Bypassed ? $"{s.PartNumber} [BYP]" : s.PartNumber, 18);
                sb.Append($"<line x1=\"{F1(prevX)}\" y1=\"{F1(symCy)}\" x2=\"{F1(leftPin)}\" y2=\"{F1(symCy)}\" stroke=\"#475569\" stroke-width=\"1.6\" marker-end=\"url(#{arrowId})\"/>\n");
                sb.Append(string.Format(Inv,
                    "<text x=\"{0:0.0}\" y=\"{1:0.0}\" text-anchor=\"middle\" font-family=\"Microsoft YaHei, Segoe UI, sans-serif\" font-size=\"11.5\" font-weight=\"700\" fill=\"{6}\">{2}</text>\n" +
                    "<text x=\"{0:0.0}\" y=\"{3:0.0}\" text-anchor=\"middle\" font-family=\"Segoe UI, sans-serif\" font-size=\"10\" fill=\"#64748b\">{4}</text>\n",
                    cx, rowTop + 42.0, XmlEscape(titleShort), rowTop + 58.0, XmlEscape(pnShort), "", s.Bypassed ? "#94a3b8" : "#0f172a"));

                string? loStr = (!s.Bypassed && i < project.Stages.Count && project.Stages[i].Mixer != null)
                    ? FmtFreq(s.EffectiveLoFreqMhz ?? project.Stages[i].Mixer!.LoFreqMhz)
                    : null;
                string? sfbLabel = s.Kind == StageKind.SwitchFilterBank
                    ? (s.SfbAllDisabled ? Pick("无启用通道", "No Active Ch") : $"{s.ActiveSfbChannelName} {s.ActiveSfbChannelRange}")
                    : null;
                int sfbVisualActive = (s.Kind == StageKind.SwitchFilterBank && !s.SfbAllDisabled && i < project.Stages.Count)
                    ? (project.Stages[i].FilterBank ?? FilterBankSpec.DefaultBroadband4Band())
                        .GetVisualSlotIndex(s.ActiveSfbChannelIndex, Math.Max(s.SfbEnabledChannels, 1))
                    : -1;
                if (s.Bypassed) sb.Append("<g opacity=\"0.5\">");
                sb.Append(SvgRfSymbol(s.Kind, s.EffectiveFilterType, s.EffectiveSplitterType, s.EffectiveSwitchType, s.EffectiveAttenuatorType, s.SfbEnabledChannels, sfbVisualActive, cx, symCy, loStr, sfbLabel, arrowId));
                if (s.Bypassed) sb.Append("</g>");
                sb.Append('\n');

                double py = symCy + 74.0;
                var stVis = ResolveStageVisualStatus(s);
                string boxFill = stVis.Fill;
                string boxStroke = stVis.Stroke;
                string boxDash = s.Bypassed ? " stroke-dasharray=\"4 3\"" : "";
                string gainStr = s.Bypassed ? "G: BYPASS" : string.Format(Inv, "G: {0:+0.0;-0.0;0.0} dB", s.StageGainDb);
                string titleXml = string.IsNullOrEmpty(stVis.Tooltip) ? "" : $"<title>{XmlEscape(stVis.Tooltip)}</title>";
                sb.Append(string.Format(Inv,
                    """
                    <g>{19}<rect x="{0:0.0}" y="{1:0.0}" width="126" height="80" rx="7" fill="{14}" stroke="{15}" stroke-width="{20}"{16}/>
                    <text x="{2:0.0}" y="{3:0.0}" font-family="Segoe UI, sans-serif" font-size="10.5" fill="{17}" font-weight="600">{4}</text>
                    <text x="{2:0.0}" y="{5:0.0}" font-family="Segoe UI, sans-serif" font-size="10.5" fill="#334155">NF: {6:0.00} dB</text>
                    <text x="{2:0.0}" y="{7:0.0}" font-family="Segoe UI, sans-serif" font-size="10" fill="#475569">OIP3: {8} / P1: {9}</text>
                    <text x="{2:0.0}" y="{10:0.0}" font-family="Segoe UI, sans-serif" font-size="10" fill="{18}" font-weight="600">Pout: {11:+0.0;-0.0;0.0} dBm</text>
                    <text x="{2:0.0}" y="{12:0.0}" font-family="Segoe UI, sans-serif" font-size="9.5" fill="#64748b">{13}</text></g>

                    """,
                    cx - 63.0, py, cx - 55.0, py + 15.0, gainStr,
                    py + 30.0, s.StageNfDb, py + 45.0, FmtOpt(s.StageOip3Dbm), FmtOpt(s.StageOp1dbDbm),
                    py + 60.0, s.PoutDbm, py + 73.0, FmtFreq(s.FreqOutMhz),
                    boxFill, boxStroke, boxDash, s.Bypassed ? "#64748b" : "#0284c7",
                    stVis.PoutColor, titleXml, stVis.IsAlert ? "1.8" : "1.2"));

                prevX = rightPin;
            }

            double lastGroupRight = startX + (rowEnd - rowStart) * colW - 18.0;
            double outX = Math.Max(prevX + 34.0, lastGroupRight + 26.0);
            if (row + 1 < rowCount)
            {
                sb.Append(string.Format(Inv,
                    "<line x1=\"{0:0.0}\" y1=\"{1:0.0}\" x2=\"{2:0.0}\" y2=\"{1:0.0}\" stroke=\"#475569\" stroke-width=\"1.6\" marker-end=\"url(#{7})\"/>\n" +
                    "<rect x=\"{2:0.0}\" y=\"{3:0.0}\" width=\"66\" height=\"36\" rx=\"18\" fill=\"#f1f5f9\" stroke=\"#94a3b8\" stroke-width=\"1.2\"/>\n" +
                    "<text x=\"{4:0.0}\" y=\"{5:0.0}\" text-anchor=\"middle\" font-family=\"Microsoft YaHei, Segoe UI, sans-serif\" font-size=\"10\" font-weight=\"600\" fill=\"#475569\">{6}</text>\n",
                    prevX, symCy, outX, symCy - 18.0, outX + 33.0, symCy + 4.0, Pick(I($"至 S{rowEnd + 1}"), I($"To S{rowEnd + 1}")), arrowId));
            }
            else
            {
                sb.Append(string.Format(Inv,
                    "<line x1=\"{0:0.0}\" y1=\"{1:0.0}\" x2=\"{2:0.0}\" y2=\"{1:0.0}\" stroke=\"#475569\" stroke-width=\"1.6\" marker-end=\"url(#{9})\"/>\n" +
                    "<rect x=\"{2:0.0}\" y=\"{3:0.0}\" width=\"68\" height=\"44\" rx=\"8\" fill=\"#f0fdf4\" stroke=\"#16a34a\" stroke-width=\"1.4\"/>\n" +
                    "<text x=\"{4:0.0}\" y=\"{5:0.0}\" text-anchor=\"middle\" font-family=\"Segoe UI, sans-serif\" font-size=\"11\" font-weight=\"700\" fill=\"#15803d\">{8}</text>\n" +
                    "<text x=\"{4:0.0}\" y=\"{6:0.0}\" text-anchor=\"middle\" font-family=\"Segoe UI, sans-serif\" font-size=\"10\" fill=\"#475569\">{7:+0.0;-0.0;0.0}dBm</text>\n",
                    prevX, symCy, outX, symCy - 22.0, outX + 34.0, symCy - 4.0, symCy + 12.0, sum.OutputPowerDbm, isTx ? "RF OUT" : "OUT", arrowId));
            }
        }

        double kpiY = totalH - 56.0;
        sb.Append(string.Format(Inv,
            "<rect x=\"36\" y=\"{0:0.0}\" width=\"{1:0.0}\" height=\"34\" rx=\"8\" fill=\"#f1f5f9\" stroke=\"#e2e8f0\" stroke-width=\"1\"/>\n" +
            "<text x=\"52\" y=\"{2:0.0}\" font-family=\"Microsoft YaHei, Segoe UI, sans-serif\" font-size=\"11.5\" font-weight=\"600\" fill=\"#0f172a\">{3}</text>\n</svg>",
            kpiY, totalW - 72.0, kpiY + 21.0, XmlEscape(detKpi)));

        return sb.ToString();
    }

    private static (string Fill, string Stroke, string PoutColor, string ShortTag, string Tooltip, bool IsAlert) ResolveStageVisualStatus(StageResult s)
    {
        if (s.Bypassed)
            return ("#f1f5f9", "#94a3b8", "#64748b", " [BYP]", "", false);
        if (!string.IsNullOrWhiteSpace(s.ArchitectureWarning))
            return ("#fef2f2", "#dc2626", "#dc2626", Pick(" [不可行]", " [ARCH]"), s.ArchitectureWarning!, true);
        if (s.SfbAllDisabled)
            return ("#fef2f2", "#dc2626", "#dc2626", Pick(" [无通道]", " [No Ch]"), s.StatusReason ?? "", true);
        if (s.Status == LevelStatus.Overloaded)
            return ("#fef2f2", "#dc2626", "#dc2626", Pick(" [过载]", " [OVLD]"), s.StatusReason ?? "", true);
        if (s.LimiterClamped)
            return ("#fffbeb", "#d97706", "#b45309", Pick(" [限幅]", " [CLAMP]"), s.StatusReason ?? Pick("限幅钳位", "Limiter clamped"), true);
        if (s.Status == LevelStatus.NearCompression)
            return ("#fffbeb", "#d97706", "#b45309", Pick(" [临近压缩]", " [COMP]"), s.StatusReason ?? "", true);
        return ("#ffffff", "#e2e8f0", "#0f172a", "", "", false);
    }

    public static string RenderDrawioXml(ChainProject project, EvaluationResult eval, bool detailed)
    {
        var cells = new StringBuilder(4096);
        int cellId = 2;
        int NextId() => cellId++;
        double pageW, pageH;
        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;
        string inPortTitle = isTx ? "TX IN" : "RF IN";
        string outPortTitle = isTx ? "RF OUT" : "OUTPUT";

        if (!detailed)
        {
            var blocks = CascadeEngine.BuildBriefBlocks(eval);
            int inId = NextId();
            string inLbl = DrawioAttrEsc(I($"{inPortTitle}\n{FmtFreq(sum.EffectiveFreqMhz)}\n{sum.EffectivePinDbm:+0.0;-0.0;0.0} dBm"));
            cells.Append($"        <mxCell id=\"{inId}\" value=\"{inLbl}\" style=\"rounded=1;whiteSpace=wrap;html=0;fillColor=#eff6ff;strokeColor=#2563eb;fontStyle=1;fontSize=11;\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"40\" y=\"140\" width=\"90\" height=\"64\" as=\"geometry\"/></mxCell>\n");

            int prevId = inId;
            double x = 180.0;
            foreach (var b in blocks)
            {
                int cid = NextId();
                string fill = b.HasMixer ? "#f0f9ff" : "#ffffff";
                string stroke = b.HasMixer ? "#0284c7" : "#64748b";
                string lbl = DrawioAttrEsc(I($"{b.GroupName}\n({string.Join("·", b.StageNames)})\nG {b.BlockGainDb:+0.0;-0.0;0.0} dB | NF {b.BlockNfDb:0.0} dB\n{FmtFreq(b.FreqInMhz)} → {FmtFreq(b.FreqOutMhz)}"));
                cells.Append($"        <mxCell id=\"{cid}\" value=\"{lbl}\" style=\"rounded=1;whiteSpace=wrap;html=0;fillColor={fill};strokeColor={stroke};fontSize=11;\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"{F0(x)}\" y=\"120\" width=\"180\" height=\"104\" as=\"geometry\"/></mxCell>\n");
                int eid = NextId();
                cells.Append($"        <mxCell id=\"{eid}\" style=\"edgeStyle=orthogonalEdgeStyle;endArrow=block;endFill=1;strokeColor=#475569;\" edge=\"1\" parent=\"1\" source=\"{prevId}\" target=\"{cid}\"><mxGeometry relative=\"1\" as=\"geometry\"/></mxCell>\n");
                prevId = cid;
                x += 230.0;
            }

            int outId = NextId();
            string outLbl = DrawioAttrEsc(I($"{outPortTitle}\n{FmtFreq(sum.FinalFreqMhz)}\n{sum.OutputPowerDbm:+0.0;-0.0;0.0} dBm"));
            cells.Append($"        <mxCell id=\"{outId}\" value=\"{outLbl}\" style=\"rounded=1;whiteSpace=wrap;html=0;fillColor=#f0fdf4;strokeColor=#16a34a;fontStyle=1;fontSize=11;\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"{F0(x)}\" y=\"140\" width=\"94\" height=\"64\" as=\"geometry\"/></mxCell>\n");
            int oeid = NextId();
            cells.Append($"        <mxCell id=\"{oeid}\" style=\"edgeStyle=orthogonalEdgeStyle;endArrow=block;endFill=1;strokeColor=#475569;\" edge=\"1\" parent=\"1\" source=\"{prevId}\" target=\"{outId}\"><mxGeometry relative=\"1\" as=\"geometry\"/></mxCell>\n");
            pageW = Math.Max(x + 180.0, 1200.0);
            pageH = 420.0;
        }
        else
        {
            int n = eval.Stages.Count;
            int perRow = n <= 8 ? Math.Max(n, 1) : 7;
            int rowCount = (Math.Max(n, 1) + perRow - 1) / perRow;
            const double rowPitch = 176.0;

            for (int row = 0; row < rowCount; row++)
            {
                int rowStart = row * perRow;
                int rowEnd = Math.Min((row + 1) * perRow, n);
                double y = 100.0 + row * rowPitch;

                int leftId = NextId();
                if (row == 0)
                {
                    string inLbl = DrawioAttrEsc(I($"{inPortTitle}\n{FmtFreq(sum.EffectiveFreqMhz)}\n{sum.EffectivePinDbm:+0.0;-0.0;0.0} dBm"));
                    cells.Append($"        <mxCell id=\"{leftId}\" value=\"{inLbl}\" style=\"rounded=1;whiteSpace=wrap;html=0;fillColor=#eff6ff;strokeColor=#2563eb;fontStyle=1;fontSize=11;\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"40\" y=\"{F0(y + 16.0)}\" width=\"92\" height=\"64\" as=\"geometry\"/></mxCell>\n");
                }
                else
                {
                    string contLbl = DrawioAttrEsc(Pick(I($"接 S{rowStart}"), I($"From S{rowStart}")));
                    cells.Append($"        <mxCell id=\"{leftId}\" value=\"{contLbl}\" style=\"rounded=1;arcSize=50;whiteSpace=wrap;html=0;fillColor=#f1f5f9;strokeColor=#94a3b8;fontStyle=1;fontSize=10;\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"44\" y=\"{F0(y + 29.0)}\" width=\"84\" height=\"38\" as=\"geometry\"/></mxCell>\n");
                }

                int prevId = leftId;
                double x = 180.0;

                for (int i = rowStart; i < rowEnd; i++)
                {
                    var s = eval.Stages[i];
                    int cid = NextId();
                    var stVis = ResolveStageVisualStatus(s);
                    string shapeStyle = s.Bypassed
                        ? "rounded=1;dashed=1;fillColor=#f1f5f9;strokeColor=#94a3b8;"
                        : stVis.IsAlert
                            ? $"rounded=1;fillColor={stVis.Fill};strokeColor={stVis.Stroke};strokeWidth=2;"
                            : s.Kind switch
                            {
                                StageKind.Amplifier => "shape=triangle;fillColor=#eff6ff;strokeColor=#1d4ed8;",
                                StageKind.Mixer => "ellipse;fillColor=#f0f9ff;strokeColor=#0284c7;",
                                StageKind.Attenuator => "rounded=1;fillColor=#fffbeb;strokeColor=#d97706;",
                                _ => "rounded=1;fillColor=#ffffff;strokeColor=#475569;"
                            };
                    string loNote = (!s.Bypassed && i < project.Stages.Count && project.Stages[i].Mixer != null)
                        ? $"\nLO {FmtFreq(s.EffectiveLoFreqMhz ?? project.Stages[i].Mixer!.LoFreqMhz)}"
                        : "";
                    string lbl = DrawioAttrEsc(I($"S{s.Index} {s.Name}{stVis.ShortTag}\n{s.PartNumber}\nG {s.StageGainDb:+0.0;-0.0;0.0} | NF {s.StageNfDb:0.00}\nPout {s.PoutDbm:+0.0;-0.0;0.0} dBm{loNote}"));
                    if (!string.IsNullOrEmpty(stVis.Tooltip))
                    {
                        cells.Append($"        <object label=\"{lbl}\" tooltip=\"{DrawioAttrEsc(stVis.Tooltip)}\" id=\"{cid}\"><mxCell style=\"{shapeStyle}whiteSpace=wrap;html=0;fontSize=10;\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"{F0(x)}\" y=\"{F0(y)}\" width=\"128\" height=\"96\" as=\"geometry\"/></mxCell></object>\n");
                    }
                    else
                    {
                        cells.Append($"        <mxCell id=\"{cid}\" value=\"{lbl}\" style=\"{shapeStyle}whiteSpace=wrap;html=0;fontSize=10;\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"{F0(x)}\" y=\"{F0(y)}\" width=\"128\" height=\"96\" as=\"geometry\"/></mxCell>\n");
                    }
                    int eid = NextId();
                    cells.Append($"        <mxCell id=\"{eid}\" style=\"edgeStyle=orthogonalEdgeStyle;endArrow=block;endFill=1;strokeColor=#475569;\" edge=\"1\" parent=\"1\" source=\"{prevId}\" target=\"{cid}\"><mxGeometry relative=\"1\" as=\"geometry\"/></mxCell>\n");
                    prevId = cid;
                    x += 168.0;
                }

                int rightId = NextId();
                if (row + 1 < rowCount)
                {
                    string contLbl = DrawioAttrEsc(Pick(I($"至 S{rowEnd + 1}"), I($"To S{rowEnd + 1}")));
                    cells.Append($"        <mxCell id=\"{rightId}\" value=\"{contLbl}\" style=\"rounded=1;arcSize=50;whiteSpace=wrap;html=0;fillColor=#f1f5f9;strokeColor=#94a3b8;fontStyle=1;fontSize=10;\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"{F0(x)}\" y=\"{F0(y + 29.0)}\" width=\"84\" height=\"38\" as=\"geometry\"/></mxCell>\n");
                }
                else
                {
                    string outLbl = DrawioAttrEsc(I($"{outPortTitle}\n{FmtFreq(sum.FinalFreqMhz)}\n{sum.OutputPowerDbm:+0.0;-0.0;0.0} dBm"));
                    cells.Append($"        <mxCell id=\"{rightId}\" value=\"{outLbl}\" style=\"rounded=1;whiteSpace=wrap;html=0;fillColor=#f0fdf4;strokeColor=#16a34a;fontStyle=1;fontSize=11;\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"{F0(x)}\" y=\"{F0(y + 16.0)}\" width=\"94\" height=\"64\" as=\"geometry\"/></mxCell>\n");
                }
                int reid = NextId();
                cells.Append($"        <mxCell id=\"{reid}\" style=\"edgeStyle=orthogonalEdgeStyle;endArrow=block;endFill=1;strokeColor=#475569;\" edge=\"1\" parent=\"1\" source=\"{prevId}\" target=\"{rightId}\"><mxGeometry relative=\"1\" as=\"geometry\"/></mxCell>\n");
            }

            pageW = Math.Max(180.0 + perRow * 168.0 + 180.0, 1200.0);
            pageH = Math.Max(180.0 + rowCount * rowPitch, 520.0);
        }

        string pageName = XmlEscape($"{project.Config.Name} ({(detailed ? Pick("详细框图", "Detailed Diagram") : Pick("简要框图", "Brief Diagram"))})");
        string today = DateTime.UtcNow.ToString("yyyy-MM-dd", Inv);
        return $"""
            <mxfile host="RFPlanner" modified="{today}" version="1.0" type="device">
              <diagram id="rf-diagram" name="{pageName}">
                <mxGraphModel dx="1200" dy="600" grid="1" gridSize="10" guides="1" tooltips="1" connect="1" arrows="1" fold="1" page="1" pageScale="1" pageWidth="{F0(pageW)}" pageHeight="{F0(pageH)}">
                  <root>
                    <mxCell id="0"/>
                    <mxCell id="1" parent="0"/>
            {cells}      </root>
                </mxGraphModel>
              </diagram>
            </mxfile>
            """;
    }
}
