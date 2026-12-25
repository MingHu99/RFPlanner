using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.Tests;

internal static class Batch6MechanismAuditTests
{
    public static void RunAll()
    {
        TestHarness.RunTest("b6_spur_swept_lo_zero_cross_range_and_narrow_zoom_m0", TestSpurSweptLoRangeAndNarrowZoom);
        TestHarness.RunTest("b6_spur_fixed_lo_achievability_dc_foldover_and_state_clamp", TestSpurFixedLoAchievabilityAndStateClamp);
        TestHarness.RunTest("b6_sparam_passive_s2p_schur_passivity_gd_boundaries_long_delay_and_sfb_override", TestSParamPassivityGdAndDisabledSfbOverride);
        TestHarness.RunTest("b6_filter_partial_bounds_shallow_stopband_and_touchstone_v2_multiline", TestFilterPartialBoundsAndTouchstoneV2Multiline);
        TestHarness.RunTest("b6_freqplan_cochannel_pn_default_scaling_im3_floor_cable_and_sfb_sync", TestFreqPlanPnIm3CableAndSfbSync);
        TestHarness.RunTest("b6_storage_s1_100char_collision_dos_device_shared_asset_and_null_guards", TestStorageSecurityCollisionsAndNullGuards);
        TestHarness.RunTest("b6_library_csv_roundtrip_subspecs_adc_block_persist_false_and_microwave_high", TestLibraryCsvSubspecsAdcPersistAndFilter);
        TestHarness.RunTest("b6_project_sanitize_custom_diagram_excel_order_html_vswr_and_xml_surrogates", TestCustomDiagramSanitizeAndExportParity);
    }

    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_b6_{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryCleanupDir(string dir)
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch { }
    }

    private static void TestSpurSweptLoRangeAndNarrowZoom()
    {
        // 1. Swept-LO LowSideDown: Rf=[2000,4000], IF=1720±600 (tuneLo=2600, tuneHi=3400).
        // Product (1, -7) has raw = -6*f_tune + 12040 ± 600 => [-8960, -2960] => physical [2960, 8960] MHz (NOT in-band!).
        var cfg = new SpurAnalysisConfig
        {
            RfStartMhz = 2000.0,
            RfStopMhz = 4000.0,
            IfCenterMhz = 1720.0,
            IfBwMhz = 1200.0,
            LoFreqMhz = 1280.0,
            Mode = MixerMode.LowSideDown,
            AutoTrackLo = true,
            MaxM = 7,
            MaxN = 7,
            MinDbcThreshold = -110.0
        };
        var res = SpurEngine.AnalyzeSpurs(cfg, includeCleanWindows: false);
        var falseSpur = res.InBandSpurs.FirstOrDefault(s => s.M == 1 && s.N == -7);
        TestHarness.Assert(falseSpur == null,
            $"Swept-LO (1,-7) physically in [2960,8960] MHz must NOT be flagged in-band [1120,2320], got min={falseSpur?.SpurMinMhz}");

        var sp1m7 = res.SpectrumSpurs.FirstOrDefault(s => s.M == 1 && s.N == -7);
        if (sp1m7 != null)
            TestHarness.Assert(sp1m7.SpurMinMhz >= 2959.0, $"Expected (1,-7) SpurMinMhz >= 2960, got {sp1m7.SpurMinMhz:F1}");

        // 2. Narrow custom RF zoom (< IfBw) must still keep m=0 (1*fLO) visible on ChartLines!
        var zoomCfg = cfg.Clone();
        zoomCfg.ChartRfMinOverrideMhz = 2400.0;
        zoomCfg.ChartRfMaxOverrideMhz = 2600.0; // span 200 < IfBw 1200
        // 1*fLO = fRF - 1720 => [680, 880] MHz across [2400, 2600]; pick IF viewport [650, 740] (excludes midpoint 780!)
        zoomCfg.ChartIfMinOverrideMhz = 650.0;
        zoomCfg.ChartIfMaxOverrideMhz = 740.0;
        var zoomRes = SpurEngine.AnalyzeSpurs(zoomCfg, includeCleanWindows: false);
        var loLine = zoomRes.ChartLines.FirstOrDefault(l => l.M == 0 && l.N == 1);
        TestHarness.Assert(loLine != null, "1*fLO line crossing narrow zoomed viewport [2400,2600]x[650,740] must remain visible");
        TestHarness.AssertNear(loLine!.FIfAtRfStart, 680.0, 1e-6, "1*fLO at ChartRfMin=2400");
        TestHarness.AssertNear(loLine.FIfAtRfStop, 880.0, 1e-6, "1*fLO at ChartRfMax=2600");
    }

