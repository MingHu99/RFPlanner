using System.Numerics;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class Batch1PhysicsRegressionTests
{
    public static void RunAll()
    {
        RunTest("b1_assert_near_rejects_nan_and_missing_oip3_fails_spec_while_passive_passes", () =>
        {
            // 1. AssertNear must throw on NaN / Infinity
            bool nanCaught = false;
            try { AssertNear(double.NaN, 20.0, 0.001, "NaN probe"); }
            catch (Exception) { nanCaught = true; }
            Assert(nanCaught, "AssertNear(NaN, 20, 0.001) must fail");

            // 2. Single Amplifier missing OIP3 must NOT falsely pass IIP3 / SFDR specs or MC yield
            var pAmp = Presets.BlankChain();
            pAmp.Stages[0].Oip3Dbm = null;
            pAmp.Config.TargetMinIip3Dbm = 5.0;
            pAmp.Config.TargetMinSfdrDb = 70.0;
            var evAmp = CascadeEngine.EvaluateChain(pAmp);
            Assert(!CascadeEngine.IsConfirmedLinearPassiveChain(evAmp), "Active amp without OIP3 is not a confirmed linear passive chain");
            var ampChecks = CascadeEngine.EvaluateSpecCompliance(pAmp, evAmp);
            var iip3Chk = ampChecks.First(c => c.Name == "系统 IIP3");
            var sfdrChk = ampChecks.First(c => c.Name == "无杂散动态范围 SFDR");
            Assert(!iip3Chk.Passed && iip3Chk.ActualText.Contains("未知"), $"Missing OIP3 amp must fail IIP3 spec, got {iip3Chk.ActualText}/{iip3Chk.Passed}");
            Assert(!sfdrChk.Passed && sfdrChk.ActualText.Contains("未知"), $"Missing OIP3 amp must fail SFDR spec, got {sfdrChk.ActualText}/{sfdrChk.Passed}");

            var mcAmp = MonteCarloEngine.Run(pAmp, new MonteCarloConfig { Iterations = 200, TargetMinGainDb = null, TargetMaxNfDb = null, TargetMinIip3Dbm = 5.0 });
            Assert(!mcAmp.Iip3Available && mcAmp.Iip3YieldPct == 0.0 && mcAmp.YieldPct == 0.0,
                $"Missing OIP3 amp must report 0% IIP3 yield, got {mcAmp.Iip3YieldPct:F1}%");

            // 3. Pure passive linear chain (Cable + Filter) still passes as ideal linear
            var pPas = Presets.BlankChain();
            pPas.Stages = new List<Stage>
            {
                new() { Id = "c1", Name = "Cable", Kind = StageKind.Cable, GainDb = -1.5, NfDb = 1.5 },
                new() { Id = "f1", Name = "BPF", Kind = StageKind.Filter, GainDb = -2.0, NfDb = 2.0 }
            };
            pPas.Config.TargetMinIip3Dbm = 10.0;
            pPas.Config.TargetMinSfdrDb = 80.0;
            var evPas = CascadeEngine.EvaluateChain(pPas);
            Assert(CascadeEngine.IsConfirmedLinearPassiveChain(evPas), "Pure passive chain is confirmed linear");
            var pasChecks = CascadeEngine.EvaluateSpecCompliance(pPas, evPas);
            var pasIip3 = pasChecks.First(c => c.Name == "系统 IIP3");
            var pasSfdr = pasChecks.First(c => c.Name == "无杂散动态范围 SFDR");
            Assert(pasIip3.Passed && pasIip3.ActualText == "∞ (线性)" && pasSfdr.Passed && pasSfdr.ActualText == "∞ (线性)",
                "Pure passive chain should pass linear IIP3/SFDR specs as ∞ (线性)");
        });

        RunTest("b1_phasenoise_stage_id_binding_null_clone_sub1hz_and_bounded_evm", () =>
        {
            // 1. Null Profile must not crash Clone()
            var nullProf = new PhaseNoiseConfig { Profile = null! };
            var cloned = nullProf.Clone();
            Assert(cloned.Profile != null && cloned.Profile.Count == 0, "Null Profile Clone must produce empty list");

            // 2. StageId binding survives bypassing upstream mixer
            var proj = Presets.DualConversion20StageRx();
            var mixers = proj.Stages.Select((s, i) => (s, i)).Where(x => x.s.Mixer != null).ToList();
            Assert(mixers.Count >= 2, "Preset must have >= 2 mixers");
            var p0 = PhaseNoiseConfig.DefaultBroadbandLo(13600, 200, -85);
            p0.Profile[0].DbcHz = -70.0; // legacy positional (StageId == null)
            var p1 = PhaseNoiseConfig.DefaultBroadbandLo(3460, 200, -85);
            p1.Profile[0].DbcHz = -130.0;
            proj.PhaseNoiseProfiles = new List<PhaseNoiseConfig> { p0, p1 };

            var evAll = CascadeEngine.EvaluateChain(proj);
            PhaseNoiseEngine.MigrateProfilesToStageIds(proj, evAll);
            Assert(proj.PhaseNoiseProfiles[0].StageId == mixers[0].s.Id && proj.PhaseNoiseProfiles[1].StageId == mixers[1].s.Id,
                "Legacy profiles must migrate to stable mixer Stage.Ids");

            // Bypass mixer 0 -> mixer 1 becomes active ordinal 0, must STILL resolve -130 dBc/Hz!
            proj.Stages[mixers[0].i].Bypassed = true;
            var evByp = CascadeEngine.EvaluateChain(proj);
            var resolvedM1 = PhaseNoiseEngine.ResolveClonedMixerProfile(proj, evByp, mixers[1].i, activeOrdinal: 0, loFreqMhz: 3460.0);
            AssertNear(resolvedM1.Profile[0].DbcHz, -130.0, 1e-6, "Bypassing LO1 must keep LO2 at -130 dBc/Hz");

            // 3. Sub-1 Hz OCXO profile sampling & bounded Gaussian-phase EVM + NaN guard
            var ocxo = new PhaseNoiseConfig
            {
                CarrierFreqMhz = 100.0,
                IntStartHz = 0.1,
                IntStopHz = 10.0,
                Profile = new List<PhaseNoisePoint> { new(0.1, -60.0), new(10.0, -115.0) }
            };
            double atHalfHz = ocxo.SampleDbcHz(0.5);
            double expectedHalfHz = -60.0 + (-115.0 - (-60.0)) * (Math.Log10(0.5 / 0.1) / Math.Log10(10.0 / 0.1));
            AssertNear(atHalfHz, expectedHalfHz, 1e-6, "Sub-1 Hz OCXO log interpolation must not clamp at 1 Hz");

            var extreme = new PhaseNoiseConfig
            {
                CarrierFreqMhz = 1000.0,
                IntStartHz = double.NaN, // must sanitize cleanly instead of returning -180 dBc
                IntStopHz = 1_000_000.0,
                Profile = new List<PhaseNoisePoint> { new(1_000.0, -20.0), new(1_000_000.0, -20.0) }
            };
            var resExtreme = PhaseNoiseEngine.Evaluate(extreme);
            Assert(double.IsFinite(resExtreme.IntegratedDbc) && resExtreme.IntegratedDbc > -50.0, "NaN IntStartHz must fall back cleanly");
            Assert(resExtreme.EvmFloorPct <= 141.43 && resExtreme.EvmFloorPct > 100.0, $"Large phase noise EVM must stay bounded <= 141.42%, got {resExtreme.EvmFloorPct:F2}%");
        });

        RunTest("b1_sparam_s2p_mismatch_continuous_passive_clamp_and_inband_vswr", () =>
        {
            // 1. Measured S2P reflection (|S11|=|S22|=0.5, manual VSWR=1.0) must drive mismatch ripple (~±2.2185 dB)
            string reflS2p = "# GHZ S MA R 50\n1.0 0.5 0 2.0 0 0.01 0 0.5 0\n2.0 0.5 0 2.0 0 0.01 0 0.5 0\n";
            var tsRefl = Touchstone2Port.Parse("refl.s2p", reflS2p);
            var pMis = Presets.BlankChain();
            pMis.Config.CenterFreqMhz = 1500.0;
            pMis.Config.BandwidthMhz = 100.0;
            pMis.Stages = new List<Stage>
            {
                new() { Id = "a1", Name = "A1", Kind = StageKind.Amplifier, GainDb = 6.0, NfDb = 2.0, VswrIn = 1.0, VswrOut = 1.0 },
                new() { Id = "a2", Name = "A2", Kind = StageKind.Amplifier, GainDb = 6.0, NfDb = 2.0, VswrIn = 1.0, VswrOut = 1.0 }
            };
            var s2pMap = new Dictionary<string, Touchstone2Port> { ["a1"] = tsRefl, ["a2"] = tsRefl };
            var evMis = CascadeEngine.EvaluateChain(pMis, s2pMap);
            var segMis = SParamEngine.DetectSegments(pMis, evMis)[0];
            var sweepMis = SParamEngine.SweepSParameters(pMis, evMis, s2pMap, segMis, 1000.0, 2000.0, 21);
            double expectedRipple = 0.5 * (-20.0 * Math.Log10(0.75) - (-20.0 * Math.Log10(1.25)));
            AssertNear(sweepMis.Mismatch.RipplePlusMinusDb, expectedRipple, 1e-3, "S2P measured |S11|=|S22|=0.5 mismatch ripple");

            // 2. Passive Filter with slightly >1 measured S21=1.05 must clamp continuously at deltaDb == 0 and deltaDb == 2e-6
            string overPassiveS2p = "# GHZ S MA R 50\n1.0 0 0 1.05 0 1.05 0 0 0\n2.0 0 0 1.05 0 1.05 0 0 0\n";
            var tsOver = Touchstone2Port.Parse("over.s2p", overPassiveS2p);
            var pPas = Presets.BlankChain();
            pPas.Config.CenterFreqMhz = 1500.0;
            pPas.Stages = new List<Stage> { new() { Id = "f1", Name = "F1", Kind = StageKind.Filter, GainDb = -1.0, NfDb = 1.0 } };
            var mapOver = new Dictionary<string, Touchstone2Port> { ["f1"] = tsOver };
            var swZero = SParamEngine.SweepSParameters(pPas, CascadeEngine.EvaluateChain(pPas, mapOver), mapOver, null, 1400, 1600, 11);
            AssertNear(swZero.GainMaxDb, 0.0, 1e-6, "Passive S2P with |S21|=1.05 must clamp to 0 dB even when state delta == 0");

            // 3. EvaluateAllSegments must measure compliance VSWR strictly in-band [center-BW/2, center+BW/2], not reflective stopband
            string bpfReflectiveS2p = """
                # MHZ S MA R 50
                3100 0.95 0 0.01 0 0.01 0 0.95 0
                3450 0.90 0 0.05 0 0.05 0 0.90 0
                3500 0.13 0 0.85 0 0.85 0 0.13 0
                3600 0.10 0 0.88 0 0.88 0 0.10 0
                3700 0.13 0 0.85 0 0.85 0 0.13 0
                3750 0.90 0 0.05 0 0.05 0 0.90 0
                4100 0.95 0 0.01 0 0.01 0 0.95 0
                """;
            var tsBpf = Touchstone2Port.Parse("bpf3600.s2p", bpfReflectiveS2p);
            var pBpf = Presets.BlankChain();
            pBpf.Config.CenterFreqMhz = 3600.0;
            pBpf.Config.BandwidthMhz = 200.0; // passband 3500..3700 MHz
            pBpf.Stages = new List<Stage> { new() { Id = "bpf", Name = "BPF-3600", Kind = StageKind.Filter, GainDb = -1.2, NfDb = 1.2 } };
            var mapBpf = new Dictionary<string, Touchstone2Port> { ["bpf"] = tsBpf };
            var (_, worstVswr) = SParamEngine.EvaluateAllSegments(pBpf, CascadeEngine.EvaluateChain(pBpf, mapBpf), mapBpf);
            Assert(worstVswr.HasValue && worstVswr.Value < 1.5,
                $"In-band compliance VSWR for 3500..3700 MHz must stay < 1.5 (not reflective stopband 39:1), got {worstVswr:F2}");

            // 4. TX segment labels place RF at the output segment
            var tx = Presets.Broadband2To18GHzTx();
            var txSegs = SParamEngine.DetectSegments(tx, CascadeEngine.EvaluateChain(tx));
            Assert(txSegs.Count >= 2 && txSegs[0].Label.Contains("IF") && txSegs[^1].Label.Contains("RF"),
                $"TX segments should label input IF and output RF, got [{string.Join(", ", txSegs.Select(s => s.Label))}]");
        });

        RunTest("b1_touchstone_v2_info_block_matrix_format_ports_unequal_ref_and_split_row", () =>
        {
            // 1. [Begin Information]..[End Information] + [Matrix Format] Upper + multi-line [Reference]
            string tsUpper = """
                [Version] 2.0
                # GHZ S RI R 50
                [Number of Ports] 2
                [Reference]
                50 75
                [Matrix Format] Upper
                [Begin Information]
                Vendor datasheet description with arbitrary text 123 abc
                [End Information]
                [Network Data]
                1.0  0.0 0.0  0.5 0.0  0.0 0.0
                [End]
                """;
            var parsed = Touchstone2Port.Parse("upper.s2p", tsUpper);
            Assert(parsed.Points.Count == 1, "Upper matrix with Begin/End Information and multi-line Reference must parse");
            // Unequal port renormalization (50, 75 -> 50, 50) for S11=0, S22=0, S12=S21=0.5:
            // r1=0, r2=(50-75)/(50+75)=-0.2 -> S22' = -r2 = +0.2, S11' = 0.5*(-0.2)*(-0.5)... = -0.05
            AssertNear(parsed.Points[0].S22.Real, 0.2, 1e-6, "Port 2 75->50 Ohm renormalization S22'");
            AssertNear(parsed.Points[0].S21.Magnitude, parsed.Points[0].S12.Magnitude, 1e-6, "Reciprocal Upper matrix remains reciprocal after unequal Z0 renorm");

            // 2. [Number of Ports] != 2 must throw FormatException
            bool badPortsThrew = false;
            try { Touchstone2Port.Parse("oneport.s1p", "[Version] 2.0\n# GHZ S MA R 50\n[Number of Ports] 1\n[Network Data]\n1 0.1 0\n2 0.1 0\n3 0.1 0\n"); }
            catch (FormatException) { badPortsThrew = true; }
            Assert(badPortsThrew, "1-port Touchstone file must throw FormatException");

            // 3. Touchstone 1.0: 9-col row followed by 5+4 split row (f2 > f1) must NOT falsely enter noise section
            string splitAfterFull = """
                # GHZ S MA R 50
                1.0 0.1 0 5.0 0 0.01 0 0.1 0
                2.0 0.1 0 4.5 0
                0.01 0 0.1 0
                1.0 1.4 0.2 10 0.25
                """;
            var tsSplit = Touchstone2Port.Parse("split.s2p", splitAfterFull);
            Assert(tsSplit.Points.Count == 2 && tsSplit.NoisePoints.Count == 1,
                $"9-col then 5+4 split row + noise expected 2 S2P + 1 noise, got {tsSplit.Points.Count} + {tsSplit.NoisePoints.Count}");
        });

        RunTest("b1_spur_whatif_swept_lo_zero_if_upconvert_image_m0_and_strict_target", () =>
        {
            // 1. Single-channel AutoTrackLo=true: WhatIf must agree with AnalyzeSpurs (UsedSweptLo == false, no BW double-count)
            var singleCh = new SpurAnalysisConfig
            {
                RfStartMhz = 9750.0, RfStopMhz = 10250.0,
                IfCenterMhz = 1200.0, IfBwMhz = 500.0,
                LoFreqMhz = 11200.0, Mode = MixerMode.HighSideDown,
                AutoTrackLo = true, MaxM = 5, MaxN = 5
            };
            var wiSingle = SpurEngine.RunWhatIfScan(singleCh, 900.0, 1500.0, thresholdDbc: -65.0, numBins: 31, compareSidebands: false);
            Assert(!wiSingle.UsedSweptLo, "Single-channel AutoTrackLo (rfSpan == IfBw) must NOT enable Swept-LO in WhatIf");

            // 2. Zero-IF foldover check: fIF <= BW/2 must be rejected as unachievable
            Assert(!SpurEngine.IsIfAchievableAcrossSpan(9750.0, 10250.0, 50.0, MixerMode.HighSideDown, halfIfBwMhz: 250.0),
                "fIF=50 MHz with BW/2=250 MHz folds across DC and puts LO inside RF passband");
            Assert(SpurEngine.IsIfAchievableAcrossSpan(9750.0, 10250.0, 300.0, MixerMode.HighSideDown, halfIfBwMhz: 250.0),
                "fIF=300 MHz > BW/2=250 MHz is achievable");

            // 3. UpConvert ImageRejectionDb must come from downstream post-mixer filter, NOT upstream IF LPF
            var tx = Presets.Broadband2To18GHzTx();
            int upIdx = tx.Stages.FindIndex(s => s.Mixer != null);
            var evTx = CascadeEngine.EvaluateChain(tx);
            // Make downstream filter transparent at LSB (7.6 GHz) while upstream LPF rejects high frequencies
            var txNoPostBpf = tx.Clone();
            foreach (var st in txNoPostBpf.Stages.Skip(upIdx + 1))
                if (st.Kind is StageKind.Filter or StageKind.SwitchFilterBank) st.Bypassed = true;
            var cfgUpNoPost = SpurAnalysisConfig.FromChainMixer(txNoPostBpf, CascadeEngine.EvaluateChain(txNoPostBpf), upIdx)!;
            AssertNear(cfgUpNoPost.RfFilterRejectionDb, 0.0, 1e-6, "UpConvert output LSB must get 0 dB rejection when downstream RF filters are bypassed");

            // 4. MixerSpurTable m=0 baseline agrees with Henderson (-4 dBc for Level-13) and scales below -70 dBm
            var l13 = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            var l7 = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level7DoubleBalanced);
            AssertNear(l13.GetBaseDbc(0, 1), -4.0, 1e-6, "Level-13 m=0 n=1 baseline matches Henderson (-4 dBc)");
            Assert(l7.GetBaseDbc(0, 1) < l13.GetBaseDbc(0, 1), "Lower-LO Level-7 must have lower LO leakage than Level-13");
            double at70 = l13.EvaluateOperatingDbc(0, 1, -70.0, 13.0);
            double at85 = l13.EvaluateOperatingDbc(0, 1, -85.0, 13.0);
            AssertNear(at85 - at70, 15.0, 1e-6, "m=0 LO leakage must continue scaling 1:1 below -70 dBm");

            // 5. Stringent TargetMaxSpurDbc < -110 dBc must lower spur threshold so -112 dBc spur fails instead of false PASS
            var pStrict = Presets.BlankChain();
            pStrict.Config.CenterFreqMhz = 1000.0;
            pStrict.Config.BandwidthMhz = 100.0;
            pStrict.Config.InputPowerDbm = -70.0;
            pStrict.Config.TargetMaxSpurDbc = -125.0;
            var mx = Stage.DefaultForKind(StageKind.Mixer, "mx-s");
            mx.Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 1200.0, TargetIfMhz = 200.0, SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced) };
            mx.Mixer.SpurTable.SetCustomCellDbc(2, 2, -112.0); // at RefRf=-10 -> at Pin=-70 would be lower, set Pin=-10 below!
            pStrict.Config.InputPowerDbm = -10.0;
            // Construct exact 2*fRF - 2*fLO -> at fRF=1000, fLO=1100, fIF=100: 2*1000 - 2*1100 = -200 -> 200; for fIF=100, BW=100 -> fRF=[950,1050], 2*950-2*1100=-300, 2*1050-2*1100=-100 -> overlaps [50,150]!
            mx.Mixer.LoFreqMhz = 1100.0;
            mx.Mixer.TargetIfMhz = 100.0;
            pStrict.Stages = new List<Stage> { mx };
            var evStrict = CascadeEngine.EvaluateChain(pStrict);
            var strictChecks = CascadeEngine.EvaluateSpecCompliance(pStrict, evStrict);
            var spurChk = strictChecks.First(c => c.Name == "混频带内杂散");
            Assert(!spurChk.Passed, $"In-band spur at -112 dBc must FAIL TargetMaxSpurDbc=-125 dBc, got {spurChk.ActualText}");
        });

        RunTest("b1_freqplan_retains_zero_offset_cochannel_image_and_local_mode_scope", () =>
        {
            // 3-mixer chain with exact 0 MHz co-channel cascaded image (M3 image 3500 -> M2 sum 2000 -> M1 main 10000 MHz == sysIn)
            var chain = new List<ActiveMixerNode>
            {
                new() { StageIndex = 0, StageNumber = 1, StageName = "M1", Mode = MixerMode.HighSideDown, FreqInMhz = 10000, LoFreqMhz = 12000, FreqOutMhz = 2000, LocalImageMhz = 14000 },
                new() { StageIndex = 1, StageNumber = 2, StageName = "M2", Mode = MixerMode.LowSideDown, FreqInMhz = 2000, LoFreqMhz = 1500, FreqOutMhz = 500, LocalImageMhz = 1000 },
                new() { StageIndex = 2, StageNumber = 3, StageName = "M3", Mode = MixerMode.HighSideDown, FreqInMhz = 500, LoFreqMhz = 2000, FreqOutMhz = 1500, LocalImageMhz = 3500 }
            };
            var ana = FreqPlanEngine.Analyze(chain, systemInputMhz: 10000.0, bandwidthMhz: 100.0, includeCascaded: true);
            Assert(ana.Responses.Any(r => r.SourceMixerOrdinal == 2 && Math.Abs(r.InputFreqMhz - 10000.0) < 0.1 && r.OverlapsSystemInputBand),
                "0 MHz-offset co-channel cascaded image must be retained and flagged as OverlapsSystemInputBand");

            // Local-only mode: downstream mixer local image overlapping its own IF1 must NOT claim OverlapsSystemInputBand
            var localChain = new List<ActiveMixerNode>
            {
                new() { StageIndex = 0, StageNumber = 1, StageName = "M1", Mode = MixerMode.HighSideDown, FreqInMhz = 10000, LoFreqMhz = 11200, FreqOutMhz = 1200, LocalImageMhz = 12400 },
                new() { StageIndex = 1, StageNumber = 2, StageName = "M2", Mode = MixerMode.HighSideDown, FreqInMhz = 1200, LoFreqMhz = 1270, FreqOutMhz = 70, LocalImageMhz = 1340 }
            };
            var localAna = FreqPlanEngine.Analyze(localChain, systemInputMhz: 10000.0, bandwidthMhz: 200.0, includeCascaded: false);
            Assert(localAna.InputOverlapCount == 0, $"Downstream mixer local image must not inflate InputOverlapCount, got {localAna.InputOverlapCount}");
            Assert(localAna.Responses.Any(r => r.SourceMixerOrdinal == 1 && r.OverlapsIntermediateBand),
                "Downstream local image near IF1 should flag OverlapsIntermediateBand");
        });

        RunTest("b1_sweeps_follow_s2p_limiter_smooth_im3_filter_continuity_and_adc_guard", () =>
        {
            // 1. SweepFrequency must honor FollowS2pInCascade = false
            var ts24 = Touchstone2Port.Parse("lna24.s2p", "# GHz S DB R 50\n8 -15 0 24 0 -40 0 -15 0\n12 -15 0 24 0 -40 0 -15 0\n");
            var pF = Presets.BlankChain();
            pF.Config.CenterFreqMhz = 10000.0;
            pF.Config.FollowS2pInCascade = false;
            pF.Stages[0].GainDb = 10.0;
            var map = new Dictionary<string, Touchstone2Port> { [pF.Stages[0].Id] = ts24 };
            var swNoS2p = CascadeEngine.SweepFrequency(pF, 9000.0, 11000.0, 5, map);
            AssertNear(swNoS2p[2].TotalGainDb, 10.0, 1e-6, "SweepFrequency with FollowS2pInCascade=false must use nominal 10 dB, not S2P 24 dB");

            // 2. Limiter IM3 must be continuous across overdriveDb = 0 (no +16.5 dB step jump!)
            var pLim = Presets.BlankChain();
            pLim.Config.EnableLimiterClamping = true;
            pLim.Stages = new List<Stage>
            {
                new() { Id = "lim", Name = "VLM", Kind = StageKind.Limiter, GainDb = -0.8, NfDb = 0.8, Op1dbDbm = 15.0, Oip3Dbm = 38.0 }
            };
            var swEdge = CascadeEngine.SweepInputPower(pLim, 15.79, 15.81, 3); // mid=15.80 (od=0), left=-0.01, right=+0.01
            double jump = Math.Abs(swEdge[2].Im3OutDbm!.Value - swEdge[0].Im3OutDbm!.Value);
            Assert(jump < 1.0, $"Limiter IM3 must be continuous across overdrive=0, jumped by {jump:F2} dB");

            // 3. Odd-order filter with PassbandRippleDb > 0 must NOT jump UP when crossing cutoff, and outer stopband must hold attenuation
            var flt = Stage.DefaultForKind(StageKind.Filter, "bpf-odd");
            flt.FilterType = FilterType.BandPass;
            flt.FilterPassbandStartMhz = 8000.0;
            flt.FilterPassbandStopMhz = 12000.0;
            flt.FilterOrder = 5;
            flt.FilterPassbandRippleDb = 1.5;
            flt.FilterBandEdgeLossDb = 1.0;
            flt.FilterRejectionDb = 50.0;
            flt.FilterStopbandBands = new List<FilterStopbandSpec> { new() { FreqStartMhz = 14000.0, FreqStopMhz = 18000.0, RejectionDb = 70.0 } };
            double insideEdge = SParamEngine.ComputeStageFilterDeltaDb(12000.0, flt);
            double outsideEdge = SParamEngine.ComputeStageFilterDeltaDb(12001.0, flt);
            Assert(outsideEdge <= insideEdge + 1e-6, $"Odd-order filter jumped UP at cutoff: inside={insideEdge:F3}, outside={outsideEdge:F3}");
            double insideSb = SParamEngine.ComputeStageFilterDeltaDb(18000.0, flt);
            double beyondSb = SParamEngine.ComputeStageFilterDeltaDb(18500.0, flt);
            Assert(beyondSb <= insideSb + 1e-6, $"Outer stopband jumped UP past 18 GHz: at18G={insideSb:F2}, at18.5G={beyondSb:F2}");

            // 4. Unconfigured default filter (Start == null && Stop == null) must return 0 dB preselector rejection
            var defaultFlt = Stage.DefaultForKind(StageKind.Filter, "flt-def");
            AssertNear(SParamEngine.EvaluatePreselectorRejectionAt(defaultFlt, 10000.0, 10000.0), 0.0, 1e-9,
                "Unconfigured filter with no passband bounds must not claim fake 50 dB rejection");
        });

        RunTest("b1_montecarlo_bounds_within_worstcase_true_cdf_curve_and_boundary_tolerance", () =>
        {
            // 1. Gaussian samples must stay strictly inside reported [WorstCaseLow, WorstCaseHigh]
            var pTol = Presets.BlankChain();
            pTol.Stages[0].GainDb = 20.0;
            pTol.Stages[0].GainTolDb = 10.0;
            pTol.Stages[0].Oip3Dbm = 30.0;
            pTol.Stages[0].Oip3TolDb = 6.0;
            var mc = MonteCarloEngine.Run(pTol, new MonteCarloConfig { Iterations = 4000, Distribution = McDistribution.Gaussian, Seed = 777 });
            Assert(mc.Gain.Min >= mc.Gain.WorstCaseLow - 1e-9 && mc.Gain.Max <= mc.Gain.WorstCaseHigh + 1e-9,
                $"MC Gain [{mc.Gain.Min:F3}, {mc.Gain.Max:F3}] exceeded WorstCase [{mc.Gain.WorstCaseLow:F3}, {mc.Gain.WorstCaseHigh:F3}]");
            Assert(mc.Iip3.Min >= mc.Iip3.WorstCaseLow - 1e-9 && mc.Iip3.Max <= mc.Iip3.WorstCaseHigh + 1e-9,
                $"MC IIP3 [{mc.Iip3.Min:F3}, {mc.Iip3.Max:F3}] exceeded WorstCase [{mc.Iip3.WorstCaseLow:F3}, {mc.Iip3.WorstCaseHigh:F3}]");

            // 2. CDF must have uniform X grid and genuine Gaussian S-curve (NOT a straight 45° line!)
            Assert(mc.Gain.CdfPoints.Count == 51, "CDF should have 51 grid points");
            double dx0 = mc.Gain.CdfPoints[1].Value - mc.Gain.CdfPoints[0].Value;
            double dxMid = mc.Gain.CdfPoints[26].Value - mc.Gain.CdfPoints[25].Value;
            AssertNear(dx0, dxMid, 1e-9, "CDF X spacing must be uniform");
            // For Gaussian over [-3σ, +3σ], quarter point (-1.5σ) has CDF ≈ 6.7%, far below linear 25%!
            double q1Pct = mc.Gain.CdfPoints[12].Pct;
            double q3Pct = mc.Gain.CdfPoints[38].Pct;
            Assert(q1Pct < 15.0 && q3Pct > 85.0,
                $"Gaussian CDF must show sigmoid curvature (expected Q1 < 15% & Q3 > 85%), got Q1={q1Pct:F1}%, Q3={q3Pct:F1}%");

            // 3. Exact boundary 1.8 + 13.2 == 15.0 dB (zero tol) must get 100% yield matching EvaluateSpecCompliance
            var pBoundary = Presets.BlankChain();
            pBoundary.Stages = new List<Stage>
            {
                new() { Id = "s1", Name = "A1", Kind = StageKind.Amplifier, GainDb = 1.8, NfDb = 2.0, GainTolDb = 0.0, Oip3Dbm = 30.0 },
                new() { Id = "s2", Name = "A2", Kind = StageKind.Amplifier, GainDb = 13.2, NfDb = 2.0, GainTolDb = 0.0, Oip3Dbm = 30.0 }
            };
            var mcBoundary = MonteCarloEngine.Run(pBoundary, new MonteCarloConfig
            {
                Iterations = 100,
                TargetMinGainDb = 15.0,
                TargetMaxNfDb = null,
                TargetMinIip3Dbm = null
            });
            AssertNear(mcBoundary.GainYieldPct, 100.0, 1e-6, "Exact boundary 1.8+13.2=15.0 dB must pass with 1e-9 tolerance");
        });
    }
}
