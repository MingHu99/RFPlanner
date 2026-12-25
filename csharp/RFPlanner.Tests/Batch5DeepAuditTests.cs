using System.IO.Compression;
using System.Numerics;
using System.Text;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.Tests;

internal static class Batch5DeepAuditTests
{
    public static void RunAll()
    {
        TestHarness.RunTest("b5_limiter_compression_continuity_and_exact_op1db_excel_parity", TestLimiterCompressionAndOp1dbParity);
        TestHarness.RunTest("b5_project_storage_blocks_mixed_slash_unc_paths", TestMixedSlashUncBlocked);
        TestHarness.RunTest("b5_touchstone_v2_noise_uses_option_line_r_and_multiline_reference", TestTouchstoneV2NoiseZ0AndMultilineRef);
        TestHarness.RunTest("b5_unilateral_unstable_mu_and_rollett_k_and_alias_free_group_delay", TestStabilityAndAliasFreeGroupDelay);
        TestHarness.RunTest("b5_freqplan_cochannel_direct_feedthrough_and_whatif_strict_threshold", TestFreqPlanFeedthroughAndWhatIfFloor);
        TestHarness.RunTest("b5_rflib_reimport_no_duplicate_assets_and_attach_collision_isolation", TestRflibNoDuplicateAndAttachIsolation);
        TestHarness.RunTest("b5_report_snapshot_spur_order_parity_xml_surrogates_and_filter_edge_cases", TestReportSnapshotXmlAndFilterEdgeCases);
    }

    private static void TestLimiterCompressionAndOp1dbParity()
    {
        var proj = new ChainProject
        {
            Config = new SystemConfig
            {
                Name = "LimiterParity",
                CenterFreqMhz = 2000.0,
                BandwidthMhz = 10.0,
                InputPowerDbm = 10.5,
                TemperatureK = 298.15,
                EnableCompressionPropagation = true,
                EnableLimiterClamping = true
            },
            Stages =
            [
                new Stage
                {
                    Id = "lim1",
                    Name = "Limiter",
                    PartNumber = "LM-10",
                    Kind = StageKind.Limiter,
                    GainDb = -1.0,
                    NfDb = 1.0,
                    Op1dbDbm = 10.0,
                    Oip3Dbm = 25.0
                }
            ]
        };

        // Below knee (Pin=10.5 -> linear Pout=9.5 dBm < 10.0 dBm): must stay linear with ZERO Rapp soft drop
        var evBelow = CascadeEngine.EvaluateChain(proj);
        TestHarness.AssertNear(evBelow.Summary.OutputPowerDbm, 9.5, 1e-6, "Limiter below knee must stay linear (no Rapp jump)");
        TestHarness.Assert(!evBelow.Stages[0].LimiterClamped, "Limiter below knee must not be flagged clamped");
        TestHarness.AssertNear(evBelow.Summary.TotalOp1dbDbm!.Value, 10.0, 1e-6, "Single-Limiter TotalOp1dbDbm must equal Op1dbDbm");

        // Right at knee (Pin=11.0 -> Pout=10.0 dBm): monotonic continuity, Backoff = 0.0 dB
        proj.Config.InputPowerDbm = 11.0;
        var evKnee = CascadeEngine.EvaluateChain(proj);
        TestHarness.AssertNear(evKnee.Summary.OutputPowerDbm, 10.0, 1e-6, "Limiter at knee Pout");
        TestHarness.AssertNear(evKnee.Stages[0].BackoffToP1db!.Value, 0.0, 1e-6, "Limiter at knee BackoffToP1db");

        // Above knee (Pin=15.0 -> clamped to 10.0 dBm): strictly monotonic across Pin sweep
        proj.Config.InputPowerDbm = 15.0;
        var evAbove = CascadeEngine.EvaluateChain(proj);
        TestHarness.AssertNear(evAbove.Summary.OutputPowerDbm, 10.0, 1e-6, "Limiter above knee clamped Pout");
        TestHarness.Assert(evAbove.Stages[0].LimiterClamped, "Limiter above knee must be flagged clamped");

        // Extreme TemperatureK = 0.0 must clamp safely to >= 1.0 K without NaN/Infinity
        proj.Config.TemperatureK = 0.0;
        proj.Config.InputPowerDbm = -50.0;
        var evCold = CascadeEngine.EvaluateChain(proj);
        TestHarness.Assert(double.IsFinite(evCold.Summary.TotalNfDb) && evCold.Summary.TotalNfDb >= 0.0,
            $"Cold passive NF must remain finite & non-negative, got {evCold.Summary.TotalNfDb}");
    }