    private static void TestSpurFixedLoAchievabilityAndStateClamp()
    {
        // 1. Fixed-LO LowSideDown Rf=[900, 1100] (mid=1000, halfSpan=100): IF=950 -> LO=50 >= 10 (VALID!)
        TestHarness.Assert(
            SpurEngine.IsIfAchievableAcrossSpan(900.0, 1100.0, 950.0, MixerMode.LowSideDown, halfIfBwMhz: 100.0, sweptLo: false),
            "Fixed-LO LowSideDown IF=950 (LO=50 MHz) over [900,1100] must be achievable");

        // 2. Fixed-LO LowSideDown Rf=[900, 1100], halfBw=20: IF=50 -> LO=950 inside [900,1100] (DC foldover -> REJECT!)
        TestHarness.Assert(
            !SpurEngine.IsIfAchievableAcrossSpan(900.0, 1100.0, 50.0, MixerMode.LowSideDown, halfIfBwMhz: 20.0, sweptLo: false),
            "Fixed-LO LowSideDown IF=50 (LO=950 inside RF band) must be rejected for DC foldover");

        // 3. Fixed-LO UpConvert In=[900, 1100] (mid=1000): fOut=1050 -> LO=50 >= 10 (VALID!)
        TestHarness.Assert(
            SpurEngine.IsIfAchievableAcrossSpan(900.0, 1100.0, 1050.0, MixerMode.UpConvert, halfIfBwMhz: 50.0, sweptLo: false),
            "Fixed-LO UpConvert fOut=1050 (LO=50 MHz) over [900,1100] must be achievable");

        // 4. FromChainMixer must resolve eval's state safely even when project.ActiveState is out-of-bounds or differs
        var proj = Presets.DualConversion20StageRx();
        int mixIdx = proj.Stages.FindIndex(s => s.Mixer != null);
        proj.States[1].StageLoOverrides[proj.Stages[mixIdx].Id] = 12345.0;
        var evState1 = CascadeEngine.EvaluateState(proj, 1);
        proj.ActiveState = 99; // out-of-bounds
        var spCfg = SpurAnalysisConfig.FromChainMixer(proj, evState1, mixIdx);
        TestHarness.Assert(spCfg != null, "FromChainMixer must handle out-of-bounds project.ActiveState safely");
        TestHarness.Assert(!spCfg!.AutoTrackLo, "FromChainMixer must detect State-1 StageLoOverride from eval.Summary.ActiveStateName");
        TestHarness.AssertNear(spCfg.LoFreqMhz, 12345.0, 1e-6, "FromChainMixer LO must reflect evaluated State 1 override");
    }

