using System.IO.Compression;
using System.Text;

namespace RFPlanner.Core.Export;

public static partial class WordReportExporter
{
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
}
