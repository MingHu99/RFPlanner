using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;

namespace RFPlanner.Tests;

internal static class LoInjectionAdvisorTests
{
    public static void RunAll()
    {
        TestHarness.RunTest("lo_advisor_compares_high_vs_low_lo_image_preselector_and_spurs", () =>
        {
            // RF = 10000 MHz (BW = 200 MHz), IF = 3600 MHz
            // High-Side: LO = 13600 MHz, Image = 17200 MHz
            // Low-Side:  LO = 6400 MHz,  Image = 2800 MHz
            // Upstream LPF passes <= 12000 MHz -> strongly rejects High-Side image (17200 MHz), zero rejection at Low-Side image (2800 MHz)!
            var proj = new ChainProject
            {
                Config = new SystemConfig
                {
                    Name = "LoAdvisor-LPF-Test",
                    CenterFreqMhz = 10000.0,
                    BandwidthMhz = 200.0,
                    InputPowerDbm = -45.0,
                    Direction = ChainDirection.Receive
                },
                Stages = new List<Stage>
                {
                    new()
                    {
                        Id = "lpf1", Group = "RF", Name = "RF LPF", PartNumber = "LPF-12G",
                        Kind = StageKind.Filter, FilterType = FilterType.LowPass,
                        FilterPassbandStartMhz = 0.0, FilterPassbandStopMhz = 12000.0,
                        FilterRejectionDb = 55.0, FilterOrder = 5,
                        GainDb = -1.5, NfDb = 1.5
                    },
                    new()
                    {
                        Id = "mx1", Group = "变频", Name = "一混", PartNumber = "MX-1",
                        Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.5, Oip3Dbm = 20.0, Op1dbDbm = 10.0,
                        Mixer = new MixerSpec
                        {
                            Mode = MixerMode.HighSideDown,
                            LoFreqMhz = 13600.0,
                            TargetIfMhz = 3600.0,
                            AutoTrackLo = true,
                            LoDriveDbm = 13.0,
                            SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced)
                        }
                    }
                }
            };

            var eval = CascadeEngine.EvaluateChain(proj);
            var cmp = LoInjectionAdvisor.CompareDownConversion(proj, eval, mixerStageIdx: 1, thresholdDbc: -65.0, maxOrder: 7);

            TestHarness.Assert(cmp.IsApplicable && !cmp.IsUpConvert, "Down-conversion mixer should be applicable");
            TestHarness.Assert(cmp.HighSide != null && cmp.LowSide != null, "Both HighSide and LowSide options must be populated");

            var hi = cmp.HighSide!;
            var lo = cmp.LowSide!;
            TestHarness.Assert(hi.IsCurrent && !lo.IsCurrent, "HighSide should be marked current");
            TestHarness.Assert(hi.IsFeasible && lo.IsFeasible, "Both HighSide and LowSide should be feasible at RF=10G, IF=3.6G");
            TestHarness.AssertNear(hi.LoFreqMhz!.Value, 13600.0, 1e-6, "HighSide LO");
            TestHarness.AssertNear(hi.ImageFreqMhz!.Value, 17200.0, 1e-6, "HighSide Image");
            TestHarness.AssertNear(lo.LoFreqMhz!.Value, 6400.0, 1e-6, "LowSide LO");
            TestHarness.AssertNear(lo.ImageFreqMhz!.Value, 2800.0, 1e-6, "LowSide Image");

            // Upstream LPF (cutoff 12 GHz) must give real rejection at 17.2 GHz and ~0 dB at 2.8 GHz
            TestHarness.Assert(hi.PreselectorRejDb > 30.0, $"HighSide image (17.2 GHz) should get >30 dB LPF rejection, got {hi.PreselectorRejDb:F1} dB");
            TestHarness.Assert(lo.PreselectorRejDb < 1.0, $"LowSide image (2.8 GHz) is inside LPF passband so rejection should be ~0 dB, got {lo.PreselectorRejDb:F1} dB");

            // Ensure CompareDownConversion had zero side effects on project state
            TestHarness.Assert(proj.Stages[1].Mixer!.Mode == MixerMode.HighSideDown && Math.Abs(proj.Stages[1].Mixer!.LoFreqMhz - 13600.0) < 1e-9,
                "CompareDownConversion must be completely side-effect free");
        });