    private static void TestSParamPassivityGdAndDisabledSfbOverride()
    {
        // 1. Passive DSA with Touchstone S2P scaled up (+4 dB state gain delta) must enforce Schur passivity (K >= 1, mu_1 >= 1)
        const string dsaS2p = """
            # GHZ S MA R 50
            2.0 0.30 20 0.75 -40 0.75 -40 0.30 20
            10.0 0.30 20 0.75 -40 0.75 -40 0.30 20
            """;
        var tsDsa = Touchstone2Port.Parse("dsa.s2p", dsaS2p);
        var proj = Presets.BlankChain();
        proj.Config.CenterFreqMhz = 6000.0;
        proj.Stages = [new Stage { Id = "dsa1", Name = "DSA", Kind = StageKind.Attenuator, GainDb = -6.0, NfDb = 6.0 }];
        proj.States = [OperatingState.Nominal("s0", "标称态"), new OperatingState { Id = "s1", Name = "高增益态", StageGainDeltas = { ["dsa1"] = 4.0 } }];
        proj.ActiveState = 1;
        var s2pMap = new Dictionary<string, Touchstone2Port> { ["dsa1"] = tsDsa };
        var ev = CascadeEngine.EvaluateChain(proj, s2pMap);
        var sw = SParamEngine.SweepSParameters(proj, ev, s2pMap, null, 2000.0, 10000.0, 21);
        TestHarness.Assert(sw.MinRollettK >= 1.0 - 1e-6, $"Scaled passive DSA must remain passive (K >= 1), got K={sw.MinRollettK:F4}");
        TestHarness.Assert(sw.MinStabilityMu >= 1.0 - 1e-6, $"Scaled passive DSA must remain passive (mu_1 >= 1), got mu_1={sw.MinStabilityMu:F4}");

        // 2. Linear-phase S2P (tau = 5 ns) must NOT halve group delay at file boundary endpoints [2000, 18000] MHz
        string BuildLinearPhaseS2p(double tauNs, double fStartMhz, double fStopMhz, int pts)
        {
            var sb = new StringBuilder("# MHZ S MA R 50\n");
            for (int i = 0; i < pts; i++)
            {
                double f = fStartMhz + (fStopMhz - fStartMhz) * i / (pts - 1);
                double deg = (-360.0 * (f * 1e6) * (tauNs * 1e-9)) % 360.0;
                sb.AppendLine(FormattableString.Invariant($"{f:F3} 0.05 0 0.90 {deg:F6} 0.90 {deg:F6} 0.05 0"));
            }
            return sb.ToString();
        }
        // 321 points over 16 GHz => 50 MHz step => -90 deg/step for 5 ns (strictly Nyquist-sampled!)
        var ts5ns = Touchstone2Port.Parse("delay5ns.s2p", BuildLinearPhaseS2p(5.0, 2000.0, 18000.0, 321));
        var pGd = Presets.BlankChain();
        pGd.Config.CenterFreqMhz = 10000.0;
        pGd.Stages = [new Stage { Id = "d5", Name = "Line", Kind = StageKind.Cable, GainDb = -0.9, NfDb = 0.9 }];
        var map5 = new Dictionary<string, Touchstone2Port> { ["d5"] = ts5ns };
        var sw5 = SParamEngine.SweepSParameters(pGd, CascadeEngine.EvaluateChain(pGd, map5), map5, null, 2000.0, 18000.0, 33);
        TestHarness.AssertNear(sw5.Points[0].GroupDelayNs, 5.0, 0.05, "Boundary start GD must not be halved");
        TestHarness.AssertNear(sw5.Points[^1].GroupDelayNs, 5.0, 0.05, "Boundary stop GD must not be halved");
        TestHarness.Assert(sw5.GroupDelayRippleNs < 0.05, $"Linear-phase S2P GD ripple must be ~0 ns, got {sw5.GroupDelayRippleNs:F3} ns");

        // 3. Long-delay SAW (8000 ns > old 5000 ns Nyquist) must not alias negative!
        var ts8us = Touchstone2Port.Parse("saw8us.s2p", BuildLinearPhaseS2p(8000.0, 100.0, 110.0, 2001));
        var pSaw = Presets.BlankChain();
        pSaw.Config.CenterFreqMhz = 105.0;
        pSaw.Stages = [new Stage { Id = "saw", Name = "SAW", Kind = StageKind.Filter, GainDb = -2.0, NfDb = 2.0 }];
        var map8 = new Dictionary<string, Touchstone2Port> { ["saw"] = ts8us };
        var sw8 = SParamEngine.SweepSParameters(pSaw, CascadeEngine.EvaluateChain(pSaw, map8), map8, null, 100.0, 110.0, 11);
        TestHarness.AssertNear(sw8.Points[5].GroupDelayNs, 8000.0, 20.0, "8000 ns SAW group delay must not alias");

        // 4. Disabled StageChannelOverrides on AutoSelectByFreq SFB must fall through to AutoSelectByFreq
        var pSfb = Presets.BlankChain();
        pSfb.Config.CenterFreqMhz = 3000.0;
        var sfb = Stage.DefaultForKind(StageKind.SwitchFilterBank, "sfb1");
        sfb.FilterBank!.AutoSelectByFreq = true;
        sfb.FilterBank.Channels[0].VswrIn = 1.25;
        sfb.FilterBank.Channels[3].VswrIn = 2.40;
        sfb.FilterBank.Channels[1].Enabled = false; // disabled channel pointed to by stale override!
        pSfb.Stages = [sfb];
        pSfb.States = [OperatingState.Nominal("s0", "标称态")];
        pSfb.States[0].StageChannelOverrides["sfb1"] = 1;
        var evSfb = CascadeEngine.EvaluateChain(pSfb);
        var swSfb = SParamEngine.SweepSParameters(pSfb, evSfb, new Dictionary<string, Touchstone2Port>(), null, 2500.0, 16500.0, 15);
        TestHarness.Assert(swSfb.Points[^1].S21Db > -8.0,
            $"Disabled SFB override must fall through to AutoSelectByFreq at 16.5 GHz, got S21={swSfb.Points[^1].S21Db:F1} dB");
    }

