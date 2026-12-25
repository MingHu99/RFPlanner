using System.IO.Compression;
using System.Numerics;
using System.Xml.Linq;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class PhysicsAndExportTests
{
    public static void RunAll()
    {
        RunTest("rf_physics_passive_clamp_limiter_tx_pae_auto_lo_and_temp_consistency", () =>
        {
            // 1. Passive stage positive gain clamped <= 0 (both base and state delta)
            var p = Presets.BlankChain();
            p.Stages = new List<Stage>
            {
                new() { Id = "att1", Group = "FE", Name = "误设正增益衰减器", PartNumber = "ATT-BAD", Kind = StageKind.Attenuator, GainDb = 5.0, NfDb = 0.0 }
            };
            var evBad = CascadeEngine.EvaluateChain(p);
            AssertNear(evBad.Stages[0].StageGainDb, 0.0, 1e-6, "Passive gain must be clamped <= 0");
            AssertNear(evBad.Stages[0].StageNfDb, 0.0, 1e-6, "Clamped passive NF must be 0");

            // 2. IEEE noise temperature consistency at 358.15 K
            var pHot = Presets.Broadband2To18GHzRx();
            pHot.Config.TemperatureK = 358.15;
            var evHot = CascadeEngine.EvaluateChain(pHot);
            double fLin = Math.Pow(10.0, evHot.Summary.TotalNfDb / 10.0);
            double effT = 358.15 + (fLin - 1.0) * CascadeEngine.T0Kelvin;
            double expectedMds = 10.0 * Math.Log10(1.380649e-23 * effT * pHot.Config.BandwidthMhz * 1e6 * 1000.0);
            AssertNear(evHot.Summary.MdsDbm, expectedMds, 1e-4, "Hot IEEE MDS formula consistency");

            // 3. Limiter flat-leakage clamping protects downstream LNA
            var pLim = Presets.BlankChain();
            pLim.Config.InputPowerDbm = 25.0;
            pLim.Config.EnableLimiterClamping = true;
            pLim.Stages = new List<Stage>
            {
                new() { Id = "lim", Group = "FE", Name = "限幅器", PartNumber = "VLM-183+", Kind = StageKind.Limiter, GainDb = -0.8, NfDb = 0.8, Op1dbDbm = 14.0, MaxPinDbm = 36.0 },
                new() { Id = "lna", Group = "FE", Name = "低噪放", PartNumber = "HMC902", Kind = StageKind.Amplifier, GainDb = 19.0, NfDb = 1.9, Op1dbDbm = 18.0, MaxPinDbm = 20.0 }
            };
            var evLim = CascadeEngine.EvaluateChain(pLim);
            Assert(evLim.Stages[0].LimiterClamped, "Limiter must clamp when Pin + G > OP1dB");
            AssertNear(evLim.Stages[0].PoutDbm, 14.0, 1e-6, "Limiter Pout must clamp at OP1dB");
            AssertNear(evLim.Stages[1].PinDbm, 14.0, 1e-6, "Downstream LNA Pin must see clamped 14 dBm, not 24.2 dBm");
            Assert(evLim.Stages[1].StatusReason == null || !evLim.Stages[1].StatusReason!.Contains("耐受"), "Clamped limiter must protect LNA from MaxPin burn-out");

            // 4. Optional Rapp compression propagation & PinSweep limiter clamping
            var pComp = pLim.Clone();
            pComp.Config.EnableCompressionPropagation = true;
            var evComp = CascadeEngine.EvaluateChain(pComp);
            Assert(evComp.Stages[1].PoutDbm < evComp.Stages[1].PoutLinearDbm - 5.0, "Rapp compression propagation must reduce saturated LNA output");
            var swLim = CascadeEngine.SweepInputPower(pLim, -20.0, 30.0, 11);
            Assert(swLim[^1].PoutCompressedDbm < swLim[^1].PoutLinearDbm - 10.0, "PinSweep must reflect frontend limiter clamping at +30 dBm");
            Assert(swLim[^1].PoutCompressedDbm <= swLim[^2].PoutCompressedDbm + 0.05, "PinSweep output above limiter knee must flatten");

            // 4b. BuildBriefBlocks must NOT flag bypassed mixer as HasMixer
            var pBypMx = Presets.Broadband2To18GHzRx();
            int mxBypIdx = pBypMx.Stages.FindIndex(s => s.Mixer != null);
            pBypMx.Stages[mxBypIdx].Bypassed = true;
            var briefBlocks = CascadeEngine.BuildBriefBlocks(CascadeEngine.EvaluateChain(pBypMx));
            Assert(!briefBlocks.Any(b => b.HasMixer), "BuildBriefBlocks must not flag bypassed mixer block as HasMixer");

            // 5. Mixer AutoTrackLo tracks RF input frequency to hold fixed IF
            var pAuto = Presets.BlankChain();
            pAuto.Config.CenterFreqMhz = 15000.0;
            pAuto.Stages = new List<Stage>
            {
                new()
                {
                    Id = "mx", Group = "变频", Name = "跟踪混频", PartNumber = "MX-TRK", Kind = StageKind.Mixer,
                    GainDb = -8.0, NfDb = 8.5,
                    Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 11200.0, AutoTrackLo = true, TargetIfMhz = 1200.0 }
                }
            };
            var evAuto = CascadeEngine.EvaluateChain(pAuto);
            AssertNear(evAuto.Stages[0].EffectiveLoFreqMhz!.Value, 16200.0, 1e-6, "AutoTrackLo high-side LO at 15 GHz -> 16.2 GHz");
            AssertNear(evAuto.Stages[0].FreqOutMhz, 1200.0, 1e-6, "AutoTrackLo output IF locked to 1200 MHz");

            // 6. Standalone Filter out-of-band warning
            var pFlt = Presets.BlankChain();
            pFlt.Config.CenterFreqMhz = 5000.0;
            pFlt.Stages = new List<Stage>
            {
                new() { Id = "f1", Group = "FE", Name = "X波段带通", PartNumber = "BPF-X", Kind = StageKind.Filter, FilterType = FilterType.BandPass, FilterPassbandStartMhz = 8000, FilterPassbandStopMhz = 12000, FilterRejectionDb = 50, GainDb = -2.0, NfDb = 2.0 }
            };
            var evFlt = CascadeEngine.EvaluateChain(pFlt);
            Assert(evFlt.Stages[0].Status != LevelStatus.Normal, "Standalone filter out-of-band must emit warning");

            // 7. TX Preset PAE, DC power, and Spec Compliance Matrix
            var pTx = Presets.Broadband2To18GHzTx();
            var evTx = CascadeEngine.EvaluateChain(pTx);
            Assert(evTx.Summary.Direction == ChainDirection.Transmit, "TX preset must be Transmit mode");
            Assert(evTx.Summary.TotalDcPowerW > 5.0, "TX preset should report realistic PA DC power");
            Assert(evTx.Summary.PaePct.HasValue && evTx.Summary.PaePct.Value > 3.0, $"TX backed-off PAE should be > 3%, got {evTx.Summary.PaePct}");
            pTx.ActiveState = 2; // Full-power state near OP1dB
            var evTxHi = CascadeEngine.EvaluateChain(pTx);
            Assert(evTxHi.Summary.PaePct is double hiPae && evTx.Summary.PaePct is double nomPae && hiPae > nomPae,
                "TX full-power state PAE should exceed nominal backed-off PAE");
            var checks = CascadeEngine.EvaluateSpecCompliance(pTx, evTx, 1.5);
            Assert(checks.Count >= 3, "TX preset should generate compliance checks");
        });

        RunTest("touchstone_5col_noise_75ohm_renorm_unclamped_gd_oob_and_vswr_mismatch", () =>
        {
            // 1. Touchstone 1.0 with trailing 5-column noise block & 75-ohm matched load / 6 dB attenuator renormalization
            string s2p75 = """
                ! 75 ohm matched load (2 GHz) & 6 dB matched pad (10 GHz) + trailing noise parameter block
                # GHZ S RI R 75
                2.0  0.0 0.0  0.0 0.0  0.0 0.0  0.0 0.0
                10.0 0.0 0.0  0.5 0.0  0.5 0.0  0.0 0.0
                ! Noise data block (5 cols per line, freq restarts)
                2.0  1.2  0.3  45.0  0.15
                10.0 1.8  0.4  60.0  0.20
                """;
            var ts75 = Touchstone2Port.Parse("pad75.s2p", s2p75);
            Assert(ts75.Points.Count == 2, $"Expected 2 S-param rows (ignoring 5-col noise), got {ts75.Points.Count}");
            // Exact 75->50 ohm matched termination: S11' = (75-50)/(75+50) = +0.2
            var pt2 = ts75.SampleAt(2000.0);
            AssertNear(pt2.S11.Real, 0.2, 1e-6, "75->50 ohm matched load S11.Real");
            AssertNear(pt2.S11.Imaginary, 0.0, 1e-6, "75->50 ohm matched load S11.Imag");
            // Exact 75->50 ohm 6 dB matched pad: r=-0.2, S11' = 0.2*0.75/0.99 = 0.151515, S21' = 0.5*0.96/0.99 = 0.484848
            var pt10 = ts75.SampleAt(10000.0);
            AssertNear(pt10.S11.Real, 0.2 * 0.75 / 0.99, 1e-6, "75->50 ohm 6 dB pad S11");
            AssertNear(pt10.S21.Real, 0.5 * 0.96 / 0.99, 1e-6, "75->50 ohm 6 dB pad S21");

            // 2. Touchstone 2.0 [Noise Data] / [End] handling
            string s2pV2 = """
                [Version] 2.0
                # MHZ S MA R 50
                [Number of Ports] 2
                [Network Data]
                1000 0.1 0 0.8 0 0.8 0 0.1 0
                2000 0.1 0 0.8 -126.0 0.8 -126.0 0.1 0
                [Noise Data]
                1000 1.5 0.2 30 0.1
                [End]
                """;
            var tsV2 = Touchstone2Port.Parse("saw_v2.s2p", s2pV2);
            Assert(tsV2.Points.Count == 2, $"Touchstone 2.0 expected 2 rows, got {tsV2.Points.Count}");

            // 3. Unclamped group delay (>200 ns) & out-of-range S2P warning
            // Phase drop of 126 deg over 1000 MHz => tau = -dphi/(360*df) = 126 / (360 * 1e9) = 0.35 ns; build a 350 ns SAW filter over 10 MHz
            string saw350 = """
                # MHZ S MA R 50
                100.0 0.1 0 0.8 0.0 0.8 0.0 0.1 0
                101.0 0.1 0 0.8 -126.0 0.8 -126.0 0.1 0
                """;
            var tsSaw = Touchstone2Port.Parse("saw350.s2p", saw350);
            var pSaw = Presets.BlankChain();
            pSaw.Config.CenterFreqMhz = 100.5;
            pSaw.Stages = new List<Stage>
            {
                new() { Id = "saw1", Group = "IF", Name = "SAW滤波", PartNumber = "SAW-350NS", Kind = StageKind.Filter, GainDb = -1.94, NfDb = 1.94 }
            };
            var evSaw = CascadeEngine.EvaluateChain(pSaw);
            var segSaw = SParamEngine.DetectSegments(pSaw, evSaw)[0];
            var swSawOob = SParamEngine.SweepSParameters(pSaw, evSaw, new Dictionary<string, Touchstone2Port> { ["saw1"] = tsSaw }, segSaw, 95.0, 105.0, 41);
            Assert(swSawOob.OutOfRangeWarnings.Count == 1, "Sweep outside [100, 101] MHz must emit S2P out-of-range warning");
            var swSawInBand = SParamEngine.SweepSParameters(pSaw, evSaw, new Dictionary<string, Touchstone2Port> { ["saw1"] = tsSaw }, segSaw, 100.0, 101.0, 21);
            double midGd = swSawInBand.Points[10].GroupDelayNs;
            AssertNear(midGd, 350.0, 1.0, $"350 ns SAW group delay must NOT be clipped to 200 ns (got {midGd:F1} ns)");

            // 4. Corrected VSWR mismatch ripple: two stages with VSWR=2.0 (Gamma=1/3), symmetric ±half-span = 10*log10((1+1/9)/(1-1/9)) = 0.9691 dB
            var pMis = Presets.BlankChain();
            pMis.Stages = new List<Stage>
            {
                new() { Id = "a1", Group = "FE", Name = "A1", PartNumber = "A1", Kind = StageKind.Amplifier, GainDb = 10, NfDb = 2, VswrIn = 1.0, VswrOut = 2.0 },
                new() { Id = "a2", Group = "FE", Name = "A2", PartNumber = "A2", Kind = StageKind.Amplifier, GainDb = 10, NfDb = 2, VswrIn = 2.0, VswrOut = 1.0 }
            };
            var mis = SParamEngine.ComputeVswrMismatch(pMis, CascadeEngine.EvaluateChain(pMis));
            AssertNear(mis.WorstInterfaceRippleDb, 10.0 * Math.Log10((1.0 + 1.0 / 9.0) / (1.0 - 1.0 / 9.0)), 1e-4, "Corrected VSWR mismatch ripple");
        });

        RunTest("spur_clean_windows_recheck_upconvert_image_and_narrowband_if", () =>
        {
            // 1. UpConvert image ordering and no false RF filter suppression of lower sideband (1, -1)
            var upCfg = new SpurAnalysisConfig
            {
                RfStartMhz = 950.0, RfStopMhz = 1450.0,
                IfCenterMhz = 10000.0, IfBwMhz = 500.0,
                LoFreqMhz = 8800.0, Mode = MixerMode.UpConvert,
                RfFilterRejectionDb = 50.0, MaxM = 5, MaxN = 5
            };
            var upRes = SpurEngine.AnalyzeSpurs(upCfg);
            Assert(upRes.ImageLowMhz <= upRes.ImageHighMhz, "UpConvert image low must be <= image high");

            // 2. FromChainMixer skips bypassed mixers & allows narrowband 0.2 MHz IF
            var pNb = Presets.Broadband2To18GHzRx();
            pNb.Config.BandwidthMhz = 0.2;
            int mxIdx = pNb.Stages.FindIndex(s => s.Mixer != null);
            var cfgNb = SpurAnalysisConfig.FromChainMixer(pNb, CascadeEngine.EvaluateChain(pNb), mxIdx);
            Assert(cfgNb != null && Math.Abs(cfgNb.IfBwMhz - 0.2) < 1e-6, "Narrowband 0.2 MHz IF must NOT be clamped to 10 MHz");

            pNb.Stages[mxIdx].Bypassed = true;
            Assert(SpurAnalysisConfig.FromChainMixer(pNb, CascadeEngine.EvaluateChain(pNb), mxIdx) == null, "Bypassed mixer must return null SpurAnalysisConfig");

            // 3. Clean IF windows actually remain clean when evaluated at candLo!
            var rxCfg = SpurAnalysisConfig.FromChainMixer(Presets.Broadband2To18GHzRx(), CascadeEngine.EvaluateChain(Presets.Broadband2To18GHzRx()), mxIdx)!;
            var rxSpur = SpurEngine.AnalyzeSpurs(rxCfg);
            double rfMid = 0.5 * (rxCfg.RfStartMhz + rxCfg.RfStopMhz);
            foreach (var win in rxSpur.CleanWindows.Take(3))
            {
                double? candLo = SpurEngine.ComputeLoForTargetIf(rfMid, win.CenterMhz, rxCfg.Mode);
                Assert(candLo.HasValue, "Clean window must have valid target LO");
                var checkCfg = rxCfg.Clone();
                checkCfg.IfCenterMhz = win.CenterMhz;
                checkCfg.LoFreqMhz = candLo!.Value;
                var recheck = SpurEngine.AnalyzeSpurs(checkCfg);
                Assert(!recheck.InBandSpurs.Any(s => s.Severity == SpurSeverity.Critical && s.LevelDbc > -55.0),
                    $"Clean IF window {win.CenterMhz:F0} MHz had unexpected critical spur at candLo={candLo.Value:F0} MHz");
            }
        });

        RunTest("monte_carlo_passive_only_and_remove_asset_default_promotion", () =>
        {
            // 1. Pure passive chain Monte Carlo: Iip3Available == false and YieldPct valid
            var pPas = Presets.BlankChain();
            pPas.Stages = new List<Stage>
            {
                new() { Id = "c1", Group = "FE", Name = "电缆", PartNumber = "CBL", Kind = StageKind.Cable, GainDb = -2.0, NfDb = 2.0, GainTolDb = 0.3 },
                new() { Id = "f1", Group = "FE", Name = "滤波", PartNumber = "BPF", Kind = StageKind.Filter, GainDb = -3.0, NfDb = 3.0, GainTolDb = 0.5 }
            };
            var mc = MonteCarloEngine.Run(pPas, new MonteCarloConfig { Iterations = 400, TargetMinGainDb = -6.0, TargetMaxNfDb = 6.0, TargetMinIip3Dbm = 0.0 });
            Assert(!mc.Iip3Available, "Pure passive linear chain must set Iip3Available = false");
            Assert(double.IsFinite(mc.YieldPct) && mc.YieldPct > 50.0, $"Passive chain yield should be finite & high, got {mc.YieldPct}");

            // 2. RemoveAsset auto-promotes next remaining asset of same kind to default
            string dir = Path.Combine(WorkspacePaths.LibraryDir(), ".test_promote_" + Guid.NewGuid().ToString("N")[..6]);
            try
            {
                var db = new LibraryDatabase(Path.Combine(dir, "p.db"), dir);
                var e = new LibraryEntry { Id = "c-prom", Vendor = "ADI", Stage = Stage.DefaultForKind(StageKind.Amplifier, "c-prom") };
                e.Stage.PartNumber = "PROM-1";
                db.UpsertEntry(e);
                string src1 = Path.Combine(dir, "a1.s2p");
                string src2 = Path.Combine(dir, "a2.s2p");
                File.WriteAllText(src1, "# GHZ S RI R 50\n2.0 0 0 1 0 1 0 0 0\n");
                File.WriteAllText(src2, "# GHZ S RI R 50\n2.0 0 0 1 0 1 0 0 0\n");
                var a1 = db.AttachAssetFile("c-prom", LibraryAssetKind.S2p, src1, "S1", makeDefault: true);
                var a2 = db.AttachAssetFile("c-prom", LibraryAssetKind.S2p, src2, "S2", makeDefault: false);
                db.RemoveAsset(a1.Id);
                var reloaded = db.GetById("c-prom")!;
                Assert(reloaded.Assets.Count == 1 && reloaded.Assets[0].Id == a2.Id && reloaded.Assets[0].IsDefault,
                    "Deleting default S2P must automatically promote remaining S2P to IsDefault = true");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        });

        RunTest("word_docx_excel_xlsx_html_and_csv_formula_injection_exports", () =>
        {
            var p = Presets.DualConversion20StageRx();
            p.Config.DocNumber = "RFP-2026-001";
            p.Config.WorkFrequencyStartMhz = 2000;
            p.Config.WorkFrequencyStopMhz = 18000;
            static void CheckScope(string content) =>
                Assert(content.Contains("2000–18000 MHz") && content.Contains("步长 400 MHz") &&
                    content.Contains("规格判定仅针对当前工作点"), "Report missing independent band and analysis scope");
            p.Config.Author = "RF Team";
            p.Config.DesignNotes = "双变频 2-18 GHz 接收机方案评审";
            var ev = CascadeEngine.EvaluateChain(p);

            string baseDir = Path.Combine(WorkspacePaths.ExportsDir(), ".test_exports_" + Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(baseDir);
            try
            {
                // Minimal valid 1x1 PNG header + bytes for testing embedded diagram wiring
                byte[] dummyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=");

                string docxPath = Path.Combine(baseDir, "proposal.docx");
                WordReportExporter.ExportProposalDocx(docxPath, p, ev, null, p.MonteCarlo, p.PhaseNoiseProfiles, dummyPng, dummyPng);
                Assert(File.Exists(docxPath), "DOCX file not created");
                using (var zip = ZipFile.OpenRead(docxPath))
                {
                    Assert(zip.GetEntry("[Content_Types].xml") != null, "DOCX missing [Content_Types].xml");
                    Assert(zip.GetEntry("word/styles.xml") != null, "DOCX missing styles.xml");
                    Assert(zip.GetEntry("word/media/brief_diagram.png") != null, "DOCX missing brief diagram PNG");
                    Assert(zip.GetEntry("word/media/detailed_diagram.png") != null, "DOCX missing detailed diagram PNG");
                    using var sr = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
                    string docXml = sr.ReadToEnd();
                    CheckScope(docXml);
                    var xdoc = XDocument.Parse(docXml); // Throws if XML malformed!
                    Assert(xdoc.Root != null);
                    Assert(docXml.Contains("<w:tblGrid>") && docXml.Contains("<w:gridCol "), "DOCX tables must declare OOXML w:tblGrid/w:gridCol");
                    Assert(docXml.Contains("RFP-2026-001") && docXml.Contains("LO1") && docXml.Contains("LO2") && docXml.Contains("聚合 BOM"),
                        "DOCX missing expected proposal sections");
                }

                string xlsxPath = Path.Combine(baseDir, "budget.xlsx");
                ExcelExporter.ExportWorkbookXlsx(xlsxPath, p, ev, null);
                Assert(File.Exists(xlsxPath), "XLSX file not created");
                using (var zip = ZipFile.OpenRead(xlsxPath))
                {
                    Assert(zip.GetEntry("xl/workbook.xml") != null, "XLSX missing workbook.xml");
                    Assert(zip.GetEntry("xl/styles.xml") != null, "XLSX missing styles.xml");
                    for (int si = 1; si <= 4; si++)
                    {
                        using var sr = new StreamReader(zip.GetEntry($"xl/worksheets/sheet{si}.xml")!.Open());
                        string xml = sr.ReadToEnd();
                        if (si == 1) CheckScope(xml);
                        var xdoc = XDocument.Parse(xml);
                        Assert(xdoc.Root != null, $"XLSX sheet{si} XML invalid");
                        if (si == 2)
                            Assert(xml.Contains("10*LOG10(") && xml.Contains("SUM(") && xml.Contains("MIN("), "XLSX Sheet 2 missing live Friis/SUM/Limiter MIN formulas");
                    }
                }

                string htmlPath = Path.Combine(baseDir, "report.html");
                ReportExporter.ExportReviewReportHtml(htmlPath, p, ev);
                string html = File.ReadAllText(htmlPath);
                CheckScope(html);
                Assert(html.Contains("系统指标合规核查矩阵") && html.Contains("LO1") && html.Contains("LO2") && html.Contains("聚合 BOM"),
                    "Upgraded HTML report missing expected sections");

                // CSV formula-injection neutralization
                var pEvil = Presets.BlankChain();
                pEvil.Stages[0].Name = "=HYPERLINK(\"http://evil\",\"click\")";
                string csvPath = Path.Combine(baseDir, "evil.csv");
                ProjectStorage.ExportCascadeCsv(csvPath, pEvil, CascadeEngine.EvaluateChain(pEvil));
                string csv = File.ReadAllText(csvPath);
                Assert(csv.Contains("'=HYPERLINK"), "CSV exporter must neutralize leading '=' formula injection");
            }
            finally
            {
                if (Directory.Exists(baseDir)) Directory.Delete(baseDir, recursive: true);
            }
        });

        RunTest("round2_agc_sweep_broadband_freq_sweep_passive_sparam_and_lo_presets", () =>
        {
            // 1. AGC Attenuation Sweep: NF increases and IIP3 rises as DSA attenuation increases (0 -> 30 dB)
            var rx = Presets.Broadband2To18GHzRx();
            var (agcIdx, agcLbl, agcPts) = CascadeEngine.SweepAttenuation(rx, null, 30.0, 31);
            Assert(agcIdx == 4 && agcLbl.Contains("HMC1119"), $"Expected DSA at S5 (idx 4), got {agcIdx} {agcLbl}");
            Assert(agcPts.Count == 31);
            AssertNear(agcPts[0].AttenuationDb, 0.0, 1e-6, "AGC start 0 dB");
            AssertNear(agcPts[^1].AttenuationDb, 30.0, 1e-6, "AGC stop 30 dB");
            Assert(agcPts[^1].TotalGainDb < agcPts[0].TotalGainDb - 29.5, "30 dB attenuation must drop total gain by 30 dB");
            Assert(agcPts[^1].TotalNfDb > agcPts[0].TotalNfDb, "Higher attenuation must degrade cascade NF");
            Assert(agcPts[^1].TotalIip3Dbm!.Value > agcPts[0].TotalIip3Dbm!.Value, "Post-LNA attenuation must improve backend-limited IIP3");

            // 2. Broadband Frequency Sweep: auto-tracks 4-channel SFB (CH1 -3.8 -> CH4 -5.2 dB) + real S2P delta
            string s2pDir = WorkspacePaths.EnsureSampleS2pFiles();
            var lnaS2p = ProjectStorage.LoadTouchstoneFile(Path.Combine(s2pDir, "LNA_2_18GHz_sample.s2p"));
            var fPtsNoS2p = CascadeEngine.SweepFrequency(rx, 2000.0, 18000.0, 17, null, autoTrackFilterBanks: true);
            Assert(fPtsNoS2p.Count == 17);
            Assert(fPtsNoS2p[0].ActiveBandSummary != null && fPtsNoS2p[0].ActiveBandSummary!.Contains("CH1"), "2 GHz should select SFB CH1");
            Assert(fPtsNoS2p[^1].ActiveBandSummary != null && fPtsNoS2p[^1].ActiveBandSummary!.Contains("CH4"), "18 GHz should select SFB CH4");
            AssertNear(fPtsNoS2p[0].TotalGainDb - fPtsNoS2p[^1].TotalGainDb, 5.2 - 3.8, 1e-4, "CH1 (-3.8) vs CH4 (-5.2) gain delta = 1.4 dB");

            var fPtsWithS2p = CascadeEngine.SweepFrequency(rx, 2000.0, 18000.0, 17, new Dictionary<string, Touchstone2Port> { ["s3"] = lnaS2p }, autoTrackFilterBanks: true);
            Assert(Math.Abs(fPtsWithS2p[^1].TotalGainDb - fPtsNoS2p[^1].TotalGainDb) > 0.1, "Attached LNA S2P must modulate broadband Gain(f)");

            // 3. Passive Equalizer/Cable behavioral S21 must NEVER exceed 0 dB across broadband sweep
            var pEq = Presets.BlankChain();
            pEq.Config.CenterFreqMhz = 10000.0;
            pEq.Stages = new List<Stage>
            {
                new() { Id = "eq1", Group = "FE", Name = "均衡器", PartNumber = "EQ-1", Kind = StageKind.Equalizer, GainDb = -0.5, NfDb = 0.5, VswrIn = 1.2, VswrOut = 1.2 },
                new() { Id = "cbl1", Group = "FE", Name = "短电缆", PartNumber = "CBL-1", Kind = StageKind.Cable, GainDb = -0.2, NfDb = 0.2, VswrIn = 1.2, VswrOut = 1.2 }
            };
            var evEq = CascadeEngine.EvaluateChain(pEq);
            var segEq = SParamEngine.DetectSegments(pEq, evEq)[0];
            var swEq = SParamEngine.SweepSParameters(pEq, evEq, new Dictionary<string, Touchstone2Port>(), segEq, 2000.0, 18000.0, 41);
            Assert(swEq.Points.All(pt => pt.S21Db <= 0.05), $"Passive Equalizer+Cable behavioral S21 exceeded 0 dB (max {swEq.GainMaxDb:F2} dB)");

            // 4. Industry LO Phase Noise presets: OCXO+PLL must yield lower RMS jitter than standard broadband PLL
            var cOcxo = PhaseNoiseConfig.DefaultBroadbandLo(10000.0, 500.0, -82.0);
            cOcxo.Profile = PhaseNoiseConfig.PresetUltraLowNoiseOcxoPll();
            var cPll = PhaseNoiseConfig.DefaultBroadbandLo(10000.0, 500.0, -82.0);
            cPll.Profile = PhaseNoiseConfig.PresetBroadbandFracNPll();
            var cYig = PhaseNoiseConfig.DefaultBroadbandLo(10000.0, 500.0, -82.0);
            cYig.Profile = PhaseNoiseConfig.PresetBroadbandYig();
            var rOcxo = PhaseNoiseEngine.Evaluate(cOcxo);
            var rPll = PhaseNoiseEngine.Evaluate(cPll);
            var rYig = PhaseNoiseEngine.Evaluate(cYig);
            Assert(rOcxo.RmsPhaseDeg < rPll.RmsPhaseDeg, "OCXO+PLL preset must have lower RMS phase error than standard PLL");
            Assert(cYig.SampleDbcHz(10_000_000.0) < cPll.SampleDbcHz(10_000_000.0), "YIG preset must have lower 10 MHz far-out noise floor");
        });
    }
}
