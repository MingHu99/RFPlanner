using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class V121ChartsAndEvmAuditTests
{
    public static void RunAll()
    {
        RunTest("v121_charts_p0_evm_constellation_4096qam_ripple_and_ser_consistency", () =>
        {
            var proj = Presets.BlankChain();
            proj.Config.CenterFreqMhz = 3500.0;
            proj.Config.BandwidthMhz = 100.0;
            proj.Config.InputPowerDbm = -20.0;
            proj.Stages = [new Stage { Id = "a1", Name = "Amp", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 2.0, Oip3Dbm = 40.0, Op1dbDbm = 25.0 }];
            var ev = CascadeEngine.EvaluateChain(proj);
            var cfg = ModulationEvmConfig.FromPreset(ModulationPreset.Qam4096Ofdm);
            cfg.SourceEvmPct = 0.0;

            foreach (double ripPct in new[] { 1.26, 3.00 })
            {
                var synthRes = new LinkEvmResult
                {
                    Config = cfg,
                    TotalEvmPct = ripPct,
                    TotalEvmDb = EvmEngine.PctToDb(ripPct),
                    RippleGdEvmPct = ripPct,
                    InBandAmpRippleRmsDb = ripPct / 11.512925465,
                    InBandPhaseErrRmsDeg = 0.0,
                    DominantSourceKey = "ripple"
                };
                var c = EvmEngine.SynthesizeConstellation(proj, ev, synthRes);

                // A-P0-01: 4096-QAM pure amplitude ripple must NOT collapse to uFreq==0 (~40x calibration blowup)
                Assert(c.CalibrationFactor >= 0.75 && c.CalibrationFactor <= 1.35,
                    $"A-P0-01 4096-QAM ripple ({ripPct:F2}%) calibration factor must stay near 1.0, got {c.CalibrationFactor:F3}x");
                AssertNear(c.SampledEvmPct, ripPct, 0.05,
                    $"A-P0-01 4096-QAM sampled EVM must close to {ripPct:F2}%, got {c.SampledEvmPct:F3}%");

                // A-P0-02: Hard decision re-evaluated on final plotted (RxI, RxQ) must match SymbolError 100%
                int side = c.GridSide;
                double step = c.SymbolStep;
                double halfSpan = (side - 1) * 0.5;
                int recomputedErr = 0;
                for (int i = 0; i < c.Samples.Count; i++)
                {
                    var pt = c.Samples[i];
                    int idealIi = Math.Clamp((int)Math.Round(pt.IdealI / step + halfSpan), 0, side - 1);
                    int idealQi = Math.Clamp((int)Math.Round(pt.IdealQ / step + halfSpan), 0, side - 1);
                    int decIi = Math.Clamp((int)Math.Round(pt.RxI / step + halfSpan), 0, side - 1);
                    int decQi = Math.Clamp((int)Math.Round(pt.RxQ / step + halfSpan), 0, side - 1);
                    bool expErr = decIi != idealIi || decQi != idealQi;
                    Assert(expErr == pt.SymbolError, $"A-P0-02 sample {i} SymbolError ({pt.SymbolError}) disagrees with plotted coordinates ({expErr})");
                    if (expErr) recomputedErr++;
                }
                Assert(recomputedErr == c.ErrorCount, $"A-P0-02 ErrorCount ({c.ErrorCount}) must match recomputed plotted errors ({recomputedErr})");
            }
        });

        RunTest("v121_charts_p0_evm_progression_bypass_prefix_ripple_and_dual_lo_closure", () =>
        {
            // 1. Bypassed first stage + ideal 0 dB noiseless amp => zero degradation & no bypassed dominant stage
            var bypProj = Presets.BlankChain();
            bypProj.Config.CenterFreqMhz = 1000.0;
            bypProj.Config.BandwidthMhz = 10.0;
            bypProj.Config.InputPowerDbm = -74.0; // Input SNR ~30 dB => input thermal EVM ~3.16%
            bypProj.Stages =
            [
                new Stage { Id = "s1", Name = "BypassedLna", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 5.0, Oip3Dbm = 40.0, Op1dbDbm = 25.0, Bypassed = true },
                new Stage { Id = "s2", Name = "IdealThru", Kind = StageKind.Attenuator, GainDb = 0.0, NfDb = 0.0 }
            ];
            var evByp = CascadeEngine.EvaluateChain(bypProj);
            var cfg0 = ModulationEvmConfig.FromPreset(ModulationPreset.Qam256Ofdm);
            cfg0.SourceEvmPct = 0.0;
            cfg0.EqualizerEnabled = false;
            var resByp = EvmEngine.EvaluateLink(bypProj, evByp, cfg0);
            AssertNear(resByp.StageProgression[0].DeltaPowerSharePct, 0.0, 1e-9,
                $"A-P0-03 bypassed S1 must have 0% delta share, got {resByp.StageProgression[0].DeltaPowerSharePct:F2}%");
            Assert(resByp.DominantStageNumber == 0,
                $"A-P0-03 ideal chain with bypassed S1 must not blame S1 as dominant, got S{resByp.DominantStageNumber}");

            // 2. Downstream narrowband filter ripple must NOT smear onto upstream ideal passive/thru stages
            var ripProj = Presets.BlankChain();
            ripProj.Config.CenterFreqMhz = 1000.0;
            ripProj.Config.BandwidthMhz = 100.0;
            ripProj.Config.InputPowerDbm = -10.0;
            ripProj.Stages =
            [
                new Stage { Id = "a1", Name = "Flat1", Kind = StageKind.Attenuator, GainDb = 0.0, NfDb = 0.0, VswrIn = 1.0, VswrOut = 1.0 },
                new Stage { Id = "a2", Name = "Flat2", Kind = StageKind.Attenuator, GainDb = 0.0, NfDb = 0.0, VswrIn = 1.0, VswrOut = 1.0 },
                new Stage { Id = "a3", Name = "Flat3", Kind = StageKind.Attenuator, GainDb = 0.0, NfDb = 0.0, VswrIn = 1.0, VswrOut = 1.0 },
                new Stage
                {
                    Id = "flt", Name = "RippleBpf", Kind = StageKind.Filter, GainDb = -2.0, NfDb = 2.0,
                    FilterType = FilterType.BandPass, FilterPassbandStartMhz = 960.0, FilterPassbandStopMhz = 1040.0,
                    FilterPassbandRippleDb = 1.5, FilterOrder = 5
                }
            ];
            var evRip = CascadeEngine.EvaluateChain(ripProj);
            var resRip = EvmEngine.EvaluateLink(ripProj, evRip, cfg0);
            Assert(resRip.RippleGdEvmPct > 1.0, $"Expected significant filter passband ripple EVM, got {resRip.RippleGdEvmPct:F3}%");
            for (int i = 0; i < 3; i++)
                AssertNear(resRip.StageProgression[i].CumFloorEvmPct, 0.0, 1e-6,
                    $"A-P0-03 upstream ideal S{i + 1} must NOT inherit downstream filter ripple (got {resRip.StageProgression[i].CumFloorEvmPct:F4}%)");
            AssertNear(resRip.StageProgression[^1].CumTotalEvmPct, resRip.TotalEvmPct, 1e-4,
                $"A-P0-03 final progression EVM ({resRip.StageProgression[^1].CumTotalEvmPct:F5}%) must close to TotalEvmPct ({resRip.TotalEvmPct:F5}%)");

            // 3. Dual-LO large phase noise must close strictly between BuildStageProgression and LinkEvmResult (A-P1-08)
            var pn2 = Presets.BlankChain();
            pn2.Config.CenterFreqMhz = 10000.0;
            pn2.Config.BandwidthMhz = 20.0;
            pn2.Config.InputPowerDbm = -20.0;
            pn2.Stages =
            [
                new Stage { Id = "m1", Name = "M1", Kind = StageKind.Mixer, GainDb = -6.0, NfDb = 6.0, Oip3Dbm = 30.0, Op1dbDbm = 20.0, Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 13600.0, TargetIfMhz = 3600.0 } },
                new Stage { Id = "m2", Name = "M2", Kind = StageKind.Mixer, GainDb = -6.0, NfDb = 6.0, Oip3Dbm = 30.0, Op1dbDbm = 20.0, Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 4000.0, TargetIfMhz = 400.0 } }
            ];
            var loudLo1 = new PhaseNoiseConfig { StageId = "m1", CarrierFreqMhz = 13600.0, Profile = [new(1e3, -52), new(1e4, -58), new(1e5, -64), new(1e6, -72), new(1e7, -85)] };
            var loudLo2 = new PhaseNoiseConfig { StageId = "m2", CarrierFreqMhz = 4000.0, Profile = [new(1e3, -52), new(1e4, -58), new(1e5, -64), new(1e6, -72), new(1e7, -85)] };
            pn2.PhaseNoiseProfiles = [loudLo1, loudLo2];
            var evPn2 = CascadeEngine.EvaluateChain(pn2);
            var resPn2 = EvmEngine.EvaluateLink(pn2, evPn2, cfg0, phaseNoiseProfiles: pn2.PhaseNoiseProfiles);
            Assert(resPn2.PhaseNoiseEvmPct > 25.0, $"Expected large dual-LO phase noise EVM, got {resPn2.PhaseNoiseEvmPct:F2}%");
            AssertNear(resPn2.StageProgression[^1].CumTotalEvmPct, resPn2.TotalEvmPct, 1e-3,
                $"A-P1-08 dual-LO progression end ({resPn2.StageProgression[^1].CumTotalEvmPct:F4}%) must close to TotalEvmPct ({resPn2.TotalEvmPct:F4}%)");
        });

        RunTest("v121_charts_p0_evm_unified_compression_point_and_validity_gate", () =>
        {
            // A-P0-04: Single PA (OP1dB=20, OIP3=30, linear Pout=30 dBm) must yield identical EVM regardless of EnableCompressionPropagation
            var paOff = Presets.BlankChain();
            paOff.Config.Direction = ChainDirection.Transmit;
            paOff.Config.CenterFreqMhz = 3500.0;
            paOff.Config.BandwidthMhz = 20.0;
            paOff.Config.InputPowerDbm = 10.0;
            paOff.Config.EnableCompressionPropagation = false;
            paOff.Stages = [new Stage { Id = "pa", Name = "PA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 4.0, Oip3Dbm = 30.0, Op1dbDbm = 20.0 }];

            var paOn = paOff.Clone();
            paOn.Config.EnableCompressionPropagation = true;

            var cfg = ModulationEvmConfig.FromPreset(ModulationPreset.Qam256Ofdm, isTransmit: true);
            var evOff = CascadeEngine.EvaluateChain(paOff);
            var evOn = CascadeEngine.EvaluateChain(paOn);
            var resOff = EvmEngine.EvaluateLink(paOff, evOff, cfg);
            var resOn = EvmEngine.EvaluateLink(paOn, evOn, cfg);
            AssertNear(resOff.Im3EvmPct, resOn.Im3EvmPct, 1e-6,
                $"A-P0-04 IM3 EVM must not jump 6x with EnableCompressionPropagation toggle ({resOff.Im3EvmPct:F3}% vs {resOn.Im3EvmPct:F3}%)");
            AssertNear(resOff.TotalEvmPct, resOn.TotalEvmPct, 1e-6,
                $"A-P0-04 Total EVM must be invariant to EnableCompressionPropagation ({resOff.TotalEvmPct:F3}% vs {resOn.TotalEvmPct:F3}%)");

            // A-P0-05a: Active PA missing OIP3 & OP1dB must report Incomplete and NEVER Passed=true
            var incPa = Presets.BlankChain();
            incPa.Config.InputPowerDbm = 10.0;
            incPa.Stages = [new Stage { Id = "pa", Name = "PA_NoData", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 3.0, Oip3Dbm = null, Op1dbDbm = null }];
            var resInc = EvmEngine.EvaluateLink(incPa, CascadeEngine.EvaluateChain(incPa), cfg);
            Assert(resInc.ValidityStatus == EvmValidityStatus.Incomplete && !resInc.Passed,
                $"A-P0-05 missing OIP3/OP1dB must be Incomplete & Passed=false, got {resInc.ValidityStatus}, Passed={resInc.Passed}");

            // A-P0-05b: SFB all-disabled must report NoSignalPath and NEVER Passed=true
            var openSfb = Presets.BlankChain();
            openSfb.Config.BandwidthMhz = 1.0;
            openSfb.Config.InputPowerDbm = 0.0;
            var fb = FilterBankSpec.DefaultBroadband4Band();
            foreach (var ch in fb.Channels) ch.Enabled = false;
            openSfb.Stages = [new Stage { Id = "sfb", Name = "SFB_Off", Kind = StageKind.SwitchFilterBank, FilterBank = fb }];
            var resSfb = EvmEngine.EvaluateLink(openSfb, CascadeEngine.EvaluateChain(openSfb), cfg);
            Assert(resSfb.ValidityStatus == EvmValidityStatus.NoSignalPath && !resSfb.Passed,
                $"A-P0-05 all-disabled SFB must be NoSignalPath & Passed=false, got {resSfb.ValidityStatus}, Passed={resSfb.Passed}");
        });

        RunTest("v121_charts_p0_blocker_direct_inband_and_tx_infeasible_freq_sweep", () =>
        {
            // B-P0-01: Co-channel -60 dBm blocker on linear RX (MDS ~ -100 dBm) must yield ~40 dB desense and Critical severity
            var rx = Presets.BlankChain();
            rx.Config.CenterFreqMhz = 2400.0;
            rx.Config.BandwidthMhz = 20.0;
            rx.Config.InputPowerDbm = -70.0;
            rx.Stages = [new Stage { Id = "lna", Name = "LNA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 1.0, Oip3Dbm = 45.0, Op1dbDbm = 30.0 }];
            var blkRes = BlockerEngine.Analyze(rx, [new BlockerSource { Id = "b1", Name = "CoChannel", FreqMhz = 2400.0, PowerDbm = -60.0, Enabled = true }]);
            Assert(blkRes.HasDirectInBandBlocker, "B-P0-01 must flag HasDirectInBandBlocker for co-channel blocker");
            Assert(blkRes.DirectInBandDesenseDb > 35.0 && blkRes.TotalDesenseDb > 35.0,
                $"B-P0-01 co-channel -60 dBm blocker must degrade sensitivity by ~40 dB, got Direct={blkRes.DirectInBandDesenseDb:F2}, Total={blkRes.TotalDesenseDb:F2}");
            Assert(blkRes.Severity == BlockerSeverity.Critical, $"B-P0-01 co-channel blocker must be Critical (not Clean), got {blkRes.Severity}");

            // B-P0-02: TX sum upconverter (IF=1000 MHz, UpConvert) swept 900..1200 MHz must mark f <= 1000 MHz IsFeasible=false
            var tx = Presets.BlankChain();
            tx.Config.Direction = ChainDirection.Transmit;
            tx.Config.CenterFreqMhz = 1000.0;
            tx.Config.BandwidthMhz = 10.0;
            tx.Config.InputPowerDbm = -10.0;
            tx.Stages =
            [
                new Stage
                {
                    Id = "mx", Name = "UpMix", Kind = StageKind.Mixer, GainDb = -6.0, NfDb = 7.0, Oip3Dbm = 25.0, Op1dbDbm = 15.0,
                    Mixer = new MixerSpec { Mode = MixerMode.UpConvert, LoFreqMhz = 200.0, TargetIfMhz = 1200.0 }
                }
            ];
            var sw = CascadeEngine.SweepFrequency(tx, 900.0, 1200.0, 7, txSweepOutputBand: true);
            Assert(!sw[0].IsFeasible && !sw[1].IsFeasible, $"B-P0-02 TX output < IF (900/950 MHz) must be infeasible, got {sw[0].IsFeasible}/{sw[1].IsFeasible}");
            Assert(sw[^1].IsFeasible, "B-P0-02 TX output 1200 MHz must be feasible");
        });

        RunTest("v121_charts_p1_p2_evm_scheme_lock_net_delta_sfb_lock_dsa_steps_pn_ref_s2p_and_units", () =>
        {
            // A-P1-06: Decoupled modulation order & SC/OFDM preserved after Custom threshold/PAPR edits
            var cfg = ModulationEvmConfig.FromPreset(ModulationPreset.Qam256Ofdm);
            cfg.Preset = ModulationPreset.Custom;
            cfg.TargetEvmPct = 2.0;
            cfg.PaprDb = 7.0;
            var (ord, isSc) = EvmEngine.ResolveConstellationScheme(cfg);
            Assert(ord == 256 && !isSc, $"A-P1-06 editing target/PAPR must keep 256-QAM OFDM, got {ord}/SC={isSc}");

            // A-P1-07: Ideal 0 dB thru chain has strictly 0% net chain-added EVM
            var thru = Presets.BlankChain();
            thru.Config.BandwidthMhz = 10.0;
            thru.Config.InputPowerDbm = -74.0;
            thru.Stages = [new Stage { Id = "t", Name = "Thru", Kind = StageKind.Attenuator, GainDb = 0.0, NfDb = 0.0, VswrIn = 1.0, VswrOut = 1.0 }];
            var thruCfg = ModulationEvmConfig.FromPreset(ModulationPreset.Qam256Ofdm);
            thruCfg.SourceEvmPct = 0.0;
            var resThru = EvmEngine.EvaluateLink(thru, CascadeEngine.EvaluateChain(thru), thruCfg);
            AssertNear(resThru.LinkNetAddedEvmPct, 0.0, 1e-6, $"A-P1-07 ideal 0 dB thru must have 0% net added EVM, got {resThru.LinkNetAddedEvmPct:F4}%");

            // A-P1-04 & A-P1-05: Bathtub injects exact nominal Pin and computes bisection-refined contiguous pass window
            var pa = Presets.BlankChain();
            pa.Config.Direction = ChainDirection.Transmit;
            pa.Config.BandwidthMhz = 20.0;
            pa.Config.InputPowerDbm = -12.3;
            pa.Stages = [new Stage { Id = "pa", Name = "PA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 4.0, Oip3Dbm = 42.0, Op1dbDbm = 30.0 }];
            var evPa = CascadeEngine.EvaluateChain(pa);
            var bt = EvmEngine.SweepEvmVsPin(pa, evPa, ModulationEvmConfig.FromPreset(ModulationPreset.Qam256Ofdm, true), -50.0, 15.0, 41, includeNominalPin: true);
            Assert(bt.NominalPointIndex >= 0 && Math.Abs(bt.Points[bt.NominalPointIndex].PinDbm - (-12.3)) < 1e-6,
                "A-P1-05 includeNominalPin must inject exact nominal Pin into bathtub points");
            Assert(bt.PassIntervals.Count >= 1 && bt.PassWindowDb > 10.0, $"A-P1-04 expected continuous pass window, got {bt.PassWindowDb:F2} dB");

            // B-P1-03: Locked-state frequency sweep must pin AutoSelectByFreq SFB to nominal channel
            var sfbProj = Presets.BlankChain();
            sfbProj.Config.CenterFreqMhz = 3000.0;
            var fb = new FilterBankSpec
            {
                AutoSelectByFreq = true,
                Channels =
                [
                    new FilterBankChannel { Name = "CH1", FreqStartMhz = 2000, FreqStopMhz = 4000, InsertionLossDb = 1.5, RejectionDb = 45.0, Enabled = true },
                    new FilterBankChannel { Name = "CH2", FreqStartMhz = 4000, FreqStopMhz = 8000, InsertionLossDb = 1.5, RejectionDb = 45.0, Enabled = true }
                ]
            };
            sfbProj.Stages = [new Stage { Id = "sfb", Name = "SFB", Kind = StageKind.SwitchFilterBank, FilterBank = fb }];
            var swLocked = CascadeEngine.SweepFrequency(sfbProj, 2500.0, 6500.0, 9, autoTrackFilterBanks: false, includeBehavioralTilt: true);
            Assert(swLocked[^1].ActiveBandSummary != null && swLocked[^1].ActiveBandSummary!.StartsWith("CH1", StringComparison.Ordinal),
                $"B-P1-03 locked SFB sweep at 6.5 GHz must stay on CH1, got '{swLocked[^1].ActiveBandSummary}'");
            Assert(swLocked[^1].TotalGainDb < -20.0, $"B-P1-03 locked CH1 at 6.5 GHz must show stopband attenuation, got {swLocked[^1].TotalGainDb:F1} dB");

            // B-P1-05: DSA > 256 steps (70 dB / 0.25 dB = 281 steps) must stay strictly on integer 0.25 dB multiples
            var dsaProj = Presets.BlankChain();
            dsaProj.Stages = [new Stage { Id = "d", Name = "DSA", Kind = StageKind.Attenuator, AttenuatorType = AttenuatorType.Dsa, AttenStepDb = 0.25, GainDb = 0.0, NfDb = 0.0 }];
            var (_, _, dsaPts) = CascadeEngine.SweepAttenuation(dsaProj, 0, 70.0, 31, useDiscreteDsaSteps: true);
            Assert(dsaPts.Count >= 30 && Math.Abs(dsaPts[^1].AttenuationDb - 70.0) < 1e-6, $"Expected full 0..70 dB DSA sweep, got {dsaPts.Count} pts");
            foreach (var p in dsaPts)
            {
                double stepsExact = p.AttenuationDb / 0.25;
                Assert(Math.Abs(stepsExact - Math.Round(stepsExact)) < 1e-6,
                    $"B-P1-05 DSA sweep generated illegal fractional step {p.AttenuationDb} dB");
            }

            // B-P1-08: Multi-LO TX PhaseNoiseResult reports final RF carrier as JitterReferenceFrequencyMhz
            var txPn = Presets.DualConversionTx();
            var evTx = CascadeEngine.EvaluateChain(txPn);
            var pn1 = PhaseNoiseConfig.DefaultBroadbandLo(3200.0, 100.0, evTx.Summary.MdsDbm);
            var pn2 = PhaseNoiseConfig.DefaultBroadbandLo(6400.0, 100.0, evTx.Summary.MdsDbm);
            var pnRes = PhaseNoiseEngine.EvaluateForChain(txPn, evTx, [pn1, pn2]);
            AssertNear(pnRes.JitterReferenceFrequencyMhz, evTx.Summary.FinalFreqMhz, 1e-3,
                $"B-P1-08 multi-LO TX jitter reference must be RF_out ({evTx.Summary.FinalFreqMhz} MHz), got {pnRes.JitterReferenceFrequencyMhz}");

            // B-P1-10 & B-P1-11: Measured S2P spike between uniform grid points merges into Points & ultra-low S11 isn't floored at -99 dB
            var s2pLines = new[]
            {
                "# MHz S RI R 50",
                "2000 0.000001 0 1.0 0 0.001 0 0.000001 0",
                "10025 0.000001 0 0.1 0 0.001 0 0.000001 0",
                "18000 0.000001 0 1.0 0 0.001 0 0.000001 0"
            };
            var tsNotch = Touchstone2Port.Parse("notch.s2p", string.Join("\n", s2pLines));
            var spProj = Presets.BlankChain();
            spProj.Config.FollowS2pInCascade = true;
            spProj.Stages = [new Stage { Id = "u1", Name = "NotchAmp", Kind = StageKind.Amplifier, GainDb = 0.0, NfDb = 2.0, Oip3Dbm = 40.0, Op1dbDbm = 25.0 }];
            var spMap = new Dictionary<string, Touchstone2Port> { ["u1"] = tsNotch };
            var spRes = SParamEngine.SweepSParameters(spProj, CascadeEngine.EvaluateChain(spProj, spMap), spMap, null, 2000.0, 18000.0, 121, mergeMeasuredExtrema: true);
            Assert(spRes.Points.Any(p => Math.Abs(p.FreqMhz - 10025.0) < 1e-3 && p.S21Db < -18.0),
                "B-P1-10 measured 10025 MHz deep notch must be merged into SParamSweepResult.Points");
            Assert(spRes.WorstS11Db < -105.0, $"B-P1-11 ultra-low S11 (-120 dB) must not be floored at -99 dB, got {spRes.WorstS11Db:F2} dB");

            // B-P2-06: -130 dBm -> 1e-13 mW must format in scientific notation, not "0"
            double mwLow = RfUnits.FromDbm(-130.0, PowerPlotUnit.Mw);
            string fmtLow = RfUnits.FormatTooltipValue(mwLow, adaptive: true);
            Assert(fmtLow != "0" && fmtLow.Contains("e-13", StringComparison.OrdinalIgnoreCase),
                $"B-P2-06 -130 dBm in mW must not round to '0', got '{fmtLow}'");
        });

        RunTest("v121_vva_control_voltage_curve_eval_inverse_sweep_and_roundtrip", () =>
        {
            // 1. Positive-rail S-curve & negative-rail HMC346 curve forward/inverse consistency
            var pos = VvaCurveSpec.DefaultPositive5V();
            Assert(pos.IsMonotonic(), "DefaultPositive5V curve must be monotonic");
            double a25 = pos.EvaluateAttenDb(2.5);
            AssertNear(a25, 12.5, 1e-6, "Midpoint between (2V, 8.5dB) and (3V, 16.5dB) must be 12.5 dB");
            var (vBack, inRange) = pos.SolveVoltageWithRangeCheck(12.5);
            Assert(inRange && Math.Abs(vBack - 2.5) < 1e-6, $"Inverse lookup for 12.5 dB must return 2.5 V, got {vBack}");

            var neg = VvaCurveSpec.Hmc346Negative3V();
            Assert(neg.IsMonotonic(), "HMC346 negative-rail curve must be monotonic");
            var (vNeg, negInRange) = neg.SolveVoltageWithRangeCheck(6.0);
            Assert(negInRange && vNeg < -1.0 && vNeg > -1.5, $"HMC346 6 dB must solve between -1.5 and -1.0 V, got {vNeg}");
            AssertNear(neg.EvaluateAttenDb(vNeg), 6.0, 1e-4, "Roundtrip forward evaluation at solved negative Vctrl must match 6 dB");

            var (_, oorLow) = neg.SolveVoltageWithRangeCheck(0.5);
            Assert(!oorLow, "0.5 dB below minimum HMC346 IL (1.8 dB) must flag out-of-curve range");

            // 2. Text parser accepts multiline & compact syntax and rejects duplicates/invalid inputs
            Assert(VvaCurveSpec.TryParsePointsText("0, 2.0\n2.5, 14.0\n5, 30.0", out var parsed, out _, out _), "Valid multiline points must parse");
            Assert(parsed.Count == 3 && Math.Abs(parsed[1].VoltageV - 2.5) < 1e-6, "Parsed 3 sorted points");
            Assert(!VvaCurveSpec.TryParsePointsText("0, 2.0\n0, 4.0", out _, out _, out _), "Duplicate voltages must fail parsing");

            // 3. Cascade evaluation & AGC sweep populate VvaControlVoltageV and sweep curve's real attenuation span
            var proj = Presets.BlankChain();
            var vvaStage = new Stage
            {
                Id = "vva1", Name = "VVA", Kind = StageKind.Attenuator,
                AttenuatorType = AttenuatorType.Vva, VvaCurve = VvaCurveSpec.Hmc346Negative3V(),
                GainDb = -6.0, NfDb = 6.0, Oip3Dbm = 30.0, Op1dbDbm = 18.0
            };
            proj.Stages = [vvaStage];
            var ev = CascadeEngine.EvaluateChain(proj);
            Assert(ev.Stages[0].VvaControlVoltageV.HasValue && !ev.Stages[0].VvaOutOfCurveRange,
                "Evaluated VVA stage must report in-range VvaControlVoltageV");
            AssertNear(ev.Stages[0].VvaControlVoltageV!.Value, vNeg, 1e-2, "StageResult Vctrl must match curve inverse");

            var (_, _, agcPts) = CascadeEngine.SweepAttenuation(proj, 0, 35.0, 21, useDiscreteDsaSteps: true);
            Assert(agcPts.Count == 21, $"VVA AGC sweep must remain continuous (21 pts), got {agcPts.Count}");
            AssertNear(agcPts[0].AttenuationDb, 1.8, 1e-3, "VVA AGC sweep must start at curve minimum IL (1.8 dB)");
            AssertNear(agcPts[^1].AttenuationDb, 31.0, 1e-3, "VVA AGC sweep must end at curve max attenuation (31.0 dB)");
            Assert(agcPts.All(p => p.ControlVoltageV.HasValue), "Every VVA AGC sweep point must include solved ControlVoltageV");

            // 4. Project JSON round-trip preserves VvaCurve
            string json = System.Text.Json.JsonSerializer.Serialize(proj, ProjectStorage.JsonOptions);
            var reloaded = System.Text.Json.JsonSerializer.Deserialize<ChainProject>(json, ProjectStorage.JsonOptions)!;
            Assert(reloaded.Stages[0].VvaCurve != null && reloaded.Stages[0].VvaCurve!.Points.Count == 7,
                "Project JSON round-trip must preserve VvaCurve points");
        });
    }
}
