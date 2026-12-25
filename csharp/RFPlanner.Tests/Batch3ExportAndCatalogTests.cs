using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class Batch3ExportAndCatalogTests
{
    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryCleanupDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch { }
    }

    public static void RunAll()
    {
        RunTest("b3_unified_snapshot_html_word_excel_parity_ooxml_order_and_rapp_formula", () =>
        {
            string tmpDir = CreateWorkTempDir("b3exp");
            try
            {
                var proj = Presets.DualConversion20StageRx();
                // Create asymmetric port VSWR so WorstPortVswr > MaxVswrIn
                proj.Stages[0].VswrIn = 1.15;
                proj.Stages[^1].VswrOut = 2.65;
                // Add two stages with same part differing only in case to verify case-insensitive BOM aggregation
                proj.Stages[0].Vendor = "ADI";
                proj.Stages[0].PartNumber = "HMC8410";
                proj.Stages[0].DcVoltageV = 5.0;
                proj.Stages[0].DcCurrentMa = 65.0;
                proj.Stages[0].UnitCost = 100.0;
                var dupCaseStage = proj.Stages[0].Clone();
                dupCaseStage.Id = "dup-case-bom";
                dupCaseStage.Vendor = "adi";
                dupCaseStage.PartNumber = "hmc8410";
                proj.Stages.Insert(1, dupCaseStage);

                proj.Config.DesignNotes = "第一行架构说明\n第二行关键约束";
                proj.Config.EnableCompressionPropagation = true;
                proj.Config.InputPowerDbm = -15.0; // drive downstream amps into soft Rapp compression

                var eval = CascadeEngine.EvaluateChain(proj);
                var snap = EngineeringReportSnapshot.Build(proj, eval, spurMaxOrderOverride: 9);

                // BOM case-insensitive merge
                var hmcBom = snap.BomGroups.Where(b => b.PartNumber.Equals("HMC8410", StringComparison.OrdinalIgnoreCase)).ToList();
                Assert(hmcBom.Count == 1 && hmcBom[0].Qty == 2, $"Expected case-insensitive BOM merge to Qty=2, got count={hmcBom.Count}");

                string htmlPath = Path.Combine(tmpDir, "report.html");
                string docxPath = Path.Combine(tmpDir, "proposal.docx");
                string xlsxPath = Path.Combine(tmpDir, "budget.xlsx");
                string singleDocxPath = Path.Combine(tmpDir, "single.docx");

                var prevCulture = Thread.CurrentThread.CurrentCulture;
                try
                {
                    // Run under comma-decimal culture to prove InvariantCulture across all exporters
                    Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                    ReportExporter.ExportReviewReportHtml(htmlPath, proj, eval, spurMaxOrderOverride: 9);
                    WordReportExporter.ExportProposalDocx(docxPath, proj, eval, spurMaxOrderOverride: 9);
                    ExcelExporter.ExportWorkbookXlsx(xlsxPath, proj, eval);
                    WordReportExporter.ExportSingleDiagramDocx(singleDocxPath, "单图测试", "副标题", Array.Empty<byte>());
                }
                finally
                {
                    Thread.CurrentThread.CurrentCulture = prevCulture;
                }

                // 1. HTML checks: unique SVG marker IDs & WorstPortVswr parity
                string html = File.ReadAllText(htmlPath, Encoding.UTF8);
                Assert(html.Contains("id=\"brief-arrow\"") && html.Contains("id=\"det-arrow\""),
                    "HTML embedded SVGs must use distinct marker IDs (brief-arrow / det-arrow)");
                Assert(!html.Contains("id=\"arrow\""), "HTML must not contain duplicate unprefixed id=\"arrow\"");
                string expectedVswr = snap.WorstVswr.ToString("F2", CultureInfo.InvariantCulture) + ":1";
                Assert(html.Contains(expectedVswr), $"HTML report must show WorstPortVswr {expectedVswr}");

                // 2. Word OOXML strict schema element ordering & <w:br/> line breaks
                using (var zip = ZipFile.OpenRead(docxPath))
                {
                    string stylesXml = new StreamReader(zip.GetEntry("word/styles.xml")!.Open(), Encoding.UTF8).ReadToEnd();
                    string docXml = new StreamReader(zip.GetEntry("word/document.xml")!.Open(), Encoding.UTF8).ReadToEnd();
                    XDocument.Parse(stylesXml);
                    XDocument.Parse(docXml);

                    int bdrIdx = stylesXml.IndexOf("<w:pBdr>", StringComparison.Ordinal);
                    int h1Idx = stylesXml.IndexOf("w:styleId=\"Heading1\"", StringComparison.Ordinal);
                    int h1SpIdx = stylesXml.IndexOf("<w:spacing", h1Idx, StringComparison.Ordinal);
                    Assert(bdrIdx > h1Idx && bdrIdx < h1SpIdx, "Heading1 OOXML schema requires <w:pBdr> before <w:spacing>");

                    Assert(!docXml.Contains("<w:jc w:val=\"center\"/><w:spacing"), "OOXML schema requires <w:spacing> before <w:jc>");
                    Assert(!docXml.Contains("<w:jc w:val=\"left\"/><w:spacing"), "OOXML schema requires <w:spacing> before <w:jc>");
                    Assert(!docXml.Contains("<w:jc w:val=\"right\"/><w:spacing"), "OOXML schema requires <w:spacing> before <w:jc>");
                    Assert(!docXml.Contains("<w:tblLayout w:type=\"autofit\"/>\n        <w:tblBorders>")
                        && docXml.IndexOf("<w:tblBorders>", StringComparison.Ordinal) < docXml.IndexOf("<w:tblLayout", StringComparison.Ordinal),
                        "OOXML schema requires <w:tblBorders> before <w:tblLayout>");
                    Assert(!docXml.Contains("<w:tblHeader/><w:cantSplit/>"), "OOXML canonical order requires <w:cantSplit/> before <w:tblHeader/>");
                    Assert(docXml.Contains("第一行架构说明</w:t><w:br/><w:t xml:space=\"preserve\">第二行关键约束"),
                        "Multi-line DesignNotes in Word must emit <w:br/>");
                }
                Assert(File.Exists(singleDocxPath) && !Directory.GetFiles(tmpDir, "*.tmp").Any(),
                    "ExportSingleDiagramDocx must leave zero temp files");

                // 3. Excel checks: live Rapp compression formula + TX Sheet 1 metric
                using (var zip = ZipFile.OpenRead(xlsxPath))
                {
                    string sheet2Xml = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open(), Encoding.UTF8).ReadToEnd();
                    XDocument.Parse(sheet2Xml);
                    Assert(sheet2Xml.Contains("LOG10(1+(10^0.2-1)*10^("),
                        "Compressed chain in Excel Sheet 2 must emit live Rapp compression formula");
                }

                // TX Excel Sheet 1 check
                var txProj = Presets.DualConversionTx();
                var txEval = CascadeEngine.EvaluateChain(txProj);
                string txXlsx = Path.Combine(tmpDir, "tx.xlsx");
                ExcelExporter.ExportWorkbookXlsx(txXlsx, txProj, txEval);
                using (var zip = ZipFile.OpenRead(txXlsx))
                {
                    string sheet1Xml = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(), Encoding.UTF8).ReadToEnd();
                    XDocument.Parse(sheet1Xml);
                    Assert(sheet1Xml.Contains("输出噪密 (dBm/Hz)") && !sheet1Xml.Contains("接收灵敏度 (dBm)"),
                        "TX Excel Sheet 1 must display Output Noise Density instead of RX Sensitivity");
                }
            }
            finally
            {
                TryCleanupDir(tmpDir);
            }
        });

        RunTest("b3_drawio_and_custom_diagram_xml_safety_newlines_negative_bounds_and_subblock", () =>
        {
            var proj = Presets.BlankChain();
            proj.Config.Name = "测试\u0001链路";
            proj.Stages[0].Name = "Amp\u000BLine1\nLine2";
            var eval = CascadeEngine.EvaluateChain(proj);

            var prevCulture = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                string briefDrawio = DiagramExporter.RenderDrawioXml(proj, eval, detailed: false);
                string detDrawio = DiagramExporter.RenderDrawioXml(proj, eval, detailed: true);
                XDocument.Parse(briefDrawio);
                XDocument.Parse(detDrawio);

                Assert(briefDrawio.Contains("&#xa;") && detDrawio.Contains("&#xa;"),
                    "Draw.io multi-line attribute values must encode newlines as &#xa;");
                Assert(!detDrawio.Contains(",0 dBm"),
                    "Draw.io numeric formatting must use InvariantCulture even under fr-FR");
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prevCulture;
            }

            // Custom diagram with negative coordinates, duplicate node ID, control char, and SubBlock ParamText
            var doc = new CustomDiagramDocument
            {
                Title = "负坐标\u0002框图",
                ShowGroups = true,
                Nodes = new List<DiagramNode>
                {
                    new() { Id = "n1", Symbol = DiagramSymbolKind.SubBlock, Title = "发射子模块", Subtitle = "TX-MOD", ParamText = "G +25 dB / P1 34 dBm", X = -120, Y = -60, Width = 140, Height = 72 },
                    new() { Id = "n1", Symbol = DiagramSymbolKind.Lna, Title = "重复ID节点", X = 120, Y = 120, Width = 100, Height = 64 }
                },
                Groups = new List<DiagramGroupBox>
                {
                    new() { Id = "g1", Title = "前端\n分组", X = -140, Y = -80, Width = 180, Height = 120, ColorKey = "blue" }
                },
                Wires = new List<DiagramWire>
                {
                    new() { Id = "w1", FromNodeId = "n1", ToNodeId = "n1", Label = "RF <1>" }
                }
            };

            string svg = CustomDiagramExporter.RenderSvg(doc);
            string drawio = CustomDiagramExporter.RenderDrawioXml(doc);
            XDocument.Parse(svg);
            XDocument.Parse(drawio);

            Assert(svg.Contains("G +25 dB / P1 34 dBm"), "SubBlock ParamText must render in CustomDiagram SVG");
            var (minX, minY, w, h) = CustomDiagramExporter.ComputeContentRect(doc);
            Assert(minX < -140 && minY < -80 && w > 0 && h > 0, $"Negative coordinates must expand viewBox origin: ({minX},{minY},{w},{h})");
            Assert(!drawio.Contains("html=1;"), "CustomDiagram Draw.io export must use html=0 everywhere to prevent HTML tag mangling");
            Assert(drawio.Contains("前端&#xa;分组"), "Group multi-line title in Draw.io must use &#xa;");
        });

        RunTest("b3_builtin_catalog_physics_and_metadata_invariants", () =>
        {
            var entries = ComponentLibrary.BuiltinBroadbandCatalog().Entries;
            Assert(entries.Count >= 60, $"Expected rich built-in catalog, got {entries.Count}");

            // 1. Specific datasheet step / coupling / slope calibrations
            var hmc1119 = entries.First(e => e.Id == "lib-hmc1119");
            var pe43711 = entries.First(e => e.Id == "lib-pe43711");
            AssertNear(hmc1119.Stage.AttenStepDb, 0.25, 1e-6, "HMC1119 step");
            AssertNear(pe43711.Stage.AttenStepDb, 0.25, 1e-6, "PE43711 step");

            var cpl20 = entries.First(e => e.Id == "lib-cpl20");
            var markiC20 = entries.First(e => e.Id == "lib-marki-c200226");
            AssertNear(cpl20.Stage.CouplerCouplingDb, 20.0, 1e-6, "CPL-20dB coupling");
            AssertNear(markiC20.Stage.CouplerCouplingDb, 20.0, 1e-6, "C20-0226 coupling");

            AssertNear(entries.First(e => e.Id == "lib-mcl-eqy2").Stage.EqualizerSlopeDb, 2.1, 1e-6, "EQY-2 slope");
            AssertNear(entries.First(e => e.Id == "lib-eqy4").Stage.EqualizerSlopeDb, 4.0, 1e-6, "EQY-4 slope");
            AssertNear(entries.First(e => e.Id == "lib-eqy6").Stage.EqualizerSlopeDb, 6.0, 1e-6, "EQY-6 slope");
            AssertNear(entries.First(e => e.Id == "lib-mcl-eqy8").Stage.EqualizerSlopeDb, 8.3, 1e-6, "EQY-8 slope");
            AssertNear(entries.First(e => e.Id == "lib-mcl-eqy10").Stage.EqualizerSlopeDb, 10.2, 1e-6, "EQY-10 slope");

            // 2. Global physical invariants across ALL built-in entries
            foreach (var e in entries)
            {
                var st = e.Stage;
                if (st.Kind.IsPassive())
                {
                    Assert(st.GainDb <= 0.0, $"{e.Id} ({st.PartNumber}): passive GainDb must be <= 0, got {st.GainDb}");
                    if (st.Op1dbDbm.HasValue && st.MaxPinDbm.HasValue)
                    {
                        Assert(st.Op1dbDbm.Value <= st.MaxPinDbm.Value + st.GainDb + 1e-6,
                            $"{e.Id} ({st.PartNumber}): passive Op1dbDbm ({st.Op1dbDbm}) exceeds MaxPinDbm + GainDb ({st.MaxPinDbm + st.GainDb})");
                    }
                    if (st.Kind == StageKind.Attenuator && st.AttenuatorType == AttenuatorType.Fixed)
                    {
                        Assert(st.Oip3Dbm == null && st.Op1dbDbm == null,
                            $"{e.Id} ({st.PartNumber}): fixed resistive pad should be linear passive");
                    }
                }
                if (st.Kind == StageKind.Amplifier && st.Oip3Dbm.HasValue && st.Oip2Dbm.HasValue)
                {
                    Assert(st.Oip2Dbm.Value >= st.Oip3Dbm.Value + 10.0,
                        $"{e.Id} ({st.PartNumber}): Amplifier OIP2 ({st.Oip2Dbm}) too close to or below OIP3 ({st.Oip3Dbm})");
                }
            }
        });
    }
}