        TestHarness.RunTest("lo_advisor_recommends_cleaner_side_when_other_hits_strong_inband_spur", () =>
        {
            // Craft a mixer where HighSide (LO=13600) has a strong 2x2 or 3x2 in-band spur, or test asymmetric spur table:
            // At RF=10000 MHz, IF=2500 MHz (BW=200 MHz):
            //   HighSide: LO=12500 -> |2*10000 - 2*12500| = 5000 (out), |3*10000 - 2*12500| = 5000 (out), |4*10000 - 3*12500| = 2500 (IN BAND 4x3!)
            //   LowSide:  LO=7500  -> |2*10000 - 3*7500| = 2500 (IN BAND 2x3!)
            // Elevate 4x3 in spur table to -30 dBc (violates -65 dBc threshold) and suppress 2x3 / other low-side spurs to -110 dBc.
            var tbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            for (int m = 0; m <= 7; m++)
                for (int n = 0; n <= 7; n++)
                    if (!(m == 1 && n == 1))
                        tbl.SetCustomCellDbc(m, n, -110.0);
            tbl.SetCustomCellDbc(4, 3, -30.0); // Hits HighSide IF=2500 MHz directly!

            var proj = new ChainProject
            {
                Config = new SystemConfig
                {
                    Name = "LoAdvisor-SpurDriven",
                    CenterFreqMhz = 10000.0,
                    BandwidthMhz = 200.0,
                    InputPowerDbm = -20.0,
                    Direction = ChainDirection.Receive
                },
                Stages = new List<Stage>
                {
                    new()
                    {
                        Id = "mx1", Group = "变频", Name = "一混", PartNumber = "MX-SPUR",
                        Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.5,
                        Mixer = new MixerSpec
                        {
                            Mode = MixerMode.HighSideDown,
                            LoFreqMhz = 12500.0,
                            TargetIfMhz = 2500.0,
                            AutoTrackLo = true,
                            LoDriveDbm = 13.0,
                            SpurTable = tbl
                        }
                    }
                }
            };

            var eval = CascadeEngine.EvaluateChain(proj);
            var cmp = LoInjectionAdvisor.CompareDownConversion(proj, eval, mixerStageIdx: 0, thresholdDbc: -65.0, maxOrder: 5);

            TestHarness.Assert(cmp.IsApplicable && cmp.HighSide != null && cmp.LowSide != null, "Comparison must be applicable");
            TestHarness.Assert(!cmp.HighSide!.SpurPasses && cmp.LowSide!.SpurPasses,
                $"Expected HighSide fail & LowSide pass, got hiPass={cmp.HighSide!.SpurPasses} ({cmp.HighSide.WorstInBandSpurDbc}), loPass={cmp.LowSide!.SpurPasses} ({cmp.LowSide.WorstInBandSpurDbc})");
            TestHarness.Assert(cmp.Recommendation == LoInjectionRecommendation.LowSide && cmp.LowSide.IsRecommended && !cmp.HighSide.IsRecommended,
                $"Expected LowSide recommendation, got {cmp.Recommendation}");
        });

