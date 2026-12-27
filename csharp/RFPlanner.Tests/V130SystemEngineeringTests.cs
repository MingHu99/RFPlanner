using System.IO.Compression;
using System.Text;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class V130SystemEngineeringTests
{
    public static void RunAll()
    {
        RunTest("v130_p0_stage_temp_drift_freq_table_and_data_provenance", () =>
        {
            var proj = Presets.BlankChain();
            proj.Config.CenterFreqMhz = 6000.0;
            proj.Config.TemperatureK = 25.0 + 273.15;
            proj.Stages =
            [
                new Stage
                {
                    Id = "lna1", Name = "LNA", PartNumber = "TGA2525", Kind = StageKind.Amplifier,
                    GainDb = 20.0, NfDb = 1.5, Oip3Dbm = 30.0, Op1dbDbm = 18.0,
                    DataProvenance = StageDataProvenance.Datasheet,
                    TempDrift = new StageTempDriftSpec { RefTempC = 25.0, GainDbPerC = -0.02, NfDbPerC = 0.01, Oip3DbPerC = -0.01, Op1dbDbPerC = -0.01 },
                    FreqParamTable =
                    [
                        new StageFreqParamPoint { FreqMhz = 2000.0, GainDb = 22.0, NfDb = 1.2, Oip3Dbm = 31.0, Op1dbDbm = 19.0 },
                        new StageFreqParamPoint { FreqMhz = 10000.0, GainDb = 18.0, NfDb = 2.0, Oip3Dbm = 27.0, Op1dbDbm = 15.0 }
                    ]
                },
                new Stage
                {
                    Id = "est1", Name = "Est Filter", PartNumber = "CUSTOM-FLT", Kind = StageKind.Filter,
                    GainDb = -2.0, NfDb = 2.0, DataProvenance = StageDataProvenance.Placeholder
                }
            ];

            // 1. Midpoint interpolation at 6000 MHz, 25°C -> LNA G=20.0, NF=1.6, OIP3=29.0, OP1dB=17.0
            var eval25 = CascadeEngine.EvaluateChain(proj);
            Assert(eval25.Stages[0].UsedFreqParamTable, "Must use multi-frequency datasheet table when S2P is absent");
            Assert(Math.Abs(eval25.Stages[0].StageGainDb - 20.0) < 1e-6 && Math.Abs(eval25.Stages[0].StageNfDb - 1.6) < 1e-6,
                $"Expected interpolated LNA G=20.0/NF=1.6, got {eval25.Stages[0].StageGainDb}/{eval25.Stages[0].StageNfDb}");
            Assert(eval25.Summary.MeasuredOrDatasheetCount == 1 && eval25.Summary.PlaceholderCount == 1 && Math.Abs(eval25.Summary.MaturityPct - 50.0) < 1e-6,
                $"Expected 50% maturity (1 DS, 1 TBD), got {eval25.Summary.MaturityPct}%");

            // 2. Hot temperature (+85°C => ΔT = +60°C): LNA ΔG=-1.2 dB, ΔNF=+0.6 dB, ΔOIP3=-0.6 dB, ΔOP1dB=-0.6 dB
            proj.Config.TemperatureK = 85.0 + 273.15;
            var eval85 = CascadeEngine.EvaluateChain(proj);
            Assert(Math.Abs(eval85.Stages[0].StageGainDb - 18.8) < 1e-6, $"Expected hot LNA gain 18.8 dB, got {eval85.Stages[0].StageGainDb}");
            Assert(Math.Abs(eval85.Stages[0].StageNfDb - 2.2) < 1e-6, $"Expected hot LNA NF 2.2 dB, got {eval85.Stages[0].StageNfDb}");
            Assert(Math.Abs((eval85.Stages[0].StageOip3Dbm ?? 0) - 28.4) < 1e-6, "Hot OIP3 drift mismatch");
            Assert(Math.Abs((eval85.Stages[0].StageOp1dbDbm ?? 0) - 16.4) < 1e-6, "Hot OP1dB drift mismatch");

            // 3. Text table parse & format roundtrip
            Assert(Stage.TryParseFreqParamTable("2000 MHz, 22 dB, 1.2 dB, 31 dBm, 19 dBm\n10000, 18, 2.0, 27, 15", out var parsed, out var err) && err == null && parsed.Count == 2,
                $"FreqParamTable parse failed: {err}");
        });

        RunTest("v130_p0_compliance_matrix_gain_max_flatness_subband_rules_and_worst_corner", () =>
        {
            var proj = Presets.BlankChain();
            proj.Config.WorkFrequencyStartMhz = 2000.0;
            proj.Config.WorkFrequencyStopMhz = 10000.0;
            proj.Config.MinTemperatureC = -40.0;
            proj.Config.MaxTemperatureC = 85.0;
            proj.Config.TargetMinGainDb = 16.0;
            proj.Config.TargetMaxGainDb = 21.0;
            proj.Config.TargetMaxGainFlatnessDb = 3.0;
            proj.Config.TargetMaxNfDb = 3.5;
            proj.Config.BandSpecRules =
            [
                new BandSpecRule { Name = "LowBand", FreqStartMhz = 2000.0, FreqStopMhz = 5000.0, MaxNfDb = 2.0 },
                new BandSpecRule { Name = "HighBand", FreqStartMhz = 5000.1, FreqStopMhz = 10000.0, MaxNfDb = 3.0 }
            ];
            proj.Stages =
            [
                new Stage
                {
                    Id = "a1", Name = "WB LNA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 1.8, Oip3Dbm = 30.0, Op1dbDbm = 18.0,
                    TempDrift = StageTempDriftSpec.LnaTypical(),
                    FreqParamTable =
                    [
                        new StageFreqParamPoint { FreqMhz = 2000.0, GainDb = 21.5, NfDb = 1.4, Oip3Dbm = 30.0, Op1dbDbm = 18.0 },
                        new StageFreqParamPoint { FreqMhz = 10000.0, GainDb = 17.5, NfDb = 2.6, Oip3Dbm = 28.0, Op1dbDbm = 16.0 }
                    ]
                }
            ];

            var cm = ComplianceMatrixEngine.Evaluate(proj, null, new ComplianceMatrixConfig { FreqSampleCount = 5 });
            Assert(cm.TempCornersC.Count == 3 && cm.TempCornersC[0] == -40.0 && cm.TempCornersC[2] == 85.0, "Must cover -40/25/85°C");
            Assert(cm.Cells.Count >= 15, $"Expected >=15 corners, got {cm.Cells.Count}");
            Assert(cm.FlatnessRows.Count == 3 && cm.FlatnessRows.All(r => !r.Passed && Math.Abs(r.FlatnessDb - 4.0) < 0.05),
                "4.0 dB P-P flatness must fail 3.0 dB limit");
            // At -40°C & 2000 MHz, Gain = 21.5 + (-0.015)*(-65) = 22.475 dB > TargetMaxGainDb (21.0)
            var gainMaxWorst = cm.WorstByMetric.FirstOrDefault(w => w.Metric == SpecMetric.GainMax);
            Assert(gainMaxWorst != null && !gainMaxWorst.Passed && Math.Abs(gainMaxWorst.TempC - (-40.0)) < 0.1,
                "GainMax worst case must pinpoint -40°C cold corner");
            // At +85°C & 10000 MHz, NF = 2.6 + 0.008*60 = 3.08 dB > HighBand MaxNfDb (3.0)
            var nfWorst = cm.WorstByMetric.FirstOrDefault(w => w.Metric == SpecMetric.NoiseFigure);
            Assert(nfWorst != null && !nfWorst.Passed && Math.Abs(nfWorst.TempC - 85.0) < 0.1,
                "Subband NF rule must catch +85°C high-band NF violation");
        });

        RunTest("v130_p0_inverse_budget_exact_friis_iip3_op1db_and_segment_allocation", () =>
        {
            var proj = Presets.BlankChain();
            proj.Config.TargetMinGainDb = 25.0;
            proj.Config.TargetMaxGainDb = 35.0;
            proj.Config.TargetMaxNfDb = 4.0;
            proj.Config.TargetMinIip3Dbm = -5.0;
            proj.Config.TargetMinOp1dbDbm = 15.0;
            proj.Stages =
            [
                new Stage { Id = "s1", Group = "Front-End", Name = "Pre-Filter", Kind = StageKind.Filter, GainDb = -2.0, NfDb = 2.0 },
                new Stage { Id = "s2", Group = "LNA", Name = "LNA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 1.5, Oip3Dbm = 30.0, Op1dbDbm = 18.0 },
                new Stage { Id = "s3", Group = "IF Amp", Name = "Driver", Kind = StageKind.Amplifier, GainDb = 12.0, NfDb = 4.0, Oip3Dbm = 32.0, Op1dbDbm = 20.0 }
            ];

            var eval = CascadeEngine.EvaluateChain(proj);
            var inv = InverseBudgetEngine.SolveStageLimits(proj, eval, 1);
            Assert(inv.CurrentPointFeasible, "Nominal chain LNA must lie inside feasible region");
            Assert(inv.MaxAllowedNfDb.HasValue && inv.FeasibleCurve.Count == 41, "Must solve MaxAllowedNfDb and 41-point 2D curve");

            // Plugging solved MaxAllowedNfDb back into LNA must yield exact System NF == TargetMaxNfDb (4.0 dB)!
            var probe = proj.Clone();
            probe.Stages[1].NfDb = inv.MaxAllowedNfDb!.Value;
            var probeEval = CascadeEngine.EvaluateChain(probe);
            Assert(Math.Abs(probeEval.Summary.TotalNfDb - 4.0) < 1e-4,
                $"Exact Friis inversion check failed: expected Sys NF 4.000 dB, got {probeEval.Summary.TotalNfDb:F6}");

            // Plugging solved MinAllowedOip3Dbm back into LNA must yield exact System IIP3 == TargetMinIip3Dbm (-5.0 dBm)!
            Assert(inv.MinAllowedOip3Dbm.HasValue, "Must solve MinAllowedOip3Dbm");
            var probeIp3 = proj.Clone();
            probeIp3.Stages[1].Oip3Dbm = inv.MinAllowedOip3Dbm!.Value;
            var probeIp3Eval = CascadeEngine.EvaluateChain(probeIp3);
            Assert(Math.Abs((probeIp3Eval.Summary.TotalIip3Dbm ?? -999) - (-5.0)) < 1e-3,
                $"Exact OIP3 inversion check failed: expected Sys IIP3 -5.00 dBm, got {probeIp3Eval.Summary.TotalIip3Dbm:F4}");

            // Segment allocation
            var segs = InverseBudgetEngine.AllocateSegmentBudget(proj, eval);
            Assert(segs.Count == 3 && Math.Abs(segs.Sum(s => s.NfSharePct) - 100.0) < 0.5, "Segment budget must sum to 100% NF share");
        });

        RunTest("v130_p0_baseline_diff_variants_trade_study_roundtrip_and_reports", () =>
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), $"rfp-v130-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            var savedLang = AppLanguage.CaptureState();
            try
            {
                AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);
                var proj = Presets.DualConversion20StageRx();
                var baseEval = CascadeEngine.EvaluateChain(proj);
                proj.Baseline = DesignBaselineSnapshot.FromEvaluation(baseEval, "Rev1 Baseline");

                var varA = ProjectVariant.FromProject(proj, "Arch A (Dual-Conv)", "va");
                var projB = Presets.Broadband2To18GHzRx();
                var varB = ProjectVariant.FromProject(projB, "Arch B (Single-Conv)", "vb");
                proj.Variants = [varA, varB];
                proj.ActiveVariantId = "va";

                // JSON save & reload roundtrip preserves Baseline, Variants, BandSpecRules, TempDrift & FreqParamTable
                proj.Config.TargetMaxGainDb = 40.0;
                proj.Config.TargetMaxGainFlatnessDb = 2.5;
                proj.Stages[6].TempDrift = StageTempDriftSpec.LnaTypical();
                string jsonPath = Path.Combine(tmpDir, "v130.rfp.json");
                ProjectStorage.SaveProject(jsonPath, proj);
                var reloaded = ProjectStorage.LoadProject(jsonPath);
                Assert(reloaded.Baseline != null && reloaded.Baseline.Name == "Rev1 Baseline", "Baseline must persist across save/load");
                Assert(reloaded.Variants != null && reloaded.Variants.Count == 2, "Variants must persist across save/load");
                Assert(reloaded.Config.TargetMaxGainDb == 40.0 && reloaded.Config.TargetMaxGainFlatnessDb == 2.5, "GainMax/Flatness must persist");
                Assert(reloaded.Stages[6].TempDrift != null && reloaded.Stages[6].TempDrift!.HasAnyDrift, "TempDrift must persist");

                // Trade study comparison
                var ts = TradeStudyEngine.CompareVariants(reloaded);
                Assert(ts.Rows.Count == 2 && !string.IsNullOrEmpty(ts.RecommendedVariantId), "Trade study must score both variants");

                // Baseline delta after modifying LNA gain by +2 dB
                reloaded.Stages[6].GainDb += 2.0;
                var modEval = CascadeEngine.EvaluateChain(reloaded);
                var delta = TradeStudyEngine.ComputeBaselineDelta(reloaded.Baseline!, modEval);
                Assert(Math.Abs(delta.DeltaGainDb - 2.0) < 0.05, $"Expected ΔGain +2.0 dB, got {delta.DeltaGainDb}");

                // English HTML, Word & Excel reports include Compliance Matrix & Trade Study with zero CJK leaks
                string htmlPath = Path.Combine(tmpDir, "v130_en.html");
                string docxPath = Path.Combine(tmpDir, "v130_en.docx");
                string xlsxPath = Path.Combine(tmpDir, "v130_en.xlsx");
                ReportExporter.ExportReviewReportHtml(htmlPath, reloaded, modEval, mcConfig: new MonteCarloConfig { Iterations = 100, Seed = 7 });
                WordReportExporter.ExportProposalDocx(docxPath, reloaded, modEval, mcConfig: new MonteCarloConfig { Iterations = 100, Seed = 7 });
                ExcelExporter.ExportWorkbookXlsx(xlsxPath, reloaded, modEval);

                string html = File.ReadAllText(htmlPath, Encoding.UTF8);
                Assert(html.Contains("Multi-Corner Automated Compliance Matrix") && html.Contains("Multi-Architecture Variant Trade Study"),
                    "HTML report must include V1.3.0 Compliance Matrix & Trade Study");
                using (var dz = ZipFile.OpenRead(docxPath))
                using (var dr = new StreamReader(dz.GetEntry("word/document.xml")!.Open(), Encoding.UTF8))
                {
                    string xml = dr.ReadToEnd();
                    Assert(xml.Contains("Multi-Corner Automated Compliance Matrix") && xml.Contains("Multi-Architecture Variant Trade Study"),
                        "Word report must include V1.3.0 Compliance Matrix & Trade Study");
                }
                using (var xz = ZipFile.OpenRead(xlsxPath))
                using (var sr = new StreamReader(xz.GetEntry("xl/worksheets/sheet5.xml")!.Open(), Encoding.UTF8))
                {
                    string s5 = sr.ReadToEnd();
                    Assert(s5.Contains("Multi-Corner Pass (%)"), "Excel sheet5 must include Multi-Corner Compliance summary");
                    Assert(!s5.Any(ch => ch >= 0x4E00 && ch <= 0x9FFF), "English Excel sheet5 must not leak CJK characters");
                }
            }
            finally
            {
                AppLanguage.RestoreState(savedLang.Pref, savedLang.Current);
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        });
    }
}
