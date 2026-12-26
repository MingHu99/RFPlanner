using System.Numerics;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class V110TxAndPhysicsTests
{
    public static void RunAll()
    {
        RunTest("v110_tx_upconvert_diff_mode_lo_candidates_image_and_formulas", () =>
        {
            // 1. UpConvertDiff (High-LO upconversion): IF = 1200 MHz, Target RF = 10000 MHz => LO = 11200 MHz, Image = LO + IF = 12400 MHz
            Assert(MixerMode.UpConvert.IsUpConversion(), "UpConvert must be classified as upconversion");
            Assert(MixerMode.UpConvertDiff.IsUpConversion(), "UpConvertDiff must be classified as upconversion");
            Assert(!MixerMode.HighSideDown.IsUpConversion() && !MixerMode.LowSideDown.IsUpConversion(), "Downconversion modes must not be upconversion");

            double? loDiff = SpurEngine.ComputeLoForTargetIf(1200.0, 10000.0, MixerMode.UpConvertDiff);
            Assert(loDiff.HasValue, "UpConvertDiff LO must be computable");
            AssertNear(loDiff!.Value, 11200.0, 1e-6, "UpConvertDiff LO = fIF + fRF = 11200 MHz");
            AssertNear(SpurEngine.ComputeOutputFreq(1200.0, 11200.0, MixerMode.UpConvertDiff), 10000.0, 1e-6, "UpConvertDiff output = |LO - IF| = 10000 MHz");
            double? rfInv = SpurEngine.ComputeRfForLoAndIf(11200.0, 10000.0, MixerMode.UpConvertDiff);
            Assert(rfInv.HasValue, "UpConvertDiff inverse input IF must be computable");
            AssertNear(rfInv!.Value, 1200.0, 1e-6, "UpConvertDiff inverse input IF = LO - RF = 1200 MHz");

            // 2. Sub-kHz precision in ComputeLoCandidates (Codex #18) and >= 10 MHz floor
            var subKhz = SpurEngine.ComputeLoCandidates(100.123456, 450.250000);
            Assert(subKhz.Count == 2, $"Expected 2 upconversion LO candidates, got {subKhz.Count}");
            Assert(subKhz[0].Mode == MixerMode.UpConvert && Math.Abs(subKhz[0].LoFreqMhz - 350.126544) < 1e-5,
                $"Low-LO precision lost: got {subKhz[0].LoFreqMhz}");
            Assert(subKhz[1].Mode == MixerMode.UpConvertDiff && Math.Abs(subKhz[1].LoFreqMhz - 550.373456) < 1e-5,
                $"High-LO precision lost: got {subKhz[1].LoFreqMhz}");

            // 3. SpurEngine.AnalyzeSpurs on UpConvertDiff produces IF/LO formulas (never fRF) and upper sideband image LO + IF = 12400 MHz
            var cfg = new SpurAnalysisConfig
            {
                RfStartMhz = 1100.0, RfStopMhz = 1300.0,
                IfCenterMhz = 10000.0, IfBwMhz = 200.0,
                LoFreqMhz = 11200.0, Mode = MixerMode.UpConvertDiff,
                MaxM = 5, MaxN = 5
            };
            var res = SpurEngine.AnalyzeSpurs(cfg, cleanWindowThresholdDbc: -65.0);
            AssertNear(res.ImageLowMhz, 12300.0, 1e-3, $"UpConvertDiff image low should be 12300 MHz, got {res.ImageLowMhz}");
            AssertNear(res.ImageHighMhz, 12500.0, 1e-3, $"UpConvertDiff image high should be 12500 MHz, got {res.ImageHighMhz}");
            Assert(res.DesiredFormula.Contains("fIF", StringComparison.Ordinal)
                && !res.DesiredFormula.Contains("fRF", StringComparison.Ordinal),
                $"TX desired spur formula must use fIF instead of fRF, got '{res.DesiredFormula}'");
            Assert(res.SpectrumSpurs.All(sp => !sp.Formula.Contains("fRF", StringComparison.Ordinal)),
                "No TX spur formula may leak fRF");

            // 4. Clean window threshold sensitivity (Codex #11)
            var rxCfg = new SpurAnalysisConfig
            {
                RfStartMhz = 9900.0, RfStopMhz = 10100.0,
                IfCenterMhz = 1500.0, IfBwMhz = 200.0,
                LoFreqMhz = 11500.0, Mode = MixerMode.HighSideDown,
                MaxM = 5, MaxN = 5
            };
            var looseRes = SpurEngine.AnalyzeSpurs(rxCfg, cleanWindowThresholdDbc: -30.0);
            var strictRes = SpurEngine.AnalyzeSpurs(rxCfg, cleanWindowThresholdDbc: -120.0);
            double looseSpan = looseRes.CleanWindows.Sum(w => w.WidthMhz);
            double strictSpan = strictRes.CleanWindows.Sum(w => w.WidthMhz);
            Assert(looseSpan >= strictSpan, $"Looser -30 dBc clean span ({looseSpan}) must be >= strict -120 dBc span ({strictSpan})");
        });

        RunTest("v110_tx_lo_advisor_forward_freqplan_and_whatif_sideband_compare", () =>
        {
            var tx = Presets.DualConversionTx();
            var eval = CascadeEngine.EvaluateChain(tx);
            AssertNear(eval.Summary.FinalFreqMhz, 10000.0, 1e-3, "DualConversionTx final RF should be 10000 MHz");
            Assert(string.IsNullOrEmpty(tx.Config.OperatingPointWarning(eval.Summary.EffectiveFreqMhz, eval.Summary.EffectivePinDbm, eval.Summary.EffectiveTempK, eval.Summary.FinalFreqMhz)),
                "DualConversionTx default operating point must fall cleanly inside project bounds");

            // 1. LO Advisor compares High-LO (UpConvertDiff) vs Low-LO (UpConvert) for TX upconverters
            int lastMix = tx.Stages.FindLastIndex(s => s.Mixer != null);
            var cmp = LoInjectionAdvisor.CompareDownConversion(tx, eval, lastMix, -65.0, 5);
            Assert(cmp.IsUpConvert && cmp.IsApplicable, "TX upconverter comparison must be applicable");
            Assert(cmp.HighSide != null && cmp.HighSide.Mode == MixerMode.UpConvertDiff, "TX HighSide must use UpConvertDiff");
            Assert(cmp.LowSide != null && cmp.LowSide.Mode == MixerMode.UpConvert, "TX LowSide must use UpConvert");
            Assert(cmp.HighSide!.LoFreqMhz > cmp.LowSide!.LoFreqMhz, "TX HighSide LO must exceed LowSide LO");
            Assert(cmp.HighSide.ImageFreqMhz > eval.Summary.FinalFreqMhz && cmp.LowSide.ImageFreqMhz < eval.Summary.FinalFreqMhz,
                $"TX images should straddle RF output: highImg={cmp.HighSide.ImageFreqMhz}, lowImg={cmp.LowSide.ImageFreqMhz}");

            // 2. Forward multi-stage TX FreqPlanEngine analysis
            var nodes = new List<ActiveMixerNode>();
            for (int i = 0; i < tx.Stages.Count; i++)
            {
                if (tx.Stages[i].Mixer is { } m && !eval.Stages[i].Bypassed)
                {
                    double lo = eval.Stages[i].EffectiveLoFreqMhz ?? m.LoFreqMhz;
                    nodes.Add(new ActiveMixerNode
                    {
                        StageIndex = i, StageNumber = i + 1, StageName = tx.Stages[i].Name,
                        Mode = m.Mode, FreqInMhz = eval.Stages[i].FreqInMhz, LoFreqMhz = lo,
                        FreqOutMhz = eval.Stages[i].FreqOutMhz,
                        LocalImageMhz = FreqPlanEngine.ComputeLocalImageMhz(eval.Stages[i].FreqInMhz, lo, m.Mode)
                    });
                }
            }
            var fp = FreqPlanEngine.Analyze(nodes, eval.Summary.EffectiveFreqMhz, eval.Summary.EffectiveBandwidthMhz, includeCascaded: true, direction: ChainDirection.Transmit);
            Assert(fp.ActiveMixers.Count == 2, $"Expected 2 TX mixer nodes, got {fp.ActiveMixers.Count}");
            Assert(fp.Responses.Count > 0, "Forward TX FreqPlanEngine must propagate sideband/LO/IF responses to RF output");
            Assert(fp.Responses.All(x => x.FinalOutFreqMhz > 0), "Forward TX interferer RF output centers must be positive");

            // 3. WhatIF sideband comparison for UpConvertDiff compares against UpConvert
            double loDiff = SpurEngine.ComputeLoForTargetIf(eval.Stages[lastMix].FreqInMhz, 10000.0, MixerMode.UpConvertDiff)!.Value;
            var wCfg = new SpurAnalysisConfig
            {
                RfStartMhz = eval.Stages[lastMix].FreqInMhz - 100.0,
                RfStopMhz = eval.Stages[lastMix].FreqInMhz + 100.0,
                IfCenterMhz = 10000.0, IfBwMhz = 200.0,
                LoFreqMhz = loDiff,
                Mode = MixerMode.UpConvertDiff, MaxM = 5, MaxN = 5
            };
            var wRes = SpurEngine.RunWhatIfScan(wCfg, 6000.0, 14000.0, -65.0, 81);
            Assert(wRes.Mode == MixerMode.UpConvertDiff, $"Expected Mode=UpConvertDiff, got {wRes.Mode}");
            Assert(wRes.HighSideCleanWindowCount >= 0 && wRes.LowSideCleanWindowCount >= 0,
                "WhatIF scan on UpConvertDiff must compute both High-LO (UpConvertDiff) and Low-LO (UpConvert) clean window counts");
        });

        RunTest("v110_tx_freq_sweep_specs_phase_noise_montecarlo_and_sparam", () =>
        {
            var tx = Presets.DualConversionTx();
            tx.Config.TargetMinOip3Dbm = 30.0;
            tx.Config.TargetMinPoutDbm = 10.0;
            var eval = CascadeEngine.EvaluateChain(tx);

            // 1. TX spec compliance checks OIP3 and Pout
            var specs = CascadeEngine.EvaluateSpecCompliance(tx, eval);
            Assert(specs.Any(c => c.Metric == SpecMetric.Oip3), "TX spec compliance must evaluate SpecMetric.Oip3");
            Assert(specs.Any(c => c.Metric == SpecMetric.Pout), "TX spec compliance must evaluate SpecMetric.Pout");

            // 2. TX Frequency Sweep holds IF constant and retunes last upconverter LO across TX RF output band
            var sweep = CascadeEngine.SweepFrequency(tx, 6000.0, 14000.0, 9);
            Assert(sweep.Count == 9, $"Expected 9 TX sweep points, got {sweep.Count}");
            AssertNear(sweep[0].FreqMhz, 6000.0, 1e-3, "TX sweep start must track 6000 MHz");
            AssertNear(sweep[^1].FreqMhz, 14000.0, 1e-3, "TX sweep stop must track 14000 MHz");
            Assert(sweep.All(p => p.TotalOip3Dbm.HasValue && p.PaePct.HasValue), "TX freq sweep must populate TotalOip3Dbm and PaePct");

            // 3. TX Phase Noise OOB emission with post-mixer filter rejection
            var pnCfg = PhaseNoiseConfig.DefaultBroadbandLo(6400.0, eval.Summary.EffectiveBandwidthMhz, eval.Summary.MdsDbm);
            var pnRes = PhaseNoiseEngine.EvaluateForChain(tx, eval, [pnCfg]);
            Assert(pnRes.IsTransmit, "EvaluateForChain on TX must set IsTransmit=true");
            Assert(double.IsFinite(pnRes.TxOutOfBandPhaseNoiseDbmHz) && double.IsFinite(pnRes.TxTotalOutOfBandNoiseDbmHz),
                "TX phase noise must compute finite OOB phase noise and total noise density");
            Assert(pnRes.TxTotalOutOfBandNoiseDbmHz >= pnRes.TxOutOfBandPhaseNoiseDbmHz - 1e-6,
                "Combined thermal + PN density must be >= PN-only density");

            // 4. TX Monte Carlo tracks OIP3, Pout and TargetMinOip3Dbm yield
            var mcCfg = new MonteCarloConfig
            {
                Iterations = 200, Seed = 42,
                TargetMinGainDb = tx.Config.TargetMinGainDb,
                TargetMinOip3Dbm = 20.0
            };
            var mcRes = MonteCarloEngine.Run(tx, mcCfg);
            Assert(mcRes.Iip3Available && double.IsFinite(mcRes.Oip3.Nominal), "TX MC must compute OIP3 distribution");
            Assert(double.IsFinite(mcRes.Pout.Nominal), "TX MC must compute Pout distribution");
            Assert(mcRes.Oip3YieldPct >= 0.0 && mcRes.Oip3YieldPct <= 100.0, "TX MC OIP3 yield must be in [0,100]");

            // 5. SParamEngine TX final RF output wideband default + measured S2P resonance point detection + 0.999 mismatch cap
            var segs = SParamEngine.DetectSegments(tx, eval);
            var rfOut = segs[^1];
            Assert(rfOut.DefaultFStartMhz <= 2000.01 && rfOut.DefaultFStopMhz >= 17999.99,
                $"TX final RF output segment should default to wideband 2-18 GHz, got {rfOut.DefaultFStartMhz}..{rfOut.DefaultFStopMhz}");

            // Measured S2P spike between uniform sweep points (f=10037 MHz with severe S11 mismatch = 0.85 -> VSWR 12.33)
            var spikeProj = Presets.BlankChain(includeAmplifier: true);
            spikeProj.Config.CenterFreqMhz = 10000.0;
            var spikeS2p = new Touchstone2Port
            {
                Name = "spike_test.s2p",
                Points =
                [
                    new S2pPoint(9900.0, new Complex(0.05, 0), new Complex(3.0, 0), new Complex(0.01, 0), new Complex(0.05, 0)),
                    new S2pPoint(10037.0, new Complex(0.85, 0), new Complex(3.0, 0), new Complex(0.01, 0), new Complex(0.05, 0)),
                    new S2pPoint(10100.0, new Complex(0.05, 0), new Complex(3.0, 0), new Complex(0.01, 0), new Complex(0.05, 0))
                ]
            };
            var s2pMap = new Dictionary<string, Touchstone2Port> { [spikeProj.Stages[0].Id] = spikeS2p };
            var evSpike = CascadeEngine.EvaluateChain(spikeProj, s2pMap);
            var spSweep = SParamEngine.SweepSParameters(spikeProj, evSpike, s2pMap, null, 9900.0, 10100.0, numPoints: 11);
            Assert(spSweep.Points.Count == 11, "Uniform sweep point count must stay 11");
            Assert(spSweep.MaxVswrIn > 12.0, $"Measured S2P spike at 10037 MHz between grid points must be captured in MaxVswrIn (got {spSweep.MaxVswrIn:F2})");

            // High-VSWR mismatch cap raised to 0.999 (|Gamma|=0.9868 * 0.9868 = 0.9738 > old 0.95 cap)
            var misProj = Presets.BlankChain(includeAmplifier: false);
            var sA = Stage.DefaultForKind(StageKind.Filter, "fa"); sA.VswrOut = 150.0;
            var sB = Stage.DefaultForKind(StageKind.Filter, "fb"); sB.VswrIn = 150.0;
            misProj.Stages = [sA, sB];
            var evMis = CascadeEngine.EvaluateChain(misProj);
            var mis = SParamEngine.ComputeVswrMismatch(misProj, evMis);
            Assert(mis.MaxGainDb - mis.NominalGainDb > 28.0, $"0.999 reflection cap should allow >28 dB peak mismatch (got {mis.MaxGainDb - mis.NominalGainDb:F2} dB)");

            // 6. Brief block architecture warning + CSV export TX fields
            var badProj = Presets.BlankChain(includeAmplifier: false);
            badProj.Config.CenterFreqMhz = 1000.0;
            var badMix = Stage.DefaultForKind(StageKind.Mixer, "badmx");
            badMix.Mixer!.Mode = MixerMode.LowSideDown;
            badMix.Mixer.LoFreqMhz = 1000.0; // Zero IF -> triggers ArchitectureWarning
            badMix.Mixer.TargetIfMhz = 0.0;
            badMix.Mixer.AutoTrackLo = false;
            badProj.Stages = [badMix];
            var evBad = CascadeEngine.EvaluateChain(badProj);
            var blocks = CascadeEngine.BuildBriefBlocks(evBad);
            Assert(blocks.Any(b => b.HasWarning), "BuildBriefBlocks must flag HasWarning when ArchitectureWarning is set");

            string csvTmp = Path.Combine(Path.GetTempPath(), $"rfp_v110_tx_{Guid.NewGuid():N}.csv");
            try
            {
                ProjectStorage.ExportCascadeCsv(csvTmp, tx, eval);
                string csv = File.ReadAllText(csvTmp);
                Assert(csv.Contains("方向,TX", StringComparison.Ordinal) && csv.Contains("总OIP3(dBm)", StringComparison.Ordinal)
                    && csv.Contains("输出噪密(dBm/Hz)", StringComparison.Ordinal),
                    "TX CSV export must include direction, OIP3, and output noise density");
            }
            finally { try { File.Delete(csvTmp); } catch { } }

            // 7. Broadband2To18 library filter rejects narrow 6-12 GHz BPF while matching 2-18 GHz wideband parts (Codex #19)
            var lib = new ComponentLibrary();
            lib.UpsertEntry(new LibraryEntry { Id = "w1", Vendor = "V", FreqRange = "2-18 GHz", FreqMinMhz = 2000, FreqMaxMhz = 18000, Stage = Stage.DefaultForKind(StageKind.Amplifier, "w1") });
            lib.UpsertEntry(new LibraryEntry { Id = "n1", Vendor = "V", FreqRange = "6-12 GHz", FreqMinMhz = 6000, FreqMaxMhz = 12000, Stage = Stage.DefaultForKind(StageKind.Filter, "n1") });
            var bbRes = lib.Query(new LibraryQuery { FreqFilter = LibraryFreqFilter.Broadband2To18, Limit = 50 });
            Assert(bbRes.Items.Any(e => e.Id == "w1") && !bbRes.Items.Any(e => e.Id == "n1"),
                "Broadband2To18 filter must match 2-18 GHz and exclude narrow 6-12 GHz");

            // 8. Regression: Single-stage OIP3 Worst-Case bounds must NOT double-count gain tolerance
            var singleTx = Presets.BlankChain(includeAmplifier: false);
            singleTx.Config.Direction = ChainDirection.Transmit;
            singleTx.Config.InputPowerDbm = -20.0;
            singleTx.Stages =
            [
                new Stage
                {
                    Id = "pa1", Name = "PA", PartNumber = "PA-TEST", Kind = StageKind.Amplifier,
                    GainDb = 20.0, NfDb = 4.0, Oip3Dbm = 30.0, Op1dbDbm = 20.0,
                    GainTolDb = 2.0, NfTolDb = 0.5, Oip3TolDb = 1.0
                }
            ];
            var singleMc = MonteCarloEngine.Run(singleTx, new MonteCarloConfig { Iterations = 100, Seed = 7 });
            AssertNear(singleMc.Oip3.WorstCaseLow, 29.0, 0.05, $"Single-stage OIP3 WC low must be ~29 dBm (not 25), got {singleMc.Oip3.WorstCaseLow:F2}");
            AssertNear(singleMc.Oip3.WorstCaseHigh, 31.0, 0.05, $"Single-stage OIP3 WC high must be ~31 dBm (not 35), got {singleMc.Oip3.WorstCaseHigh:F2}");

            // 9. Regression: Direction-aware IP3 gating prevents hidden RX TargetMinIip3Dbm from failing TX chains
            var dirTx = Presets.DualConversionTx();
            dirTx.Config.TargetMinIip3Dbm = +50.0; // Hidden RX limit left over from RX->TX switch
            dirTx.Config.TargetMinOip3Dbm = 20.0;
            var dirEval = CascadeEngine.EvaluateChain(dirTx);
            var dirSpecs = CascadeEngine.EvaluateSpecCompliance(dirTx, dirEval);
            Assert(dirSpecs.All(c => c.Metric != SpecMetric.Iip3) && dirSpecs.Any(c => c.Metric == SpecMetric.Oip3 && c.Passed),
                "TX spec compliance must ignore hidden RX TargetMinIip3Dbm and evaluate TargetMinOip3Dbm");
            var dirMc = MonteCarloEngine.Run(dirTx, new MonteCarloConfig { Iterations = 80, Seed = 11, TargetMinGainDb = null, TargetMaxNfDb = null, TargetMinIip3Dbm = +50.0, TargetMinOip3Dbm = 20.0 });
            Assert(dirMc.YieldPct > 90.0, $"TX Monte Carlo must ignore hidden RX TargetMinIip3Dbm, got yield={dirMc.YieldPct:F1}%");

            // 10. Regression: TX HTML & Word reports include OIP3 MC stats & TX Phase Noise heading, and EN CSV/Presets localize
            string htmlTmp = Path.Combine(Path.GetTempPath(), $"rfp_v110_tx_{Guid.NewGuid():N}.html");
            string csvEnTmp = Path.Combine(Path.GetTempPath(), $"rfp_v110_en_{Guid.NewGuid():N}.csv");
            var prevPref = RFPlanner.Core.Localization.AppLanguage.Preference;
            try
            {
                RFPlanner.Core.Export.ReportExporter.ExportReviewReportHtml(htmlTmp, dirTx, dirEval);
                string html = File.ReadAllText(htmlTmp);
                Assert(html.Contains("系统 OIP3 (dBm)", StringComparison.Ordinal) && html.Contains("发射带外辐射", StringComparison.Ordinal),
                    "TX HTML report must show System OIP3 MC row and TX OOB phase noise heading");

                RFPlanner.Core.Localization.AppLanguage.SetPreference(RFPlanner.Core.Localization.AppLanguagePreference.En, notify: false);
                var txEn = Presets.Broadband2To18GHzTx();
                Assert(txEn.Stages.All(st => !st.Name.Any(ch => ch >= '\u4E00' && ch <= '\u9FFF')),
                    "Broadband2To18GHzTx stage names must be localized in English mode");
                ProjectStorage.ExportCascadeCsv(csvEnTmp, txEn, CascadeEngine.EvaluateChain(txEn));
                string csvEn = File.ReadAllText(csvEnTmp);
                Assert(csvEn.Contains("Direction,TX", StringComparison.Ordinal) && csvEn.Contains("TotalOIP3(dBm)", StringComparison.Ordinal),
                    "English CSV export must use English headers");

                // 11. Regression: Multi-LO TX combined RMS jitter uses RF FinalFreqMhz (not LO1), no RX blocker warning, and inter-stage IF filter attenuates LO1 OOB noise
                var txDual = Presets.DualConversionTx();
                var txDualEval = CascadeEngine.EvaluateChain(txDual);
                var lo1Cfg = PhaseNoiseConfig.DefaultBroadbandLo(3200.0, txDualEval.Summary.EffectiveBandwidthMhz, txDualEval.Summary.MdsDbm);
                var lo2Cfg = PhaseNoiseConfig.DefaultBroadbandLo(6400.0, txDualEval.Summary.EffectiveBandwidthMhz, txDualEval.Summary.MdsDbm);
                lo1Cfg.BlockerOffsetKhz = 500_000.0; // 500 MHz offset: outside BPF-3600M (3350-3850) but inside SFB CH3 (8-12 GHz)
                lo2Cfg.BlockerOffsetKhz = 500_000.0;
                var txPnComb = PhaseNoiseEngine.EvaluateForChain(txDual, txDualEval, [lo1Cfg, lo2Cfg]);
                Assert(txPnComb.BlockerWarning == null && !txPnComb.BlockerInsidePassband, "TX phase noise must never leak RX reciprocal-mixing BlockerWarning");
                Assert(txPnComb.RmsJitterFs < 500.0, $"Dual-LO TX combined jitter must divide by RF 10 GHz (~303 fs), not LO1 3.2 GHz (~947 fs); got {txPnComb.RmsJitterFs:F1} fs");
                var lo1Only = PhaseNoiseEngine.EvaluateForChain(txDual, txDualEval, [lo1Cfg]);
                Assert(lo1Only.TxPostFilterRejDb >= 40.0, $"TX LO1 at 500 MHz offset must include inter-stage BPF-3600M rejection, got {lo1Only.TxPostFilterRejDb:F1} dB");

                // 12. Regression: VswrToGamma handles +Infinity and NaN safely
                AssertNear(CascadeEngine.VswrToGamma(double.PositiveInfinity), 1.0, 1e-12, "VswrToGamma(+Inf) must be 1.0");
                AssertNear(CascadeEngine.VswrToGamma(double.NaN), 0.0, 1e-12, "VswrToGamma(NaN) must be 0.0");

                // 13. Regression: CustomDiagramEngine TX KPIs, English PA symbol/color, AutoFit=false preservation, and ZH RF OUT green styling
                var txDiag = CustomDiagramEngine.ImportFromChain(txDual, txDualEval);
                Assert(txDiag.Subtitle.Contains("Pout", StringComparison.Ordinal) && !txDiag.Subtitle.Contains("NF ", StringComparison.Ordinal),
                    $"TX custom diagram subtitle must show Pout/OIP3 instead of NF, got '{txDiag.Subtitle}'");
                var paNode = new StageResult { Kind = StageKind.Amplifier, Name = "C-Band GaAs Power Amp" };
                Assert(CustomDiagramEngine.MapStageToSymbol(paNode) == DiagramSymbolKind.Pa, "English 'Power Amp' must map to PA symbol");
                var paGrp = txDiag.Groups.FirstOrDefault(g => g.Title.Contains("Power Amp", StringComparison.OrdinalIgnoreCase));
                Assert(paGrp == null || paGrp.ColorKey == "rose", $"Power Amp group must use rose color (not DC red), got '{paGrp?.ColorKey}'");
                if (txDiag.Groups.Count > 0)
                {
                    var g0 = txDiag.Groups[0];
                    g0.AutoFit = false; g0.Width = 777; g0.Height = 333;
                    CustomDiagramEngine.RefitExplicitGroups(txDiag);
                    AssertNear(g0.Width, 777.0, 1e-6, "RefitExplicitGroups must preserve manual AutoFit=false group width");
                }
                var outPortNode = txDiag.Nodes.First(n => n.StageId == "__OUT__");
                outPortNode.Title = "射频输出";
                string svgOut = RFPlanner.Core.Export.CustomDiagramExporter.RenderSvg(txDiag);
                Assert(svgOut.Contains("#F0FDF4", StringComparison.Ordinal), "Localized Chinese '射频输出' port must keep green output styling in SVG");

                // 14. Regression: English library search matches Chinese-seeded built-in catalog entries
                var builtInLib = ComponentLibrary.BuiltinBroadbandCatalog();
                var splitRes = builtInLib.Query(new LibraryQuery { SearchText = "Splitter", Limit = 50 });
                Assert(splitRes.Items.Count > 0 && splitRes.Items.Any(e => e.Stage.Kind == StageKind.Splitter),
                    "English search 'Splitter' must find built-in splitter components");

                // 15. Regression: English TX FreqPlanEngine forward path has no Chinese characters & TX downconverter uses sum sideband
                var txNodes = new List<ActiveMixerNode>
                {
                    new() { StageIndex = 0, StageNumber = 1, StageName = "M1", Mode = MixerMode.HighSideDown, FreqInMhz = 2000, LoFreqMhz = 3000, FreqOutMhz = 1000, LocalImageMhz = 4000 },
                    new() { StageIndex = 1, StageNumber = 2, StageName = "M2", Mode = MixerMode.UpConvertDiff, FreqInMhz = 1000, LoFreqMhz = 11000, FreqOutMhz = 10000, LocalImageMhz = 12000 }
                };
                var txFpEn = FreqPlanEngine.Analyze(txNodes, 2000, 100, includeCascaded: true, direction: ChainDirection.Transmit);
                Assert(txFpEn.Responses.All(r => !r.PathFormula.Any(ch => ch >= '\u4E00' && ch <= '\u9FFF')),
                    "English TX FreqPlanEngine PathFormula must contain zero Chinese characters");
                Assert(txFpEn.Responses.Any(r => Math.Abs(r.IntermediateFreqMhz - 5000.0) < 1e-3),
                    "Downconverter stage in TX chain must forward-propagate sum sideband LO+fIn=5000 MHz (not input image 4000 MHz)");

                // 16. Regression: ProjectStorage load sanitization clamps corrupted MC/PN/CustomDiagram fields & TX example has valid TX input power across all states
                string dirtyJsonTmp = Path.Combine(Path.GetTempPath(), $"rfp_dirty_{Guid.NewGuid():N}.rfp.json");
                try
                {
                    var dirty = Presets.DualConversionTx();
                    dirty.MonteCarlo = new MonteCarloConfig { Iterations = -50, Distribution = (McDistribution)999, Seed = 0 };
                    dirty.PhaseNoiseProfiles = [new PhaseNoiseConfig { CarrierFreqMhz = -10, IntStartHz = 1e6, IntStopHz = 1e3 }];
                    dirty.CustomDiagram = CustomDiagramEngine.ImportFromChain(dirty, CascadeEngine.EvaluateChain(dirty));
                    dirty.CustomDiagram.Nodes[0].X = 999_999.0;
                    ProjectStorage.SaveProject(dirtyJsonTmp, dirty);
                    var reloaded = ProjectStorage.LoadProject(dirtyJsonTmp);
                    Assert(reloaded.MonteCarlo!.Iterations is >= 100 and <= 20000 && reloaded.MonteCarlo.Distribution == McDistribution.Gaussian,
                        "Loaded MonteCarlo must clamp invalid Iterations and Distribution");
                    Assert(reloaded.PhaseNoiseProfiles != null && reloaded.PhaseNoiseProfiles.Count == 1
                        && reloaded.PhaseNoiseProfiles[0].CarrierFreqMhz > 0
                        && reloaded.PhaseNoiseProfiles[0].IntStopHz > reloaded.PhaseNoiseProfiles[0].IntStartHz,
                        "Loaded PhaseNoiseProfiles must sanitize negative carrier and inverted integration range");
                    Assert(reloaded.CustomDiagram!.Nodes[0].X <= 50000.0, "CustomDiagram extreme node coordinate must be clamped on load");

                    string exTxPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "examples", "02_tx_dual_conversion_upconverter.rfp.json"));
                    if (File.Exists(exTxPath))
                    {
                        var exTx = ProjectStorage.LoadProject(exTxPath);
                        for (int si = 0; si < exTx.States.Count; si++)
                        {
                            exTx.ActiveState = si;
                            var exEval = CascadeEngine.EvaluateChain(exTx);
                            double pin = exTx.States[si].InputPowerDbm ?? exTx.Config.InputPowerDbm;
                            Assert(pin >= -30.0 && exEval.Summary.OutputPowerDbm > 0.0,
                                $"TX example state {si} ({exTx.States[si].Name}) must operate in TX power range, got Pin={pin:F1}, Pout={exEval.Summary.OutputPowerDbm:F1}");
                        }
                    }
                }
                finally { try { File.Delete(dirtyJsonTmp); } catch { } }

                // 17. Audit4 Regression: all-mixers-bypassed PN profile never overwrites LO1; cascaded hard limiters OP1dB=0 dBm; OIP2 incomplete; mu=1 marginal; discrete DSA steps; air microstrip 250 Ohm synthesis
                var pnProj = Presets.DualConversionTx();
                var pnEval = CascadeEngine.EvaluateChain(pnProj);
                var m0Id = pnProj.Stages.First(s => s.Mixer != null).Id;
                var lo1Prof = PhaseNoiseEngine.GetOrCreateMixerProfile(pnProj, pnEval, m0Id, 3200.0, 0);
                lo1Prof.MultiplierN = 4.0;
                var refProf = PhaseNoiseEngine.GetOrCreateMixerProfile(pnProj, pnEval, stageId: null, 10000.0, 0);
                refProf.MultiplierN = 2.0;
                Assert(!ReferenceEquals(lo1Prof, refProf) && Math.Abs(lo1Prof.MultiplierN - 4.0) < 1e-6,
                    "Null-stageId reference phase noise profile must NOT overwrite StageId-bound LO1 profile");

                var limChain = Presets.BlankChain(includeAmplifier: false);
                limChain.Config.EnableLimiterClamping = true;
                limChain.Stages =
                [
                    new Stage { Id = "l1", Name = "Lim1", Kind = StageKind.Limiter, GainDb = 0.0, NfDb = 0.0, Op1dbDbm = 0.0, Oip3Dbm = 30.0, Oip2Dbm = null },
                    new Stage { Id = "l2", Name = "Lim2", Kind = StageKind.Limiter, GainDb = 0.0, NfDb = 0.0, Op1dbDbm = 0.0, Oip3Dbm = 30.0, Oip2Dbm = null }
                ];
                var limEval = CascadeEngine.EvaluateChain(limChain);
                AssertNear(limEval.Summary.TotalOp1dbDbm!.Value, 0.0, 1e-6, $"Two cascaded 0 dBm hard limiters must yield OP1dB = 0.0 dBm, got {limEval.Summary.TotalOp1dbDbm:F2}");
                Assert(limEval.Summary.HasIncompleteOip2Data && limEval.Summary.MissingOip2StageIds.Count == 2,
                    "Missing OIP2 on active/limiter stages must set HasIncompleteOip2Data");
                Assert(SParamEngine.ClassifyStabilityMu(1.0) == SParamEngine.StabilityStatus.Marginal
                    && SParamEngine.ClassifyStabilityMu(1.05) == SParamEngine.StabilityStatus.UnconditionallyStable
                    && SParamEngine.ClassifyStabilityMu(0.95) == SParamEngine.StabilityStatus.Unstable,
                    "ClassifyStabilityMu must classify mu=1 as Marginal, >1 as UnconditionallyStable, <1 as Unstable");

                var dsaProj = Presets.Broadband2To18GHzRx();
                int dsaIdx = dsaProj.Stages.FindIndex(s => s.Kind == StageKind.Attenuator);
                dsaProj.Stages[dsaIdx].AttenuatorType = AttenuatorType.Dsa;
                dsaProj.Stages[dsaIdx].AttenStepDb = 0.5;
                var (_, _, dsaPts) = CascadeEngine.SweepAttenuation(dsaProj, dsaIdx, maxAttenDb: 31.5, steps: 31, useDiscreteDsaSteps: true);
                Assert(dsaPts.Count == 64 && Math.Abs(dsaPts[1].AttenuationDb - 0.5) < 1e-6 && Math.Abs(dsaPts[^1].AttenuationDb - 31.5) < 1e-6,
                    $"0.5 dB DSA over 31.5 dB must enumerate 64 hardware steps, got count={dsaPts.Count}");

                var airLine = new TransmissionLineInput { Kind = TransmissionLineKind.Microstrip, Er = 1.0, TanD = 0.0, HeightMm = 0.01, ThicknessMm = 0.0, FreqGhz = 10.0, LengthMm = 5.0 };
                var (airOk, airW, _, airRes, airErr) = TransmissionLineEngine.Synthesize(airLine, 250.0);
                Assert(airOk && airRes.IsValid && Math.Abs(airRes.Z0Ohm - 250.0) < 0.2 && airW < 0.002,
                    $"High-Z air microstrip 250 Ohm synthesis must expand below 0.002 mm, got ok={airOk}, W={airW:G5}, Z0={airRes.Z0Ohm:F2}, err={airErr}");

                // 18. Remote GitHub Releases update service: version comparison, trusted URL filtering, SHA-256 verification & tamper rejection
                Assert(RFPlanner.Core.Services.AppUpdateService.IsNewerVersion("1.0.0", "v1.1.0"), "v1.1.0 must be newer than 1.0.0");
                Assert(!RFPlanner.Core.Services.AppUpdateService.IsNewerVersion("1.1.0", "v1.1.0"), "v1.1.0 must not be newer than 1.1.0");
                Assert(RFPlanner.Core.Services.AppUpdateService.IsNewerVersion("1.1.0-beta", "1.1.0"), "Stable 1.1.0 must be newer than 1.1.0-beta");
                Assert(!RFPlanner.Core.Services.AppUpdateService.IsNewerVersion("1.2.0", "1.1.9"), "1.1.9 must not be newer than 1.2.0");
                Assert(!RFPlanner.Core.Services.AppUpdateService.IsTrustedGitHubUrl("http://github.com/MingHu99/RFPlanner/releases"), "Non-HTTPS URL must be rejected");
                Assert(!RFPlanner.Core.Services.AppUpdateService.IsTrustedGitHubUrl("https://evil.example.com/setup.exe"), "Untrusted host must be rejected");

                byte[] fakeExeBytes = "MZ-FAKE-RFPLANNER-INSTALLER-PAYLOAD-V1.1.0"u8.ToArray();
                string goodSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fakeExeBytes)).ToLowerInvariant();
                string releaseJson = """
                {
                  "tag_name": "v1.1.0",
                  "name": "RFPlanner v1.1.0",
                  "published_at": "2026-12-26T02:00:00Z",
                  "html_url": "https://github.com/MingHu99/RFPlanner/releases/tag/v1.1.0",
                  "body": "- TX frequency planning\n- Microstrip impedance tool",
                  "assets": [
                    { "name": "RFPlanner_Setup_v1.1.0_win-x64.exe", "browser_download_url": "https://github.com/MingHu99/RFPlanner/releases/download/v1.1.0/RFPlanner_Setup_v1.1.0_win-x64.exe", "size": 42 },
                    { "name": "RFPlanner_Portable_v1.1.0_win-x64.zip", "browser_download_url": "https://github.com/MingHu99/RFPlanner/releases/download/v1.1.0/RFPlanner_Portable_v1.1.0_win-x64.zip", "size": 100 },
                    { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/MingHu99/RFPlanner/releases/download/v1.1.0/SHA256SUMS.txt", "size": 120 },
                    { "name": "evil.exe", "browser_download_url": "https://evil.example.com/evil.exe", "size": 10 }
                  ]
                }
                """;
                var parsedUpd = RFPlanner.Core.Services.AppUpdateService.ParseLatestReleaseJson(releaseJson, "1.0.0");
                Assert(parsedUpd.IsUpdateAvailable && parsedUpd.LatestVersion == "1.1.0"
                    && parsedUpd.InstallerAsset?.Name == "RFPlanner_Setup_v1.1.0_win-x64.exe"
                    && parsedUpd.PortableAsset?.Name == "RFPlanner_Portable_v1.1.0_win-x64.zip"
                    && parsedUpd.ChecksumsAsset?.Name == "SHA256SUMS.txt",
                    "ParseLatestReleaseJson must resolve installer, portable, checksums and ignore untrusted assets");

                string updDir = Path.Combine(Path.GetTempPath(), $"rfp_upd_test_{Guid.NewGuid():N}");
                try
                {
                    string sumsGood = $"{goodSha}  RFPlanner_Setup_v1.1.0_win-x64.exe\n";
                    using var okHandler = new MockUpdateHttpHandler(releaseJson, fakeExeBytes, sumsGood);
                    var chkOk = RFPlanner.Core.Services.AppUpdateService.CheckForUpdateAsync("1.0.0", default, okHandler).GetAwaiter().GetResult();
                    Assert(chkOk.Success && chkOk.Update != null && chkOk.Update.IsUpdateAvailable, "Mock update check must succeed");
                    var dlOk = RFPlanner.Core.Services.AppUpdateService.DownloadAndVerifyAsync(
                        chkOk.Update!.InstallerAsset!, chkOk.Update.ChecksumsAsset, updDir, null, default, okHandler).GetAwaiter().GetResult();
                    Assert(dlOk.Success && dlOk.Sha256Verified && File.Exists(dlOk.FilePath!), "Verified download must succeed and write file");

                    string sumsBad = $"{new string('0', 64)}  RFPlanner_Setup_v1.1.0_win-x64.exe\n";
                    string badDir = Path.Combine(updDir, "tampered");
                    using var badHandler = new MockUpdateHttpHandler(releaseJson, fakeExeBytes, sumsBad);
                    var dlBad = RFPlanner.Core.Services.AppUpdateService.DownloadAndVerifyAsync(
                        chkOk.Update.InstallerAsset!, chkOk.Update.ChecksumsAsset, badDir, null, default, badHandler).GetAwaiter().GetResult();
                    Assert(!dlBad.Success && !dlBad.Sha256Verified && Directory.GetFiles(badDir).Length == 0,
                        "Tampered download failing SHA-256 must fail and clean up partial files");

                    // 19. GitHub API 403 rate-limit must transparently fall back to GitHub Web (302 tag redirect + Atom notes + expanded_assets)
                    using var rateLimitHandler = new MockRateLimitedFallbackHandler(sumsGood);
                    var chkFallback = RFPlanner.Core.Services.AppUpdateService.CheckForUpdateAsync("1.0.0", default, rateLimitHandler).GetAwaiter().GetResult();
                    Assert(chkFallback.Success && chkFallback.Update != null
                        && chkFallback.Update.IsUpdateAvailable
                        && chkFallback.Update.LatestVersion == "1.1.0"
                        && chkFallback.Update.ReleaseNotes.Contains("TX frequency planning", StringComparison.Ordinal)
                        && chkFallback.Update.InstallerAsset?.Name == "RFPlanner_Setup_v1.1.0_win-x64.exe"
                        && chkFallback.Update.PortableAsset?.Name == "RFPlanner_Portable_v1.1.0_win-x64.zip"
                        && chkFallback.Update.ChecksumsAsset?.Name == "SHA256SUMS.txt",
                        $"403 API rate-limit fallback must resolve tag, Atom notes & assets, got ok={chkFallback.Success}, ver={chkFallback.Update?.LatestVersion}, err={chkFallback.ErrorMessage}");
                }
                finally { try { if (Directory.Exists(updDir)) Directory.Delete(updDir, true); } catch { } }
            }
            finally
            {
                RFPlanner.Core.Localization.AppLanguage.SetPreference(prevPref, notify: false);
                try { File.Delete(htmlTmp); } catch { }
                try { File.Delete(csvEnTmp); } catch { }
            }
        });
    }

    private sealed class MockUpdateHttpHandler(string releaseJson, byte[] exeBytes, string sumsText) : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri?.ToString() ?? "";
            var resp = new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK);
            if (url.EndsWith("/releases/latest", StringComparison.OrdinalIgnoreCase))
                resp.Content = new System.Net.Http.StringContent(releaseJson, System.Text.Encoding.UTF8, "application/json");
            else if (url.EndsWith("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                resp.Content = new System.Net.Http.StringContent(sumsText, System.Text.Encoding.UTF8, "text/plain");
            else
                resp.Content = new System.Net.Http.ByteArrayContent(exeBytes);
            return Task.FromResult(resp);
        }
    }

    private sealed class MockRateLimitedFallbackHandler(string sumsText) : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri?.ToString() ?? "";
            if (url.Contains("api.github.com", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.Forbidden));
            if (url.EndsWith("/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                var redir = new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.Found);
                redir.Headers.Location = new Uri("https://github.com/MingHu99/RFPlanner/releases/tag/v1.1.0");
                return Task.FromResult(redir);
            }
            if (url.EndsWith("/releases.atom", StringComparison.OrdinalIgnoreCase))
            {
                const string atomXml = """
                <?xml version="1.0" encoding="UTF-8"?>
                <feed xmlns="http://www.w3.org/2005/Atom">
                  <entry>
                    <id>tag:github.com,2008:Repository/1/v1.1.0</id>
                    <updated>2026-12-26T02:00:00Z</updated>
                    <link rel="alternate" type="text/html" href="https://github.com/MingHu99/RFPlanner/releases/tag/v1.1.0"/>
                    <title>RFPlanner v1.1.0</title>
                    <content type="html">&lt;h2&gt;RFPlanner v1.1.0&lt;/h2&gt;&lt;ul&gt;&lt;li&gt;TX frequency planning&lt;/li&gt;&lt;li&gt;Microstrip tool&lt;/li&gt;&lt;/ul&gt;</content>
                  </entry>
                </feed>
                """;
                var resp = new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new System.Net.Http.StringContent(atomXml, System.Text.Encoding.UTF8, "application/atom+xml")
                };
                return Task.FromResult(resp);
            }
            if (url.Contains("/releases/expanded_assets/v1.1.0", StringComparison.OrdinalIgnoreCase))
            {
                const string assetsHtml = """
                <ul>
                  <li><a href="/MingHu99/RFPlanner/releases/download/v1.1.0/RFPlanner_Setup_v1.1.0_win-x64.exe">Setup</a></li>
                  <li><a href="/MingHu99/RFPlanner/releases/download/v1.1.0/RFPlanner_Portable_v1.1.0_win-x64.zip">Portable</a></li>
                  <li><a href="/MingHu99/RFPlanner/releases/download/v1.1.0/SHA256SUMS.txt">SHA256SUMS.txt</a></li>
                </ul>
                """;
                var resp = new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new System.Net.Http.StringContent(assetsHtml, System.Text.Encoding.UTF8, "text/html")
                };
                return Task.FromResult(resp);
            }
            return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new System.Net.Http.StringContent(sumsText, System.Text.Encoding.UTF8, "text/plain")
            });
        }
    }
}
