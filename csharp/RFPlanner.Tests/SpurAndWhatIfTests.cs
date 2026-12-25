using System.IO.Compression;
using System.Numerics;
using System.Xml.Linq;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class SpurAndWhatIfTests
{
    public static void RunAll()
    {
        RunTest("round3_s2p_freq_invariance_noise_params_schur_passivity_mu_and_db_upgrade", () =>
        {
            // 1. SweepFrequency with band-limited BPF S2P must be completely invariant to CenterFreqMhz
            string s2pDir = WorkspacePaths.EnsureSampleS2pFiles();
            var bpfS2p = ProjectStorage.LoadTouchstoneFile(Path.Combine(s2pDir, "BPF_6_12GHz_sample.s2p"));
            var pBpfA = Presets.BlankChain();
            pBpfA.Config.CenterFreqMhz = 9000.0;
            pBpfA.Stages = new List<Stage>
            {
                new() { Id = "f1", Group = "FE", Name = "BPF", PartNumber = "BPF-6-12G", Kind = StageKind.Filter, GainDb = -2.2, NfDb = 2.2, VswrIn = 1.5, VswrOut = 1.5 }
            };
            var pBpfB = pBpfA.Clone();
            pBpfB.Config.CenterFreqMhz = 15000.0; // Out-of-band operating point!
            var mapBpf = new Dictionary<string, Touchstone2Port> { ["f1"] = bpfS2p };
            var swA = CascadeEngine.SweepFrequency(pBpfA, 2000.0, 18000.0, 17, mapBpf);
            var swB = CascadeEngine.SweepFrequency(pBpfB, 2000.0, 18000.0, 17, mapBpf);
            for (int i = 0; i < swA.Count; i++)
            {
                AssertNear(swA[i].TotalGainDb, swB[i].TotalGainDb, 1e-6, $"SweepFrequency S2P gain must not depend on CenterFreqMhz at idx {i}");
                AssertNear(swA[i].TotalNfDb, swB[i].TotalNfDb, 1e-6, $"SweepFrequency S2P NF must not depend on CenterFreqMhz at idx {i}");
            }
            var pt9g = swB.First(p => Math.Abs(p.FreqMhz - 9000.0) < 1.0);
            var pt15g = swB.First(p => Math.Abs(p.FreqMhz - 15000.0) < 1.0);
            Assert(pt9g.TotalGainDb > -4.0 && pt9g.TotalGainDb < -1.0, $"Expected passband ~-2.1 dB at 9 GHz, got {pt9g.TotalGainDb:F2}");
            Assert(pt15g.TotalGainDb < -25.0, $"Expected stopband < -25 dB at 15 GHz, got {pt15g.TotalGainDb:F2}");

            // 2. SweepInputPower on 1-stage Limiter must flat-clamp to OP1dB without -1.0 dB double-compression
            var pLim = Presets.BlankChain();
            pLim.Config.InputPowerDbm = 25.0;
            pLim.Config.EnableLimiterClamping = true;
            pLim.Stages = new List<Stage>
            {
                new() { Id = "lim1", Group = "FE", Name = "限幅器", PartNumber = "VLM-183+", Kind = StageKind.Limiter, GainDb = -0.8, NfDb = 0.8, Op1dbDbm = 14.0 }
            };
            var evLim = CascadeEngine.EvaluateChain(pLim);
            AssertNear(evLim.Summary.OutputPowerDbm, 14.0, 1e-4, "EvaluateChain Limiter clamp");
            var pinSw = CascadeEngine.SweepInputPower(pLim, -20.0, 25.0, 10);
            AssertNear(pinSw[^1].PoutCompressedDbm, 14.0, 1e-4, "SweepInputPower must not double-compress flat-clamped Limiter");

            // 3. Exact 2-port Schur passivity: two high-VSWR (2.0:1) passive stages NEVER exceed 0.000 dB
            var pHighVswr = Presets.BlankChain();
            pHighVswr.Config.CenterFreqMhz = 10000.0;
            pHighVswr.Stages = new List<Stage>
            {
                new() { Id = "eq1", Group = "FE", Name = "均衡器", PartNumber = "EQ-2", Kind = StageKind.Equalizer, GainDb = -0.2, NfDb = 0.2, VswrIn = 2.0, VswrOut = 2.0 },
                new() { Id = "cb1", Group = "FE", Name = "电缆", PartNumber = "CBL-2", Kind = StageKind.Cable, GainDb = -0.1, NfDb = 0.1, VswrIn = 2.0, VswrOut = 2.0 }
            };
            var evHv = CascadeEngine.EvaluateChain(pHighVswr);
            var segHv = SParamEngine.DetectSegments(pHighVswr, evHv)[0];
            var swHv = SParamEngine.SweepSParameters(pHighVswr, evHv, new Dictionary<string, Touchstone2Port>(), segHv, 2000.0, 18000.0, 81);
            Assert(swHv.GainMaxDb <= 1e-4, $"Passive Schur cascade exceeded 0 dB: max {swHv.GainMaxDb:F4} dB");
            Assert(swHv.MinStabilityMu >= 0.9999, $"Passive cascade must be unconditionally stable (mu >= 1), got {swHv.MinStabilityMu:F4}");

            // 4. Edwards-Sinsky Stability Factor mu_1 analytical verification
            double att10 = Math.Pow(10.0, -10.0 / 20.0);
            double muAtt = SParamEngine.ComputeStabilityMu(new S2pPoint(1000.0, 0, att10, att10, 0));
            AssertNear(muAtt, 10.0, 1e-4, "Matched 10 dB pad mu_1 = 10.0");
            double muThru = SParamEngine.ComputeStabilityMu(new S2pPoint(1000.0, 0, 1, 1, 0));
            AssertNear(muThru, 1.0, 1e-4, "Lossless matched thru mu_1 = 1.0");
            double muUnstable = SParamEngine.ComputeStabilityMu(new S2pPoint(1000.0, 0, 10.0, 0.15, 0));
            AssertNear(muUnstable, 1.0 / 1.5, 1e-4, "High-feedback bilateral stage mu_1 = 0.6667 < 1");

            // 5. Touchstone 1.0 5-column Noise Parameters -> IEEE 50-ohm NF(f) + SweepFrequency integration
            string s2pWithNoise =
                "# GHZ S MA R 50\n" +
                "2.0  0.10 0  10.0 0  0.01 0  0.10 0\n" +
                "18.0 0.15 0   8.0 0  0.02 0  0.15 0\n" +
                "! Noise Data: Freq NFmin GammaOptMag GammaOptDeg Rn\n" +
                "2.0  1.2  0.20  0.0  0.25\n" +
                "18.0 3.0  0.40  0.0  0.50\n";
            var tsNoise = Touchstone2Port.Parse("lna_noise.s2p", s2pWithNoise);
            Assert(tsNoise.Points.Count == 2 && tsNoise.NoisePoints.Count == 2, "Must parse both S-param and 5-column noise rows");
            // Analytical IEEE check at 2 GHz: Fmin=10^(0.12)=1.318257, |GammaOpt|=0.2, |1+GammaOpt|=1.2 -> F50 = 1.318257 + 4*0.25*0.04/1.44 = 1.346034 -> 1.2906 dB
            double nf2g = tsNoise.SampleNoiseFigure50OhmDb(2000.0)!.Value;
            AssertNear(nf2g, 10.0 * Math.Log10(Math.Pow(10.0, 0.12) + 4.0 * 0.25 * 0.04 / 1.44), 1e-4, "IEEE NF50 at 2 GHz");
            double nf18g = tsNoise.SampleNoiseFigure50OhmDb(18000.0)!.Value;
            Assert(nf18g > nf2g + 1.5, $"Expected NF50(18GHz) > NF50(2GHz)+1.5dB, got {nf18g:F2} vs {nf2g:F2}");
            var pLna = Presets.BlankChain();
            pLna.Stages[0].Id = "lna1";
            var swLna = CascadeEngine.SweepFrequency(pLna, 2000.0, 18000.0, 9, new Dictionary<string, Touchstone2Port> { ["lna1"] = tsNoise });
            AssertNear(swLna[0].TotalNfDb, nf2g, 1e-3, "SweepFrequency applies S2P NF50(2 GHz)");
            AssertNear(swLna[^1].TotalNfDb, nf18g, 1e-3, "SweepFrequency applies S2P NF50(18 GHz)");

            // 5b. Touchstone 2.0 [Noise Data] (Rn in Ohms -> normalized by Z0) & Touchstone 1.0 5+4 wrapped S2P rows
            string tsV2Noise =
                "[Version] 2.0\n" +
                "# GHZ S MA R 50\n" +
                "[Number of Ports] 2\n" +
                "[Network Data]\n" +
                "2.0 0.10 0 10.0 0 0.01 0 0.10 0\n" +
                "[Noise Data]\n" +
                "2.0 1.2 0.20 0.0 12.5\n" + // 12.5 Ohms / 50 Ohms = 0.25 normalized rn!
                "[End]\n";
            var parsedV2 = Touchstone2Port.Parse("v2_lna.s2p", tsV2Noise);
            Assert(parsedV2.Points.Count == 1 && parsedV2.NoisePoints.Count == 1, "Touchstone 2.0 must parse S + Noise");
            AssertNear(parsedV2.SampleNoiseFigure50OhmDb(2000.0)!.Value, nf2g, 1e-4, "Touchstone 2.0 Rn=12.5 Ohm / 50 Ohm must equal v1.0 rn=0.25");

            string tsV1Wrapped =
                "# GHZ S MA R 50\n" +
                "2.0  0.1 0  5.0 0\n" +
                "0.01 0  0.1 0\n" +
                "6.0  0.1 0  4.5 0\n" +
                "0.01 0  0.1 0\n" +
                "10.0 0.1 0  4.0 0\n" +
                "0.01 0  0.1 0\n" +
                "2.0  1.5 0.2 0 0.25\n";
            var parsedWrap = Touchstone2Port.Parse("wrapped_5_4.s2p", tsV1Wrapped);
            Assert(parsedWrap.Points.Count == 3 && parsedWrap.NoisePoints.Count == 1,
                $"5+4 wrapped Touchstone 1.0 expected 3 S2P + 1 noise point, got {parsedWrap.Points.Count} S2P + {parsedWrap.NoisePoints.Count} noise");

            // 6. Existing SQLite DB idempotent built-in upgrade (adds lib-qpa2212 + backfills SWaP-C) + CSV round-trip
            string tmpDir = Path.Combine(WorkspacePaths.ExportsDir(), ".test_r3_db_" + Guid.NewGuid().ToString("N")[..6]);
            try
            {
                Directory.CreateDirectory(tmpDir);
                string dbPath = Path.Combine(tmpDir, "rfplanner_library.db");
                var rawDb = new LibraryDatabase(dbPath, tmpDir);
                var legacyHmc = ComponentLibrary.BuiltinBroadbandCatalog().GetById("lib-hmc902")!;
                legacyHmc.Stage.Vendor = "";
                legacyHmc.Stage.MaxPinDbm = null;
                legacyHmc.Stage.DcVoltageV = 0.0;
                legacyHmc.Stage.DcCurrentMa = 0.0;
                legacyHmc.Stage.UnitCost = 0.0;
                legacyHmc.Notes = "用户自定义备注";
                rawDb.UpsertEntry(legacyHmc);

                var upgraded = ComponentLibrary.OpenDatabase(dbPath, tmpDir, migrateLegacyJson: false, seedBuiltins: true);
                Assert(upgraded.GetById("lib-qpa2212") != null, "Existing DB upgrade must seed newly added lib-qpa2212");
                var hmcAfter = upgraded.GetById("lib-hmc902")!;
                Assert(hmcAfter.Stage.Vendor == "ADI" && hmcAfter.Stage.MaxPinDbm == 10.0 && hmcAfter.Stage.DcVoltageV == 3.5 && hmcAfter.Stage.UnitCost == 420.0,
                    "Existing DB upgrade must backfill Vendor/MaxPinDbm/SWaP-C");
                Assert(hmcAfter.Notes == "用户自定义备注", "Existing DB upgrade must NOT overwrite user-edited Notes");

                string csvPath = Path.Combine(tmpDir, "export.csv");
                var zeroDcAmp = Stage.DefaultForKind(StageKind.Amplifier, "zero-dc");
                zeroDcAmp.PartNumber = "AMP-ZERO-DC"; zeroDcAmp.Name = "零直流测试放大器";
                zeroDcAmp.DcVoltageV = 0.0; zeroDcAmp.DcCurrentMa = 0.0; zeroDcAmp.UnitCost = 0.0;
                upgraded.UpsertEntry(new LibraryEntry { Id = "lib-zero-dc", Vendor = "Custom", FreqRange = "2–18 GHz", Stage = zeroDcAmp });
                upgraded.ExportCsv(csvPath);
                var csvLib = ComponentLibrary.OpenDatabase(Path.Combine(tmpDir, "csv.db"), tmpDir, migrateLegacyJson: false, seedBuiltins: false);
                csvLib.ImportFromFile(csvPath, persist: true);
                var qpaCsv = csvLib.Entries.FirstOrDefault(e => e.Stage.PartNumber == "QPA2966");
                Assert(qpaCsv != null && qpaCsv.Stage.MaxPinDbm == 20.0 && qpaCsv.Stage.DcVoltageV == 28.0 && qpaCsv.Stage.DcCurrentMa == 320.0 && qpaCsv.Stage.UnitCost == 1850.0,
                    "CSV export/import must round-trip MaxPinDbm/DcVoltageV/DcCurrentMa/UnitCost");
                var zeroCsv = csvLib.Entries.FirstOrDefault(e => e.Stage.PartNumber == "AMP-ZERO-DC");
                Assert(zeroCsv != null && zeroCsv.Stage.DcVoltageV == 0.0 && zeroCsv.Stage.DcCurrentMa == 0.0,
                    "CSV round-trip must NOT fabricate default DC bias on blank/zero Amplifier rows");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true);
            }

            // 7. Multi-DSA AGC targeting on 20-stage dual-conversion preset (RF DSA vs IF DSA)
            var dual = Presets.DualConversion20StageRx();
            var dsas = dual.Stages.Select((st, idx) => (st, idx)).Where(x => x.st.Kind == StageKind.Attenuator).ToList();
            Assert(dsas.Count >= 2, $"Expected >=2 attenuators in dual-conversion preset, got {dsas.Count}");
            var (i1, _, pts1) = CascadeEngine.SweepAttenuation(dual, dsas[0].idx, 20.0, 11);
            var (i2, _, pts2) = CascadeEngine.SweepAttenuation(dual, dsas[1].idx, 20.0, 11);
            Assert(i1 == dsas[0].idx && i2 == dsas[1].idx);
            Assert(Math.Abs(pts1[^1].TotalNfDb - pts2[^1].TotalNfDb) > 0.2, "RF DSA vs IF DSA must yield distinct AGC NF curves");
        });

        RunTest("round4_3choose2_mixer_solver_genesys_whatif_scan_and_friis_attenuation_state", () =>
        {
            // 1. 3-Choose-2 bidirectional frequency conversion solver across High-Side / Low-Side / Up-Convert
            AssertNear(SpurEngine.ComputeLoForTargetIf(10000, 1200, MixerMode.HighSideDown)!.Value, 11200, 1e-6, "HS Solve LO");
            AssertNear(SpurEngine.ComputeRfForLoAndIf(11200, 1200, MixerMode.HighSideDown)!.Value, 10000, 1e-6, "HS Solve RF");
            AssertNear(SpurEngine.ComputeOutputFreq(10000, 11200, MixerMode.HighSideDown), 1200, 1e-6, "HS Solve IF");

            AssertNear(SpurEngine.ComputeLoForTargetIf(10000, 1200, MixerMode.LowSideDown)!.Value, 8800, 1e-6, "LS Solve LO");
            AssertNear(SpurEngine.ComputeRfForLoAndIf(8800, 1200, MixerMode.LowSideDown)!.Value, 10000, 1e-6, "LS Solve RF");
            AssertNear(SpurEngine.ComputeOutputFreq(10000, 8800, MixerMode.LowSideDown), 1200, 1e-6, "LS Solve IF");
            Assert(SpurEngine.ComputeLoForTargetIf(1000, 1200, MixerMode.LowSideDown) == null, "LS cannot achieve IF > RF");

            AssertNear(SpurEngine.ComputeLoForTargetIf(1200, 10000, MixerMode.UpConvert)!.Value, 8800, 1e-6, "Up Solve LO");
            AssertNear(SpurEngine.ComputeRfForLoAndIf(8800, 10000, MixerMode.UpConvert)!.Value, 1200, 1e-6, "Up Solve Input IF");
            AssertNear(SpurEngine.ComputeOutputFreq(1200, 8800, MixerMode.UpConvert), 10000, 1e-6, "Up Solve Output RF");
            Assert(SpurEngine.ComputeRfForLoAndIf(11000, 10000, MixerMode.UpConvert) == null, "Up cannot solve input when LO > Output RF");

            // 2. Keysight Genesys WhatIF scan: sweeps candidate IFs, finds spur-free windows, compares HS vs LS
            var rx = Presets.Broadband2To18GHzRx();
            var evRx = CascadeEngine.EvaluateChain(rx);
            int mixIdx = rx.Stages.FindIndex(s => s.Mixer != null);
            var spurCfg = SpurAnalysisConfig.FromChainMixer(rx, evRx, mixIdx)!;
            var wiHs = SpurEngine.RunWhatIfScan(spurCfg, 100.0, 4500.0, thresholdDbc: -65.0, numBins: 150, compareSidebands: true);
            Assert(wiHs.Bins.Count == 150, $"Expected 150 WhatIF bins, got {wiHs.Bins.Count}");
            double halfIfBw = spurCfg.IfBwMhz * 0.5;
            Assert(wiHs.Bins.Where(b => b.IfCenterMhz > halfIfBw).All(b => b.IsAchievable),
                "High-side 10 GHz RF with IF > BW/2 (250 MHz) must all be achievable");
            Assert(wiHs.Bins.Where(b => b.IfCenterMhz <= halfIfBw).All(b => !b.IsAchievable),
                "High-side IF <= BW/2 folds across DC and must be marked unachievable");
            Assert(wiHs.SpurFreeWindows.Count > 0, "WhatIF must detect at least one spur-free IF window");
            foreach (var win in wiHs.SpurFreeWindows)
            {
                Assert(win.WorstSpurDbc <= -65.0, $"Clean window worst spur {win.WorstSpurDbc} exceeded -65 dBc");
                Assert(win.RequiredLoMhz.HasValue && Math.Abs(win.RequiredLoMhz.Value - (10000.0 + win.CenterMhz)) < 1.0,
                    "Clean window RequiredLoMhz must match RF + IF center");
            }
            // Verify Low-Side unachievable boundary when candidate IF >= RF center
            var lsCfg = spurCfg.Clone();
            lsCfg.RfStartMhz = 1900.0; lsCfg.RfStopMhz = 2100.0; lsCfg.Mode = MixerMode.LowSideDown;
            var wiLs = SpurEngine.RunWhatIfScan(lsCfg, 500.0, 2500.0, thresholdDbc: -65.0, numBins: 41, compareSidebands: false);
            Assert(wiLs.Bins.Any(b => b.IfCenterMhz > 2000.0 && !b.IsAchievable), "Low-side WhatIF must mark IF > RF bins unachievable");

            // 3. Friis attenuation-state verification on 19-stage Dual-Conversion receiver
            var dual = Presets.DualConversion20StageRx();
            dual.ActiveState = 0; // Nominal
            double nfNom = CascadeEngine.EvaluateChain(dual).Summary.TotalNfDb;
            dual.ActiveState = 1; // High-gain
            double nfHigh = CascadeEngine.EvaluateChain(dual).Summary.TotalNfDb;
            dual.ActiveState = 2; // Strong-signal AGC attenuation state (S10=-20 dB, S15=-22 dB)
            double nfAtt = CascadeEngine.EvaluateChain(dual).Summary.TotalNfDb;
            Assert(nfHigh < nfNom && nfNom < 12.0, $"High-gain ({nfHigh:F2}) < Nominal ({nfNom:F2}) < 12 dB");
            Assert(nfAtt > nfNom + 12.0, $"Heavy AGC attenuation state must raise Friis NF dramatically, got {nfAtt:F2} vs {nfNom:F2} dB");
        });

        RunTest("round5_mc_per_metric_yield_rollett_k_gd_ripple_and_tx_diagram_bw", () =>
        {
            // 1. Monte Carlo per-metric yields & negative StageNfDeltas clamping
            var rx = Presets.Broadband2To18GHzRx();
            var mcCfg = new MonteCarloConfig { Iterations = 600, Seed = 42, TargetMinGainDb = 15.0, TargetMaxNfDb = 6.5, TargetMinIip3Dbm = -10.0 };
            var mc = MonteCarloEngine.Run(rx, mcCfg);
            Assert(mc.GainYieldPct is >= 0.0 and <= 100.0 && mc.NfYieldPct is >= 0.0 and <= 100.0 && mc.Iip3YieldPct is >= 0.0 and <= 100.0);
            double minSingle = Math.Min(mc.GainYieldPct, Math.Min(mc.NfYieldPct, mc.Iip3YieldPct));
            Assert(mc.YieldPct <= minSingle + 1e-6, $"Joint yield ({mc.YieldPct:F2}%) must not exceed min single-metric yield ({minSingle:F2}%)");

            // 2. Rollett K & Group Delay Ripple
            double att10 = Math.Pow(10.0, -10.0 / 20.0);
            double kAtt = SParamEngine.ComputeRollettK(new S2pPoint(1000.0, 0, att10, att10, 0));
            AssertNear(kAtt, (1.0 + 0.01) / (2.0 * 0.1), 1e-4, "Matched 10 dB pad Rollett K = 5.05");
            var evRx = CascadeEngine.EvaluateChain(rx);
            var seg0 = SParamEngine.DetectSegments(rx, evRx)[0];
            var sp = SParamEngine.SweepSParameters(rx, evRx, new Dictionary<string, Touchstone2Port>(), seg0, 2000.0, 18000.0, 81);
            Assert(sp.GroupDelayRippleNs >= 0.0 && double.IsFinite(sp.GroupDelayRippleNs) && sp.MinRollettK > 1.0,
                $"Expected finite GD ripple >= 0 and K > 1, got GD={sp.GroupDelayRippleNs:F2}, K={sp.MinRollettK:F2}");

            // 3. TX Diagram SVG uses TX IN / RF OUT + EffectiveBandwidthMhz + unsigned SFDR
            var tx = Presets.Broadband2To18GHzTx();
            tx.ActiveState = 1;
            tx.States[1].BandwidthMhz = 123.5; // Non-nominal state BW override
            var evTx = CascadeEngine.EvaluateChain(tx);
            string briefSvg = DiagramExporter.RenderBriefDiagramSvg(tx, evTx);
            string detSvg = DiagramExporter.RenderDetailedDiagramSvg(tx, evTx);
            Assert(briefSvg.Contains("TX IN") && briefSvg.Contains("RF OUT") && briefSvg.Contains("123.5 MHz"),
                "TX Brief SVG must show TX IN, RF OUT, and state EffectiveBandwidthMhz");
            Assert(detSvg.Contains("TX IN") && detSvg.Contains("RF OUT") && detSvg.Contains("123.5 MHz"),
                "TX Detailed SVG must show TX IN, RF OUT, and state EffectiveBandwidthMhz");
            Assert(!briefSvg.Contains("SFDR +"), "SFDR must be formatted unsigned without leading '+'");
            string drawioTx = DiagramExporter.RenderDrawioXml(tx, evTx, detailed: true);
            Assert(drawioTx.Contains("TX IN") && drawioTx.Contains("RF OUT"), "TX DrawIO must use TX IN / RF OUT");
        });

        RunTest("round6_swept_lo_whatif_span_achievability_symmetric_sidebands_and_image_crossing", () =>
        {
            // 1. Wideband 2-18 GHz Swept-LO WhatIF must NOT collapse into 100% false contamination
            var wideCfg = new SpurAnalysisConfig
            {
                RfStartMhz = 2000.0,
                RfStopMhz = 18000.0,
                IfCenterMhz = 1200.0,
                IfBwMhz = 200.0,
                LoFreqMhz = 11200.0,
                LoDriveDbm = 13.0,
                RfInputDbm = -30.0,
                ConversionGainDb = -8.5,
                Mode = MixerMode.HighSideDown,
                AutoTrackLo = true,
                MaxM = 5,
                MaxN = 5
            };
            var wiWideHs = SpurEngine.RunWhatIfScan(wideCfg, 200.0, 5000.0, thresholdDbc: -65.0, numBins: 120, compareSidebands: true);
            Assert(wiWideHs.UsedSweptLo, "Wideband 2-18 GHz WhatIF must activate Swept-LO model");
            Assert(wiWideHs.SpurFreeWindows.Count >= 1, $"Swept-LO HighSide 2-18 GHz WhatIF should find clean IF windows, got {wiWideHs.SpurFreeWindows.Count}");
            foreach (var w in wiWideHs.SpurFreeWindows)
                Assert(w.IfStopMhz <= wiWideHs.ScanStopMhz + 1e-6, $"Window stop {w.IfStopMhz} must not overshoot ScanStop {wiWideHs.ScanStopMhz}");

            // 2. RF-Span edge achievability: LowSideDown on 2000..18000 MHz must reject IF >= 1990 MHz
            Assert(!SpurEngine.IsIfAchievableAcrossSpan(2000.0, 18000.0, 2000.0, MixerMode.LowSideDown),
                "LowSideDown on 2-18 GHz must reject IF >= 2000 MHz (LO <= 0 at lower RF edge)");
            Assert(SpurEngine.IsIfAchievableAcrossSpan(2000.0, 18000.0, 1200.0, MixerMode.LowSideDown),
                "LowSideDown on 2-18 GHz must allow IF = 1200 MHz (LO >= 800 MHz at lower RF edge)");
            Assert(!SpurEngine.IsIfAchievableAcrossSpan(1000.0, 1500.0, 1505.0, MixerMode.UpConvert),
                "UpConvert on 1000-1500 MHz input must reject fOut = 1505 MHz (LO < 10 MHz at upper input edge)");
            Assert(SpurEngine.IsIfAchievableAcrossSpan(1000.0, 1500.0, 2000.0, MixerMode.UpConvert),
                "UpConvert on 1000-1500 MHz input must allow fOut = 2000 MHz");

            // 3. Symmetric HighSide vs LowSide KPI comparison (toggling Mode must yield identical totals!)
            var wideLsCfg = wideCfg.Clone();
            wideLsCfg.Mode = MixerMode.LowSideDown;
            var wiWideLs = SpurEngine.RunWhatIfScan(wideLsCfg, 200.0, 5000.0, thresholdDbc: -65.0, numBins: 120, compareSidebands: true);
            Assert(wiWideHs.HighSideCleanWindowCount == wiWideLs.HighSideCleanWindowCount
                && wiWideHs.LowSideCleanWindowCount == wiWideLs.LowSideCleanWindowCount,
                $"Symmetric window counts failed: HS({wiWideHs.HighSideCleanWindowCount} vs {wiWideLs.HighSideCleanWindowCount}), LS({wiWideHs.LowSideCleanWindowCount} vs {wiWideLs.LowSideCleanWindowCount})");
            AssertNear(wiWideHs.HighSideTotalCleanMhz, wiWideLs.HighSideTotalCleanMhz, 1e-4, "HighSideTotalCleanMhz must be symmetric");
            AssertNear(wiWideHs.LowSideTotalCleanMhz, wiWideLs.LowSideTotalCleanMhz, 1e-4, "LowSideTotalCleanMhz must be symmetric");
            Assert(wiWideLs.Bins.Where(b => b.IfCenterMhz >= 2000.0).All(b => !b.IsAchievable),
                "All LowSideDown bins with IF >= rfLo (2000 MHz) must be unachievable");

            // 4. Image frequency must NOT collapse onto desired RF when manual LO crosses RF
            var crossedCfg = new SpurAnalysisConfig
            {
                RfStartMhz = 9750.0,
                RfStopMhz = 10250.0,
                IfCenterMhz = 1200.0,
                IfBwMhz = 500.0,
                LoFreqMhz = 8800.0, // Below RF=10000 even though Mode=HighSideDown
                Mode = MixerMode.HighSideDown,
                MaxM = 5,
                MaxN = 5
            };
            var crossedRes = SpurEngine.AnalyzeSpurs(crossedCfg);
            AssertNear(crossedRes.ImageLowMhz, 7350.0, 1e-3, "Crossed LO=8800 image low must be 7350 MHz (not RF=9750)");
            AssertNear(crossedRes.ImageHighMhz, 7850.0, 1e-3, "Crossed LO=8800 image high must be 7850 MHz (not RF=10250)");

            // 5. Non-nominal state StageLoOverrides must disable AutoTrackLo in SpurAnalysisConfig.FromChainMixer
            var stProj = Presets.Broadband2To18GHzRx();
            int mixIdx = stProj.Stages.FindIndex(s => s.Mixer != null);
            stProj.Stages[mixIdx].Mixer!.AutoTrackLo = true;
            stProj.ActiveState = 1;
            stProj.States[1].StageLoOverrides[stProj.Stages[mixIdx].Id] = 10500.0;
            var evSt1 = CascadeEngine.EvaluateChain(stProj);
            var st1Cfg = SpurAnalysisConfig.FromChainMixer(stProj, evSt1, mixIdx)!;
            Assert(!st1Cfg.AutoTrackLo, "FromChainMixer must report AutoTrackLo=false when active non-nominal state has StageLoOverrides");
            AssertNear(st1Cfg.LoFreqMhz, 10500.0, 1e-3, "FromChainMixer must use active state LO override");

            // 6. WordReportExporter formats SFDR unsigned (consistent with HTML/Excel/SVG/Diagram)
            string tmpDocx = Path.Combine(WorkspacePaths.ExportsDir(), $"_test_sfdr_check_{Guid.NewGuid():N}.docx");
            try
            {
                WordReportExporter.ExportProposalDocx(tmpDocx, stProj, evSt1);
                using var zip = System.IO.Compression.ZipFile.OpenRead(tmpDocx);
                using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
                string docXml = reader.ReadToEnd();
                Assert(docXml.Contains($"{evSt1.Summary.SfdrDb!.Value:F1} dB") && !docXml.Contains($"+{evSt1.Summary.SfdrDb!.Value:F2} dB"),
                    "WordReportExporter KPI table must format SFDR unsigned (F1 dB)");
            }
            finally
            {
                if (File.Exists(tmpDocx)) File.Delete(tmpDocx);
            }
        });

        RunTest("round7_mixer_spur_table_presets_power_scaling_custom_cells_and_main_signal_spectrum", () =>
        {
            // 1. Distinct datasheet presets (Level 7 < Level 13 < Level 17 on 2x2; Active best LO isolation)
            var l7 = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level7DoubleBalanced);
            var l13 = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            var l17 = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level17TripleBalanced);
            var act = MixerSpurTable.FromPreset(MixerSpurTablePreset.ActiveGilbertCell);
            Assert(l17.GetBaseDbc(2, 2) < l13.GetBaseDbc(2, 2) && l13.GetBaseDbc(2, 2) < l7.GetBaseDbc(2, 2),
                $"Expected L17 ({l17.GetBaseDbc(2, 2)}) < L13 ({l13.GetBaseDbc(2, 2)}) < L7 ({l7.GetBaseDbc(2, 2)}) on 2x2");
            Assert(act.GetBaseDbc(0, 1) < l13.GetBaseDbc(0, 1), "Active mixer should have stronger LO-IF isolation (0x1)");
            AssertNear(l13.EvaluateOperatingDbc(1, 1, -30, 13), 0.0, 1e-9, "1x1 desired signal is always 0 dBc");

            // 2. Exact RF input power scaling: (m-1)*dPin for m>=1,n>=1 and -dPin for m=0 (LO leakage)
            double base22 = l13.EvaluateOperatingDbc(2, 2, -10.0, 13.0);
            double lowRf22 = l13.EvaluateOperatingDbc(2, 2, -20.0, 13.0);
            AssertNear(lowRf22 - base22, -10.0, 1e-6, "Dropping RF Pin by 10 dB must improve 2x2 by 10 dB");
            double base33 = l13.EvaluateOperatingDbc(3, 3, -10.0, 13.0);
            double lowRf33 = l13.EvaluateOperatingDbc(3, 3, -20.0, 13.0);
            AssertNear(lowRf33 - base33, -20.0, 1e-6, "Dropping RF Pin by 10 dB must improve 3x3 by 20 dB");
            AssertNear(l13.EvaluateOperatingDbc(1, 3, -20.0, 13.0) - l13.EvaluateOperatingDbc(1, 3, -10.0, 13.0), 0.0, 1e-6, "1x3 scales 1:1 with RF (0 dB dBc shift)");
            double baseLo = l13.EvaluateOperatingDbc(0, 1, -10.0, 13.0);
            double lowRfLo = l13.EvaluateOperatingDbc(0, 1, -20.0, 13.0);
            AssertNear(lowRfLo - baseLo, 10.0, 1e-6, "Dropping RF Pin by 10 dB degrades 0x1 LO leakage by +10 dBc");

            // 3. LO drive power scaling (underdriving LO degrades 2x2 linearity)
            double underLo22 = l13.EvaluateOperatingDbc(2, 2, -10.0, 7.0); // -6 dB underdrive
            AssertNear(underLo22 - base22, 6.0, 1e-6, "Underdriving LO by 6 dB degrades 2x2 by +6 dB");

            // 4. Custom datasheet cell edit accepts positive magnitude & preserves BasePreset for unedited cells
            var custom = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level17TripleBalanced);
            double uneditedBase31 = custom.GetBaseDbc(3, 1);
            custom.SetCustomCellDbc(2, 2, 75.5); // positive datasheet entry -> -75.5 dBc
            Assert(custom.Preset == MixerSpurTablePreset.Custom && custom.BasePreset == MixerSpurTablePreset.Level17TripleBalanced);
            AssertNear(custom.GetBaseDbc(2, 2), -75.5, 1e-6, "Positive 75.5 entry must store -75.5 dBc");
            AssertNear(custom.GetBaseDbc(3, 1), uneditedBase31, 1e-6, "Unedited cells must retain Level17 BasePreset");

            // 5. SpurEngine.AnalyzeSpurs includes desired Main Signal in ChartLines (NOT InBandSpurs) + populates SpectrumSpurs
            var proj = Presets.Broadband2To18GHzRx();
            int mxIdx = proj.Stages.FindIndex(s => s.Mixer != null);
            proj.Stages[mxIdx].Mixer!.SpurTable = custom.Clone();
            proj.Stages[mxIdx].Mixer!.LoDriveDbm = 17.0;
            var ev = CascadeEngine.EvaluateChain(proj);
            var cfg = SpurAnalysisConfig.FromChainMixer(proj, ev, mxIdx)!;
            AssertNear(cfg.LoDriveDbm, 17.0, 1e-6, "FromChainMixer must read Mixer.LoDriveDbm");
            var res = SpurEngine.AnalyzeSpurs(cfg);
            Assert(res.ChartLines.Count(l => l.IsDesired) == 1, "ChartLines must include exactly 1 desired Main Signal trajectory");
            Assert(res.ChartLines.Last().IsDesired, "Desired Main Signal must sort last to render on top");
            Assert(!res.InBandSpurs.Any(s => s.M == 1 && s.N == -1), "Desired 1x1 must never appear in InBandSpurs");
            Assert(res.SpectrumMaxMhz > res.IfHighMhz && res.SpectrumMinMhz <= res.IfLowMhz, "Spectrum span must frame active IF passband");
        });

        RunTest("round8_spur_viewport_zoom_diagram_out_port_and_compression_metrics", () =>
        {
            // 1. SpurEngine viewport overrides zoom Spectrum & m×n Chart without mutating InBandSpurs
            var proj = Presets.Broadband2To18GHzRx();
            int mxIdx = proj.Stages.FindIndex(s => s.Mixer != null);
            var ev = CascadeEngine.EvaluateChain(proj);
            var baseCfg = SpurAnalysisConfig.FromChainMixer(proj, ev, mxIdx)!;
            var baseRes = SpurEngine.AnalyzeSpurs(baseCfg);

            var zoomSpecCfg = baseCfg.Clone();
            zoomSpecCfg.SpectrumMinOverrideMhz = 0.0;
            zoomSpecCfg.SpectrumMaxOverrideMhz = 13000.0;
            var zoomSpecRes = SpurEngine.AnalyzeSpurs(zoomSpecCfg);
            AssertNear(zoomSpecRes.SpectrumMinMhz, 0.0, 1e-6, "Zoomed spectrum min");
            AssertNear(zoomSpecRes.SpectrumMaxMhz, 13000.0, 1e-6, "Zoomed spectrum max");
            Assert(zoomSpecRes.SpectrumSpurs.Any(s => s.M == 0 && s.N == 1),
                "Zooming spectrum out to 13 GHz must reveal 1·fLO leakage at 11.2 GHz");
            Assert(zoomSpecRes.InBandSpurs.Count == baseRes.InBandSpurs.Count,
                "Spectrum viewport zoom must never alter InBandSpurs count");

            var zoomChartCfg = baseCfg.Clone();
            zoomChartCfg.ChartRfMinOverrideMhz = 8000.0;
            zoomChartCfg.ChartRfMaxOverrideMhz = 12000.0;
            zoomChartCfg.ChartIfMinOverrideMhz = 400.0;
            zoomChartCfg.ChartIfMaxOverrideMhz = 2400.0;
            var zoomChartRes = SpurEngine.AnalyzeSpurs(zoomChartCfg);
            AssertNear(zoomChartRes.ChartRfMinMhz, 8000.0, 1e-6, "Zoomed chart RF min");
            AssertNear(zoomChartRes.ChartRfMaxMhz, 12000.0, 1e-6, "Zoomed chart RF max");
            AssertNear(zoomChartRes.ChartIfMinMhz, 400.0, 1e-6, "Zoomed chart IF min");
            AssertNear(zoomChartRes.ChartIfMaxMhz, 2400.0, 1e-6, "Zoomed chart IF max");
            var mainLine = zoomChartRes.ChartLines.First(l => l.IsDesired);
            Assert(mainLine.ZeroCrossRfMhz is double zc && Math.Abs(zc - baseCfg.LoFreqMhz) < 1e-3,
                "Zooming RF across LO (8..12 GHz around 11.2 GHz) must capture exact desired zero-crossing fold");
            Assert(zoomChartRes.InBandSpurs.Count == baseRes.InBandSpurs.Count,
                "Chart RF/IF viewport zoom must never alter InBandSpurs");

            // 2. Detailed SVG OUT port sits strictly outside the right dashed border of the final subsystem group box
            var threeStage = Presets.Broadband2To18GHzRx();
            threeStage.Stages = threeStage.Stages.Take(3).ToList();
            string svg = DiagramExporter.RenderDetailedDiagramSvg(threeStage, CascadeEngine.EvaluateChain(threeStage));
            var grpMatch = System.Text.RegularExpressions.Regex.Match(svg, @"<rect x=""([\d.]+)"" y=""92\.0"" width=""([\d.]+)"" height=""262"" rx=""10"" fill=""#f8fafc""");
            var outMatch = System.Text.RegularExpressions.Regex.Match(svg, @"<rect x=""([\d.]+)"" y=""[\d.]+"" width=""68"" height=""44"" rx=""8"" fill=""#f0fdf4""");
            Assert(grpMatch.Success && outMatch.Success, "SVG must contain dashed group box and OUT port");
            double grpRight = double.Parse(grpMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
                + double.Parse(grpMatch.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            double outLeft = double.Parse(outMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            Assert(outLeft >= grpRight + 20.0, $"OUT port x={outLeft:F1} must clear group right edge {grpRight:F1} by >= 20px");

            // 3. Driving chain near P1dB (Pin=0 dBm -> NearCompression) & past P1dB (Pin=+5 dBm -> Overloaded + Rapp compression)
            var hotProj = Presets.Broadband2To18GHzRx();
            hotProj.Config.InputPowerDbm = 0.0;
            var nearEv = CascadeEngine.EvaluateChain(hotProj);
            Assert(nearEv.Stages.Any(st => !st.Bypassed && st.Status == LevelStatus.NearCompression),
                "Pin=0 dBm on Broadband2To18GHzRx must flag NearCompression at LNA");

            hotProj.Config.InputPowerDbm = 5.0;
            var hotLinEv = CascadeEngine.EvaluateChain(hotProj);
            Assert(hotLinEv.Stages.Any(st => !st.Bypassed && st.Status == LevelStatus.Overloaded),
                "Strong Pin=+5 dBm must flag Overloaded stage even when EnableCompressionPropagation is false");
            hotProj.Config.EnableCompressionPropagation = true;
            var hotEv = CascadeEngine.EvaluateChain(hotProj);
            double endIdeal = hotEv.Summary.EffectivePinDbm + hotEv.Summary.TotalGainDb;
            double endComp = endIdeal - hotEv.Summary.OutputPowerDbm;
            Assert(endComp > 1.0, $"Strong Pin=+5 dBm with compression propagation must produce >1 dB compression, got {endComp:F2} dB");
            Assert(hotEv.Stages.Any(st => !st.Bypassed && (st.PoutLinearDbm - st.PoutDbm) > 0.5),
                "At least one active stage must show >0.5 dB local compression");
        });

        RunTest("47. Multi-Stage Cascaded Intermediate Image & Direct IF Feedthrough Identification", () =>
        {
            // 1. Exact 2-stage superheterodyne: 10000 MHz -> S6(HighSideDown LO=11200) -> 1200 MHz -> S9(HighSideDown LO=1270) -> 70 MHz, BW=500 MHz
            var twoStage = new List<ActiveMixerNode>
            {
                new()
                {
                    StageIndex = 5, StageNumber = 6, StageName = "宽带混频器", Mode = MixerMode.HighSideDown,
                    FreqInMhz = 10000, LoFreqMhz = 11200, FreqOutMhz = 1200,
                    LocalImageMhz = FreqPlanEngine.ComputeLocalImageMhz(10000, 11200, MixerMode.HighSideDown)
                },
                new()
                {
                    StageIndex = 8, StageNumber = 9, StageName = "宽带混频器", Mode = MixerMode.HighSideDown,
                    FreqInMhz = 1200, LoFreqMhz = 1270, FreqOutMhz = 70,
                    LocalImageMhz = FreqPlanEngine.ComputeLocalImageMhz(1200, 1270, MixerMode.HighSideDown)
                }
            };
            var a2 = FreqPlanEngine.Analyze(twoStage, systemInputMhz: 10000, bandwidthMhz: 500);
            AssertNear(twoStage[0].LocalImageMhz, 12400.0, 0.01, "S6 local image");
            AssertNear(twoStage[1].LocalImageMhz, 1340.0, 0.01, "S9 local image");

            var primImg = a2.Responses.FirstOrDefault(r => r.Kind == CascadedResponseKind.PrimaryStageImage);
            Assert(primImg != null, "Must detect 1st-stage primary image");
            AssertNear(primImg!.InputFreqMhz, 12400.0, 0.01, "Primary 1st image");

            var cascPrim = a2.Responses.FirstOrDefault(r => r.Kind == CascadedResponseKind.CascadedPrimaryImage);
            Assert(cascPrim != null, "Must detect 2nd-stage cascaded primary image referred to RF input");
            AssertNear(cascPrim!.InputFreqMhz, 9860.0, 0.01, "Cascaded 2nd primary image (11200 - 1340 = 9860)");
            Assert(cascPrim.SymbolicFormula == "LO1 − LO2 − IF2", $"Expected formula 'LO1 − LO2 − IF2', got '{cascPrim.SymbolicFormula}'");
            Assert(cascPrim.OverlapsSystemInputBand, "9860 MHz (offset -140 MHz) must flag overlap with 500 MHz RF input band");
            Assert(cascPrim.OverlapsIntermediateBand, "1340 MHz must flag overlap with 500 MHz IF1 band");

            var cascDbl = a2.Responses.FirstOrDefault(r => r.Kind == CascadedResponseKind.CascadedDoubleImage);
            Assert(cascDbl != null, "Must detect 2nd-stage cascaded double image (through M1 image side)");
            AssertNear(cascDbl!.InputFreqMhz, 12540.0, 0.01, "Cascaded 2nd double image (11200 + 1340 = 12540)");
            Assert(cascDbl.SymbolicFormula == "LO1 + LO2 + IF2", $"Expected formula 'LO1 + LO2 + IF2', got '{cascDbl.SymbolicFormula}'");

            var directIf = a2.Responses.FirstOrDefault(r => r.Kind == CascadedResponseKind.DirectIfFeedthrough);
            Assert(directIf != null, "Must detect direct IF1 feedthrough leaking through M1 into M2");
            AssertNear(directIf!.InputFreqMhz, 1200.0, 0.01, "Direct IF1 feedthrough");

            var directImg = a2.Responses.FirstOrDefault(r => r.Kind == CascadedResponseKind.DirectImageFeedthrough);
            Assert(directImg != null, "Must detect direct M2-image feedthrough leaking through M1 into M2");
            AssertNear(directImg!.InputFreqMhz, 1340.0, 0.01, "Direct M2-image feedthrough");

            var directFinal = a2.Responses.FirstOrDefault(r => r.Kind == CascadedResponseKind.DirectFinalFeedthrough);
            Assert(directFinal != null, "Must detect final IF direct feedthrough");
            AssertNear(directFinal!.InputFreqMhz, 70.0, 0.01, "Final IF direct feedthrough");

            // 2. 3-stage mixed UpConvert + DownConvert chain: 2000 ->(Up LO=6000)-> 8000 ->(HiDn LO=9200)-> 1200 ->(LoDn LO=1100)-> 100, BW=50
            var threeStage = new List<ActiveMixerNode>
            {
                new() { StageIndex = 1, StageNumber = 2, StageName = "M1", Mode = MixerMode.UpConvert, FreqInMhz = 2000, LoFreqMhz = 6000, FreqOutMhz = 8000, LocalImageMhz = 4000 },
                new() { StageIndex = 3, StageNumber = 4, StageName = "M2", Mode = MixerMode.HighSideDown, FreqInMhz = 8000, LoFreqMhz = 9200, FreqOutMhz = 1200, LocalImageMhz = 10400 },
                new() { StageIndex = 5, StageNumber = 6, StageName = "M3", Mode = MixerMode.LowSideDown, FreqInMhz = 1200, LoFreqMhz = 1100, FreqOutMhz = 100, LocalImageMhz = 1000 }
            };
            var a3 = FreqPlanEngine.Analyze(threeStage, systemInputMhz: 2000, bandwidthMhz: 50);
            // M3 local image = 1000 MHz -> back through M2(HighSideDown, LO=9200): 8200 MHz (primary) -> back through M1(UpConvert, LO=6000): 2200 MHz!
            var m3Casc = a3.Responses.FirstOrDefault(r => r.SourceMixerOrdinal == 2 && r.Kind == CascadedResponseKind.CascadedPrimaryImage && Math.Abs(r.InputFreqMhz - 2200.0) < 0.1);
            Assert(m3Casc != null, "3-stage mixed chain must back-propagate M3 image 1000M -> 8200M -> 2200M");
            Assert(m3Casc!.SymbolicFormula == "LO2 − LO3 + IF3 − LO1", $"Expected 3-stage formula 'LO2 − LO3 + IF3 − LO1', got '{m3Casc.SymbolicFormula}'");
            Assert(a3.Responses.Any(r => r.SourceMixerOrdinal == 2 && r.Kind == CascadedResponseKind.DirectIfFeedthrough && Math.Abs(r.InputFreqMhz - 1200.0) < 0.1),
                "3-stage chain must identify direct IF2 feedthrough 1200M into M3");
            Assert(a3.InputOverlapCount == 0, "With BW=50 MHz and 200 MHz offset (2200 vs 2000), no cascaded image should overlap input band");
        });
    }
}
