using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.Tests;

internal static class Batch8DeepAuditTests
{
    public static void RunAll()
    {
        TestHarness.RunTest("b8_spur_whatif_narrowband_and_upconvert_dc_foldover", TestSpurWhatIfNarrowbandAndUpConvertFoldover);
        TestHarness.RunTest("b8_spur_from_chain_worst_case_image_band_and_lsb_rejection", TestSpurWorstCaseBandRejection);
        TestHarness.RunTest("b8_mixer_spur_table_lo_leakage_unclamped_and_rf_harmonics_lo_shift", TestMixerSpurTableOperatingScaling);
        TestHarness.RunTest("b8_sparam_bandstop_continuity_and_eval_state_resolution", TestSParamBandStopAndEvalState);
        TestHarness.RunTest("b8_phasenoise_clone_profile_no_cross_mixer_override_theft", TestPhaseNoiseOverrideNoCrossMixerTheft);
        TestHarness.RunTest("b8_library_asset_path_security_and_overlay_dirty_flag", TestLibraryAssetSecurityAndOverlayFlag);
        TestHarness.RunTest("b8_export_excel_formula_bom_and_null_style", TestExcelFormulaBomAndNullStyle);
        TestHarness.RunTest("b8_export_null_safety_html_escape_and_nan_guards", TestExportNullSafetyHtmlEscapeAndNanGuards);
    }

    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_b8_{tag}_{Guid.NewGuid():N}");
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

    private static void TestSpurWhatIfNarrowbandAndUpConvertFoldover()
    {
        var cfg = new SpurAnalysisConfig
        {
            RfStartMhz = 1000.0,
            RfStopMhz = 1000.025,
            IfCenterMhz = 70.0,
            IfBwMhz = 0.025,
            LoFreqMhz = 1070.0,
            Mode = MixerMode.HighSideDown,
            RfInputDbm = -20.0,
            LoDriveDbm = 13.0,
            MaxM = 5,
            MaxN = 5
        };

        var whatIf = SpurEngine.RunWhatIfScan(cfg, 40.0, 120.0, thresholdDbc: -65.0, numBins: 25);
        TestHarness.AssertNear(whatIf.IfBwMhz, 0.025, 1e-9, "Narrowband 25 kHz WhatIF IfBwMhz must not inflate to 0.1 MHz");

        // UpConvert output band folding across DC must be flagged unachievable
        TestHarness.Assert(
            !SpurEngine.IsIfAchievableAcrossSpan(100.0, 140.0, targetIfMhz: 10.0, MixerMode.UpConvert, halfIfBwMhz: 25.0, sweptLo: true),
            "Swept UpConvert with targetIf <= halfBw must be rejected for DC foldover");
        TestHarness.Assert(
            !SpurEngine.IsIfAchievableAcrossSpan(100.0, 180.0, targetIfMhz: 30.0, MixerMode.UpConvert, halfIfBwMhz: 5.0, sweptLo: false),
            "Fixed-LO UpConvert with targetIf <= fixedHalfSpan must be rejected for DC foldover");
        TestHarness.Assert(
            SpurEngine.IsIfAchievableAcrossSpan(100.0, 140.0, targetIfMhz: 1200.0, MixerMode.UpConvert, halfIfBwMhz: 25.0, sweptLo: true),
            "Valid UpConvert target RF far above DC must remain achievable");
    }