    private static void TestFilterPartialBoundsAndTouchstoneV2Multiline()
    {
        // 1. Single-bound BandStop must be treated as unconfigured (0 dB), matching CascadeEngine & EvaluatePreselectorRejectionAt
        var partialBsf = new Stage
        {
            Id = "bsf1", Kind = StageKind.Filter, FilterType = FilterType.BandStop,
            FilterPassbandStartMhz = 2000.0, FilterPassbandStopMhz = null, FilterRejectionDb = 50.0, GainDb = -1.0, NfDb = 1.0
        };
        TestHarness.AssertNear(SParamEngine.ComputeStageFilterDeltaDb(5000.0, partialBsf, 5000.0), 0.0, 1e-6,
            "Partial BandStop must not apply fake -50 dB across half the spectrum");

        // 2. Single-bound BandPass (Start=2000, Stop=null) must behave cleanly as open-ended HPF
        var openBpf = new Stage
        {
            Id = "bpf1", Kind = StageKind.Filter, FilterType = FilterType.BandPass,
            FilterPassbandStartMhz = 2000.0, FilterPassbandStopMhz = null, FilterRejectionDb = 50.0, GainDb = -1.0, NfDb = 1.0
        };
        TestHarness.AssertNear(SParamEngine.ComputeStageFilterDeltaDb(15000.0, openBpf, 3000.0, 200.0), 0.0, 0.05,
            "Open-ended BandPass (>= 2 GHz) must pass 15 GHz without fabricated upper cutoff");
        TestHarness.Assert(SParamEngine.ComputeStageFilterDeltaDb(500.0, openBpf, 3000.0, 200.0) < -20.0,
            "Open-ended BandPass (>= 2 GHz) must reject 500 MHz");

        // 3. Custom stopband shallower than RejectionDb must stay continuous at hi -> hi + 1 MHz
        var ch = new FilterBankChannel
        {
            FilterType = FilterType.BandPass, FreqStartMhz = 1000.0, FreqStopMhz = 2000.0,
            FilterOrder = 7, RejectionDb = 60.0,
            StopbandBands = [new FilterStopbandSpec { FreqStartMhz = 2600.0, FreqStopMhz = 3000.0, RejectionDb = 40.0 }]
        };
        double atHi = SParamEngine.ComputeChannelFilterSlope(3000.0, ch);
        double pastHi = SParamEngine.ComputeChannelFilterSlope(3001.0, ch);
        TestHarness.Assert(Math.Abs(pastHi - atHi) < 0.5,
            $"Shallow custom stopband must not create a cliff at 3000->3001 MHz (at3000={atHi:F2}, at3001={pastHi:F2})");

        // 4. Touchstone 2.0 multi-line keyword values
        const string tsMulti = """
            [Version]
            2.0
            # GHZ S MA R 50
            [Number of Ports]
            2
            [Two-Port Data Order]
            12_21
            [Matrix Format]
            Full
            [Number of Frequencies]
            2
            [Network Data]
            1.0 0.1 0 0.02 0 4.0 0 0.1 0
            2.0 0.1 0 0.02 0 4.0 0 0.1 0
            [End]
            """;
        var parsed = Touchstone2Port.Parse("multiline_v2.s2p", tsMulti);
        TestHarness.Assert(parsed.Points.Count == 2, $"Expected 2 points from multi-line Touchstone 2.0, got {parsed.Points.Count}");
        TestHarness.AssertNear(parsed.Points[0].S21.Magnitude, 4.0, 1e-6, "Multi-line [Two-Port Data Order] 12_21 must map pair3 to S21");
        TestHarness.AssertNear(parsed.Points[0].S12.Magnitude, 0.02, 1e-6, "Multi-line [Two-Port Data Order] 12_21 must map pair2 to S12");
    }