    private static void TestMixedSlashUncBlocked()
    {
        string projDir = AppContext.BaseDirectory;
        string[] badPaths =
        [
            @"/\evil-host\share\leak.s2p",
            @"\/evil-host\share\leak.s2p",
            @"//evil-host/share/leak.s2p",
            @"\\evil-host\share\leak.s2p"
        ];
        foreach (string p in badPaths)
        {
            string? resolved = ProjectStorage.ResolveStageS2pPath(p, projDir, allowSiblingFallback: false);
            TestHarness.Assert(resolved == null, $"Mixed/UNC path '{p}' must be blocked, got '{resolved}'");
        }
    }

    private static void TestTouchstoneV2NoiseZ0AndMultilineRef()
    {
        const string ts2 = """
            [Version] 2.0
            # GHZ S MA R 50
            [Number of Ports] 2
            [Two-Port Data Order] 21_12
            [Number of Frequencies] 2
            [Number of Noise Frequencies] 1
            [Reference]
            75
            50
            [Network Data]
            1.0 0.1 0 2.0 0 0.01 0 0.1 0
            2.0 0.1 0 2.0 0 0.01 0 0.1 0
            [Noise Data]
            1.0 2.0 0.3 45.0 25.0
            [End]
            """;

        var ts = Touchstone2Port.Parse("v2_noise_ref.s2p", ts2);
        TestHarness.AssertNear(ts.Z0Ohm, 75.0, 1e-6, "Port 1 [Reference] impedance");
        TestHarness.AssertNear(ts.NoiseZ0Ohm, 50.0, 1e-6, "v2.0 NoiseZ0Ohm must come from option line R 50, not [Reference]");
        // With Port 1 Z0=75 and Port 2 Z0=50 (parsed across two [Reference] lines), raw S22=0.1 at 50 Ohm stays near 0.1
        // (whereas if line 2 '50' were dropped and Port 2 defaulted to 75 Ohm, renormalizing 75->50 would shift S22 to ~0.29!)
        TestHarness.Assert(ts.Points[0].S22.Magnitude < 0.18,
            $"Multi-line [Reference] Port 2 Z0=50 was not parsed cleanly (|S22|={ts.Points[0].S22.Magnitude:F3})");

        // Expected IEEE F50 using v2.0 option-line Z_noise = 50 Ohm (so Gamma_s = 0, rn = 25.0 / 50.0 = 0.5):
        // F50 = Fmin + 4 * rn * |Gamma_opt|^2 / |1 + Gamma_opt|^2
        double fmin = Math.Pow(10.0, 2.0 / 10.0);
        double rad = 45.0 * Math.PI / 180.0;
        var gOpt = new Complex(0.3 * Math.Cos(rad), 0.3 * Math.Sin(rad));
        double rnNorm50 = 25.0 / 50.0;
        double denom = Math.Pow((Complex.One + gOpt).Magnitude, 2.0);
        double expectedF = fmin + 4.0 * rnNorm50 * (gOpt.Magnitude * gOpt.Magnitude) / denom;
        double expectedNfDb = 10.0 * Math.Log10(expectedF);

        double? sampled = ts.SampleNoiseFigure50OhmDb(1000.0);
        TestHarness.Assert(sampled.HasValue, "SampleNoiseFigure50OhmDb should return a value");
        TestHarness.AssertNear(sampled!.Value, expectedNfDb, 1e-3, "v2.0 noise figure must scale Rn by option-line R=50, not [Reference]=75");
    }

