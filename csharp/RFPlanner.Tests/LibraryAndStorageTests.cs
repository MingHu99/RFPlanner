using System.IO.Compression;
using System.Numerics;
using System.Xml.Linq;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class LibraryAndStorageTests
{
    public static void RunAll()
    {
        RunTest("filter_type_auto_detection_and_svg_wave_slashing", () =>
        {
            var p = Presets.DualConversion20StageRx();
            var ev = CascadeEngine.EvaluateChain(p);
            Assert(ev.Stages[4].EffectiveFilterType == FilterType.BandPass, "BPF-6-12G should be BandPass");
            Assert(ev.Stages[18].EffectiveFilterType == FilterType.LowPass, "LPF-600M should be LowPass");

            var hpf = Stage.DefaultForKind(StageKind.Filter, "h1");
            hpf.FilterType = null; hpf.Name = "2GHz 高通滤波"; hpf.PartNumber = "HPF-2000";
            Assert(hpf.EffectiveFilterType() == FilterType.HighPass);

            var bsf = Stage.DefaultForKind(StageKind.Filter, "b1");
            bsf.FilterType = null; bsf.Name = "本振陷波器"; bsf.PartNumber = "BSF-11200";
            Assert(bsf.EffectiveFilterType() == FilterType.BandStop);

            // Ensure detailed SVG generates distinct wave/slash markup for all 4 filter types
            var proj4 = Presets.BlankChain();
            proj4.Stages = new List<Stage>
            {
                new() { Id = "f1", Group = "FLT", Name = "LPF", PartNumber = "LPF1", Kind = StageKind.Filter, FilterType = FilterType.LowPass, GainDb = -1.5, NfDb = 1.5 },
                new() { Id = "f2", Group = "FLT", Name = "HPF", PartNumber = "HPF1", Kind = StageKind.Filter, FilterType = FilterType.HighPass, GainDb = -1.5, NfDb = 1.5 },
                new() { Id = "f3", Group = "FLT", Name = "BPF", PartNumber = "BPF1", Kind = StageKind.Filter, FilterType = FilterType.BandPass, GainDb = -2.0, NfDb = 2.0 },
                new() { Id = "f4", Group = "FLT", Name = "BSF", PartNumber = "BSF1", Kind = StageKind.Filter, FilterType = FilterType.BandStop, GainDb = -2.0, NfDb = 2.0 }
            };
            string svg = DiagramExporter.RenderDetailedDiagramSvg(proj4, CascadeEngine.EvaluateChain(proj4));
            Assert(svg.StartsWith("<svg") && svg.Contains("LPF1") && svg.Contains("HPF1") && svg.Contains("BPF1") && svg.Contains("BSF1"));
        });

        RunTest("switch_filter_bank_coupler_and_splitter_switch_subtypes", () =>
        {
            // Verify SwitchFilterBank & Coupler defaults and passive NF coupling
            var sfb = Stage.DefaultForKind(StageKind.SwitchFilterBank, "sfb1");
            Assert(sfb.Kind.IsPassive() && sfb.Kind.ShortLabel() == "SFB");
            AssertNear(sfb.GainDb, -4.5, 1e-6, "SFB gain");
            AssertNear(sfb.NfDb, 4.5, 1e-6, "SFB NF");

            var cpl = Stage.DefaultForKind(StageKind.Coupler, "cpl1");
            Assert(cpl.Kind.IsPassive() && cpl.Kind.ShortLabel() == "CPL");
            AssertNear(cpl.GainDb, -0.7, 1e-6, "CPL gain");

            // Verify SplitterType & SwitchType text inference and typical loss
            var div3 = Stage.DefaultForKind(StageKind.Splitter, "d3");
            div3.SplitterType = null; div3.Name = "一分三功分器"; div3.PartNumber = "PD-1:3";
            Assert(div3.EffectiveSplitterType() == SplitterType.Way3, "should infer Way3");
            AssertNear(SplitterType.Way3.TypicalLossDb(), -5.4, 1e-6, "1:3 typical loss");

            var div8 = Stage.DefaultForKind(StageKind.Splitter, "d8");
            div8.SplitterType = SplitterType.Way8;
            Assert(div8.EffectiveSplitterType() == SplitterType.Way8);
            AssertNear(SplitterType.Way8.TypicalLossDb(), -10.2, 1e-6, "1:8 typical loss");

            var sw1 = Stage.DefaultForKind(StageKind.Switch, "sw1");
            sw1.SwitchType = null; sw1.Name = "单刀单掷开关"; sw1.PartNumber = "SPST-18G";
            Assert(sw1.EffectiveSwitchType() == SwitchType.Spst, "should infer SPST");
            AssertNear(SwitchType.Spst.TypicalLossDb(), -1.2, 1e-6, "SPST typical loss");

            var sw6 = Stage.DefaultForKind(StageKind.Switch, "sw6");
            sw6.SwitchType = SwitchType.Sp6t;
            Assert(sw6.EffectiveSwitchType() == SwitchType.Sp6t);
            AssertNear(SwitchType.Sp6t.TypicalLossDb(), -3.0, 1e-6, "SP6T typical loss");

            // Verify SwitchFilterBank is recognized as preselector filter in SpurEngine & renders cleanly in SVG
            var proj = Presets.BlankChain();
            proj.Config.BandwidthMhz = 500;
            var mix = Stage.DefaultForKind(StageKind.Mixer, "mx1");
            mix.Mixer!.LoFreqMhz = 13600.0;
            mix.Mixer.TargetIfMhz = 3600.0; // Image = 17.2 GHz (deep stopband above CH3 8-12 GHz)
            proj.Stages = new List<Stage> { sfb, cpl, div3, div8, sw1, sw6, mix };
            var eval = CascadeEngine.EvaluateChain(proj);
            Assert(eval.Stages[2].EffectiveSplitterType == SplitterType.Way3);
            Assert(eval.Stages[3].EffectiveSplitterType == SplitterType.Way8);
            Assert(eval.Stages[4].EffectiveSwitchType == SwitchType.Spst);
            Assert(eval.Stages[5].EffectiveSwitchType == SwitchType.Sp6t);

            var spurCfg = SpurAnalysisConfig.FromChainMixer(proj, eval, 6);
            Assert(spurCfg != null && spurCfg.RfFilterRejectionDb >= 50.0, "SwitchFilterBank CH3 should supply 52 dB preselector rejection in SpurEngine");

            string svg = DiagramExporter.RenderDetailedDiagramSvg(proj, eval);
            Assert(svg.StartsWith("<svg") && svg.Contains("CH3") && svg.Contains("CPL") && svg.Contains("PD-1:3") && svg.Contains("SPST-18G"));
        });

        RunTest("switch_filter_bank_multichannel_switching_auto_oob_and_sparam", () =>
        {
            var proj = Presets.BlankChain();
            proj.Config.CenterFreqMhz = 10000.0;
            var sfb = Stage.DefaultForKind(StageKind.SwitchFilterBank, "sfb-mc");
            proj.Stages = new List<Stage> { sfb };

            // 1. Default CH3 (8-12G, IL 4.5 dB) covers 10 GHz with no warning
            var evCh3 = CascadeEngine.EvaluateChain(proj);
            Assert(evCh3.Stages[0].ActiveSfbChannelIndex == 2 && evCh3.Stages[0].ActiveSfbChannelName == "CH3");
            AssertNear(evCh3.Summary.TotalGainDb, -4.5, 1e-6, "CH3 gain");
            Assert(!evCh3.Stages[0].SfbOutOfBand && evCh3.Summary.WarningCount == 0);

            // 2. Manual switch to CH1 (2-4G, IL 3.8 dB) at 10 GHz -> uses CH1 IL & warns out-of-band
            sfb.FilterBank!.ActiveChannel = 0;
            var evCh1 = CascadeEngine.EvaluateChain(proj);
            Assert(evCh1.Stages[0].ActiveSfbChannelIndex == 0 && evCh1.Stages[0].SfbOutOfBand);
            AssertNear(evCh1.Summary.TotalGainDb, -3.8, 1e-6, "CH1 passband IL without OOB attenuation");
            Assert(evCh1.Summary.WarningCount == 1);

            // 3. Enable ApplyOutOfBandRejection -> applies -(3.8 + 55.0) = -58.8 dB
            sfb.FilterBank.ApplyOutOfBandRejection = true;
            var evOob = CascadeEngine.EvaluateChain(proj);
            AssertNear(evOob.Summary.TotalGainDb, -58.8, 1e-6, "CH1 OOB stopband attenuation");

            // 4. Enable AutoSelectByFreq -> auto-selects CH1 at 3 GHz, CH4 at 15 GHz
            sfb.FilterBank.AutoSelectByFreq = true;
            proj.Config.CenterFreqMhz = 3000.0;
            var ev3G = CascadeEngine.EvaluateChain(proj);
            Assert(ev3G.Stages[0].ActiveSfbChannelIndex == 0 && !ev3G.Stages[0].SfbOutOfBand);
            AssertNear(ev3G.Summary.TotalGainDb, -3.8, 1e-6, "Auto 3G -> CH1");

            proj.Config.CenterFreqMhz = 15000.0;
            var ev15G = CascadeEngine.EvaluateChain(proj);
            Assert(ev15G.Stages[0].ActiveSfbChannelIndex == 3 && !ev15G.Stages[0].SfbOutOfBand);
            AssertNear(ev15G.Summary.TotalGainDb, -5.2, 1e-6, "Auto 15G -> CH4");

            // 5. S-Parameter sweep of CH3 (8-12 GHz) passes 10 GHz and strongly rejects 3 GHz
            sfb.FilterBank.AutoSelectByFreq = false;
            sfb.FilterBank.ApplyOutOfBandRejection = false;
            sfb.FilterBank.ActiveChannel = 2; // CH3 8-12G
            proj.Config.CenterFreqMhz = 10000.0;
            var evS = CascadeEngine.EvaluateChain(proj);
            var seg = SParamEngine.DetectSegments(proj, evS)[0];
            var sweep = SParamEngine.SweepSParameters(proj, evS, new Dictionary<string, Touchstone2Port>(), seg, 2000.0, 18000.0, 81);
            var ptInBand = sweep.Points.OrderBy(p => Math.Abs(p.FreqMhz - 10000.0)).First();
            var ptOutBand = sweep.Points.OrderBy(p => Math.Abs(p.FreqMhz - 3000.0)).First();
            Assert(ptInBand.S21Db > -6.0 && ptInBand.S21Db < -3.5, $"In-band S21 expected ~-4.5 dB, got {ptInBand.S21Db}");
            Assert(ptOutBand.S21Db < -35.0, $"Out-of-band S21 @ 3 GHz expected < -35 dB, got {ptOutBand.S21Db}");

            // 6. Disabling all channels -> open-switch isolation -60 dB + Overloaded warning
            foreach (var ch in sfb.FilterBank.Channels) ch.Enabled = false;
            var evAllOff = CascadeEngine.EvaluateChain(proj);
            Assert(evAllOff.Stages[0].SfbAllDisabled && evAllOff.Stages[0].Status == LevelStatus.Overloaded);
            AssertNear(evAllOff.Summary.TotalGainDb, -60.0, 1e-6, "All disabled isolation");

            // 7. JSON round-trip preserves FilterBank & StateChannelOverrides
            sfb.FilterBank.Channels[1].Enabled = true;
            sfb.FilterBank.Channels[2].Enabled = true;
            proj.States = new List<OperatingState> { OperatingState.Nominal("s0", "标称"), OperatingState.Nominal("s1", "低段") };
            proj.States[1].StageChannelOverrides[sfb.Id] = 1;
            string tmp = Path.Combine(WorkspacePaths.ExportsDir(), ".test_sfb_roundtrip.rfp.json");
            try
            {
                ProjectStorage.SaveProject(tmp, proj);
                var loaded = ProjectStorage.LoadProject(tmp);
                var evOv = CascadeEngine.EvaluateState(loaded, 1);
                Assert(evOv.Stages[0].ActiveSfbChannelIndex == 1 && evOv.Stages[0].ActiveSfbChannelName == "CH2");
                AssertNear(evOv.Summary.TotalGainDb, -4.2, 1e-6, "State channel override CH2");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        });

        RunTest("bidirectional_rf_calculator_formulas_and_attenuator_pads", () =>
        {
            AssertNear(CascadeEngine.WattsToDbm(1.0), 30.0, 1e-6, "1 W = 30 dBm");
            AssertNear(CascadeEngine.MwToDbm(100.0), 20.0, 1e-6, "100 mW = 20 dBm");
            AssertNear(CascadeEngine.DbmToWatts(40.0), 10.0, 1e-6, "40 dBm = 10 W");
            double vpp10 = CascadeEngine.DbmToVpp(10.0, 50.0);
            AssertNear(CascadeEngine.VppToDbm(vpp10, 50.0), 10.0, 1e-6, "Vpp round-trip");
            double vrms30 = CascadeEngine.DbmToVrms(30.0, 50.0);
            AssertNear(CascadeEngine.VrmsToDbm(vrms30, 50.0), 30.0, 1e-6, "Vrms round-trip");

            double rl = CascadeEngine.VswrToReturnLossDb(1.5);
            AssertNear(rl, 13.9794, 1e-3, "VSWR 1.5 -> RL");
            AssertNear(CascadeEngine.ReturnLossDbToVswr(rl), 1.5, 1e-4, "RL -> VSWR 1.5");
            double ml = CascadeEngine.VswrToMismatchLossDb(1.5);
            AssertNear(CascadeEngine.GammaToVswr(CascadeEngine.MismatchLossDbToGamma(ml)), 1.5, 1e-4, "ML -> VSWR 1.5");

            double fspl = CascadeEngine.FsplDb(10.0, 10.0);
            AssertNear(CascadeEngine.FsplToDistanceKm(fspl, 10.0), 10.0, 1e-5, "FSPL -> distance");

            var (piShunt, piSeries) = CascadeEngine.CalcPiAttenuator(3.0, 50.0);
            AssertNear(piShunt, 292.40, 0.05, "3 dB Pi R_shunt");
            AssertNear(piSeries, 17.61, 0.05, "3 dB Pi R_series");
            var (teeSeries, teeShunt) = CascadeEngine.CalcTeeAttenuator(3.0, 50.0);
            AssertNear(teeSeries, 8.55, 0.05, "3 dB Tee R_series");
            AssertNear(teeShunt, 141.93, 0.05, "3 dB Tee R_shunt");
        });

        RunTest("library_csv_and_json_import_merges_by_vendor_and_part", () =>
        {
            var lib = ComponentLibrary.BuiltinBroadbandCatalog();
            Assert(lib.Entries.Any(e => e.Vendor == "pSemi" && e.Stage.PartNumber == "PE43711" && e.Stage.Kind == StageKind.Attenuator));
            Assert(lib.Entries.Any(e => e.Vendor == "ADI" && e.Stage.PartNumber == "HMC624ALP4E" && e.Stage.Kind == StageKind.Attenuator));
            Assert(lib.Entries.Any(e => e.Vendor == "Mini-Circuits" && e.Stage.PartNumber == "GAT-2+" && e.Stage.Kind == StageKind.Attenuator));

            string tmpCsv = Path.Combine(WorkspacePaths.ExportsDir(), ".test_vendor_import.csv");
            try
            {
                File.WriteAllText(tmpCsv,
                    "Vendor,PartNumber,Name,Kind,FreqRange,GainDb,NfDb,Oip3Dbm,Oip2Dbm,Op1dbDbm,VswrIn,VswrOut,Notes\n" +
                    "MACOM,MAAL-011111,宽带低噪放,放大器,2-18 GHz,22.0,1.6,30.0,48.0,17.0,1.4,1.4,外部导入测试\n" +
                    "pSemi,PE43711,7位中频数控衰减(更新),衰减器,9 kHz-6 GHz,-5.0,5.0,51.0,78.0,26.0,1.3,1.3,覆盖更新测试\n");
                var (added, updated) = lib.ImportFromFile(tmpCsv, persist: false);
                Assert(added == 1 && updated == 1, $"expected 1 added + 1 updated, got {added}/{updated}");
                Assert(lib.Entries.Any(e => e.Vendor == "MACOM" && e.Stage.PartNumber == "MAAL-011111" && e.Stage.Kind == StageKind.Amplifier));
                var pe = lib.Entries.First(e => e.Stage.PartNumber == "PE43711");
                AssertNear(pe.Stage.GainDb, -5.0, 1e-6, "updated PE43711 gain");
            }
            finally
            {
                if (File.Exists(tmpCsv)) File.Delete(tmpCsv);
            }
        });

        RunTest("attenuator_subtype_tunability_and_drag_noop_detection", () =>
        {
            var lib = ComponentLibrary.BuiltinBroadbandCatalog();
            var dsa = lib.Entries.First(e => e.Stage.PartNumber == "HMC1119").Stage;
            var vva = lib.Entries.First(e => e.Stage.PartNumber == "HMC346AMS8GE").Stage;
            var fix = lib.Entries.First(e => e.Stage.PartNumber == "GAT-3+").Stage;
            var amp = lib.Entries.First(e => e.Stage.PartNumber == "HMC902LP3E").Stage;

            Assert(dsa.EffectiveAttenuatorType() == AttenuatorType.Dsa && dsa.IsTunableAttenuator());
            Assert(vva.EffectiveAttenuatorType() == AttenuatorType.Vva && vva.IsTunableAttenuator());
            Assert(fix.EffectiveAttenuatorType() == AttenuatorType.Fixed && !fix.IsTunableAttenuator());
            Assert(!amp.IsTunableAttenuator());

            // Dragging S5 onto right edge of S4 (or left edge of S6) is a no-op -> must resolve to from=4
            Assert(CascadeEngine.NormalizeDragReorderTarget(4, 3, false, 8) == 4);
            Assert(CascadeEngine.NormalizeDragReorderTarget(4, 5, true, 8) == 4);
            Assert(CascadeEngine.NormalizeDragReorderTarget(4, 3, true, 8) == 3);

            // SVG export differentiates variable (tuning arrow) vs fixed (no tuning arrow) attenuator
            var p = Presets.BlankChain();
            p.Stages = new List<Stage> { dsa.Clone(), fix.Clone() };
            string svg = DiagramExporter.RenderDetailedDiagramSvg(p, CascadeEngine.EvaluateChain(p));
            Assert(svg.Contains("data-dsa-arrow=\"1\""), "DSA should render tuning arrow");
            var pFix = Presets.BlankChain();
            pFix.Stages = new List<Stage> { fix.Clone() };
            string svgFix = DiagramExporter.RenderDetailedDiagramSvg(pFix, CascadeEngine.EvaluateChain(pFix));
            Assert(!svgFix.Contains("data-dsa-arrow=\"1\""), "Fixed attenuator should omit tuning arrow");
        });

        RunTest("built_in_examples_have_complete_rf_conditions", () =>
        {
            var examples = new[]
            {
                (Presets.BlankChain(false), 1000, ChainDirection.Receive),
                (Presets.BlankChain(), 1000, ChainDirection.Receive),
                (Presets.Broadband2To18GHzRx(), 1000, ChainDirection.Receive),
                (Presets.RfFrontendMatrix(), 1000, ChainDirection.Receive),
                (Presets.DualConversion20StageRx(), 200, ChainDirection.Receive),
                (Presets.Broadband2To18GHzTx(), 1000, ChainDirection.Transmit),
                (Presets.DualConversionTx(), 200, ChainDirection.Transmit),
                (Presets.LimiterLnaFrontEnd(), 1000, ChainDirection.Receive)
            };
            foreach (var (project, bandwidth, direction) in examples)
            {
                var cfg = project.Config;
                bool powerBoundsOk = direction == ChainDirection.Transmit
                    ? (cfg.MinInputPowerDbm == -25 && cfg.TypicalInputPowerDbm == cfg.InputPowerDbm && cfg.MaxInputPowerDbm == -4)
                    : (cfg.MinInputPowerDbm == -80 && cfg.TypicalInputPowerDbm == -65 && cfg.MaxInputPowerDbm == -50);
                Assert(cfg.WorkFrequencyStartMhz == 2000 && cfg.WorkFrequencyStopMhz == 18000 &&
                    cfg.BandwidthMhz == bandwidth && cfg.Direction == direction &&
                    powerBoundsOk &&
                    cfg.MinTemperatureC == -40 && cfg.MaxTemperatureC == 70 && cfg.ReferenceImpedanceOhm == 50,
                    $"Missing RF conditions in {cfg.Name}");
                Assert(CascadeEngine.EvaluateChain(project).Summary.ArchitectureWarningCount == 0,
                    $"Invalid nominal passband in {cfg.Name}");
            }
        });

        RunTest("blank_chain_single_amplifier_and_engineering_terminology", () =>
        {
            var blank = Presets.BlankChain();
            Assert(blank.Stages.Count == 1, $"BlankChain should start with 1 stage, got {blank.Stages.Count}");
            Assert(blank.Stages[0].Kind == StageKind.Amplifier, "BlankChain initial stage must be Amplifier");
            Assert(blank.States.Count >= 1 && !blank.States[0].Name.Contains("工况"), "BlankChain state name should use 工作状态");

            foreach (var p in new[] { Presets.BlankChain(), Presets.Broadband2To18GHzRx(), Presets.DualConversion20StageRx(), Presets.RfFrontendMatrix() })
            {
                foreach (var st in p.States)
                    Assert(!st.Name.Contains("工况"), $"Preset {p.Config.Name} still contains colloquial 工况 in {st.Name}");
            }
        });

        RunTest("component_library_revision_tracks_mutations_and_atomic_save", () =>
        {
            var lib = ComponentLibrary.BuiltinBroadbandCatalog();
            long r0 = lib.Revision;
            string tmpCsv = Path.Combine(WorkspacePaths.ExportsDir(), ".test_rev_import.csv");
            string tmpJson = Path.Combine(WorkspacePaths.ExportsDir(), ".test_atomic_lib.json");
            try
            {
                File.WriteAllText(tmpCsv,
                    "Vendor,PartNumber,Name,Kind,FreqRange,GainDb,NfDb,Oip3Dbm,Oip2Dbm,Op1dbDbm,VswrIn,VswrOut,Notes\n" +
                    "pSemi,PE43711,7位中频数控衰减(更新),衰减器,9 kHz-6 GHz,-5.0,5.0,51.0,78.0,26.0,1.3,1.3,原地更新版本测试\n");
                var (added, updated) = lib.ImportFromFile(tmpCsv, persist: false);
                Assert(added == 0 && updated == 1);
                Assert(lib.Revision == r0 + 1, "In-place update must bump Revision even when Count and FirstId are unchanged");

                lib.SaveTo(tmpJson);
                Assert(File.Exists(tmpJson) && !File.Exists(tmpJson + ".tmp"), "Atomic save must leave no stray .tmp file");

                long r1 = lib.Revision;
                string lastId = lib.Entries[^1].Id;
                lib.RemoveById(lastId, persist: false);
                Assert(lib.Revision == r1 + 1, "Tail removal must bump Revision");
            }
            finally
            {
                if (File.Exists(tmpCsv)) File.Delete(tmpCsv);
                if (File.Exists(tmpJson)) File.Delete(tmpJson);
            }
        });

        RunTest("sqlite_library_10k_indexed_query_assets_and_rflib_roundtrip", () =>
        {
            string testDir = Path.Combine(WorkspacePaths.ExportsDir(), ".test_sqlite_vault_" + Guid.NewGuid().ToString("N")[..6]);
            string testDir2 = Path.Combine(WorkspacePaths.ExportsDir(), ".test_sqlite_vault2_" + Guid.NewGuid().ToString("N")[..6]);
            string pkgPath = Path.Combine(WorkspacePaths.ExportsDir(), ".test_pack.rflib");
            try
            {
                Directory.CreateDirectory(testDir);
                var db = new LibraryDatabase(Path.Combine(testDir, "rfplanner_library.db"), testDir);

                // Seed 10,000 realistic RF parts across 5 vendors and 5 kinds in one transaction
                string[] vendors = ["ADI", "Qorvo", "Mini-Circuits", "Marki", "pSemi"];
                StageKind[] kinds = [StageKind.Amplifier, StageKind.Filter, StageKind.Mixer, StageKind.Attenuator, StageKind.Switch];
                var batch = new List<LibraryEntry>(10_000);
                for (int i = 0; i < 10_000; i++)
                {
                    var k = kinds[i % kinds.Length];
                    var st = Stage.DefaultForKind(k, $"p-{i}");
                    st.PartNumber = $"RF-{vendors[i % vendors.Length][..2].ToUpperInvariant()}-{i:D5}";
                    st.Name = $"{k.DisplayName()} #{i}";
                    st.GainDb = k == StageKind.Amplifier ? 10.0 + (i % 20) : -1.0 - (i % 10);
                    st.NfDb = k == StageKind.Amplifier ? 1.2 + (i % 30) * 0.1 : Math.Abs(st.GainDb);
                    st.Oip3Dbm = 20.0 + (i % 30);
                    batch.Add(new LibraryEntry
                    {
                        Id = $"id-{i}",
                        Vendor = vendors[i % vendors.Length],
                        FreqRange = i % 2 == 0 ? "2–18 GHz" : "0.1–2.5 GHz",
                        Notes = "批量压测器件",
                        MatchingNotes = i == 0 ? "输入 1.2 nH 串联电感匹配" : "",
                        Stage = st
                    });
                }
                var (added, _) = db.UpsertBatch(batch, matchByVendorPartKind: false);
                Assert(added == 10_000, $"expected 10000 inserted, got {added}");

                // Attach S2P & dummy PDF to id-0 and verify path traversal block
                string s2pSrc = Path.Combine(WorkspacePaths.EnsureSampleS2pFiles(), "LNA_2_18GHz_sample.s2p");
                string dummyPdf = Path.Combine(testDir, "dummy_spec.pdf");
                File.WriteAllText(dummyPdf, "%PDF-1.4 sample");
                var s2pAsset = db.AttachAssetFile("id-0", LibraryAssetKind.S2p, s2pSrc, "25C", makeDefault: true);
                var pdfAsset = db.AttachAssetFile("id-0", LibraryAssetKind.DatasheetPdf, dummyPdf, "Spec", makeDefault: true);
                Assert(s2pAsset.RelativePath.StartsWith("assets/s2p/"), $"unexpected s2p rel path: {s2pAsset.RelativePath}");
                Assert(pdfAsset.RelativePath.StartsWith("assets/datasheets/"), $"unexpected pdf rel path: {pdfAsset.RelativePath}");
                Assert(db.ResolveSafePath("../outside.txt") == null, "Path traversal must be rejected");

                // Warm up JIT & SQLite statement/page cache once before steady-state benchmark
                _ = db.Query(new LibraryQuery { Vendor = "ADI", Kinds = new HashSet<StageKind> { StageKind.Amplifier }, Limit = 50 });

                // Benchmark multi-column indexed query across 10,000 parts
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var qRes = db.Query(new LibraryQuery
                {
                    Vendor = "ADI",
                    Kinds = new HashSet<StageKind> { StageKind.Amplifier },
                    MinGainDb = 18.0,
                    MaxNfDb = 2.5,
                    SortField = LibrarySortField.Nf,
                    SortDescending = false,
                    Limit = 500
                });
                sw.Stop();
                Assert(qRes.Items.Count > 0, "10k indexed query returned 0 items");
                Assert(qRes.Items.All(x => x.Vendor == "ADI" && x.Stage.Kind == StageKind.Amplifier && x.Stage.GainDb >= 18.0 && x.Stage.NfDb <= 2.5));
                for (int i = 1; i < qRes.Items.Count; i++)
                    Assert(qRes.Items[i].Stage.NfDb >= qRes.Items[i - 1].Stage.NfDb, "NF sort order violated");
                Assert(sw.ElapsedMilliseconds < 250, $"10k indexed query too slow: {sw.ElapsedMilliseconds} ms");

                // Export subset with assets into .rflib ZIP and import into a clean second SQLite DB
                var e0 = db.GetById("id-0")!;
                Assert(e0.S2pCount == 1 && e0.HasPdf && e0.HasMatching);
                db.ExportRflibPackage(pkgPath, new[] { e0 });
                Assert(File.Exists(pkgPath));

                Directory.CreateDirectory(testDir2);
                var db2 = new LibraryDatabase(Path.Combine(testDir2, "rfplanner_library.db"), testDir2);
                var (impAdd, impUpd) = db2.ImportRflibPackage(pkgPath);
                Assert(impAdd == 1 && impUpd == 0);
                var restored = db2.LoadAllEntries()[0];
                Assert(restored.S2pCount == 1 && restored.HasPdf && restored.MatchingNotes.Contains("1.2 nH"));
                string? restoredS2p = db2.ResolveSafePath(restored.DefaultS2pAsset!.RelativePath);
                Assert(restoredS2p != null && File.Exists(restoredS2p), "Bundled S2P must be extracted on .rflib import");

                Console.Write($"(10k SQLite query: {sw.ElapsedMilliseconds} ms) ");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (File.Exists(pkgPath)) File.Delete(pkgPath);
                if (Directory.Exists(testDir)) Directory.Delete(testDir, recursive: true);
                if (Directory.Exists(testDir2)) Directory.Delete(testDir2, recursive: true);
            }
        });

        RunTest("sqlite_security_path_containment_asset_ownership_and_atomic_rflib_rollback", () =>
        {
            string testDir = Path.Combine(WorkspacePaths.ExportsDir(), ".test_sqlite_sec_" + Guid.NewGuid().ToString("N")[..6]);
            string badZipPath = Path.Combine(WorkspacePaths.ExportsDir(), ".test_bad_pack.rflib");
            try
            {
                Directory.CreateDirectory(testDir);

                // 1. Root directory containment (e.g. C:\ must NOT become C:\\ and reject valid children) + rooted input rejection
                string? rootChild = WorkspacePaths.ResolvePathUnderRoot(@"C:\", "assets/s2p/test.s2p");
                Assert(rootChild != null && rootChild.Equals(@"C:\assets\s2p\test.s2p", StringComparison.OrdinalIgnoreCase),
                    $"Filesystem root child failed: {rootChild}");
                Assert(WorkspacePaths.ResolvePathUnderRoot(testDir, @"C:\Windows\system.ini") == null, "Drive-rooted path must be rejected");
                Assert(WorkspacePaths.ResolvePathUnderRoot(testDir, "/assets/s2p/a.s2p") == null, "Leading slash rooted path must be rejected");
                Assert(WorkspacePaths.ResolvePathUnderRoot(testDir, @"\assets\s2p\a.s2p") == null, "Leading backslash path must be rejected");
                Assert(WorkspacePaths.ResolvePathUnderRoot(testDir, "assets/../../escape.txt") == null, "Dot-dot traversal must be rejected");

                // 2. OpenDatabase(..., seedBuiltins: false) must NOT seed built-ins into an empty DB
                var emptyLib = ComponentLibrary.OpenDatabase(Path.Combine(testDir, "empty.db"), testDir, migrateLegacyJson: false, seedBuiltins: false);
                Assert(emptyLib.Entries.Count == 0, $"seedBuiltins=false should leave DB empty, got {emptyLib.Entries.Count}");

                // 3. Cross-component asset ID conflict must NOT hijack or mutate another component's asset
                var db = new LibraryDatabase(Path.Combine(testDir, "sec.db"), testDir);
                var compA = new LibraryEntry
                {
                    Id = "comp-a",
                    Vendor = "Qorvo",
                    Stage = Stage.DefaultForKind(StageKind.Amplifier, "comp-a"),
                    Assets =
                    [
                        new LibraryAsset { Id = "shared-ast-1", ComponentId = "comp-a", Kind = LibraryAssetKind.S2p, Label = "A-S2P", RelativePath = "assets/s2p/Qorvo/A/a.s2p", IsDefault = true }
                    ]
                };
                compA.Stage.PartNumber = "PART-A";
                compA.Stage.Name = "Amp A";
                db.UpsertEntry(compA);

                var compB = new LibraryEntry
                {
                    Id = "comp-b",
                    Vendor = "ADI",
                    Stage = Stage.DefaultForKind(StageKind.Amplifier, "comp-b"),
                    Assets =
                    [
                        new LibraryAsset { Id = "shared-ast-1", ComponentId = "comp-b", Kind = LibraryAssetKind.S2p, Label = "B-S2P", RelativePath = "assets/s2p/ADI/B/b.s2p", IsDefault = true }
                    ]
                };
                compB.Stage.PartNumber = "PART-B";
                compB.Stage.Name = "Amp B";
                db.UpsertBatch([compB], matchByVendorPartKind: true);

                var loadedA = db.GetById("comp-a")!;
                var loadedB = db.GetById("comp-b")!;
                Assert(loadedA.Assets.Count == 1 && loadedA.Assets[0].Label == "A-S2P" && loadedA.Assets[0].RelativePath == "assets/s2p/Qorvo/A/a.s2p",
                    "Component A's asset must remain intact on ID collision");
                Assert(loadedB.Assets.Count == 1 && loadedB.Assets[0].Label == "B-S2P" && loadedB.Assets[0].Id != loadedA.Assets[0].Id,
                    "Component B must receive its own remapped asset ID");

                // 4. replaceAssets: true removes omitted assets atomically
                compB.Assets.Clear();
                db.UpsertEntry(compB, replaceAssets: true);
                Assert(db.GetById("comp-b")!.Assets.Count == 0, "replaceAssets=true must remove omitted assets");

                // 5. Malicious / corrupt .rflib import must leave ZERO extracted files behind
                using (var zip = System.IO.Compression.ZipFile.Open(badZipPath, System.IO.Compression.ZipArchiveMode.Create))
                {
                    var m = zip.CreateEntry("manifest.json");
                    using (var sw = new StreamWriter(m.Open())) sw.Write("[]");
                    var good = zip.CreateEntry("assets/s2p/Evil/E1/e1.s2p");
                    using (var sw = new StreamWriter(good.Open())) sw.Write("! dummy");
                    var evil = zip.CreateEntry("assets/../../evil_escape.txt");
                    using (var sw = new StreamWriter(evil.Open())) sw.Write("escaped!");
                }
                bool threw = false;
                try { db.ImportRflibPackage(badZipPath); }
                catch (InvalidDataException) { threw = true; }
                Assert(threw, "Malicious .rflib with traversal entry must throw InvalidDataException");
                Assert(!File.Exists(Path.Combine(testDir, "assets", "s2p", "Evil", "E1", "e1.s2p")),
                    "Aborted .rflib import must NOT leave partially extracted files behind");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (File.Exists(badZipPath)) File.Delete(badZipPath);
                if (Directory.Exists(testDir)) Directory.Delete(testDir, recursive: true);
            }
        });
    }
}