    private static void TestFreqPlanPnIm3CableAndSfbSync()
    {
        // 1. Co-channel translator (10 GHz -> 2 GHz -> 10 GHz) must keep DirectFinalFeedthrough with OverlapsSystemInputBand
        var transChain = new List<ActiveMixerNode>
        {
            new() { StageIndex = 0, StageNumber = 1, StageName = "M1", Mode = MixerMode.HighSideDown, FreqInMhz = 10000, LoFreqMhz = 12000, FreqOutMhz = 2000, LocalImageMhz = 14000 },
            new() { StageIndex = 1, StageNumber = 2, StageName = "M2", Mode = MixerMode.UpConvert, FreqInMhz = 2000, LoFreqMhz = 8000, FreqOutMhz = 10000, LocalImageMhz = 6000 }
        };
        var fp = FreqPlanEngine.Analyze(transChain, systemInputMhz: 10000.0, bandwidthMhz: 100.0, includeCascaded: true);
        var coFeed = fp.Responses.FirstOrDefault(r => r.Kind == CascadedResponseKind.DirectFinalFeedthrough);
        TestHarness.Assert(coFeed != null && coFeed.OverlapsSystemInputBand,
            "Co-channel translator must report DirectFinalFeedthrough flagged as OverlapsSystemInputBand");

        // 2. PhaseNoiseEngine.ResolveClonedMixerProfile matches GetOrCreateMixerProfile default LO2 scaling + MultiplierN <= 0 guard
        var pDual = Presets.DualConversion20StageRx();
        pDual.PhaseNoiseProfiles = null;
        var evDual = CascadeEngine.EvaluateChain(pDual);
        var mxIndices = pDual.Stages.Select((s, i) => (s, i)).Where(x => x.s.Mixer != null && !evDual.Stages[x.i].Bypassed).ToList();
        double lo1 = evDual.Stages[mxIndices[0].i].EffectiveLoFreqMhz!.Value;
        double lo2 = evDual.Stages[mxIndices[1].i].EffectiveLoFreqMhz!.Value;
        var clonedLo2 = PhaseNoiseEngine.ResolveClonedMixerProfile(pDual, evDual, mxIndices[1].i, activeOrdinal: 1, loFreqMhz: lo2, primaryLoFreqMhz: lo1);
        var createdLo2 = PhaseNoiseEngine.GetOrCreateMixerProfile(pDual, evDual, mxIndices[1].s.Id, lo2, activeOrdinal: 1, primaryLoFreqMhz: lo1);
        TestHarness.AssertNear(clonedLo2.SampleDbcHz(10_000.0), createdLo2.SampleDbcHz(10_000.0), 1e-6,
            "ResolveClonedMixerProfile LO2 default must match GetOrCreateMixerProfile 20*log10(LO2/LO1) scaling");

        var badMult = PhaseNoiseConfig.DefaultBroadbandLo(10000.0, 100.0, -90.0);
        double normalSample = badMult.SampleDbcHz(10_000.0);
        badMult.MultiplierN = 0.0;
        TestHarness.AssertNear(badMult.SampleDbcHz(10_000.0), normalSample, 1e-6, "MultiplierN <= 0 must default to 1.0, not -120 dB");

        // 3. Ideal 0.0 dB cable must NOT pick up fake 0.7 dB skin-effect loss; Equalizer must apply state delta before passive clamp
        var pCable = Presets.BlankChain();
        pCable.Config.CenterFreqMhz = 10000.0;
        pCable.Stages = [new Stage { Id = "c0", Name = "IdealCable", Kind = StageKind.Cable, GainDb = 0.0, NfDb = 0.0 }];
        var swC0 = CascadeEngine.SweepFrequency(pCable, 2000.0, 18000.0, 9, null, true, includeBehavioralTilt: true);
        TestHarness.AssertNear(swC0[^1].TotalGainDb, 0.0, 1e-6, "Ideal 0 dB cable must remain 0 dB across frequency sweep");

        var pEq = Presets.BlankChain();
        pEq.Config.CenterFreqMhz = 10000.0;
        pEq.Stages = [new Stage { Id = "eq1", Name = "EQ", Kind = StageKind.Equalizer, GainDb = -2.0, NfDb = 2.0, EqualizerSlopeDb = 6.0 }];
        pEq.States = [OperatingState.Nominal("s0", "标称"), new OperatingState { Id = "s1", Name = "低增益", StageGainDeltas = { ["eq1"] = -3.0 } }];
        pEq.ActiveState = 1;
        var swEq = CascadeEngine.SweepFrequency(pEq, 2000.0, 18000.0, 9, null, true, includeBehavioralTilt: true);
        TestHarness.Assert(swEq[^1].TotalGainDb > -2.5,
            $"Equalizer with -3 dB state delta and positive tilt at 18 GHz must not prematurely clamp before adding delta, got {swEq[^1].TotalGainDb:F2}");

        // 4. SyncFromActiveFilterBankChannel preserves IIP3/IIP2/IP1dB across channel switches
        var sfb = Stage.DefaultForKind(StageKind.SwitchFilterBank, "sfb-lin");
        sfb.FilterBank!.AutoSelectByFreq = false;
        sfb.FilterBank.ActiveChannel = 0;
        sfb.GainDb = -sfb.FilterBank.Channels[0].InsertionLossDb;
        sfb.Oip3Dbm = 40.0;
        sfb.Op1dbDbm = 20.0;
        double iip3Before = sfb.Oip3Dbm.Value - sfb.GainDb;
        double ip1Before = sfb.Op1dbDbm.Value - sfb.GainDb;
        sfb.FilterBank.Channels[1].InsertionLossDb = 9.0;
        sfb.FilterBank.ActiveChannel = 1;
        sfb.SyncFromActiveFilterBankChannel();
        TestHarness.AssertNear(sfb.Oip3Dbm!.Value - sfb.GainDb, iip3Before, 1e-3, "SFB SyncFromActiveFilterBankChannel must keep IIP3 invariant");
        TestHarness.AssertNear(sfb.Op1dbDbm!.Value - sfb.GainDb, ip1Before, 1e-3, "SFB SyncFromActiveFilterBankChannel must keep IP1dB invariant");

        // 5. SweepInputPower low-level Im3OutDbm must not clip at -300.0 dBm
        var pLowIm3 = Presets.BlankChain();
        pLowIm3.Stages = [new Stage { Id = "att", Name = "DSA", Kind = StageKind.Attenuator, GainDb = -20.0, NfDb = 20.0, Oip3Dbm = 25.0 }];
        var pinSw = CascadeEngine.SweepInputPower(pLowIm3, -90.0, -80.0, 2);
        // At Pin=-90, Pout=-110 => IM3 = 3*(-110) - 2*25 = -380 dBm!
        TestHarness.AssertNear(pinSw[0].Im3OutDbm!.Value, -380.0, 0.1, "Low-level IM3 below -300 dBm must not clip at -300 dBm");
    }

