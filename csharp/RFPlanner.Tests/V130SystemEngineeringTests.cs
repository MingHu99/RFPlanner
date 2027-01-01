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

        RunTest("v130_bug1_s2p_and_freq_param_table_per_metric_fusion_and_agc_isolation", () =>
        {
            // S2P without noise block (S21 = 16 dB across 2-10 GHz)
            string s2pNoNoise = "# GHz S DB R 50\n2.0 -15 0 16.0 0 -30 0 -15 0\n10.0 -15 0 16.0 0 -30 0 -15 0\n";
            var tsNoNoise = Touchstone2Port.Parse("lna_vna.s2p", s2pNoNoise);

            // S2P with 5-column noise block (Fmin = 1.9 dB, matched GammaOpt = 0 -> NF50 = 1.9 dB)
            string s2pWithNoise = "# GHz S DB R 50\n2.0 -15 0 16.0 0 -30 0 -15 0\n10.0 -15 0 16.0 0 -30 0 -15 0\n2.0 1.9 0.0 0.0 0.0\n10.0 1.9 0.0 0.0 0.0\n";
            var tsWithNoise = Touchstone2Port.Parse("lna_noise.s2p", s2pWithNoise);

            var proj = Presets.BlankChain();
            proj.Config.CenterFreqMhz = 6000.0;
            proj.Config.FollowS2pInCascade = true;
            proj.Stages =
            [
                new Stage
                {
                    Id = "lna-fuse", Name = "Fused LNA", Kind = StageKind.Amplifier,
                    GainDb = 10.0, NfDb = 3.5, Oip3Dbm = 25.0, Op1dbDbm = 14.0,
                    FreqParamTable =
                    [
                        new StageFreqParamPoint { FreqMhz = 2000.0, GainDb = 12.0, NfDb = 1.4, Oip3Dbm = 31.0, Op1dbDbm = 19.0 },
                        new StageFreqParamPoint { FreqMhz = 10000.0, GainDb = 12.0, NfDb = 1.4, Oip3Dbm = 31.0, Op1dbDbm = 19.0 }
                    ]
                }
            ];

            // Case 1: S2P (no noise) + FreqParamTable => Gain from S2P (16.0), NF/OIP3/OP1dB from FreqParamTable (1.4 / 31.0 / 19.0)
            var evalNoNoise = CascadeEngine.EvaluateChain(proj, new Dictionary<string, Touchstone2Port> { ["lna-fuse"] = tsNoNoise });
            var sr1 = evalNoNoise.Stages[0];
            Assert(sr1.UsedFreqParamTable, "UsedFreqParamTable must remain true when fusing with S2P");
            Assert(Math.Abs(sr1.StageGainDb - 16.0) < 1e-3, $"Gain must come from S2P S21 (16.0), got {sr1.StageGainDb}");
            Assert(Math.Abs(sr1.StageNfDb - 1.4) < 1e-3, $"NF must fall back to FreqParamTable (1.4) when S2P lacks noise block, got {sr1.StageNfDb}");
            Assert(Math.Abs((sr1.StageOip3Dbm ?? 0) - 31.0) < 1e-3, $"OIP3 must fuse from FreqParamTable (31.0), got {sr1.StageOip3Dbm}");
            Assert(Math.Abs((sr1.StageOp1dbDbm ?? 0) - 19.0) < 1e-3, $"OP1dB must fuse from FreqParamTable (19.0), got {sr1.StageOp1dbDbm}");

            // Case 2: S2P (with 5-col noise) + FreqParamTable => Gain (16.0) & NF (1.9) from S2P, OIP3 (31.0) & OP1dB (19.0) from FreqParamTable
            var evalWithNoise = CascadeEngine.EvaluateChain(proj, new Dictionary<string, Touchstone2Port> { ["lna-fuse"] = tsWithNoise });
            var sr2 = evalWithNoise.Stages[0];
            Assert(Math.Abs(sr2.StageGainDb - 16.0) < 1e-3 && Math.Abs(sr2.StageNfDb - 1.9) < 1e-3,
                $"S2P noise block (1.9 dB) must beat FreqParamTable NF, got G={sr2.StageGainDb}, NF={sr2.StageNfDb}");
            Assert(Math.Abs((sr2.StageOip3Dbm ?? 0) - 31.0) < 1e-3 && Math.Abs((sr2.StageOp1dbDbm ?? 0) - 19.0) < 1e-3,
                "OIP3/OP1dB must still fuse from FreqParamTable alongside noisy S2P");

            // Case 3: AGC sweep on VVA/DSA with FreqParamTable must not be overwritten by FreqParamTable
            var agcProj = Presets.BlankChain();
            agcProj.Config.CenterFreqMhz = 6000.0;
            agcProj.Stages =
            [
                new Stage
                {
                    Id = "vva1", Name = "VVA", Kind = StageKind.Attenuator, AttenuatorType = AttenuatorType.Vva,
                    VvaCurve = VvaCurveSpec.DefaultPositive5V(), GainDb = -5.0, NfDb = 5.0, Oip3Dbm = 35.0, Op1dbDbm = 20.0,
                    FreqParamTable =
                    [
                        new StageFreqParamPoint { FreqMhz = 2000.0, GainDb = -5.0, NfDb = 5.0 },
                        new StageFreqParamPoint { FreqMhz = 10000.0, GainDb = -5.0, NfDb = 5.0 }
                    ]
                }
            ];
            var (_, _, agcPts) = CascadeEngine.SweepAttenuation(agcProj, 0, 20.0, 5);
            Assert(agcPts.Count >= 2 && Math.Abs(agcPts[^1].TotalGainDb - agcPts[0].TotalGainDb) > 5.0,
                "AGC sweep must vary VVA attenuation instead of being pinned by FreqParamTable");
        });

        RunTest("v130_bug3_montecarlo_lightweight_preserves_temp_drift_freq_table_and_oip3_tol", () =>
        {
            var proj = Presets.BlankChain();
            proj.Config.CenterFreqMhz = 6000.0;
            proj.Config.TemperatureK = 85.0 + 273.15; // +85°C hot corner (ΔT = +60°C)
            proj.Stages =
            [
                new Stage
                {
                    Id = "mc-lna", Name = "MC LNA", Kind = StageKind.Amplifier,
                    GainDb = 10.0, NfDb = 3.0, Oip3Dbm = 22.0, Op1dbDbm = 14.0,
                    GainTolDb = 0.0, NfTolDb = 0.0, Oip3TolDb = 0.0,
                    DataProvenance = StageDataProvenance.Datasheet,
                    TempDrift = new StageTempDriftSpec { RefTempC = 25.0, GainDbPerC = -0.02, NfDbPerC = 0.01, Oip3DbPerC = -0.01, Op1dbDbPerC = -0.01 },
                    FreqParamTable =
                    [
                        new StageFreqParamPoint { FreqMhz = 2000.0, GainDb = 15.0, NfDb = 1.5, Oip3Dbm = 30.0, Op1dbDbm = 18.0 },
                        new StageFreqParamPoint { FreqMhz = 10000.0, GainDb = 15.0, NfDb = 1.5, Oip3Dbm = 30.0, Op1dbDbm = 18.0 }
                    ]
                }
            ];

            var nom = CascadeEngine.EvaluateChain(proj).Summary;
            var cm = ComplianceMatrixEngine.Evaluate(proj, null, new ComplianceMatrixConfig { FreqSampleCount = 3, CustomTempsC = [85.0], IncludeAllStates = false });
            var mc = MonteCarloEngine.Run(proj, new MonteCarloConfig { Iterations = 200, Seed = 1234 });

            // Expected at +85°C: Gain = 15 - 1.2 = 13.8, NF = 1.5 + 0.6 = 2.1, OIP3 = 30 - 0.6 = 29.4 -> IIP3 = 15.6
            Assert(Math.Abs(nom.TotalGainDb - 13.8) < 1e-6 && Math.Abs(nom.TotalNfDb - 2.1) < 1e-6, "Nominal hot FreqParamTable+TempDrift mismatch");
            Assert(Math.Abs(mc.Gain.P50 - nom.TotalGainDb) < 1e-6, $"MC Gain P50 ({mc.Gain.P50}) must match nominal ({nom.TotalGainDb})");
            Assert(Math.Abs(mc.Nf.P50 - nom.TotalNfDb) < 1e-6, $"MC NF P50 ({mc.Nf.P50}) must match nominal ({nom.TotalNfDb})");
            Assert(Math.Abs(mc.Iip3.P50 - (nom.TotalIip3Dbm ?? 0)) < 1e-6, $"MC IIP3 P50 ({mc.Iip3.P50}) must match nominal ({nom.TotalIip3Dbm})");
            Assert(Math.Abs(cm.Cells[0].GainDb - nom.TotalGainDb) < 1e-6 && Math.Abs(cm.Cells[0].NfDb - nom.TotalNfDb) < 1e-6,
                "ComplianceMatrix hot corner must match nominal & MC P50");

            // Non-zero OIP3 tolerance must actually perturb IIP3 even when FreqParamTable specifies Oip3Dbm
            proj.Stages[0].Oip3TolDb = 2.0;
            var mcTol = MonteCarloEngine.Run(proj, new MonteCarloConfig { Iterations = 300, Seed = 5678 });
            Assert(mcTol.Iip3.StdDev > 0.2, $"MC OIP3 tolerance must not be masked by FreqParamTable (StdDev={mcTol.Iip3.StdDev})");
        });

        RunTest("v130_bug4b_freq_param_table_ghz_khz_hz_unit_scaling", () =>
        {
            string input = "2 GHz, 18.5 dB, 1.4 dB, 30 dBm, 18 dBm\n2.5GHz, 17.5, 1.6\n500 kHz, 20.0, 1.1\n1000000 Hz, 19.8, 1.2\n6000 MHz 16.0 dB 2.0 dB";
            Assert(Stage.TryParseFreqParamTable(input, out var pts, out var err) && err == null,
                $"Unit-aware FreqParamTable parse failed: {err}");
            Assert(pts.Count == 5, $"Expected 5 rows, got {pts.Count}");
            Assert(Math.Abs(pts[0].FreqMhz - 0.5) < 1e-6, $"500 kHz must become 0.5 MHz, got {pts[0].FreqMhz}");
            Assert(Math.Abs(pts[1].FreqMhz - 1.0) < 1e-6, $"1000000 Hz must become 1.0 MHz, got {pts[1].FreqMhz}");
            Assert(Math.Abs(pts[2].FreqMhz - 2000.0) < 1e-6, $"2 GHz must become 2000 MHz, got {pts[2].FreqMhz}");
            Assert(Math.Abs(pts[3].FreqMhz - 2500.0) < 1e-6, $"2.5GHz must become 2500 MHz, got {pts[3].FreqMhz}");
            Assert(Math.Abs(pts[4].FreqMhz - 6000.0) < 1e-6 && Math.Abs(pts[4].GainDb - 16.0) < 1e-6, "Space-delimited MHz/dB row must parse cleanly");
        });

        RunTest("v130_bug5_inverse_budget_op1db_not_masked_by_freq_param_table_or_s2p", () =>
        {
            string s2p = "# GHz S DB R 50\n2.0 -15 0 18.0 0 -30 0 -15 0\n10.0 -15 0 18.0 0 -30 0 -15 0\n";
            var ts = Touchstone2Port.Parse("pa.s2p", s2p);
            var proj = Presets.BlankChain();
            proj.Config.CenterFreqMhz = 6000.0;
            proj.Config.TemperatureK = 85.0 + 273.15;
            proj.Config.FollowS2pInCascade = true;
            proj.Config.TargetMinOp1dbDbm = 16.0;
            proj.Stages =
            [
                new Stage
                {
                    Id = "s1", Name = "Driver", Kind = StageKind.Amplifier,
                    GainDb = 15.0, NfDb = 2.0, Oip3Dbm = 30.0, Op1dbDbm = 25.0,
                    TempDrift = StageTempDriftSpec.PaTypical(),
                    FreqParamTable =
                    [
                        new StageFreqParamPoint { FreqMhz = 2000.0, GainDb = 15.0, NfDb = 2.0, Oip3Dbm = 30.0, Op1dbDbm = 12.0 },
                        new StageFreqParamPoint { FreqMhz = 10000.0, GainDb = 15.0, NfDb = 2.0, Oip3Dbm = 30.0, Op1dbDbm = 12.0 }
                    ]
                },
                new Stage
                {
                    Id = "s2", Name = "Final PA", Kind = StageKind.Amplifier,
                    GainDb = 10.0, NfDb = 4.0, Oip3Dbm = 38.0, Op1dbDbm = 26.0
                }
            ];
            var map = new Dictionary<string, Touchstone2Port> { ["s1"] = ts };
            var eval = CascadeEngine.EvaluateChain(proj, map);
            var inv = InverseBudgetEngine.SolveStageLimits(proj, eval, 0, map);

            Assert(inv.MinAllowedOp1dbDbm.HasValue && inv.MinAllowedOp1dbDbm.Value > 0.0 && inv.MinAllowedOp1dbDbm.Value < 30.0,
                $"Expected valid solved MinAllowedOp1dbDbm, got {inv.MinAllowedOp1dbDbm}");
            // Verify plugging solved effective OP1dB back into stage 0 (at its evaluated Gain) hits TargetMinOp1dbDbm == 16.0 dBm
            var checkProj = proj.Clone();
            checkProj.Stages[0].FreqParamTable = null;
            checkProj.Stages[0].TempDrift = null;
            checkProj.Stages[0].GainDb = eval.Stages[0].StageGainDb;
            checkProj.Stages[0].Op1dbDbm = inv.MinAllowedOp1dbDbm!.Value;
            var checkEval = CascadeEngine.EvaluateChain(checkProj);
            Assert(Math.Abs((checkEval.Summary.TotalOp1dbDbm ?? -999) - 16.0) < 1e-2,
                $"Solved MinAllowedOp1dbDbm ({inv.MinAllowedOp1dbDbm:F3}) must close system OP1dB at 16.0 dBm, got {checkEval.Summary.TotalOp1dbDbm:F4}");
        });

        RunTest("v132_tx_compliance_sweep_subband_flatness_and_pinned_temp_corners", () =>
        {
            var proj = Presets.BlankChain();
            proj.Config.Direction = ChainDirection.Transmit;
            proj.Config.CenterFreqMhz = 1000.0; // IF input
            proj.Config.WorkFrequencyStartMhz = 2000.0;
            proj.Config.WorkFrequencyStopMhz = 4000.0;
            proj.Config.TargetMinGainDb = 5.0;
            proj.Config.BandSpecRules =
            [
                new BandSpecRule { Name = "LowSub", FreqStartMhz = 2000.0, FreqStopMhz = 3000.0, MaxFlatnessDb = 1.5 },
                new BandSpecRule { Name = "HighSub", FreqStartMhz = 3000.0, FreqStopMhz = 4000.0, MaxFlatnessDb = 5.0 }
            ];
            proj.Stages =
            [
                new Stage
                {
                    Id = "mx1", Name = "UpMixer", Kind = StageKind.Mixer,
                    GainDb = -7.0, NfDb = 7.0, Oip3Dbm = 18.0, Op1dbDbm = 10.0,
                    Mixer = new MixerSpec { Mode = MixerMode.UpConvert, LoFreqMhz = 2000.0, TargetIfMhz = 3000.0, AutoTrackLo = true }
                },
                new Stage
                {
                    Id = "pa1", Name = "PA", Kind = StageKind.Amplifier,
                    GainDb = 20.0, NfDb = 4.0, Oip3Dbm = 40.0, Op1dbDbm = 30.0,
                    FreqParamTable =
                    [
                        new StageFreqParamPoint { FreqMhz = 2000.0, GainDb = 22.0, NfDb = 3.5, Oip3Dbm = 41.0, Op1dbDbm = 31.0 },
                        new StageFreqParamPoint { FreqMhz = 4000.0, GainDb = 16.0, NfDb = 4.5, Oip3Dbm = 39.0, Op1dbDbm = 29.0 }
                    ]
                }
            ];
            proj.States =
            [
                OperatingState.Nominal("nom", "Nominal"),
                new OperatingState { Id = "hot", Name = "Hot60", TemperatureK = 60.0 + 273.15 }
            ];

            var cm = ComplianceMatrixEngine.Evaluate(proj, null, new ComplianceMatrixConfig { FreqSampleCount = 5, IncludeAllStates = true });
            var nomCells = cm.Cells.Where(c => c.StateIndex == 0 && Math.Abs(c.TempC - 25.0) < 0.2).OrderBy(c => c.FreqMhz).ToList();
            Assert(nomCells.Count >= 5, "TX compliance must evaluate all frequency grid points");
            Assert(nomCells.All(c => c.IsFeasible), "TX AutoTrackLo upconverter corners must be feasible");
            double gSpan = nomCells.Max(c => c.GainDb) - nomCells.Min(c => c.GainDb);
            Assert(gSpan > 5.0, $"TX sweep must track PA FreqParamTable gain rolloff (expected ~6 dB, got {gSpan:F2} dB)");
            Assert(cm.FlatnessRows.Any(r => r.StateName.Contains("LowSub") && !r.Passed),
                "Subband MaxFlatnessDb=1.5 dB must fail for 3 dB gain slope across 2-3 GHz");
            Assert(cm.TempCornersC.Any(t => Math.Abs(t - 60.0) < 0.2),
                "Pinned state temperature (60C) must appear in TempCornersC");
        });

        RunTest("v132_tx_inverse_oip3_slope_pout_and_trade_study_tx_scoring", () =>
        {
            var proj = Presets.BlankChain();
            proj.Config.Direction = ChainDirection.Transmit;
            proj.Config.InputPowerDbm = -10.0;
            proj.Config.TargetMinPoutDbm = 20.0;
            proj.Config.TargetMinOip3Dbm = 36.0;
            proj.Stages =
            [
                new Stage { Id = "drv", Name = "Driver", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 3.0, Oip3Dbm = 32.0, Op1dbDbm = 20.0 },
                new Stage { Id = "pa", Name = "PA", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 5.0, Oip3Dbm = 42.0, Op1dbDbm = 32.0 }
            ];
            var eval = CascadeEngine.EvaluateChain(proj);
            var inv = InverseBudgetEngine.SolveStageLimits(proj, eval, 1);

            Assert(inv.MinAllowedGainDb.HasValue && Math.Abs(inv.MinAllowedGainDb.Value - 15.0) < 0.05,
                $"TX MinPout=20 dBm with Pin=-10 & Driver=15 dB must require PA Gain >= 15 dB, got {inv.MinAllowedGainDb}");
            var pts = inv.FeasibleCurve.Where(p => p.MinAllowedOip3Dbm.HasValue).ToList();
            Assert(pts.Count >= 10, "TX OIP3 feasible curve must contain solved points");
            Assert(pts[^1].MinAllowedOip3Dbm!.Value <= pts[0].MinAllowedOip3Dbm!.Value + 0.05,
                $"TX final PA MinAllowedOip3 must NOT climb with PA gain (first={pts[0].MinAllowedOip3Dbm:F2}, last={pts[^1].MinAllowedOip3Dbm:F2})");

            // TX Trade Study must rank higher OIP3/Pout variant ahead even if NF is slightly higher
            var projTrade = proj.Clone();
            projTrade.Config.TargetMaxGainFlatnessDb = null;
            projTrade.Variants =
            [
                ProjectVariant.FromProject(projTrade, "HighPowerPA", "v-hi"),
                ProjectVariant.FromProject(projTrade, "LowPowerPA", "v-lo")
            ];
            projTrade.Variants[0].Stages[1].NfDb = 6.5;
            projTrade.Variants[0].Stages[1].GainDb = 18.0;
            projTrade.Variants[0].Stages[1].Oip3Dbm = 46.0;
            projTrade.Variants[0].Stages[1].Op1dbDbm = 35.0;
            projTrade.Variants[1].Stages[1].NfDb = 2.5;
            projTrade.Variants[1].Stages[1].GainDb = 12.0;
            projTrade.Variants[1].Stages[1].Oip3Dbm = 35.0;
            projTrade.Variants[1].Stages[1].Op1dbDbm = 24.0;
            projTrade.ActiveVariantId = "v-lo";
            projTrade.Stages = projTrade.Variants[1].Stages.Select(s => s.Clone()).ToList();

            var ts = TradeStudyEngine.CompareVariants(projTrade);
            Assert(ts.RecommendedVariantId == "v-hi", $"TX Trade Study must recommend HighPowerPA, got {ts.RecommendedVariantId}");
            Assert(ts.SummaryNote.Contains("Pout"), $"TX Trade Study summary note must cite Pout, got '{ts.SummaryNote}'");
        });

        RunTest("v132_evm_blocker_prefix_sparam_freqtable_and_excel_formula_anchor", () =>
        {
            // 1. SParam + Blocker honor FreqParamTable & TempDrift
            var proj = Presets.BlankChain();
            proj.Config.CenterFreqMhz = 4000.0;
            proj.Config.TemperatureK = 85.0 + 273.15;
            proj.Stages =
            [
                new Stage
                {
                    Id = "lna", Name = "LNA", Kind = StageKind.Amplifier,
                    GainDb = 18.0, NfDb = 1.5, Oip3Dbm = 25.0, Op1dbDbm = 10.0,
                    TempDrift = new StageTempDriftSpec { RefTempC = 25.0, GainDbPerC = -0.05 }, // -3 dB at 85C
                    FreqParamTable =
                    [
                        new StageFreqParamPoint { FreqMhz = 2000.0, GainDb = 20.0, NfDb = 1.2, Oip3Dbm = 26.0, Op1dbDbm = 10.0 },
                        new StageFreqParamPoint { FreqMhz = 6000.0, GainDb = 12.0, NfDb = 2.0, Oip3Dbm = 24.0, Op1dbDbm = 10.0 }
                    ]
                },
                new Stage
                {
                    Id = "att", Name = "ATT", Kind = StageKind.Attenuator,
                    GainDb = -3.0, NfDb = 3.0, Oip3Dbm = 45.0, Op1dbDbm = 30.0,
                    FreqParamTable =
                    [
                        new StageFreqParamPoint { FreqMhz = 2000.0, GainDb = -5.0, NfDb = 5.0, Oip3Dbm = 38.0, Op1dbDbm = 24.0 },
                        new StageFreqParamPoint { FreqMhz = 6000.0, GainDb = -5.0, NfDb = 5.0, Oip3Dbm = 38.0, Op1dbDbm = 24.0 }
                    ]
                }
            ];
            var eval = CascadeEngine.EvaluateChain(proj);
            var sp = SParamEngine.SweepSParameters(proj, eval, new Dictionary<string, Touchstone2Port>(), null, 2000.0, 6000.0, 5);
            Assert(sp.Points[0].S21Db > sp.Points[^1].S21Db + 5.0,
                $"SParam sweep must honor FreqParamTable gain rolloff (2G={sp.Points[0].S21Db:F2}, 6G={sp.Points[^1].S21Db:F2})");

            // 2. Blocker-compressed LNA must attribute compression desense to stage 0 in EVM progression
            var blk = BlockerEngine.Analyze(proj, [new BlockerSource { Name = "StrongOOB", FreqMhz = 4200.0, PowerDbm = -2.0 }]);
            Assert(blk.StageSummaries[0].SmallSignalGainDropDb > 0.5, "LNA should compress under strong blocker");
            var evmCfg = ModulationEvmConfig.FromPreset(ModulationPreset.Qam64Ofdm);
            evmCfg.IncludeBlockerDesense = true;
            var evmRes = EvmEngine.EvaluateLink(proj, eval, evmCfg, blockerResult: blk);
            Assert(evmRes.StageProgression[0].DeltaPowerSharePct > 1.0 && evmRes.StageProgression[0].CumTotalEvmPct > evmRes.InputBaselineEvmPct,
                $"Stage 0 must receive its own blocker-compression NF desense attribution (share={evmRes.StageProgression[0].DeltaPowerSharePct:F2}%)");

            // 3. Excel formula anchor for input-referred stage with FreqParamTable must use evaluated IIP3 = 38 - (-5) = 43, not scalar 45 - (-3) = 48
            string tmpXlsx = Path.Combine(Path.GetTempPath(), $"rfp_v132_{Guid.NewGuid():N}.xlsx");
            try
            {
                proj.Variants = [ProjectVariant.FromProject(proj, "VarA", "va"), ProjectVariant.FromProject(proj, "VarB", "vb")];
                proj.ActiveVariantId = "va";
                ExcelExporter.ExportWorkbookXlsx(tmpXlsx, proj, eval);
                using var zip = ZipFile.OpenRead(tmpXlsx);
                using var r2 = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open());
                string sheet2 = r2.ReadToEnd();
                Assert(sheet2.Contains("<f>43+") && !sheet2.Contains("<f>48+"),
                    "Excel input-referred OIP3 formula must anchor to FreqParamTable evaluated point (43+...), not scalar (48+...)");
                using var r5 = new StreamReader(zip.GetEntry("xl/worksheets/sheet5.xml")!.Open());
                string sheet5 = r5.ReadToEnd();
                Assert(sheet5.Contains("VarA") && sheet5.Contains("VarB"),
                    "Excel sheet 5 must include Multi-Architecture Trade Study comparison rows");
            }
            finally { try { File.Delete(tmpXlsx); } catch { } }
        });

        RunTest("v132_custom_diagram_incremental_sync_sanitization_and_localization", () =>
        {
            var proj = Presets.BlankChain();
            proj.Stages =
            [
                new Stage { Id = "s1", Name = "LNA", Kind = StageKind.Amplifier, GainDb = 20, NfDb = 1.5 },
                new Stage { Id = "s2", Name = "Mixer", Kind = StageKind.Mixer, GainDb = -7, NfDb = 7, Mixer = new MixerSpec { LoFreqMhz = 3000 } }
            ];
            var eval1 = CascadeEngine.EvaluateChain(proj);
            var doc = CustomDiagramEngine.ImportFromChain(proj, eval1);
            // Add a hand-drawn manual block that must survive sync
            doc.Nodes.Add(new DiagramNode { Id = "manual-psu", Symbol = DiagramSymbolKind.LdoReg, Title = "+5V LDO", X = 50, Y = 400 });

            // Delete mixer s2 and add new filter s3
            proj.Stages.RemoveAt(1);
            proj.Stages.Add(new Stage { Id = "s3", Name = "BPF", Kind = StageKind.Filter, GainDb = -2, NfDb = 2 });
            var eval2 = CascadeEngine.EvaluateChain(proj);

            var dry = CustomDiagramEngine.SyncLinkedNodesIncremental(doc, proj, eval2, addMissingStages: false, removeOrphanNodes: false);
            Assert(dry.MissingStageIds.Contains("s3"), "Must detect newly added stage s3");
            Assert(dry.OrphanNodeIds.Count >= 2, $"Must detect orphaned mixer + __LO__ nodes, got {dry.OrphanNodeIds.Count}");

            var applied = CustomDiagramEngine.SyncLinkedNodesIncremental(doc, proj, eval2, addMissingStages: true, removeOrphanNodes: true);
            Assert(applied.AddedCount == 1 && applied.RemovedOrphanCount >= 2, "Must add missing stage and clean orphaned mixer+LO");
            Assert(doc.Nodes.Any(n => n.Id == "manual-psu"), "Hand-drawn power block must be preserved");
            Assert(doc.Nodes.Any(n => n.StageId == "s3") && !doc.Nodes.Any(n => n.StageId == "s2" || n.StageId == "__LO__s2"),
                "Added s3 must exist and orphaned s2/LO must be removed");

            // Sanitization via save/load roundtrip: zero-width BandSpecRule, inverted gain targets, negative DC baseline, stale ActiveVariantId
            proj.Config.TargetMinGainDb = 30.0;
            proj.Config.TargetMaxGainDb = 10.0;
            proj.Config.BandSpecRules = [new BandSpecRule { Name = "ZeroWidth", FreqStartMhz = 2000, FreqStopMhz = 2000 }];
            proj.Baseline = new DesignBaselineSnapshot { Name = "B", TotalGainDb = 10, TotalNfDb = 2, TotalDcPowerW = -5, TotalEvmPct = -2.0 };
            proj.Variants = [ProjectVariant.FromProject(proj, "方案 A", "v1")];
            proj.ActiveVariantId = "nonexistent-id";
            string tmpProj = Path.Combine(Path.GetTempPath(), $"rfp_v132_san_{Guid.NewGuid():N}.rfp.json");
            ChainProject san;
            try
            {
                ProjectStorage.SaveProject(tmpProj, proj);
                san = ProjectStorage.LoadProject(tmpProj);
            }
            finally { try { File.Delete(tmpProj); } catch { } }

            Assert(san.Config.TargetMinGainDb == 10.0 && san.Config.TargetMaxGainDb == 30.0, "Inverted gain bounds must be normalized");
            Assert(san.Config.BandSpecRules == null || san.Config.BandSpecRules.Count == 0, "Zero-width BandSpecRule must be pruned");
            Assert(san.Baseline != null && san.Baseline.TotalDcPowerW == 0.0 && san.Baseline.TotalEvmPct == null, "Baseline negative DC / negative EVM must be sanitized");
            Assert(san.ActiveVariantId == "v1", "Stale ActiveVariantId must fall back to first valid variant");

            // Bilingual check: LibraryAssetKind.DisplayName & LocalizeProjectInPlace(Variants/Baseline)
            var prevPref = AppLanguage.Preference;
            try
            {
                AppLanguage.SetPreference(AppLanguagePreference.En);
                Assert(!LibraryAssetKind.S2p.DisplayName().Any(ch => ch >= 0x4E00 && ch <= 0x9FFF),
                    $"LibraryAssetKind.DisplayName leaked CJK in English: {LibraryAssetKind.S2p.DisplayName()}");
                PresetTextLocalizer.LocalizeProjectInPlace(san, UiLanguage.En);
            }
            finally { AppLanguage.SetPreference(prevPref); }
        });
    }
}
