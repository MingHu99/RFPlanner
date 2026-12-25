using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.Tests;

internal static class Batch7DeepAuditTests
{
    public static void RunAll()
    {
        TestHarness.RunTest("b7_adc_legacy_project_and_sqlite_downgrade", TestAdcLegacyProjectAndSqliteDowngrade);
        TestHarness.RunTest("b7_physics_triple_mixer_polar_s11_gammaopt_and_touchstone", TestTripleMixerPolarS11GammaOptAndTouchstone);
        TestHarness.RunTest("b7_physics_phasenoise_wideband_im3_coupler_dsb_mc", TestPhaseNoiseIm3CouplerDsbAndMonteCarlo);
        TestHarness.RunTest("b7_diagram_engine_exporter_parser_and_s2p_security", TestDiagramEngineExporterParserAndS2pSecurity);
        TestHarness.RunTest("b7_library_parse_clamp_freq_filter_and_global_catalog_invariants", TestLibraryParseClampFilterAndCatalogInvariants);
        TestHarness.RunTest("b7_export_excel_word_html_parity_and_aspect_ratio", TestExcelWordHtmlExportParity);
    }

    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_b7_{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryCleanupDir(string dir)
    {
        try
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch { }
    }

    private static void TestAdcLegacyProjectAndSqliteDowngrade()
    {
        string dir = CreateWorkTempDir("legacy_adc");
        try
        {
            // 1. Mixed legacy .rfp.json containing string "Adc" stage + state override referencing it
            string mixedPath = Path.Combine(dir, "mixed.rfp.json");
            File.WriteAllText(mixedPath, """
            {
              "config": { "name": "Legacy Mixed ADC", "input_power_dbm": -50, "center_freq_mhz": 1000, "bandwidth_mhz": 10 },
              "stages": [
                { "id": "s1", "name": "LNA", "kind": "Amplifier", "gain_db": 18, "nf_db": 1.5, "oip3_dbm": 30 },
                { "id": "s_adc", "name": "Legacy ADC", "kind": "Adc", "gain_db": 0, "nf_db": 25, "adc": { "enob": 12 } },
                { "id": "s2", "name": "Cable", "kind": "Cable", "gain_db": -1, "nf_db": 1 }
              ],
              "states": [
                { "id": "st0", "name": "标称态", "stage_gain_deltas": { "s_adc": -3.0, "s1": 1.0 } }
              ]
            }
            """, Encoding.UTF8);
            var mixed = ProjectStorage.LoadProject(mixedPath);
            TestHarness.Assert(mixed.Stages.Count == 2, $"Legacy ADC must be dropped, got {mixed.Stages.Count} stages");
            TestHarness.Assert(mixed.Stages.All(s => s.Id != "s_adc" && Enum.IsDefined(s.Kind)), "Legacy ADC stage remained in project");
            TestHarness.Assert(!mixed.States[0].StageGainDeltas.ContainsKey("s_adc"), "Orphaned legacy ADC state delta was not pruned");
            TestHarness.Assert(mixed.States[0].StageGainDeltas.ContainsKey("s1"), "Valid stage delta must be preserved");

            // 2. ADC-only legacy .rfp.json with numeric kind=11 must fall back to 1 safe Cable thru stage
            string onlyPath = Path.Combine(dir, "only_adc.rfp.json");
            File.WriteAllText(onlyPath, """
            {
              "config": { "name": "Legacy Only ADC", "input_power_dbm": -40, "center_freq_mhz": 500, "bandwidth_mhz": 5 },
              "stages": [
                { "id": "only_adc", "name": "Old ADC", "kind": 11, "gain_db": 0, "nf_db": 28 }
              ]
            }
            """, Encoding.UTF8);
            var only = ProjectStorage.LoadProject(onlyPath);
            TestHarness.Assert(only.Stages.Count == 1 && only.Stages[0].Kind == StageKind.Cable && Enum.IsDefined(only.Stages[0].Kind),
                $"ADC-only project should downgrade to single Cable fallback, got count={only.Stages.Count}, kind={only.Stages.FirstOrDefault()?.Kind}");

            // 3. Legacy SQLite DB containing kind=11 row must be filtered out across all queries
            string dbPath = Path.Combine(dir, "lib.db");
            string assetsDir = Path.Combine(dir, "assets");
            var db = new LibraryDatabase(dbPath, assetsDir);
            var validEntry = new LibraryEntry
            {
                Id = "valid-amp",
                Vendor = "TestVendor",
                FreqRange = "2-18 GHz",
                Stage = Stage.DefaultForKind(StageKind.Amplifier, "valid-amp")
            };
            validEntry.Stage.PartNumber = "AMP-OK";
            validEntry.Stage.Name = "Valid Amp";
            db.UpsertEntry(validEntry);

            using (var conn = new SqliteConnection($"Data Source={dbPath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO components (id, vendor, part_number, name, kind, freq_range, freq_min_mhz, freq_max_mhz, gain_db, nf_db, vswr_in, vswr_out, pack_name, notes, matching_notes, stage_json, updated_utc)
                    VALUES ('legacy-adc-row', 'ADI', 'AD9208', 'Legacy ADC', 11, '0-3 GHz', 0, 3000, 0, 25, 1.5, 1.5, 'Legacy', '', '', '{"id":"legacy-adc-row","kind":"Adc"}', '2026-01-01T00:00:00Z');
                    """;
                cmd.ExecuteNonQuery();
            }

            TestHarness.Assert(db.GetTotalCount() == 1, $"Expected total count 1 (excluding legacy kind=11), got {db.GetTotalCount()}");
            TestHarness.Assert(db.GetById("legacy-adc-row") == null, "GetById must ignore legacy kind=11 row");
            var all = db.LoadAllEntries();
            TestHarness.Assert(all.Count == 1 && all[0].Id == "valid-amp", $"LoadAllEntries leaked legacy ADC row: {all.Count}");
            var queried = db.Query(new LibraryQuery { Limit = 50 });
            TestHarness.Assert(queried.TotalMatchingAllVendors == 1 && queried.Items.Count == 1, $"Query leaked legacy ADC row: {queried.TotalMatchingAllVendors}");
        }
        finally
        {
            TryCleanupDir(dir);
        }
    }

    private static void TestTripleMixerPolarS11GammaOptAndTouchstone()
    {
        // 1. 3-stage superhet: FreqPlanEngine must find 2-flip & 3-flip cascaded images
        var mixers = new List<ActiveMixerNode>
        {
            new() { StageIndex = 0, StageNumber = 1, StageName = "M1", Mode = MixerMode.LowSideDown, FreqInMhz = 10000, LoFreqMhz = 7000, FreqOutMhz = 3000, LocalImageMhz = 4000 },
            new() { StageIndex = 1, StageNumber = 2, StageName = "M2", Mode = MixerMode.LowSideDown, FreqInMhz = 3000, LoFreqMhz = 2000, FreqOutMhz = 1000, LocalImageMhz = 1000 },
            new() { StageIndex = 2, StageNumber = 3, StageName = "M3", Mode = MixerMode.LowSideDown, FreqInMhz = 1000, LoFreqMhz = 900, FreqOutMhz = 100, LocalImageMhz = 800 }
        };
        var plan = FreqPlanEngine.Analyze(mixers, systemInputMhz: 10000.0, bandwidthMhz: 20.0, includeCascaded: true);
        // Flipping M2 & M3 from IF3=100 -> f2=800 -> f1=1200 -> RF=7000+1200=8200 MHz (2-flip image)
        bool hasDoubleFlip8200 = plan.Responses.Any(r => Math.Abs(r.InputFreqMhz - 8200.0) < 1.0 && r.Kind == CascadedResponseKind.CascadedDoubleImage);
        TestHarness.Assert(hasDoubleFlip8200, "3-stage superhet must detect 2-flip cascaded image at 8200 MHz");
        // Flipping all 3 mixers: f2=800 -> f1=1200 -> RF=7000-1200=5800 MHz (3-flip image, ShortTag contains 重镜像)
        bool hasTripleFlip5800 = plan.Responses.Any(r => Math.Abs(r.InputFreqMhz - 5800.0) < 1.0 && r.ShortTag.Contains("重镜像"));
        TestHarness.Assert(hasTripleFlip5800, "3-stage superhet must detect 3-flip cascaded image at 5800 MHz labeled 重镜像");

        // 2. Touchstone 2.0 [Mixed-Mode Order] must throw
        bool mixedRejected = false;
        try
        {
            Touchstone2Port.Parse("mm.s2p", "[Version] 2.0\n# MHz S DB R 50\n[Number of Ports] 2\n[Mixed-Mode Order] D1,2 C1,2\n[Network Data]\n1000 -10 0 0 0 0 0 -10 0\n");
        }
        catch (Exception ex) when (ex.Message.Contains("Mixed-Mode", StringComparison.OrdinalIgnoreCase))
        {
            mixedRejected = true;
        }
        TestHarness.Assert(mixedRejected, "[Mixed-Mode Order] Touchstone file must be rejected");

        // 3. Touchstone 1.0 descending wrapped 5+4 rows + duplicate frequency dedup
        string wrappedDescS2p = """
        # MHz S MA R 50
        2000 0.2 10 0.8 -20
          0.01 0 0.2 15
        1500 0.2 5 0.8 -10 0.01 0 0.2 5
        1500 0.2 5 0.8 -10 0.01 0 0.2 5
        1000 0.2 0 0.8 0
          0.01 0 0.2 0
        """;
        var tsWrapped = Touchstone2Port.Parse("wrapped.s2p", wrappedDescS2p);
        TestHarness.Assert(tsWrapped.Points.Count == 3, $"Expected 3 sorted unique points from wrapped descending 5+4 S2P, got {tsWrapped.Points.Count}");
        TestHarness.AssertNear(tsWrapped.Points[0].FreqMhz, 1000.0, 1e-6, "First sorted freq");
        TestHarness.AssertNear(tsWrapped.Points[2].FreqMhz, 2000.0, 1e-6, "Last sorted freq");

        // 4. Polar S11/S22 interpolation preserves |S11| across 180 deg phase rotation (no artificial 0-reflection null)
        string polarS2p = """
        # MHz S MA R 50
        1000 0.8 0 0.5 0 0.01 0 0.8 0
        2000 0.8 180 0.5 -90 0.01 0 0.8 180
        """;
        var tsPolar = Touchstone2Port.Parse("polar.s2p", polarS2p);
        var mid = tsPolar.SampleAt(1500.0);
        TestHarness.AssertNear(mid.S11.Magnitude, 0.8, 0.02, "Polar S11 midpoint magnitude must stay ~0.8 (not 0.0)");
        TestHarness.AssertNear(mid.S22.Magnitude, 0.8, 0.02, "Polar S22 midpoint magnitude must stay ~0.8");

        // 5. GammaOpt Cartesian fallback near |Gamma|=0 avoids discontinuous 180-deg jump
        string noiseS2p = """
        # MHz S MA R 50
        1000 0.1 0 5.0 0 0.01 0 0.1 0
        2000 0.1 0 5.0 0 0.01 0 0.1 0
        1000 1.2 0.01 0.0 0.4
        2000 1.2 0.50 180.0 0.4
        """;
        var tsNoise = Touchstone2Port.Parse("noise.s2p", noiseS2p);
        double? nfMid = tsNoise.SampleNoiseFigure50OhmDb(1500.0);
        TestHarness.Assert(nfMid.HasValue && double.IsFinite(nfMid.Value) && nfMid.Value >= 1.2 && nfMid.Value < 3.0,
            $"Noise figure near GammaOpt=0 should interpolate smoothly, got {nfMid}");
    }

    private static void TestPhaseNoiseIm3CouplerDsbAndMonteCarlo()
    {
        // 1. PhaseNoise: empty profile applies MultiplierN; wideband reciprocal mixing integrates across bandwidth; dual-LO weighting
        var emptyPn = new PhaseNoiseConfig { MultiplierN = 4.0, Profile = new List<PhaseNoisePoint>() };
        var emptyPn1 = new PhaseNoiseConfig { MultiplierN = 1.0, Profile = new List<PhaseNoisePoint>() };
        TestHarness.AssertNear(emptyPn.SampleDbcHz(10_000.0) - emptyPn1.SampleDbcHz(10_000.0), 20.0 * Math.Log10(4.0), 1e-6,
            "Empty phase noise profile must apply 20*log10(MultiplierN)");

        var steepPn = new PhaseNoiseConfig
        {
            CarrierFreqMhz = 10000.0,
            SignalBwMhz = 1.0, // halfBw = 500 kHz
            BlockerPowerDbm = -20.0,
            BlockerOffsetKhz = 600.0, // [100 kHz, 1100 kHz]
            BlockerRejectionDb = 0.0,
            ThermalMdsDbm = -114.0,
            Profile = new List<PhaseNoisePoint>
            {
                new(100, -50), new(1_000, -70), new(10_000, -90),
                new(100_000, -100), new(1_000_000, -140), new(10_000_000, -155)
            }
        };
        var steepRes = PhaseNoiseEngine.Evaluate(steepPn);
        double naiveMidpointRecip = -20.0 + steepPn.SampleDbcHz(600_000.0) + 10.0 * Math.Log10(1e6);
        TestHarness.Assert(steepRes.ReciprocalNoiseDbm > naiveMidpointRecip + 3.0,
            $"Wideband reciprocal mixing across [100k,1100k] steep slope ({steepRes.ReciprocalNoiseDbm:F2}) must exceed naive midpoint ({naiveMidpointRecip:F2})");

        var lo1 = steepPn.Clone();
        lo1.BlockerRejectionDb = 0.0;
        var lo2 = steepPn.Clone();
        lo2.BlockerRejectionDb = 40.0; // heavily filtered blocker at LO2
        lo2.Profile = lo2.Profile.Select(p => new PhaseNoisePoint(p.OffsetHz, p.DbcHz + 15.0)).ToList();
        var dualRes = PhaseNoiseEngine.EvaluateAll(new List<PhaseNoiseConfig> { lo1, lo2 });
        double expectedWeightedPn = dualRes.ReciprocalNoiseDbm - (lo1.BlockerPowerDbm - lo1.BlockerRejectionDb) - 10.0 * Math.Log10(lo1.SignalBwMhz * 1e6);
        TestHarness.AssertNear(dualRes.LoPnAtBlockerDbcHz, expectedWeightedPn, 0.05,
            "Dual-LO LoPnAtBlockerDbcHz must be blocker-power-weighted to match ReciprocalNoiseDbm");

        // 2. SweepInputPower: compressed chain IM3 must never exceed compressed carrier output
        var compProj = new ChainProject
        {
            Config = new SystemConfig { Name = "CompIM3", CenterFreqMhz = 2000, BandwidthMhz = 10, InputPowerDbm = -20, EnableCompressionPropagation = true },
            Stages = new List<Stage>
            {
                new() { Id = "a1", Name = "A1", Kind = StageKind.Amplifier, GainDb = 20, NfDb = 2, Oip3Dbm = 25, Op1dbDbm = 15 },
                new() { Id = "a2", Name = "A2", Kind = StageKind.Amplifier, GainDb = 20, NfDb = 4, Oip3Dbm = 25, Op1dbDbm = 15 }
            }
        };
        var sweep = CascadeEngine.SweepInputPower(compProj, -40, 10, 26);
        foreach (var pt in sweep)
        {
            if (pt.Im3OutDbm.HasValue)
                TestHarness.Assert(pt.Im3OutDbm.Value <= pt.PoutCompressedDbm + 1e-6,
                    $"Compressed IM3 ({pt.Im3OutDbm:F2}) exceeded Pout ({pt.PoutCompressedDbm:F2}) at Pin={pt.PinDbm:F1}");
        }

        // 3. CouplerIsCoupledPort applies CouplerCouplingDb in both CascadeEngine and SParamEngine
        var cplProj = new ChainProject
        {
            Config = new SystemConfig { Name = "CouplerPort", CenterFreqMhz = 6000, BandwidthMhz = 10, InputPowerDbm = -30, TemperatureK = CascadeEngine.T0Kelvin },
            Stages = new List<Stage>
            {
                new() { Id = "c1", Name = "CPL10", Kind = StageKind.Coupler, GainDb = -0.8, NfDb = 0.8, CouplerCouplingDb = 10.0, CouplerIsCoupledPort = true }
            }
        };
        var cplEval = CascadeEngine.EvaluateState(cplProj, 0);
        TestHarness.AssertNear(cplEval.Summary.TotalGainDb, -10.0, 1e-6, "Coupler coupled port Cascade gain");
        TestHarness.AssertNear(cplEval.Summary.TotalNfDb, 10.0, 1e-6, "Coupler coupled port Cascade NF");
        var (cplSegs, _) = SParamEngine.EvaluateAllSegments(cplProj, cplEval, null);
        TestHarness.Assert(cplSegs.Count == 1 && cplSegs[0].Res.Points.Count > 0, "Expected 1 SParam segment for coupler");
        TestHarness.AssertNear(cplSegs[0].Res.Points[cplSegs[0].Res.Points.Count / 2].S21Db, -10.0, 0.25, "Coupler coupled port S21");

        // 4. Mixer DsbToSsb clamps negative NF >= 0 before +3.0103 dB & all-bypassed chain is ConfirmedLinearPassive
        var dsbProj = new ChainProject
        {
            Config = new SystemConfig { Name = "Dsb", CenterFreqMhz = 10000, BandwidthMhz = 10, InputPowerDbm = -50 },
            Stages = new List<Stage>
            {
                new() { Id = "mx", Name = "MX", Kind = StageKind.Mixer, GainDb = -6, NfDb = -2.0, Mixer = new MixerSpec { LoFreqMhz = 9000, Mode = MixerMode.LowSideDown, NfMode = MixerNfMode.DsbToSsb } }
            }
        };
        var dsbEval = CascadeEngine.EvaluateState(dsbProj, 0);
        TestHarness.Assert(dsbEval.Stages[0].StageNfDb >= 3.01, $"DsbToSsb NF must clamp base >= 0 before +3.01 dB, got {dsbEval.Stages[0].StageNfDb}");

        var allByp = new ChainProject
        {
            Config = new SystemConfig { Name = "AllByp", CenterFreqMhz = 1000, BandwidthMhz = 1, InputPowerDbm = -50 },
            Stages = new List<Stage> { new() { Id = "a", Name = "Amp", Kind = StageKind.Amplifier, GainDb = 20, NfDb = 2, Bypassed = true } }
        };
        TestHarness.Assert(CascadeEngine.IsConfirmedLinearPassiveChain(CascadeEngine.EvaluateState(allByp, 0)),
            "Non-empty all-bypassed thru chain must be ConfirmedLinearPassive");

        // 5. MonteCarloEngine: clamped boundary CdfPoints[0] > 0 + NaN tolerance safety
        var mcProj = new ChainProject
        {
            Config = new SystemConfig { Name = "McClamp", CenterFreqMhz = 1000, BandwidthMhz = 1, InputPowerDbm = -50 },
            Stages = new List<Stage>
            {
                new() { Id = "a", Name = "ZeroNfAmp", Kind = StageKind.Amplifier, GainDb = 15, NfDb = 0.0, Oip3Dbm = 30, GainTolDb = double.NaN, NfTolDb = 1.5, Oip3TolDb = double.PositiveInfinity }
            }
        };
        var mcRes = MonteCarloEngine.Run(mcProj, new MonteCarloConfig { Iterations = 400, Seed = 42, TargetMaxNfDb = double.NaN });
        TestHarness.Assert(double.IsFinite(mcRes.Gain.Mean) && double.IsFinite(mcRes.Nf.Mean), "NaN/Inf stage tolerances must not poison MC statistics");
        TestHarness.Assert(mcRes.Nf.CdfPoints.Count == 51 && mcRes.Nf.CdfPoints[0].Pct > 35.0,
            $"Clamped NF=0 boundary pileup must expose non-zero CdfPoints[0].Pct (~50%), got {mcRes.Nf.CdfPoints[0].Pct:F1}%");
    }

    private static void TestDiagramEngineExporterParserAndS2pSecurity()
    {
        // 1. CustomDiagramEngine: duplicate/null IDs, isolated Mixer+LO, case-insensitive groups, negative auto-fit, non-RF Sync, center-sorted distribute, wire routing
        var doc = new CustomDiagramDocument
        {
            Nodes = new List<DiagramNode>
            {
                new() { Id = "dup", Symbol = DiagramSymbolKind.Mixer, Title = "M1", X = 100, Y = 100, Width = 80, Height = 56, Group = "RF Front" },
                new() { Id = "dup", Symbol = DiagramSymbolKind.LoSource, Title = "LO1", X = 900, Y = 900, Width = 72, Height = 44, Group = "rf front" },
                new() { Id = "", Symbol = DiagramSymbolKind.CrystalRef, Title = "REF", X = 950, Y = 950, Width = 72, Height = 44 },
                new() { Id = "iso-mix", Symbol = DiagramSymbolKind.Mixer, Title = "IsoMix", X = 10, Y = 10, Width = 80, Height = 56 },
                new() { Id = "iso-lo", Symbol = DiagramSymbolKind.LoSource, Title = "IsoLO", X = 800, Y = 800, Width = 72, Height = 44 }
            },
            Groups = new List<DiagramGroupBox>
            {
                new() { Id = "g1", Title = "RF FRONT", AutoFit = true, X = 0, Y = 0, Width = 100, Height = 100 }
            }
        };
        CustomDiagramEngine.AutoArrange(doc);
        TestHarness.Assert(doc.Nodes.Select(n => n.Id).Distinct(StringComparer.Ordinal).Count() == doc.Nodes.Count,
            "AutoArrange must sanitize duplicate/empty node IDs");
        TestHarness.Assert(doc.Nodes.All(n => !string.IsNullOrWhiteSpace(n.Id)), "AutoArrange left empty node ID");

        // Isolated Mixer + LO placement
        var isoDoc = new CustomDiagramDocument
        {
            Nodes = new List<DiagramNode>
            {
                new() { Id = "m_iso", Symbol = DiagramSymbolKind.Mixer, Title = "IsoMix", X = 0, Y = 0, Width = 80, Height = 56 },
                new() { Id = "lo_iso", Symbol = DiagramSymbolKind.LoSource, Title = "IsoLO", X = 999, Y = 999, Width = 72, Height = 44 }
            },
            Wires = new List<DiagramWire>
            {
                new() { Id = "w1", FromNodeId = "lo_iso", FromPort = DiagramPortSide.Top, ToNodeId = "m_iso", ToPort = DiagramPortSide.Bottom }
            }
        };
        CustomDiagramEngine.AutoArrange(isoDoc);
        var mIso = isoDoc.Nodes[0];
        var loIso = isoDoc.Nodes[1];
        TestHarness.Assert(Math.Abs((loIso.X + loIso.Width * 0.5) - (mIso.X + mIso.Width * 0.5)) < 25.0 && loIso.Y > mIso.Y + mIso.Height,
            $"Isolated Mixer's LO must sit directly below it, got mixer=({mIso.X},{mIso.Y}) lo=({loIso.X},{loIso.Y})");

        // Negative coordinate AutoFit group must NOT be clamped to X>=20 / Y>=76
        var negDoc = new CustomDiagramDocument
        {
            Nodes = new List<DiagramNode> { new() { Id = "n1", Title = "Neg", X = -120, Y = -80, Width = 80, Height = 50, Group = "NegGrp" } },
            Groups = new List<DiagramGroupBox> { new() { Id = "gn", Title = "neggrp", AutoFit = true } }
        };
        CustomDiagramEngine.RefitAutoFitGroups(negDoc);
        TestHarness.Assert(negDoc.Groups[0].X < -100 && negDoc.Groups[0].Y < -80,
            $"AutoFit group clamped negative coords: ({negDoc.Groups[0].X},{negDoc.Groups[0].Y})");

        // SyncLinkedNodesFromChain must NOT hijack non-RF LoSource whose title starts with "S1 "
        var proj = Presets.BlankChain();
        var ev = CascadeEngine.EvaluateState(proj, 0);
        var syncDoc = new CustomDiagramDocument
        {
            Nodes = new List<DiagramNode>
            {
                new() { Id = "lo_s1", Symbol = DiagramSymbolKind.LoSource, Title = "S1 Local Osc", X = 100, Y = 100 }
            }
        };
        int synced = CustomDiagramEngine.SyncLinkedNodesFromChain(syncDoc, proj, ev);
        TestHarness.Assert(synced == 0 && syncDoc.Nodes[0].Title == "S1 Local Osc",
            $"SyncLinkedNodesFromChain hijacked non-RF LoSource: synced={synced}, title='{syncDoc.Nodes[0].Title}'");

        // DistributeHorizontally sorts by center X
        var distDoc = new CustomDiagramDocument
        {
            Nodes = new List<DiagramNode>
            {
                new() { Id = "wide_left", X = 0, Y = 0, Width = 200, Height = 40 },   // center = 100
                new() { Id = "narrow_mid", X = 20, Y = 0, Width = 40, Height = 40 }, // center = 40 (leftmost center!)
                new() { Id = "right", X = 300, Y = 0, Width = 40, Height = 40 }      // center = 320
            }
        };
        CustomDiagramEngine.DistributeHorizontally(distDoc, new[] { "wide_left", "narrow_mid", "right" });
        double cNarrow = distDoc.Nodes[1].X + distDoc.Nodes[1].Width * 0.5;
        double cWide = distDoc.Nodes[0].X + distDoc.Nodes[0].Width * 0.5;
        double cRight = distDoc.Nodes[2].X + distDoc.Nodes[2].Width * 0.5;
        TestHarness.Assert(cNarrow < cWide && cWide < cRight,
            $"DistributeHorizontally should order by center X: narrow={cNarrow}, wide={cWide}, right={cRight}");

        // Wire routing backward L-bend (Right -> Bottom when target is left of source)
        var srcN = new DiagramNode { Id = "s", X = 300, Y = 200, Width = 80, Height = 50 };
        var dstN = new DiagramNode { Id = "d", X = 100, Y = 100, Width = 80, Height = 50 };
        var pts = CustomDiagramEngine.ComputeWirePolyline(srcN, DiagramPortSide.Right, dstN, DiagramPortSide.Bottom, orthogonal: true);
        TestHarness.Assert(pts.Count >= 5 && pts[1].X > pts[0].X,
            $"Backward Right->Bottom orthogonal route must exit right before turning, got {pts.Count} pts");

        // 2. CustomDiagramExporter.ComputeContentRect: minY in [28, 84) reserves header clearance
        var topDoc = new CustomDiagramDocument
        {
            Title = "Header Test",
            Nodes = new List<DiagramNode> { new() { Id = "t1", Title = "TopNode", X = 100, Y = 40, Width = 80, Height = 50 } }
        };
        var (_, originY, _, _) = CustomDiagramExporter.ComputeContentRect(topDoc);
        TestHarness.Assert(originY <= 40.0 - 84.0 + 1e-6, $"Header clearance not reserved for minY=40: originY={originY}");

        // 3. FreqRangeParser & EnsureParsedFreqBounds
        TestHarness.Assert(!FreqRangeParser.TryParseSingleFreqMhz("-5", out _), "Negative freq must be rejected");
        TestHarness.Assert(!FreqRangeParser.TryParseSingleFreqMhz("100 mA", out _), "'100 mA' must not parse as MHz");
        TestHarness.Assert(!FreqRangeParser.TryParseSingleFreqMhz("2.5 GSPS", out _), "'2.5 GSPS' must not parse as GHz");
        TestHarness.Assert(!FreqRangeParser.TryParseSingleFreqMhz("1e308 GHz", out _), "Overflow frequency must be rejected");
        TestHarness.Assert(FreqRangeParser.TryParseSingleFreqMhz("500 Hz", out double hzVal) && Math.Abs(hzVal - 0.0005) < 1e-9,
            $"Expected 500 Hz = 0.0005 MHz, got {hzVal}");
        var (fwMin, fwMax) = FreqRangeParser.ParseMhz("2～18 GHz");
        TestHarness.AssertNear(fwMin ?? -1, 2000.0, 1e-6, "Fullwidth tilde min");
        TestHarness.AssertNear(fwMax ?? -1, 18000.0, 1e-6, "Fullwidth tilde max");
        var (revMin, revMax) = FreqRangeParser.ParseMhz("18-2 GHz");
        TestHarness.AssertNear(revMin ?? -1, 2000.0, 1e-6, "Reversed range min");
        TestHarness.AssertNear(revMax ?? -1, 18000.0, 1e-6, "Reversed range max");

        var le = new LibraryEntry { FreqRange = "2-6 GHz", FreqMinMhz = 2000, FreqMaxMhz = 6000 };
        le.FreqRange = "not-a-band";
        le.EnsureParsedFreqBounds();
        TestHarness.Assert(le.FreqMinMhz == null && le.FreqMaxMhz == null, "EnsureParsedFreqBounds left stale bounds");

        // 4. ResolveStageS2pPath security hardening
        string secDir = CreateWorkTempDir("s2p_sec");
        try
        {
            string projDir = Path.Combine(secDir, "proj");
            string siblingPrefixDir = Path.Combine(secDir, "proj_evil");
            Directory.CreateDirectory(projDir);
            Directory.CreateDirectory(siblingPrefixDir);
            File.WriteAllText(Path.Combine(projDir, "evil.s2p"), "# MHz S DB R 50\n1000 -20 0 0 0 0 0 -20 0\n");
            File.WriteAllText(Path.Combine(siblingPrefixDir, "evil.s2p"), "# MHz S DB R 50\n1000 -20 0 0 0 0 0 -20 0\n");

            TestHarness.Assert(ProjectStorage.ResolveStageS2pPath(@"\\attacker\share\evil.s2p", projDir) == null, "UNC path must be blocked before sibling fallback");
            TestHarness.Assert(ProjectStorage.ResolveStageS2pPath("C:evil.s2p", projDir) == null, "Drive-relative path must be blocked");
            TestHarness.Assert(ProjectStorage.ResolveStageS2pPath("evil.s2p:hidden", projDir) == null, "ADS colon stream path must be blocked");
            TestHarness.Assert(ProjectStorage.ResolveStageS2pPath("../proj_evil/evil.s2p", projDir, allowSiblingFallback: false) == null,
                "Traversal outside project root into sibling-prefix dir must be blocked");
            string? withFallback = ProjectStorage.ResolveStageS2pPath("../proj_evil/evil.s2p", projDir, allowSiblingFallback: true);
            TestHarness.Assert(withFallback == null || !withFallback.Contains("proj_evil", StringComparison.OrdinalIgnoreCase),
                $"Sibling fallback must never escape into proj_evil: '{withFallback}'");
        }
        finally
        {
            TryCleanupDir(secDir);
        }
    }

    private static void TestLibraryParseClampFilterAndCatalogInvariants()
    {
        // 1. In-memory ImportCsv rejects unknown StageKind ("Balun") instead of silently creating Amplifier
        string dir = CreateWorkTempDir("lib_inv");
        try
        {
            string csvPath = Path.Combine(dir, "bad.csv");
            File.WriteAllText(csvPath, "Vendor,PartNumber,Name,Kind,FreqRange,GainDb,NfDb\nTest,B1,MyBalun,Balun,2-6 GHz,-1,1\nTest,A1,MyLna,LNA,2-6 GHz,18,1.5\n", Encoding.UTF8);
            var lib = new ComponentLibrary();
            var (csvAdded, _) = lib.ImportFromFile(csvPath, persist: false);
            TestHarness.Assert(csvAdded == 1 && lib.Entries.All(e => e.Stage.PartNumber == "A1"),
                $"Unknown StageKind 'Balun' must be rejected (expected 1 imported, got {csvAdded})");

            // 2. In-memory ImportFromFile (.json) clamps passive positive gain to <= 0 and Nf = |Gain|
            string jsonPath = Path.Combine(dir, "passive_pos.json");
            var rawEntries = new List<LibraryEntry>
            {
                new()
                {
                    Id = "flt-pos",
                    Vendor = "Mini",
                    FreqRange = ">= 2 GHz",
                    Stage = new Stage { Id = "flt-pos", Name = "PosFlt", PartNumber = "FLT-1", Kind = StageKind.Filter, GainDb = +3.5, NfDb = 0.2 }
                },
                new()
                {
                    Id = "mw-open",
                    Vendor = "Mini",
                    FreqRange = ">= 20 GHz",
                    Stage = new Stage { Id = "mw-open", Name = "KaAmp", PartNumber = "KA-1", Kind = StageKind.Amplifier, GainDb = 15, NfDb = 3 }
                }
            };
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(rawEntries), Encoding.UTF8);
            var (jsonAdded, _) = lib.ImportFromFile(jsonPath, persist: false);
            TestHarness.Assert(jsonAdded == 2, $"Expected 2 JSON entries imported, got {jsonAdded}");
            var flt = lib.Entries.First(e => e.Id == "flt-pos");
            TestHarness.AssertNear(flt.Stage.GainDb, 0.0, 1e-6, "Passive JSON import must clamp positive GainDb to 0.0");
            TestHarness.AssertNear(flt.Stage.NfDb, 0.0, 1e-6, "Passive JSON import must set NfDb = |clamped GainDb|");

            // 3. Open-ended freq filters match consistently in-memory and in SQLite
            var bbMem = lib.Query(new LibraryQuery { FreqFilter = LibraryFreqFilter.Broadband2To18, Limit = 50 });
            TestHarness.Assert(bbMem.Items.Any(e => e.Id == "flt-pos"), "In-memory Broadband2To18 must match open-ended '>= 2 GHz'");
            var hiMem = lib.Query(new LibraryQuery { FreqFilter = LibraryFreqFilter.MicrowaveHigh, Limit = 50 });
            TestHarness.Assert(hiMem.Items.Any(e => e.Id == "mw-open"), "In-memory MicrowaveHigh must match open-ended '>= 20 GHz'");

            var db = new LibraryDatabase(Path.Combine(dir, "q.db"), Path.Combine(dir, "assets"));
            foreach (var e in lib.Entries) db.UpsertEntry(e);
            var bbDb = db.Query(new LibraryQuery { FreqFilter = LibraryFreqFilter.Broadband2To18, Limit = 50 });
            TestHarness.Assert(bbDb.Items.Any(e => e.Id == "flt-pos"), "SQLite Broadband2To18 must match open-ended '>= 2 GHz'");
            var hiDb = db.Query(new LibraryQuery { FreqFilter = LibraryFreqFilter.MicrowaveHigh, Limit = 50 });
            TestHarness.Assert(hiDb.Items.Any(e => e.Id == "mw-open"), "SQLite MicrowaveHigh must match open-ended '>= 20 GHz'");
        }
        finally
        {
            TryCleanupDir(dir);
        }

        // 4. Global physical invariant across ALL built-in presets and catalog entries:
        //    No invalid/legacy StageKind, and IP1dB <= MaxPinDbm for all non-Limiter stages
        ChainProject[] allPresets =
        [
            Presets.BlankChain(),
            Presets.Broadband2To18GHzRx(),
            Presets.RfFrontendMatrix(),
            Presets.DualConversion20StageRx(),
            Presets.Broadband2To18GHzTx(),
            Presets.DualConversionTx(),
            Presets.LimiterLnaFrontEnd()
        ];
        foreach (var preset in allPresets)
        {
            foreach (var st in preset.Stages)
            {
                TestHarness.Assert(Enum.IsDefined(st.Kind), $"Preset '{preset.Config.Name}' stage '{st.Name}' has undefined StageKind");
                if (st.Op1dbDbm.HasValue && st.MaxPinDbm.HasValue && st.Kind != StageKind.Limiter)
                {
                    double effGain = st.Kind == StageKind.Coupler ? st.EffectiveCouplerBaseGainDb() : (st.Kind.IsPassive() ? Math.Min(st.GainDb, 0.0) : st.GainDb);
                    double ip1 = st.Op1dbDbm.Value - effGain + 1.0;
                    TestHarness.Assert(ip1 <= st.MaxPinDbm.Value + 1e-6,
                        $"Preset '{preset.Config.Name}' stage '{st.Name}' violates IP1dB ({ip1:F2}) <= MaxPinDbm ({st.MaxPinDbm.Value:F2})");
                }
            }
        }

        var catalog = ComponentLibrary.BuiltinBroadbandCatalog();
        TestHarness.Assert(catalog.Entries.Count > 50, "Builtin catalog unexpectedly small");
        var violations = new List<string>();
        foreach (var entry in catalog.Entries)
        {
            var st = entry.Stage;
            TestHarness.Assert(Enum.IsDefined(st.Kind), $"Catalog '{st.PartNumber}' has undefined StageKind");
            if (st.Op1dbDbm.HasValue && st.MaxPinDbm.HasValue && st.Kind != StageKind.Limiter)
            {
                double effGain = st.Kind == StageKind.Coupler ? st.EffectiveCouplerBaseGainDb() : (st.Kind.IsPassive() ? Math.Min(st.GainDb, 0.0) : st.GainDb);
                double ip1 = st.Op1dbDbm.Value - effGain + 1.0;
                if (ip1 > st.MaxPinDbm.Value + 1e-6)
                    violations.Add($"{st.PartNumber}({st.Kind}: G={effGain}, Op1={st.Op1dbDbm}, IP1={ip1:F2} > MaxPin={st.MaxPinDbm})");
            }
        }
        TestHarness.Assert(violations.Count == 0, $"Catalog IP1dB > MaxPinDbm violations: {string.Join("; ", violations)}");
    }

    private static void TestExcelWordHtmlExportParity()
    {
        string dir = CreateWorkTempDir("exports");
        try
        {
            var proj = new ChainProject
            {
                Config = new SystemConfig { Name = "ExportParity", CenterFreqMhz = 10000.0, BandwidthMhz = 0.25, InputPowerDbm = -50.0 },
                Stages = new List<Stage>
                {
                    new() { Id = "att", Name = "ATT", PartNumber = "AT1", Kind = StageKind.Attenuator, GainDb = -3.0, NfDb = 3.0, Oip3Dbm = 45.0, Op1dbDbm = 30.0 },
                    new() { Id = "cpl", Name = "CPL", PartNumber = "CP1", Kind = StageKind.Coupler, GainDb = -0.8, NfDb = 0.8, CouplerCouplingDb = 10.0, CouplerIsCoupledPort = true },
                    new() { Id = "lim", Name = "LIM", PartNumber = "LM1", Kind = StageKind.Limiter, GainDb = -0.6, NfDb = 0.6, Op1dbDbm = 13.0 },
                    new() { Id = "mx", Name = "MIX", PartNumber = "MX1", Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.0, Oip3Dbm = 18.0, Op1dbDbm = 8.0, Mixer = new MixerSpec { LoFreqMhz = 9000, Mode = MixerMode.LowSideDown, NfMode = MixerNfMode.DsbToSsb } }
                }
            };
            var eval = CascadeEngine.EvaluateState(proj, 0);

            // 1. Excel formulas: passive MIN(G,0) clamp & live input-referred OIP3/OP1dB (except Limiter)
            string xlsxPath = Path.Combine(dir, "parity.xlsx");
            ExcelExporter.ExportWorkbookXlsx(xlsxPath, proj, eval);
            using (var zip = ZipFile.OpenRead(xlsxPath))
            {
                var sheetEntry = zip.GetEntry("xl/worksheets/sheet2.xml");
                TestHarness.Assert(sheetEntry != null, "sheet2.xml (Cascade sheet) missing");
                using var sr = new StreamReader(sheetEntry!.Open(), Encoding.UTF8);
                string xml = sr.ReadToEnd();
                TestHarness.Assert(xml.Contains("MIN(G5,0)", StringComparison.Ordinal),
                    "Passive Attenuator row (row 5) must use live MIN(G5,0) clamp in Excel cascade formulas");
                TestHarness.Assert(xml.Contains("+MIN(G5,0)", StringComparison.Ordinal),
                    "Input-referred Attenuator must track Gain cell dynamically in Excel OIP3/OP1dB formulas");
                var doc = XDocument.Parse(xml);
                XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                var j7 = doc.Descendants(ns + "c").FirstOrDefault(c => c.Attribute("r")?.Value == "J7");
                TestHarness.Assert(j7 != null && j7.Element(ns + "f") == null,
                    "Limiter OP1dB (J7) must remain a fixed clamp value without gain-shift formula");
            }

            // 2. WordReportExporter: uniform aspect-ratio preservation for wide 1200x300 PNG
            byte[] widePng = BuildMinimalPngHeader(1200, 300);
            string docxPath = Path.Combine(dir, "wide.docx");
            WordReportExporter.ExportSingleDiagramDocx(docxPath, "WideTest", "AspectCheck", widePng);
            using (var zip = ZipFile.OpenRead(docxPath))
            {
                var docEntry = zip.GetEntry("word/document.xml");
                TestHarness.Assert(docEntry != null, "word/document.xml missing");
                using var sr = new StreamReader(docEntry!.Open(), Encoding.UTF8);
                var xdoc = XDocument.Parse(sr.ReadToEnd());
                XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
                var ext = xdoc.Descendants(wp + "extent").FirstOrDefault();
                TestHarness.Assert(ext != null, "DOCX drawing extent missing");
                double cx = double.Parse(ext!.Attribute("cx")!.Value);
                double cy = double.Parse(ext.Attribute("cy")!.Value);
                TestHarness.AssertNear(cx / cy, 1200.0 / 300.0, 0.02, "Word ImagePara must preserve exact 4:1 aspect ratio");
            }

            // 3. ReportExporter HTML: effective BOM NF/Gain (Coupler 10 dB, Mixer DSB+3.01 dB), 0.25 MHz BW, distinct passive MC IIP3 label
            string htmlPath = Path.Combine(dir, "report.html");
            var passiveProj = new ChainProject
            {
                Config = new SystemConfig { Name = "PassiveHtml", CenterFreqMhz = 5000, BandwidthMhz = 0.25, InputPowerDbm = -40 },
                Stages = new List<Stage> { new() { Id = "c", Name = "CPL", PartNumber = "CP1", Kind = StageKind.Coupler, GainDb = -0.8, NfDb = 0.8, CouplerCouplingDb = 10.0, CouplerIsCoupledPort = true } }
            };
            var passiveEval = CascadeEngine.EvaluateState(passiveProj, 0);
            ReportExporter.ExportReviewReportHtml(htmlPath, passiveProj, passiveEval, mcConfig: new MonteCarloConfig { Iterations = 100, Seed = 7 });
            string html = File.ReadAllText(htmlPath, Encoding.UTF8);
            TestHarness.Assert(html.Contains("0.25 MHz", StringComparison.Ordinal), "HTML report must preserve narrowband 0.25 MHz bandwidth formatting");
            TestHarness.Assert(html.Contains("-10.0 dB", StringComparison.Ordinal) && html.Contains("10.0 dB", StringComparison.Ordinal),
                "HTML BOM must show effective Coupler coupled-port Gain (-10.0 dB) and NF (10.0 dB)");
            TestHarness.Assert(html.Contains("纯无源/直通理想线性链路", StringComparison.Ordinal),
                "HTML Monte Carlo IIP3 row must label confirmed passive chain distinctly");

            var bomRows = ReportExporter.BuildBomGroups(proj, eval);
            var mxRow = bomRows.First(r => r.PartNumber == "MX1");
            TestHarness.Assert(mxRow.SpecSummary.Contains("NF 10.0 dB", StringComparison.Ordinal),
                $"BOM must show effective Mixer DsbToSsb NF (10.0 dB), got '{mxRow.SpecSummary}'");
        }
        finally
        {
            TryCleanupDir(dir);
        }
    }

    private static byte[] BuildMinimalPngHeader(int width, int height)
    {
        // Minimal valid PNG signature + IHDR dimensions (> 24 bytes so ExportSingleDiagramDocx embeds it)
        byte[] bytes = new byte[32];
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        Array.Copy(sig, 0, bytes, 0, 8);
        bytes[11] = 13;
        bytes[12] = (byte)'I'; bytes[13] = (byte)'H'; bytes[14] = (byte)'D'; bytes[15] = (byte)'R';
        bytes[16] = (byte)((width >> 24) & 0xFF);
        bytes[17] = (byte)((width >> 16) & 0xFF);
        bytes[18] = (byte)((width >> 8) & 0xFF);
        bytes[19] = (byte)(width & 0xFF);
        bytes[20] = (byte)((height >> 24) & 0xFF);
        bytes[21] = (byte)((height >> 16) & 0xFF);
        bytes[22] = (byte)((height >> 8) & 0xFF);
        bytes[23] = (byte)(height & 0xFF);
        return bytes;
    }
}
