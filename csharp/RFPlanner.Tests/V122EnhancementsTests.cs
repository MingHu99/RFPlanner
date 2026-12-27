using System.IO.Compression;
using System.Text;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class V122EnhancementsTests
{
    public static void RunAll()
    {
        RunTest("v122_a2_vva_safety_backfill_alert_csv_sparam_phase_and_sanitize", () =>
        {
            // 1. VvaCurveSpec null-safe Clone & space-separated unit parsing ("0 V, 2.0 dB")
            var badCurve = new VvaCurveSpec { ControlVoltageV = double.NaN, Points = null! };
            var cloned = badCurve.Clone();
            Assert(cloned.Points.Count == 0 && double.IsFinite(cloned.ControlVoltageV), "Null/NaN VvaCurveSpec.Clone must not throw");

            Assert(VvaCurveSpec.TryParsePointsText("0 V, 2.0 dB\n2.5 V, 14.5 dB\n5 V, 31.0 dB", out var pts, out _, out _),
                "Space-separated units '0 V, 2.0 dB' must parse cleanly");
            Assert(pts.Count == 3 && Math.Abs(pts[1].AttenDb - 14.5) < 1e-6, "Parsed 3 points accurately");

            // 2. VVA out-of-curve-range surfaces as cascade stage warning
            var proj = Presets.BlankChain();
            proj.Stages =
            [
                new Stage
                {
                    Id = "v1", Name = "VVA", Kind = StageKind.Attenuator,
                    AttenuatorType = AttenuatorType.Vva, VvaCurve = VvaCurveSpec.Hmc346Negative3V(),
                    GainDb = -0.5, NfDb = 0.5, Oip3Dbm = 30.0, Op1dbDbm = 18.0
                }
            ];
            var ev = CascadeEngine.EvaluateChain(proj);
            Assert(ev.Stages[0].VvaOutOfCurveRange && ev.Stages[0].Status != LevelStatus.Normal && ev.Summary.WarningCount >= 1,
                "VVA attenuation outside its curve span must raise a cascade warning");

            // 3. CSV library import recognizes Kind = VVA & 4. Existing SQLite DB with builtin_backfill_v1=1 still backfills VVA curves via v2_vva
            string tmpDir = Path.Combine(Path.GetTempPath(), $"rfp-v122-vva-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            try
            {
                string csvPath = Path.Combine(tmpDir, "vva.csv");
                File.WriteAllText(csvPath, "Vendor,PartNumber,Kind,Name,GainDb,NfDb\nADI,TEST-VVA,VVA,Test VVA,-6,6\n", Encoding.UTF8);
                var tmpLib = new ComponentLibrary();
                var (added, _) = tmpLib.ImportFromFile(csvPath, persist: false);
                Assert(added == 1 && tmpLib.Entries.Any(e => e.Stage.PartNumber == "TEST-VVA" && e.Stage.Kind == StageKind.Attenuator),
                    "CSV import must map VVA kind to StageKind.Attenuator");

                string dbPath = Path.Combine(tmpDir, "lib.db");
                string assetsDir = Path.Combine(tmpDir, "assets");
                _ = ComponentLibrary.OpenDatabase(dbPath, assetsDir);
                // Strip VvaCurve from lib-hmc346 and simulate an upgraded v1.2.0 DB where v1 backfill already ran but v2_vva has not
                var db = new LibraryDatabase(dbPath, assetsDir);
                var hmc = db.GetById("lib-hmc346")!;
                hmc.Stage.VvaCurve = null;
                db.UpsertEntry(hmc);
                db.SetMeta("builtin_backfill_v1", "1");
                db.SetMeta("builtin_backfill_v2_vva", "0");

                var lib2 = ComponentLibrary.OpenDatabase(dbPath, assetsDir);
                var upgradedHmc = lib2.Entries.First(e => e.Id == "lib-hmc346");
                Assert(upgradedHmc.Stage.VvaCurve != null && upgradedHmc.Stage.VvaCurve.Points.Count >= 5,
                    "Existing v1.2.0 SQLite DB must backfill built-in HMC346 VVA curve via builtin_backfill_v2_vva");
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }

            // 5. S2P mergeMeasuredExtrema keeps unwrapped phase continuous (no +/-360 deg vertical spike)
            var s2pBuilder = new StringBuilder("# MHz S MA R 50\n");
            // Long electrical delay: phase wraps multiple full turns from 1000 to 2000 MHz, with a sharp notch at 1513 MHz
            for (int k = 0; k <= 20; k++)
            {
                double f = 1000.0 + k * 50.0;
                double ph = -(f - 1000.0) * 1.8; // -1800 deg across band
                double wrapped = ((ph + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;
                s2pBuilder.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "{0:0.###} 0.05 0 0.95 {1:0.###} 0.01 0 0.05 0\n", f, wrapped);
                if (k == 10)
                {
                    double fNotch = 1513.0;
                    double phN = -(fNotch - 1000.0) * 1.8;
                    double wN = ((phN + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;
                    s2pBuilder.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "{0:0.###} 0.05 0 0.25 {1:0.###} 0.01 0 0.05 0\n", fNotch, wN);
                }
            }
            var tsDelay = Touchstone2Port.Parse("delay_notch.s2p", s2pBuilder.ToString());
            var spProj = Presets.BlankChain();
            spProj.Config.FollowS2pInCascade = true;
            spProj.Stages = [new Stage { Id = "u1", Name = "DelayStage", Kind = StageKind.Amplifier, GainDb = 0.0, NfDb = 2.0 }];
            var spMap = new Dictionary<string, Touchstone2Port> { ["u1"] = tsDelay };
            var spRes = SParamEngine.SweepSParameters(spProj, CascadeEngine.EvaluateChain(spProj, spMap), spMap, null, 1000.0, 2000.0, 41, mergeMeasuredExtrema: true);
            for (int i = 1; i < spRes.Points.Count; i++)
            {
                double dPhase = Math.Abs(spRes.Points[i].PhaseDeg - spRes.Points[i - 1].PhaseDeg);
                Assert(dPhase < 180.0, $"Merged measured extremum must not cause a phase wrap spike (got jump {dPhase:F1} deg at {spRes.Points[i].FreqMhz} MHz)");
            }
        });

        RunTest("v122_b4_reports_include_evm_constellation_blocker_vva_vctrl_and_mc_op1db", () =>
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), $"rfp-v122-rpt-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            var savedLang = AppLanguage.CaptureState();
            try
            {
                // Verify English reports have zero CJK leaks while containing EVM, SVG constellation, Blocker, Vctrl & OP1dB yield
                AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);
                var proj = Presets.DualConversionTx();
                // Convert IF DSA to VVA so Vctrl appears across HTML / Word / Excel / CSV
                var att = proj.Stages.First(s => s.Kind == StageKind.Attenuator);
                att.AttenuatorType = AttenuatorType.Vva;
                att.VvaCurve = VvaCurveSpec.Hmc346Negative3V();
                att.GainDb = -6.0;
                att.NfDb = 6.0;

                proj.AnalysisSettings ??= new ProjectAnalysisSettings();
                proj.AnalysisSettings.ModulationEvm = ModulationEvmConfig.FromPreset(ModulationPreset.Qam256Ofdm, isTransmit: true);
                proj.AnalysisSettings.Blockers = BlockerEngine.CreateDefaultBlockers(proj);

                var eval = CascadeEngine.EvaluateChain(proj);
                var mcCfg = new MonteCarloConfig { Iterations = 120, Seed = 42 };

                string htmlPath = Path.Combine(tmpDir, "report_en.html");
                string docxPath = Path.Combine(tmpDir, "report_en.docx");
                string xlsxPath = Path.Combine(tmpDir, "report_en.xlsx");
                string csvPath = Path.Combine(tmpDir, "cascade_en.csv");

                ReportExporter.ExportReviewReportHtml(htmlPath, proj, eval, mcConfig: mcCfg);
                WordReportExporter.ExportProposalDocx(docxPath, proj, eval, mcConfig: mcCfg);
                ExcelExporter.ExportWorkbookXlsx(xlsxPath, proj, eval);
                ProjectStorage.ExportCascadeCsv(csvPath, proj, eval);

                string html = File.ReadAllText(htmlPath, Encoding.UTF8);
                Assert(html.Contains("Modulation Link EVM Budget") && html.Contains("MER ") && html.Contains("Out-of-Band Blocker"),
                    "HTML report must include Modulation EVM, Constellation SVG & Blocker sections");
                Assert(html.Contains("Vctrl =") && html.Contains("OP1dB "),
                    "HTML report must include VVA Vctrl and Monte Carlo OP1dB yield");

                using (var dz = ZipFile.OpenRead(docxPath))
                using (var dr = new StreamReader(dz.GetEntry("word/document.xml")!.Open(), Encoding.UTF8))
                {
                    string docXml = dr.ReadToEnd();
                    Assert(docXml.Contains("Modulation Link EVM Budget") && docXml.Contains("Out-of-Band Blocker"),
                        "Word report must include Modulation EVM and Blocker sections");
                    Assert(docXml.Contains("Vctrl ") && docXml.Contains("OP1dB "),
                        "Word report must include VVA Vctrl and Monte Carlo OP1dB yield");
                }

                using (var xz = ZipFile.OpenRead(xlsxPath))
                {
                    var s5 = xz.GetEntry("xl/worksheets/sheet5.xml");
                    Assert(s5 != null, "Excel workbook must include 5th worksheet (EVM & Blocker)");
                    using var sr5 = new StreamReader(s5!.Open(), Encoding.UTF8);
                    string xml5 = sr5.ReadToEnd();
                    Assert(xml5.Contains("Total EVM") && xml5.Contains("Total Desense"),
                        "Excel sheet5 must contain EVM and Blocker metrics");
                    Assert(!xml5.Any(ch => ch >= 0x4E00 && ch <= 0x9FFF), "English Excel sheet5 must not leak CJK text");
                }

                string csv = File.ReadAllText(csvPath, Encoding.UTF8);
                Assert(csv.Contains(",Vctrl(V)") && csv.Contains("-1."),
                    "Cascade CSV must include Vctrl(V) column with solved negative control voltage");
            }
            finally
            {
                AppLanguage.RestoreState(savedLang.Pref, savedLang.Current);
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        });
    }
}