        TestHarness.RunTest("lo_advisor_handles_infeasible_low_side_boundaries", () =>
        {
            // Case A: IF >= RF (RF = 1000 MHz, HighSide LO = 2200 MHz -> IF = 1200 MHz)
            // Low-Side requires LO = RF - IF = -200 MHz <= 0 -> infeasible!
            var projA = new ChainProject
            {
                Config = new SystemConfig { CenterFreqMhz = 1000.0, BandwidthMhz = 40.0, InputPowerDbm = -40.0 },
                Stages = new List<Stage>
                {
                    new()
                    {
                        Id = "mA", Name = "MixA", Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.5,
                        Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 2200.0, TargetIfMhz = 1200.0 }
                    }
                }
            };
            var cmpA = LoInjectionAdvisor.CompareDownConversion(projA, CascadeEngine.EvaluateChain(projA), 0, -65.0, 5);
            TestHarness.Assert(cmpA.IsApplicable && cmpA.HighSide!.IsFeasible && !cmpA.LowSide!.IsFeasible,
                "When IF >= RF, HighSide must be feasible and LowSide infeasible");
            TestHarness.Assert(!string.IsNullOrWhiteSpace(cmpA.LowSide!.InfeasibleReason), "Infeasible LowSide must explain reason");
            TestHarness.Assert(cmpA.Recommendation == LoInjectionRecommendation.HighSide, "Should recommend feasible HighSide");

            // Case B: Low-Side LO falls inside RF band (RF = 1000 MHz, BW = 400 MHz -> [800..1200], IF = 150 MHz -> LowSide LO = 850 MHz inside [800..1200]!)
            var projB = new ChainProject
            {
                Config = new SystemConfig { CenterFreqMhz = 1000.0, BandwidthMhz = 400.0, InputPowerDbm = -40.0 },
                Stages = new List<Stage>
                {
                    new()
                    {
                        Id = "mB", Name = "MixB", Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.5,
                        Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 1150.0, TargetIfMhz = 150.0 }
                    }
                }
            };
            // HighSide LO = 1150 is ALSO inside [800..1200]! Shift IF to 300 -> HighSide LO = 1300 (>1200, feasible), LowSide LO = 700 (<800, feasible).
            // Now test BW=400, RF=1000, IF=995 -> LowSide LO = 5 MHz (< 10 MHz floor when RF > 10 MHz -> infeasible!)
            projB.Stages[0].Mixer!.LoFreqMhz = 1995.0;
            projB.Stages[0].Mixer!.TargetIfMhz = 995.0;
            var cmpB = LoInjectionAdvisor.CompareDownConversion(projB, CascadeEngine.EvaluateChain(projB), 0, -65.0, 5);
            TestHarness.Assert(cmpB.HighSide!.IsFeasible && !cmpB.LowSide!.IsFeasible,
                $"LowSide LO = 5 MHz (<10 MHz) should be marked infeasible (got loFeas={cmpB.LowSide!.IsFeasible})");
        });

        TestHarness.RunTest("lo_advisor_handles_upconvert_and_mixer_spur_health_states", () =>
        {
            // 1. UpConvert stage now supports full TX High-LO (UpConvertDiff: LO-IF) vs Low-LO (UpConvert: IF+LO) comparison!
            var txProj = Presets.DualConversionTx();
            var txEval = CascadeEngine.EvaluateChain(txProj);
            int txMixIdx = txProj.Stages.FindIndex(s => s.Mixer != null);
            var txCmp = LoInjectionAdvisor.CompareDownConversion(txProj, txEval, txMixIdx, -65.0, 5);
            TestHarness.Assert(txCmp.IsUpConvert && txCmp.IsApplicable, "TX upconverter must return IsUpConvert=true, IsApplicable=true");
            TestHarness.Assert(txCmp.HighSide != null && txCmp.HighSide.Mode == MixerMode.UpConvertDiff
                && txCmp.LowSide != null && txCmp.LowSide.Mode == MixerMode.UpConvert,
                "TX LO comparison must populate High-LO (UpConvertDiff) and Low-LO (UpConvert) options");
            TestHarness.Assert(txCmp.ActiveLoMhz > 0 && txCmp.ActiveImageMhz > 0, "UpConvert summary must populate active LO and image");

            // 2. EvaluateMixerSpurSummary returns Bypassed / Fail / Clean
            var rxProj = Presets.DualConversion20StageRx();
            int rxMixIdx = rxProj.Stages.FindIndex(s => s.Mixer != null);
            var evalNormal = CascadeEngine.EvaluateChain(rxProj);
            var sumStrict = LoInjectionAdvisor.EvaluateMixerSpurSummary(rxProj, evalNormal, rxMixIdx, thresholdDbc: -150.0, maxOrder: 7);
            var sumLoose = LoInjectionAdvisor.EvaluateMixerSpurSummary(rxProj, evalNormal, rxMixIdx, thresholdDbc: -10.0, maxOrder: 5);
            TestHarness.Assert(sumLoose.Health is MixerSpurHealth.Clean or MixerSpurHealth.Pass,
                $"Loose -10 dBc threshold should pass or be clean, got {sumLoose.Health}");
            if (sumStrict.InBandCount > 0)
                TestHarness.Assert(sumStrict.Health == MixerSpurHealth.Fail, $"Strict -150 dBc threshold with in-band spurs must fail, got {sumStrict.Health}");

            rxProj.Stages[rxMixIdx].Bypassed = true;
            var evalByp = CascadeEngine.EvaluateChain(rxProj);
            var sumByp = LoInjectionAdvisor.EvaluateMixerSpurSummary(rxProj, evalByp, rxMixIdx, thresholdDbc: -65.0, maxOrder: 5);
            TestHarness.Assert(sumByp.Health == MixerSpurHealth.Bypassed, $"Bypassed mixer must report Bypassed health, got {sumByp.Health}");
        });

        TestHarness.RunTest("lo_advisor_sideband_inverted_mixer_shows_distinct_high_low_lo_and_allows_correction", () =>
        {
            // RF = 10000 MHz, Mode = HighSideDown, manually entered LO = 6400 MHz (sideband-inverted -> IF = 3600 MHz)
            var proj = new ChainProject
            {
                Config = new SystemConfig { CenterFreqMhz = 10000.0, BandwidthMhz = 200.0, InputPowerDbm = -45.0, Direction = ChainDirection.Receive },
                Stages = new List<Stage>
                {
                    new()
                    {
                        Id = "mx-inv", Group = "变频", Name = "一混", PartNumber = "MX-INV", Kind = StageKind.Mixer,
                        GainDb = -7.0, NfDb = 7.5,
                        Mixer = new MixerSpec
                        {
                            Mode = MixerMode.HighSideDown,
                            LoFreqMhz = 6400.0,
                            TargetIfMhz = 3600.0,
                            AutoTrackLo = false,
                            LoDriveDbm = 13.0,
                            SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced)
                        }
                    }
                }
            };

            var eval = CascadeEngine.EvaluateChain(proj);
            var cmp = LoInjectionAdvisor.CompareDownConversion(proj, eval, mixerStageIdx: 0, thresholdDbc: -65.0, maxOrder: 5);

            TestHarness.Assert(cmp.IsApplicable && cmp.HighSide != null && cmp.LowSide != null, "Inverted down-converter must be applicable");
            var hi = cmp.HighSide!;
            var lo = cmp.LowSide!;
            TestHarness.Assert(hi.IsFeasible && lo.IsFeasible, "Both HighSide and LowSide should be feasible");
            TestHarness.AssertNear(hi.LoFreqMhz!.Value, 13600.0, 1e-6, "HighSide candidate LO must be RF+IF = 13600 MHz");
            TestHarness.AssertNear(lo.LoFreqMhz!.Value, 6400.0, 1e-6, "LowSide candidate LO must be RF-IF = 6400 MHz");
            TestHarness.Assert(!hi.IsCurrent && !lo.IsCurrent,
                "Sideband-inverted mixer must NOT mark HighSide or LowSide as IsCurrent so either card can correct it");
            TestHarness.AssertNear(hi.ImageFreqMhz!.Value, 17200.0, 1e-6, "HighSide image");
            TestHarness.AssertNear(lo.ImageFreqMhz!.Value, 2800.0, 1e-6, "LowSide image");
        });

        TestHarness.RunTest("lo_advisor_local_rf_override_stays_anchored_to_main_chain_rf_and_if", () =>
        {
            var proj = new ChainProject
            {
                Config = new SystemConfig { CenterFreqMhz = 10000.0, BandwidthMhz = 200.0, InputPowerDbm = -45.0, Direction = ChainDirection.Receive },
                Stages = new List<Stage>
                {
                    new()
                    {
                        Id = "lpf1", Group = "RF", Name = "RF LPF", PartNumber = "LPF-12G",
                        Kind = StageKind.Filter, FilterType = FilterType.LowPass,
                        FilterPassbandStartMhz = 0.0, FilterPassbandStopMhz = 12000.0,
                        FilterRejectionDb = 55.0, FilterOrder = 5, GainDb = -1.5, NfDb = 1.5
                    },
                    new()
                    {
                        Id = "mx1", Group = "变频", Name = "一混", PartNumber = "MX-1",
                        Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.5,
                        Mixer = new MixerSpec
                        {
                            Mode = MixerMode.HighSideDown,
                            LoFreqMhz = 13600.0,
                            TargetIfMhz = 3600.0,
                            AutoTrackLo = true,
                            LoDriveDbm = 13.0,
                            SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced)
                        }
                    }
                }
            };

            var eval = CascadeEngine.EvaluateChain(proj);
            var localOv = SpurAnalysisConfig.FromChainMixer(proj, eval, 1)!;
            // Simulate user locally overriding RF sweep to 8000..8400 MHz (local center 8200, local IF 5400)
            localOv.RfStartMhz = 8000.0;
            localOv.RfStopMhz = 8400.0;
            localOv.IfCenterMhz = 5400.0;
            localOv.IfBwMhz = 150.0;
            localOv.RfInputDbm = -35.0;
            localOv.LoDriveDbm = 16.0;
            localOv.RfFilterRejectionDb = 22.0;

            var cmpAutoPre = LoInjectionAdvisor.CompareDownConversion(
                proj, eval, mixerStageIdx: 1, thresholdDbc: -65.0, maxOrder: 5,
                activeOverrideCfg: localOv, manualPreRejOverride: false);
            TestHarness.AssertNear(cmpAutoPre.FreqInMhz, 10000.0, 1e-6, "Comparison must stay anchored to main-chain RF=10000 MHz");
            TestHarness.AssertNear(cmpAutoPre.FreqOutMhz, 3600.0, 1e-6, "Comparison must stay anchored to main-chain IF=3600 MHz");
            TestHarness.AssertNear(cmpAutoPre.HighSide!.LoFreqMhz!.Value, 13600.0, 1e-6, "HighSide LO anchored to main chain");
            TestHarness.AssertNear(cmpAutoPre.LowSide!.LoFreqMhz!.Value, 6400.0, 1e-6, "LowSide LO anchored to main chain");
            TestHarness.Assert(cmpAutoPre.HighSide.PreselectorRejDb > 30.0 && cmpAutoPre.LowSide.PreselectorRejDb < 1.0,
                $"Auto preselector rejection must align with main-chain images (hi={cmpAutoPre.HighSide.PreselectorRejDb:F1}, lo={cmpAutoPre.LowSide.PreselectorRejDb:F1})");

            var cmpManualPre = LoInjectionAdvisor.CompareDownConversion(
                proj, eval, mixerStageIdx: 1, thresholdDbc: -65.0, maxOrder: 5,
                activeOverrideCfg: localOv, manualPreRejOverride: true);
            TestHarness.AssertNear(cmpManualPre.HighSide!.PreselectorRejDb, 22.0, 1e-6, "Manual PreRej override must be inherited");
            TestHarness.AssertNear(cmpManualPre.LowSide!.PreselectorRejDb, 22.0, 1e-6, "Manual PreRej override must be inherited");

            // IF bandwidth & swept-LO coverage telemetry: 8000..8400 MHz RF sweep with AutoTrackLo=true & IF=3600 MHz
            TestHarness.AssertNear(cmpAutoPre.IfBandwidthMhz, 150.0, 1e-6, "IF bandwidth should reflect active BW=150 MHz");
            TestHarness.AssertNear(cmpAutoPre.IfLowMhz, 3525.0, 1e-6, "IF low edge = 3600 - 75 = 3525 MHz");
            TestHarness.AssertNear(cmpAutoPre.IfHighMhz, 3675.0, 1e-6, "IF high edge = 3600 + 75 = 3675 MHz");
            TestHarness.Assert(cmpAutoPre.HighSide.IsSweptLo && cmpAutoPre.LowSide.IsSweptLo,
                "Wide RF sweep (400 MHz > 150 MHz) with AutoTrackLo must populate swept LO coverage");
            TestHarness.AssertNear(cmpAutoPre.HighSide.LoMinMhz!.Value, 11600.0, 1e-6, "HighSide LO min = 8000 + 3600");
            TestHarness.AssertNear(cmpAutoPre.HighSide.LoMaxMhz!.Value, 12000.0, 1e-6, "HighSide LO max = 8400 + 3600");
            TestHarness.AssertNear(cmpAutoPre.LowSide.LoMinMhz!.Value, 4400.0, 1e-6, "LowSide LO min = 8000 - 3600");
            TestHarness.AssertNear(cmpAutoPre.LowSide.LoMaxMhz!.Value, 4800.0, 1e-6, "LowSide LO max = 8400 - 3600");
        });
    }
}