    private static void TestStorageSecurityCollisionsAndNullGuards()
    {
        // 1. SanitizeFileName post-truncation Windows reserved DOS device check
        string sneakyCon = "CON" + new string(' ', 95) + "x.s2p";
        string sanitizedCon = WorkspacePaths.SanitizeFileName(sneakyCon);
        TestHarness.Assert(!sanitizedCon.Equals("CON.s2p", StringComparison.OrdinalIgnoreCase) && sanitizedCon.StartsWith("_"),
            $"SanitizeFileName must block post-truncation DOS device name, got '{sanitizedCon}'");

        string tmpDir = CreateWorkTempDir("storage");
        try
        {
            var db = new LibraryDatabase(Path.Combine(tmpDir, "lib.db"), tmpDir);
            string longFile = new string('a', 96) + ".s2p"; // 100 chars
            string src1 = Path.Combine(tmpDir, longFile);
            string src2 = Path.Combine(tmpDir, "src2_" + longFile);
            File.WriteAllText(src1, "# GHZ S MA R 50\n1 0 0 0.9 0 0.9 0 0 0\n");
            File.WriteAllText(src2, "# GHZ S MA R 50\n1 0 0 0.5 0 0.5 0 0 0\n");

            var compA = new LibraryEntry
            {
                Id = "comp-a", Vendor = "V/A", FreqRange = "1-2 GHz",
                Stage = new Stage { Id = "comp-a", Name = "A", PartNumber = "P/1", Kind = StageKind.Amplifier, GainDb = 10, NfDb = 2 }
            };
            var compB = new LibraryEntry
            {
                Id = "comp-b", Vendor = "V:A", FreqRange = "1-2 GHz", // sanitizes to same folder "V_A/P_1"!
                Stage = new Stage { Id = "comp-b", Name = "B", PartNumber = "P:1", Kind = StageKind.Amplifier, GainDb = 12, NfDb = 2 }
            };
            db.UpsertEntry(compA);
            db.UpsertEntry(compB);

            var astA = db.AttachAssetFile("comp-a", LibraryAssetKind.S2p, src1, "A");
            // Copy src2 to same 100-char filename in subfolder so AttachAssetFile hits collision
            string sub2 = Path.Combine(tmpDir, "sub2");
            Directory.CreateDirectory(sub2);
            string src2SameName = Path.Combine(sub2, longFile);
            File.Copy(src2, src2SameName);
            var astB = db.AttachAssetFile("comp-b", LibraryAssetKind.S2p, src2SameName, "B");
            TestHarness.Assert(!string.Equals(astA.RelativePath, astB.RelativePath, StringComparison.OrdinalIgnoreCase),
                $"100-char collision must allocate distinct vault paths: A='{astA.RelativePath}', B='{astB.RelativePath}'");
            string absA = db.ResolveSafePath(astA.RelativePath)!;
            TestHarness.Assert(File.ReadAllText(absA).Contains("0.9"), "comp-a vault file must NOT be overwritten by comp-b!");

            // 2. COLLATE NOCASE dedup + default promotion when replaceAssets removes previous default
            string secondS2p = Path.Combine(tmpDir, "alt.s2p");
            File.WriteAllText(secondS2p, "# GHZ S MA R 50\n1 0 0 0.8 0 0.8 0 0 0\n");
            var astA2 = db.AttachAssetFile("comp-a", LibraryAssetKind.S2p, secondS2p, "Alt", makeDefault: false);
            var reloadedA = db.GetById("comp-a")!;
            TestHarness.Assert(reloadedA.Assets.Count == 2 && reloadedA.DefaultS2pAsset!.Id == astA.Id, "Initial default asset");
            reloadedA.Assets = [astA2]; // remove previous default, keep non-default astA2
            db.UpsertEntry(reloadedA, replaceAssets: true);
            var promoted = db.GetById("comp-a")!;
            TestHarness.Assert(promoted.Assets.Count == 1 && promoted.Assets[0].IsDefault,
                "UpsertEntry(replaceAssets: true) must promote remaining asset to is_default=1");

            // 3. Null Assets / null elements must not throw in LibraryEntry or ExportRflibPackage
            var nullAssetEntry = new LibraryEntry
            {
                Id = "null-ast", Vendor = "V", Stage = new Stage { Id = "null-ast", Name = "N", PartNumber = "P", Kind = StageKind.Amplifier },
                Assets = null!
            };
            TestHarness.Assert(nullAssetEntry.S2pCount == 0 && !nullAssetEntry.HasPdf && nullAssetEntry.DefaultS2pAsset == null,
                "LibraryEntry properties must survive Assets == null");
            string rflibOut = Path.Combine(tmpDir, "null_test.rflib");
            db.ExportRflibPackage(rflibOut, [nullAssetEntry]);
            TestHarness.Assert(File.Exists(rflibOut), "ExportRflibPackage must survive Assets == null");
        }
        finally
        {
            TryCleanupDir(tmpDir);
        }
    }

