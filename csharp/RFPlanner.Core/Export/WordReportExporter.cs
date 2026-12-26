using System.Globalization;
using System.IO.Compression;
using System.Text;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Export;

/// <summary>
/// Zero-dependency native OpenXML Word (.docx) engineering proposal generator.
/// Produces print-ready A4-Landscape Word/WPS documents with embedded 2x PNG block diagrams,
/// Spec Compliance Matrix, Cascade table, Multi-State matrix, S-Param, Spurs, Phase Noise,
/// Monte Carlo yield/sensitivity, and aggregated BOM + SWaP-C rollup.
/// </summary>
public static class WordReportExporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string I(FormattableString fs) => FormattableString.Invariant(fs);

    private static string XmlEsc(string? s)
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

    private static string FmtOpt(double? v, string fmt = "+0.00;-0.00;0.00") =>
        v.HasValue && double.IsFinite(v.Value) ? v.Value.ToString(fmt, Inv) : "—";

    private static string FmtOptUnit(double? v, string unit, string fmt = "+0.00;-0.00;0.00") =>
        v.HasValue && double.IsFinite(v.Value) ? $"{v.Value.ToString(fmt, Inv)} {unit}" : "—";

    private static string FmtFreq(double mhz) =>
        mhz >= 1000.0 ? string.Format(Inv, "{0:0.####} GHz", mhz / 1000.0)
        : mhz < 1.0 ? string.Format(Inv, "{0:0.######} MHz", mhz)
        : string.Format(Inv, "{0:0.####} MHz", mhz);


    private static (int Width, int Height) ReadPngDimensions(byte[] png)
    {
        if (png.Length >= 24 && png[0] == 0x89 && png[1] == 0x50 && png[2] == 0x4E && png[3] == 0x47)
        {
            int w = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
            int h = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
            if (w > 0 && h > 0) return (w, h);
        }
        return (1200, 360);
    }

    public static void ExportProposalDocx(
        string path,
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        MonteCarloConfig? mcConfig = null,
        IReadOnlyList<PhaseNoiseConfig>? pnProfiles = null,
        byte[]? briefDiagramPng = null,
        byte[]? detailedDiagramPng = null,
        byte[]? customDiagramPng = null,
        int? spurMaxOrderOverride = null, MonteCarloResult? precomputedMc = null)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        bool hasBriefImg = briefDiagramPng is { Length: > 24 };
        bool hasDetImg = detailedDiagramPng is { Length: > 24 };
        bool hasCustomImg = customDiagramPng is { Length: > 24 };

        var body = BuildDocumentBodyXml(project, eval, s2pMap, mcConfig, pnProfiles,
            hasBriefImg ? briefDiagramPng : null,
            hasDetImg ? detailedDiagramPng : null,
            hasCustomImg ? customDiagramPng : null,
            spurMaxOrderOverride, precomputedMc);

        string tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                WriteUtf8Entry(zip, "[Content_Types].xml", BuildContentTypesXml(hasBriefImg || hasDetImg || hasCustomImg));
                WriteUtf8Entry(zip, "_rels/.rels", BuildRootRelsXml());
                WriteUtf8Entry(zip, "word/_rels/document.xml.rels", BuildDocumentRelsXml(hasBriefImg, hasDetImg, hasCustomImg));
                WriteUtf8Entry(zip, "word/styles.xml", BuildStylesXml());
                WriteUtf8Entry(zip, "word/document.xml", body);

                if (hasBriefImg)
                    WriteBinaryEntry(zip, "word/media/brief_diagram.png", briefDiagramPng!);
                if (hasDetImg)
                    WriteBinaryEntry(zip, "word/media/detailed_diagram.png", detailedDiagramPng!);
                if (hasCustomImg)
                    WriteBinaryEntry(zip, "word/media/custom_diagram.png", customDiagramPng!);
            }

            File.Move(tmpPath, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            throw;
        }
    }

    /// <summary>Exports a single high-DPI block diagram (brief, detailed, or custom RF+Power+MCU diagram) into a print-ready A4-Landscape Word (.docx) file.</summary>
    public static void ExportSingleDiagramDocx(
        string path,
        string title,
        string subtitle,
        byte[] pngBytes,
        CustomDiagramDocument? customDoc = null)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        bool hasImg = pngBytes is { Length: > 24 };
        var sb = new StringBuilder();
        sb.Append("""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
                        xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <w:body>
            """);
        sb.Append(Para(string.IsNullOrWhiteSpace(title) ? Pick("射频系统原理框图", "RF System Block Diagram") : title, "Title"));
        if (!string.IsNullOrWhiteSpace(subtitle))
            sb.Append(Para(subtitle, colorHex: "475569", sizeHalfPt: 18));
        sb.Append(Para(Pick($"生成时间：{DateTime.Now:yyyy-MM-dd HH:mm}   |   由 RFPlanner 射频链路方案设计工作台导出", $"Generated: {DateTime.Now:yyyy-MM-dd HH:mm}   |   Exported by RFPlanner RF Link Budget Workbench"), colorHex: "64748B", sizeHalfPt: 16));

        if (hasImg)
            sb.Append(ImagePara("rIdImgBrief", 1, "BlockDiagram", pngBytes));

        if (customDoc != null && customDoc.Nodes.Count > 0)
        {
            sb.Append(Para(Pick("框图模块与功能分区清单", "Diagram Modules & Functional Zones"), "Heading1"));
            var rows = new List<TableCellSpec[]>();
            int idx = 1;
            foreach (var n in customDoc.Nodes)
            {
                if (n.Symbol == DiagramSymbolKind.Note) continue;
                var meta = DiagramSymbolCatalog.Get(n.Symbol);
                rows.Add(new[]
                {
                    new TableCellSpec(idx++.ToString(Inv), false, "left"),
                    new TableCellSpec(string.IsNullOrWhiteSpace(n.Group) ? "—" : n.Group, false, "left"),
                    new TableCellSpec(meta.Category, false, "left"),
                    new TableCellSpec(meta.PaletteLabel, false, "left"),
                    new TableCellSpec(n.Title, true, "left"),
                    new TableCellSpec(string.IsNullOrWhiteSpace(n.Subtitle) ? "—" : n.Subtitle, false, "left"),
                    new TableCellSpec(string.IsNullOrWhiteSpace(n.ParamText) ? "—" : n.ParamText, false, "left")
                });
            }
            if (rows.Count > 0)
                sb.Append(BuildTable(IsEnglish ? new[] { "#", "Zone", "Category", "Symbol", "Module Name", "Part / Subtitle", "Parameters" } : new[] { "#", "所属分区", "分类", "符号类型", "模块名称", "型号 / 副标题", "参数说明" }, rows));
        }

        sb.Append("""
                <w:sectPr>
                  <w:pgSz w:w="16838" w:h="11906" w:orient="landscape"/>
                  <w:pgMar w:top="720" w:right="720" w:bottom="720" w:left="720" w:header="400" w:footer="400" w:gutter="0"/>
                </w:sectPr>
              </w:body>
            </w:document>
            """);

        string tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                WriteUtf8Entry(zip, "[Content_Types].xml", BuildContentTypesXml(hasImg));
                WriteUtf8Entry(zip, "_rels/.rels", BuildRootRelsXml());
                WriteUtf8Entry(zip, "word/_rels/document.xml.rels", BuildDocumentRelsXml(hasImg, false, false));
                WriteUtf8Entry(zip, "word/styles.xml", BuildStylesXml());
                WriteUtf8Entry(zip, "word/document.xml", sb.ToString());
                if (hasImg)
                    WriteBinaryEntry(zip, "word/media/brief_diagram.png", pngBytes);
            }
            File.Move(tmpPath, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            throw;
        }
    }

    /// <summary>Builds a valid Windows CF_HTML clipboard payload containing a styled Word/WPS-ready cascade link budget table.</summary>
    public static (string CfHtml, string PlainTsv) BuildCascadeWordClipboard(ChainProject project, EvaluationResult eval)
    {
        var sum = eval.Summary;
        var html = new StringBuilder(4096);
        var tsv = new StringBuilder(2048);

        html.Append("<div style=\"font-family:'Microsoft YaHei','Calibri',sans-serif;font-size:9.5pt;color:#0F172A;\">");
        html.Append($"<p style=\"margin:0 0 6pt 0;font-size:11pt;font-weight:bold;color:#0F172A;\">{XmlEsc(project.Config.Name)} — {Pick($"级联链路预算表（{XmlEsc(sum.ActiveStateName)}）", $"Cascade Link Budget ({XmlEsc(sum.ActiveStateName)})")}</p>");
        bool isTxClip = sum.Direction == ChainDirection.Transmit;
        double? clipIp3Val = isTxClip ? sum.TotalOip3Dbm : sum.TotalIip3Dbm;
        string clipIp3Lbl = isTxClip ? "OIP3" : "IIP3";
        string clipIp3 = sum.HasIncompleteOip3Data ? (clipIp3Val.HasValue ? $"{FmtOptUnit(clipIp3Val, "dBm")} ({Pick("缺 OIP3", "missing OIP3")})" : Pick("未知 (缺 OIP3)", "Unknown (missing OIP3)")) : FmtOptUnit(clipIp3Val, "dBm");
        string clipOp1 = sum.HasIncompleteOp1dbData ? (sum.TotalOp1dbDbm.HasValue ? $"{FmtOptUnit(sum.TotalOp1dbDbm, "dBm")} ({Pick("缺 OP1dB", "missing OP1dB")})" : Pick("未知 (缺 OP1dB)", "Unknown (missing OP1dB)")) : FmtOptUnit(sum.TotalOp1dbDbm, "dBm");
        string clipPae = isTxClip && sum.PaePct.HasValue ? I($" | PAE {sum.PaePct.Value:F1}%") : "";
        html.Append(IsEnglish
            ? I($"<p style=\"margin:0 0 8pt 0;font-size:8.5pt;color:#475569;\">In {XmlEsc(FmtFreq(sum.EffectiveFreqMhz))} → Out {XmlEsc(FmtFreq(sum.FinalFreqMhz))} | Gain {sum.TotalGainDb:+0.00;-0.00;0.00} dB | NF {sum.TotalNfDb:F2} dB | {clipIp3Lbl} {XmlEsc(clipIp3)} | OP1dB {XmlEsc(clipOp1)} | Pout {sum.OutputPowerDbm:+0.00;-0.00;0.00} dBm{clipPae} | DC {sum.TotalDcPowerW:F2} W</p>")
            : I($"<p style=\"margin:0 0 8pt 0;font-size:8.5pt;color:#475569;\">输入 {XmlEsc(FmtFreq(sum.EffectiveFreqMhz))} → 输出 {XmlEsc(FmtFreq(sum.FinalFreqMhz))} ｜ 总增益 {sum.TotalGainDb:+0.00;-0.00;0.00} dB ｜ 级联 NF {sum.TotalNfDb:F2} dB ｜ {clipIp3Lbl} {XmlEsc(clipIp3)} ｜ OP1dB {XmlEsc(clipOp1)} ｜ Pout {sum.OutputPowerDbm:+0.00;-0.00;0.00} dBm{clipPae} ｜ DC 功耗 {sum.TotalDcPowerW:F2} W</p>"));
        html.Append("<table style=\"border-collapse:collapse;width:100%;font-size:8.5pt;\">");

        string[] headers = IsEnglish ? ["#", "Group", "Stage & Part", "G(dB)", "NF(dB)", "OIP3(dBm)", "∑G(dB)", "∑NF(dB)", "NF%", "Pout(dBm)", "Freq Out", "DC(W)"] : ["#", "分组", "器件与型号", "G(dB)", "NF(dB)", "OIP3(dBm)", "∑G(dB)", "∑NF(dB)", "NF占比", "Pout(dBm)", "输出频点", "功耗(W)"];
        tsv.AppendLine(string.Join("\t", headers));

        html.Append("<thead><tr>");
        for (int c = 0; c < headers.Length; c++)
        {
            string align = c < 3 ? "left" : "right";
            html.Append($"<th style=\"background:#0F4C81;color:#FFFFFF;font-weight:bold;padding:4pt 5pt;border:1px solid #CBD5E1;text-align:{align};\">{XmlEsc(headers[c])}</th>");
        }
        html.Append("</tr></thead><tbody>");

        for (int i = 0; i < eval.Stages.Count; i++)
        {
            var s = eval.Stages[i];
            string bg = s.Bypassed ? "#F1F5F9" : (i % 2 == 1 ? "#F8FAFC" : "#FFFFFF");
            string modelDisp = string.IsNullOrWhiteSpace(s.Vendor) ? s.PartNumber : $"{s.Vendor} {s.PartNumber}";
            string[] vals =
            [
                I($"S{s.Index}"),
                s.Group,
                $"{s.Name} ({modelDisp})",
                I($"{s.StageGainDb:+0.0;-0.0;0.0}"),
                I($"{s.StageNfDb:F2}"),
                FmtOpt(s.StageOip3Dbm, "+0.0;-0.0;0.0"),
                I($"{s.CumGainDb:+0.0;-0.0;0.0}"),
                I($"{s.CumNfDb:F2}"),
                I($"{s.NfContributionPct:F1}%"),
                I($"{s.PoutDbm:+0.0;-0.0;0.0}"),
                FmtFreq(s.FreqOutMhz),
                s.DcPowerW > 0 ? I($"{s.DcPowerW:F2}") : "—"
            ];
            tsv.AppendLine(string.Join("\t", vals));

            html.Append("<tr>");
            for (int c = 0; c < vals.Length; c++)
            {
                string align = c < 3 ? "left" : "right";
                string fw = (c is 0 or 6 or 7 or 9) ? "font-weight:bold;" : "";
                html.Append($"<td style=\"background:{bg};padding:3.5pt 5pt;border:1px solid #E2E8F0;text-align:{align};{fw}\">{XmlEsc(vals[c])}</td>");
            }
            html.Append("</tr>");
        }

        html.Append("</tbody></table></div>");
        return (BuildCfHtmlPayload(html.ToString()), tsv.ToString());
    }

    public static string BuildCfHtmlPayload(string htmlFragment)
    {
        const string headerTemplate =
            "Version:0.9\r\n" +
            "StartHTML:0000000000\r\n" +
            "EndHTML:0000000000\r\n" +
            "StartFragment:0000000000\r\n" +
            "EndFragment:0000000000\r\n";
        const string prefix = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"></head><body><!--StartFragment-->";
        const string suffix = "<!--EndFragment--></body></html>";

        int headerBytes = Encoding.UTF8.GetByteCount(headerTemplate);
        int prefixBytes = Encoding.UTF8.GetByteCount(prefix);
        int fragBytes = Encoding.UTF8.GetByteCount(htmlFragment);
        int suffixBytes = Encoding.UTF8.GetByteCount(suffix);

        int startHtml = headerBytes;
        int startFrag = startHtml + prefixBytes;
        int endFrag = startFrag + fragBytes;
        int endHtml = endFrag + suffixBytes;

        string header =
            "Version:0.9\r\n" +
            I($"StartHTML:{startHtml:0000000000}\r\n") +
            I($"EndHTML:{endHtml:0000000000}\r\n") +
            I($"StartFragment:{startFrag:0000000000}\r\n") +
            I($"EndFragment:{endFrag:0000000000}\r\n");
        return header + prefix + htmlFragment + suffix;
    }

    private static void WriteUtf8Entry(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        sw.Write(content);
    }

    private static void WriteBinaryEntry(ZipArchive zip, string entryName, byte[] data)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.NoCompression);
        using var s = entry.Open();
        s.Write(data, 0, data.Length);
    }

    private static string BuildContentTypesXml(bool hasPng) =>
        $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
          <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
          <Default Extension="xml" ContentType="application/xml"/>
          {(hasPng ? "<Default Extension=\"png\" ContentType=\"image/png\"/>" : "")}
          <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
          <Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/>
        </Types>
        """;

    private static string BuildRootRelsXml() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
        </Relationships>
        """;

    private static string BuildDocumentRelsXml(bool hasBrief, bool hasDetailed, bool hasCustom = false)
    {
        var sb = new StringBuilder();
        sb.Append("""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rIdStyles" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
            """);
        if (hasBrief)
            sb.Append("\n  <Relationship Id=\"rIdImgBrief\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/brief_diagram.png\"/>");
        if (hasDetailed)
            sb.Append("\n  <Relationship Id=\"rIdImgDet\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/detailed_diagram.png\"/>");
        if (hasCustom)
            sb.Append("\n  <Relationship Id=\"rIdImgCustom\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/custom_diagram.png\"/>");
        sb.Append("\n</Relationships>");
        return sb.ToString();
    }

    private static string BuildStylesXml() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <w:styles xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
          <w:docDefaults>
            <w:rPrDefault>
              <w:rPr>
                <w:rFonts w:ascii="Calibri" w:hAnsi="Calibri" w:eastAsia="Microsoft YaHei"/>
                <w:color w:val="0F172A"/>
                <w:sz w:val="19"/>
                <w:szCs w:val="19"/>
              </w:rPr>
            </w:rPrDefault>
            <w:pPrDefault>
              <w:pPr>
                <w:spacing w:after="80" w:line="260" w:lineRule="auto"/>
              </w:pPr>
            </w:pPrDefault>
          </w:docDefaults>
          <w:style w:type="paragraph" w:default="1" w:styleId="Normal">
            <w:name w:val="Normal"/>
          </w:style>
          <w:style w:type="paragraph" w:styleId="Title">
            <w:name w:val="Title"/>
            <w:pPr><w:spacing w:before="0" w:after="100"/></w:pPr>
            <w:rPr><w:b/><w:color w:val="0F172A"/><w:sz w:val="36"/><w:szCs w:val="36"/></w:rPr>
          </w:style>
          <w:style w:type="paragraph" w:styleId="Heading1">
            <w:name w:val="heading 1"/>
            <w:pPr>
              <w:keepNext/>
              <w:pBdr><w:bottom w:val="single" w:sz="8" w:space="4" w:color="0284C7"/></w:pBdr>
              <w:spacing w:before="220" w:after="100"/>
            </w:pPr>
            <w:rPr><w:b/><w:color w:val="0369A1"/><w:sz w:val="25"/><w:szCs w:val="25"/></w:rPr>
          </w:style>
          <w:style w:type="paragraph" w:styleId="Heading2">
            <w:name w:val="heading 2"/>
            <w:pPr><w:keepNext/><w:spacing w:before="140" w:after="60"/></w:pPr>
            <w:rPr><w:b/><w:color w:val="0F172A"/><w:sz w:val="21"/><w:szCs w:val="21"/></w:rPr>
          </w:style>
        </w:styles>
        """;

    private static string BuildTextRunContentXml(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "<w:t xml:space=\"preserve\"></w:t>";
        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (!normalized.Contains('\n'))
            return $"<w:t xml:space=\"preserve\">{XmlEsc(normalized)}</w:t>";
        var parts = normalized.Split('\n');
        var sb = new StringBuilder(normalized.Length + parts.Length * 36);
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0) sb.Append("<w:br/>");
            sb.Append($"<w:t xml:space=\"preserve\">{XmlEsc(parts[i])}</w:t>");
        }
        return sb.ToString();
    }

    private static string Para(string text, string? styleId = null, bool bold = false, string? colorHex = null, int? sizeHalfPt = null, string? shadingHex = null)
    {
        var pPr = new StringBuilder();
        if (!string.IsNullOrEmpty(styleId)) pPr.Append($"<w:pStyle w:val=\"{styleId}\"/>");
        if (!string.IsNullOrEmpty(shadingHex)) pPr.Append($"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{shadingHex}\"/>");

        var rPr = new StringBuilder();
        if (bold) rPr.Append("<w:b/>");
        if (!string.IsNullOrEmpty(colorHex)) rPr.Append($"<w:color w:val=\"{colorHex}\"/>");
        if (sizeHalfPt.HasValue) rPr.Append($"<w:sz w:val=\"{sizeHalfPt.Value}\"/><w:szCs w:val=\"{sizeHalfPt.Value}\"/>");

        string pPrXml = pPr.Length > 0 ? $"<w:pPr>{pPr}</w:pPr>" : "";
        string rPrXml = rPr.Length > 0 ? $"<w:rPr>{rPr}</w:rPr>" : "";
        return $"<w:p>{pPrXml}<w:r>{rPrXml}{BuildTextRunContentXml(text)}</w:r></w:p>";
    }

    private static string ImagePara(string relId, uint docPrId, string name, byte[] pngBytes)
    {
        var (pxW, pxH) = ReadPngDimensions(pngBytes);
        // Printable A4 Landscape width = 10.69 in; target max width = 9.9 in (9052560 EMU), max height = 4.2 in (3840480 EMU)
        const double maxW = 9052560.0;
        const double maxH = 3840480.0;
        // Assume 192 DPI for 2x rendered PNG; scale uniformly to preserve exact aspect ratio without axis distortion
        double natW = Math.Max(pxW, 1) / 192.0 * 914400.0;
        double natH = Math.Max(pxH, 1) / 192.0 * 914400.0;
        double fitScale = Math.Min(maxW / natW, maxH / natH);
        double scale = natW < maxW * 0.55 ? fitScale : Math.Min(1.0, fitScale);
        long cx = Math.Max((long)Math.Round(natW * scale), 1L);
        long cy = Math.Max((long)Math.Round(natH * scale), 1L);

        return $"""
            <w:p>
              <w:pPr><w:spacing w:before="60" w:after="120"/><w:jc w:val="center"/></w:pPr>
              <w:r>
                <w:drawing>
                  <wp:inline distT="0" distB="0" distL="0" distR="0"
                             xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing">
                    <wp:extent cx="{cx}" cy="{cy}"/>
                    <wp:effectExtent l="0" t="0" r="0" b="0"/>
                    <wp:docPr id="{docPrId}" name="{XmlEsc(name)}"/>
                    <wp:cNvGraphicFramePr>
                      <a:graphicFrameLocks xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" noChangeAspect="1"/>
                    </wp:cNvGraphicFramePr>
                    <a:graphic xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                      <a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/picture">
                        <pic:pic xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture">
                          <pic:nvPicPr>
                            <pic:cNvPr id="{docPrId + 100}" name="{XmlEsc(name)}.png"/>
                            <pic:cNvPicPr/>
                          </pic:nvPicPr>
                          <pic:blipFill>
                            <a:blip r:embed="{relId}" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"/>
                            <a:stretch><a:fillRect/></a:stretch>
                          </pic:blipFill>
                          <pic:spPr>
                            <a:xfrm><a:off x="0" y="0"/><a:ext cx="{cx}" cy="{cy}"/></a:xfrm>
                            <a:prstGeom prst="rect"><a:avLst/></a:prstGeom>
                          </pic:spPr>
                        </pic:pic>
                      </a:graphicData>
                    </a:graphic>
                  </wp:inline>
                </w:drawing>
              </w:r>
            </w:p>
            """;
    }

    private sealed record TableCellSpec(string Text, bool Bold = false, string? Align = null, string? FillHex = null, string? TextColorHex = null);

    private static string BuildTable(string[] headers, List<TableCellSpec[]> rows, int[]? colWidthsTwips = null)
    {
        const int totalTableWidth = 15300;
        int[] widths = new int[headers.Length];
        if (colWidthsTwips != null && colWidthsTwips.Length == headers.Length)
        {
            Array.Copy(colWidthsTwips, widths, headers.Length);
        }
        else if (headers.Length > 0)
        {
            int baseW = totalTableWidth / headers.Length;
            int rem = totalTableWidth - baseW * headers.Length;
            for (int c = 0; c < headers.Length; c++)
                widths[c] = baseW + (c < rem ? 1 : 0);
        }

        var sb = new StringBuilder();
        sb.Append("""
            <w:tbl>
              <w:tblPr>
                <w:tblW w:w="15300" w:type="dxa"/>
                <w:tblBorders>
                  <w:top w:val="single" w:sz="6" w:space="0" w:color="CBD5E1"/>
                  <w:left w:val="none"/>
                  <w:bottom w:val="single" w:sz="6" w:space="0" w:color="CBD5E1"/>
                  <w:right w:val="none"/>
                  <w:insideH w:val="single" w:sz="4" w:space="0" w:color="E2E8F0"/>
                  <w:insideV w:val="none"/>
                </w:tblBorders>
                <w:tblLayout w:type="autofit"/>
                <w:tblCellMar>
                  <w:top w:w="55" w:type="dxa"/><w:left w:w="80" w:type="dxa"/>
                  <w:bottom w:w="55" w:type="dxa"/><w:right w:w="80" w:type="dxa"/>
                </w:tblCellMar>
              </w:tblPr>
            """);

        // OOXML WordprocessingML schema requires w:tblGrid with one w:gridCol per column
        sb.Append("<w:tblGrid>");
        for (int c = 0; c < widths.Length; c++)
            sb.Append($"<w:gridCol w:w=\"{widths[c]}\"/>");
        sb.Append("</w:tblGrid>");

        // Header row (align each column header with its column's data cells)
        sb.Append("<w:tr><w:trPr><w:cantSplit/><w:tblHeader/></w:trPr>");
        for (int c = 0; c < headers.Length; c++)
        {
            string wXml = $"<w:tcW w:w=\"{widths[c]}\" w:type=\"dxa\"/>";
            string align = (rows.Count > 0 && c < rows[0].Length && !string.IsNullOrEmpty(rows[0][c].Align))
                ? rows[0][c].Align!
                : (c < 3 ? "left" : "right");
            sb.Append($"<w:tc><w:tcPr>{wXml}<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"0F4C81\"/></w:tcPr>" +
                      $"<w:p><w:pPr><w:spacing w:before=\"20\" w:after=\"20\"/><w:jc w:val=\"{align}\"/></w:pPr>" +
                      $"<w:r><w:rPr><w:b/><w:color w:val=\"FFFFFF\"/><w:sz w:val=\"17\"/><w:szCs w:val=\"17\"/></w:rPr>{BuildTextRunContentXml(headers[c])}</w:r></w:p></w:tc>");
        }
        sb.Append("</w:tr>");

        // Data rows
        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            string zebra = (r % 2 == 1) ? "F8FAFC" : "FFFFFF";
            sb.Append("<w:tr><w:trPr><w:cantSplit/></w:trPr>");
            for (int c = 0; c < row.Length; c++)
            {
                var cell = row[c];
                string fill = cell.FillHex ?? zebra;
                string align = cell.Align ?? (c < 3 ? "left" : "right");
                string color = cell.TextColorHex ?? "0F172A";
                string boldXml = cell.Bold ? "<w:b/>" : "";
                string wXml = c < widths.Length ? $"<w:tcW w:w=\"{widths[c]}\" w:type=\"dxa\"/>" : "";
                sb.Append($"<w:tc><w:tcPr>{wXml}<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{fill}\"/></w:tcPr>" +
                          $"<w:p><w:pPr><w:spacing w:before=\"15\" w:after=\"15\"/><w:jc w:val=\"{align}\"/></w:pPr>" +
                          $"<w:r><w:rPr>{boldXml}<w:color w:val=\"{color}\"/><w:sz w:val=\"17\"/><w:szCs w:val=\"17\"/></w:rPr>{BuildTextRunContentXml(cell.Text)}</w:r></w:p></w:tc>");
            }
            sb.Append("</w:tr>");
        }
        sb.Append("</w:tbl>");
        return sb.ToString();
    }

    private static string BuildDocumentBodyXml(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap,
        MonteCarloConfig? mcConfig,
        IReadOnlyList<PhaseNoiseConfig>? pnProfiles,
        byte[]? briefPng,
        byte[]? detailedPng,
        byte[]? customPng = null,
        int? spurMaxOrderOverride = null, MonteCarloResult? precomputedMc = null)
    {
        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;
        var snap = EngineeringReportSnapshot.Build(project, eval, s2pMap, mcConfig, pnProfiles, spurMaxOrderOverride, includeHeavyAnalytics: true, precomputedMc: precomputedMc);
        var spSegments = snap.SParamSegments;
        var specChecks = snap.SpecChecks;

        var sb = new StringBuilder();
        sb.Append("""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
                        xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <w:body>
            """);

        // Cover / Title Banner
        sb.Append(Para($"{project.Config.Name} — {Pick("射频链路工程方案报告", "RF Link Engineering Proposal Report")}", "Title"));
        string meta1 = string.Join("   |   ", new[]
        {
            string.IsNullOrWhiteSpace(project.Config.DocNumber) ? null : $"{Pick("文档编号：", "Doc No.: ")}{project.Config.DocNumber}",
            $"{Pick("版本：", "Rev: ")}{project.Config.DocRevision}",
            string.IsNullOrWhiteSpace(project.Config.Author) ? null : $"{Pick("设计人：", "Author: ")}{project.Config.Author}",
            $"{Pick("模式：", "Mode: ")}{project.Config.Direction.Label()}",
            $"{Pick("日期：", "Date: ")}{DateTime.Now:yyyy-MM-dd HH:mm}"
        }.Where(x => !string.IsNullOrEmpty(x)));
        sb.Append(Para(meta1, colorHex: "475569", sizeHalfPt: 18));
        sb.Append(Para(EngineeringReportSnapshot.DefinitionSummary(project.Config, sum), colorHex: "475569", sizeHalfPt: 18));
        if (snap.BandSweepSummary != null)
            sb.Append(Para($"{Pick("工作频段抽样  ", "Band Sweep Sample  ")}{snap.BandSweepSummary}", colorHex: "475569", sizeHalfPt: 18));
        sb.Append(Para(
            I($"{Pick("当前状态：", "State: ")}{sum.ActiveStateName}   |   {Pick("输入", "In")} {FmtFreq(sum.EffectiveFreqMhz)} → {Pick("输出", "Out")} {FmtFreq(sum.FinalFreqMhz)}   |   ") +
            I($"BW {sum.EffectiveBandwidthMhz:0.######} MHz   |   Pin {sum.EffectivePinDbm:+0.0;-0.0;0.0} dBm   |   ") +
            I($"{Pick("温度", "Temp")} {sum.EffectiveTempK - 273.15:0.0} °C   |   {Pick("交调口径：", "IP3 Method: ")}{project.Config.Iip3Method.Label()}"),
            colorHex: "475569", sizeHalfPt: 18));
        if (sum.ArchitectureWarningCount > 0)
        {
            string architectureWarnings = string.Join(Pick("；", "; "), eval.Stages
                .Where(s => !string.IsNullOrWhiteSpace(s.ArchitectureWarning))
                .Select(s => s.ArchitectureWarning));
            sb.Append(Para(Pick($"架构不可行，共 {sum.ArchitectureWarningCount} 级。{architectureWarnings}", $"Infeasible architecture ({sum.ArchitectureWarningCount} stage(s)). {architectureWarnings}"), "Heading2", colorHex: "991B1B"));
        }

        if (!string.IsNullOrWhiteSpace(project.Config.DesignNotes))
            sb.Append(Para($"{Pick("架构说明与设计备注：", "Architecture Notes & Design Remarks: ")}{project.Config.DesignNotes}", colorHex: "0C4A6E", sizeHalfPt: 18, shadingHex: "F0F9FF"));

        // Executive KPI Summary Table
        var kpiRows = new List<TableCellSpec[]>
        {
            new[]
            {
                new TableCellSpec(Pick("总增益 Gain", "Total Gain"), true, "left", "F1F5F9"),
                new TableCellSpec(I($"{sum.TotalGainDb:+0.00;-0.00;0.00} dB"), true, "right"),
                new TableCellSpec(Pick("输出功率 Pout", "Output Power Pout"), true, "left", "F1F5F9"),
                new TableCellSpec(I($"{sum.OutputPowerDbm:+0.00;-0.00;0.00} dBm"), true, "right"),
                new TableCellSpec(Pick("级联噪声 NF", "Cascade NF"), true, "left", "F1F5F9"),
                new TableCellSpec(I($"{sum.TotalNfDb:F2} dB"), true, "right"),
                new TableCellSpec(isTx ? Pick("输出噪密", "Output Noise") : Pick("接收灵敏度", "Sensitivity"), true, "left", "F1F5F9"),
                new TableCellSpec(isTx ? I($"{sum.OutputNoiseDensityDbmHz:F1} dBm/Hz") : I($"{sum.SensitivityDbm:F1} dBm"), true, "right")
            },
            new[]
            {
                new TableCellSpec(Pick("系统 IIP3 / OIP3", "System IIP3 / OIP3"), true, "left", "F1F5F9"),
                new TableCellSpec(sum.HasIncompleteOip3Data
                    ? (sum.TotalIip3Dbm.HasValue ? $"{FmtOpt(sum.TotalIip3Dbm)} / {FmtOpt(sum.TotalOip3Dbm)} dBm ({Pick("缺 OIP3", "missing OIP3")})" : Pick("未知 (缺 OIP3)", "Unknown (missing OIP3)"))
                    : (sum.TotalIip3Dbm.HasValue ? $"{FmtOpt(sum.TotalIip3Dbm)} / {FmtOpt(sum.TotalOip3Dbm)} dBm" : "—"), false, "right"),
                new TableCellSpec(Pick("压缩点 OP1dB", "OP1dB"), true, "left", "F1F5F9"),
                new TableCellSpec(sum.HasIncompleteOp1dbData
                    ? (sum.TotalOp1dbDbm.HasValue ? $"{FmtOptUnit(sum.TotalOp1dbDbm, "dBm")} ({Pick("缺 OP1dB", "missing OP1dB")})" : Pick("未知 (缺 OP1dB)", "Unknown (missing OP1dB)"))
                    : FmtOptUnit(sum.TotalOp1dbDbm, "dBm"), false, "right"),
                new TableCellSpec("SFDR", true, "left", "F1F5F9"),
                new TableCellSpec(sum.HasIncompleteOip3Data
                    ? (sum.SfdrDb.HasValue ? I($"{sum.SfdrDb.Value:F1} dB ({Pick("缺 OIP3", "missing OIP3")})") : Pick("未知 (缺 OIP3)", "Unknown (missing OIP3)"))
                    : (sum.SfdrDb.HasValue ? I($"{sum.SfdrDb.Value:F1} dB") : "—"), false, "right"),
                new TableCellSpec(isTx ? Pick("DC 功耗 / PAE", "DC Power / PAE") : Pick("整机 DC 功耗", "Total DC Power"), true, "left", "F1F5F9"),
                new TableCellSpec(isTx && sum.PaePct.HasValue ? I($"{sum.TotalDcPowerW:F2} W ({sum.PaePct.Value:F1}%)") : I($"{sum.TotalDcPowerW:F2} W"), false, "right")
            }
        };
        sb.Append(BuildTable(IsEnglish ? new[] { "Metric", "Value", "Metric", "Value", "Metric", "Value", "Metric", "Value" } : new[] { "核心指标", "数值", "核心指标", "数值", "核心指标", "数值", "核心指标", "数值" }, kpiRows));

        int sec = 1;

        // 1. Spec Compliance Matrix
        if (specChecks.Count > 0)
        {
            sb.Append(Para($"{sec++}. {Pick("系统指标合规核查矩阵", "System Specification Compliance Matrix")}", "Heading1"));
            var rows = specChecks.Select(ck => new[]
            {
                new TableCellSpec(ck.Name, true, "left"),
                new TableCellSpec(ck.RequirementText, false, "left"),
                new TableCellSpec(ck.ActualText, true, "right"),
                new TableCellSpec(ck.MarginText, false, "right"),
                new TableCellSpec(
                    ck.Passed ? "PASS" : "FAIL",
                    true, "center",
                    ck.Passed ? "DCFCE7" : "FEE2E2",
                    ck.Passed ? "166534" : "991B1B")
            }).ToList();
            sb.Append(BuildTable(IsEnglish ? new[] { "Specification", "Target Limit", "Predicted", "Margin", "Status" } : new[] { "核查指标", "设计门限", "链路预计值", "设计裕量", "核查结论" }, rows));
        }

        // 2. Block Diagrams (embedded PNGs)
        if (briefPng != null || detailedPng != null || customPng != null)
        {
            sb.Append(Para($"{sec++}. {Pick("射频链路原理框图", "RF Link Block Diagrams")}", "Heading1"));
            if (briefPng != null)
            {
                sb.Append(Para(Pick("简要原理框图", "Brief Block Diagram"), "Heading2"));
                sb.Append(ImagePara("rIdImgBrief", 1, "BriefDiagram", briefPng));
            }
            if (detailedPng != null)
            {
                sb.Append(Para(Pick("详细工程原理框图", "Detailed Engineering Block Diagram"), "Heading2"));
                sb.Append(ImagePara("rIdImgDet", 2, "DetailedDiagram", detailedPng));
            }
            if (customPng != null)
            {
                string customTitle = string.IsNullOrWhiteSpace(project.CustomDiagram?.Title)
                    ? Pick("自定义系统架构原理框图", "Custom System Architecture Diagram")
                    : project.CustomDiagram!.Title;
                sb.Append(Para(customTitle, "Heading2"));
                sb.Append(ImagePara("rIdImgCustom", 3, "CustomDiagram", customPng));
            }
        }

        // 3. Cascade Stage Table
        sb.Append(Para($"{sec++}. {Pick("Cascade 逐级链路预算与主导贡献分析表", "Cascade Stage-by-Stage Budget & Contribution Analysis")}", "Heading1"));
        var stRows = new List<TableCellSpec[]>();
        foreach (var s in eval.Stages)
        {
            bool hasArchitectureWarn = !string.IsNullOrWhiteSpace(s.ArchitectureWarning);
            bool hasWarn = hasArchitectureWarn || (s.Status != LevelStatus.Normal && !string.IsNullOrEmpty(s.StatusReason));
            bool safeClamp = s.LimiterClamped && s.Status != LevelStatus.Overloaded;
            string statusText = s.Bypassed ? Pick("旁路", "Bypass") : hasArchitectureWarn ? $"{Pick("架构不可行: ", "Infeasible: ")}{s.ArchitectureWarning}" : safeClamp ? Pick("限幅钳位", "Clamped") : hasWarn ? $"{Pick("告警: ", "Warn: ")}{s.StatusReason}" : Pick("正常", "OK");
            string? rowFill = s.Bypassed ? "F1F5F9" : hasWarn ? "FFF7ED" : null;
            string statusColor = s.Bypassed ? "64748B" : safeClamp ? "92400E" : hasWarn ? "991B1B" : "166534";
            string modelDisp = string.IsNullOrWhiteSpace(s.Vendor) ? s.PartNumber : $"{s.Vendor} {s.PartNumber}";
            stRows.Add(new[]
            {
                new TableCellSpec(I($"S{s.Index}"), true, "left", rowFill),
                new TableCellSpec(s.Group, false, "left", rowFill),
                new TableCellSpec($"{s.Name} ({modelDisp})", false, "left", rowFill),
                new TableCellSpec(I($"{s.StageGainDb:+0.0;-0.0;0.0}"), false, "right", rowFill),
                new TableCellSpec(I($"{s.StageNfDb:F2}"), false, "right", rowFill),
                new TableCellSpec(FmtOpt(s.StageOip3Dbm, "+0.0;-0.0;0.0"), false, "right", rowFill),
                new TableCellSpec(I($"{s.CumGainDb:+0.0;-0.0;0.0}"), true, "right", rowFill),
                new TableCellSpec(I($"{s.CumNfDb:F2}"), true, "right", rowFill),
                new TableCellSpec(I($"{s.NfContributionPct:F1}%"), false, "right", rowFill),
                new TableCellSpec(I($"{s.Iip3ContributionPct:F1}%"), false, "right", rowFill),
                new TableCellSpec(I($"{s.PoutDbm:+0.0;-0.0;0.0}"), true, "right", rowFill),
                new TableCellSpec(FmtFreq(s.FreqOutMhz), false, "right", rowFill),
                new TableCellSpec(s.DcPowerW > 0 ? I($"{s.DcPowerW:F2}W") : "—", false, "right", rowFill),
                new TableCellSpec(statusText, true, "center", rowFill, statusColor)
            });
        }
        sb.Append(BuildTable(
            IsEnglish ? new[] { "#", "Group", "Stage & Part", "G(dB)", "NF", "OIP3", "∑G", "∑NF", "NF%", "IP3%", "Pout", "Freq Out", "DC", "Status" } : new[] { "#", "分组", "器件与型号", "G(dB)", "NF", "OIP3", "∑G", "∑NF", "NF%", "IP3%", "Pout", "输出频点", "功耗", "状态" },
            stRows));

        // 4. Multi-State Comparison
        sb.Append(Para($"{sec++}. {Pick("多工作状态指标对比", "Operating State Comparison")}", "Heading1"));
        var stateRows = snap.AllStates.Select(r =>
        {
            var s = r.Summary;
            double? sIp3 = isTx ? s.TotalOip3Dbm : s.TotalIip3Dbm;
            string metricCol = isTx ? (s.PaePct.HasValue ? I($"{s.PaePct.Value:F1}%") : "—") : I($"{s.SensitivityDbm:F1}");
            return new[]
            {
                new TableCellSpec(s.ActiveStateName, true, "left"),
                new TableCellSpec(I($"{s.EffectivePinDbm:+0.0;-0.0;0.0}"), false, "right"),
                new TableCellSpec(FmtFreq(isTx ? s.FinalFreqMhz : s.EffectiveFreqMhz), false, "right"),
                new TableCellSpec(I($"{s.EffectiveBandwidthMhz:0.######} MHz"), false, "right"),
                new TableCellSpec(I($"{s.EffectiveTempK - 273.15:F0}°C"), false, "right"),
                new TableCellSpec(I($"{s.TotalGainDb:+0.00;-0.00;0.00}"), true, "right"),
                new TableCellSpec(I($"{s.TotalNfDb:F2}"), true, "right"),
                new TableCellSpec(s.HasIncompleteOip3Data ? (sIp3.HasValue ? $"{FmtOpt(sIp3)} ({Pick("缺OIP3", "missing OIP3")})" : Pick("未知(缺OIP3)", "Unknown (missing OIP3)")) : FmtOpt(sIp3), false, "right"),
                new TableCellSpec(s.HasIncompleteOp1dbData ? (s.TotalOp1dbDbm.HasValue ? $"{FmtOpt(s.TotalOp1dbDbm)} ({Pick("缺OP1dB", "missing OP1dB")})" : Pick("未知(缺OP1dB)", "Unknown (missing OP1dB)")) : FmtOpt(s.TotalOp1dbDbm), false, "right"),
                new TableCellSpec(I($"{s.OutputPowerDbm:+0.0;-0.0;0.0}"), false, "right"),
                new TableCellSpec(metricCol, false, "right"),
                new TableCellSpec(I($"{s.TotalDcPowerW:F2} W"), false, "right"),
                new TableCellSpec(s.WarningCount > 0 ? Pick($"{s.WarningCount} 项", $"{s.WarningCount} alert(s)") : Pick("正常", "OK"), s.WarningCount > 0, "center", null, s.WarningCount > 0 ? "991B1B" : "166534")
            };
        }).ToList();
        sb.Append(BuildTable(
            IsEnglish ? new[] { "State", "Pin(dBm)", isTx ? "Freq Out" : "Freq In", "BW", "Temp", "Gain", "NF", isTx ? "OIP3" : "IIP3", "OP1dB", "Pout", isTx ? "PAE(%)" : "Sens.", "DC", "Alerts" } : new[] { "工作状态", "Pin(dBm)", isTx ? "输出频点" : "输入频率", "带宽", "温度", "总增益", "总NF", isTx ? "OIP3" : "IIP3", "OP1dB", "Pout", isTx ? "PAE(%)" : "灵敏度", "DC功耗", "告警" },
            stateRows));

        // 5. S-Param Flatness & Mismatch
        if (spSegments.Count > 0)
        {
            sb.Append(Para($"{sec++}. {Pick("S 参数带内平坦度、驻波与级间失配分析", "S-Parameter In-Band Flatness, VSWR & Interstage Mismatch")}", "Heading1"));
            var spRows = spSegments.Select(x =>
            {
                var st = SParamEngine.ClassifyStabilityMu(x.Res.MinStabilityMu);
                string muCol = st == SParamEngine.StabilityStatus.Unstable ? "DC2626" : st == SParamEngine.StabilityStatus.Marginal ? "D97706" : "059669";
                return new[]
                {
                    new TableCellSpec(x.Seg.Label, true, "left"),
                    new TableCellSpec(FmtFreq(x.Seg.CenterFreqMhz), false, "left"),
                    new TableCellSpec(I($"{x.Res.GainMinDb:+0.00;-0.00;0.00} ~ {x.Res.GainMaxDb:+0.00;-0.00;0.00} dB"), false, "right"),
                    new TableCellSpec(I($"{x.Res.GainFlatnessDb:F2} dB"), true, "right"),
                    new TableCellSpec(I($"{x.Res.WorstS11Db:F1} dB"), false, "right"),
                    new TableCellSpec(I($"{x.Res.WorstPortVswr:F2}:1"), true, "right"),
                    new TableCellSpec(st == SParamEngine.StabilityStatus.Marginal ? I($"{x.Res.MinStabilityMu:F3}") : I($"{x.Res.MinStabilityMu:F2}"), true, "right", null, muCol),
                    new TableCellSpec(I($"{x.Res.GroupDelayRippleNs:F2} ns"), false, "right"),
                    new TableCellSpec(I($"±{x.Res.Mismatch.RipplePlusMinusDb:F2} dB ({x.Res.Mismatch.WorstInterfaceLabel})"), false, "right")
                };
            }).ToList();
            sb.Append(BuildTable(
                IsEnglish ? new[] { "Segment", "Center Freq", "S21 Range", "Flatness", "Worst S11", "Max VSWR", "Min μ", "GD Ripple", "Mismatch Unc." } : new[] { "频域分段", "中心频率", "带内 S21 范围", "平坦度", "最差 S11", "最大 VSWR", "稳定性 μ_min", "GD 纹波", "失配不确定度" },
                spRows));
            if (snap.SParamWarnings.Count > 0)
                sb.Append(Para(Pick("⚠ S2P 频段外推提示：", "⚠ S2P Extrapolation Notice: ") + string.Join(Pick("；", "; "), snap.SParamWarnings), colorHex: "92400E", sizeHalfPt: 17, shadingHex: "FFFBEB"));
        }

        // 6. All Active Mixers Spur Analysis
        if (snap.SpurSections.Count > 0)
        {
            sb.Append(Para($"{sec++}. {Pick("频率规划与带内杂散分析（全部激活混频级）", "Frequency Planning & In-Band Spur Analysis (Active Mixers)")}", "Heading1"));
            foreach (var secItem in snap.SpurSections)
            {
                int mxIdx = secItem.StageIndex;
                var spCfg = secItem.Config;
                var sp = secItem.Result;
                var st = secItem.Stage;
                bool isUp = spCfg.Mode.IsUpConversion();
                sb.Append(Para($"S{mxIdx + 1} · {st.Name} ({st.PartNumber}) — {Pick("本振", "LO")} {FmtFreq(spCfg.LoFreqMhz)} · {st.Mixer!.Mode.Label()}", "Heading2"));
                var cleanWins = sp.CleanWindows.Take(3).ToList();
                string winHint = cleanWins.Count > 0
                    ? (isUp ? Pick("推荐干净输出 RF 窗口：", "Recommended clean RF windows: ") : Pick("推荐干净中频窗口：", "Recommended clean IF windows: ")) + string.Join(Pick(" ｜ ", " | "), cleanWins.Select(w => I($"{w.IfStartMhz:F0}~{w.IfStopMhz:F0} MHz{Pick("（无低阶杂散）", " (spur-free)")}")))
                    : Pick("当前搜索范围内无完全无杂散窗口", "No spur-free window in search range");
                string pbLbl = isUp ? Pick("输出射频通带：", "RF Output Passband: ") : Pick("中频通带：", "IF Passband: ");
                sb.Append(Para(I($"{pbLbl}{sp.IfLowMhz:0.######} ~ {sp.IfHighMhz:0.######} MHz   |   {Pick("镜像频段：", "Image Band: ")}{sp.ImageLowMhz:0.######} ~ {sp.ImageHighMhz:0.######} MHz   |   {winHint}"), colorHex: "475569", sizeHalfPt: 17));
                var rows = sp.InBandSpurs.Take(10).Select(item => new[]
                {
                    new TableCellSpec(item.Formula, true, "left"),
                    new TableCellSpec(item.Category, false, "left"),
                    new TableCellSpec(I($"{item.SpurMinMhz:0.######} ~ {item.SpurMaxMhz:0.######} MHz"), false, "right"),
                    new TableCellSpec(I($"{item.LevelDbc:F1} dBc"), true, "right"),
                    new TableCellSpec(I($"{item.LevelDbm:F1} dBm"), false, "right")
                }).ToList();
                if (rows.Count == 0)
                    rows.Add(new[] { new TableCellSpec(isUp ? Pick("当前输出射频通带内无超限杂散", "No out-of-spec spurs in RF output passband") : Pick("当前中频通带内无超限杂散", "No out-of-spec spurs in IF passband"), false, "left"), new TableCellSpec("—"), new TableCellSpec("—"), new TableCellSpec("—"), new TableCellSpec("—") });
                sb.Append(BuildTable(IsEnglish ? new[] { "Spur Order", "Type", "Band", "Suppression", "Est. Level" } : new[] { "杂散阶数", "类型", "落入频段", "抑制比", "估算电平" }, rows));
            }
        }

        // 7. Phase Noise Summary
        if (snap.PhaseNoiseRows.Count > 0)
        {
            bool isTxPn = sum.Direction == ChainDirection.Transmit;
            sb.Append(Para($"{sec++}. {(isTxPn ? Pick("本振相位噪声与发射带外辐射评估", "LO Phase Noise & TX OOB Emission Assessment") : Pick("本振相位噪声与倒易混频评估", "LO Phase Noise & Reciprocal Mixing Assessment"))}", "Heading1"));
            var pnRows = snap.PhaseNoiseRows.Select(x => new[]
            {
                new TableCellSpec(x.Label, true, "left"),
                new TableCellSpec(FmtFreq(x.Config.CarrierFreqMhz), false, "left"),
                new TableCellSpec(I($"{x.Result.RmsPhaseDeg:F3}°"), true, "right"),
                new TableCellSpec(I($"{x.Result.RmsJitterFs:F1} fs"), false, "right"),
                new TableCellSpec(I($"{x.Result.IntegratedDbc:F2} dBc"), false, "right"),
                new TableCellSpec(isTxPn ? I($"{x.Result.TxOutOfBandPhaseNoiseDbmHz:F1} dBm/Hz") : I($"{x.Result.ReciprocalNoiseDbm:F1} dBm"), false, "right"),
                new TableCellSpec(isTxPn ? I($"{x.Result.TxTotalOutOfBandNoiseDbmHz:F1} dBm/Hz") : I($"{x.Result.DesensitizationDb:F2} dB"), true, "right")
            }).ToList();
            if (snap.CombinedPhaseNoise is { } comb)
            {
                string combLabel = snap.PhaseNoiseRows.Count == 2
                    ? Pick("双本振合成 (LO1 + LO2 RSS)", "Dual-LO Combined (LO1 + LO2 RSS)")
                    : Pick($"多本振合成 ({snap.PhaseNoiseRows.Count} 路 LO RSS)", $"Multi-LO Combined ({snap.PhaseNoiseRows.Count} LO RSS)");
                pnRows.Add(new[]
                {
                    new TableCellSpec(combLabel, true, "left", "F1F5F9"),
                    new TableCellSpec("—", false, "left", "F1F5F9"),
                    new TableCellSpec(string.Format(Inv, "{0:F3}°", comb.RmsPhaseDeg), true, "right", "F1F5F9"),
                    new TableCellSpec(string.Format(Inv, "{0:F1} fs", comb.RmsJitterFs), false, "right", "F1F5F9"),
                    new TableCellSpec(string.Format(Inv, "{0:F2} dBc", comb.IntegratedDbc), false, "right", "F1F5F9"),
                    new TableCellSpec(isTxPn ? I($"{comb.TxOutOfBandPhaseNoiseDbmHz:F1} dBm/Hz") : I($"{comb.ReciprocalNoiseDbm:F1} dBm"), false, "right", "F1F5F9"),
                    new TableCellSpec(isTxPn ? I($"{comb.TxTotalOutOfBandNoiseDbmHz:F1} dBm/Hz") : I($"{comb.DesensitizationDb:F2} dB"), true, "right", "F1F5F9")
                });
            }
            sb.Append(BuildTable(IsEnglish ? new[] { "LO Source", "LO Freq", "RMS Phase", "RMS Jitter", "Int. PN", isTxPn ? "OOB PN" : "Recip. Noise", isTxPn ? "Total OOB" : "Desense" } : new[] { "本振源", "本振频率", "RMS相噪抖动", "时间抖动", "积分相噪", isTxPn ? "带外相噪" : "倒易噪底", isTxPn ? "合成带外噪密" : "灵敏度恶化" }, pnRows));
        }

        // 8. Monte Carlo & Sensitivity
        var mc = snap.MonteCarlo!;
        bool mcTx = sum.Direction == ChainDirection.Transmit;
        string mcIp3Name = mcTx ? "OIP3" : "IIP3";
        var mcIp3Stats = mcTx ? mc.Oip3 : mc.Iip3;
        double? mcIp3Tgt = mcTx ? project.Config.TargetMinOip3Dbm : project.Config.TargetMinIip3Dbm;
        double mcIp3Yield = mcTx ? mc.Oip3YieldPct : mc.Iip3YieldPct;

        var mcParts = new List<string>(4);
        if (project.Config.TargetMinGainDb.HasValue) mcParts.Add(I($"Gain {mc.GainYieldPct:F1}%"));
        if (project.Config.TargetMaxNfDb.HasValue) mcParts.Add(I($"NF {mc.NfYieldPct:F1}%"));
        if (mcIp3Tgt.HasValue)
        {
            if (mc.HasIncompleteOip3) mcParts.Add(I($"{mcIp3Name} {mcIp3Yield:F1}% ({Pick("缺 OIP3", "missing OIP3")})"));
            else if (mc.Iip3Available) mcParts.Add(I($"{mcIp3Name} {mcIp3Yield:F1}%"));
            else if (snap.IsConfirmedLinearPassive) mcParts.Add(I($"{mcIp3Name} {mcIp3Yield:F1}% ({Pick("无源线性", "passive linear")})"));
            else mcParts.Add(Pick($"{mcIp3Name} 不适用 (空链路)", $"{mcIp3Name} N/A (empty chain)"));
        }
        if (project.Config.TargetMinPoutDbm.HasValue) mcParts.Add(I($"Pout {mc.PoutYieldPct:F1}%"));
        string mcBreakTxt = mcParts.Count > 0 ? string.Join(" · ", mcParts) : Pick("未配置单项门限", "No per-spec limits configured");
        sb.Append(Para(IsEnglish ? I($"{sec++}. Monte Carlo Tolerance, Yield & Key Sensitivities ({mc.Iterations} runs · Joint Yield {mc.YieldPct:F1}% | {mcBreakTxt})") : I($"{sec++}. 蒙特卡洛统计容差、良率与关键敏感器件（{mc.Iterations} 次仿真 · 联合良率 {mc.YieldPct:F1}% ｜ {mcBreakTxt}）"), "Heading1"));
        var mcStatRows = new List<TableCellSpec[]>
        {
            new[]
            {
                new TableCellSpec(Pick("总增益 (dB)", "Total Gain (dB)"), true, "left"),
                new TableCellSpec(I($"{mc.Gain.Nominal:+0.00;-0.00;0.00}"), false, "right"),
                new TableCellSpec(I($"{mc.Gain.Mean:+0.00;-0.00;0.00}"), false, "right"),
                new TableCellSpec(I($"{mc.Gain.StdDev:F2}"), false, "right"),
                new TableCellSpec(I($"{mc.Gain.P5:+0.00;-0.00;0.00} ~ {mc.Gain.P95:+0.00;-0.00;0.00}"), false, "right"),
                new TableCellSpec(I($"{mc.Gain.WorstCaseLow:+0.00;-0.00;0.00} ~ {mc.Gain.WorstCaseHigh:+0.00;-0.00;0.00}"), false, "right")
            },
            new[]
            {
                new TableCellSpec(Pick("级联 NF (dB)", "Cascade NF (dB)"), true, "left"),
                new TableCellSpec(I($"{mc.Nf.Nominal:F2}"), false, "right"),
                new TableCellSpec(I($"{mc.Nf.Mean:F2}"), false, "right"),
                new TableCellSpec(I($"{mc.Nf.StdDev:F2}"), false, "right"),
                new TableCellSpec(I($"{mc.Nf.P5:F2} ~ {mc.Nf.P95:F2}"), false, "right"),
                new TableCellSpec(I($"{mc.Nf.WorstCaseLow:F2} ~ {mc.Nf.WorstCaseHigh:F2}"), false, "right")
            },
            mc.Iip3Available
                ? new[]
                {
                    new TableCellSpec(mc.HasIncompleteOip3 ? Pick($"系统 {mcIp3Name} (dBm，缺 OIP3 局部参考)", $"System {mcIp3Name} (dBm, partial ref - missing OIP3)") : Pick($"系统 {mcIp3Name} (dBm)", $"System {mcIp3Name} (dBm)"), true, "left"),
                    new TableCellSpec(I($"{mcIp3Stats.Nominal:+0.00;-0.00;0.00}"), false, "right"),
                    new TableCellSpec(I($"{mcIp3Stats.Mean:+0.00;-0.00;0.00}"), false, "right"),
                    new TableCellSpec(I($"{mcIp3Stats.StdDev:F2}"), false, "right"),
                    new TableCellSpec(I($"{mcIp3Stats.P5:+0.00;-0.00;0.00} ~ {mcIp3Stats.P95:+0.00;-0.00;0.00}"), false, "right"),
                    new TableCellSpec(I($"{mcIp3Stats.WorstCaseLow:+0.00;-0.00;0.00} ~ {mcIp3Stats.WorstCaseHigh:+0.00;-0.00;0.00}"), false, "right")
                }
                : new[]
                {
                    new TableCellSpec(Pick($"系统 {mcIp3Name} (dBm)", $"System {mcIp3Name} (dBm)"), true, "left"),
                    new TableCellSpec("—"), new TableCellSpec("—"), new TableCellSpec("—"), new TableCellSpec("—"),
                    new TableCellSpec(eval.Stages.Count == 0 ? Pick("空链路", "Empty chain") : snap.IsConfirmedLinearPassive ? Pick("纯无源/直通线性", "Passive/Thru linear") : Pick("未知 (缺 OIP3)", "Unknown (missing OIP3)"))
                }
        };
        if (mcTx || project.Config.TargetMinPoutDbm.HasValue)
            mcStatRows.Add(new[]
            {
                new TableCellSpec(Pick("输出功率 Pout (dBm)", "Output Power Pout (dBm)"), true, "left"),
                new TableCellSpec(I($"{mc.Pout.Nominal:+0.00;-0.00;0.00}"), false, "right"),
                new TableCellSpec(I($"{mc.Pout.Mean:+0.00;-0.00;0.00}"), false, "right"),
                new TableCellSpec(I($"{mc.Pout.StdDev:F2}"), false, "right"),
                new TableCellSpec(I($"{mc.Pout.P5:+0.00;-0.00;0.00} ~ {mc.Pout.P95:+0.00;-0.00;0.00}"), false, "right"),
                new TableCellSpec(I($"{mc.Pout.WorstCaseLow:+0.00;-0.00;0.00} ~ {mc.Pout.WorstCaseHigh:+0.00;-0.00;0.00}"), false, "right")
            });
        sb.Append(BuildTable(IsEnglish ? new[] { "Metric", "Nominal", "Mean", "StdDev σ", "P5 ~ P95", "Worst Case" } : new[] { "指标", "标称值", "均值", "标准差 σ", "P5 ~ P95 区间", "最坏情况边界" }, mcStatRows));

        var sensRows = mc.Sensitivities
            .OrderByDescending(x => x.NfSharePct + (mcTx ? x.Oip3SharePct : x.Iip3SharePct) + x.GainSharePct)
            .Take(8)
            .Select(x => new[]
            {
                new TableCellSpec(I($"S{x.StageIndex}"), true, "left"),
                new TableCellSpec(x.StageName, false, "left"),
                new TableCellSpec(x.PartNumber, false, "left"),
                new TableCellSpec(I($"{x.GainSharePct:F1}% (±{x.GainSpanDb * 0.5:F2})"), false, "right"),
                new TableCellSpec(I($"{x.NfSharePct:F1}% (±{x.NfSpanDb * 0.5:F2})"), true, "right"),
                new TableCellSpec(I($"{(mcTx ? x.Oip3SharePct : x.Iip3SharePct):F1}% (±{(mcTx ? x.Oip3SpanDb : x.Iip3SpanDb) * 0.5:F2})"), true, "right")
            }).ToList();
        sb.Append(Para(Pick("关键容差敏感器件（Top 8）", "Top Sensitive Stages (Top 8)"), "Heading2"));
        sb.Append(BuildTable(IsEnglish ? new[] { "#", "Stage", "Part", "Gain Share", "NF Share", $"{mcIp3Name} Share" } : new[] { "#", "器件名称", "型号", "Gain 占比", "NF 占比", $"{mcIp3Name} 占比" }, sensRows));

        // 9. Aggregated BOM & SWaP-C
        sb.Append(Para($"{sec++}. {Pick("聚合 BOM 物料与 SWaP-C 功耗 / 成本清单", "Aggregated BOM & SWaP-C Power / Cost Summary")}", "Heading1"));
        var bom = snap.BomGroups;
        var bomRows = new List<TableCellSpec[]>();
        int bi = 0;
        foreach (var b in bom)
        {
            bi++;
            bomRows.Add(new[]
            {
                new TableCellSpec(bi.ToString(Inv), false, "left"),
                new TableCellSpec(b.Vendor, false, "left"),
                new TableCellSpec($"{b.PartNumber} ({b.RepresentativeName})", true, "left"),
                new TableCellSpec(b.Kind.DisplayName(), false, "left"),
                new TableCellSpec(b.StageRefs, false, "left"),
                new TableCellSpec(b.Qty.ToString(Inv), true, "right"),
                new TableCellSpec(b.SpecSummary, false, "left"),
                new TableCellSpec(I($"{b.TotalDcPowerW:F2} W"), false, "right"),
                new TableCellSpec(I($"{b.TotalCost:F2}"), false, "right")
            });
        }
        int totalBomQty = bom.Sum(x => x.Qty);
        bomRows.Add(new[]
        {
            new TableCellSpec(Pick("合计", "Total"), true, "left", "F1F5F9"),
            new TableCellSpec("—", false, "left", "F1F5F9"),
            new TableCellSpec(Pick(I($"共 {bom.Count} 种型号 / {totalBomQty} 级"), I($"{bom.Count} parts / {totalBomQty} stages")), true, "left", "F1F5F9"),
            new TableCellSpec("", false, "left", "F1F5F9"),
            new TableCellSpec("", false, "left", "F1F5F9"),
            new TableCellSpec(totalBomQty.ToString(Inv), true, "right", "F1F5F9"),
            new TableCellSpec(sum.PaePct.HasValue ? Pick(I($"发射 PAE {sum.PaePct.Value:F1}%"), I($"TX PAE {sum.PaePct.Value:F1}%")) : "", false, "left", "F1F5F9"),
            new TableCellSpec(I($"{sum.TotalDcPowerW:F2} W"), true, "right", "F1F5F9"),
            new TableCellSpec(I($"{sum.TotalBomCost:F2}"), true, "right", "F1F5F9")
        });
        sb.Append(BuildTable(IsEnglish ? new[] { "#", "Vendor", "Part & Name", "Type", "RefDes", "Qty", "Key Specs", "Power", "Cost" } : new[] { "#", "厂商", "型号与名称", "类型", "位号", "数量", "典型参数", "小计功耗", "小计成本" }, bomRows));

        // A4 Landscape section properties
        sb.Append("""
                <w:sectPr>
                  <w:pgSz w:w="16838" w:h="11906" w:orient="landscape"/>
                  <w:pgMar w:top="720" w:right="720" w:bottom="720" w:left="720" w:header="400" w:footer="400" w:gutter="0"/>
                </w:sectPr>
              </w:body>
            </w:document>
            """);
        return sb.ToString();
    }
}
