using System.IO;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class AuditRegressionTests
{
    public static void RunAll()
    {
        RunTest("agc_rejects_invalid_or_bypassed_explicit_target", () =>
        {
            var project = Presets.BlankChain();
            project.Stages.Add(Stage.DefaultForKind(StageKind.Attenuator, "off"));
            project.Stages.Add(Stage.DefaultForKind(StageKind.Attenuator, "on"));
            project.States[0].StageBypassOverrides["off"] = true;
            foreach (int index in new[] { 0, 1, 3 })
            {
                var result = CascadeEngine.SweepAttenuation(project, index, steps: 3);
                Assert(result.StageIndex == -1 && result.Points.Count == 0, $"Invalid AGC target {index} was swept");
            }
            Assert(CascadeEngine.SweepAttenuation(project, steps: 3).StageIndex == 2);
        });

        RunTest("p0_portable_s2p_relative_embedded_and_missing_warning", () =>
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), $"rfp_s2p_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            try
            {
                string s2pFile = Path.Combine(tmpDir, "measured_lna.s2p");
                string s2pText = """
                    # GHz S DB R 50
                    8.0  -15.0 0.0  22.5 0.0  -40.0 0.0  -15.0 0.0
                    10.0 -15.0 0.0  22.5 0.0  -40.0 0.0  -15.0 0.0
                    12.0 -15.0 0.0  22.5 0.0  -40.0 0.0  -15.0 0.0
                    """;
                File.WriteAllText(s2pFile, s2pText);

                string portable = ProjectStorage.ToPortableS2pPath(s2pFile, tmpDir);
                Assert(portable == "measured_lna.s2p", $"Expected relative path 'measured_lna.s2p', got '{portable}'");

                var proj = Presets.BlankChain();
                proj.Config.CenterFreqMhz = 10000.0;
                var lna = Stage.DefaultForKind(StageKind.Amplifier, "lna-1");
                lna.GainDb = 10.0;
                lna.S2pPath = portable;
                lna.S2pEmbeddedText = s2pText;
                var missingStage = Stage.DefaultForKind(StageKind.Filter, "flt-miss");
                missingStage.S2pPath = @"Z:\nonexistent_folder\missing_filter.s2p";
                proj.Stages = new List<Stage> { lna, missingStage };

                // 1. Live relative resolution from projectDir
                var (map1, emb1, warn1) = ProjectStorage.ResolveProjectS2pMap(proj, tmpDir);
                Assert(map1.ContainsKey(lna.Id) && emb1 == 0, "Should resolve live disk S2P relative to projectDir");
                Assert(warn1.Count == 1 && warn1[0].Contains("missing_filter.s2p"), "Missing S2P must report explicit warning");

                // 2. Delete external S2P file -> project must transparently recover from embedded Touchstone text
                File.Delete(s2pFile);
                var (map2, emb2, warn2) = ProjectStorage.ResolveProjectS2pMap(proj, tmpDir);
                Assert(map2.ContainsKey(lna.Id) && emb2 == 1, "Moved/shared project must fall back to embedded S2P cleanly");
                AssertNear(S2pPoint.ComplexDb(map2[lna.Id].SampleAt(10000.0).S21), 22.5, 1e-3, "Recovered embedded S21");
                Assert(warn2.Count == 1, "Only the truly unembedded missing S2P should warn");
            }
            finally
            {
                if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
            }
        });

        RunTest("p0_montecarlo_and_sweeps_honor_attached_s2p", () =>
        {
            string s2pText = """
                # GHz S DB R 50
                8.0  -15.0 0.0  24.0 0.0  -40.0 0.0  -15.0 0.0
                10.0 -15.0 0.0  24.0 0.0  -40.0 0.0  -15.0 0.0
                12.0 -15.0 0.0  24.0 0.0  -40.0 0.0  -15.0 0.0
                """;
            var ts = Touchstone2Port.Parse("lna24.s2p", s2pText);

            var proj = Presets.BlankChain();
            proj.Config.CenterFreqMhz = 10000.0;
            proj.Config.FollowS2pInCascade = true;
            var lna = Stage.DefaultForKind(StageKind.Amplifier, "lna-s2p");
            lna.GainDb = 12.0; // deliberately 12 dB lower than S2P's 24.0 dB
            lna.GainTolDb = 1.0;
            lna.NfDb = 2.0;
            lna.NfTolDb = 0.5;
            var dsa = Stage.DefaultForKind(StageKind.Attenuator, "dsa-1");
            dsa.GainDb = -3.0;
            dsa.NfDb = 3.0;
            dsa.GainTolDb = 0.5;
            proj.Stages = new List<Stage> { lna, dsa };

            var s2pMap = new Dictionary<string, Touchstone2Port> { [lna.Id] = ts };
            var mc = MonteCarloEngine.Run(proj, new MonteCarloConfig { Iterations = 400, Seed = 42 }, s2pMap);
            AssertNear(mc.Gain.Nominal, 21.0, 0.05, "MC nominal gain must use S2P (24 - 3 = 21 dB)");
            AssertNear(mc.Gain.WorstCaseHigh, 22.5, 0.05, "MC worst-case high gain must perturb around S2P (21 + 1.5)");
            AssertNear(mc.Gain.WorstCaseLow, 19.5, 0.05, "MC worst-case low gain must perturb around S2P (21 - 1.5)");
            Assert(mc.Gain.StdDev > 0.15, "MC S2P stage gain tolerance must produce non-zero spread");

            var pinPts = CascadeEngine.SweepInputPower(proj, -50.0, -30.0, 5, s2pMap);
            AssertNear(pinPts[0].PoutLinearDbm, -29.0, 0.05, "Pin sweep must use S2P gain (-50 + 21 = -29 dBm)");

            var (_, _, agcPts) = CascadeEngine.SweepAttenuation(proj, 1, 20.0, 5, s2pMap);
            AssertNear(agcPts[0].TotalGainDb, 24.0, 0.05, "AGC sweep at 0 dB atten must retain upstream S2P gain (24 dB)");
            AssertNear(agcPts[^1].TotalGainDb, 4.0, 0.05, "AGC sweep at 20 dB atten must yield 24 - 20 = 4 dB");
        });

        RunTest("p0_preselector_inband_image_gets_zero_fake_rejection", () =>
        {
            var proj = Presets.BlankChain();
            proj.Config.BandwidthMhz = 500;
            proj.Config.CenterFreqMhz = 10000.0;
            var sfb = Stage.DefaultForKind(StageKind.SwitchFilterBank, "sfb-1"); // CH3 covers 8000~12000 MHz, 52 dB OOB
            var mix = Stage.DefaultForKind(StageKind.Mixer, "mx-lowif");
            mix.Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 10100.0, TargetIfMhz = 100.0 }; // Image = 10200 MHz (IN-BAND!)
            proj.Stages = new List<Stage> { sfb, mix };

            var evIn = CascadeEngine.EvaluateChain(proj);
            var cfgIn = SpurAnalysisConfig.FromChainMixer(proj, evIn, 1)!;
            AssertNear(cfgIn.RfFilterRejectionDb, 0.0, 1e-6, "In-band image (10200 MHz inside 8-12 GHz CH3) must get 0 dB rejection");

            // Standalone BPF covering 8-12 GHz must also give 0 dB for 10200 MHz image, and 55 dB for 12400 MHz out-of-band image
            var bpf = Stage.DefaultForKind(StageKind.Filter, "bpf-1");
            bpf.FilterType = FilterType.BandPass;
            bpf.FilterPassbandStartMhz = 8000.0;
            bpf.FilterPassbandStopMhz = 12000.0;
            bpf.FilterRejectionDb = 55.0;
            proj.Stages = new List<Stage> { bpf, mix };

            var cfgBpfIn = SpurAnalysisConfig.FromChainMixer(proj, CascadeEngine.EvaluateChain(proj), 1)!;
            AssertNear(cfgBpfIn.RfFilterRejectionDb, 0.0, 1e-6, "Standalone BPF must give 0 dB rejection for in-band image");

            mix.Mixer.LoFreqMhz = 11200.0;
            mix.Mixer.TargetIfMhz = 1200.0; // Image = 12400 MHz (near 12 GHz passband edge -> smooth roll-off, NOT brick-wall 55 dB)
            var cfgBpfNear = SpurAnalysisConfig.FromChainMixer(proj, CascadeEngine.EvaluateChain(proj), 1)!;
            Assert(cfgBpfNear.RfFilterRejectionDb > 0.0 && cfgBpfNear.RfFilterRejectionDb < 20.0,
                $"Near-edge 12.4 GHz image past 8-12 GHz 5th-order BPF must roll off smoothly (<20 dB, not brick-wall 55 dB), got {cfgBpfNear.RfFilterRejectionDb:F3} dB");

            mix.Mixer.LoFreqMhz = 13600.0;
            mix.Mixer.TargetIfMhz = 3600.0; // Image = 17200 MHz (deep stopband -> full 55 dB rejection)
            var cfgBpfOut = SpurAnalysisConfig.FromChainMixer(proj, CascadeEngine.EvaluateChain(proj), 1)!;
            AssertNear(cfgBpfOut.RfFilterRejectionDb, 55.0, 1e-6, "Standalone BPF must credit 55 dB for deep out-of-band image");

            mix.Mixer.LoFreqMhz = 11200.0;
            mix.Mixer.TargetIfMhz = 1200.0;
            proj.Config.BandwidthMhz = 1000;
            var overlapping = SpurAnalysisConfig.FromChainMixer(proj, CascadeEngine.EvaluateChain(proj), 1)!;
            AssertNear(overlapping.RfFilterRejectionDb, 0, 1e-6, "11.9–12.9 GHz image overlaps the 12 GHz passband edge");
        });

        RunTest("p0_highpass_filter_cutoff_preserved_below_fc", () =>
        {
            var hpf = Stage.DefaultForKind(StageKind.Filter, "hpf-4g");
            hpf.FilterType = FilterType.HighPass;
            hpf.GainDb = -1.5;
            hpf.NfDb = 1.5;
            hpf.FilterPassbandStartMhz = 4000.0;
            hpf.FilterPassbandStopMhz = null; // Real HPF leaves upper stopband unbound
            hpf.FilterRejectionDb = 55.0;
            hpf.FilterOrder = 5;
            hpf.FilterApplyOutOfBandRejection = true;

            double deltaPass = SParamEngine.ComputeStageFilterDeltaDb(6000.0, hpf, 6000.0, 200.0);
            double deltaStop = SParamEngine.ComputeStageFilterDeltaDb(1500.0, hpf, 1500.0, 200.0);
            Assert(deltaPass > -0.5, $"HPF passband (6000 MHz >= 4000 MHz) should have near-0 delta, got {deltaPass:F2} dB");
            Assert(deltaStop <= -45.0, $"HPF stopband (1500 MHz << 4000 MHz) must attenuate deeply, got {deltaStop:F2} dB");

            // Also verify FilterBankChannel HighPass CoversFrequency does not swap Start/Stop when FreqStopMhz == 0
            var hpfCh = new FilterBankChannel { FilterType = FilterType.HighPass, FreqStartMhz = 4000.0, FreqStopMhz = 0.0 };
            Assert(!hpfCh.CoversFrequency(2000.0), "HPF channel (fc=4 GHz) must not cover 2 GHz");
            Assert(hpfCh.CoversFrequency(5000.0), "HPF channel (fc=4 GHz) must cover 5 GHz");
        });

        RunTest("p0_freqplan_sideband_inverted_mixer_and_stage0_upconvert", () =>
        {
            // Manual LO = 8800 MHz crossed below fIn = 10000 MHz even though nominal Mode = HighSideDown
            var invChain = new List<ActiveMixerNode>
            {
                new()
                {
                    StageIndex = 0, StageNumber = 1, StageName = "M1",
                    Mode = MixerMode.HighSideDown,
                    FreqInMhz = 10000.0, LoFreqMhz = 8800.0, FreqOutMhz = 1200.0,
                    LocalImageMhz = FreqPlanEngine.ComputeLocalImageMhz(10000.0, 8800.0, MixerMode.HighSideDown)
                },
                new()
                {
                    StageIndex = 1, StageNumber = 2, StageName = "M2",
                    Mode = MixerMode.HighSideDown,
                    FreqInMhz = 1200.0, LoFreqMhz = 1270.0, FreqOutMhz = 70.0,
                    LocalImageMhz = FreqPlanEngine.ComputeLocalImageMhz(1200.0, 1270.0, MixerMode.HighSideDown)
                }
            };
            var ana = FreqPlanEngine.Analyze(invChain, systemInputMhz: 10000.0, bandwidthMhz: 100.0);
            var prim = ana.Responses.First(r => r.Kind == CascadedResponseKind.PrimaryStageImage);
            AssertNear(prim.InputFreqMhz, 7600.0, 0.01, "Sideband-inverted image must be 7600 MHz");
            Assert(prim.SymbolicFormula == "LO1 − IF1", $"Formula must match physical low-side branch 'LO1 − IF1', got '{prim.SymbolicFormula}'");

            // Cascaded 2nd-stage primary image through physically low-side M1: 8800 + 1340 = 10140 MHz
            var cascPrim = ana.Responses.First(r => r.Kind == CascadedResponseKind.CascadedPrimaryImage);
            AssertNear(cascPrim.InputFreqMhz, 10140.0, 0.01, "Cascaded primary image via physical low-side M1 must be 10140 MHz");

            // Stage-0 UpConvert must report input-port upper image (fOut + LO1 = 8000 + 6000 = 14000 MHz)
            var upDown = new List<ActiveMixerNode>
            {
                new() { StageIndex = 0, StageNumber = 1, StageName = "M1", Mode = MixerMode.UpConvert, FreqInMhz = 2000.0, LoFreqMhz = 6000.0, FreqOutMhz = 8000.0, LocalImageMhz = 4000.0 },
                new() { StageIndex = 1, StageNumber = 2, StageName = "M2", Mode = MixerMode.HighSideDown, FreqInMhz = 8000.0, LoFreqMhz = 9200.0, FreqOutMhz = 1200.0, LocalImageMhz = 10400.0 }
            };
            var anaUp = FreqPlanEngine.Analyze(upDown, systemInputMhz: 2000.0, bandwidthMhz: 50.0);
            var upImg = anaUp.Responses.FirstOrDefault(r => r.Kind == CascadedResponseKind.PrimaryStageImage);
            Assert(upImg != null && Math.Abs(upImg.InputFreqMhz - 14000.0) < 0.01 && upImg.SymbolicFormula == "LO1 + RF1",
                $"UpConvert Stage-0 must emit input-port image 14000 MHz (LO1 + RF1), got {upImg?.InputFreqMhz} ({upImg?.SymbolicFormula})");
        });

        RunTest("p1_ieee_op1db_ip1db_1db_offset_and_midchain_limiter_sweep", () =>
        {
            // 1. Single-stage IEEE identity: IP1dB = OP1dB - G + 1.0, and at Pin = IP1dB, PoutComp == OP1dB (exact 1.0 dB compression)
            var p1 = Presets.BlankChain();
            p1.Config.EnableCompressionPropagation = true;
            var amp = p1.Stages[0];
            amp.GainDb = 20.0;
            amp.Op1dbDbm = 15.0;
            amp.Oip3Dbm = 28.0;
            p1.Config.InputPowerDbm = -4.0; // exact IP1dB = 15 - 20 + 1 = -4 dBm

            var ev1 = CascadeEngine.EvaluateChain(p1);
            AssertNear(ev1.Summary.TotalIp1dbDbm!.Value, -4.0, 1e-4, "Single-stage IP1dB = OP1dB - G + 1.0");
            AssertNear(ev1.Summary.TotalOp1dbDbm!.Value, 15.0, 1e-4, "Single-stage OP1dB must stay 15.0 dBm");
            AssertNear(ev1.Summary.OutputPowerDbm, 15.0, 0.01, "Compressed Pout at Pin=IP1dB must equal exact OP1dB (15.0 dBm)");
            AssertNear(ev1.Stages[0].BackoffToP1db!.Value, 0.0, 1e-4, "Backoff at Pin=IP1dB must be 0.0 dB");

            // 2. Mid-chain Limiter (LNA -> Limiter -> PA): upstream LNA must still compress before mid-chain limiter clamps
            var pMid = Presets.BlankChain();
            pMid.Config.EnableLimiterClamping = true;
            pMid.Stages = new List<Stage>
            {
                new() { Id = "lna", Group = "RF", Name = "LNA", PartNumber = "LNA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 2.0, Op1dbDbm = 12.0, Oip3Dbm = 25.0 },
                new() { Id = "lim", Group = "RF", Name = "LIM", PartNumber = "LIM", Kind = StageKind.Limiter, GainDb = -1.0, NfDb = 1.0, Op1dbDbm = 10.0 },
                new() { Id = "pa", Group = "IF", Name = "PA", PartNumber = "PA", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 4.0, Op1dbDbm = 30.0, Oip3Dbm = 42.0 }
            };
            var swMid = CascadeEngine.SweepInputPower(pMid, -30.0, 5.0, 8);
            // At Pin = -10 dBm -> LNA linear out = +10 dBm (below limiter clamp 11 dBm, LNA starts compressing slightly);
            // At Pin = +5 dBm -> LNA compresses deeply, limiter clamps at +10 dBm, PA amplifies to +25 dBm (linear would be +39 dBm)
            Assert(swMid[^1].PoutCompressedDbm <= 25.2 && swMid[^1].PoutCompressedDbm >= 23.0,
                $"Mid-chain limiter must clamp PA input to ~10 dBm -> Pout ~25 dBm, got {swMid[^1].PoutCompressedDbm:F2}");
            Assert(swMid[^1].Im3OutDbm.HasValue, "Mid-chain sweep must propagate upstream LNA IM3");
        });

        RunTest("p1_sweep_frequency_behavioral_tilt_and_dual_lo_reciprocal_mixing", () =>
        {
            // 1. SweepFrequency with includeBehavioralTilt=true honors Equalizer slope & Cable sqrt(f) skin-effect loss
            var pTilt = Presets.BlankChain();
            pTilt.Config.CenterFreqMhz = 10000.0;
            var eq = Stage.DefaultForKind(StageKind.Equalizer, "eq1");
            eq.GainDb = -3.0; eq.NfDb = 3.0; eq.EqualizerSlopeDb = 4.0;
            var cbl = Stage.DefaultForKind(StageKind.Cable, "cbl1");
            cbl.GainDb = -2.0; cbl.NfDb = 2.0;
            pTilt.Stages = new List<Stage> { eq };
            var swEq = CascadeEngine.SweepFrequency(pTilt, 2000.0, 18000.0, 9, null, true, includeBehavioralTilt: true);
            Assert(swEq[^1].TotalGainDb > swEq[0].TotalGainDb + 1.5,
                $"Positive-slope Equalizer must raise Gain from 2 GHz ({swEq[0].TotalGainDb:F2}) to 18 GHz ({swEq[^1].TotalGainDb:F2})");

            pTilt.Stages = new List<Stage> { cbl };
            var swCbl = CascadeEngine.SweepFrequency(pTilt, 2000.0, 18000.0, 9, null, true, includeBehavioralTilt: true);
            Assert(swCbl[^1].TotalGainDb < swCbl[0].TotalGainDb - 1.0,
                $"Cable sqrt(f) skin-effect must increase loss from 2 GHz ({swCbl[0].TotalGainDb:F2}) to 18 GHz ({swCbl[^1].TotalGainDb:F2})");

            // 2. Dual-LO reciprocal mixing must honor secondary.BlockerRejectionDb independently
            var lo1 = PhaseNoiseConfig.DefaultBroadbandLo(13600.0, 200.0, -85.0);
            lo1.BlockerPowerDbm = -20.0;
            lo1.BlockerRejectionDb = 0.0;
            var lo2Identical = lo1.Clone();
            var lo2Filtered = lo1.Clone();
            lo2Filtered.BlockerRejectionDb = 40.0; // Strong IF1 filter rejects blocker by 40 dB before LO2!

            var rSingle = PhaseNoiseEngine.Evaluate(lo1);
            var rEqual = PhaseNoiseEngine.EvaluateCombined(lo1, lo2Identical);
            var rFiltered = PhaseNoiseEngine.EvaluateCombined(lo1, lo2Filtered);
            AssertNear(rEqual.ReciprocalNoiseDbm - rSingle.ReciprocalNoiseDbm, 3.0103, 0.05, "Identical dual-LO RM adds +3.01 dB");
            AssertNear(rFiltered.ReciprocalNoiseDbm, rSingle.ReciprocalNoiseDbm, 0.05, "40 dB filtered secondary LO must not add +3 dB RM penalty");
        });

        RunTest("p1_project_schema_v2_analysis_settings_and_callouts_roundtrip", () =>
        {
            string tmp = Path.Combine(Path.GetTempPath(), $"rfp_v2_test_{Guid.NewGuid():N}.rfp.json");
            try
            {
                var p = Presets.DualConversion20StageRx();
                p.SchemaVersion = ChainProject.CurrentSchemaVersion;
                p.AnalysisSettings = new ProjectAnalysisSettings
                {
                    SelectedMixerListIdx = 1,
                    SpurMaxOrder = 5,
                    WhatIfThresholdDbc = -75.0,
                    WhatIfManualZoom = true,
                    WhatIfScanStartMhz = 100.0,
                    WhatIfScanStopMhz = 2400.0,
                    PinSweepStartDbm = -70.0,
                    PinSweepStopDbm = 5.0,
                    FreqSweepStartMhz = 4000.0,
                    FreqSweepStopMhz = 14000.0,
                    AgcMaxAttenDb = 31.5,
                    SParamSegmentIdx = 1,
                    SParamSweepStartMhz = 2000.0,
                    SParamSweepStopMhz = 5000.0,
                    PnLoMode = "CombinedDual",
                    PnSelectedLoIdx = 1,
                    PinnedCallouts = new List<PinnedCalloutRecord>
                    {
                        new()
                        {
                            ChartKey = "freq_spur",
                            ChartMode = "SpurSpectrum",
                            NormX = 0.42,
                            NormY = 0.65,
                            HasDataCoords = true,
                            DataX = 3600.0,
                            DataY = -72.5,
                            OffsetX = 24.0,
                            OffsetY = -48.0,
                            Lines = new List<PinnedCalloutLine> { new() { Text = "2·fRF - 2·fLO", ColorHex = "#FFDC2626" } }
                        }
                    }
                };
                ProjectStorage.SaveProject(tmp, p);
                var loaded = ProjectStorage.LoadProject(tmp);
                Assert(loaded.SchemaVersion == 2, "SchemaVersion must round-trip as 2");
                Assert(loaded.AnalysisSettings != null, "AnalysisSettings must persist");
                Assert(loaded.AnalysisSettings!.SpurMaxOrder == 5 && Math.Abs(loaded.AnalysisSettings.WhatIfThresholdDbc - (-75.0)) < 1e-6);
                Assert(loaded.AnalysisSettings.PnLoMode == "CombinedDual" && loaded.AnalysisSettings.SParamSegmentIdx == 1);
                Assert(loaded.AnalysisSettings.PinnedCallouts.Count == 1 && loaded.AnalysisSettings.PinnedCallouts[0].Lines[0].Text == "2·fRF - 2·fLO");
                Assert(loaded.AnalysisSettings.EnableCascadedImages == false, "EnableCascadedImages must default to false");

                p.AnalysisSettings.EnableCascadedImages = true;
                ProjectStorage.SaveProject(tmp, p);
                var loadedOn = ProjectStorage.LoadProject(tmp);
                Assert(loadedOn.AnalysisSettings?.EnableCascadedImages == true, "EnableCascadedImages=true must round-trip");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        });

        RunTest("freqplan_optional_cascaded_images_3stage_toggle", () =>
        {
            // 3-stage high-side downconversion matching 10 GHz -> 22 GHz -> 1.8 GHz -> 70 MHz (LO1=32, LO2=20.2, LO3=1.87 GHz)
            var threeMixers = new List<ActiveMixerNode>
            {
                new() { StageIndex = 5, StageNumber = 6, StageName = "M1", Mode = MixerMode.HighSideDown, FreqInMhz = 10000, LoFreqMhz = 32000, FreqOutMhz = 22000, LocalImageMhz = 54000 },
                new() { StageIndex = 8, StageNumber = 9, StageName = "M2", Mode = MixerMode.LowSideDown, FreqInMhz = 22000, LoFreqMhz = 20200, FreqOutMhz = 1800, LocalImageMhz = 18400 },
                new() { StageIndex = 9, StageNumber = 10, StageName = "M3", Mode = MixerMode.HighSideDown, FreqInMhz = 1800, LoFreqMhz = 1870, FreqOutMhz = 70, LocalImageMhz = 1940 }
            };

            // Default OFF (local-only): only the 3 local stage images, no multi-stage cascaded or direct feedthrough entries
            var localOnly = FreqPlanEngine.Analyze(threeMixers, systemInputMhz: 10000.0, bandwidthMhz: 50.0, includeCascaded: false);
            Assert(localOnly.Responses.Count == 3, $"Local-only 3-stage must emit exactly 3 stage images, got {localOnly.Responses.Count}");
            Assert(localOnly.Responses.All(r => r.Kind == CascadedResponseKind.PrimaryStageImage), "Local-only must only emit PrimaryStageImage");
            AssertNear(localOnly.Responses[0].InputFreqMhz, 54000.0, 0.01);
            AssertNear(localOnly.Responses[1].InputFreqMhz, 18400.0, 0.01);
            AssertNear(localOnly.Responses[2].InputFreqMhz, 1940.0, 0.01);

            // Opt-in ON (full cascaded): includes 3-stage back-propagated images (e.g. LO1 - LO2 - LO3 - IF3 = 9860 MHz)
            var full = FreqPlanEngine.Analyze(threeMixers, systemInputMhz: 10000.0, bandwidthMhz: 50.0, includeCascaded: true);
            Assert(full.Responses.Count > 6, $"Full 3-stage cascaded analysis should include cascaded + feedthrough entries, got {full.Responses.Count}");
            var thirdImg = full.Responses.FirstOrDefault(r => Math.Abs(r.InputFreqMhz - 9860.0) < 0.1);
            Assert(thirdImg != null && thirdImg.SymbolicFormula == "LO1 − LO2 − LO3 − IF3",
                $"Expected 3-stage image 9860 MHz (LO1 − LO2 − LO3 − IF3), got {thirdImg?.InputFreqMhz} ({thirdImg?.SymbolicFormula})");
        });

        RunTest("sparam_smith_complex_and_phase_fields_consistent", () =>
        {
            var proj = Presets.DualConversion20StageRx();
            var eval = CascadeEngine.EvaluateChain(proj);
            var segs = SParamEngine.DetectSegments(proj, eval);
            Assert(segs.Count > 0, "Expected at least one S-param segment");
            var res = SParamEngine.SweepSParameters(proj, eval, new Dictionary<string, Touchstone2Port>(), segs[0], 8000, 12000, 21);
            Assert(res.Points.Count == 21, "Expected 21 sweep points");
            foreach (var p in res.Points)
            {
                double mag11 = Math.Sqrt(p.S11Re * p.S11Re + p.S11Im * p.S11Im);
                double mag22 = Math.Sqrt(p.S22Re * p.S22Re + p.S22Im * p.S22Im);
                Assert(mag11 < 1.0 && mag22 < 1.0, $"Passive/stable reflection |Gamma| must stay inside unit circle, got {mag11:F3}/{mag22:F3}");
                Assert(double.IsFinite(p.S12Db) && double.IsFinite(p.S11PhaseDeg) && double.IsFinite(p.PhaseDeg), "S12/Phase fields must be finite");
            }
        });

        RunTest("phase_noise_ssb_dsb_and_monte_carlo_cdf_seed", () =>
        {
            var pnCfg = new PhaseNoiseConfig { CarrierFreqMhz = 10000.0, Profile = PhaseNoiseConfig.PresetBroadbandFracNPll() };
            var pnRes = PhaseNoiseEngine.Evaluate(pnCfg);
            AssertNear(pnRes.IntegratedDbc - pnRes.IntegratedSsbDbc, 3.0103, 0.002);

            var proj = Presets.DualConversion20StageRx();
            var mcCfg = new MonteCarloConfig { Iterations = 400, Seed = 424242, TargetMinGainDb = 15.0, TargetMaxNfDb = 6.5 };
            var r1 = MonteCarloEngine.Run(proj, mcCfg);
            var r2 = MonteCarloEngine.Run(proj, mcCfg);
            AssertNear(r1.Gain.Mean, r2.Gain.Mean, 1e-9);
            AssertNear(r1.Gain.P50, r2.Gain.P50, 1e-9);
            Assert(r1.Gain.CdfPoints.Count == 51, $"Expected 51 CDF points, got {r1.Gain.CdfPoints.Count}");
            Assert(r1.Gain.CdfPoints[0].Pct == 0.0 && r1.Gain.CdfPoints[^1].Pct == 100.0, "CDF must span 0..100%");
            for (int i = 1; i < r1.Gain.CdfPoints.Count; i++)
                Assert(r1.Gain.CdfPoints[i].Value >= r1.Gain.CdfPoints[i - 1].Value - 1e-12, "CDF X values must be monotonically non-decreasing");
        });

        RunTest("curated_3_presets_dual_conversion_and_spur_spec_roundtrip", () =>
        {
            var rx2 = Presets.DualConversion20StageRx();
            var rxEval = CascadeEngine.EvaluateChain(rx2);
            Assert(rx2.Stages.Count(s => s.Mixer != null) == 2, "DualConversion20StageRx must have 2 mixers");
            AssertNear(rxEval.Summary.FinalFreqMhz, 400.0, 0.5);

            var tx2 = Presets.DualConversionTx();
            var txEval = CascadeEngine.EvaluateChain(tx2);
            Assert(tx2.Config.Direction == ChainDirection.Transmit, "DualConversionTx must be TX");
            Assert(tx2.Stages.Count(s => s.Mixer != null) == 2, "DualConversionTx must have 2 mixers");
            AssertNear(txEval.Summary.FinalFreqMhz, 10000.0, 1.0);

            var lnaFe = Presets.LimiterLnaFrontEnd();
            var lnaEval = CascadeEngine.EvaluateChain(lnaFe);
            Assert(lnaFe.Stages.Any(s => s.Kind == StageKind.Limiter) && lnaFe.Stages.Any(s => s.Kind == StageKind.Amplifier),
                "LimiterLnaFrontEnd must contain Limiter + LNA");
            Assert(lnaFe.Stages.All(s => s.Mixer == null), "LimiterLnaFrontEnd must be direct RF front-end with 0 mixers");
            Assert(lnaEval.Summary.TotalGainDb > 20.0 && lnaEval.Summary.TotalNfDb < 5.0,
                $"Expected high-gain low-NF front-end, got G={lnaEval.Summary.TotalGainDb:F1} NF={lnaEval.Summary.TotalNfDb:F2}");

            // TargetMaxSpurDbc round-trip via JSON serialization & Clone()
            tx2.Config.TargetMaxSpurDbc = -72.5;
            var cloned = tx2.Clone();
            AssertNear(cloned.Config.TargetMaxSpurDbc ?? 0, -72.5, 1e-6);
            string json = System.Text.Json.JsonSerializer.Serialize(tx2);
            var restored = System.Text.Json.JsonSerializer.Deserialize<ChainProject>(json);
            Assert(restored != null && Math.Abs((restored.Config.TargetMaxSpurDbc ?? 0) - (-72.5)) < 1e-6,
                $"TargetMaxSpurDbc must round-trip cleanly, got {restored?.Config.TargetMaxSpurDbc}");
        });

        RunTest("unified_spur_spec_compliance_and_mixerless_handling", () =>
        {
            // 1. Active mixer chain evaluates TargetMaxSpurDbc cleanly (strict vs relaxed limits & clean-band pass)
            var rx2 = Presets.DualConversion20StageRx();
            var rxEval = CascadeEngine.EvaluateChain(rx2);
            var (hasMix, worst) = CascadeEngine.ComputeWorstChainSpurDbc(rx2, rxEval, 7);
            Assert(hasMix, "DualConversion20StageRx must report active mixers");

            rx2.Config.TargetMaxSpurDbc = -10.0; // Very relaxed threshold -> PASS
            var checksPass = CascadeEngine.EvaluateSpecCompliance(rx2, rxEval);
            var spurPass = checksPass.FirstOrDefault(c => c.Name.Contains("杂散"));
            Assert(spurPass != null && spurPass.Passed, "Relaxed TargetMaxSpurDbc (-10 dBc) must PASS");

            rx2.Config.TargetMaxSpurDbc = -65.0;
            var checksClean = CascadeEngine.EvaluateSpecCompliance(rx2, rxEval, measuredWorstSpurDbc: null, spurEvaluated: true);
            var spurClean = checksClean.FirstOrDefault(c => c.Name.Contains("杂散"));
            Assert(spurClean != null && spurClean.Passed && spurClean.ActualText.Contains("无带内"),
                $"Clean mixer with 0 in-band spurs must PASS, got {spurClean?.ActualText}");

            var checksFail = CascadeEngine.EvaluateSpecCompliance(rx2, rxEval, measuredWorstSpurDbc: -52.0, spurEvaluated: true);
            var spurFail = checksFail.FirstOrDefault(c => c.Name.Contains("杂散"));
            Assert(spurFail != null && !spurFail.Passed && spurFail.MarginText.Contains("-13.0"),
                $"Worst spur -52 dBc vs -65 dBc spec must FAIL with -13.0 dB margin, got {spurFail?.MarginText}");

            // 2. Mixerless front-end chain omits mixer spur check (no false failure)
            var lnaFe = Presets.LimiterLnaFrontEnd();
            lnaFe.Config.TargetMaxSpurDbc = -65.0;
            var lnaEval = CascadeEngine.EvaluateChain(lnaFe);
            var lnaChecks = CascadeEngine.EvaluateSpecCompliance(lnaFe, lnaEval);
            Assert(!lnaChecks.Any(c => c.Name.Contains("杂散")),
                "Mixerless chain must not emit a mixer spur compliance row");
        });
    }
}