    private static void TestSpurWorstCaseBandRejection()
    {
        // DownConvert: BPF covers 8000..12000 MHz (55 dB stopband).
        // RF center 10000 MHz, BW = 2000 MHz (9000..11000).
        // High-side LO = 11250 MHz -> IF = 1250 MHz, Image center = 12500 MHz (stopband!),
        // but full image band = [11500..13500] MHz straddles the 8000..12000 MHz passband!
        var rxProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 10000.0, BandwidthMhz = 2000.0, InputPowerDbm = -40.0 },
            Stages = new List<Stage>
            {
                new()
                {
                    Id = "bpf1", Name = "PreBPF", Kind = StageKind.Filter, GainDb = -2.0, NfDb = 2.0,
                    FilterType = FilterType.BandPass,
                    FilterPassbandStartMhz = 8000.0,
                    FilterPassbandStopMhz = 12000.0,
                    FilterRejectionDb = 55.0,
                    FilterOrder = 5
                },
                new()
                {
                    Id = "mix1", Name = "Mix1", Kind = StageKind.Mixer, GainDb = -8.0, NfDb = 8.5,
                    Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 11250.0, LoDriveDbm = 13.0, AutoTrackLo = false }
                }
            }
        };
        var rxEval = CascadeEngine.EvaluateChain(rxProj);
        var rxCfg = SpurAnalysisConfig.FromChainMixer(rxProj, rxEval, 1);
        TestHarness.Assert(rxCfg != null, "FromChainMixer returned null for RX mixer");
        TestHarness.Assert(rxCfg!.RfFilterRejectionDb < 10.0,
            $"Image band [11500..13500] straddles 8000..12000 BPF passband; worst-case rejection must be < 10 dB, got {rxCfg.RfFilterRejectionDb:F2} dB");

        // UpConvert: IF = 1000 MHz (BW = 1000 MHz -> 500..1500), LO = 4000 MHz -> USB = 5000 MHz, LSB = 3000 MHz [2500..3500].
        // Post-BPF passband = 3300..6000 MHz -> LSB center (3000 MHz) is in stopband, but upper edge (3500 MHz) is INSIDE passband!
        var txProj = new ChainProject
        {
            Config = new SystemConfig { Direction = ChainDirection.Transmit, CenterFreqMhz = 1000.0, BandwidthMhz = 1000.0, InputPowerDbm = -20.0 },
            Stages = new List<Stage>
            {
                new()
                {
                    Id = "mix_up", Name = "UpMix", Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 7.5,
                    Mixer = new MixerSpec { Mode = MixerMode.UpConvert, LoFreqMhz = 4000.0, LoDriveDbm = 13.0, AutoTrackLo = false }
                },
                new()
                {
                    Id = "bpf_out", Name = "OutBPF", Kind = StageKind.Filter, GainDb = -2.0, NfDb = 2.0,
                    FilterType = FilterType.BandPass,
                    FilterPassbandStartMhz = 3300.0,
                    FilterPassbandStopMhz = 6000.0,
                    FilterRejectionDb = 50.0,
                    FilterOrder = 5
                }
            }
        };
        var txEval = CascadeEngine.EvaluateChain(txProj);
        var txCfg = SpurAnalysisConfig.FromChainMixer(txProj, txEval, 0);
        TestHarness.Assert(txCfg != null, "FromChainMixer returned null for TX UpConvert mixer");
        TestHarness.Assert(txCfg!.RfFilterRejectionDb < 10.0,
            $"UpConvert LSB [2500..3500] overlaps 3300..6000 post-BPF; worst-case rejection must be < 10 dB, got {txCfg.RfFilterRejectionDb:F2} dB");
    }

    private static void TestMixerSpurTableOperatingScaling()
    {
        var tbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
        double refRf = tbl.RefRfPinDbm;
        double refLo = tbl.RefLoDriveDbm;

        // 1. LO leakage (0,1) should scale unclamped with LO drive delta (+12 dB LO -> +12 dB higher relative LO leakage)
        double loNom = tbl.EvaluateOperatingDbc(0, 1, refRf, refLo);
        double loHigh = tbl.EvaluateOperatingDbc(0, 1, refRf, refLo + 12.0);
        TestHarness.AssertNear(loHigh - loNom, 12.0, 0.25, "LO leakage (0,1) must follow unclamped LO drive delta");

        // 2. RF harmonics (2,0) & (3,0) must also include LO drive shift (under-driving LO degrades mixer diode linearity)
        double h2Nom = tbl.EvaluateOperatingDbc(2, 0, refRf, refLo);
        double h2LowLo = tbl.EvaluateOperatingDbc(2, 0, refRf, refLo - 4.0);
        TestHarness.Assert(h2LowLo > h2Nom + 2.0,
            $"RF harmonic (2,0) should degrade when LO is under-driven by 4 dB: nom={h2Nom:F2}, lowLo={h2LowLo:F2}");
    }

    private static void TestSParamBandStopAndEvalState()
    {
        // 1. BandStop continuity across attDefault == 1.0 boundary (no 1 dB cliff)
        var bsfProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 5000.0, BandwidthMhz = 500.0, InputPowerDbm = -30.0 },
            Stages = new List<Stage>
            {
                new()
                {
                    Id = "bsf1", Name = "Notch", Kind = StageKind.Filter, GainDb = -1.0, NfDb = 1.0,
                    FilterType = FilterType.BandStop,
                    FilterPassbandStartMhz = 4800.0,
                    FilterPassbandStopMhz = 5200.0,
                    FilterRejectionDb = 45.0,
                    FilterPassbandRippleDb = 0.8,
                    FilterOrder = 5
                }
            }
        };
        var bsfEval = CascadeEngine.EvaluateChain(bsfProj);
        var emptyS2p = new Dictionary<string, Touchstone2Port>();
        var bsfSweep = SParamEngine.SweepSParameters(bsfProj, bsfEval, emptyS2p, null, 4500.0, 5500.0, numPoints: 401);
        double maxStep = 0.0;
        for (int i = 1; i < bsfSweep.Points.Count; i++)
        {
            double fMid = 0.5 * (bsfSweep.Points[i - 1].FreqMhz + bsfSweep.Points[i].FreqMhz);
            // Region spanning the attDefault == 1.0 transition (~4723 MHz & ~5277 MHz) where the old hard cliff jumped by ~0.8 dB
            if (fMid < 4735.0 || fMid > 5265.0)
                maxStep = Math.Max(maxStep, Math.Abs(bsfSweep.Points[i].S21Db - bsfSweep.Points[i - 1].S21Db));
        }
        TestHarness.Assert(maxStep < 0.35, $"BandStop outer skirt/passband transition has discontinuity jump: {maxStep:F3} dB");

        // 2. Shallow BandStop with FilterBandEdgeLossDb > FilterRejectionDb must clamp edge loss to FilterRejectionDb
        var shallowBsfProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 5000.0, BandwidthMhz = 400.0 },
            Stages = new List<Stage>
            {
                new()
                {
                    Id = "bsf2", Name = "ShallowNotch", Kind = StageKind.Filter, GainDb = -0.5, NfDb = 0.5,
                    FilterType = FilterType.BandStop,
                    FilterPassbandStartMhz = 4800.0,
                    FilterPassbandStopMhz = 5200.0,
                    FilterRejectionDb = 5.0,
                    FilterBandEdgeLossDb = 8.0,
                    FilterOrder = 4
                }
            }
        };
        var shallowSweep = SParamEngine.SweepSParameters(shallowBsfProj, CascadeEngine.EvaluateChain(shallowBsfProj), emptyS2p, null, 4750.0, 5250.0, numPoints: 101);
        double worstLoss = shallowSweep.Points.Min(p => p.S21Db);
        TestHarness.Assert(worstLoss >= -6.2,
            $"Shallow BandStop (IL=0.5, Rej=5 dB, EdgeLoss=8 dB) must clamp edge loss to Rej; got worst S21={worstLoss:F2} dB");

        // 3. SweepSParameters & ComputeVswrMismatch follow eval.Summary.ActiveStateName even when project.ActiveState differs
        var multiStateProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 2000.0, BandwidthMhz = 100.0 },
            Stages = new List<Stage>
            {
                new() { Id = "att1", Name = "DSA", Kind = StageKind.Attenuator, GainDb = -2.0, NfDb = 2.0, VswrIn = 1.2, VswrOut = 1.2 },
                new() { Id = "lna1", Name = "LNA", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 1.5, VswrIn = 1.8, VswrOut = 1.8 }
            },
            States = new List<OperatingState>
            {
                new() { Id = "st0", Name = "标称态" },
                new()
                {
                    Id = "st1",
                    Name = "高衰减态",
                    StageGainDeltas = new Dictionary<string, double> { ["att1"] = -15.0 },
                    StageBypassOverrides = new Dictionary<string, bool> { ["lna1"] = true }
                }
            },
            ActiveState = 0
        };
        var evalState1 = CascadeEngine.EvaluateState(multiStateProj, 1);
        TestHarness.Assert(evalState1.Summary.ActiveStateName == "高衰减态", "Unexpected eval state name");
        // Keep project.ActiveState = 0 intentionally while passing evalState1!
        var sweepState1 = SParamEngine.SweepSParameters(multiStateProj, evalState1, emptyS2p, null, 1950.0, 2050.0, numPoints: 11);
        double midS21 = sweepState1.Points[5].S21Db;
        TestHarness.Assert(midS21 < -12.0 && midS21 > -22.0,
            $"SweepSParameters must use eval's active state ('高衰减态', ~-17 dB), not project.ActiveState (0); got {midS21:F2} dB");
    }

    private static void TestPhaseNoiseOverrideNoCrossMixerTheft()
    {
        var proj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 10000.0, BandwidthMhz = 100.0, InputPowerDbm = -50.0 },
            Stages = new List<Stage>
            {
                new() { Id = "m1", Name = "Mix1", Kind = StageKind.Mixer, GainDb = -8.0, NfDb = 8.5, Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 13600.0 } },
                new() { Id = "m2", Name = "Mix2", Kind = StageKind.Mixer, GainDb = -8.0, NfDb = 8.5, Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 4000.0 } }
            }
        };
        var eval = CascadeEngine.EvaluateChain(proj);

        var m2Custom = new PhaseNoiseConfig
        {
            StageId = "m2",
            MultiplierN = 4.0,
            BlockerRejectionDb = 33.0,
            Profile = PhaseNoiseConfig.PresetBroadbandFracNPll()
        };
        m2Custom.Profile[0].DbcHz = -60.0;

        var resolvedM1 = PhaseNoiseEngine.ResolveClonedMixerProfile(proj, eval, 0, 0, 13600.0, explicitOverrides: [m2Custom]);
        var resolvedM2 = PhaseNoiseEngine.ResolveClonedMixerProfile(proj, eval, 1, 1, 4000.0, explicitOverrides: [m2Custom]);

        TestHarness.Assert(Math.Abs(resolvedM1.MultiplierN - 4.0) > 0.5 && resolvedM1.Profile[0].DbcHz < -70.0,
            $"Mixer m1 must NOT steal m2's StageId-bound explicit override (got MultN={resolvedM1.MultiplierN}, L(100Hz)={resolvedM1.Profile[0].DbcHz})");
        TestHarness.AssertNear(resolvedM2.MultiplierN, 4.0, 1e-6, "Mixer m2 must still receive its own StageId-bound override");
        TestHarness.AssertNear(resolvedM2.Profile[0].DbcHz, -60.0, 1e-6, "Mixer m2 must preserve its custom 100 Hz phase noise");
    }

    private static void TestLibraryAssetSecurityAndOverlayFlag()
    {
        // 1. Direct path validator checks
        TestHarness.Assert(LibraryDatabase.IsManagedAssetRelPath("assets/id1/test.s2p"), "Managed assets/ path should be allowed");
        TestHarness.Assert(!LibraryDatabase.IsManagedAssetRelPath("rfplanner_library.db"), "Root DB file must be rejected");
        TestHarness.Assert(!LibraryDatabase.IsManagedAssetRelPath("assets/../rfplanner_library.db"), "Traversal out of assets/ must be rejected");
        TestHarness.Assert(!LibraryDatabase.IsManagedAssetRelPath("../outside.s2p"), "Parent traversal must be rejected");
        TestHarness.Assert(!LibraryDatabase.IsManagedAssetRelPath(@"C:\Windows\win.ini"), "Absolute Windows path must be rejected");
        TestHarness.Assert(!LibraryDatabase.IsManagedAssetRelPath("/assets/abs.s2p"), "Rooted slash path must be rejected");

        string dir = CreateWorkTempDir("lib_sec");
        try
        {
            string dbPath = Path.Combine(dir, "rfplanner_library.db");
            var lib = ComponentLibrary.OpenDatabase(dbPath, dir, migrateLegacyJson: false, seedBuiltins: true);
            TestHarness.Assert(File.Exists(dbPath), "Expected SQLite DB to exist");

            // 2. Malicious JSON import referencing rfplanner_library.db as an asset
            string malJson = Path.Combine(dir, "malicious.json");
            File.WriteAllText(malJson, """
            [
              {
                "id": "mal_comp_1",
                "vendor": "Evil",
                "stage": { "name": "BadAmp", "part_number": "EVIL-1", "kind": "Amplifier", "gain_db": 15, "nf_db": 2 },
                "assets": [
                  { "id": "a1", "kind": "S2p", "display_name": "steal.s2p", "relative_path": "rfplanner_library.db" },
                  { "id": "a2", "kind": "DatasheetPdf", "display_name": "escape.pdf", "relative_path": "../escape.pdf" }
                ]
              }
            ]
            """, Encoding.UTF8);

            var (added, _) = lib.ImportFromFile(malJson);
            TestHarness.Assert(added == 1, "Malicious component metadata imported, unsafe asset paths must be stripped");
            var imported = lib.GetById("mal_comp_1");
            TestHarness.Assert(imported != null && imported.Assets.Count == 0,
                $"Unsafe non-assets/ paths must be stripped on JSON import; got {imported?.Assets.Count}");

            // 3. Export .rflib must never contain rfplanner_library.db
            string pkgPath = Path.Combine(dir, "safe_export.rflib");
            lib.ExportRflib(pkgPath);
            using (var zip = ZipFile.OpenRead(pkgPath))
            {
                TestHarness.Assert(!zip.Entries.Any(e => e.FullName.Contains("rfplanner_library.db", StringComparison.OrdinalIgnoreCase)),
                    "Exported .rflib must never include SQLite DB file");
            }

            // 4. Deleting component must leave DB intact & SQLite mutations persist across reload (no stale overlay)
            lib.RemoveById("mal_comp_1");
            TestHarness.Assert(File.Exists(dbPath), "DB file must survive component deletion");
            var reloaded = ComponentLibrary.OpenDatabase(dbPath, dir, migrateLegacyJson: false, seedBuiltins: false);
            TestHarness.Assert(reloaded.GetById("mal_comp_1") == null, "Removed entry must stay removed after reload");

            // 5. UpdateMatchingNotes persists cleanly without dirty overlay
            var anyEntry = reloaded.Entries.First();
            reloaded.UpdateMatchingNotes(anyEntry.Id, "50 Ohm L-match tested");
            var reloaded2 = ComponentLibrary.OpenDatabase(dbPath, dir, migrateLegacyJson: false, seedBuiltins: false);
            TestHarness.Assert(reloaded2.GetById(anyEntry.Id)?.MatchingNotes == "50 Ohm L-match tested",
                "UpdateMatchingNotes must persist in SQLite");
        }
        finally
        {
            TryCleanupDir(dir);
        }
    }

    private static void TestExcelFormulaBomAndNullStyle()
    {
        string dir = CreateWorkTempDir("excel_b8");
        try
        {
            var proj = new ChainProject
            {
                Config = new SystemConfig { Name = "Excel B8 Check", CenterFreqMhz = 2000.0, BandwidthMhz = 20.0, InputPowerDbm = -40.0 },
                Stages = new List<Stage>
                {
                    // Passive cable with positive GainDb (clamped to 0 dB by CascadeEngine!) & null OIP3/OP1dB
                    new() { Id = "c1", Name = "Cable1", PartNumber = "CBL-1", Kind = StageKind.Cable, GainDb = 3.0, NfDb = 1.0, Oip3Dbm = null, Op1dbDbm = null },
                    new() { Id = "c2", Name = "Cable2", PartNumber = "CBL-1", Kind = StageKind.Cable, GainDb = -1.0, NfDb = 1.0, Oip3Dbm = null, Op1dbDbm = null },
                    new() { Id = "c3", Name = "Cable3", PartNumber = "CBL-1", Kind = StageKind.Cable, GainDb = -1.0, NfDb = 1.0, Oip3Dbm = null, Op1dbDbm = null }
                }
            };
            var eval = CascadeEngine.EvaluateChain(proj);
            string xlsx = Path.Combine(dir, "b8.xlsx");
            ExcelExporter.ExportWorkbookXlsx(xlsx, proj, eval);

            using var zip = ZipFile.OpenRead(xlsx);
            // Sheet 1 is Summary, Sheet 2 is 逐级链路预算 (BuildCascadeFormulaSheet)
            string sheet2Xml;
            using (var sr = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open(), Encoding.UTF8))
                sheet2Xml = sr.ReadToEnd();
            var doc2 = XDocument.Parse(sheet2Xml);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var cells2 = doc2.Descendants(ns + "c").ToDictionary(c => (string)c.Attribute("r")!, c => c);

            // 3 stages -> rows 5, 6, 7 -> totRow = 8
            string gTotFormula = cells2["G8"].Element(ns + "f")?.Value ?? "";
            TestHarness.Assert(gTotFormula == "K7",
                $"Total gain G8 formula must reference clamped cumulative gain K7, got '{gTotFormula}'");

            // All stages are passive (null OIP3/OP1dB) -> I8/J8 fall back to "—" and MUST retain STotal style ("7")
            TestHarness.Assert((string?)cells2["I8"].Attribute("s") == "7",
                $"Null OIP3 total cell I8 must keep STotal style '7', got '{cells2["I8"].Attribute("s")?.Value}'");
            TestHarness.Assert((string?)cells2["J8"].Attribute("s") == "7",
                $"Null OP1dB total cell J8 must keep STotal style '7', got '{cells2["J8"].Attribute("s")?.Value}'");

            // Check BOM sheet total quantity: 3 identical CBL-1 parts -> 1 BOM row, total qty = 3 (not 1!)
            var workbookDoc = XDocument.Parse(new StreamReader(zip.GetEntry("xl/workbook.xml")!.Open(), Encoding.UTF8).ReadToEnd());
            var bomSheetIdx = workbookDoc.Descendants(ns + "sheet")
                .Select((el, i) => (Name: (string?)el.Attribute("name") ?? "", Idx: i + 1))
                .First(x => x.Name.Contains("BOM", StringComparison.OrdinalIgnoreCase)).Idx;
            string bomXml = new StreamReader(zip.GetEntry($"xl/worksheets/sheet{bomSheetIdx}.xml")!.Open(), Encoding.UTF8).ReadToEnd();
            TestHarness.Assert(bomXml.Contains("共 3 件", StringComparison.Ordinal) || bomXml.Contains(">3<", StringComparison.Ordinal),
                "BOM sheet must report total component quantity 3 (sum of Qty), not distinct row count 1");
        }
        finally
        {
            TryCleanupDir(dir);
        }
    }

    private static void TestExportNullSafetyHtmlEscapeAndNanGuards()
    {
        // 1. CustomDiagramExporter survives null entries in Groups & Nodes without throwing
        var doc = new CustomDiagramDocument { Title = "NullGuard" };
        doc.Groups.Add(null!);
        doc.Nodes.Add(null!);
        doc.Nodes.Add(new DiagramNode { Id = "n1", Title = "LNA", Symbol = DiagramSymbolKind.Lna, X = 120, Y = 120 });
        string cSvg = CustomDiagramExporter.RenderSvg(doc);
        string cDrawio = CustomDiagramExporter.RenderDrawioXml(doc);
        TestHarness.Assert(cSvg.Contains("<svg", StringComparison.Ordinal) && cSvg.Contains("LNA", StringComparison.Ordinal),
            "CustomDiagramExporter.RenderSvg must survive null group/node entries");
        TestHarness.Assert(cDrawio.Contains("<mxfile", StringComparison.Ordinal) && cDrawio.Contains("LNA", StringComparison.Ordinal),
            "CustomDiagramExporter.RenderDrawioXml must survive null group/node entries");

        // 2. ReportExporter HTML escaping: single quotes, control chars, lone surrogate, and BOM sum(Qty)
        string dir = CreateWorkTempDir("html_b8");
        try
        {
            var proj = new ChainProject
            {
                Config = new SystemConfig { Name = "O'Brien\u0007\uD800RX", CenterFreqMhz = 2000.0, BandwidthMhz = 20.0, InputPowerDbm = -50.0 },
                Stages = new List<Stage>
                {
                    new() { Id = "s1", Name = "LNA'A", PartNumber = "PART-X", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 1.5, Oip3Dbm = double.NaN, Op1dbDbm = double.PositiveInfinity },
                    new() { Id = "s2", Name = "LNA'B", PartNumber = "PART-X", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 2.0, Oip3Dbm = 30.0, Op1dbDbm = 18.0 }
                }
            };
            var eval = CascadeEngine.EvaluateChain(proj);
            string htmlPath = Path.Combine(dir, "report.html");
            ReportExporter.ExportReviewReportHtml(htmlPath, proj, eval);
            string html = File.ReadAllText(htmlPath, Encoding.UTF8);
            TestHarness.Assert(html.Contains("O&#39;Brien", StringComparison.Ordinal), "Single quote must be escaped as &#39;");
            TestHarness.Assert(!html.Contains('\u0007'), "Control char U+0007 must be stripped from HTML output");
            TestHarness.Assert(!html.Any(char.IsSurrogate), "Lone UTF-16 surrogate must be stripped from HTML output");
            TestHarness.Assert(html.Contains("<b>2 级</b>", StringComparison.Ordinal),
                "HTML report BOM summary should reflect total quantity 2 across duplicate parts");

            // 3. DiagramExporter guards NaN / Infinity in optional specs
            string detSvg = DiagramExporter.RenderDetailedDiagramSvg(proj, eval);
            TestHarness.Assert(!detSvg.Contains("NaN", StringComparison.Ordinal) && !detSvg.Contains("Infinity", StringComparison.Ordinal),
                "Detailed SVG must guard NaN/Infinity optional values");
        }
        finally
        {
            TryCleanupDir(dir);
        }
    }
}
