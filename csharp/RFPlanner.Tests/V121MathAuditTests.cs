using System.Numerics;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class V121MathAuditTests
{
    public static void RunAll()
    {
        RunTest("v121_p0_blocker_upconvert_diff_image_im3_propagation_temp_and_effective_oip3", () =>
        {
            // P0-01: UpConvertDiff blocker frequency propagation (110 MHz + LO 1100 MHz => |1100 - 110| = 990 MHz)
            var p1 = Presets.BlankChain();
            p1.Config.Direction = ChainDirection.Transmit;
            p1.Config.CenterFreqMhz = 100.0;
            p1.Config.BandwidthMhz = 10.0;
            p1.Stages =
            [
                new Stage
                {
                    Id = "mx_diff", Name = "DiffUp", Kind = StageKind.Mixer, GainDb = -6.0, NfDb = 7.0,
                    Oip3Dbm = 20.0, Op1dbDbm = 10.0,
                    Mixer = new MixerSpec { Mode = MixerMode.UpConvertDiff, LoFreqMhz = 1100.0, TargetIfMhz = 1000.0 }
                }
            ];
            var res1 = BlockerEngine.Analyze(p1, [new BlockerSource { Id = "b1", Name = "B1", FreqMhz = 110.0, PowerDbm = -20.0, Enabled = true }]);
            AssertNear(res1.Traces[0].Stages[0].FreqOutMhz, 990.0, 1e-6, $"P0-01 UpConvertDiff must output 990 MHz, got {res1.Traces[0].Stages[0].FreqOutMhz}");

            // P0-02: UpConvert input-port image is fIn + 2*LO (100 + 2*1000 = 2100 MHz), NOT |LO - fIn| = 900 MHz
            var p2 = Presets.BlankChain();
            p2.Config.Direction = ChainDirection.Transmit;
            p2.Config.CenterFreqMhz = 100.0;
            p2.Config.BandwidthMhz = 10.0;
            p2.Stages =
            [
                new Stage
                {
                    Id = "mx_up", Name = "SumUp", Kind = StageKind.Mixer, GainDb = -6.0, NfDb = 7.0,
                    Oip3Dbm = 20.0, Op1dbDbm = 10.0,
                    Mixer = new MixerSpec { Mode = MixerMode.UpConvert, LoFreqMhz = 1000.0, TargetIfMhz = 1100.0 }
                }
            ];
            var res2False = BlockerEngine.Analyze(p2, [new BlockerSource { Id = "b900", Name = "B900", FreqMhz = 900.0, PowerDbm = -20.0, Enabled = true }]);
            Assert(!res2False.Traces[0].HitsImageSomewhere, "P0-02 900 MHz is output LSB, must NOT flag input-port image on 100+1000 UpConvert");
            var res2True = BlockerEngine.Analyze(p2, [new BlockerSource { Id = "b2100", Name = "B2100", FreqMhz = 2100.0, PowerDbm = -20.0, Enabled = true }]);
            Assert(res2True.Traces[0].HitsImageSomewhere && Math.Abs(res2True.Traces[0].Stages[0].FreqOutMhz - 1100.0) < 1e-6,
                $"P0-02 2100 MHz must hit input-port image and convert to 1100 MHz, got hit={res2True.Traces[0].HitsImageSomewhere}, fOut={res2True.Traces[0].Stages[0].FreqOutMhz}");

            // P0-03: Upstream-generated IM3 (2*870 - 940 = 800 MHz) mixes with LO 900 MHz to land in 100 MHz IF!
            var p3 = Presets.BlankChain();
            p3.Config.CenterFreqMhz = 1000.0;
            p3.Config.BandwidthMhz = 1.0;
            p3.Config.InputPowerDbm = -70.0;
            p3.Stages =
            [
                new Stage { Id = "lna", Name = "LNA", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 2.0, Oip3Dbm = 25.0, Op1dbDbm = 15.0 },
                new Stage
                {
                    Id = "mx", Name = "Mixer", Kind = StageKind.Mixer, GainDb = -6.0, NfDb = 7.0, Oip3Dbm = 20.0, Op1dbDbm = 10.0,
                    Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 900.0, TargetIfMhz = 100.0 }
                }
            ];
            var res3 = BlockerEngine.Analyze(p3,
            [
                new BlockerSource { Id = "ba", Name = "BA", FreqMhz = 870.0, PowerDbm = -20.0, Enabled = true },
                new BlockerSource { Id = "bb", Name = "BB", FreqMhz = 940.0, PowerDbm = -20.0, Enabled = true }
            ]);
            Assert(res3.Im3Products.Count >= 1 && res3.Im3Products.Any(x => Math.Abs(x.ProductFreqAtOutputMhz - 100.0) < 0.5),
                "P0-03 upstream 800 MHz IM3 mixed with 900 MHz LO must be detected in 100 MHz IF");

            // P0-04: Non-290K source temperature desense ratio (T_s=100 K, NF 0->1 dB => 2.433 dB, NOT 1.0 dB)
            var p4 = Presets.BlankChain();
            p4.Config.TemperatureK = 100.0;
            p4.Config.CenterFreqMhz = 1000.0;
            p4.Config.BandwidthMhz = 1.0;
            p4.Stages = [new Stage { Id = "lna", Name = "LNA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 0.0, Oip3Dbm = 40.0, Op1dbDbm = 20.0 }];
            // Drive blocker so Pout = B1dB = 20 - 3.0103 = 16.9897 dBm => small-signal compression = exact 1.0 dB => blocked NF = 1.0 dB
            var res4 = BlockerEngine.Analyze(p4, [new BlockerSource { Id = "b", Name = "B", FreqMhz = 1050.0, PowerDbm = -3.0103, Enabled = true }]);
            double expectedDesense = 10.0 * Math.Log10((100.0 + 290.0 * (Math.Pow(10.0, res4.BlockedNfDb / 10.0) - 1.0)) / 100.0);
            AssertNear(res4.BlockingDesenseDb, expectedDesense, 0.02, $"P0-04 non-290K desense must match noise-temp ratio {expectedDesense:F3} dB, got {res4.BlockingDesenseDb:F3} dB");
            Assert(res4.BlockingDesenseDb > res4.BlockedNfDb + 1.0, "At Ts=100K, desense must exceed delta-NF");

            // P0-05: Effective state-adjusted OIP3 for DSA (+20 dB attenuation lowers OIP3 by 20 dB => IM3 rises 40 dB)
            var p5 = Presets.BlankChain();
            p5.Config.CenterFreqMhz = 1000.0;
            p5.Config.BandwidthMhz = 10.0;
            p5.Stages = [new Stage { Id = "dsa", Name = "DSA", Kind = StageKind.Attenuator, AttenuatorType = AttenuatorType.Dsa, GainDb = 0.0, NfDb = 0.0, Oip3Dbm = 40.0, Op1dbDbm = 30.0 }];
            var attState = OperatingState.Nominal("att20", "Att 20");
            attState.StageGainDeltas["dsa"] = -20.0;
            p5.States = [attState];
            p5.ActiveState = 0;
            // Blocker inputs at -10 dBm -> after -20 dB DSA, Pout = -30 dBm each; eff OIP3 = 20 dBm => P_IM3_out = -90 - 40 = -130 dBm => P_IM3_in = -110 dBm
            var res5 = BlockerEngine.Analyze(p5,
            [
                new BlockerSource { Id = "b1", Name = "B1", FreqMhz = 1020.0, PowerDbm = -10.0, Enabled = true },
                new BlockerSource { Id = "b2", Name = "B2", FreqMhz = 1040.0, PowerDbm = -10.0, Enabled = true }
            ]);
            Assert(res5.Im3Products.Count >= 1, "Expected IM3 product");
            AssertNear(res5.Im3Products[0].OutputIm3Dbm, -130.0, 0.2, $"P0-05 DSA effective OIP3 must yield -130 dBm output IM3, got {res5.Im3Products[0].OutputIm3Dbm:F2}");

            // P1-08: Near-band-edge reciprocal mixing uses analytical integral (f_b = 0.6*B => +5.15 dB over spot approximation for 1/f^2 PN)
            var p8 = Presets.BlankChain();
            p8.Config.CenterFreqMhz = 1000.0;
            p8.Config.BandwidthMhz = 10.0; // B/2 = 5 MHz; offset = 6 MHz = 0.6*B -> integrates [1 MHz, 11 MHz]
            p8.Stages =
            [
                new Stage
                {
                    Id = "mx_rm", Name = "Mixer", Kind = StageKind.Mixer, GainDb = -6.0, NfDb = 7.0, Oip3Dbm = 30.0, Op1dbDbm = 20.0,
                    Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 900.0, TargetIfMhz = 100.0 }
                }
            ];
            // Pure 1/f^2 phase noise (-20 dB/dec): -100 dBc/Hz at 1 MHz, -120 dBc/Hz at 10 MHz, -140 dBc/Hz at 100 MHz
            var pn20 = new PhaseNoiseConfig
            {
                StageId = "mx_rm",
                CarrierFreqMhz = 900.0,
                Profile = [new PhaseNoisePoint(1e5, -80.0), new PhaseNoisePoint(1e6, -100.0), new PhaseNoisePoint(1e7, -120.0), new PhaseNoisePoint(1e8, -140.0)]
            };
            var res8 = BlockerEngine.Analyze(p8, [new BlockerSource { Id = "b", Name = "B", FreqMhz = 1006.0, PowerDbm = -20.0, Enabled = true }], pnProfiles: [pn20]);
            double spotRecIn = -20.0 + pn20.SampleDbcHz(6e6) + 10.0 * Math.Log10(10e6);
            double expectedDiffDb = 10.0 * Math.Log10((6.0 * 6.0) / (6.0 * 6.0 - 5.0 * 5.0)); // +5.149 dB
            AssertNear(res8.ReciprocalItems[0].ReciprocalNoiseInDbm - spotRecIn, expectedDiffDb, 0.05,
                $"P1-08 near-band-edge analytical RM must exceed spot by {expectedDiffDb:F2} dB");

            // P1-09: Two deeply saturated blockers share one physical Psat (composite never exceeds Psat)
            var p9 = Presets.BlankChain();
            p9.Config.CenterFreqMhz = 1000.0;
            p9.Stages = [new Stage { Id = "pa", Name = "PA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 3.0, Op1dbDbm = 10.0, Oip3Dbm = 25.0 }];
            var res9 = BlockerEngine.Analyze(p9,
            [
                new BlockerSource { Id = "b1", Name = "B1", FreqMhz = 1050.0, PowerDbm = 20.0, Enabled = true },
                new BlockerSource { Id = "b2", Name = "B2", FreqMhz = 1080.0, PowerDbm = 20.0, Enabled = true }
            ]);
            double pSatDbm = 10.0 + 1.0 - 10.0 * Math.Log10(Math.Sqrt(Math.Pow(10.0, 0.2) - 1.0)); // ~12.165 dBm
            Assert(res9.StageSummaries[0].CompositeBlockerPoutDbm <= pSatDbm + 0.05,
                $"P1-09 composite saturated blocker ({res9.StageSummaries[0].CompositeBlockerPoutDbm:F2} dBm) must never exceed Psat ({pSatDbm:F2} dBm)");

            // P1-10: Passband band-edge loss is preserved in blocker propagation (not zeroed by inPassband)
            var p10 = Presets.BlankChain();
            p10.Config.CenterFreqMhz = 1000.0;
            p10.Stages =
            [
                new Stage
                {
                    Id = "bpf", Name = "BPF", Kind = StageKind.Filter, FilterType = FilterType.BandPass,
                    GainDb = -1.0, NfDb = 1.0, FilterPassbandStartMhz = 900.0, FilterPassbandStopMhz = 1100.0,
                    FilterBandEdgeLossDb = 3.0, FilterRejectionDb = 50.0
                }
            ];
            var res10 = BlockerEngine.Analyze(p10, [new BlockerSource { Id = "be", Name = "Edge", FreqMhz = 1100.0, PowerDbm = -10.0, Enabled = true }]);
            AssertNear(res10.Traces[0].Stages[0].PoutDbm, -14.0, 0.15, $"P1-10 band-edge blocker must suffer 1+3=4 dB loss (-14 dBm), got {res10.Traces[0].Stages[0].PoutDbm:F2}");
        });

        RunTest("v121_p0_cascaded_1x1_sideband_gilbert_custom_lo_and_evm_dedup_quadrature", () =>
        {
            // P0-06: Unwanted 1x1 sum sideband (1000+900=1900 MHz) propagates to Mixer 2 (|1900-1000|=900 MHz == desired!)
            var p6 = Presets.BlankChain();
            p6.Config.CenterFreqMhz = 1000.0;
            p6.Config.BandwidthMhz = 10.0;
            p6.Stages =
            [
                new Stage { Id = "m1", Name = "Mix1", Kind = StageKind.Mixer, GainDb = -6.0, NfDb = 7.0, Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 900.0, TargetIfMhz = 100.0 } },
                new Stage { Id = "m2", Name = "Mix2", Kind = StageKind.Mixer, GainDb = -6.0, NfDb = 7.0, Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 1000.0, TargetIfMhz = 900.0 } }
            ];
            var ev6 = CascadeEngine.EvaluateChain(p6);
            var casc6 = SpurEngine.AnalyzeCascadedChainSpurs(p6, ev6, maxOrder: 5);
            Assert(casc6.Any(h => h.InFinalPassband && h.SourceFormula.Contains("1·fRF + 1·fLO1", StringComparison.Ordinal)),
                "P0-06 unwanted 1x1 sum sideband from Mix1 must propagate through Mix2 into final 900 MHz passband");

            // P0-09: Editing an unrelated cell on ActiveGilbertCell must NOT shift m=0 LO leakage by 8 dB
            var tbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.ActiveGilbertCell);
            double loBefore = tbl.EvaluateOperatingDbc(0, 1, -10.0, 0.0, conversionGainDb: 0.0);
            tbl.SetCustomCellDbc(3, 2, -75.0);
            double loAfter = tbl.EvaluateOperatingDbc(0, 1, -10.0, 0.0, conversionGainDb: 0.0);
            AssertNear(loAfter, loBefore, 1e-9, $"P0-09 ActiveGilbertCell custom cell edit shifted LO leakage from {loBefore:F2} to {loAfter:F2}");

            // P0-07: Multi-mixer EVM must NOT double-count Mixer 1 in-band spur (+3 dB)
            var p7 = Presets.BlankChain();
            p7.Config.CenterFreqMhz = 1000.0;
            p7.Config.BandwidthMhz = 10.0;
            p7.Config.InputPowerDbm = -10.0;
            var loLeakTbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            for (int m = 0; m <= 7; m++)
                for (int n = 0; n <= 7; n++)
                    if (!(m == 1 && n == 1)) loLeakTbl.SetCustomCellDbc(m, n, -140.0);
            loLeakTbl.SetCustomCellDbc(0, 1, -40.0); // Exactly -40 dBc LO1 leakage at 500 MHz (inside IF1=500 MHz)
            var cleanTbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            for (int m = 0; m <= 7; m++)
                for (int n = 0; n <= 7; n++)
                    if (!(m == 1 && n == 1)) cleanTbl.SetCustomCellDbc(m, n, -140.0);
            p7.Stages =
            [
                new Stage { Id = "m1", Name = "M1", Kind = StageKind.Mixer, GainDb = -8.0, NfDb = 8.0, Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 500.0, TargetIfMhz = 500.0, SpurTable = loLeakTbl } },
                new Stage { Id = "m2", Name = "M2", Kind = StageKind.Mixer, GainDb = -8.0, NfDb = 8.0, Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 400.0, TargetIfMhz = 100.0, SpurTable = cleanTbl } }
            ];
            var ev7 = CascadeEngine.EvaluateChain(p7);
            var cfg7 = ModulationEvmConfig.FromPreset(ModulationPreset.QpskSc);
            cfg7.SourceEvmPct = 0.0;
            var evm7 = EvmEngine.EvaluateLink(p7, ev7, cfg7);
            AssertNear(evm7.SpurEvmPct, 1.0, 0.05, $"P0-07 single -40 dBc propagated spur must give 1.0% EVM (not 1.414%), got {evm7.SpurEvmPct:F3}%");

            // P1-01 & P2-01: Composite Gauss-Legendre Bussgang quadrature matches exact hard-limiter integral at +7/+8/+9 dB & solves 18 dB PAPR
            double beta18 = EvmEngine.SolveEnvelopeShapeBeta(18.0);
            double peak18Db = 10.0 * Math.Log10(Math.Pow(9.210340371976184, beta18) / Math.Exp(LogGamma(1.0 + beta18)));
            AssertNear(peak18Db, 18.0, 1e-3, $"P2-01 18 dB PAPR shape beta must solve accurately, got {peak18Db:F3} dB");

            var limProj = Presets.BlankChain();
            limProj.Config.EnableLimiterClamping = true;
            limProj.Config.InputPowerDbm = 0.0;
            limProj.Stages = [new Stage { Id = "lim", Name = "Lim", Kind = StageKind.Limiter, GainDb = 0.0, NfDb = 0.0, Op1dbDbm = 7.0 }];
            var evLim = CascadeEngine.EvaluateChain(limProj);
            var cfgRay = new ModulationEvmConfig { Preset = ModulationPreset.Custom, PaprDb = 9.642756585, SourceEvmPct = 0.0, AmPmDegPerDb = 0.0 };
            var (xR, wR, _, _) = EvmEngine.BuildEnvelopePowerGrid(cfgRay.PaprDb);
            var (clip7, _) = EvmEngine.ComputeBussgangDistortion(evLim.Stages, 1, 0.0, true, 0.0, cfgRay.PaprDb, xR, wR);
            AssertNear(clip7 * 100.0, 2.2743, 0.02, $"P1-01 Rayleigh +7 dB hard-limiter Bussgang EVM must match exact 2.2743%, got {clip7 * 100.0:F4}%");

            // P1-02: Constant-envelope (PAPR = 0 dB) has zero 3rd-order IM3 EVM
            var (x0, w0, _, _) = EvmEngine.BuildEnvelopePowerGrid(0.0);
            AssertNear(EvmEngine.ComputeIm3Rms(20.0, 0.0, x0, w0), 0.0, 1e-12, "P1-02 PAPR=0 constant-envelope IM3 EVM must be 0");

            // P1-03: Thermal noise EVM at SNR = -10 dB is 316.23% (not capped at 141.42%)
            var lowSnr = Presets.BlankChain();
            lowSnr.Config.BandwidthMhz = 100.0;
            lowSnr.Config.InputPowerDbm = -104.0;
            lowSnr.Stages = [new Stage { Id = "a", Name = "A", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 0.0 }];
            var evLow = CascadeEngine.EvaluateChain(lowSnr);
            var evmLow = EvmEngine.EvaluateLink(lowSnr, evLow, new ModulationEvmConfig { SourceEvmPct = 0.0 });
            Assert(evmLow.ThermalEvmPct > 250.0, $"P1-03 low-SNR thermal EVM must exceed 141.42%, got {evmLow.ThermalEvmPct:F2}%");

            // P1-04: When BW/2 <= PnLowOffsetKhz, in-band phase noise EVM must be 0
            var nb = Presets.BlankChain();
            nb.Config.BandwidthMhz = 0.02; // 20 kHz => B/2 = 10 kHz < 30 kHz PnLowOffsetKhz
            nb.Stages = [new Stage { Id = "m", Name = "M", Kind = StageKind.Mixer, GainDb = -6.0, NfDb = 7.0, Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 900.0, TargetIfMhz = 100.0 } }];
            var evNb = CascadeEngine.EvaluateChain(nb);
            var evmNb = EvmEngine.EvaluateLink(nb, evNb, new ModulationEvmConfig { PnLowOffsetKhz = 30.0 });
            AssertNear(evmNb.PhaseNoiseEvmPct, 0.0, 1e-9, $"P1-04 B/2 <= PnLow must give 0% PN EVM, got {evmNb.PhaseNoiseEvmPct:F4}%");

            // P0-08: Bathtub curve thermal EVM includes compression drop at high Pin
            var compProj = Presets.BlankChain();
            compProj.Config.BandwidthMhz = 10.0;
            compProj.Config.EnableCompressionPropagation = true;
            compProj.Stages = [new Stage { Id = "pa", Name = "PA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 3.0, Op1dbDbm = 10.0, Oip3Dbm = 40.0 }];
            var evComp = CascadeEngine.EvaluateChain(compProj);
            var bt = EvmEngine.SweepEvmVsPin(compProj, evComp, new ModulationEvmConfig { PaprDb = 0.0, SourceEvmPct = 0.0 }, -20.0, 10.0, 31);
            var hiPt = bt.Points[^1]; // Pin = +10 dBm -> linear Pout = +30 dBm, heavily compressed to ~+12.16 dBm (~18 dB compression)
            double linThermalPct = Math.Pow(10.0, -(10.0 - evComp.Summary.MdsDbm) / 20.0) * 100.0;
            Assert(hiPt.ThermalEvmPct > linThermalPct * 5.0, $"P0-08 compressed thermal EVM ({hiPt.ThermalEvmPct:E2}%) must reflect compression loss vs linear ({linThermalPct:E2}%)");

            // P1-07: Non-Gaussian spur-dominated zero-error constellation labels AWGN equivalent rather than claiming AWGN SER
            var spurOnly = Presets.BlankChain();
            spurOnly.Config.CenterFreqMhz = 1000.0;
            spurOnly.Config.BandwidthMhz = 10.0;
            spurOnly.Config.InputPowerDbm = -10.0;
            var spurTbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            for (int m = 0; m <= 7; m++) for (int n = 0; n <= 7; n++) if (!(m == 1 && n == 1)) spurTbl.SetCustomCellDbc(m, n, -140.0);
            spurTbl.SetCustomCellDbc(0, 1, -6.0); // 0.501 amplitude constant-envelope spur ring (< 0.707 QPSK boundary => 0 errors!)
            spurOnly.Stages = [new Stage { Id = "m1", Name = "M1", Kind = StageKind.Mixer, GainDb = -8.0, NfDb = 0.0, Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 500.0, TargetIfMhz = 500.0, SpurTable = spurTbl } }];
            var evSp = CascadeEngine.EvaluateChain(spurOnly);
            var evmSp = EvmEngine.EvaluateLink(spurOnly, evSp, new ModulationEvmConfig { Preset = ModulationPreset.QpskSc, SourceEvmPct = 0.0, PnLowOffsetKhz = 10000.0 });
            var constSp = EvmEngine.SynthesizeConstellation(spurOnly, evSp, evmSp);
            Assert(constSp.ErrorCount == 0 && !constSp.IsAwgnDominated && EvmEngine.FormatSerDisplay(constSp).Contains("AWGN", StringComparison.Ordinal),
                $"P1-07 bounded spur ring on QPSK must have 0 errors and label AWGN-equivalent, got err={constSp.ErrorCount}, text='{EvmEngine.FormatSerDisplay(constSp)}'");
        });

        RunTest("v121_p0_tline_kj_dispersion_stripline_and_p1_cascade_match_sparam_excel", () =>
        {
            // P0-10 & P1-14: Single microstrip Kirschning-Jansen 0.0157 GHz*mm & R1..R17 impedance dispersion
            // Counterexample: W/H = 2 (W=2mm, H=1mm), er=4, t=0, fn=5 & fn=10
            var ms5 = TransmissionLineEngine.Analyze(new TransmissionLineInput { Kind = TransmissionLineKind.Microstrip, FreqGhz = 5.0, WidthMm = 2.0, HeightMm = 1.0, ThicknessMm = 0.0, Er = 4.0, TanD = 0.0 });
            AssertNear(ms5.ErEff, 3.128763, 0.0005, $"P0-10 microstrip er_eff(fn=5) must be 3.128763, got {ms5.ErEff:F6}");
            var ms10 = TransmissionLineEngine.Analyze(new TransmissionLineInput { Kind = TransmissionLineKind.Microstrip, FreqGhz = 10.0, WidthMm = 2.0, HeightMm = 1.0, ThicknessMm = 0.0, Er = 4.0, TanD = 0.0 });
            AssertNear(ms10.Z0Ohm, 51.6250, 0.02, $"P1-14 full K-J Z0(fn=10) must be 51.6250 Ohm, got {ms10.Z0Ohm:F4}");

            // P2-07: Zero-thickness Stripline exact elliptic integral at W/B=2, er=4 => 19.2897 Ohm
            var sl = TransmissionLineEngine.Analyze(new TransmissionLineInput { Kind = TransmissionLineKind.Stripline, FreqGhz = 1.0, WidthMm = 2.0, HeightMm = 1.0, ThicknessMm = 0.0, Er = 4.0, TanD = 0.0 });
            AssertNear(sl.Z0Ohm, 19.2897, 0.002, $"P2-07 zero-thickness Stripline must match exact elliptic 19.2897 Ohm, got {sl.Z0Ohm:F4}");

            // P1-11: Pi/T matching Loaded Q = max(Q1, Q2) => Rs=50, Rl=200, Q=3 gives Rv_pi=20, Rv_t=500
            var piSol = ImpedanceMatchEngine.Synthesize(new ImpedanceMatchInput(1000, 50, 200, MatchTopology.Pi, 3.0)).First();
            var tSol = ImpedanceMatchEngine.Synthesize(new ImpedanceMatchInput(1000, 50, 200, MatchTopology.T, 3.0)).First();
            AssertNear(piSol.VirtualResistanceOhm!.Value, 20.0, 1e-9, "P1-11 Pi Rv must be 20 Ohm");
            AssertNear(tSol.VirtualResistanceOhm!.Value, 500.0, 1e-9, "P1-11 T Rv must be 500 Ohm");

            // P1-12: Exact p=2 Rapp cascade OP1dB at ALL prefix stages (two 0 dB / 0 dBm amps + ideal thru => -1.5051 dBm at BOTH stage 2 & 3!)
            var rapp3 = Presets.BlankChain();
            rapp3.Config.EnableCompressionPropagation = true;
            rapp3.Stages =
            [
                new Stage { Id = "a1", Name = "A1", Kind = StageKind.Amplifier, GainDb = 0.0, NfDb = 2.0, Op1dbDbm = 0.0 },
                new Stage { Id = "a2", Name = "A2", Kind = StageKind.Amplifier, GainDb = 0.0, NfDb = 2.0, Op1dbDbm = 0.0 },
                new Stage { Id = "thru", Name = "Thru", Kind = StageKind.Cable, GainDb = 0.0, NfDb = 0.0 }
            ];
            var evRapp = CascadeEngine.EvaluateChain(rapp3);
            double expectedOp1 = -5.0 * Math.Log10(2.0); // -1.50515 dBm
            AssertNear(evRapp.Stages[1].CumOp1dbDbm!.Value, expectedOp1, 1e-4, $"P1-12 intermediate stage 2 OP1dB must be {expectedOp1:F4}, got {evRapp.Stages[1].CumOp1dbDbm:F4}");
            AssertNear(evRapp.Stages[2].CumOp1dbDbm!.Value, expectedOp1, 1e-4, $"P1-12 final stage 3 OP1dB must stay {expectedOp1:F4}, got {evRapp.Stages[2].CumOp1dbDbm:F4}");

            // P1-13: Cross-stage mismatch uncertainty through matched lossless line (A Gamma=0.5 -> B matched -> C Gamma=0.5 => +2.499/-1.938 dB)
            var mm = Presets.BlankChain();
            mm.Stages =
            [
                new Stage { Id = "a", Name = "A", Kind = StageKind.Cable, GainDb = 0.0, NfDb = 0.0, VswrIn = 1.0, VswrOut = 3.0 }, // Gamma=0.5
                new Stage { Id = "b", Name = "B", Kind = StageKind.Cable, GainDb = 0.0, NfDb = 0.0, VswrIn = 1.0, VswrOut = 1.0 }, // Matched lossless
                new Stage { Id = "c", Name = "C", Kind = StageKind.Cable, GainDb = 0.0, NfDb = 0.0, VswrIn = 3.0, VswrOut = 1.0 }  // Gamma=0.5
            ];
            var evMm = CascadeEngine.EvaluateChain(mm);
            var mmSum = SParamEngine.ComputeVswrMismatch(mm, evMm);
            AssertNear(mmSum.MaxGainDb, -20.0 * Math.Log10(0.75), 0.01, $"P1-13 cross-stage max mismatch must be +2.499 dB, got {mmSum.MaxGainDb:F3}");
            AssertNear(mmSum.MinGainDb, -20.0 * Math.Log10(1.25), 0.01, $"P1-13 cross-stage min mismatch must be -1.938 dB, got {mmSum.MinGainDb:F3}");

            // P2-03: GammaToVswr supports |Gamma|=0.9999 -> 19999:1 and |Gamma|>=1 -> +Infinity
            AssertNear(SParamEngine.GammaToVswr(0.9999), 19999.0, 0.5, "P2-03 |Gamma|=0.9999 must yield VSWR=19999");
            Assert(double.IsPositiveInfinity(SParamEngine.GammaToVswr(1.0)), "P2-03 |Gamma|=1 must yield +Infinity");

            // EX-01, EX-02, EX-03: Excel formulas use <=0 / <=4 thresholds, live Rapp OP1dB formula, and live S2P dissipative NF(T) formula
            string xlsxPath = Path.Combine(AppContext.BaseDirectory, $"_tmp_v121_ex_{Guid.NewGuid():N}.xlsx");
            try
            {
                var exProj = Presets.BlankChain();
                exProj.Config.EnableCompressionPropagation = true;
                exProj.Config.FollowS2pInCascade = true;
                exProj.Stages =
                [
                    new Stage { Id = "flt", Name = "ReflectiveFlt", Kind = StageKind.Filter, GainDb = -3.0, NfDb = 3.0 },
                    new Stage { Id = "a1", Name = "A1", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 2.0, Op1dbDbm = 10.0 },
                    new Stage { Id = "a2", Name = "A2", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 2.0, Op1dbDbm = 15.0 }
                ];
                // Lossless reflective S2P (|S11|=0.5, |S21|=sqrt(0.75) => ~1.25 dB IL, 0 dB dissipative NF)
                double s21m = Math.Sqrt(0.75);
                var ts = Touchstone2Port.Parse("refl.s2p", $"# MHz S RI R 50\n9000 0.5 0 {s21m:F6} 0 {s21m:F6} 0 0.5 0\n11000 0.5 0 {s21m:F6} 0 {s21m:F6} 0 0.5 0\n");
                var s2pMap = new Dictionary<string, Touchstone2Port> { ["flt"] = ts };
                var evEx = CascadeEngine.EvaluateChain(exProj, s2pMap);
                ExcelExporter.ExportWorkbookXlsx(xlsxPath, exProj, evEx, s2pMap);
                using var zip = System.IO.Compression.ZipFile.OpenRead(xlsxPath);
                using var sr = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open());
                string xml = sr.ReadToEnd();
                Assert(xml.Contains("O6&lt;=0", StringComparison.Ordinal) && xml.Contains("O6&lt;=4", StringComparison.Ordinal),
                    "EX-01 Excel status formula must use <=0 and <=4 matching NearCompressionMarginDb");
                Assert(xml.Contains("5*LOG10(", StringComparison.Ordinal),
                    "EX-02 pure Rapp p=2 cascade OP1dB must export as live 5*LOG10 formula");
                Assert(xml.Contains("MAX($H$2,1)/290", StringComparison.Ordinal),
                    "EX-03 passive S2P dissipative NF must retain live $H$2 temperature formula");
            }
            finally { try { File.Delete(xlsxPath); } catch { } }
        });
    }

    private static double LogGamma(double z)
    {
        double[] p = [676.5203681218851, -1259.1392167224028, 771.32342877765313,
            -176.61502916214059, 12.507343278686905, -0.13857109526572012,
            9.9843695780195716e-6, 1.5056327351493116e-7];
        z -= 1.0;
        double a = 0.99999999999980993;
        for (int i = 0; i < p.Length; i++) a += p[i] / (z + i + 1);
        double t = z + p.Length - 0.5;
        return 0.5 * Math.Log(2.0 * Math.PI) + (z + 0.5) * Math.Log(t) - t + Math.Log(a);
    }
}
