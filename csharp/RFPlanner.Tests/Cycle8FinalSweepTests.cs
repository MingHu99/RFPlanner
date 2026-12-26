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

internal static class Cycle8FinalSweepTests
{
    public static void RunAll()
    {
        RunTest("c8_cascade_sanitizes_nonfinite_config_and_stage_inputs", () =>
        {
            var proj = Presets.BlankChain();
            proj.Config.InputPowerDbm = double.NaN;
            proj.Config.CenterFreqMhz = double.PositiveInfinity;
            proj.Config.BandwidthMhz = double.NegativeInfinity;
            proj.Config.TemperatureK = double.NaN;
            proj.Config.RequiredSnrDb = double.PositiveInfinity;

            proj.Stages = new List<Stage>
            {
                new()
                {
                    Id = "s-nan-1", Group = "RF", Name = "NaN Amp", PartNumber = "NAN1",
                    Kind = StageKind.Amplifier, GainDb = double.NaN, NfDb = double.PositiveInfinity,
                    Oip3Dbm = double.NaN, Oip2Dbm = double.PositiveInfinity, Op1dbDbm = double.NegativeInfinity,
                    MaxPinDbm = double.NaN, DcVoltageV = double.NaN, DcCurrentMa = double.PositiveInfinity,
                    UnitCost = double.NaN
                },
                new()
                {
                    Id = "s-ok-2", Group = "IF", Name = "Good Amp", PartNumber = "OK2",
                    Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 2.5,
                    Oip3Dbm = 28.0, Oip2Dbm = 55.0, Op1dbDbm = 16.0, MaxPinDbm = 10.0,
                    DcVoltageV = 5.0, DcCurrentMa = 100.0, UnitCost = 12.5
                }
            };
            proj.States = new List<OperatingState>
            {
                new()
                {
                    Id = "st-0", Name = "NaN State",
                    InputPowerDbm = double.NaN, CenterFreqMhz = double.PositiveInfinity,
                    BandwidthMhz = double.NaN, TemperatureK = double.NegativeInfinity,
                    StageGainDeltas = new Dictionary<string, double> { ["s-ok-2"] = double.NaN },
                    StageNfDeltas = new Dictionary<string, double> { ["s-ok-2"] = double.PositiveInfinity }
                }
            };
            proj.ActiveState = 0;

            var ev = CascadeEngine.EvaluateChain(proj);
            var sum = ev.Summary;
            Assert(double.IsFinite(sum.EffectivePinDbm), $"EffectivePinDbm non-finite: {sum.EffectivePinDbm}");
            Assert(double.IsFinite(sum.EffectiveFreqMhz), $"EffectiveFreqMhz non-finite: {sum.EffectiveFreqMhz}");
            Assert(double.IsFinite(sum.EffectiveBandwidthMhz), $"EffectiveBandwidthMhz non-finite: {sum.EffectiveBandwidthMhz}");
            Assert(double.IsFinite(sum.EffectiveTempK), $"EffectiveTempK non-finite: {sum.EffectiveTempK}");
            Assert(double.IsFinite(sum.TotalGainDb), $"TotalGainDb non-finite: {sum.TotalGainDb}");
            Assert(double.IsFinite(sum.TotalNfDb), $"TotalNfDb non-finite: {sum.TotalNfDb}");
            Assert(double.IsFinite(sum.OutputPowerDbm), $"OutputPowerDbm non-finite: {sum.OutputPowerDbm}");
            Assert(double.IsFinite(sum.MdsDbm) && double.IsFinite(sum.SensitivityDbm) && double.IsFinite(sum.SnrOutDb),
                "Noise/Sensitivity/SNR must stay finite");
            Assert(double.IsFinite(sum.TotalDcPowerW) && double.IsFinite(sum.TotalBomCost),
                "DC power and BOM cost must stay finite");
            Assert(sum.TotalIip3Dbm.HasValue && double.IsFinite(sum.TotalIip3Dbm.Value),
                "Good stage OIP3 must remain finite without NaN poisoning");
            Assert(sum.TotalOp1dbDbm.HasValue && double.IsFinite(sum.TotalOp1dbDbm.Value),
                "Good stage OP1dB must remain finite without NaN poisoning");
            AssertNear(sum.TotalGainDb, 15.0, 1e-6, "Sanitized stage 1 (0 dB) + stage 2 (15 dB)");
            AssertNear(sum.TotalDcPowerW, 0.5, 1e-6, "Sanitized DC power excludes NaN stage 1");
            AssertNear(sum.TotalBomCost, 12.5, 1e-6, "Sanitized BOM cost excludes NaN stage 1");
        });

        RunTest("c8_word_ooxml_table_borders_and_cell_margins_xsd_order", () =>
        {
            string tmpDir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c8_word_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            try
            {
                var proj = Presets.BlankChain();
                var ev = CascadeEngine.EvaluateChain(proj);
                string docxPath = Path.Combine(tmpDir, "proposal.docx");
                WordReportExporter.ExportProposalDocx(docxPath, proj, ev);

                using var zip = ZipFile.OpenRead(docxPath);
                var docEntry = zip.GetEntry("word/document.xml");
                Assert(docEntry != null, "Missing word/document.xml");
                using var sr = new StreamReader(docEntry!.Open(), Encoding.UTF8);
                var xdoc = XDocument.Parse(sr.ReadToEnd());
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

                var borders = xdoc.Descendants(w + "tblBorders").ToList();
                Assert(borders.Count > 0, "Expected at least one <w:tblBorders>");
                string[] borderSeq = ["top", "left", "bottom", "right", "insideH", "insideV"];
                foreach (var b in borders)
                {
                    var names = b.Elements().Select(e => e.Name.LocalName).ToArray();
                    int lastOrder = -1;
                    foreach (var n in names)
                    {
                        int pos = Array.IndexOf(borderSeq, n);
                        Assert(pos >= 0, $"Unexpected child <w:{n}> inside <w:tblBorders>");
                        Assert(pos > lastOrder, $"<w:tblBorders> out-of-order XSD sequence: [{string.Join(", ", names)}]");
                        lastOrder = pos;
                    }
                }

                var margins = xdoc.Descendants(w + "tblCellMar").ToList();
                Assert(margins.Count > 0, "Expected at least one <w:tblCellMar>");
                string[] marSeq = ["top", "left", "bottom", "right"];
                foreach (var m in margins)
                {
                    var names = m.Elements().Select(e => e.Name.LocalName).ToArray();
                    int lastOrder = -1;
                    foreach (var n in names)
                    {
                        int pos = Array.IndexOf(marSeq, n);
                        Assert(pos >= 0, $"Unexpected child <w:{n}> inside <w:tblCellMar>");
                        Assert(pos > lastOrder, $"<w:tblCellMar> out-of-order XSD sequence: [{string.Join(", ", names)}]");
                        lastOrder = pos;
                    }
                }
            }
            finally
            {
                try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            }
        });

        RunTest("c8_limiter_maxpin_overload_not_masked_as_clamping_across_all_exporters", () =>
        {
            string tmpDir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c8_lim_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            try
            {
                var proj = Presets.BlankChain();
                proj.Config.EnableLimiterClamping = true;
                proj.Config.InputPowerDbm = 25.0; // Exceeds MaxPinDbm=20 AND Op1dbDbm=15
                proj.Stages = new List<Stage>
                {
                    new()
                    {
                        Id = "lim-1", Group = "FE", Name = "PIN Limiter", PartNumber = "VLM-183",
                        Kind = StageKind.Limiter, GainDb = -1.0, NfDb = 1.0,
                        Op1dbDbm = 15.0, Oip3Dbm = 25.0, MaxPinDbm = 20.0
                    }
                };
                proj.States.Clear();

                var evOver = CascadeEngine.EvaluateChain(proj);
                Assert(evOver.Stages[0].LimiterClamped && evOver.Stages[0].Status == LevelStatus.Overloaded,
                    "Expected both LimiterClamped=true and Status=Overloaded when Pin > MaxPinDbm");

                string xlsxPath = Path.Combine(tmpDir, "over.xlsx");
                string docxPath = Path.Combine(tmpDir, "over.docx");
                string htmlPath = Path.Combine(tmpDir, "over.html");
                string csvPath = Path.Combine(tmpDir, "over.csv");
                ExcelExporter.ExportWorkbookXlsx(xlsxPath, proj, evOver);
                WordReportExporter.ExportProposalDocx(docxPath, proj, evOver);
                ReportExporter.ExportReviewReportHtml(htmlPath, proj, evOver);
                ProjectStorage.ExportCascadeCsv(csvPath, proj, evOver);

                using (var z = ZipFile.OpenRead(xlsxPath))
                using (var sr = new StreamReader(z.GetEntry("xl/worksheets/sheet2.xml")!.Open(), Encoding.UTF8))
                {
                    string sheetXml = sr.ReadToEnd();
                    var doc = System.Xml.Linq.XDocument.Parse(sheetXml);
                    System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                    var f5 = doc.Descendants(ns + "c").First(c => c.Attribute("r")?.Value == "F5");
                    string f5Display = f5.Element(ns + "v")?.Value ?? f5.Descendants(ns + "t").FirstOrDefault()?.Value ?? "";
                    Assert(f5Display.Contains("超最大输入 Pin", StringComparison.Ordinal), $"Excel F5 must display destructive MaxPinDbm overload, got '{f5Display}'");
                    Assert(!f5Display.Contains("限幅钳位", StringComparison.Ordinal), $"Excel F5 must NOT mask MaxPinDbm overload as 限幅钳位, got '{f5Display}'");
                }
                using (var z = ZipFile.OpenRead(docxPath))
                using (var sr = new StreamReader(z.GetEntry("word/document.xml")!.Open(), Encoding.UTF8))
                {
                    string docXml = sr.ReadToEnd();
                    Assert(docXml.Contains("超最大输入 Pin", StringComparison.Ordinal), "Word must show destructive MaxPinDbm overload");
                    Assert(!docXml.Contains("限幅钳位", StringComparison.Ordinal), "Word must NOT mask MaxPinDbm overload as 限幅钳位");
                }
                string html = File.ReadAllText(htmlPath, Encoding.UTF8);
                Assert(html.Contains("超最大输入 Pin", StringComparison.Ordinal) && !html.Contains("限幅钳位", StringComparison.Ordinal),
                    "HTML must report MaxPinDbm overload instead of 限幅钳位");
                string csv = File.ReadAllText(csvPath, Encoding.UTF8);
                Assert(csv.Contains("超最大输入 Pin", StringComparison.Ordinal) && !csv.Contains("限幅钳位", StringComparison.Ordinal),
                    "CSV must report MaxPinDbm overload instead of 限幅钳位");

                // Safe clamping (Pin=18 < MaxPinDbm=20, PoutLinear=17 > Op1db=15) MUST still show 限幅钳位
                proj.Config.InputPowerDbm = 18.0;
                var evClamp = CascadeEngine.EvaluateChain(proj);
                Assert(evClamp.Stages[0].LimiterClamped && evClamp.Stages[0].Status == LevelStatus.NearCompression,
                    "Expected safe clamping (NearCompression)");
                string csvSafe = Path.Combine(tmpDir, "safe.csv");
                ProjectStorage.ExportCascadeCsv(csvSafe, proj, evClamp);
                Assert(File.ReadAllText(csvSafe, Encoding.UTF8).Contains("限幅钳位", StringComparison.Ordinal),
                    "Safe clamping below MaxPinDbm must still display 限幅钳位");
            }
            finally
            {
                try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            }
        });

        RunTest("c8_sub_mhz_and_narrowband_formatting_never_zero_mhz", () =>
        {
            Assert(CascadeEngine.FormatFreq(0.455) == "455 kHz", $"Expected '455 kHz', got '{CascadeEngine.FormatFreq(0.455)}'");
            Assert(CascadeEngine.FormatFreq(0.0024) == "2.4 kHz", $"Expected '2.4 kHz', got '{CascadeEngine.FormatFreq(0.0024)}'");
            Assert(CascadeEngine.FormatFreq(10.7) == "10.7 MHz", $"Expected '10.7 MHz', got '{CascadeEngine.FormatFreq(10.7)}'");
            Assert(CascadeEngine.FormatFreq(400.0) == "400 MHz", $"Expected '400 MHz', got '{CascadeEngine.FormatFreq(400.0)}'");
            Assert(CascadeEngine.FormatFreq(10000.0) == "10.00 GHz", $"Expected '10.00 GHz', got '{CascadeEngine.FormatFreq(10000.0)}'");
            Assert(CascadeEngine.FormatFreq(double.NaN) == "—", "Non-finite freq must format as '—'");

            var proj = Presets.BlankChain();
            proj.Config.CenterFreqMhz = 0.455;
            proj.Config.BandwidthMhz = 0.0024;
            proj.States.Clear();
            var ev = CascadeEngine.EvaluateChain(proj);

            string briefSvg = DiagramExporter.RenderBriefDiagramSvg(proj, ev);
            string detSvg = DiagramExporter.RenderDetailedDiagramSvg(proj, ev);
            Assert(briefSvg.Contains("BW 0.0024 MHz", StringComparison.Ordinal) && !briefSvg.Contains("BW 0 MHz", StringComparison.Ordinal),
                "Brief SVG must preserve narrowband BW 0.0024 MHz");
            Assert(detSvg.Contains("BW 0.0024 MHz", StringComparison.Ordinal) && !detSvg.Contains("BW 0 MHz", StringComparison.Ordinal),
                "Detailed SVG must preserve narrowband BW 0.0024 MHz");

            var customDoc = CustomDiagramEngine.ImportFromChain(proj, ev);
            Assert(customDoc.Subtitle.Contains("455 kHz", StringComparison.Ordinal) && !customDoc.Subtitle.Contains("0 MHz", StringComparison.Ordinal),
                $"CustomDiagram subtitle must show 455 kHz, got '{customDoc.Subtitle}'");
        });

        RunTest("c8_csv_and_drawio_report_true_filter_and_sfb_status", () =>
        {
            string tmpDir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c8_stat_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            try
            {
                var proj = Presets.BlankChain();
                proj.Config.CenterFreqMhz = 5000.0;
                proj.States.Clear();
                var disabledFb = FilterBankSpec.DefaultBroadband4Band();
                foreach (var ch in disabledFb.Channels) ch.Enabled = false;
                proj.Stages = new List<Stage>
                {
                    new()
                    {
                        Id = "bpf-1", Group = "FE", Name = "OutOfBand BPF", PartNumber = "BPF-1",
                        Kind = StageKind.Filter, GainDb = -2.0, NfDb = 2.0,
                        FilterType = FilterType.BandPass, FilterPassbandStartMhz = 1000.0, FilterPassbandStopMhz = 2000.0
                    },
                    new()
                    {
                        Id = "sfb-1", Group = "FE", Name = "Disabled SFB", PartNumber = "SFB-1",
                        Kind = StageKind.SwitchFilterBank, GainDb = -4.0, NfDb = 4.0,
                        FilterBank = disabledFb
                    }
                };
                var ev = CascadeEngine.EvaluateChain(proj);
                string csvPath = Path.Combine(tmpDir, "status.csv");
                ProjectStorage.ExportCascadeCsv(csvPath, proj, ev);
                string csv = File.ReadAllText(csvPath, Encoding.UTF8);
                Assert(csv.Contains("超出滤波器通带", StringComparison.Ordinal), "CSV must show real out-of-band BPF StatusReason");
                Assert(csv.Contains("无启用通道", StringComparison.Ordinal), "CSV must show real all-disabled SFB StatusReason");
                Assert(!csv.Contains(",临近压缩,", StringComparison.Ordinal), "CSV must not mislabel out-of-band BPF as 临近压缩");

                string drawio = DiagramExporter.RenderDrawioXml(proj, ev, detailed: true);
                Assert(drawio.Contains("[无通道]", StringComparison.Ordinal), "Draw.io must tag all-disabled SFB with [无通道]");
                Assert(!drawio.Contains("Disabled SFB [过载]", StringComparison.Ordinal), "Draw.io must not mislabel all-disabled SFB as [过载]");
            }
            finally
            {
                try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            }
        });

        RunTest("c8_engineering_report_snapshot_mc_matches_eval_state_not_project_active", () =>
        {
            var proj = Presets.BlankChain();
            proj.Stages = new List<Stage>
            {
                new()
                {
                    Id = "amp-1", Group = "RF", Name = "VGA", PartNumber = "VGA-1",
                    Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 3.0,
                    Oip3Dbm = 30.0, Op1dbDbm = 18.0, GainTolDb = 0.5, NfTolDb = 0.2, Oip3TolDb = 1.0
                }
            };
            proj.States = new List<OperatingState>
            {
                new() { Id = "st-hi", Name = "高增益态" },
                new() { Id = "st-lo", Name = "低增益态", StageGainDeltas = new Dictionary<string, double> { ["amp-1"] = -15.0 } }
            };
            proj.ActiveState = 0;

            var evalState1 = CascadeEngine.EvaluateState(proj, 1);
            var mcCfg = new MonteCarloConfig { Iterations = 200, Seed = 42 };
            var snap1 = EngineeringReportSnapshot.Build(proj, evalState1, mcConfig: mcCfg);
            Assert(snap1.MonteCarlo != null, "Expected MonteCarlo result in snapshot");
            AssertNear(snap1.MonteCarlo!.Gain.Nominal, evalState1.Summary.TotalGainDb, 1e-6,
                "Snapshot Monte Carlo must match eval's State 1 (+5 dB), not project.ActiveState (+20 dB)");
            Assert(proj.ActiveState == 0, "Snapshot build must not mutate project.ActiveState");

            // Also verify base nominal (stateIdx: null) when project.States has overrides on State 0
            proj.States[0].StageGainDeltas["amp-1"] = -6.0;
            var evalBase = CascadeEngine.EvaluateState(proj, null);
            var snapBase = EngineeringReportSnapshot.Build(proj, evalBase, mcConfig: mcCfg);
            AssertNear(snapBase.MonteCarlo!.Gain.Nominal, 20.0, 1e-6,
                "Snapshot Monte Carlo for null base eval must evaluate base nominal (+20 dB), not State 0 (+14 dB)");
        });

        RunTest("c8_custom_diagram_exporter_sanitizes_nonfinite_and_negative_geometry", () =>
        {
            var doc = new CustomDiagramDocument
            {
                Title = "Adversarial Geometry",
                Subtitle = "Bad Coord Guard",
                ShowGroups = true,
                Groups = new List<DiagramGroupBox>
                {
                    new() { Id = "g-bad", Title = "BadGrp", X = double.NaN, Y = double.PositiveInfinity, Width = -40, Height = double.NaN }
                },
                Nodes = new List<DiagramNode>
                {
                    new() { Id = "n-ok", Title = "LNA", Symbol = DiagramSymbolKind.Lna, X = 100, Y = 120, Width = 120, Height = 84, Group = "FE" },
                    new() { Id = "n-bad", Title = "Bad", Symbol = DiagramSymbolKind.Note, X = double.NaN, Y = double.NegativeInfinity, Width = -50, Height = -20, Group = "FE" }
                },
                Wires = new List<DiagramWire>
                {
                    new() { Id = "w1", FromNodeId = "n-ok", ToNodeId = "n-bad", Label = "RF" }
                }
            };

            var wirePts = CustomDiagramEngine.ComputeWirePolyline(doc.Nodes[0], DiagramPortSide.Right, doc.Nodes[1], DiagramPortSide.Left, orthogonal: true);
            Assert(wirePts.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y)),
                "ComputeWirePolyline must never return NaN/Infinity points");

            string svg = CustomDiagramExporter.RenderSvg(doc);
            string drawio = CustomDiagramExporter.RenderDrawioXml(doc);
            Assert(!svg.Contains("NaN", StringComparison.Ordinal) && !svg.Contains("Infinity", StringComparison.Ordinal),
                "SVG must never contain NaN or Infinity");
            Assert(!drawio.Contains("NaN", StringComparison.Ordinal) && !drawio.Contains("Infinity", StringComparison.Ordinal),
                "Draw.io XML must never contain NaN or Infinity");
            Assert(!svg.Contains("<polyline", StringComparison.Ordinal),
                "SVG must skip wires connected to non-finite endpoint nodes instead of drawing bogus lines");
            Assert(!drawio.Contains("edge=\"1\"", StringComparison.Ordinal),
                "Draw.io XML must skip wires connected to non-finite endpoint nodes");

            var svgDoc = XDocument.Parse(svg);
            foreach (var el in svgDoc.Descendants())
            {
                foreach (var attrName in new[] { "width", "height" })
                {
                    var attr = el.Attribute(attrName);
                    if (attr != null && double.TryParse(attr.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                        Assert(v >= 0.0, $"SVG <{el.Name.LocalName} {attrName}=\"{attr.Value}\"> must be non-negative");
                }
            }

            var drawDoc = XDocument.Parse(drawio);
            foreach (var geom in drawDoc.Descendants("mxGeometry"))
            {
                foreach (var attrName in new[] { "width", "height" })
                {
                    var attr = geom.Attribute(attrName);
                    if (attr != null && double.TryParse(attr.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                        Assert(v >= 0.0, $"Draw.io <mxGeometry {attrName}=\"{attr.Value}\"> must be non-negative");
                }
            }
        });

        RunTest("c8_sparse_passive_csv_merge_preserves_nf_equals_loss", () =>
        {
            string tmpDir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c8_csv_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            try
            {
                var lib = new ComponentLibrary();
                var existing = new LibraryEntry
                {
                    Id = "att-1",
                    Vendor = "Mini-Circuits",
                    Stage = new Stage
                    {
                        Id = "att-1", Name = "4dB Atten", PartNumber = "GAT-4-C8", Vendor = "Mini-Circuits",
                        Kind = StageKind.Attenuator, GainDb = -4.0, NfDb = 4.0
                    }
                };
                lib.UpsertEntry(existing);

                string csvPath = Path.Combine(tmpDir, "sparse_passive.csv");
                File.WriteAllText(csvPath,
                    "Vendor,PartNumber,Name,Kind,FreqRange,GainDb,NfDb,Oip3Dbm,Oip2Dbm,Op1dbDbm,VswrIn,VswrOut,Notes,MatchingNotes,MaxPinDbm,DcVoltageV,DcCurrentMa,UnitCost\n" +
                    "Mini-Circuits,GAT-4-C8,4dB Atten,Attenuator,, ,2.0,,,,,,,,,,,\n",
                    Encoding.UTF8);

                var (_, updated) = lib.ImportFromFile(csvPath, persist: false);
                Assert(updated == 1, $"Expected 1 updated passive entry, got {updated}");
                var merged = lib.Entries.First(e => e.Stage.PartNumber == "GAT-4-C8");
                AssertNear(merged.Stage.GainDb, -4.0, 1e-6, "Blank Gain column must keep existing -4.0 dB");
                AssertNear(merged.Stage.NfDb, 4.0, 1e-6, "Passive NF must stay equal to insertion loss (4.0 dB), not overwrite with 2.0 dB");
            }
            finally
            {
                try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            }
        });
    }
}
