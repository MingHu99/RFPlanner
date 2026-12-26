using System.IO.Compression;
using System.Numerics;
using System.Xml.Linq;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class DiagramAndFilterTests
{
    public static void RunAll()
    {
        RunTest("rf_units_conversion_precision_and_roundtrip", () =>
        {
            // Power conversions @ 50 Ohm: 0 dBm = 1 mW = -30 dBW = 106.9897 dBuV = 0.2236068 Vrms = 0.6324555 Vpp
            AssertNear(RfUnits.FromDbm(0.0, PowerPlotUnit.Dbm, 50.0), 0.0, 1e-9, "0 dBm");
            AssertNear(RfUnits.FromDbm(0.0, PowerPlotUnit.Dbw, 50.0), -30.0, 1e-9, "0 dBm -> dBW");
            AssertNear(RfUnits.FromDbm(0.0, PowerPlotUnit.Mw, 50.0), 1.0, 1e-9, "0 dBm -> mW");
            AssertNear(RfUnits.FromDbm(0.0, PowerPlotUnit.Dbuv, 50.0), 106.989700043, 1e-5, "0 dBm -> dBuV @ 50 Ohm");
            AssertNear(RfUnits.FromDbm(0.0, PowerPlotUnit.Dbuv, 75.0), 108.750612634, 1e-5, "0 dBm -> dBuV @ 75 Ohm");
            AssertNear(RfUnits.FromDbm(0.0, PowerPlotUnit.Vrms, 50.0), Math.Sqrt(0.05), 1e-7, "0 dBm -> Vrms @ 50 Ohm");
            AssertNear(RfUnits.FromDbm(0.0, PowerPlotUnit.Vpp, 50.0), 2.0 * Math.Sqrt(2.0) * Math.Sqrt(0.05), 1e-7, "0 dBm -> Vpp @ 50 Ohm");

            foreach (var u in RfUnits.AllPowerUnits)
            {
                double fwd = RfUnits.FromDbm(-37.5, u, 50.0);
                double back = RfUnits.ToDbm(fwd, u, 50.0);
                AssertNear(back, -37.5, 1e-5, $"Round-trip dBm <-> {u}");
            }

            // Gain & NF & S-Param & Group Delay units
            AssertNear(RfUnits.FromGainDb(20.0, GainPlotUnit.VoltageRatio), 10.0, 1e-7, "20 dB -> 10 V/V");
            AssertNear(RfUnits.FromGainDb(20.0, GainPlotUnit.PowerRatio), 100.0, 1e-7, "20 dB -> 100 W/W");
            AssertNear(RfUnits.FromNfDb(0.0, NfPlotUnit.Kelvin), 0.0, 1e-9, "0 dB NF -> 0 K");
            AssertNear(RfUnits.FromNfDb(3.010299957, NfPlotUnit.Kelvin), 290.0, 1e-3, "3.01 dB NF -> 290 K");
            AssertNear(RfUnits.FromNfDb(3.010299957, NfPlotUnit.Factor), 2.0, 1e-5, "3.01 dB NF -> F=2");
            AssertNear(RfUnits.FromSParamDb(-20.0, SParamMagUnit.Linear), 0.1, 1e-7, "-20 dB -> 0.1 |S|");
            AssertNear(RfUnits.FromGroupDelayNs(1.25, GroupDelayUnit.Ps), 1250.0, 1e-6, "1.25 ns -> 1250 ps");

            // Micro-scale adaptive formatting must preserve scientific precision rather than collapsing to "0.0"
            double mwAtMinus55 = RfUnits.FromDbm(-55.0, PowerPlotUnit.Mw, 50.0);
            string fmtSmall = RfUnits.FormatPointValue(mwAtMinus55, adaptive: true);
            Assert(fmtSmall.Contains("e-6", StringComparison.OrdinalIgnoreCase) && !fmtSmall.StartsWith("0.0"),
                $"Expected scientific format for -55 dBm in mW, got '{fmtSmall}'");
        });

        RunTest("custom_diagram_blank_import_auto_arrange_export_and_persistence", () =>
        {
            // 1. Blank canvas creation & symbol catalog completeness (no ADC/DAC)
            var blank = CustomDiagramEngine.CreateBlank("自定义接收机框图");
            Assert(blank.Nodes.Count == 0 && blank.Wires.Count == 0, "Blank diagram must start empty");
            Assert(DiagramSymbolCatalog.All.Count >= 24, $"Expected >= 24 standard RF icons, got {DiagramSymbolCatalog.All.Count}");

            // 2. Chain import produces nodes, wires, explicit editable group boxes, and LO source linked to Mixer on ONE razor-straight row
            var rx = Presets.Broadband2To18GHzRx();
            var ev = CascadeEngine.EvaluateChain(rx);
            var imported = CustomDiagramEngine.ImportFromChain(rx, ev);
            Assert(imported.Nodes.Count == ev.Stages.Count + 3, $"Expected 8 stages + RF IN + RF OUT + 1 LO = 11 nodes, got {imported.Nodes.Count}");
            Assert(imported.Groups.Count >= 4, $"Expected explicit editable group boxes (射频前端/增益控制/下变频/中频通道), got {imported.Groups.Count}");
            var rfGroupBox = imported.Groups.First(g => g.Title.Contains("射频前端"));
            rfGroupBox.Width += 120.0; // User manually resizes box
            Assert(rfGroupBox.Width >= 400.0, "Group box dimensions must be freely editable");
            var impRfNodes = imported.Nodes.Where(n => n.Symbol != DiagramSymbolKind.LoSource).ToList();
            double row0Cy = impRfNodes[0].Y + impRfNodes[0].Height * 0.5;
            foreach (var rn in impRfNodes)
                AssertNear(rn.Y + rn.Height * 0.5, row0Cy, 1e-6, $"All 8-stage RX main nodes must share exact horizontal centerline (node {rn.Title})");
            Assert(imported.Wires.Where(w => w.Kind == DiagramWireKind.RfSignal).All(w => w.FromPort == DiagramPortSide.Right && w.ToPort == DiagramPortSide.Left),
                "All RF chain wires on single row must connect Right->Left cleanly");
            var impLoWire = imported.Wires.First(w => w.Kind == DiagramWireKind.LoFeed);
            Assert(impLoWire.FromPort == DiagramPortSide.Top && impLoWire.ToPort == DiagramPortSide.Bottom,
                "Imported mixer LO feed must point Top->Bottom into Mixer");
            var impLoNode = imported.Nodes.First(n => n.Id == impLoWire.FromNodeId);
            var impMixNode = imported.Nodes.First(n => n.Id == impLoWire.ToNodeId);
            AssertNear(impLoNode.X + impLoNode.Width * 0.5, impMixNode.X + impMixNode.Width * 0.5, 1e-6,
                "LO center X must match Mixer center X exactly (zero horizontal kink)");

            // 2b. Long 19-stage Dual-Conversion chain wraps cleanly across rows with Right->Left gutter wires (no backward cut-through)
            var dualRx = Presets.DualConversion20StageRx();
            var dualImported = CustomDiagramEngine.ImportFromChain(dualRx, CascadeEngine.EvaluateChain(dualRx));
            Assert(dualImported.Wires.Where(w => w.Kind == DiagramWireKind.RfSignal).All(w => w.FromPort == DiagramPortSide.Right && w.ToPort == DiagramPortSide.Left),
                "Multi-row wrapped RF chain wires must always exit Right and enter Left cleanly through inter-row gutter");

            // 3. Messy hand-drawn topology with parallel branch + LO + isolated node -> AutoArrange produces clean non-overlapping DAG
            var messy = CustomDiagramEngine.CreateBlank("乱序测试");
            var nIn = new DiagramNode { Id = "in", Symbol = DiagramSymbolKind.Antenna, Title = "ANT", X = 900, Y = 500, Width = 92, Height = 78 };
            var nSpl = new DiagramNode { Id = "spl", Symbol = DiagramSymbolKind.Splitter, Title = "SPL", X = 120, Y = 40, Width = 104, Height = 78 };
            var nLna1 = new DiagramNode { Id = "lna1", Symbol = DiagramSymbolKind.Lna, Title = "LNA-A", X = 50, Y = 300, Width = 104, Height = 78 };
            var nLna2 = new DiagramNode { Id = "lna2", Symbol = DiagramSymbolKind.Lna, Title = "LNA-B", X = 40, Y = 310, Width = 104, Height = 78 };
            var nMix = new DiagramNode { Id = "mix", Symbol = DiagramSymbolKind.Mixer, Title = "MIX", X = 200, Y = 200, Width = 104, Height = 78 };
            var nLo = new DiagramNode { Id = "lo", Symbol = DiagramSymbolKind.LoSource, Title = "LO", X = 800, Y = 50, Width = 96, Height = 78 };
            var nIso = new DiagramNode { Id = "iso", Symbol = DiagramSymbolKind.Isolator, Title = "ISO", X = 210, Y = 205, Width = 104, Height = 78 };
            messy.Nodes.AddRange([nIn, nSpl, nLna1, nLna2, nMix, nLo, nIso]);
            messy.Wires.AddRange([
                new DiagramWire { Id = "w1", FromNodeId = "in", ToNodeId = "spl", Kind = DiagramWireKind.RfSignal },
                new DiagramWire { Id = "w2", FromNodeId = "spl", ToNodeId = "lna1", Kind = DiagramWireKind.RfSignal },
                new DiagramWire { Id = "w3", FromNodeId = "spl", ToNodeId = "lna2", Kind = DiagramWireKind.RfSignal },
                new DiagramWire { Id = "w4", FromNodeId = "lna1", ToNodeId = "mix", Kind = DiagramWireKind.RfSignal },
                new DiagramWire { Id = "w5", FromNodeId = "lo", ToNodeId = "mix", Kind = DiagramWireKind.LoFeed }
            ]);

            CustomDiagramEngine.AutoArrange(messy);
            Assert(nIn.X < nSpl.X && nSpl.X < nLna1.X && nLna1.X < nMix.X,
                $"Topological left-to-right order violated: in={nIn.X}, spl={nSpl.X}, lna1={nLna1.X}, mix={nMix.X}");
            AssertNear(nLna1.X, nLna2.X, 1e-6, "Parallel branches from splitter must share the same column");
            Assert(Math.Abs(nLna1.Y - nLna2.Y) >= 90.0, "Parallel branches must not vertically overlap");
            Assert(nLo.Y > nMix.Y + nMix.Height, "LO source must be positioned cleanly beneath its target Mixer");
            double mixCx = nMix.X + nMix.Width * 0.5;
            double loCx = nLo.X + nLo.Width * 0.5;
            Assert(Math.Abs(mixCx - loCx) <= 20.0, $"LO center ({loCx}) must align under Mixer center ({mixCx})");
            var loWire = messy.Wires.First(w => w.Id == "w5");
            Assert(loWire.FromPort == DiagramPortSide.Top && loWire.ToPort == DiagramPortSide.Bottom, "LO wire must auto-route Top->Bottom");

            // Zero pairwise bounding-box overlaps across ALL 7 nodes (including isolated node)
            for (int i = 0; i < messy.Nodes.Count; i++)
            {
                for (int j = i + 1; j < messy.Nodes.Count; j++)
                {
                    var a = messy.Nodes[i];
                    var b = messy.Nodes[j];
                    bool overlap = a.X < b.X + b.Width && a.X + a.Width > b.X && a.Y < b.Y + b.Height && a.Y + a.Height > b.Y;
                    Assert(!overlap, $"AutoArrange produced overlap between {a.Id} and {b.Id}");
                }
            }

            // 4. SVG & Draw.io export + .rfp.json save/load round-trip
            string svg = CustomDiagramExporter.RenderSvg(messy);
            Assert(svg.Contains("<svg") && svg.Contains("</svg>") && svg.Contains("LNA-A"), "Custom SVG export invalid");
            string drawio = CustomDiagramExporter.RenderDrawioXml(messy);
            Assert(drawio.Contains("<mxfile") && drawio.Contains("</mxfile>") && drawio.Contains("LNA-A"), "Custom Draw.io export invalid");

            string tmpPath = Path.Combine(WorkspacePaths.ExportsDir(), ".test_custom_diag_" + Guid.NewGuid().ToString("N")[..6] + ".rfp.json");
            try
            {
                rx.CustomDiagram = messy;
                ProjectStorage.SaveProject(tmpPath, rx);
                var loaded = ProjectStorage.LoadProject(tmpPath);
                Assert(loaded.CustomDiagram != null && loaded.CustomDiagram.Nodes.Count == messy.Nodes.Count && loaded.CustomDiagram.Wires.Count == messy.Wires.Count,
                    "CustomDiagram must survive .rfp.json save/load round-trip");
            }
            finally
            {
                if (File.Exists(tmpPath)) File.Delete(tmpPath);
            }
        });

        RunTest("round8_power_digital_symbols_autofit_groups_word_exports_and_expanded_vendor_library", () =>
        {
            // 1. Catalog includes 4th category (Power / Digital Control) with 8 new symbols & no ADC/DAC
            var powerDigital = DiagramSymbolCatalog.All.Where(m => m.Category == "电源 / 数字控制").ToList();
            Assert(powerDigital.Count == 8, $"Expected 8 Power/Digital symbols, got {powerDigital.Count}");
            Assert(!DiagramSymbolCatalog.All.Any(m => m.PaletteLabel.Contains("ADC", StringComparison.OrdinalIgnoreCase) || m.PaletteLabel.Contains("DAC", StringComparison.OrdinalIgnoreCase)),
                "Symbol catalog must NOT contain ADC/DAC");

            // 2. Isolator (arrow rect) & Circulator (concentric r=7.5 arc) + PowerRail + 10 group colors SVG/DrawIO
            var doc = CustomDiagramEngine.CreateBlank("射频+电源+控制架构测试");
            doc.Nodes.AddRange([
                new DiagramNode { Id = "n1", Symbol = DiagramSymbolKind.Isolator, Title = "隔离器", Group = "射频前端", X = 100, Y = 140, Width = 104, Height = 78 },
                new DiagramNode { Id = "n2", Symbol = DiagramSymbolKind.Circulator, Title = "环形器", Group = "射频前端", X = 260, Y = 140, Width = 104, Height = 78 },
                new DiagramNode { Id = "n3", Symbol = DiagramSymbolKind.DcDcConv, Title = "二次电源", Group = "电源管理", X = 100, Y = 280, Width = 108, Height = 78 },
                new DiagramNode { Id = "n4", Symbol = DiagramSymbolKind.McuCtrl, Title = "主控 MCU", Group = "数字控制", X = 260, Y = 280, Width = 108, Height = 78 }
            ]);
            doc.Wires.Add(new DiagramWire { Id = "w1", FromNodeId = "n3", FromPort = DiagramPortSide.Right, ToNodeId = "n4", ToPort = DiagramPortSide.Left, Kind = DiagramWireKind.PowerRail, Label = "+5V" });
            CustomDiagramEngine.RefitExplicitGroups(doc);
            Assert(doc.Groups.Count == 3, $"Expected 3 explicit groups, got {doc.Groups.Count}");
            var pwrGrp = doc.Groups.First(g => g.Title == "电源管理");
            var ctrlGrp = doc.Groups.First(g => g.Title == "数字控制");
            Assert(pwrGrp.ColorKey == "red", $"Expected red color for 电源管理, got {pwrGrp.ColorKey}");
            Assert(ctrlGrp.ColorKey == "teal", $"Expected teal color for 数字控制, got {ctrlGrp.ColorKey}");

            // Live AutoFit: expand when inner node moves right, shrink when it moves back, lock when AutoFit=false
            var rfGrp = doc.Groups.First(g => g.Title == "射频前端");
            double origW = rfGrp.Width;
            doc.Nodes[1].X += 120.0;
            CustomDiagramEngine.RefitAutoFitGroups(doc);
            AssertNear(rfGrp.Width, origW + 120.0, 1e-6, "AutoFit group must expand live with member node");
            doc.Nodes[1].X -= 120.0;
            CustomDiagramEngine.RefitAutoFitGroups(doc);
            AssertNear(rfGrp.Width, origW, 1e-6, "AutoFit group must shrink back when member node returns");
            rfGrp.AutoFit = false;
            doc.Nodes[1].X += 100.0;
            CustomDiagramEngine.RefitAutoFitGroups(doc);
            AssertNear(rfGrp.Width, origW, 1e-6, "Locked (AutoFit=false) group must preserve custom size");

            string svg = CustomDiagramExporter.RenderSvg(doc);
            Assert(svg.Contains("A7.5,7.5 0 1,1"), "Circulator SVG must use concentric r=7.5 arc");
            Assert(svg.Contains("url(#arr-pwr)") && svg.Contains("#DC2626"), "PowerRail wire must render crimson power arrow in SVG");
            Assert(svg.Contains("#FEF2F2") && svg.Contains("#F0FDFA"), "New red/teal group box colors must render in SVG");

            // 3. WordReportExporter: Proposal with customDiagramPng + ExportSingleDiagramDocx + CF_HTML byte-offset verification
            var rx = Presets.Broadband2To18GHzRx();
            rx.CustomDiagram = doc;
            var ev = CascadeEngine.EvaluateChain(rx);
            var (cfHtml, plainTsv) = WordReportExporter.BuildCascadeWordClipboard(rx, ev);
            Assert(plainTsv.Contains("S1") && plainTsv.Contains("HMC902LP3E"), "Plain TSV clipboard missing stage data");
            var cfBytes = System.Text.Encoding.UTF8.GetBytes(cfHtml);
            int ParseHeaderInt(string key)
            {
                string prefix = key + ":";
                var line = cfHtml.Split("\r\n").First(l => l.StartsWith(prefix));
                return int.Parse(line[prefix.Length..]);
            }
            int startHtml = ParseHeaderInt("StartHTML");
            int endHtml = ParseHeaderInt("EndHTML");
            int startFrag = ParseHeaderInt("StartFragment");
            int endFrag = ParseHeaderInt("EndFragment");
            Assert(endHtml == cfBytes.Length, $"CF_HTML EndHTML ({endHtml}) must match exact UTF-8 byte length ({cfBytes.Length})");
            string htmlSlice = System.Text.Encoding.UTF8.GetString(cfBytes, startHtml, endHtml - startHtml);
            string fragSlice = System.Text.Encoding.UTF8.GetString(cfBytes, startFrag, endFrag - startFrag);
            Assert(htmlSlice.StartsWith("<!DOCTYPE html>") && htmlSlice.EndsWith("</html>"), "CF_HTML StartHTML/EndHTML slice mismatch");
            Assert(fragSlice.StartsWith("<div") && fragSlice.EndsWith("</div>") && fragSlice.Contains("HMC902LP3E"), "CF_HTML StartFragment/EndFragment slice mismatch");

            byte[] dummyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=");
            string tmpDir = Path.Combine(WorkspacePaths.ExportsDir(), ".test_r8_" + Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(tmpDir);
            try
            {
                string propPath = Path.Combine(tmpDir, "prop_custom.docx");
                WordReportExporter.ExportProposalDocx(propPath, rx, ev, null, null, null, dummyPng, dummyPng, dummyPng);
                using (var zip = ZipFile.OpenRead(propPath))
                {
                    Assert(zip.GetEntry("word/media/custom_diagram.png") != null, "Proposal DOCX must embed custom_diagram.png");
                    using var sr = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
                    var xdoc = XDocument.Parse(sr.ReadToEnd());
                    Assert(xdoc.Root != null);
                }

                string singlePath = Path.Combine(tmpDir, "single_diag.docx");
                WordReportExporter.ExportSingleDiagramDocx(singlePath, doc.Title, "测试副标题", dummyPng, doc);
                using (var zip = ZipFile.OpenRead(singlePath))
                {
                    Assert(zip.GetEntry("word/media/brief_diagram.png") != null, "Single-diagram DOCX missing image");
                    using var sr = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
                    string xml = sr.ReadToEnd();
                    var xdoc = XDocument.Parse(xml);
                    Assert(xdoc.Root != null && xml.Contains("主控 MCU") && xml.Contains("二次电源"), "Single-diagram DOCX missing module table");
                }

                string tplPath = Path.Combine(tmpDir, "template.csv");
                ComponentLibrary.ExportCsvTemplate(tplPath);
                Assert(File.Exists(tplPath) && File.ReadAllText(tplPath).Contains("Vendor,PartNumber,Name,Kind"), "CSV template missing header");
            }
            finally
            {
                if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true);
            }

            // 4. Built-in Presets & Library Filters have passband/rejection defaults + Expanded Real Vendor Catalog
            var dual = Presets.DualConversion20StageRx();
            Assert(dual.Stages.Where(st => st.Kind == StageKind.Filter).All(st => st.FilterRejectionDb is > 0),
                "All built-in DualConversion20StageRx filters must have FilterRejectionDb populated");

            var catalog = ComponentLibrary.BuiltinBroadbandCatalog();
            Assert(catalog.Entries.Count >= 135, $"Expected expanded catalog >= 135 verified parts, got {catalog.Entries.Count}");
            Assert(catalog.Entries.Select(e => e.Id).Distinct(StringComparer.Ordinal).Count() == catalog.Entries.Count,
                "Built-in library must NOT contain duplicate Entry IDs");
            foreach (string vendor in new[] { "TI", "ADI", "Mini-Circuits", "Marki", "Qorvo", "pSemi", "MACOM", "Skyworks", "芯谷微电子", "中电宏业", "国博电子", "臻镭科技" })
                Assert(catalog.Entries.Any(e => e.Vendor == vendor), $"Missing expected vendor in built-in library: {vendor}");
            foreach (string pn in new[] { "TRF37D73", "TRF37C75", "HMC8410", "HMC998A", "ADRF5024", "QPL9057", "TGL2201", "PGA-103+", "LFCN-3800+", "BFCN-3600+", "M1-0218", "MM1-0626H", "PE43712", "MAAL-011130", "SKY67151-396LF", "IPA-0607H", "IPA-1315B", "ZDH9160", "ZDH9098", "ZDE2220", "F235", "GMB2314" })
                Assert(catalog.Entries.Any(e => e.Stage.PartNumber == pn), $"Missing verified datasheet part: {pn}");
            Assert(catalog.Entries.Where(e => e.Stage.Kind.IsPassive()).All(e => e.Stage.GainDb <= 0.0 && e.Stage.NfDb >= 0.0),
                "All built-in passive components must satisfy GainDb <= 0 and NfDb >= 0");
            Assert(catalog.Entries.Where(e => e.Stage.Kind == StageKind.Filter).All(e => e.Stage.FilterRejectionDb is > 0),
                "All built-in library Filter entries must have FilterRejectionDb populated");
        });

        RunTest("42. Domestic 25°C Default Ambient Temp (298.15K) & LO Candidate Solver", () =>
        {
            AssertNear(CascadeEngine.T0Kelvin, 290.0, 1e-6, "IEEE Noise Figure reference T0 must stay 290 K");
            AssertNear(CascadeEngine.DefaultAmbientTempK, 298.15, 1e-6, "Domestic default ambient temp must be 25.0°C (298.15 K)");
            AssertNear(new SystemConfig().TemperatureK, 298.15, 1e-6, "SystemConfig default temp must be 298.15 K");
            AssertNear(Presets.BlankChain().Config.TemperatureK, 298.15, 1e-6, "BlankChain default temp 25°C");
            AssertNear(Presets.Broadband2To18GHzRx().Config.TemperatureK, 298.15, 1e-6, "Rx preset default temp 25°C");
            AssertNear(Presets.RfFrontendMatrix().Config.TemperatureK, 298.15, 1e-6, "Matrix preset default temp 25°C");
            AssertNear(Presets.DualConversion20StageRx().Config.TemperatureK, 298.15, 1e-6, "DualConv preset default temp 25°C");
            AssertNear(Presets.Broadband2To18GHzTx().Config.TemperatureK, 298.15, 1e-6, "Tx preset default temp 25°C");

            // Downconversion LO candidates for 10000 -> 1200 MHz: 11200 (HighSideDown) & 8800 (LowSideDown)
            var downCands = SpurEngine.ComputeLoCandidates(10000.0, 1200.0);
            Assert(downCands.Count == 2, $"Expected 2 downconversion LO candidates, got {downCands.Count}");
            Assert(downCands[0].Mode == MixerMode.HighSideDown && Math.Abs(downCands[0].LoFreqMhz - 11200.0) < 0.01, "High-side LO should be 11200 MHz");
            Assert(downCands[1].Mode == MixerMode.LowSideDown && Math.Abs(downCands[1].LoFreqMhz - 8800.0) < 0.01, "Low-side LO should be 8800 MHz");

            // Upconversion LO candidates for 1200 -> 10000 MHz: 8800 (UpConvert) & 11200 (UpConvertDiff high-side difference)
            var upCands = SpurEngine.ComputeLoCandidates(1200.0, 10000.0);
            Assert(upCands.Count == 2, $"Expected 2 upconversion LO candidates, got {upCands.Count}");
            Assert(upCands[0].Mode == MixerMode.UpConvert && Math.Abs(upCands[0].LoFreqMhz - 8800.0) < 0.01, "UpConvert LO should be 8800 MHz");
            Assert(upCands[1].Mode == MixerMode.UpConvertDiff && Math.Abs(upCands[1].LoFreqMhz - 11200.0) < 0.01, "Difference-mode high-side upconvert LO should be 11200 MHz");
            foreach (var c in downCands)
                AssertNear(SpurEngine.ComputeOutputFreq(10000.0, c.LoFreqMhz, c.Mode), 1200.0, 0.05, $"Down candidate {c.Mode} maps to 1200 MHz");
            foreach (var c in upCands)
                AssertNear(SpurEngine.ComputeOutputFreq(1200.0, c.LoFreqMhz, c.Mode), 10000.0, 0.05, $"Up candidate {c.Mode} maps to 10000 MHz");
        });

        RunTest("43. Phase 1 RF Physics, Folded Image, SFB Sweep, S2P Cascade, Diagram Sync & Live Excel Formulas", () =>
        {
            // 1. Folded image band when LO < IF (RF 22 GHz, LO 4 GHz, IF 18 GHz ± 250 MHz -> Image 13750..14250 MHz, NOT 0~0 MHz!)
            var foldCfg = new SpurAnalysisConfig
            {
                RfStartMhz = 21750.0, RfStopMhz = 22250.0, IfCenterMhz = 18000.0, IfBwMhz = 500.0,
                LoFreqMhz = 4000.0, Mode = MixerMode.LowSideDown, MaxM = 5, MaxN = 5
            };
            var foldRes = SpurEngine.AnalyzeSpurs(foldCfg);
            AssertNear(foldRes.ImageLowMhz, 13750.0, 1e-3, "Folded image low must be 13750 MHz");
            AssertNear(foldRes.ImageHighMhz, 14250.0, 1e-3, "Folded image high must be 14250 MHz");

            // 2. Dual-mixer domain preselector isolation (Mixer 2 must NOT inherit Mixer 1's RF preselector)
            var pDual = Presets.BlankChain();
            pDual.Config.CenterFreqMhz = 10000.0;
            var fRf = Stage.DefaultForKind(StageKind.Filter, "rf-f");
            fRf.FilterRejectionDb = 65.0;
            var m1 = Stage.DefaultForKind(StageKind.Mixer, "m1");
            m1.Mixer!.LoFreqMhz = 13600.0; m1.Mixer.TargetIfMhz = 3600.0;
            var ampIf = Stage.DefaultForKind(StageKind.Amplifier, "a-if");
            var m2 = Stage.DefaultForKind(StageKind.Mixer, "m2");
            m2.Mixer!.LoFreqMhz = 4000.0; m2.Mixer.TargetIfMhz = 400.0;
            pDual.Stages = new List<Stage> { fRf, m1, ampIf, m2 };
            var evDual = CascadeEngine.EvaluateChain(pDual);
            var cfgM1 = SpurAnalysisConfig.FromChainMixer(pDual, evDual, 1)!;
            var cfgM2 = SpurAnalysisConfig.FromChainMixer(pDual, evDual, 3)!;
            AssertNear(cfgM1.RfFilterRejectionDb, 65.0, 1e-6, "Mixer 1 should see 65 dB RF filter");
            AssertNear(cfgM2.RfFilterRejectionDb, 0.0, 1e-6, "Mixer 2 with no IF filter between M1 and M2 must see 0 dB pre-rejection");

            // 3. In-band RF driven 2x2 spectrum spur must NOT be falsely attenuated by pre-mixer RfFilterRejectionDb
            var rxSp = Presets.Broadband2To18GHzRx();
            rxSp.Config.BandwidthMhz = 500;
            int mxIdx = rxSp.Stages.FindIndex(s => s.Mixer != null);
            rxSp.Stages[mxIdx].Mixer!.LoFreqMhz = 13600.0;
            rxSp.Stages[mxIdx].Mixer!.TargetIfMhz = 3600.0; // Deep stopband image (17.2 GHz) for >=50 dB continuous roll-off rejection
            var spCfg = SpurAnalysisConfig.FromChainMixer(rxSp, CascadeEngine.EvaluateChain(rxSp), mxIdx)!;
            Assert(spCfg.RfFilterRejectionDb >= 50.0, $"RX preselector must still report >=50 dB rejection for deep stopband image, got {spCfg.RfFilterRejectionDb:F2}");
            spCfg.SpectrumMinOverrideMhz = 0.0; spCfg.SpectrumMaxOverrideMhz = 8000.0;
            var spRes = SpurEngine.AnalyzeSpurs(spCfg);
            var sp22 = spRes.SpectrumSpurs.FirstOrDefault(x => x.M == 2 && x.N == -2);
            Assert(sp22 != null && sp22.LevelDbc > -110.0, "2*fRF - 2*fLO self-spur must appear in spectrum unattenuated by RF preselector");

            // 4. BackoffToP1db consistency under EnableCompressionPropagation (Overloaded => Backoff <= 0 dB)
            var pComp = Presets.Broadband2To18GHzRx();
            pComp.Config.InputPowerDbm = 5.0;
            pComp.Config.EnableCompressionPropagation = true;
            var evComp = CascadeEngine.EvaluateChain(pComp);
            var overOp1 = evComp.Stages.First(st => !st.Bypassed && st.Status == LevelStatus.Overloaded && st.StatusReason!.Contains("OP1dB"));
            Assert(overOp1.BackoffToP1db.HasValue && overOp1.BackoffToP1db.Value <= 0.0,
                $"Overloaded OP1dB stage must have Backoff <= 0 dB, got {overOp1.BackoffToP1db}");

            // 5. FollowS2pInCascade drives main CascadeEngine evaluation + Standalone Filter roll-off in SweepFrequency
            string s2pDir = WorkspacePaths.EnsureSampleS2pFiles();
            var lnaS2p = ProjectStorage.LoadTouchstoneFile(Path.Combine(s2pDir, "LNA_2_18GHz_sample.s2p"));
            var pS2p = Presets.Broadband2To18GHzRx();
            pS2p.Stages[2].GainDb = 10.0; // deliberately different from S2P's ~19.1 dB @ 10 GHz
            var evNoS2p = CascadeEngine.EvaluateChain(pS2p);
            var evWithS2p = CascadeEngine.EvaluateChain(pS2p, new Dictionary<string, Touchstone2Port> { [pS2p.Stages[2].Id] = lnaS2p });
            AssertNear(evWithS2p.Stages[2].StageGainDb, 19.1, 0.1, "FollowS2pInCascade must interpolate S21 @ 10 GHz");
            Assert(evWithS2p.Summary.TotalGainDb > evNoS2p.Summary.TotalGainDb + 8.0);

            var pBpf = Presets.BlankChain();
            pBpf.Config.CenterFreqMhz = 10000.0;
            pBpf.Stages = new List<Stage>
            {
                new() { Id = "f1", Name = "X-BPF", PartNumber = "BPF-X", Kind = StageKind.Filter, FilterType = FilterType.BandPass,
                        FilterPassbandStartMhz = 8000, FilterPassbandStopMhz = 12000, FilterRejectionDb = 50, GainDb = -2.0, NfDb = 2.0 }
            };
            var swFlt = CascadeEngine.SweepFrequency(pBpf, 4000.0, 16000.0, 13);
            var ptPass = swFlt.First(p => Math.Abs(p.FreqMhz - 10000.0) < 1.0);
            var ptStop = swFlt.First(p => Math.Abs(p.FreqMhz - 4000.0) < 1.0);
            AssertNear(ptPass.TotalGainDb, -2.0, 0.1, "Standalone BPF passband gain");
            Assert(ptStop.TotalGainDb < -30.0, $"Standalone BPF stopband at 4 GHz should roll off < -30 dB, got {ptStop.TotalGainDb:F2}");

            // 6. SParamEngine: AutoSelectByFreq SFB sweeps smoothly across sub-bands + BandStop sharp recovery
            var pSfb = Presets.BlankChain();
            pSfb.Config.CenterFreqMhz = 10000.0;
            var sfb = Stage.DefaultForKind(StageKind.SwitchFilterBank, "sfb-auto");
            sfb.FilterBank!.AutoSelectByFreq = true;
            pSfb.Stages = new List<Stage> { sfb };
            var evSfb = CascadeEngine.EvaluateChain(pSfb);
            var segSfb = SParamEngine.DetectSegments(pSfb, evSfb)[0];
            var swSfb = SParamEngine.SweepSParameters(pSfb, evSfb, new Dictionary<string, Touchstone2Port>(), segSfb, 2000.0, 18000.0, 33);
            var pt3g = swSfb.Points.OrderBy(p => Math.Abs(p.FreqMhz - 3000.0)).First();
            var pt16g = swSfb.Points.OrderBy(p => Math.Abs(p.FreqMhz - 16000.0)).First();
            Assert(pt3g.S21Db > -8.0 && pt16g.S21Db > -8.0, $"AutoSelectByFreq SFB must switch sub-bands across 2-18G (3G={pt3g.S21Db:F1}, 16G={pt16g.S21Db:F1})");

            var bsfCh = new FilterBankChannel { FilterType = FilterType.BandStop, FreqStartMhz = 2400, FreqStopMhz = 2500, RejectionDb = 50 };
            AssertNear(SParamEngine.ComputeChannelFilterSlope(2450, bsfCh), -50.0, 1e-3, "BSF center notch depth");
            Assert(SParamEngine.ComputeChannelFilterSlope(2550, bsfCh) > -0.5, "BSF passband 50 MHz outside notch must recover to > -0.5 dB");

            // 7. FreqRangeParser smart frequency parsing + CustomDiagram incremental sync + unmirrored SVG glyphs
            Assert(FreqRangeParser.TryParseSingleFreqMhz("10G", out double f10g) && Math.Abs(f10g - 10000.0) < 1e-6);
            Assert(FreqRangeParser.TryParseSingleFreqMhz("400MHz", out double f400m) && Math.Abs(f400m - 400.0) < 1e-6);
            Assert(FreqRangeParser.TryParseSingleFreqMhz("700k", out double f700k) && Math.Abs(f700k - 0.7) < 1e-6);

            var pDiag = Presets.Broadband2To18GHzRx();
            var doc = CustomDiagramEngine.ImportFromChain(pDiag, CascadeEngine.EvaluateChain(pDiag));
            doc.Nodes.Add(new DiagramNode { Id = "fpga-custom", Symbol = DiagramSymbolKind.FpgaCtrl, Title = "FPGA", X = 500, Y = 420, FlipHorizontal = true });
            pDiag.Stages[2].GainDb = 24.5;
            int synced = CustomDiagramEngine.SyncLinkedNodesFromChain(doc, pDiag, CascadeEngine.EvaluateChain(pDiag));
            Assert(synced >= pDiag.Stages.Count, $"Expected incremental sync >= {pDiag.Stages.Count} nodes, got {synced}");
            Assert(doc.Nodes.Any(n => n.Id == "fpga-custom"), "Incremental sync must preserve hand-drawn FPGA node");
            Assert(doc.Nodes.First(n => n.StageId == pDiag.Stages[2].Id).ParamText.Contains("+24.5"), "Synced LNA node must show +24.5 dB");
            string svgCustom = CustomDiagramExporter.RenderSvg(doc);
            Assert(!svgCustom.Contains("scale(-1,1)"), "Non-directional FPGA text node must NOT be horizontally mirrored in SVG");

            // 8. ExcelExporter live passive NF, OIP3/OP1dB summary formulas, and TX PAE multi-state column
            var pTx = Presets.Broadband2To18GHzTx();
            string tmpXlsx = Path.Combine(WorkspacePaths.ExportsDir(), $".test_p1_{Guid.NewGuid():N}.xlsx");
            try
            {
                ExcelExporter.ExportWorkbookXlsx(tmpXlsx, pTx, CascadeEngine.EvaluateChain(pTx));
                using var zip = ZipFile.OpenRead(tmpXlsx);
                string s2 = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open()).ReadToEnd();
                string s3 = new StreamReader(zip.GetEntry("xl/worksheets/sheet3.xml")!.Open()).ReadToEnd();
                string s4 = new StreamReader(zip.GetEntry("xl/worksheets/sheet4.xml")!.Open()).ReadToEnd();
                Assert(s2.Contains("MAX(-G") && s2.Contains("K10-10*LOG10(") || s2.Contains("-10*LOG10("), "Sheet2 must include live passive NF & OIP3/OP1dB formulas");
                Assert(s3.Contains("发射效率 PAE (%)") && !s3.Contains("灵敏度 (dBm)"), "TX Sheet3 must display PAE instead of RX Sensitivity");
                Assert(s4.Contains("当前激活功耗(W)"), "Sheet4 BOM must show active DC power alongside installed rated power");
            }
            finally
            {
                if (File.Exists(tmpXlsx)) File.Delete(tmpXlsx);
            }
        });

        RunTest("44. Triple-Conversion N-Stage Auto-Propagating Frequency Cascade & TX Spec Compliance", () =>
        {
            // Verify 3-mixer superheterodyne chain: 10 GHz -> M1 (LO 13.6G) -> 3.6 GHz -> M2 (LO 4.0G) -> 400 MHz -> M3 (LO 470M) -> 70 MHz
            var proj = Presets.BlankChain();
            proj.Config.CenterFreqMhz = 10000.0;
            var m1 = Stage.DefaultForKind(StageKind.Mixer, "mx1");
            m1.Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 13600.0, TargetIfMhz = 3600.0 };
            var m2 = Stage.DefaultForKind(StageKind.Mixer, "mx2");
            m2.Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 4000.0, TargetIfMhz = 400.0 };
            var m3 = Stage.DefaultForKind(StageKind.Mixer, "mx3");
            m3.Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 470.0, TargetIfMhz = 70.0 };
            proj.Stages = new List<Stage> { m1, m2, m3 };

            var ev = CascadeEngine.EvaluateChain(proj);
            AssertNear(ev.Stages[0].FreqInMhz, 10000.0, 1e-6, "M1 RF in");
            AssertNear(ev.Stages[0].FreqOutMhz, 3600.0, 1e-6, "M1 IF1 out");
            AssertNear(ev.Stages[1].FreqInMhz, 3600.0, 1e-6, "M2 auto-propagated IF1 in");
            AssertNear(ev.Stages[1].FreqOutMhz, 400.0, 1e-6, "M2 IF2 out");
            AssertNear(ev.Stages[2].FreqInMhz, 400.0, 1e-6, "M3 auto-propagated IF2 in");
            AssertNear(ev.Stages[2].FreqOutMhz, 70.0, 1e-6, "M3 IF3 out");
            AssertNear(ev.Summary.FinalFreqMhz, 70.0, 1e-6, "Chain final output 70 MHz");

            // Retune M1 LO from 13.6 GHz to 13.5 GHz -> M1 outputs 3.5 GHz -> M2 outputs 500 MHz -> M3 outputs 30 MHz automatically!
            m1.Mixer.LoFreqMhz = 13500.0;
            var ev2 = CascadeEngine.EvaluateChain(proj);
            AssertNear(ev2.Stages[1].FreqInMhz, 3500.0, 1e-6, "M2 auto-updates to 3.5 GHz");
            AssertNear(ev2.Stages[2].FreqInMhz, 500.0, 1e-6, "M3 auto-updates to 500 MHz");
            AssertNear(ev2.Summary.FinalFreqMhz, 30.0, 1e-6, "Final output auto-propagates to 30 MHz");

            // Pure passive chain passes IIP3 & SFDR compliance checks (infinite linearity)
            var pPas = Presets.BlankChain();
            pPas.Config.TargetMinIip3Dbm = 0.0;
            pPas.Config.TargetMinSfdrDb = 80.0;
            pPas.Stages = new List<Stage> { Stage.DefaultForKind(StageKind.Cable, "c1") };
            var checks = CascadeEngine.EvaluateSpecCompliance(pPas, CascadeEngine.EvaluateChain(pPas));
            Assert(checks.Where(c => c.Name.Contains("IIP3") || c.Name.Contains("SFDR")).All(c => c.Passed),
                "Ideal linear passive chain must pass IIP3 and SFDR compliance checks");
        });

        RunTest("45. 9x9 Mixer Spur Matrix Cells & Shared SFB Visual Slot Mapping", () =>
        {
            // Verify 9x9 high-order spur cells (m=8..9, n=8..9) evaluate finite baseline & custom overrides cleanly
            var tbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            double base89 = tbl.GetBaseDbc(8, 9);
            double base99 = tbl.GetBaseDbc(9, 9);
            Assert(double.IsFinite(base89) && base89 <= -90.0 && base89 >= -145.0, $"Expected finite 8x9 base dBc, got {base89}");
            Assert(double.IsFinite(base99) && base99 <= base89, $"Expected 9x9 ({base99}) <= 8x9 ({base89})");
            tbl.SetCustomCellDbc(9, 8, 108.5); // Positive datasheet magnitude normalizes to -108.5 dBc
            AssertNear(tbl.GetBaseDbc(9, 8), -108.5, 1e-6, "9x8 custom datasheet override");
            Assert(tbl.Preset == MixerSpurTablePreset.Custom, "Editing cell promotes table to Custom");

            // Verify shared FilterBankSpec.GetVisualSlotIndex handles 4-channel and 6-channel banks accurately
            var fb4 = FilterBankSpec.DefaultBroadband4Band();
            Assert(fb4.GetVisualSlotIndex(0, 4) == 0, "4-ch slot 0");
            Assert(fb4.GetVisualSlotIndex(3, 4) == 3, "4-ch slot 3");
            var fb6 = FilterBankSpec.DefaultBroadband6Band();
            Assert(fb6.GetVisualSlotIndex(0, 6) == 0, "6-ch slot 0");
            Assert(fb6.GetVisualSlotIndex(5, 6) == 4, "6-ch last slot maps to 4 (5th visual slot)");
            Assert(fb6.GetVisualSlotIndex(-1, 6) == -1, "Invalid active channel returns -1");
        });

        RunTest("46. Detailed Filter Ripple/Edge/Multi-Stopband, Distinct BSF, SFB, Equalizer & Cable Physics", () =>
        {
            // 1. BPF with in-band ripple, band-edge roll-off, custom multi-band stopband rejection & live cascade coupling
            var bpf = Stage.DefaultForKind(StageKind.Filter, "flt-bpf");
            bpf.FilterType = FilterType.BandPass;
            bpf.GainDb = -2.0;
            bpf.NfDb = 2.0;
            bpf.FilterPassbandStartMhz = 1000.0;
            bpf.FilterPassbandStopMhz = 2000.0;
            bpf.FilterPassbandRippleDb = 0.4;
            bpf.FilterBandEdgeLossDb = 1.0;
            bpf.FilterOrder = 7;
            bpf.FilterRejectionDb = 55.0;
            bpf.FilterApplyOutOfBandRejection = true;
            bpf.FilterStopbandBands = new List<FilterStopbandSpec>
            {
                new() { FreqStartMhz = 2400.0, FreqStopMhz = 4000.0, RejectionDb = 72.0 }
            };

            double dCenter = SParamEngine.ComputeStageFilterDeltaDb(1500.0, bpf, 1500.0);
            double dEdge = SParamEngine.ComputeStageFilterDeltaDb(1000.0, bpf, 1500.0);
            double dCustomStop = SParamEngine.ComputeStageFilterDeltaDb(3000.0, bpf, 1500.0);
            Assert(dCenter <= 0.0 && dCenter >= -0.41, $"In-band center delta should be passive ripple within [-0.4, 0], got {dCenter:F3}");
            Assert(dEdge <= -0.95 && dEdge >= -1.45, $"Band-edge delta should include 1.0 dB edge loss, got {dEdge:F3}");
            AssertNear(dCustomStop, -72.0, 1e-4, "Custom stopband segment at 3000 MHz must apply exact -72.0 dB rejection");
            AssertNear(bpf.FilterWorstInBandLossDb(), 3.4, 1e-6, "Worst in-band loss = 2.0 + 0.4 + 1.0 = 3.4 dB");

            // 2. SpurEngine picks custom preselector stopband segment covering the mixer image frequency
            var spurProj = Presets.BlankChain();
            spurProj.Config.CenterFreqMhz = 1500.0;
            var mix = Stage.DefaultForKind(StageKind.Mixer, "mx-img");
            mix.Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 2250.0, TargetIfMhz = 750.0 }; // Image = 2*2250 - 1500 = 3000 MHz
            spurProj.Stages = new List<Stage> { bpf, mix };
            var spurEv = CascadeEngine.EvaluateChain(spurProj);
            var spurCfg = SpurAnalysisConfig.FromChainMixer(spurProj, spurEv, 1);
            Assert(spurCfg != null, "SpurAnalysisConfig must build cleanly for mixer preceded by custom-stopband BPF");
            AssertNear(spurCfg!.RfFilterRejectionDb, 72.0, 1e-4, "Preselector rejection at 3000 MHz image must pick custom 72 dB segment");

            // 3. Distinct Band-Stop (BSF) notch + explicit outer passband shoulders + CascadeEngine warning
            var bsf = Stage.DefaultForKind(StageKind.Filter, "flt-bsf");
            bsf.FilterType = FilterType.BandStop;
            bsf.GainDb = -1.2;
            bsf.NfDb = 1.2;
            bsf.FilterPassbandStartMhz = 2400.0; // Notch stopband start
            bsf.FilterPassbandStopMhz = 2500.0;  // Notch stopband stop
            bsf.FilterBsfPassLowMhz = 2200.0;    // Explicit lower passband shoulder
            bsf.FilterBsfPassHighMhz = 2700.0;   // Explicit upper passband shoulder
            bsf.FilterRejectionDb = 50.0;
            bsf.FilterApplyOutOfBandRejection = true;

            double bsfPassLow = SParamEngine.ComputeStageFilterDeltaDb(1800.0, bsf, 1800.0);
            double bsfNotch = SParamEngine.ComputeStageFilterDeltaDb(2450.0, bsf, 2450.0);
            double bsfPassHigh = SParamEngine.ComputeStageFilterDeltaDb(3200.0, bsf, 3200.0);
            AssertNear(bsfPassLow, 0.0, 0.05, "BSF lower outer passband (1800 MHz) must pass cleanly");
            AssertNear(bsfPassHigh, 0.0, 0.05, "BSF upper outer passband (3200 MHz) must pass cleanly");
            Assert(bsfNotch <= -45.0, $"BSF notch center (2450 MHz) must deeply attenuate, got {bsfNotch:F2} dB");

            var bsfProj = Presets.BlankChain();
            bsfProj.Config.CenterFreqMhz = 2450.0;
            bsfProj.Stages = new List<Stage> { bsf };
            var bsfEv = CascadeEngine.EvaluateChain(bsfProj);
            Assert(bsfEv.Stages[0].StatusReason != null && bsfEv.Stages[0].StatusReason!.Contains("带阻陷波区"),
                $"Expected distinct BSF notch status message, got '{bsfEv.Stages[0].StatusReason}'");
            Assert(bsfEv.Stages[0].StageGainDb <= -46.0, $"Live BSF cascade gain at notch must include notch rejection, got {bsfEv.Stages[0].StageGainDb:F2} dB");

            // 3b. SParam sweep of live-OOB BSF whose center sits inside notch must NOT bake notch loss into outer passbands
            var bsfSparam = SParamEngine.SweepSParameters(bsfProj, bsfEv, new Dictionary<string, Touchstone2Port>(), null, 1800.0, 3200.0, 57);
            var bsfPtLow = bsfSparam.Points.OrderBy(p => Math.Abs(p.FreqMhz - 1800.0)).First();
            var bsfPtNotch = bsfSparam.Points.OrderBy(p => Math.Abs(p.FreqMhz - 2450.0)).First();
            var bsfPtHigh = bsfSparam.Points.OrderBy(p => Math.Abs(p.FreqMhz - 3200.0)).First();
            Assert(bsfPtLow.S21Db > -2.5 && bsfPtHigh.S21Db > -2.5, $"BSF outer passbands must pass near -1.2 dB, got {bsfPtLow.S21Db:F2} / {bsfPtHigh.S21Db:F2} dB");
            Assert(bsfPtNotch.S21Db < -45.0, $"BSF notch S21 at 2450 MHz must be < -45 dB, got {bsfPtNotch.S21Db:F2} dB");

            // 4. SwitchFilterBank channel custom ripple + stopband segment + Equalizer slope + Cable √f passivity
            var sfb = Stage.DefaultForKind(StageKind.SwitchFilterBank, "sfb-det");
            var fb = FilterBankSpec.DefaultBroadband4Band();
            fb.AutoSelectByFreq = false;
            fb.ActiveChannel = 0; // Lock CH1 (2-4 GHz) to verify its custom 6-10 GHz stopband segment in S-param sweep
            fb.Channels[0].PassbandRippleDb = 0.5;
            fb.Channels[0].StopbandBands = new List<FilterStopbandSpec>
            {
                new() { FreqStartMhz = 6000.0, FreqStopMhz = 10000.0, RejectionDb = 68.0 }
            };
            sfb.FilterBank = fb;
            var sfbProj = Presets.BlankChain();
            sfbProj.Config.CenterFreqMhz = 3000.0;
            var eq = Stage.DefaultForKind(StageKind.Equalizer, "eq-slope");
            eq.GainDb = -3.0;
            eq.NfDb = 3.0;
            eq.EqualizerSlopeDb = 4.5;
            var cable = Stage.DefaultForKind(StageKind.Cable, "cab-1");
            cable.GainDb = -1.5;
            cable.NfDb = 1.5;
            sfbProj.Stages = new List<Stage> { sfb, eq, cable };

            var sfbSparam = SParamEngine.SweepSParameters(sfbProj, CascadeEngine.EvaluateChain(sfbProj), new Dictionary<string, Touchstone2Port>(), null, 2000.0, 10000.0, 81);
            var pt8G = sfbSparam.Points.OrderBy(p => Math.Abs(p.FreqMhz - 8000.0)).First();
            Assert(pt8G.S21Db < -65.0, $"SFB custom 6-10 GHz stopband segment must drive S21 below -65 dB at 8 GHz, got {pt8G.S21Db:F2} dB");
        });
    }
}