    private static void TestStabilityAndAliasFreeGroupDelay()
    {
        // Unilateral unstable networks (S12 = 0 => denom = 0) MUST return unstable (< 1), never +20!
        var bothGt1 = new S2pPoint(1000, new Complex(2.0, 0), new Complex(1.0, 0), Complex.Zero, new Complex(2.0, 0));
        TestHarness.Assert(SParamEngine.ComputeStabilityMu(bothGt1) < 1.0,
            $"Unilateral |S11|=2,|S22|=2 mu must be < 1, got {SParamEngine.ComputeStabilityMu(bothGt1)}");
        TestHarness.Assert(SParamEngine.ComputeRollettK(bothGt1) < 1.0,
            $"Unilateral |S11|=2,|S22|=2 K must be < 1, got {SParamEngine.ComputeRollettK(bothGt1)}");

        var s22Gt1 = new S2pPoint(1000, new Complex(0.4, 0), new Complex(1.0, 0), Complex.Zero, new Complex(1.8, 0));
        TestHarness.Assert(SParamEngine.ComputeStabilityMu(s22Gt1) < 1.0,
            $"Unilateral |S22|=1.8 mu must be < 1, got {SParamEngine.ComputeStabilityMu(s22Gt1)}");
        TestHarness.Assert(SParamEngine.ComputeRollettK(s22Gt1) < 1.0,
            $"Unilateral |S22|=1.8 K must be < 1, got {SParamEngine.ComputeRollettK(s22Gt1)}");

        // 100 ns delay line: phase wraps by 2*pi every 10 MHz. Sweeping 1000..1100 MHz in 11 points (step = 10 MHz)
        // causes naive finite-difference GD to alias to 0 or negative! Alias-free local complex probe must report +100 ns.
        var sb = new StringBuilder();
        sb.AppendLine("# MHz S RI R 50");
        const double delaySec = 100e-9;
        for (int i = 0; i <= 200; i++)
        {
            double fMhz = 950.0 + i * 1.0; // dense 1 MHz touchstone table
            double phi = -2.0 * Math.PI * (fMhz * 1e6) * delaySec;
            sb.AppendLine(FormattableString.Invariant($"{fMhz:F3} 0 0 {Math.Cos(phi):F8} {Math.Sin(phi):F8} 0 0 0 0"));
        }
        var delayTs = Touchstone2Port.Parse("delay100ns.s2p", sb.ToString());

        var proj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 1050.0, BandwidthMhz = 100.0 },
            Stages = [new Stage { Id = "cbl1", Name = "DelayLine", Kind = StageKind.Cable, GainDb = 0.0, NfDb = 0.0 }]
        };
        var map = new Dictionary<string, Touchstone2Port> { ["cbl1"] = delayTs };
        var eval = CascadeEngine.EvaluateChain(proj, map);
        var sweep = SParamEngine.SweepSParameters(proj, eval, map, null, 1000.0, 1100.0, numPoints: 11); // 10 MHz steps!
        foreach (var pt in sweep.Points)
        {
            TestHarness.AssertNear(pt.GroupDelayNs, 100.0, 1.5, $"Alias-free GD at {pt.FreqMhz} MHz");
        }
    }

    private static void TestFreqPlanFeedthroughAndWhatIfFloor()
    {
        // Dual downconversion where Mixer 2's IF equals system RF input (co-channel DirectIfFeedthrough, offset == 0)
        // RF=1000, M1: LO1=3000 -> IF1=2000; M2: LO2=3000 -> IF2=1000 (equals RF=1000!)
        var proj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 1000.0, BandwidthMhz = 20.0, InputPowerDbm = -50.0 },
            Stages =
            [
                new Stage
                {
                    Id = "m1", Name = "M1", Kind = StageKind.Mixer, GainDb = -7, NfDb = 7,
                    Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 3000.0 }
                },
                new Stage
                {
                    Id = "m2", Name = "M2", Kind = StageKind.Mixer, GainDb = -7, NfDb = 7,
                    Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 3000.0 }
                }
            ]
        };
        // 3-stage conversion testing BOTH exact co-channel DirectImageFeedthrough (M2 image = 1000 MHz == RF)
        // AND exact co-channel DirectIfFeedthrough (M3 input IF2 = 1000 MHz == RF):
        // RF=1000 -> M1(LO=3000, HighSide) -> IF1=2000 -> M2(LO=1500, LowSide, img=|2*1500-2000|=1000!) -> IF2=500
        // Plus separate M1(LO=3000)->IF1=2000 -> M2(LO=3000)->IF2=1000 -> M3(LO=1200)->IF3=200 (M3 FreqIn=1000 == RF!)
        var imgMixers = new List<ActiveMixerNode>
        {
            new() { StageIndex = 0, StageNumber = 1, StageName = "M1", Mode = MixerMode.HighSideDown, FreqInMhz = 1000.0, LoFreqMhz = 3000.0, FreqOutMhz = 2000.0, LocalImageMhz = 5000.0 },
            new() { StageIndex = 1, StageNumber = 2, StageName = "M2", Mode = MixerMode.LowSideDown, FreqInMhz = 2000.0, LoFreqMhz = 1500.0, FreqOutMhz = 500.0, LocalImageMhz = 1000.0 }
        };
        var fpImg = FreqPlanEngine.Analyze(imgMixers, 1000.0, 20.0, includeCascaded: true);
        TestHarness.Assert(fpImg.Responses.Any(r => r.Kind == CascadedResponseKind.DirectImageFeedthrough && r.OverlapsSystemInputBand),
            "Co-channel DirectImageFeedthrough (M2 image == system RF input) must be retained and flagged OverlapsSystemInputBand");

        var ifMixers = new List<ActiveMixerNode>
        {
            new() { StageIndex = 0, StageNumber = 1, StageName = "M1", Mode = MixerMode.HighSideDown, FreqInMhz = 1000.0, LoFreqMhz = 3000.0, FreqOutMhz = 2000.0, LocalImageMhz = 5000.0 },
            new() { StageIndex = 1, StageNumber = 2, StageName = "M2", Mode = MixerMode.HighSideDown, FreqInMhz = 2000.0, LoFreqMhz = 3000.0, FreqOutMhz = 1000.0, LocalImageMhz = 4000.0 },
            new() { StageIndex = 2, StageNumber = 3, StageName = "M3", Mode = MixerMode.HighSideDown, FreqInMhz = 1000.0, LoFreqMhz = 1200.0, FreqOutMhz = 200.0, LocalImageMhz = 1400.0 }
        };
        var fpIf = FreqPlanEngine.Analyze(ifMixers, 1000.0, 20.0, includeCascaded: true);
        TestHarness.Assert(fpIf.Responses.Any(r => r.Kind == CascadedResponseKind.DirectIfFeedthrough && r.OverlapsSystemInputBand),
            "Co-channel DirectIfFeedthrough (M3 input IF2 == system RF input) must be retained and flagged OverlapsSystemInputBand");
        _ = proj;

        // WhatIf scan with strict threshold (-125 dBc) when cfg.MinDbcThreshold is -110 dBc must catch a -115 dBc spur!
        var spurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
        // Set every cell except (2,2) very quiet, and set (2,2) to -115 dBc (below -110 default MinDbcThreshold!)
        for (int m = 0; m <= 9; m++)
            for (int n = 0; n <= 9; n++)
                if (!(m == 1 && n == 1))
                    spurTable.SetCustomCellDbc(m, n, -150.0);
        spurTable.SetCustomCellDbc(2, 2, -115.0);

        var cfg = new SpurAnalysisConfig
        {
            Mode = MixerMode.HighSideDown,
            RfStartMhz = 1995.0,
            RfStopMhz = 2005.0,
            LoFreqMhz = 3000.0,
            IfCenterMhz = 1000.0,
            IfBwMhz = 40.0,
            RfInputDbm = spurTable.RefRfPinDbm,
            LoDriveDbm = spurTable.RefLoDriveDbm,
            MaxM = 5,
            MaxN = 5,
            MinDbcThreshold = -110.0,
            SpurTable = spurTable
        };
        // At IF = 2000? Wait: half-IF (2*RF - 2*LO = IF => 2*(LO - RF) = IF => 2*IF = IF only if RF crosses; wait 2x2 is |2*LO - 2*RF| = 2*IF, which hits IF band when IF ~ 0; instead use 3x2: |3*RF - 2*LO| = IF => for HighSideDown LO=RF+IF: |3*RF - 2*(RF+IF)| = |RF - 2*IF| = IF => RF = 3*IF => IF = RF/3 = 666.7 MHz!)
        spurTable.SetCustomCellDbc(3, 2, -115.0);
        var whatIf = SpurEngine.RunWhatIfScan(cfg, scanStartMhz: 650.0, scanStopMhz: 685.0, thresholdDbc: -125.0, numBins: 36, compareSidebands: false);
        var targetBin = whatIf.Bins.OrderBy(b => Math.Abs(b.IfCenterMhz - 666.7)).First();
        TestHarness.Assert(!targetBin.IsSpurFree && targetBin.WorstSpurDbc > -125.0,
            $"Strict WhatIf threshold (-125 dBc) must catch -115 dBc 3x2 spur even when cfg.MinDbcThreshold=-110 (got Worst={targetBin.WorstSpurDbc}, SpurFree={targetBin.IsSpurFree})");
    }

    private static void TestRflibNoDuplicateAndAttachIsolation()
    {
        // Global rule: keep ALL temporary ZIP / SQLite workspaces under AppContext.BaseDirectory on G:, NEVER on C:!
        string workDir = Path.Combine(AppContext.BaseDirectory, $"_tmp_b5_rflib_{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);
        try
        {
            string dbPath = Path.Combine(workDir, "library.db");
            string assetsDir = Path.Combine(workDir, "assets");
            var db = new LibraryDatabase(dbPath, assetsDir);

            // 1. Two components whose sanitized (vendor, part) collide ("A/B", "P-1") vs ("A_B", "P-1")
            var e1 = new LibraryEntry
            {
                Id = "cmp-1", Vendor = "A/B", FreqRange = "1-2 GHz",
                Stage = new Stage { Id = "cmp-1", Name = "Amp1", PartNumber = "P-1", Kind = StageKind.Amplifier, GainDb = 15, NfDb = 2 }
            };
            var e2 = new LibraryEntry
            {
                Id = "cmp-2", Vendor = "A_B", FreqRange = "1-2 GHz",
                Stage = new Stage { Id = "cmp-2", Name = "Amp2", PartNumber = "P-1", Kind = StageKind.Amplifier, GainDb = 18, NfDb = 1.5 }
            };
            db.UpsertEntry(e1);
            db.UpsertEntry(e2);

            string pdf1 = Path.Combine(workDir, "spec.pdf");
            string match1 = Path.Combine(workDir, "match.txt");
            File.WriteAllText(pdf1, "PDF-CONTENT-1", Encoding.UTF8);
            File.WriteAllText(match1, "MATCH-CONTENT-1", Encoding.UTF8);

            var a1 = db.AttachAssetFile("cmp-1", LibraryAssetKind.DatasheetPdf, pdf1, makeDefault: true);
            var m1 = db.AttachAssetFile("cmp-1", LibraryAssetKind.MatchingFile, match1, makeDefault: false);

            // Overwrite source file with different content and attach to colliding component cmp-2
            File.WriteAllText(pdf1, "PDF-CONTENT-2", Encoding.UTF8);
            var a2 = db.AttachAssetFile("cmp-2", LibraryAssetKind.DatasheetPdf, pdf1, makeDefault: true);

            TestHarness.Assert(!string.Equals(a1.RelativePath, a2.RelativePath, StringComparison.OrdinalIgnoreCase),
                $"Colliding components must receive distinct asset paths, both got '{a1.RelativePath}'");
            string? path1 = db.ResolveSafePath(a1.RelativePath);
            string? path2 = db.ResolveSafePath(a2.RelativePath);
            TestHarness.Assert(path1 != null && File.ReadAllText(path1) == "PDF-CONTENT-1",
                "Attaching to cmp-2 overwrote cmp-1's PDF file on disk!");
            TestHarness.Assert(path2 != null && File.ReadAllText(path2) == "PDF-CONTENT-2",
                "cmp-2's PDF content mismatch");

            // 2. Export .rflib with PDF + MatchingFile and re-import into the same DB -> MUST NOT duplicate assets!
            string pkgPath = Path.Combine(workDir, "pack.rflib");
            var exportedEntry = db.GetById("cmp-1")!;
            db.ExportRflibPackage(pkgPath, [exportedEntry]);
            db.ImportRflibPackage(pkgPath);

            var afterImport = db.GetById("cmp-1")!;
            int pdfCount = afterImport.Assets.Count(a => a.Kind == LibraryAssetKind.DatasheetPdf);
            int matchCount = afterImport.Assets.Count(a => a.Kind == LibraryAssetKind.MatchingFile);
            TestHarness.Assert(pdfCount == 1, $"Re-importing .rflib duplicated PDF assets: count={pdfCount}");
            TestHarness.Assert(matchCount == 1, $"Re-importing .rflib duplicated MatchingFile assets: count={matchCount}");
            _ = m1;
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, true); } catch { }
        }
    }

    private static void TestReportSnapshotXmlAndFilterEdgeCases()
    {
        // 1. Report snapshot spec compliance parity with spurMaxOrderOverride=9 & strict TargetMaxSpurDbc=-120
        var spurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
        for (int m = 0; m <= 9; m++)
            for (int n = 0; n <= 9; n++)
                if (!(m == 1 && n == 1))
                    spurTable.SetCustomCellDbc(m, n, -150.0);
        // Place a 9th-order spur at (5,4) -> |5*RF - 4*LO| = IF: for HighSideDown LO=RF+IF => |RF - 4*IF| = IF => RF=5*IF => RF=1000, IF=200, LO=1200 -> 5*1000 - 4*1200 = 200 MHz!
        spurTable.SetCustomCellDbc(5, 4, -114.0);

        var proj = new ChainProject
        {
            Config = new SystemConfig
            {
                Name = "Snap\uD800BadSurrogate\uFFFE",
                CenterFreqMhz = 1000.0,
                BandwidthMhz = 20.0,
                InputPowerDbm = -10.0,
                TargetMaxSpurDbc = -120.0
            },
            Stages =
            [
                new Stage
                {
                    Id = "mx9", Name = "Mix9", PartNumber = "M9", Kind = StageKind.Mixer,
                    GainDb = -7.0, NfDb = 7.0,
                    Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 1200.0, LoDriveDbm = 13.0, SpurTable = spurTable }
                }
            ]
        };
        var eval = CascadeEngine.EvaluateChain(proj);
        var snap = EngineeringReportSnapshot.Build(proj, eval, spurMaxOrderOverride: 9);
        var spurSpec = snap.SpecChecks.FirstOrDefault(s => s.Name.Contains("杂散"));
        TestHarness.Assert(spurSpec != null && !spurSpec.Passed,
            $"Snapshot spec check with spurMaxOrderOverride=9 & TargetMaxSpurDbc=-120 must FAIL on -114 dBc (5,4) spur (got Passed={spurSpec?.Passed}, Val={spurSpec?.ActualText})");

        // 2. WordReportExporter + CustomDiagramExporter survive unpaired UTF-16 surrogate & \uFFFE and emit flipH=1
        string workDir = Path.Combine(AppContext.BaseDirectory, $"_tmp_b5_exp_{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);
        try
        {
            string docxPath = Path.Combine(workDir, "report.docx");
            WordReportExporter.ExportProposalDocx(docxPath, proj, eval, spurMaxOrderOverride: 9);
            using var zip = ZipFile.OpenRead(docxPath);
            using var sr = new StreamReader(zip.GetEntry("word/document.xml")!.Open(), Encoding.UTF8);
            string docXml = sr.ReadToEnd();
            TestHarness.Assert(!docXml.Contains('\uD800') && !docXml.Contains('\uFFFE'),
                "Word document.xml must strip unpaired UTF-16 surrogates and U+FFFE");

            var diag = new CustomDiagramDocument
            {
                Title = "Diag",
                Nodes =
                [
                    new DiagramNode { Id = "n1", Title = null!, Symbol = DiagramSymbolKind.Lna, FlipHorizontal = true, X = 100, Y = 100 }
                ]
            };
            string drawioXml = CustomDiagramExporter.RenderDrawioXml(diag);
            TestHarness.Assert(drawioXml.Contains("flipH=1;", StringComparison.Ordinal),
                "RenderDrawioXml must preserve FlipHorizontal via flipH=1;");
        }
        finally
        {
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, true); } catch { }
        }

        // 3. Stopband-only filter (Start=null, Stop=null, StopbandBands populated)
        var sbOnlyFilter = new Stage
        {
            Id = "f-sb", Name = "NotchOnly", Kind = StageKind.Filter, FilterType = FilterType.BandPass,
            GainDb = -1.0, NfDb = 1.0,
            FilterPassbandStartMhz = null, FilterPassbandStopMhz = null,
            FilterStopbandBands = [new FilterStopbandSpec { FreqStartMhz = 1500.0, FreqStopMhz = 2500.0, RejectionDb = 60.0 }]
        };
        TestHarness.AssertNear(SParamEngine.ComputeStageFilterDeltaDb(2000.0, sbOnlyFilter, 2000.0), -60.0, 1e-3, "Stopband-only inside stopband");
        TestHarness.AssertNear(SParamEngine.ComputeStageFilterDeltaDb(1000.0, sbOnlyFilter, 2000.0), 0.0, 1e-3, "Stopband-only outside stopband");

        // 4. SFB CoversFrequency returns false inside custom stopband
        var sfbCh = new FilterBankChannel
        {
            Name = "B1", FilterType = FilterType.BandPass, FreqStartMhz = 1000.0, FreqStopMhz = 3000.0,
            StopbandBands = [new FilterStopbandSpec { FreqStartMhz = 1900.0, FreqStopMhz = 2100.0, RejectionDb = 50.0 }]
        };
        TestHarness.Assert(!sfbCh.CoversFrequency(2000.0), "SFB channel must not report CoversFrequency=true inside explicit stopband");
        TestHarness.Assert(sfbCh.CoversFrequency(1500.0), "SFB channel should report CoversFrequency=true in passband");

        // 5. MixerSpurTable ignores stale CustomOverrides when Preset != Custom & rejects NaN
        var tbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
        double default22 = tbl.GetBaseDbc(2, 2);
        tbl.CustomOverrides["2x2"] = -20.0; // stale override while Preset != Custom
        TestHarness.AssertNear(tbl.GetBaseDbc(2, 2), default22, 1e-6, "Non-Custom preset must ignore stale CustomOverrides");
        tbl.SetCustomCellDbc(2, 2, double.NaN);
        TestHarness.Assert(tbl.Preset != MixerSpurTablePreset.Custom, "NaN input must be rejected by SetCustomCellDbc");

        // 6. Active mixer without OIP3 must NOT be classified as IsConfirmedLinearPassiveChain
        var mixProj = new ChainProject
        {
            Config = new SystemConfig { CenterFreqMhz = 500.0, BandwidthMhz = 10.0, InputPowerDbm = -30.0 },
            Stages = [new Stage { Id = "mx1", Name = "Mixer", Kind = StageKind.Mixer, GainDb = -7.0, NfDb = 8.0, Oip3Dbm = null, Mixer = new MixerSpec() }]
        };
        var mixEval = CascadeEngine.EvaluateChain(mixProj);
        TestHarness.Assert(!CascadeEngine.IsConfirmedLinearPassiveChain(mixEval),
            "Chain containing an active Mixer without OIP3 must NOT be treated as linear passive");
    }
}
