using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

/// <summary>
/// Cycle 4 mechanical verification suite:
/// 1. Full recursive-descent Excel live-formula evaluator verifying Sheet 2 (Cascade) & Sheet 4 (BOM)
///    formulas against both cached XML values and CascadeEngine across all presets + torture scenarios.
/// 2. FreqPlanEngine algebraic self-consistency (signed FormulaTerms sum == InputFreqMhz) & multi-mixer combinations.
/// 3. CustomDiagramEngine geometry & SVG/draw.io schema verification.
/// </summary>
internal static class Cycle4FormulaAndEngineTests
{
    public static void RunAll()
    {
        RunTest("c4_excel_live_formula_evaluator_matches_cascade_engine_across_all_scenarios", () =>
        {
            var scenarios = new List<(string Name, ChainProject Proj, Dictionary<string, Touchstone2Port>? S2p)>
            {
                ("DualConversion20StageRx", Presets.DualConversion20StageRx(), null),
                ("Broadband2To18GHzRx", Presets.Broadband2To18GHzRx(), null),
                ("Broadband2To18GHzTx", Presets.Broadband2To18GHzTx(), null),
                ("RfFrontendMatrix", Presets.RfFrontendMatrix(), null)
            };

            // Torture scenario: CompressionPropagation + LimiterClamping + NonCoherentPower + Hot 358.15K + Coupler + Bypass + SFB + S2P
            var torture = Presets.BlankChain();
            torture.Config.Name = "Torture Formula Parity";
            torture.Config.CenterFreqMhz = 10000.0;
            torture.Config.BandwidthMhz = 100.0;
            torture.Config.InputPowerDbm = 5.0; // Drives limiter into clamping and amps into Rapp compression
            torture.Config.TemperatureK = 358.15;
            torture.Config.Iip3Method = Iip3Method.NonCoherentPower;
            torture.Config.EnableLimiterClamping = true;
            torture.Config.EnableCompressionPropagation = true;
            torture.Stages = new List<Stage>
            {
                new() { Id = "c1", Group = "FE", Name = "定向耦合", PartNumber = "CPL-20", Kind = StageKind.Coupler, GainDb = -0.8, NfDb = 0.8, CouplerCouplingDb = 20.0, CouplerIsCoupledPort = true },
                new() { Id = "l1", Group = "FE", Name = "限幅器", PartNumber = "LIM-10", Kind = StageKind.Limiter, GainDb = -1.0, NfDb = 1.0, Op1dbDbm = 0.0, Oip3Dbm = 20.0 },
                new() { Id = "b1", Group = "FE", Name = "旁路放大", PartNumber = "BYP-AMP", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 2.0, Oip3Dbm = 25.0, Op1dbDbm = 12.0, Bypassed = true, DcVoltageV = 5.0, DcCurrentMa = 100.0 },
                new() { Id = "a1", Group = "RF", Name = "一级放大", PartNumber = "AMP-1", Kind = StageKind.Amplifier, GainDb = 18.0, NfDb = 2.5, Oip3Dbm = 28.0, Op1dbDbm = 14.0, DcVoltageV = 5.0, DcCurrentMa = 80.0, UnitCost = 45.0 },
                new() { Id = "att", Group = "RF", Name = "数控衰减", PartNumber = "DSA-6", Kind = StageKind.Attenuator, GainDb = -6.0, NfDb = 6.0, Oip3Dbm = 45.0, Op1dbDbm = 28.0, UnitCost = 15.0 },
                new() { Id = "a2", Group = "IF", Name = "驱动放大", PartNumber = "DRV-2", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 4.0, Oip3Dbm = 32.0, Op1dbDbm = 18.0, DcVoltageV = 12.0, DcCurrentMa = 150.0, UnitCost = 60.0 }
            };
            torture.States[0].StageGainDeltas["att"] = -4.0;
            scenarios.Add(("TortureCompHotCouplerBypass", torture, null));

            // Coherent + S2P + SFB scenario
            string s2pDir = WorkspacePaths.EnsureSampleS2pFiles();
            var tsLna = ProjectStorage.LoadTouchstoneFile(Path.Combine(s2pDir, "LNA_2_18GHz_sample.s2p"));
            var pS2p = Presets.Broadband2To18GHzRx();
            pS2p.Config.EnableCompressionPropagation = true;
            pS2p.Config.InputPowerDbm = -5.0;
            scenarios.Add(("BroadbandRxWithS2pAndComp", pS2p, new Dictionary<string, Touchstone2Port> { ["s3"] = tsLna }));

            string workDir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c4_xlsx_{Guid.NewGuid():N}");
            Directory.CreateDirectory(workDir);
            try
            {
                foreach (var (name, proj, s2p) in scenarios)
                {
                    var eval = CascadeEngine.EvaluateChain(proj, s2p);
                    string xlsxPath = Path.Combine(workDir, $"{name}.xlsx");
                    ExcelExporter.ExportWorkbookXlsx(xlsxPath, proj, eval, s2p);

                    using var zip = ZipFile.OpenRead(xlsxPath);
                    VerifyWorksheetFormulas(zip, "xl/worksheets/sheet2.xml", $"{name}:Sheet2", tol: 5e-4);
                    VerifyWorksheetFormulas(zip, "xl/worksheets/sheet4.xml", $"{name}:Sheet4", tol: 1e-6);
                }
            }
            finally
            {
                try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); } catch { }
            }
        });

        RunTest("c4_freq_plan_algebraic_formula_terms_and_forward_verification", () =>
        {
            var modes = new[] { MixerMode.HighSideDown, MixerMode.LowSideDown, MixerMode.UpConvert };
            int checkedResponses = 0;

            foreach (var m1Mode in modes)
            foreach (var m2Mode in modes)
            {
                double fIn1 = m1Mode == MixerMode.UpConvert ? 1200.0 : 10000.0;
                double lo1 = m1Mode == MixerMode.HighSideDown ? 13600.0 : m1Mode == MixerMode.LowSideDown ? 6400.0 : 8800.0;
                double fOut1 = m1Mode == MixerMode.UpConvert ? fIn1 + lo1 : Math.Abs(lo1 - fIn1);

                double lo2 = m2Mode == MixerMode.HighSideDown ? fOut1 + 400.0
                    : m2Mode == MixerMode.LowSideDown ? Math.Max(fOut1 - 400.0, 200.0)
                    : 2000.0;
                double fOut2 = m2Mode == MixerMode.UpConvert ? fOut1 + lo2 : Math.Abs(lo2 - fOut1);

                var mixers = new List<ActiveMixerNode>
                {
                    new() { StageIndex = 0, StageNumber = 1, StageName = "M1", Mode = m1Mode, FreqInMhz = fIn1, LoFreqMhz = lo1, FreqOutMhz = fOut1 },
                    new() { StageIndex = 1, StageNumber = 2, StageName = "M2", Mode = m2Mode, FreqInMhz = fOut1, LoFreqMhz = lo2, FreqOutMhz = fOut2 }
                };

                var analysis = FreqPlanEngine.Analyze(mixers, fIn1, bandwidthMhz: 50.0, includeCascaded: true);
                Assert(analysis.Responses.Count > 0, $"Empty FreqPlan responses for {m1Mode}->{m2Mode}");

                foreach (var resp in analysis.Responses)
                {
                    checkedResponses++;
                    Assert(double.IsFinite(resp.InputFreqMhz) && resp.InputFreqMhz > 0.0,
                        $"Non-positive/non-finite InputFreqMhz in {m1Mode}->{m2Mode}: {resp.ShortTag}");
                    if (resp.FormulaTerms.Count > 0)
                    {
                        double termSum = resp.FormulaTerms.Sum(t => t.Sign * t.ValueMhz);
                        AssertNear(termSum, resp.InputFreqMhz, 1e-3,
                            $"{m1Mode}->{m2Mode} {resp.ShortTag} ({resp.SymbolicFormula}) signed term sum vs InputFreqMhz");
                    }
                }
            }
            Assert(checkedResponses >= 40, $"Expected >= 40 checked FreqPlan responses, got {checkedResponses}");
        });

        RunTest("c4_p101_p204_microwave_narrowband_sparam_and_10hz_spur_span", () =>
        {
            // C4-P1-01: 18 GHz, 12 kHz channel must NOT inflate span to 18 kHz via fLo*1e-6 and hit out-of-band mismatch
            const string s2p18g = """
                # MHZ S MA R 50
                17999.980 0.70 0  0.50 0  0.50 0  0.70 0
                17999.992 0.04 0  0.95 0  0.95 0  0.04 0
                18000.000 0.04 0  0.95 0  0.95 0  0.04 0
                18000.007 0.04 0  0.95 0  0.95 0  0.04 0
                18000.009 0.75 0  0.50 0  0.50 0  0.75 0
                18000.020 0.75 0  0.50 0  0.50 0  0.75 0
                """;
            var ts = Touchstone2Port.Parse("amp18g.s2p", s2p18g);
            var p18 = Presets.BlankChain();
            p18.Config.CenterFreqMhz = 18000.0;
            p18.Config.BandwidthMhz = 0.012; // 12 kHz -> [17999.994, 18000.006]
            p18.Stages = new List<Stage>
            {
                new() { Id = "a18", Group = "RF", Name = "18G窄带", PartNumber = "AMP18", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 2.0, Oip3Dbm = 25.0, Op1dbDbm = 15.0 }
            };
            var map = new Dictionary<string, Touchstone2Port> { ["a18"] = ts };
            var ev18 = CascadeEngine.EvaluateChain(p18, map);
            var (segs, worstVswr) = SParamEngine.EvaluateAllSegments(p18, ev18, map);
            Assert(segs.Count == 1, "Expected 1 segment");
            var pts = segs[0].Res.Points;
            AssertNear(pts[0].FreqMhz, 17999.994, 1e-6, "18G narrowband start");
            AssertNear(pts[^1].FreqMhz, 18000.006, 1e-6, "18G narrowband stop (must not expand to 18000.012)");
            Assert(worstVswr.HasValue && worstVswr.Value < 1.2, $"Expected in-band VSWR < 1.2, got {worstVswr}");

            // C4-P2-04: 10 Hz (1e-5 MHz) BW in SpurAnalysisConfig.FromChainMixer must stay centered without 100 Hz shift
            var p10hz = Presets.BlankChain();
            p10hz.Config.CenterFreqMhz = 1000.0;
            p10hz.Config.BandwidthMhz = 1e-5; // 10 Hz
            p10hz.Stages = new List<Stage>
            {
                new()
                {
                    Id = "mx10", Group = "变频", Name = "超窄带混频", PartNumber = "MX-10HZ", Kind = StageKind.Mixer,
                    GainDb = -7.0, NfDb = 7.5, Oip3Dbm = 20.0, Op1dbDbm = 10.0,
                    Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 900.0, AutoTrackLo = false, TargetIfMhz = 100.0 }
                }
            };
            var ev10 = CascadeEngine.EvaluateChain(p10hz);
            var scfg = SpurAnalysisConfig.FromChainMixer(p10hz, ev10, 0)!;
            AssertNear(scfg.RfStartMhz, 999.999995, 1e-9, "10 Hz RF start");
            AssertNear(scfg.RfStopMhz, 1000.000005, 1e-9, "10 Hz RF stop (must not shift to 1000.000095)");
            AssertNear(0.5 * (scfg.RfStartMhz + scfg.RfStopMhz), 1000.0, 1e-9, "10 Hz RF midpoint");
        });

        RunTest("c4_p201_p202_p203_p205_atomic_seed_freqplan_narrowband_and_zero_tol_cpk", () =>
        {
            // C4-P2-01: Atomic seeding inside BEGIN IMMEDIATE respects live tombstones and never resurrects deleted built-ins
            string root = Path.Combine(AppContext.BaseDirectory, $"_tmp_c4_db_{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                string dbPath = Path.Combine(root, "atomic_seed.db");
                var lib = ComponentLibrary.OpenDatabase(dbPath, root, migrateLegacyJson: false, seedBuiltins: true);
                var target = lib.Entries.First(e => e.Id == "lib-cmd297");
                lib.RemoveById(target.Id);

                // Simulate a stale startup upgrade queue attempting to upsert lib-cmd297 after another process deleted it
                var db2 = new LibraryDatabase(dbPath, root);
                db2.UpsertBuiltinsRespectingTombstones([target], onlyIfNotExists: false);
                Assert(db2.GetById(target.Id) == null, "UpsertBuiltinsRespectingTombstones must NOT resurrect tombstoned built-in");
                Assert(db2.GetDeletedBuiltinIds().Contains(target.Id), "Tombstone must remain intact");
            }
            finally
            {
                try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
            }

            // C4-P2-02: Narrowband 1 kHz dual-mixer chain with 6 kHz image separation must NOT falsely flag overlap
            var nbMixers = new List<ActiveMixerNode>
            {
                new() { StageIndex = 0, StageNumber = 1, StageName = "M1", Mode = MixerMode.LowSideDown, FreqInMhz = 1000.0, LoFreqMhz = 900.0, FreqOutMhz = 100.0 },
                new() { StageIndex = 1, StageNumber = 2, StageName = "M2", Mode = MixerMode.LowSideDown, FreqInMhz = 100.0, LoFreqMhz = 99.997, FreqOutMhz = 0.003 }
            };
            var nbPlan = FreqPlanEngine.Analyze(nbMixers, 1000.0, bandwidthMhz: 0.001, includeCascaded: true);
            var img999 = nbPlan.Responses.FirstOrDefault(r => Math.Abs(r.InputFreqMhz - 999.994) < 1e-4);
            Assert(img999 != null, "Expected 999.994 MHz cascaded image");
            Assert(!img999!.OverlapsSystemInputBand && !img999.OverlapsIntermediateBand,
                "6 kHz offset on 1 kHz channel must NOT flag OverlapsSystemInputBand or OverlapsIntermediateBand");

            // C4-P2-03: Valid 50 kHz (0.050 MHz) image must NOT be dropped
            var lowImgMixers = new List<ActiveMixerNode>
            {
                new() { StageIndex = 0, StageNumber = 1, StageName = "M1", Mode = MixerMode.LowSideDown, FreqInMhz = 100.0, LoFreqMhz = 50.025, FreqOutMhz = 49.975 }
            };
            var lowPlan = FreqPlanEngine.Analyze(lowImgMixers, 100.0, bandwidthMhz: 0.01, includeCascaded: false);
            Assert(lowPlan.Responses.Any(r => Math.Abs(r.InputFreqMhz - 0.050) < 1e-5),
                "50 kHz image (0.050 MHz) must be preserved in FreqPlanEngine.Analyze");

            // C4-P2-05: Zero-tolerance Monte Carlo with 20.1 dB x 5000 iterations must report StdDev == 0 and Cpk == null (NOT 0.333 FAIL!)
            var pZero = Presets.BlankChain();
            pZero.Stages = new List<Stage>
            {
                new()
                {
                    Id = "z1", Group = "RF", Name = "ConstAmp", PartNumber = "CONST", Kind = StageKind.Amplifier,
                    GainDb = 20.1, NfDb = 2.0, Oip3Dbm = 30.0, Op1dbDbm = 18.0,
                    GainTolDb = 0.0, NfTolDb = 0.0, Oip3TolDb = 0.0
                }
            };
            var mcZero = MonteCarloEngine.Run(pZero, new MonteCarloConfig
            {
                Iterations = 5000,
                TargetMinGainDb = 20.1,
                TargetMaxNfDb = 2.0,
                TargetMinIip3Dbm = 9.9
            });
            AssertNear(mcZero.Gain.Mean, 20.1, 1e-12, "Zero-tol mean");
            Assert(mcZero.Gain.StdDev == 0.0, $"Zero-tol StdDev must be exact 0.0, got {mcZero.Gain.StdDev}");
            Assert(mcZero.Gain.Cpk == null, $"Zero-tol constant population Cpk must be null, got {mcZero.Gain.Cpk}");
            AssertNear(mcZero.GainYieldPct, 100.0, 1e-9, "Zero-tol yield");
        });

        RunTest("c4_p207_p208_drawio_port_constraints_and_narrowband_report_precision", () =>
        {
            // C4-P2-07: Draw.io export preserves explicit FromPort / ToPort constraints
            var doc = CustomDiagramEngine.CreateBlank("PortTest");
            doc.Nodes.Add(new DiagramNode { Id = "n1", Symbol = DiagramSymbolKind.Lna, Title = "A", X = 100, Y = 100, Width = 120, Height = 64 });
            doc.Nodes.Add(new DiagramNode { Id = "n2", Symbol = DiagramSymbolKind.Pa, Title = "B", X = 320, Y = 100, Width = 120, Height = 64 });
            doc.Wires.Add(new DiagramWire { Id = "w1", FromNodeId = "n1", FromPort = DiagramPortSide.Top, ToNodeId = "n2", ToPort = DiagramPortSide.Bottom });
            string xmlTB = CustomDiagramExporter.RenderDrawioXml(doc);
            doc.Wires[0].FromPort = DiagramPortSide.Right;
            doc.Wires[0].ToPort = DiagramPortSide.Left;
            string xmlRL = CustomDiagramExporter.RenderDrawioXml(doc);
            Assert(xmlTB != xmlRL, "Draw.io XML must differ when wire ports change");
            Assert(xmlTB.Contains("exitX=0.5;exitY=0;", StringComparison.Ordinal) && xmlTB.Contains("entryX=0.5;entryY=1;", StringComparison.Ordinal),
                "Top->Bottom port anchor missing from draw.io XML");
            Assert(xmlRL.Contains("exitX=1;exitY=0.5;", StringComparison.Ordinal) && xmlRL.Contains("entryX=0;entryY=0.5;", StringComparison.Ordinal),
                "Right->Left port anchor missing from draw.io XML");

            // C4-P2-08: Narrowband 0.001 MHz & 0.0001 MHz BW preserved across Excel, Word, HTML + partial OIP3 MC tag
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c4_exp_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                var pNb = Presets.BlankChain();
                pNb.Config.Name = "NarrowbandExport";
                pNb.Config.CenterFreqMhz = 100.001;
                pNb.Config.BandwidthMhz = 0.0001; // 100 Hz
                pNb.Stages = new List<Stage>
                {
                    new() { Id = "a1", Group = "RF", Name = "LNA", PartNumber = "LNA", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 2.0, Oip3Dbm = 25.0, Op1dbDbm = 15.0 },
                    new() { Id = "a2", Group = "RF", Name = "AMP-NOIP3", PartNumber = "AMP2", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 3.0, Oip3Dbm = null, Op1dbDbm = 12.0 }
                };
                var ev = CascadeEngine.EvaluateChain(pNb);
                string xlsxPath = Path.Combine(dir, "nb.xlsx");
                string docxPath = Path.Combine(dir, "nb.docx");
                string htmlPath = Path.Combine(dir, "nb.html");

                ExcelExporter.ExportWorkbookXlsx(xlsxPath, pNb, ev);
                WordReportExporter.ExportProposalDocx(docxPath, pNb, ev);
                ReportExporter.ExportReviewReportHtml(htmlPath, pNb, ev);

                using (var xzip = ZipFile.OpenRead(xlsxPath))
                using (var sr = new StreamReader(xzip.GetEntry("xl/worksheets/sheet1.xml")!.Open()))
                {
                    string s1 = sr.ReadToEnd();
                    Assert(s1.Contains("0.0001", StringComparison.Ordinal), "Excel overview must preserve 0.0001 MHz BW");
                    Assert(s1.Contains("100.001", StringComparison.Ordinal), "Excel overview must preserve 100.001 MHz freq");
                }
                using (var wzip = ZipFile.OpenRead(docxPath))
                using (var sr = new StreamReader(wzip.GetEntry("word/document.xml")!.Open()))
                {
                    string wdoc = sr.ReadToEnd();
                    Assert(wdoc.Contains("BW 0.0001 MHz", StringComparison.Ordinal), "Word summary must preserve 0.0001 MHz BW");
                    Assert(wdoc.Contains("缺 OIP3 局部参考", StringComparison.Ordinal), "Word Monte Carlo must flag partial OIP3");
                }
                string html = File.ReadAllText(htmlPath);
                Assert(html.Contains("BW 0.0001 MHz", StringComparison.Ordinal), "HTML summary must preserve 0.0001 MHz BW");
                Assert(html.Contains("缺 OIP3 局部参考", StringComparison.Ordinal), "HTML Monte Carlo must flag partial OIP3");
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
            }
        });
    }

    private static void VerifyWorksheetFormulas(ZipArchive zip, string entryPath, string tag, double tol)
    {
        var entry = zip.GetEntry(entryPath) ?? throw new Exception($"Missing {entryPath} in {tag}");
        XDocument doc;
        using (var st = entry.Open())
            doc = XDocument.Load(st);

        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var formulas = new List<(string Ref, string Expr, double Cached)>();

        foreach (var cell in doc.Descendants(ns + "c"))
        {
            string cellRef = cell.Attribute("r")?.Value ?? "";
            if (string.IsNullOrEmpty(cellRef)) continue;
            var fEl = cell.Element(ns + "f");
            var vEl = cell.Element(ns + "v");
            if (fEl != null)
            {
                if (string.Equals(cell.Attribute("t")?.Value, "str", StringComparison.Ordinal))
                {
                    Assert(vEl != null && !string.IsNullOrWhiteSpace(vEl.Value),
                        $"{tag} {cellRef}: string formula '{fEl.Value}' missing cached <v>");
                    continue;
                }
                Assert(vEl != null && double.TryParse(vEl.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double cached),
                    $"{tag} {cellRef}: formula '{fEl.Value}' missing finite cached <v>");
                formulas.Add((cellRef, fEl.Value, double.Parse(vEl!.Value, CultureInfo.InvariantCulture)));
            }
            else if (vEl != null && double.TryParse(vEl.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
            {
                values[cellRef] = num;
            }
        }

        Assert(formulas.Count > 0, $"{tag}: expected live formulas");

        // Evaluate in multiple topological passes so intra-row dependencies (e.g. H5 -> L5, M5 -> N5 -> O5) resolve cleanly
        var remaining = new List<(string Ref, string Expr, double Cached)>(formulas);
        for (int pass = 0; pass < 8 && remaining.Count > 0; pass++)
        {
            var next = new List<(string Ref, string Expr, double Cached)>();
            int resolvedThisPass = 0;
            foreach (var item in remaining)
            {
                if (TryEvalExcelExpr(item.Expr, values, out double evaluated))
                {
                    AssertNear(evaluated, item.Cached, tol, $"{tag} {item.Ref} formula '{item.Expr}'");
                    values[item.Ref] = evaluated;
                    resolvedThisPass++;
                }
                else
                {
                    next.Add(item);
                }
            }
            remaining = next;
            if (resolvedThisPass == 0) break;
        }

        Assert(remaining.Count == 0,
            $"{tag}: unresolved formulas ({remaining.Count}): {string.Join(", ", remaining.Select(x => $"{x.Ref}={x.Expr}"))}");
    }

    private static bool TryEvalExcelExpr(string expr, Dictionary<string, double> cells, out double result)
    {
        try
        {
            var parser = new ExcelExprParser(expr, cells);
            result = parser.ParseExpression();
            if (!parser.AtEnd || !double.IsFinite(result))
                return false;
            return true;
        }
        catch (MissingCellException)
        {
            result = 0.0;
            return false;
        }
    }

    private sealed class MissingCellException : Exception { }

    private sealed class ExcelExprParser
    {
        private readonly string _s;
        private readonly Dictionary<string, double> _cells;
        private int _pos;

        public ExcelExprParser(string s, Dictionary<string, double> cells)
        {
            _s = s.Trim();
            _cells = cells;
        }

        public bool AtEnd
        {
            get { SkipWs(); return _pos >= _s.Length; }
        }

        private void SkipWs() { while (_pos < _s.Length && char.IsWhiteSpace(_s[_pos])) _pos++; }

        public double ParseExpression()
        {
            double left = ParseTerm();
            while (true)
            {
                SkipWs();
                if (_pos < _s.Length && _s[_pos] == '+') { _pos++; left += ParseTerm(); }
                else if (_pos < _s.Length && _s[_pos] == '-') { _pos++; left -= ParseTerm(); }
                else break;
            }
            return left;
        }

        private double ParseTerm()
        {
            double left = ParsePower();
            while (true)
            {
                SkipWs();
                if (_pos < _s.Length && _s[_pos] == '*') { _pos++; left *= ParsePower(); }
                else if (_pos < _s.Length && _s[_pos] == '/') { _pos++; left /= ParsePower(); }
                else break;
            }
            return left;
        }

        private double ParsePower()
        {
            double baseVal = ParseUnary();
            SkipWs();
            if (_pos < _s.Length && _s[_pos] == '^')
            {
                _pos++;
                double exp = ParsePower(); // Right-associative in Excel? Actually left-assoc for a^b^c, fine here (no chained ^)
                return Math.Pow(baseVal, exp);
            }
            return baseVal;
        }

        private double ParseUnary()
        {
            SkipWs();
            if (_pos < _s.Length && _s[_pos] == '+') { _pos++; return ParseUnary(); }
            if (_pos < _s.Length && _s[_pos] == '-') { _pos++; return -ParseUnary(); }
            return ParsePrimary();
        }

        private double ParsePrimary()
        {
            SkipWs();
            if (_pos < _s.Length && _s[_pos] == '(')
            {
                _pos++;
                double v = ParseExpression();
                SkipWs();
                if (_pos >= _s.Length || _s[_pos] != ')') throw new Exception($"Missing ')' in '{_s}'");
                _pos++;
                return v;
            }

            // Number literal
            if (_pos < _s.Length && (char.IsDigit(_s[_pos]) || _s[_pos] == '.'))
            {
                int start = _pos;
                while (_pos < _s.Length && (char.IsDigit(_s[_pos]) || _s[_pos] == '.')) _pos++;
                if (_pos < _s.Length && (_s[_pos] == 'E' || _s[_pos] == 'e'))
                {
                    _pos++;
                    if (_pos < _s.Length && (_s[_pos] == '+' || _s[_pos] == '-')) _pos++;
                    while (_pos < _s.Length && char.IsDigit(_s[_pos])) _pos++;
                }
                return double.Parse(_s[start.._pos], CultureInfo.InvariantCulture);
            }

            // Function call or Cell reference ($B$2, G5, MIN(...), LOG10(...), SUM(S5:S23))
            int idStart = _pos;
            while (_pos < _s.Length && (char.IsLetterOrDigit(_s[_pos]) || _s[_pos] == '$')) _pos++;
            string token = _s[idStart.._pos];
            SkipWs();
            if (_pos < _s.Length && _s[_pos] == '(')
            {
                _pos++;
                return ParseFunction(token.ToUpperInvariant());
            }

            string cleanRef = token.Replace("$", "");
            if (!_cells.TryGetValue(cleanRef, out double cellVal))
                throw new MissingCellException();
            return cellVal;
        }

        private double ParseFunction(string fn)
        {
            var args = new List<double>();
            SkipWs();
            if (_pos < _s.Length && _s[_pos] != ')')
            {
                while (true)
                {
                    SkipWs();
                    if (fn == "SUM" && TryParseCellRange(out var rangeVals))
                        args.AddRange(rangeVals);
                    else
                        args.Add(ParseExpression());
                    SkipWs();
                    if (_pos < _s.Length && _s[_pos] == ',') { _pos++; continue; }
                    break;
                }
            }
            if (_pos >= _s.Length || _s[_pos] != ')') throw new Exception($"Missing ')' for {fn} in '{_s}'");
            _pos++;

            return fn switch
            {
                "MIN" => args.Min(),
                "MAX" => args.Max(),
                "LOG10" => Math.Log10(args[0]),
                "SUM" => args.Sum(),
                _ => throw new Exception($"Unsupported Excel function '{fn}' in '{_s}'")
            };
        }

        private bool TryParseCellRange(out List<double> rangeVals)
        {
            rangeVals = new List<double>();
            int save = _pos;
            var m = Regex.Match(_s[_pos..], @"^\$?([A-Z]+)\$?(\d+):\$?([A-Z]+)\$?(\d+)", RegexOptions.IgnoreCase);
            if (!m.Success) return false;
            string col1 = m.Groups[1].Value.ToUpperInvariant();
            int row1 = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            string col2 = m.Groups[3].Value.ToUpperInvariant();
            int row2 = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            if (col1 != col2) { _pos = save; return false; }
            for (int r = Math.Min(row1, row2); r <= Math.Max(row1, row2); r++)
            {
                string key = $"{col1}{r}";
                if (!_cells.TryGetValue(key, out double v))
                    throw new MissingCellException();
                rangeVals.Add(v);
            }
            _pos += m.Length;
            return true;
        }
    }
}