    private static void TestLibraryCsvSubspecsAdcPersistAndFilter()
    {
        string tmpDir = CreateWorkTempDir("libcsv");
        try
        {
            var lib = ComponentLibrary.OpenDatabase(Path.Combine(tmpDir, "lib.db"), tmpDir, migrateLegacyJson: false, seedBuiltins: false);

            // 1. AddStageAsEntry rejects invalid/legacy StageKind (11); UpsertEntry ignores it; TotalLibraryCount excludes it
            var legacyAdcStage = new Stage { Id = "adc1", Name = "Legacy ADC", Kind = (StageKind)11 };
            bool adcThrew = false;
            try { lib.AddStageAsEntry(legacyAdcStage); }
            catch (InvalidOperationException) { adcThrew = true; }
            TestHarness.Assert(adcThrew, "AddStageAsEntry must reject undefined/legacy ADC StageKind");
            lib.UpsertEntry(new LibraryEntry { Id = "adc-ghost", Vendor = "TI", Stage = new Stage { Id = "adc-ghost", Kind = (StageKind)11 } });
            TestHarness.Assert(lib.Query(new LibraryQuery()).TotalLibraryCount == 0, "Legacy ADC must not be persisted or inflate TotalLibraryCount");

            // 2. Seed a Filter with rich sub-specs + open-ended high-freq part (>= 8 GHz) + quoted "#1 RF Labs" vendor
            var bpf = Stage.DefaultForKind(StageKind.Filter, "flt-1");
            bpf.Vendor = "#1 RF Labs";
            bpf.PartNumber = "BPF-8G";
            bpf.Name = "=CMD|test";
            bpf.FilterType = FilterType.HighPass;
            bpf.FilterPassbandStartMhz = 8000.0;
            bpf.FilterOrder = 9;
            bpf.FilterRejectionDb = 75.0;
            bpf.GainTolDb = 0.25;
            lib.UpsertEntry(new LibraryEntry
            {
                Id = "flt-1", Vendor = "#1 RF Labs", FreqRange = ">= 8 GHz",
                Notes = "Initial", Stage = bpf
            });

            // MicrowaveHigh filter must match open-ended ">= 8 GHz" (FreqMaxMhz == null, FreqMinMhz == 8000)
            var mwRes = lib.Query(new LibraryQuery { FreqFilter = LibraryFreqFilter.MicrowaveHigh });
            TestHarness.Assert(mwRes.Items.Count == 1 && mwRes.Items[0].Id == "flt-1",
                $"LibraryFreqFilter.MicrowaveHigh must include open-ended >= 8 GHz parts, got {mwRes.Items.Count}");

            // Export CSV, modify UnitCost & add a "高速ADC" row, re-import and verify sub-specs & quoted '#' vendor & formula unescape!
            string csvPath = Path.Combine(tmpDir, "roundtrip.csv");
            lib.ExportCsv(csvPath);
            string csvText = File.ReadAllText(csvPath, Encoding.UTF8);
            csvText = csvText.Replace("\"Initial\"", "\"Updated\"");
            csvText += "\r\n\"TI\",\"ADC-14\",\"高速ADC\",\"高速ADC\",\"DC-6 GHz\",0,25,,,,,,,,,,,\r\n";
            File.WriteAllText(csvPath, csvText, new UTF8Encoding(true));

            var (added, updated) = lib.ImportFromFile(csvPath, persist: true);
            TestHarness.Assert(added == 0 && updated == 1, $"Expected added=0, updated=1 (skipping 高速ADC), got added={added}, updated={updated}");
            var after = lib.GetById("flt-1")!;
            TestHarness.Assert(after.Vendor == "#1 RF Labs", $"Quoted '#' vendor must survive CSV round-trip, got '{after.Vendor}'");
            TestHarness.Assert(after.Stage.Name == "=CMD|test", $"Export formula guard must unescape cleanly without doubling quotes, got '{after.Stage.Name}'");
            TestHarness.Assert(after.Notes == "Updated", "CSV update must apply modified flat field");
            TestHarness.Assert(after.Stage.FilterType == FilterType.HighPass && after.Stage.FilterOrder == 9
                && after.Stage.FilterPassbandStartMhz == 8000.0 && Math.Abs(after.Stage.GainTolDb - 0.25) < 1e-6,
                "CSV re-import must preserve existing Filter sub-specs & tolerances!");

            // 3. ImportFromFile(..., persist: false) on SQLite library must keep entries visible without modifying DB on disk
            string extraCsv = Path.Combine(tmpDir, "extra.csv");
            File.WriteAllText(extraCsv, "Vendor,PartNumber,Name,Kind,FreqRange,GainDb,NfDb\r\nMemCo,M-1,TempLNA,Amplifier,2-6 GHz,20,1.5\r\n");
            var (memAdded, _) = lib.ImportFromFile(extraCsv, persist: false);
            TestHarness.Assert(memAdded == 1, "persist: false import must report 1 added");
            TestHarness.Assert(lib.Entries.Any(e => e.Stage.PartNumber == "M-1"),
                "persist: false import on SQLite library must remain visible in Entries");
            TestHarness.Assert(lib.Query(new LibraryQuery { SearchText = "M-1" }).Items.Count == 1,
                "persist: false import on SQLite library must remain visible in Query()");
            // Reopening SQLite DB confirms nothing was written to disk
            var reopened = ComponentLibrary.OpenDatabase(Path.Combine(tmpDir, "lib.db"), tmpDir, migrateLegacyJson: false, seedBuiltins: false);
            TestHarness.Assert(!reopened.Entries.Any(e => e.Stage.PartNumber == "M-1"),
                "persist: false import must NOT modify SQLite file on disk");
        }
        finally
        {
            TryCleanupDir(tmpDir);
        }
    }

