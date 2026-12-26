using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class V120BlockerAndLibraryTests
{
    public static void RunAll()
    {
        RunTest("v120_blocker_preselector_b1db_im3_reciprocal_mixing_and_persistence", () =>
        {
            // Build a 3-stage RX front-end: 8-12 GHz BPF -> LNA (G=20, NF=1.5, OP1=15, OIP3=28) -> Mixer (LO=13.6 GHz -> IF 3.6 GHz)
            var proj = new ChainProject
            {
                Config = new SystemConfig
                {
                    Name = "Blocker Test RX",
                    Direction = ChainDirection.Receive,
                    CenterFreqMhz = 10000.0,
                    BandwidthMhz = 200.0,
                    InputPowerDbm = -70.0,
                    RequiredSnrDb = 10.0,
                    Iip3Method = Iip3Method.CoherentVoltage
                },
                Stages =
                [
                    new Stage
                    {
                        Id = "s1",
                        Name = "Preselector BPF",
                        Kind = StageKind.Filter,
                        FilterType = FilterType.BandPass,
                        FilterPassbandStartMhz = 8000.0,
                        FilterPassbandStopMhz = 12000.0,
                        FilterOrder = 5,
                        FilterRejectionDb = 55.0,
                        GainDb = -1.5,
                        NfDb = 1.5
                    },
                    new Stage
                    {
                        Id = "s2",
                        Name = "Front LNA",
                        Kind = StageKind.Amplifier,
                        GainDb = 20.0,
                        NfDb = 1.5,
                        Op1dbDbm = 15.0,
                        Oip3Dbm = 28.0
                    },
                    new Stage
                    {
                        Id = "s3",
                        Name = "Down Mixer",
                        Kind = StageKind.Mixer,
                        GainDb = -7.0,
                        NfDb = 7.5,
                        Op1dbDbm = 10.0,
                        Oip3Dbm = 22.0,
                        Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 13600.0, TargetIfMhz = 3600.0 }
                    }
                ],
                PhaseNoiseProfiles = [PhaseNoiseConfig.DefaultBroadbandLo(13600.0, 200.0, -85.0)]
            };

            // 1. Exact B1dB compression law: at Pout = OP1dB - 3.0103 dB, small-signal drop must equal 1.00 dB
            double dropAtB1 = BlockerEngine.ComputeSmallSignalBlockingDropDb(15.0 - 3.010299956639812, 15.0);
            Assert(Math.Abs(dropAtB1 - 1.0) < 0.01, $"Small-signal drop at B1dB must be 1.0 dB, got {dropAtB1:F4}");

            // 2. Two in-passband blockers at 10500 & 11000 MHz -> 2*10500 - 11000 = 10000 MHz falls dead-center in band!
            var twoTone = new List<BlockerSource>
            {
                new() { Id = "b1", Name = "B1", FreqMhz = 10500.0, PowerDbm = -10.0, Enabled = true },
                new() { Id = "b2", Name = "B2", FreqMhz = 11000.0, PowerDbm = -10.0, Enabled = true }
            };
            var resInBand = BlockerEngine.Analyze(proj, twoTone);
            Assert(resInBand.Traces.Count == 2 && resInBand.StageSummaries.Count == 3, "Must trace both blockers across 3 stages");
            Assert(resInBand.Im3Products.Count >= 1 && resInBand.Im3Products[0].FallsInBand, "2*10500 - 11000 = 10000 MHz must produce in-band IM3");
            Assert(resInBand.TotalInBandIm3InDbm.HasValue && resInBand.Im3DesenseDb > 1.0,
                $"Strong two-tone in-band IM3 must cause measurable desense, got IM3={resInBand.TotalInBandIm3InDbm}, desense={resInBand.Im3DesenseDb:F2}");
            Assert(resInBand.ReciprocalItems.Count == 2 && resInBand.ReciprocalDesenseDb > 0.0,
                "Active mixer must report reciprocal mixing for both offset blockers");
            Assert(resInBand.BlockingDesenseDb > 0.2 && resInBand.TotalDesenseDb >= resInBand.BlockingDesenseDb,
                $"Composite -7 dBm at input -> +11.5 dBm at LNA out (near B1dB=12 dBm) must induce blocking desense, got {resInBand.BlockingDesenseDb:F2} dB");
            Assert(resInBand.EffectiveSensitivityDbm > resInBand.NominalSensitivityDbm, "Blocked sensitivity must degrade relative to nominal");

            // 3. Far out-of-band blocker at 16500 MHz must be heavily rejected by the 8-12 GHz 5th-order BPF!
            var oobOnly = new List<BlockerSource>
            {
                new() { Id = "b_oob", Name = "OOB", FreqMhz = 16500.0, PowerDbm = 0.0, Enabled = true }
            };
            var resOob = BlockerEngine.Analyze(proj, oobOnly);
            Assert(resOob.Traces[0].TotalPreselectorRejDb > 40.0,
                $"8-12 GHz 5th-order BPF must reject 16.5 GHz blocker by >40 dB, got {resOob.Traces[0].TotalPreselectorRejDb:F1} dB");
            Assert(resOob.BlockingDesenseDb < 0.05 && resOob.Severity == BlockerSeverity.Clean,
                $"Rejected 16.5 GHz blocker should leave LNA clean, got desense={resOob.BlockingDesenseDb:F3} dB, sev={resOob.Severity}");

            // 4. Persistence roundtrip of Blockers inside ProjectAnalysisSettings
            proj.AnalysisSettings = new ProjectAnalysisSettings { Blockers = twoTone };
            string tmp = Path.Combine(Path.GetTempPath(), $"rfp_blk_{Guid.NewGuid():N}.rfp.json");
            try
            {
                ProjectStorage.SaveProject(tmp, proj);
                var reloaded = ProjectStorage.LoadProject(tmp);
                Assert(reloaded.AnalysisSettings?.Blockers?.Count == 2
                    && Math.Abs(reloaded.AnalysisSettings.Blockers[0].FreqMhz - 10500.0) < 1e-6
                    && Math.Abs(reloaded.AnalysisSettings.Blockers[1].PowerDbm - (-10.0)) < 1e-6,
                    "ProjectAnalysisSettings.Blockers must round-trip cleanly through JSON storage");
            }
            finally { try { File.Delete(tmp); } catch { } }
        });

        RunTest("v120_library_cover_freq_mhz_sqlite_and_inmemory_query", () =>
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), $"rfp_lib_cov_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            try
            {
                var db = new LibraryDatabase(Path.Combine(tmpDir, "lib.db"), tmpDir);
                var lowLna = new LibraryEntry
                {
                    Id = "e-low", Vendor = "TestVendor", FreqRange = "100-2000 MHz",
                    Stage = new Stage { Kind = StageKind.Amplifier, Name = "IF LNA", PartNumber = "LNA-2G", GainDb = 20, NfDb = 1.2 }
                };
                var xBandLna = new LibraryEntry
                {
                    Id = "e-x", Vendor = "TestVendor", FreqRange = "8-12 GHz",
                    Stage = new Stage { Kind = StageKind.Amplifier, Name = "X-Band LNA", PartNumber = "LNA-X", GainDb = 22, NfDb = 1.5 }
                };
                var wideLna = new LibraryEntry
                {
                    Id = "e-wide", Vendor = "TestVendor", FreqRange = "2-18 GHz",
                    Stage = new Stage { Kind = StageKind.Amplifier, Name = "Wide LNA", PartNumber = "LNA-W", GainDb = 18, NfDb = 2.2 }
                };
                db.UpsertEntry(lowLna);
                db.UpsertEntry(xBandLna);
                db.UpsertEntry(wideLna);

                var q10g = db.Query(new LibraryQuery { CoverFreqMhz = 10000.0 });
                Assert(q10g.Items.Count == 2 && q10g.Items.Any(e => e.Id == "e-x") && q10g.Items.Any(e => e.Id == "e-wide"),
                    $"SQLite CoverFreqMhz=10000 must match 8-12 GHz & 2-18 GHz only, got {q10g.Items.Count}");

                var q1g = db.Query(new LibraryQuery { CoverFreqMhz = 1000.0 });
                Assert(q1g.Items.Count == 1 && q1g.Items[0].Id == "e-low",
                    $"SQLite CoverFreqMhz=1000 must match 100-2000 MHz only, got {q1g.Items.Count}");

                // In-memory fallback parity
                var memLib = new ComponentLibrary { Entries = [lowLna, xBandLna, wideLna] };
                var m10g = memLib.Query(new LibraryQuery { CoverFreqMhz = 10000.0 });
                Assert(m10g.Items.Count == 2 && m10g.Items.All(e => e.Id != "e-low"),
                    $"In-memory CoverFreqMhz=10000 must match SQLite behavior, got {m10g.Items.Count}");
            }
            finally { try { Directory.Delete(tmpDir, true); } catch { } }
        });

        RunTest("v120_astra_p1_to_p6_and_u3_physics_and_yield_regression", () =>
        {
            // P1: Cascaded multi-mixer spur propagation (M1 2*IF+LO1=1100 MHz -> M2 -LO2(51)=1049 MHz inside 1046-1056 MHz)
            var tx2 = Presets.BlankChain();
            tx2.Config.Direction = ChainDirection.Transmit;
            tx2.Config.CenterFreqMhz = 100.0;
            tx2.Config.BandwidthMhz = 10.0;
            tx2.Config.InputPowerDbm = -10.0;
            tx2.Config.TargetMaxSpurDbc = -65.0;
            tx2.Stages =
            [
                new Stage
                {
                    Id = "m1", Name = "Up1", PartNumber = "MX1", Kind = StageKind.Mixer,
                    GainDb = -8.0, NfDb = 8.0, Oip3Dbm = 20.0, Op1dbDbm = 10.0,
                    Mixer = new MixerSpec { Mode = MixerMode.UpConvert, LoFreqMhz = 900.0, LoDriveDbm = 13.0, SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced) }
                },
                new Stage
                {
                    Id = "m2", Name = "Up2", PartNumber = "MX2", Kind = StageKind.Mixer,
                    GainDb = -8.0, NfDb = 8.0, Oip3Dbm = 20.0, Op1dbDbm = 10.0,
                    Mixer = new MixerSpec { Mode = MixerMode.UpConvert, LoFreqMhz = 51.0, LoDriveDbm = 13.0, SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced) }
                }
            ];
            var evTx2 = CascadeEngine.EvaluateChain(tx2);
            var cascHits = SpurEngine.AnalyzeCascadedChainSpurs(tx2, evTx2, maxOrder: 7, targetMaxSpurDbc: -65.0);
            Assert(cascHits.Count > 0 && cascHits.Any(h => h.InFinalPassband && Math.Abs(h.SpurCenterMhz - 1049.0) < 2.0 && h.LevelDbc > -60.0),
                $"P1 must detect cascaded 1049 MHz spur around -54 dBc, got count={cascHits.Count}, top={(cascHits.FirstOrDefault()?.LevelDbc ?? -999):F1} dBc");
            var (hasMx, worstSpur) = CascadeEngine.ComputeWorstChainSpurDbc(tx2, evTx2, 7, -65.0);
            Assert(hasMx && worstSpur.HasValue && worstSpur.Value > -65.0,
                $"P1 chain spur compliance must fail (> -65 dBc), got {worstSpur}");

            // Inserting an interstage BPF (990-1010 MHz, 60 dB rej) between M1 and M2 must suppress the 1100 MHz spur
            tx2.Stages.Insert(1, new Stage
            {
                Id = "bpf", Name = "Interstage BPF", PartNumber = "BPF-1G", Kind = StageKind.Filter,
                GainDb = -2.0, NfDb = 2.0, FilterType = FilterType.BandPass,
                FilterPassbandStartMhz = 990.0, FilterPassbandStopMhz = 1010.0, FilterOrder = 5, FilterRejectionDb = 60.0
            });
            var evTx2Flt = CascadeEngine.EvaluateChain(tx2);
            var cascHitsFlt = SpurEngine.AnalyzeCascadedChainSpurs(tx2, evTx2Flt, maxOrder: 7, targetMaxSpurDbc: -65.0);
            double topAfterBpf = cascHitsFlt.FirstOrDefault()?.LevelDbc ?? -200.0;
            Assert(topAfterBpf < -80.0, $"Interstage BPF must attenuate cascaded 1100 MHz spur below -80 dBc, got {topAfterBpf:F1}");

            // P2: Exact Rapp binary-search system OP1dB matches actual 1.0 dB compression point (2x +10 dB amps, OP1dB=10 & 20 dBm => 18.495 dBm)
            var p2 = Presets.BlankChain();
            p2.Config.EnableCompressionPropagation = true;
            p2.Stages =
            [
                new Stage { Id = "a1", Name = "A1", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 2.0, Op1dbDbm = 10.0, Oip3Dbm = 25.0 },
                new Stage { Id = "a2", Name = "A2", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 3.0, Op1dbDbm = 20.0, Oip3Dbm = 35.0 }
            ];
            var evP2 = CascadeEngine.EvaluateChain(p2);
            AssertNear(evP2.Summary.TotalOp1dbDbm!.Value, 18.495, 0.02, "P2 exact Rapp OP1dB must be ~18.495 dBm (not 16.99 dBm)");
            // Verify exact 1.000 dB compression at Pin = TotalIp1dbDbm
            p2.Config.InputPowerDbm = evP2.Summary.TotalIp1dbDbm!.Value;
            var evP2AtIp1 = CascadeEngine.EvaluateChain(p2);
            double actualComp = (p2.Config.InputPowerDbm + evP2.Summary.TotalGainDb) - evP2AtIp1.Summary.OutputPowerDbm;
            AssertNear(actualComp, 1.0, 1e-3, "P2 actual compression at Pin=TotalIp1dbDbm must equal 1.000 dB");

            // P3: Lossless reflective passive S2P (S11=0.8, S21=0.6, S12=0.6, S22=-0.8) must have 0 dB intrinsic thermal NF
            var p3 = Presets.BlankChain();
            p3.Config.CenterFreqMhz = 1000.0;
            p3.Config.TemperatureK = 290.0;
            p3.Config.FollowS2pInCascade = true;
            p3.Stages = [new Stage { Id = "pas1", Name = "Reflective", Kind = StageKind.Filter, GainDb = 0.0, NfDb = 0.0 }];
            string losslessS2p = "# MHz S RI R 50\n500 0.8 0 0.6 0 0.6 0 -0.8 0\n1500 0.8 0 0.6 0 0.6 0 -0.8 0\n";
            var tsLossless = Touchstone2Port.Parse("lossless.s2p", losslessS2p);
            var evP3 = CascadeEngine.EvaluateChain(p3, new Dictionary<string, Touchstone2Port> { ["pas1"] = tsLossless });
            AssertNear(evP3.Stages[0].StageGainDb, -4.437, 0.01, "P3 lossless reflective S21 must be -4.437 dB");
            AssertNear(evP3.Stages[0].StageNfDb, 0.0, 0.01, "P3 lossless reflective passive S2P must have ~0 dB intrinsic thermal NF");

            // P4: Table-driven LO leakage (m=0) decoupled from mixer conversion gain (matches Henderson -22 dBm at CG=0 dB)
            var l13 = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            double loDbcCg0 = l13.EvaluateOperatingDbc(0, 1, rfInputDbm: -10.0, loDriveDbm: 13.0, conversionGainDb: 0.0);
            double absLeakDbm = (-10.0 + 0.0) + loDbcCg0;
            AssertNear(absLeakDbm, -22.0, 1e-6, $"P4 LO leakage absolute power must stay -22 dBm at CG=0 dB, got {absLeakDbm:F2}");

            // P5: Monte Carlo joint yield enforces TargetMinOp1dbDbm
            var p5 = Presets.BlankChain();
            p5.Config.Direction = ChainDirection.Transmit;
            p5.Config.TargetMinOp1dbDbm = 30.0;
            p5.Stages = [new Stage { Id = "pa1", Name = "PA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 4.0, Oip3Dbm = 40.0, Op1dbDbm = 25.0, GainTolDb = 0.0, NfTolDb = 0.0, Oip3TolDb = 0.0 }];
            var mcCfg = new MonteCarloConfig { Iterations = 60, TargetMinGainDb = null, TargetMaxNfDb = null, TargetMinOip3Dbm = null, TargetMinPoutDbm = null, TargetMinOp1dbDbm = 30.0 };
            var mcRes = MonteCarloEngine.Run(p5, mcCfg);
            AssertNear(mcRes.Op1dbYieldPct, 0.0, 1e-6, "P5 OP1dB yield must be 0% when 25 dBm < 30 dBm");
            AssertNear(mcRes.YieldPct, 0.0, 1e-6, "P5 joint yield must reflect OP1dB failure (0%)");

            // P6: PAE reports true negative value when Pout < Pin (not silently clamped to 0%)
            var p6 = Presets.BlankChain();
            p6.Config.Direction = ChainDirection.Transmit;
            p6.Config.InputPowerDbm = 0.0;
            p6.Stages = [new Stage { Id = "loss1", Name = "Lossy", Kind = StageKind.Amplifier, GainDb = -10.0, NfDb = 10.0, DcVoltageV = 1.0, DcCurrentMa = 10.0 }];
            var evP6 = CascadeEngine.EvaluateChain(p6);
            Assert(evP6.Summary.PaePct.HasValue && evP6.Summary.PaePct.Value < -8.0 && evP6.Summary.PaePct.Value > -10.0,
                $"P6 PAE must report ~-9% instead of clamping to 0%, got {evP6.Summary.PaePct}");

            // U3: S-parameter VSWR reflection clamp relaxed from 0.99 to 0.999 (|S11|=0.995 => VSWR=399:1)
            var u3 = Presets.BlankChain();
            u3.Config.CenterFreqMhz = 1000.0;
            u3.Stages = [new Stage { Id = "hiRef", Name = "HiRef", Kind = StageKind.Filter, GainDb = -20.0, NfDb = 20.0 }];
            string hiRefS2p = "# MHz S RI R 50\n900 0.995 0 0.01 0 0.01 0 0.995 0\n1100 0.995 0 0.01 0 0.01 0 0.995 0\n";
            var tsHiRef = Touchstone2Port.Parse("hiref.s2p", hiRefS2p);
            var evU3 = CascadeEngine.EvaluateChain(u3, new Dictionary<string, Touchstone2Port> { ["hiRef"] = tsHiRef });
            var spU3 = SParamEngine.SweepSParameters(u3, evU3, new Dictionary<string, Touchstone2Port> { ["hiRef"] = tsHiRef }, null, 950.0, 1050.0, 11);
            AssertNear(spU3.MaxVswrIn, 399.0, 0.5, $"U3 |S11|=0.995 must yield VSWR=399:1 (not clamped 199:1), got {spU3.MaxVswrIn:F2}");
        });

        RunTest("v120_modulation_evm_engine_bathtub_papr_clipping_pn_spur_and_persistence", () =>
        {
            // 1. Pure thermal noise limit: linear amp at low Pin => EVM_thermal == 10^(-SNR/20) * 100%
            var rx = Presets.BlankChain();
            rx.Config.CenterFreqMhz = 2400.0;
            rx.Config.BandwidthMhz = 20.0;
            rx.Config.InputPowerDbm = -70.0;
            rx.Stages = [new Stage { Id = "lna", Name = "LNA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 2.0, Oip3Dbm = 45.0, Op1dbDbm = 30.0 }];
            var evRx = CascadeEngine.EvaluateChain(rx);
            var cfg = ModulationEvmConfig.FromPreset(ModulationPreset.Qam256Ofdm, isTransmit: false);
            cfg.SourceEvmPct = 0.0;
            cfg.EqualizerEnabled = true;
            var res = EvmEngine.EvaluateLink(rx, evRx, cfg);
            double expectedThermalPct = Math.Pow(10.0, -evRx.Summary.SnrOutDb / 20.0) * 100.0;
            AssertNear(res.ThermalEvmPct, expectedThermalPct, 0.02, $"Thermal EVM must equal 10^(-SNR/20)*100% ({expectedThermalPct:F2}%), got {res.ThermalEvmPct:F2}%");
            Assert(res.DominantSourceKey == "thermal", $"At -70 dBm thermal noise must dominate, got {res.DominantSourceKey}");

            // 2. Higher PAPR (11 dB OFDM vs 3.5 dB QPSK) at same average backoff near OP1dB produces strictly higher clipping EVM
            var pa = Presets.BlankChain();
            pa.Config.Direction = ChainDirection.Transmit;
            pa.Config.CenterFreqMhz = 3500.0;
            pa.Config.BandwidthMhz = 100.0;
            pa.Config.InputPowerDbm = 3.0; // Pout_avg = 23 dBm, 7 dB OBO below 30 dBm OP1dB
            pa.Stages = [new Stage { Id = "pa", Name = "PA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 5.0, Oip3Dbm = 42.0, Op1dbDbm = 30.0 }];
            var evPa = CascadeEngine.EvaluateChain(pa);
            var cfgLowPapr = ModulationEvmConfig.FromPreset(ModulationPreset.QpskSc, isTransmit: true);
            var cfgHighPapr = ModulationEvmConfig.FromPreset(ModulationPreset.Qam1024Ofdm, isTransmit: true);
            var evmLowPapr = EvmEngine.EvaluateLink(pa, evPa, cfgLowPapr);
            var evmHighPapr = EvmEngine.EvaluateLink(pa, evPa, cfgHighPapr);
            Assert(evmHighPapr.NonlinearEvmPct > evmLowPapr.NonlinearEvmPct * 1.5,
                $"11 dB PAPR OFDM must incur significantly higher nonlinear EVM than 4 dB QPSK ({evmHighPapr.NonlinearEvmPct:F2}% vs {evmLowPapr.NonlinearEvmPct:F2}%)");

            // 3. Classic Bathtub Curve: minimum EVM lies strictly between low-Pin thermal wall and high-Pin nonlinear wall
            var bt = EvmEngine.SweepEvmVsPin(pa, evPa, cfgHighPapr, -60.0, 15.0, 41);
            Assert(bt.Points.Count == 41, "Expected 41 bathtub points");
            Assert(bt.MinEvmPct < bt.Points[0].TotalEvmPct && bt.MinEvmPct < bt.Points[^1].TotalEvmPct,
                $"Bathtub minimum ({bt.MinEvmPct:F2}%) must be strictly lower than both ends ({bt.Points[0].TotalEvmPct:F2}%, {bt.Points[^1].TotalEvmPct:F2}%)");
            Assert(bt.BestPinDbm > -55.0 && bt.BestPinDbm < 10.0, $"Optimal Pin should sit in interior sweet spot, got {bt.BestPinDbm:F1} dBm");

            // 4. Multi-stage chain produces per-stage cumulative progression & .rfp.json round-trips ModulationEvmConfig
            var fullRx = Presets.DualConversion20StageRx();
            var evFull = CascadeEngine.EvaluateChain(fullRx);
            var resFull = EvmEngine.EvaluateLink(fullRx, evFull, cfgHighPapr);
            Assert(resFull.StageProgression.Count == fullRx.Stages.Count, "Stage progression must cover every chain stage");
            Assert(resFull.Breakdown.Count == 6, "Expected 6 EVM error sources");
            AssertNear(resFull.Breakdown.Sum(b => b.PowerSharePct), 100.0, 0.5, "EVM power shares must sum to 100%");

            fullRx.AnalysisSettings = new ProjectAnalysisSettings { ModulationEvm = cfgHighPapr.Clone() };
            string tmpPath = Path.Combine(AppContext.BaseDirectory, $"_tmp_evm_{Guid.NewGuid():N}.rfp.json");
            try
            {
                ProjectStorage.SaveProject(tmpPath, fullRx);
                var reloaded = ProjectStorage.LoadProject(tmpPath);
                Assert(reloaded.AnalysisSettings?.ModulationEvm != null
                    && reloaded.AnalysisSettings.ModulationEvm.Preset == ModulationPreset.Qam1024Ofdm
                    && Math.Abs(reloaded.AnalysisSettings.ModulationEvm.PaprDb - 11.0) < 1e-6,
                    "ModulationEvmConfig must round-trip cleanly in .rfp.json");
            }
            finally { try { File.Delete(tmpPath); } catch { } }
        });

        RunTest("v120_constellation_synthesis_determinism_evm_closure_and_distortion_geometry", () =>
        {
            // 1. All presets + Custom resolve expected order, unit ideal energy E[|s|^2]=1, deterministic samples, and RMS EVM closure
            var rx = Presets.DualConversion20StageRx();
            var evRx = CascadeEngine.EvaluateChain(rx);
            var expectedCounts = new (ModulationPreset Preset, int Order, int Samples, bool IsSc)[]
            {
                (ModulationPreset.QpskSc, 4, 1024, true),
                (ModulationPreset.Qam16Sc, 16, 1536, true),
                (ModulationPreset.Qam64Ofdm, 64, 2048, false),
                (ModulationPreset.Qam256Ofdm, 256, 2560, false),
                (ModulationPreset.Qam1024Ofdm, 1024, 3072, false),
                (ModulationPreset.Qam4096Ofdm, 4096, 4096, false),
            };
            foreach (var (preset, order, expectedPts, isSc) in expectedCounts)
            {
                var cfg = ModulationEvmConfig.FromPreset(preset, isTransmit: false);
                var evm = EvmEngine.EvaluateLink(rx, evRx, cfg);
                var c1 = EvmEngine.SynthesizeConstellation(rx, evRx, evm);
                var c2 = EvmEngine.SynthesizeConstellation(rx, evRx, evm);

                Assert(c1.Order == order && c1.Samples.Count == expectedPts && c1.IsSingleCarrier == isSc,
                    $"Preset {preset}: expected Order={order}, Samples={expectedPts}, SC={isSc}; got {c1.Order}/{c1.Samples.Count}/{c1.IsSingleCarrier}");
                double avgEnergy = c1.IdealSymbols.Average(s => s.I * s.I + s.Q * s.Q);
                AssertNear(avgEnergy, 1.0, 1e-6, $"Preset {preset}: ideal symbol average energy must be 1.0, got {avgEnergy:F6}");
                AssertNear(c1.SampledEvmPct, evm.TotalEvmPct, 0.05,
                    $"Preset {preset}: constellation RMS EVM ({c1.SampledEvmPct:F3}%) must close to analytical ({evm.TotalEvmPct:F3}%)");
                AssertNear(c1.MerDb, -evm.TotalEvmDb, 0.1, $"Preset {preset}: MER must match -EVM(dB)");
                Assert(c1.Samples[0] == c2.Samples[0] && c1.Samples[^1] == c2.Samples[^1] && c1.ErrorCount == c2.ErrorCount,
                    $"Preset {preset}: constellation synthesis must be bit-deterministic");
            }

            // 2. Phase-noise dominant chain produces tangential circular arcs (tangential error >> radial error)
            var pnChain = Presets.BlankChain();
            pnChain.Config.CenterFreqMhz = 10000.0;
            pnChain.Config.BandwidthMhz = 20.0;
            pnChain.Config.InputPowerDbm = -20.0;
            pnChain.Stages =
            [
                new Stage
                {
                    Id = "mx_pn", Name = "Mixer", Kind = StageKind.Mixer, GainDb = -6.0, NfDb = 7.0,
                    Oip3Dbm = 30.0, Op1dbDbm = 20.0,
                    Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 11000.0, LoDriveDbm = 13.0 }
                }
            ];
            var badLo = new PhaseNoiseConfig
            {
                StageId = "mx_pn",
                CarrierFreqMhz = 11000.0,
                Profile =
                [
                    new PhaseNoisePoint(1e3, -65.0),
                    new PhaseNoisePoint(1e4, -72.0),
                    new PhaseNoisePoint(1e5, -82.0),
                    new PhaseNoisePoint(1e6, -95.0),
                    new PhaseNoisePoint(1e7, -110.0)
                ]
            };
            pnChain.PhaseNoiseProfiles = [badLo];
            var evPn = CascadeEngine.EvaluateChain(pnChain);
            var cfgPn = ModulationEvmConfig.FromPreset(ModulationPreset.QpskSc, isTransmit: false);
            cfgPn.SourceEvmPct = 0.0;
            var resPn = EvmEngine.EvaluateLink(pnChain, evPn, cfgPn, phaseNoiseProfiles: pnChain.PhaseNoiseProfiles);
            var constPn = EvmEngine.SynthesizeConstellation(pnChain, evPn, resPn);
            Assert(constPn.DominantDistortionKey == "phasenoise", $"Expected phase-noise dominance, got {constPn.DominantDistortionKey}");
            double sumRad = 0.0, sumTan = 0.0;
            foreach (var pt in constPn.Samples)
            {
                double rIdeal = Math.Sqrt(pt.IdealI * pt.IdealI + pt.IdealQ * pt.IdealQ);
                double uI = pt.IdealI / rIdeal, uQ = pt.IdealQ / rIdeal;
                double eI = pt.RxI - pt.IdealI, eQ = pt.RxQ - pt.IdealQ;
                sumRad += Math.Abs(eI * uI + eQ * uQ);
                sumTan += Math.Abs(-eI * uQ + eQ * uI);
            }
            Assert(sumTan > sumRad * 2.5, $"Phase-noise constellation must stretch tangentially (tan={sumTan:F2} vs rad={sumRad:F2})");

            // 3. 16-QAM SC near OP1dB exhibits genuine outer-corner radial compression inward
            var scPa = Presets.BlankChain();
            scPa.Config.Direction = ChainDirection.Transmit;
            scPa.Config.CenterFreqMhz = 3500.0;
            scPa.Config.BandwidthMhz = 20.0;
            scPa.Config.InputPowerDbm = 8.0; // Pout_avg = 28 dBm, 2 dB below 30 dBm OP1dB
            scPa.Stages = [new Stage { Id = "pa1", Name = "PA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 4.0, Oip3Dbm = 45.0, Op1dbDbm = 30.0 }];
            var evSc = CascadeEngine.EvaluateChain(scPa);
            var cfg16 = ModulationEvmConfig.FromPreset(ModulationPreset.Qam16Sc, isTransmit: true);
            cfg16.SourceEvmPct = 0.0;
            var res16 = EvmEngine.EvaluateLink(scPa, evSc, cfg16);
            var const16 = EvmEngine.SynthesizeConstellation(scPa, evSc, res16);
            double maxIdealR = const16.IdealSymbols.Max(s => Math.Sqrt(s.I * s.I + s.Q * s.Q));
            var cornerPts = const16.Samples.Where(p => Math.Sqrt(p.IdealI * p.IdealI + p.IdealQ * p.IdealQ) > maxIdealR - 0.05).ToList();
            double meanCornerDr = cornerPts.Average(p => Math.Sqrt(p.RxI * p.RxI + p.RxQ * p.RxQ) - Math.Sqrt(p.IdealI * p.IdealI + p.IdealQ * p.IdealQ));
            Assert(meanCornerDr < -0.005, $"16-QAM SC outer corners near OP1dB must compress inward, got mean dR={meanCornerDr:F4}");

            // 4. Higher thermal noise yields strictly higher hard-decision SER
            var noisyRx = Presets.BlankChain();
            noisyRx.Config.CenterFreqMhz = 2400.0;
            noisyRx.Config.BandwidthMhz = 20.0;
            noisyRx.Config.InputPowerDbm = -82.0; // Very low SNR -> significant 256-QAM symbol errors
            noisyRx.Stages = [new Stage { Id = "lna", Name = "LNA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 8.0, Oip3Dbm = 40.0, Op1dbDbm = 25.0 }];
            var evNoisy = CascadeEngine.EvaluateChain(noisyRx);
            var cfg256 = ModulationEvmConfig.FromPreset(ModulationPreset.Qam256Ofdm, isTransmit: false);
            var resNoisy = EvmEngine.EvaluateLink(noisyRx, evNoisy, cfg256);
            var constNoisy = EvmEngine.SynthesizeConstellation(noisyRx, evNoisy, resNoisy);
            Assert(constNoisy.ErrorCount > 0 && constNoisy.EstimatedSer > 0.01,
                $"Deep thermal noise must trigger hard-decision SER > 1%, got {constNoisy.ErrorCount} errors ({constNoisy.EstimatedSer:P2})");

            // 5. Analytical AWGN QAM SER is strictly monotonic with order & zero-error formatting never inverts bounds
            double ser64 = EvmEngine.ComputeAnalyticalQamSer(64, 0.05);
            double ser256 = EvmEngine.ComputeAnalyticalQamSer(256, 0.05);
            double ser1024 = EvmEngine.ComputeAnalyticalQamSer(1024, 0.05);
            double ser4096 = EvmEngine.ComputeAnalyticalQamSer(4096, 0.05);
            Assert(ser64 > 1e-6 && ser64 < ser256 && ser256 < ser1024 && ser1024 < ser4096,
                $"Analytical QAM SER must increase monotonically with order (got 64={ser64:E2}, 256={ser256:E2}, 1024={ser1024:E2}, 4096={ser4096:E2})");
            var cleanQpsk = EvmEngine.SynthesizeConstellation(rx, evRx, EvmEngine.EvaluateLink(rx, evRx, ModulationEvmConfig.FromPreset(ModulationPreset.QpskSc)));
            var clean64 = EvmEngine.SynthesizeConstellation(rx, evRx, EvmEngine.EvaluateLink(rx, evRx, ModulationEvmConfig.FromPreset(ModulationPreset.Qam64Ofdm)));
            Assert(EvmEngine.FormatSerDisplay(cleanQpsk) == "SER < 1e-12", $"Expected QPSK zero-error SER < 1e-12, got {EvmEngine.FormatSerDisplay(cleanQpsk)}");
            Assert(EvmEngine.FormatSerDisplay(clean64).StartsWith("SER ~", StringComparison.Ordinal),
                $"Expected 64-QAM at ~5.15% EVM to show analytical ~SER, got {EvmEngine.FormatSerDisplay(clean64)}");
        });
    }
}