    private static void TestCustomDiagramSanitizeAndExportParity()
    {
        // 1. ProjectStorage.SanitizeLoadedProject must clean broken CustomDiagram wires/nulls/NaNs
        string brokenJson = """
            {
              "config": { "name": "BrokenDiagram" },
              "stages": [ { "id": "s1", "name": "LNA", "kind": 0, "gain_db": 15, "nf_db": 2 } ],
              "custom_diagram": {
                "title": null,
                "nodes": [
                  { "id": "n1", "title": null, "symbol": 999, "width": 0, "height": -10 },
                  null
                ],
                "wires": [
                  { "id": "w1", "from_node_id": null, "to_node_id": "n1" },
                  { "id": "w2", "from_node_id": "n1", "to_node_id": "missing" },
                  null
                ],
                "groups": [ { "id": "", "title": null, "width": 5, "height": 5 } ]
              }
            }
            """;
        string tmpSan = CreateWorkTempDir("san");
        ChainProject loaded;
        try
        {
            string badPath = Path.Combine(tmpSan, "broken.rfp.json");
            File.WriteAllText(badPath, brokenJson, Encoding.UTF8);
            loaded = ProjectStorage.LoadProject(badPath);
        }
        finally
        {
            TryCleanupDir(tmpSan);
        }
        TestHarness.Assert(loaded.CustomDiagram!.Nodes.Count == 1 && loaded.CustomDiagram.Wires.Count == 0,
            "SanitizeLoadedProject must drop null nodes & null/dangling wires");
        TestHarness.Assert(loaded.CustomDiagram.Nodes[0].Width >= 48.0 && loaded.CustomDiagram.Nodes[0].Height >= 32.0,
            "SanitizeLoadedProject must clamp invalid node Width/Height");
        string svg = CustomDiagramExporter.RenderSvg(loaded.CustomDiagram);
        string drawio = CustomDiagramExporter.RenderDrawioXml(loaded.CustomDiagram);
        XDocument.Parse(svg);
        XDocument.Parse(drawio);

        // 2. Surrogate-pair truncation & unpaired surrogate stripping produce valid XML in DiagramExporter & CustomDiagramExporter
        var pEmoji = Presets.BlankChain();
        pEmoji.Config.Name = "Emoji\uD800Bad"; // unpaired high surrogate
        pEmoji.Stages[0].Name = "ABCDEFGHIJKLMNO\uD83D\uDE80Rocket"; // emoji sits exactly across index 15..16!
        var evEmoji = CascadeEngine.EvaluateChain(pEmoji);
        string briefSvg = DiagramExporter.RenderBriefDiagramSvg(pEmoji, evEmoji);
        XDocument.Parse(briefSvg);

        // 3. HTML report displays "—" (not "1.00:1") when spSegments.Count == 0; Excel honors spurMaxOrderOverride & 1500 Rapp clamp
        string tmpDir = CreateWorkTempDir("exports");
        try
        {
            var pNoSeg = Presets.BlankChain();
            pNoSeg.Stages = [Stage.DefaultForKind(StageKind.Mixer, "mx-only")];
            var evNoSeg = CascadeEngine.EvaluateChain(pNoSeg);
            string htmlPath = Path.Combine(tmpDir, "noseg.html");
            ReportExporter.ExportReviewReportHtml(htmlPath, pNoSeg, evNoSeg);
            string html = File.ReadAllText(htmlPath, Encoding.UTF8);
            TestHarness.Assert(!html.Contains("1.00:1", StringComparison.Ordinal),
                "HTML KPI card must show '—' instead of '1.00:1' when there are 0 S-parameter segments");

            // Excel: Rapp overdrive clamp raised to 1500 + spurMaxOrderOverride forwarded
            var pMix = Presets.BlankChain();
            pMix.Config.CenterFreqMhz = 2000.0;
            pMix.Config.BandwidthMhz = 200.0;
            pMix.Config.TargetMaxSpurDbc = -95.0;
            pMix.Config.EnableCompressionPropagation = true;
            var mx = Stage.DefaultForKind(StageKind.Mixer, "mx1");
            mx.Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 2400.0, TargetIfMhz = 400.0 };
            mx.Op1dbDbm = 5.0;
            pMix.Stages = [mx];
            var evMix = CascadeEngine.EvaluateChain(pMix);
            string xlsxPath = Path.Combine(tmpDir, "budget.xlsx");
            ExcelExporter.ExportWorkbookXlsx(xlsxPath, pMix, evMix, null, spurMaxOrderOverride: 9);
            using var zip = ZipFile.OpenRead(xlsxPath);
            using var sr2 = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open());
            string sheet2Xml = sr2.ReadToEnd();
            TestHarness.Assert(sheet2Xml.Contains(",1500)/5", StringComparison.Ordinal),
                "Excel Rapp formula must clamp overdrive at 1500 dB, not 100 dB");
        }
        finally
        {
            TryCleanupDir(tmpDir);
        }
    }
}
