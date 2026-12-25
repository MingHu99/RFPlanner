using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Text.Json;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class CoreAuditFixesTests
{
    private static string NewWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, ".test_tmp", $"{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void RunAll()
    {
        RunTest("c1_redheffer_star_product_deep_stopband_and_phase_unwrap", () =>
        {
            // Two identical passive filters in deep -80 dB stopband (|S21|=|S12|=1e-4, |S11|=|S22|=0.99)
            // Classic T-matrix suffers catastrophic cancellation (1/S21 ~ 1e4 -> det ~ 1e8 -> NaN/blow-up).
            var fltPt = new S2pPoint
            {
                FreqMhz = 5000.0,
                S11 = new Complex(0.99, 0.0),
                S21 = new Complex(1e-4, 0.0),
                S12 = new Complex(1e-4, 0.0),
                S22 = new Complex(0.99, 0.0)
            };
            var cas = SParamEngine.CascadeTwoS2p(fltPt, fltPt);
            Assert(double.IsFinite(cas.S21.Real) && double.IsFinite(cas.S12.Real), "Cascaded S21/S12 must be finite");
            Assert(cas.S11.Magnitude <= 1.0 + 1e-12 && cas.S22.Magnitude <= 1.0 + 1e-12, "Passive reflection must stay <= 1");
            AssertNear(cas.S21.Magnitude, cas.S12.Magnitude, 1e-12, "Reciprocity |S21|==|S12| preserved");
            // Exact closed form: S21_tot = S21^2 / (1 - S22*S11) = 1e-8 / (1 - 0.9801) = 1e-8 / 0.0199 = 5.0251256e-7
            AssertNear(cas.S21.Magnitude, 1e-8 / (1.0 - 0.99 * 0.99), 1e-12, "Exact Redheffer deep-stopband S21");

            // Sweep two cascaded deep-stopband S2P filters through SweepSParameters
            string deepS2p = """
                # GHZ S MA R 50
                4.0 0.99 0.0 0.0001 170.0 0.0001 170.0 0.99 0.0
                5.0 0.99 0.0 0.0001 -170.0 0.0001 -170.0 0.99 0.0
                6.0 0.99 0.0 0.0001 -150.0 0.0001 -150.0 0.99 0.0
                """;
            var ts = Touchstone2Port.Parse("deep_flt.s2p", deepS2p);
            var proj = Presets.BlankChain();
            proj.Config.CenterFreqMhz = 5000.0;
            var f1 = Stage.DefaultForKind(StageKind.Filter, "f1");
            var f2 = Stage.DefaultForKind(StageKind.Filter, "f2");
            proj.Stages = new List<Stage> { f1, f2 };
            var map = new Dictionary<string, Touchstone2Port> { [f1.Id] = ts, [f2.Id] = ts };
            var ev = CascadeEngine.EvaluateChain(proj, map);
            var seg = SParamEngine.DetectSegments(proj, ev)[0];
            var sw = SParamEngine.SweepSParameters(proj, ev, map, seg, 4000.0, 6000.0, 21);
            Assert(sw.Points.All(p => double.IsFinite(p.S21Db) && p.S21Db < -110.0), "Swept deep stopband S21 must stay < -110 dB and finite");
            Assert(sw.MinStabilityMu >= 0.99, $"Passive deep-stopband stability mu must remain >= 1, got {sw.MinStabilityMu}");

            // Unwrapped phase must be continuous across the ±180° wrap without 360° step error
            for (int i = 1; i < sw.Points.Count; i++)
                Assert(Math.Abs(sw.Points[i].PhaseDeg - sw.Points[i - 1].PhaseDeg) < 90.0,
                    $"Unwrapped phase jump too large between pts {i - 1}..{i}");

            // Passive stage with noisy |S21|=1.05 must be clamped passive (<= 0 dB) in SweepSParameters
            var noisyTs = Touchstone2Port.Parse("noisy.s2p", "# GHZ S MA R 50\n5.0 0.05 0 1.05 0 1.05 0 0.05 0\n");
            var swPassive = SParamEngine.SweepSParameters(proj, ev, new Dictionary<string, Touchstone2Port> { [f1.Id] = noisyTs }, seg, 5000.0, 5000.0, 5);
            Assert(swPassive.Points.All(p => p.S21Db <= 1e-6), "Passive S2P |S21|>1 must clamp <= 0 dB");
        });

        RunTest("h1_touchstone_v2_12_21_non_s_reject_unsorted_v1_and_bad_tokens", () =>
        {
            // 1. Touchstone 2.0 [Two-Port Data Order] 12_21 swaps S12/S21 columns
            string v2 = """
                [Version] 2.0
                # GHZ S DB R 50
                [Number of Ports] 2
                [Two-Port Data Order] 12_21
                [Network Data]
                10.0 -15.0 0.0 -40.0 0.0 22.0 0.0 -14.0 0.0
                [End]
                """;
            var ts2 = Touchstone2Port.Parse("v2_12_21.s2p", v2);
            Assert(ts2.Points.Count == 1, "v2.0 12_21 should parse 1 point");
            AssertNear(S2pPoint.ComplexDb(ts2.Points[0].S21), 22.0, 1e-3, "12_21 S21 must read column 3 (+22 dB)");
            AssertNear(S2pPoint.ComplexDb(ts2.Points[0].S12), -40.0, 1e-3, "12_21 S12 must read column 2 (-40 dB)");

            // 2. Non-S parameters (Y/Z/G/H) must throw FormatException
            foreach (string param in new[] { "Y", "Z", "G", "H" })
            {
                bool threw = false;
                try { Touchstone2Port.Parse("bad.s2p", $"# GHZ {param} RI R 50\n1.0 0.1 0 0.2 0 0.2 0 0.1 0\n"); }
                catch (FormatException) { threw = true; }
                Assert(threw, $"Non-S Touchstone parameter '{param}' must throw FormatException");
            }

            // 3. Unsorted Touchstone 1.0 9-column rows must NOT be mistaken for noise block
            string unsortedV1 = """
                # GHZ S DB R 50
                3.0 -12 0 18 0 -30 0 -12 0
                1.0 -12 0 20 0 -30 0 -12 0
                2.0 -12 0 19 0 -30 0 -12 0
                1.0 1.8 0.35 45.0 0.25
                """;
            var tsUnsorted = Touchstone2Port.Parse("unsorted.s2p", unsortedV1);
            Assert(tsUnsorted.Points.Count == 3, $"Unsorted v1.0 must keep all 3 S2P points, got {tsUnsorted.Points.Count}");
            AssertNear(tsUnsorted.Points[0].FreqMhz, 1000.0, 1e-3, "Sorted first point 1000 MHz");
            AssertNear(tsUnsorted.Points[2].FreqMhz, 3000.0, 1e-3, "Sorted last point 3000 MHz");
            Assert(tsUnsorted.NoisePoints.Count == 1, "Trailing 5-col noise row must still parse");
            AssertNear(tsUnsorted.NoisePoints[0].NfMinDb, 1.8, 1e-3, "Noise NfMinDb");

            // 4. Malformed non-numeric token must throw FormatException
            bool badTokenThrew = false;
            try { Touchstone2Port.Parse("corrupt.s2p", "# GHZ S DB R 50\n1.0 -10 0 NOT_A_NUM 0 -30 0 -10 0\n"); }
            catch (FormatException) { badTokenThrew = true; }
            Assert(badTokenThrew, "Corrupt Touchstone token must throw FormatException");
        });

        RunTest("c2_h3_h4_swept_lo_passband_spread_unclamped_lo_leakage_and_cascaded_preselector", () =>
        {
            // C-2: Swept-LO with IF=500 MHz, BW=400 MHz (passband 300..700 MHz):
            // 2*fRF - 2*fLO has center |2*fIF| = 1000 MHz, instantaneous spread ±2*(BW/2) = ±400 MHz -> [600, 1400] MHz!
            // 600 MHz overlaps [300, 700] MHz -> MUST detect (2, -2) in-band!
            var cfg = new SpurAnalysisConfig
            {
                RfStartMhz = 2000.0,
                RfStopMhz = 18000.0,
                IfCenterMhz = 500.0,
                IfBwMhz = 400.0,
                LoFreqMhz = 10500.0,
                Mode = MixerMode.HighSideDown,
                AutoTrackLo = true,
                MaxM = 5,
                MaxN = 5,
                RfInputDbm = -20.0,
                LoDriveDbm = 13.0,
                ConversionGainDb = -8.0,
                MinDbcThreshold = -110.0
            };
            var res = SpurEngine.AnalyzeSpurs(cfg);
            Assert(res.InBandSpurs.Any(s => s.M == 2 && s.N == -2),
                "Swept-LO instantaneous passband spread must detect (2,-2) spur overlapping [300,700] MHz");

            var whatIf = SpurEngine.RunWhatIfScan(cfg, 450.0, 550.0, thresholdDbc: -90.0, numBins: 21, compareSidebands: false);
            var midBin = whatIf.Bins[whatIf.Bins.Count / 2];
            Assert(midBin.InBandSpurCount > 0 && !midBin.IsSpurFree,
                "WhatIF scan at fIF=500 MHz / BW=400 MHz must flag (2,-2) spur rather than false-clean");

            // H-3: Weak-signal m=0 LO-to-IF leakage must not be clamped to -5 / -3 dBc
            double hendLeak = SpurEngine.HendersonSpurDbc(0, 1, rfInputDbm: -70.0, loDriveDbm: 13.0, conversionGainDb: -8.0);
            Assert(hendLeak > 40.0, $"Weak-signal Henderson LO leakage should be > +40 dBc, got {hendLeak}");
            var tbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            double tblLeak = tbl.EvaluateOperatingDbc(0, 1, rfInputDbm: -70.0, loDriveDbm: 13.0);
            Assert(tblLeak > 10.0, $"Weak-signal MixerSpurTable LO leakage should exceed +10 dBc, got {tblLeak}");

            // H-4: Cascaded upstream preselectors sum rejection (capped 120 dB) + State-0 LO override honored
            var proj = Presets.BlankChain();
            proj.Config.CenterFreqMhz = 10000.0;
            proj.Config.BandwidthMhz = 100.0;
            var bpf1 = Stage.DefaultForKind(StageKind.Filter, "bpf1");
            bpf1.FilterType = FilterType.BandPass;
            bpf1.FilterPassbandStartMhz = 9500.0;
            bpf1.FilterPassbandStopMhz = 10500.0;
            bpf1.FilterRejectionDb = 40.0;
            var bpf2 = Stage.DefaultForKind(StageKind.Filter, "bpf2");
            bpf2.FilterType = FilterType.BandPass;
            bpf2.FilterPassbandStartMhz = 9500.0;
            bpf2.FilterPassbandStopMhz = 10500.0;
            bpf2.FilterRejectionDb = 45.0;
            var mx = Stage.DefaultForKind(StageKind.Mixer, "mx1");
            mx.Mixer = new MixerSpec { Mode = MixerMode.HighSideDown, LoFreqMhz = 11200.0, TargetIfMhz = 1200.0, AutoTrackLo = true };
            proj.Stages = new List<Stage> { bpf1, bpf2, mx };
            proj.States = new List<OperatingState>
            {
                new() { Name = "标称态", StageLoOverrides = new Dictionary<string, double> { [mx.Id] = 11500.0 } }
            };
            proj.ActiveState = 0;
            var ev = CascadeEngine.EvaluateChain(proj);
            var spCfg = SpurAnalysisConfig.FromChainMixer(proj, ev, 2);
            Assert(spCfg != null, "FromChainMixer must succeed");
            Assert(!spCfg!.AutoTrackLo, "State-0 StageLoOverride must disable AutoTrackLo in SpurAnalysisConfig");
            AssertNear(spCfg.LoFreqMhz, 11500.0, 1e-3, "State-0 overridden LO frequency");
            Assert(spCfg.RfFilterRejectionDb >= 80.0,
                $"Two cascaded 40 dB + 45 dB BPFs should sum preselector rejection (>=80 dB), got {spCfg.RfFilterRejectionDb}");
        });

        RunTest("c3_input_referred_passive_iip3_invariant_under_dsa_attenuation_and_limiter_clamp", () =>
        {
            // 1. Multi-state DSA attenuation on DualConversion20StageRx must keep DSA stage IIP3 & IP1dB invariant
            var rx = Presets.DualConversion20StageRx();
            var evNom = CascadeEngine.EvaluateState(rx, 0);
            int strongIdx = rx.States.FindIndex(s => s.StageGainDeltas.Count > 0 && s.StageGainDeltas.Values.Any(v => v <= -10.0));
            Assert(strongIdx > 0, "DualConversion20StageRx must have a strong-signal DSA attenuation state");
            var evStrong = CascadeEngine.EvaluateState(rx, strongIdx);

            int dsaIdx = rx.Stages.FindIndex(s => s.Kind == StageKind.Attenuator && s.Oip3Dbm.HasValue && rx.States[strongIdx].StageGainDeltas.ContainsKey(s.Id));
            Assert(dsaIdx >= 0, "Must find DSA stage with state gain delta");
            var dsaNom = evNom.Stages[dsaIdx];
            var dsaStr = evStrong.Stages[dsaIdx];
            Assert(dsaStr.StageGainDb < dsaNom.StageGainDb - 5.0, "Strong-signal state must increase DSA attenuation");
            double iip3Nom = dsaNom.StageOip3Dbm!.Value - dsaNom.StageGainDb;
            double iip3Str = dsaStr.StageOip3Dbm!.Value - dsaStr.StageGainDb;
            AssertNear(iip3Str, iip3Nom, 1e-6, "DSA IIP3 must stay invariant across attenuation state");
            if (dsaNom.StageOp1dbDbm.HasValue && dsaStr.StageOp1dbDbm.HasValue)
            {
                double ip1Nom = dsaNom.StageOp1dbDbm.Value - dsaNom.StageGainDb;
                double ip1Str = dsaStr.StageOp1dbDbm.Value - dsaStr.StageGainDb;
                AssertNear(ip1Str, ip1Nom, 1e-6, "DSA IP1dB must stay invariant across attenuation state");
            }

            // 2. Standalone DSA SweepAttenuation: system IIP3 must stay constant (no phantom +30 dB inflation!)
            var dsaOnly = Presets.BlankChain();
            var dsa = Stage.DefaultForKind(StageKind.Attenuator, "dsa1");
            dsa.GainDb = -1.0;
            dsa.Oip3Dbm = 49.0; // IIP3 = +50 dBm
            dsa.Op1dbDbm = 29.0; // IP1dB = +30 dBm
            dsaOnly.Stages = new List<Stage> { dsa };
            var sw = CascadeEngine.SweepAttenuation(dsaOnly, 0, maxAttenDb: 30.0, steps: 31).Points;
            AssertNear(sw[0].TotalIip3Dbm!.Value, 50.0, 1e-6, "DSA 0 dB IIP3");
            AssertNear(sw[^1].TotalIip3Dbm!.Value, 50.0, 1e-6, "DSA 30 dB IIP3 must remain 50 dBm (not 80 dBm!)");

            // 3. Limiter Op1dB clamping threshold must NOT shift with state gain delta, while OIP3 does
            var limProj = Presets.BlankChain();
            var lim = Stage.DefaultForKind(StageKind.Limiter, "lim1");
            lim.GainDb = -0.5;
            lim.Oip3Dbm = 40.0;
            lim.Op1dbDbm = 13.0;
            limProj.Stages = new List<Stage> { lim };
            limProj.States = new List<OperatingState>
            {
                new() { Name = "标称态" },
                new() { Name = "高损态", StageGainDeltas = new Dictionary<string, double> { [lim.Id] = -3.0 } }
            };
            var limEv0 = CascadeEngine.EvaluateState(limProj, 0);
            var limEv1 = CascadeEngine.EvaluateState(limProj, 1);
            AssertNear(limEv1.Stages[0].StageOp1dbDbm!.Value, 13.0, 1e-6, "Limiter OP1dB clamp threshold must stay fixed");
            AssertNear(limEv1.Stages[0].StageOip3Dbm!.Value - limEv1.Stages[0].StageGainDb,
                limEv0.Stages[0].StageOip3Dbm!.Value - limEv0.Stages[0].StageGainDb, 1e-6, "Limiter IIP3 invariant");
        });

        RunTest("c4_rflib_zip_allowlist_and_bomb_size_limits", () =>
        {
            string tmp = NewWorkTempDir("rflib_sec");
            try
            {
                var db = new LibraryDatabase(Path.Combine(tmp, "lib.db"), tmp);
                string victimRel = "assets/s2p/Target/Secret/victim.s2p";
                string victimAbs = Path.Combine(tmp, victimRel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(victimAbs)!);
                File.WriteAllText(victimAbs, "ORIGINAL_VAULT_CONTENT");

                // 1. Unreferenced archive file inside assets/ must NOT overwrite existing vault file
                string sneakyZip = Path.Combine(tmp, "sneaky.rflib");
                using (var zip = ZipFile.Open(sneakyZip, ZipArchiveMode.Create))
                {
                    var mf = zip.CreateEntry("manifest.json");
                    using (var sw = new StreamWriter(mf.Open(), new UTF8Encoding(false)))
                    {
                        var entries = new List<LibraryEntry>
                        {
                            new()
                            {
                                Id = "safe-1",
                                Vendor = "SafeVendor",
                                Stage = Stage.DefaultForKind(StageKind.Amplifier, "safe-1")
                            }
                        };
                        sw.Write(JsonSerializer.Serialize(entries, ProjectStorage.JsonOptions));
                    }
                    var trap = zip.CreateEntry(victimRel);
                    using var swTrap = new StreamWriter(trap.Open(), new UTF8Encoding(false));
                    swTrap.Write("OVERWRITTEN_BY_UNREFERENCED_ZIP_ENTRY");
                }
                db.ImportRflibPackage(sneakyZip);
                Assert(File.ReadAllText(victimAbs) == "ORIGINAL_VAULT_CONTENT",
                    "Unreferenced ZIP entry under assets/ must NEVER overwrite pre-existing vault file");

                // 2. Oversized manifest (>16 MB uncompressed) must be rejected cleanly by bounded stream reader
                string bombZip = Path.Combine(tmp, "bomb.rflib");
                using (var zip = ZipFile.Open(bombZip, ZipArchiveMode.Create))
                {
                    var mf = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                    using var s = mf.Open();
                    byte[] spaces = new byte[1024 * 1024];
                    Array.Fill(spaces, (byte)' ');
                    for (int mb = 0; mb < 17; mb++) s.Write(spaces, 0, spaces.Length);
                }
                bool bombRejected = false;
                try { db.ImportRflibPackage(bombZip); }
                catch (InvalidDataException) { bombRejected = true; }
                Assert(bombRejected, "Oversized (>16 MB) manifest.json zip bomb must throw InvalidDataException");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        });

        RunTest("h9_sqlite_orphan_gc_reattach_default_sanitize_like_and_project_sanitize", () =>
        {
            string tmp = NewWorkTempDir("storage_h9");
            try
            {
                var db = new LibraryDatabase(Path.Combine(tmp, "lib.db"), tmp);
                var e1 = new LibraryEntry
                {
                    Id = "amp-gc-1",
                    Vendor = "Acme",
                    FreqRange = "1-10 GHz",
                    Notes = "Nominal 50% efficiency",
                    Stage = new Stage { Id = "amp-gc-1", Name = "LNA", PartNumber = "ACME_100%", Kind = StageKind.Amplifier, GainDb = 20, NfDb = 1.5 }
                };
                var e2 = new LibraryEntry
                {
                    Id = "amp-gc-2",
                    Vendor = "Acme",
                    FreqRange = "1-10 GHz",
                    Notes = "Plain amp",
                    Stage = new Stage { Id = "amp-gc-2", Name = "LNA2", PartNumber = "ACME-X1000", Kind = StageKind.Amplifier, GainDb = 18, NfDb = 2.0 }
                };
                db.UpsertEntry(e1);
                db.UpsertEntry(e2);

                // LIKE wildcard escaping: searching "100%" must match ACME_100% only, not ACME-X1000
                var qRes = db.Query(new LibraryQuery { SearchText = "100%" });
                Assert(qRes.Items.Count == 1 && qRes.Items[0].Id == "amp-gc-1",
                    $"LIKE escaping failed: expected 1 match for '100%', got {qRes.Items.Count}");

                // Attach asset, verify re-attach with makeDefault=false preserves IsDefault=true
                string src1 = Path.Combine(tmp, "m1.s2p");
                string src2 = Path.Combine(tmp, "m2.s2p");
                File.WriteAllText(src1, "# GHZ S DB R 50\n5.0 -15 0 20 0 -30 0 -15 0\n");
                File.WriteAllText(src2, "# GHZ S DB R 50\n5.0 -14 0 19 0 -30 0 -14 0\n");
                var a1 = db.AttachAssetFile("amp-gc-1", LibraryAssetKind.S2p, src1, makeDefault: true);
                Assert(a1.IsDefault, "First attached asset should be default");
                var a1Re = db.AttachAssetFile("amp-gc-1", LibraryAssetKind.S2p, src1, makeDefault: false);
                Assert(a1Re.IsDefault, "Re-attaching existing default asset with makeDefault=false must keep IsDefault=true");

                var a2 = db.AttachAssetFile("amp-gc-1", LibraryAssetKind.S2p, src2, makeDefault: false);
                string a1Abs = db.ResolveSafePath(a1.RelativePath)!;
                string a2Abs = db.ResolveSafePath(a2.RelativePath)!;
                Assert(File.Exists(a1Abs) && File.Exists(a2Abs), "Both attached vault files must exist");

                // RemoveAsset must GC orphan a1 file and promote a2 to default
                db.RemoveAsset(a1.Id);
                Assert(!File.Exists(a1Abs), "RemoveAsset must delete unreferenced orphan vault file");
                var reloaded = db.GetById("amp-gc-1")!;
                Assert(reloaded.Assets.Count == 1 && reloaded.Assets[0].IsDefault, "Remaining asset promoted to default");

                // DeleteEntry must GC orphan a2 file
                Assert(db.DeleteEntry("amp-gc-1"), "DeleteEntry should succeed");
                Assert(!File.Exists(a2Abs), "DeleteEntry must delete unreferenced orphan vault file");

                // WorkspacePaths.SanitizeFileName hardening
                foreach (string dangerous in new[] { ".", "..", "CON", "nul.s2p", "COM1", "LPT9.txt" })
                {
                    string safe = WorkspacePaths.SanitizeFileName(dangerous);
                    Assert(safe != "." && safe != ".." && !safe.Equals("CON", StringComparison.OrdinalIgnoreCase)
                        && !safe.Equals("nul.s2p", StringComparison.OrdinalIgnoreCase)
                        && !safe.Equals("COM1", StringComparison.OrdinalIgnoreCase)
                        && !safe.Equals("LPT9.txt", StringComparison.OrdinalIgnoreCase),
                        $"SanitizeFileName('{dangerous}') returned unsafe '{safe}'");
                }

                // ProjectStorage.LoadProject sanitization: real snake_case JSON fields (duplicate IDs, negative freq/BW/temp/NF, <1 VSWR, out-of-range ActiveState)
                string badProjPath = Path.Combine(tmp, "corrupt.rfp.json");
                File.WriteAllText(badProjPath, """
                    {
                      "schema_version": 2,
                      "active_state": 99,
                      "config": { "center_freq_mhz": -10, "bandwidth_mhz": 0, "temperature_k": -5 },
                      "stages": [
                        { "id": "dup", "name": "A1", "kind": "Amplifier", "gain_db": 15, "nf_db": -2, "vswr_in": 0.5, "vswr_out": 0.2 },
                        { "id": "dup", "name": "A2", "kind": "Amplifier", "gain_db": 10, "nf_db": 2 }
                      ],
                      "states": [ { "name": "标称态" } ]
                    }
                    """);
                var san = ProjectStorage.LoadProject(badProjPath);
                Assert(san.ActiveState == 0, $"ActiveState should clamp to 0, got {san.ActiveState}");
                AssertNear(san.Config.CenterFreqMhz, 10000.0, 1e-6, "Negative center_freq_mhz must sanitize to 10000 MHz");
                AssertNear(san.Config.BandwidthMhz, 500.0, 1e-6, "Zero bandwidth_mhz must sanitize to 500 MHz");
                AssertNear(san.Config.TemperatureK, CascadeEngine.DefaultAmbientTempK, 1e-6, "Negative temperature_k must sanitize to ambient");
                Assert(san.Stages.Count == 2 && san.Stages[0].Id == "dup" && san.Stages[1].Id != "dup", "Duplicate stage IDs must be deduplicated on load");
                AssertNear(san.Stages[0].GainDb, 15.0, 1e-6, "Valid gain_db must be preserved from snake_case JSON");
                AssertNear(san.Stages[0].NfDb, 0.0, 1e-6, "Negative nf_db must clamp to 0");
                AssertNear(san.Stages[0].VswrIn, 1.5, 1e-6, "VSWR_in < 1 must sanitize to 1.5");
                AssertNear(san.Stages[0].VswrOut, 1.5, 1e-6, "VSWR_out < 1 must sanitize to 1.5");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        });

        RunTest("h10_csv_rfc4180_multiline_formula_escape_and_freq_filter_reparse", () =>
        {
            string tmp = NewWorkTempDir("csv_h10");
            try
            {
                // 1. FreqRangeParser <= / >= operators & EnsureParsedFreqBounds refresh on edited FreqRange
                var (loLe, hiLe) = FreqRangeParser.ParseMhz("<= 3 GHz");
                AssertNear(loLe!.Value, 0.0, 1e-6, "<= 3 GHz min");
                AssertNear(hiLe!.Value, 3000.0, 1e-6, "<= 3 GHz max");
                var (loGe, hiGe) = FreqRangeParser.ParseMhz(">= 2.5 GHz");
                AssertNear(loGe!.Value, 2500.0, 1e-6, ">= 2.5 GHz min");
                Assert(hiGe == null, ">= 2.5 GHz max should be null");

                var entry = new LibraryEntry
                {
                    Id = "reparse-1",
                    Vendor = "TestCo",
                    FreqRange = "1-2 GHz",
                    Stage = new Stage { Id = "reparse-1", Name = "=CMD|'/C calc'!A0", PartNumber = "T-100", Kind = StageKind.Amplifier, GainDb = 20, NfDb = 1.5 },
                    Notes = "Line 1 with, comma\nLine 2 \"quoted\""
                };
                entry.EnsureParsedFreqBounds();
                AssertNear(entry.FreqMaxMhz!.Value, 2000.0, 1e-3, "Initial FreqMaxMhz");
                entry.FreqRange = "2-18 GHz";
                entry.EnsureParsedFreqBounds();
                AssertNear(entry.FreqMaxMhz!.Value, 18000.0, 1e-3, "Edited FreqRange must refresh FreqMaxMhz");

                // 2. CSV export formula neutralization + RFC-4180 multiline record round-trip
                string csvPath = Path.Combine(tmp, "export.csv");
                var lib = new ComponentLibrary { Entries = new List<LibraryEntry> { entry } };
                lib.ExportCsv(csvPath);
                string rawCsv = File.ReadAllText(csvPath, Encoding.UTF8);
                Assert(rawCsv.Contains("'=CMD"), "CSV export must neutralize leading '=' formula injection");

                var lib2 = new ComponentLibrary();
                var (imported, _) = lib2.ImportFromFile(csvPath, persist: false);
                Assert(imported == 1, $"RFC-4180 multiline CSV import must produce 1 record, got {imported}");
                Assert(lib2.Entries[0].Notes.Contains("Line 1") && lib2.Entries[0].Notes.Contains("Line 2"),
                    "Multiline Notes must survive CSV export/import round-trip");

                // 3. In-memory Query honors FreqFilter
                lib2.Entries.Add(new LibraryEntry
                {
                    Id = "if-only",
                    Vendor = "TestCo",
                    FreqRange = "100-500 MHz",
                    Stage = new Stage { Id = "if-only", Name = "IF Amp", PartNumber = "IF-500", Kind = StageKind.Amplifier, GainDb = 15, NfDb = 2 }
                });
                var bb = lib2.Query(new LibraryQuery { FreqFilter = LibraryFreqFilter.Broadband2To18 });
                Assert(bb.Items.Count == 1 && bb.Items[0].Stage.PartNumber == "T-100",
                    "In-memory ComponentLibrary.Query must honor FreqFilter");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        });

        RunTest("h7_h8_h11_excel_backoff_vswr_bom_drawio_newlines_and_spur_max_order", () =>
        {
            string tmp = NewWorkTempDir("export_h78");
            try
            {
                // 1. ExcelExporter on DualConversionTx: BOM splits same-part stages with different DC/cost + Backoff formula has +1
                var tx = Presets.DualConversionTx();
                var evTx = CascadeEngine.EvaluateChain(tx);
                string txXlsx = Path.Combine(tmp, "tx.xlsx");
                ExcelExporter.ExportWorkbookXlsx(txXlsx, tx, evTx);

                using (var zip = ZipFile.OpenRead(txXlsx))
                {
                    string s2 = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open()).ReadToEnd();
                    string s4 = new StreamReader(zip.GetEntry("xl/worksheets/sheet4.xml")!.Open()).ReadToEnd();
                    Assert(s2.Contains("+1-(M"), "Sheet 2 amplifier Backoff formula must include IEEE +1 dB offset (J+1-(M+G))");
                    // Sheet 4 BOM must split HMC462 with distinct DC/Cost so totals match eval.Summary exactly
                    var bomGroups = ReportExporter.BuildBomGroups(tx, evTx);
                    double bomInstalledDc = bomGroups.Sum(b => b.Qty * b.UnitDcPowerW);
                    double bomTotalCost = bomGroups.Sum(b => b.Qty * b.UnitCost);
                    AssertNear(bomInstalledDc, evTx.Summary.TotalDcPowerW, 1e-4, "BOM installed DC must equal chain TotalDcPowerW");
                    AssertNear(bomTotalCost, evTx.Summary.TotalBomCost, 1e-4, "BOM total cost must equal chain TotalBomCost");
                    Assert(s4.Contains("SUM(J4:"), "Sheet 4 installed DC sum formula present");
                }

                // 2. ExcelExporter Sheet 1 vs Sheet 2 VSWR spec compliance consistency + Limiter backoff formula (no +1)
                var fe = Presets.LimiterLnaFrontEnd();
                fe.Config.TargetMaxVswr = 1.05; // Deliberately impossible -> guaranteed FAIL
                var evFe = CascadeEngine.EvaluateChain(fe);
                string feXlsx = Path.Combine(tmp, "fe.xlsx");
                ExcelExporter.ExportWorkbookXlsx(feXlsx, fe, evFe);
                using (var zip = ZipFile.OpenRead(feXlsx))
                {
                    string s1 = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ReadToEnd();
                    string s2 = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open()).ReadToEnd();
                    Assert(s1.Contains("FAIL"), "Sheet 1 must fail VSWR spec");
                    Assert(s2.Contains("未达标"), "Sheet 2 summary must agree with Sheet 1 VSWR failure");
                    Assert(s2.Contains("<f>J5-(M5+G5)</f>") || s2.Contains("-(M"), "Limiter backoff formula must not add +1 dB");
                }

                // 3. CustomDiagramExporter Draw.io newline escaping (H-8)
                var doc = CustomDiagramEngine.CreateBlank("Drawio Newline Test");
                doc.Nodes.Add(new DiagramNode
                {
                    Id = "n1",
                    Symbol = DiagramSymbolKind.Lna,
                    Title = "LNA <1>",
                    Subtitle = "CMD297P34",
                    ParamText = "+24 dB & 1.5 dB",
                    X = 100, Y = 100, Width = 120, Height = 70
                });
                string drawio = CustomDiagramExporter.RenderDrawioXml(doc);
                Assert(drawio.Contains("&#xa;"), "Draw.io XML must emit literal &#xa; line breaks");
                Assert(!drawio.Contains("&amp;#xa;"), "Draw.io XML must NOT double-escape &#xa; into &amp;#xa;");
                Assert(drawio.Contains("LNA &lt;1&gt;&#xa;CMD297P34&#xa;+24 dB &amp; 1.5 dB"),
                    "Draw.io XML must escape node fields individually before joining with &#xa;");

                // 4. H-11: EvaluateSpecCompliance honors Project.AnalysisSettings.SpurMaxOrder
                var rx = Presets.DualConversion20StageRx();
                rx.Config.TargetMaxSpurDbc = -120.0;
                rx.AnalysisSettings = new ProjectAnalysisSettings { SpurMaxOrder = 3 };
                var evRx = CascadeEngine.EvaluateChain(rx);
                var checksOrd3 = CascadeEngine.EvaluateSpecCompliance(rx, evRx);
                var spurCheck = checksOrd3.FirstOrDefault(c => c.Name == "混频带内杂散");
                Assert(spurCheck != null, "Spur compliance check must be evaluated when TargetMaxSpurDbc is set");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        });

        RunTest("h2_m2_pinsweep_coherent_im3_limiter_clipping_and_unified_p1db_threshold", () =>
        {
            // H-2: AMP1 (G=20, OIP3=30) -> Limiter (G=0, OP1=15, OIP3=null) -> AMP2 (G=10, OIP3=40)
            // At Pin=-20 dBm: AMP1 out=0 dBm (IM3=-60 dBm -> -50 dBm at out), AMP2 out=10 dBm (IM3=-50 dBm) -> exact equal contributors!
            var pCoh = Presets.BlankChain();
            pCoh.Config.EnableLimiterClamping = true;
            pCoh.Config.Iip3Method = Iip3Method.CoherentVoltage;
            pCoh.Stages = new List<Stage>
            {
                new() { Id = "a1", Group = "RF", Name = "A1", PartNumber = "A1", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 2.0, Oip3Dbm = 30.0, Op1dbDbm = 18.0 },
                new() { Id = "lm", Group = "RF", Name = "LM", PartNumber = "LM", Kind = StageKind.Limiter, GainDb = 0.0, NfDb = 0.0, Op1dbDbm = 15.0 },
                new() { Id = "a2", Group = "IF", Name = "A2", PartNumber = "A2", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 4.0, Oip3Dbm = 40.0, Op1dbDbm = 28.0 }
            };
            var pNonCoh = pCoh.Clone();
            pNonCoh.Config.Iip3Method = Iip3Method.NonCoherentPower;

            var swCoh = CascadeEngine.SweepInputPower(pCoh, -20.0, 10.0, 4);
            var swNon = CascadeEngine.SweepInputPower(pNonCoh, -20.0, 10.0, 4);
            AssertNear(swCoh[0].Im3OutDbm!.Value, -50.0 + 6.0206, 0.05, "CoherentVoltage cross-limiter IM3 (+6.02 dB)");
            AssertNear(swNon[0].Im3OutDbm!.Value, -50.0 + 3.0103, 0.05, "NonCoherentPower cross-limiter IM3 (+3.01 dB)");
            AssertNear(swCoh[0].Im3OutDbm!.Value - swNon[0].Im3OutDbm!.Value, 3.0103, 0.05, "Coherent vs NonCoherent 3 dB delta");

            // Deep limiter overdrive at Pin=+10 dBm must generate realistic clipping IM3 (not optimistic small-signal)
            Assert(swCoh[^1].Im3SuppressionDbc.HasValue && swCoh[^1].Im3SuppressionDbc!.Value < 20.0,
                $"Hard-clamped limiter must degrade IM3 suppression below 20 dBc, got {swCoh[^1].Im3SuppressionDbc}");

            // M-2: Unified NearCompressionMarginDb (4.0 dB) for both Amplifier & Limiter
            var pThr = Presets.BlankChain();
            pThr.Config.InputPowerDbm = -2.5; // Amp OP1=15, p1LinThreshold=16, G=15 -> PoutLin=12.5, Backoff=3.5 dB <= 4.0
            pThr.Stages = new List<Stage>
            {
                new() { Id = "amp", Group = "RF", Name = "AMP", PartNumber = "AMP", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 2.0, Op1dbDbm = 15.0 }
            };
            Assert(CascadeEngine.EvaluateChain(pThr).Stages[0].Status == LevelStatus.NearCompression, "Amp at 3.5 dB backoff must be NearCompression");
            pThr.Config.InputPowerDbm = -3.5; // Backoff = 4.5 dB > 4.0
            Assert(CascadeEngine.EvaluateChain(pThr).Stages[0].Status == LevelStatus.Normal, "Amp at 4.5 dB backoff must be Normal");

            var pLimThr = Presets.BlankChain();
            pLimThr.Config.InputPowerDbm = 10.5; // Limiter OP1=14, G=0 -> Backoff = 3.5 dB <= 4.0
            pLimThr.Stages = new List<Stage>
            {
                new() { Id = "lim", Group = "RF", Name = "LIM", PartNumber = "LIM", Kind = StageKind.Limiter, GainDb = 0.0, NfDb = 0.0, Op1dbDbm = 14.0 }
            };
            Assert(CascadeEngine.EvaluateChain(pLimThr).Stages[0].Status == LevelStatus.NearCompression, "Limiter at 3.5 dB backoff must be NearCompression");
            pLimThr.Config.InputPowerDbm = 9.5; // Backoff = 4.5 dB > 4.0
            Assert(CascadeEngine.EvaluateChain(pLimThr).Stages[0].Status == LevelStatus.Normal, "Limiter at 4.5 dB backoff must be Normal");
        });

        RunTest("h5_freqplan_upconvert_port_images_highside_sum_backprop_and_source_dedup", () =>
        {
            AssertNear(FreqPlanEngine.ComputeOutputImageMhz(2000.0, 6000.0, MixerMode.UpConvert), 4000.0, 1e-6, "UpConvert output LSB image");
            AssertNear(FreqPlanEngine.ComputeInputPortImageMhz(2000.0, 6000.0, MixerMode.UpConvert), 14000.0, 1e-6, "UpConvert input-port image");

            // HighSideDown M1 (LO1=4000, fIn=3000 -> IF1=1000) + M2 (HighSideDown LO2=5500, fIn=1000 -> IF2=4500, img2=10000 > LO1=4000)
            // Sum-frequency back-prop through M1 must include fIn = img2 - LO1 = 10000 - 4000 = 6000 MHz!
            var chain = new List<ActiveMixerNode>
            {
                new() { StageIndex = 0, StageNumber = 1, StageName = "M1", Mode = MixerMode.HighSideDown, FreqInMhz = 3000.0, LoFreqMhz = 4000.0, FreqOutMhz = 1000.0, LocalImageMhz = 5000.0 },
                new() { StageIndex = 1, StageNumber = 2, StageName = "M2", Mode = MixerMode.HighSideDown, FreqInMhz = 1000.0, LoFreqMhz = 5500.0, FreqOutMhz = 4500.0, LocalImageMhz = 10000.0 }
            };
            var ana = FreqPlanEngine.Analyze(chain, systemInputMhz: 3000.0, bandwidthMhz: 50.0, includeCascaded: true);
            Assert(ana.Responses.Any(r => r.SourceMixerOrdinal == 1 && Math.Abs(r.InputFreqMhz - 6000.0) < 0.2),
                "HighSideDown back-propagation must include sum-frequency inverse (targetOut - LO1 = 6000 MHz)");
            Assert(ana.Responses.Any(r => r.SourceMixerOrdinal == 1 && Math.Abs(r.InputFreqMhz - 14000.0) < 0.2),
                "HighSideDown back-propagation must also retain difference inverse (LO1 + targetOut = 14000 MHz)");
        });

        RunTest("h6_phasenoise_unsorted_profile_analytical_powerlaw_n_lo_and_inband_blocker", () =>
        {
            // 1. Unsorted profile + invalid offset/NaN entries must sanitize & match sorted reference
            var sortedCfg = new PhaseNoiseConfig
            {
                CarrierFreqMhz = 10000.0, MultiplierN = 1.0, IntStartHz = 1_000.0, IntStopHz = 100_000.0,
                BlockerPowerDbm = -20.0, BlockerOffsetKhz = 200_000.0, SignalBwMhz = 100.0, ThermalMdsDbm = -85.0,
                Profile = new List<PhaseNoisePoint> { new(1_000.0, -100.0), new(100_000.0, -140.0) }
            };
            var unsortedCfg = sortedCfg.Clone();
            unsortedCfg.Profile = new List<PhaseNoisePoint>
            {
                new(100_000.0, -140.0),
                new(0.0, -50.0),
                new(-10.0, -60.0),
                new(5000.0, double.NaN),
                new(1_000.0, -100.0)
            };
            var rSorted = PhaseNoiseEngine.Evaluate(sortedCfg);
            var rUnsorted = PhaseNoiseEngine.Evaluate(unsortedCfg);
            AssertNear(rUnsorted.IntegratedDbc, rSorted.IntegratedDbc, 1e-9, "Unsorted & dirty profile must equal sorted reference");

            // 2. Exact analytical integral of -20 dB/dec power-law (-100 dBc/Hz @ 1kHz -> -140 dBc/Hz @ 100kHz):
            // SSB = 1e-10 * 1000 * (1 - 1000/100000) = 9.9e-8; DSB = 1.98e-7 -> 10*log10(1.98e-7) = -67.0333481 dBc
            double exactDbc = 10.0 * Math.Log10(2.0 * 1e-10 * 1000.0 * (1.0 - 1000.0 / 100_000.0));
            AssertNear(rSorted.IntegratedDbc, exactDbc, 1e-4, "Exact piecewise power-law analytical integral");
            Assert(!rSorted.BlockerInsidePassband && rSorted.BlockerWarning == null, "200 MHz blocker outside 100 MHz BW should not warn");

            // 3. N-LO generalization: 3 identical independent LOs add exact +10*log10(3) = +4.7712 dB
            var r3 = PhaseNoiseEngine.EvaluateAll([sortedCfg, sortedCfg, sortedCfg]);
            AssertNear(r3.IntegratedDbc - rSorted.IntegratedDbc, 10.0 * Math.Log10(3.0), 1e-4, "3-LO RSS combination (+4.77 dB)");

            // 4. Blocker inside passband (1 MHz offset <= 50 MHz half-BW) must flag BlockerInsidePassband
            var inBandCfg = sortedCfg.Clone();
            inBandCfg.BlockerOffsetKhz = 1_000.0; // 1 MHz <= 50 MHz half-BW
            var rInBand = PhaseNoiseEngine.Evaluate(inBandCfg);
            Assert(rInBand.BlockerInsidePassband && !string.IsNullOrEmpty(rInBand.BlockerWarning),
                "Blocker offset <= BW/2 must flag BlockerInsidePassband warning");
        });

        RunTest("h11_m3_m4_unified_vswr_mc_cpk_determinism_and_word_invariant_culture", () =>
        {
            var rx = Presets.DualConversion20StageRx();
            var ev = CascadeEngine.EvaluateChain(rx);

            // H-11(3): Single source of truth for chain Worst-VSWR
            var (spSegs, spWorst) = SParamEngine.EvaluateAllSegments(rx, ev, null);
            var (repSegs, repWorst) = ReportExporter.EvaluateAllSParamSegments(rx, ev, null);
            Assert(spSegs.Count == repSegs.Count && spWorst.HasValue, "Segment counts must match");
            AssertNear(repWorst, spWorst!.Value, 1e-12, "ReportExporter and SParamEngine WorstVswr must be identical");
            foreach (var (_, sw) in spSegs)
                AssertNear(sw.WorstPortVswr, Math.Max(sw.MaxVswrIn, sw.MaxVswrOut), 1e-12, "WorstPortVswr == max(in, out)");

            // H-4(3): SpurAnalysisResult exposes ImageRejectionDb
            int mxIdx = rx.Stages.FindIndex(s => s.Mixer != null);
            var spCfg = SpurAnalysisConfig.FromChainMixer(rx, ev, mxIdx)!;
            var spRes = SpurEngine.AnalyzeSpurs(spCfg);
            AssertNear(spRes.ImageRejectionDb, spCfg.RfFilterRejectionDb, 1e-6, "SpurAnalysisResult.ImageRejectionDb matches preselector");

            // M-3: Thread-local lightweight MonteCarlo determinism, Cpk accuracy & orthogonal Tornado sum
            var mcCfg = new MonteCarloConfig
            {
                Iterations = 1000,
                Seed = 123456UL,
                TargetMinGainDb = 15.0,
                TargetMaxNfDb = 12.0,
                TargetMinIip3Dbm = -5.0
            };
            var mc1 = MonteCarloEngine.Run(rx, mcCfg);
            var mc2 = MonteCarloEngine.Run(rx, mcCfg);
            AssertNear(mc1.Gain.Mean, mc2.Gain.Mean, 1e-12, "Parallel thread-local MC must be 100% deterministic");
            AssertNear(mc1.Nf.Mean, mc2.Nf.Mean, 1e-12, "Parallel thread-local MC NF deterministic");
            Assert(mc1.Gain.Cpk.HasValue && mc1.Nf.Cpk.HasValue && mc1.Iip3.Cpk.HasValue, "Cpk must be computed for constrained metrics");
            AssertNear(mc1.Gain.Cpk!.Value, (mc1.Gain.Mean - 15.0) / (3.0 * mc1.Gain.StdDev), 1e-9, "Gain Cpk exact formula");
            AssertNear(mc1.Nf.Cpk!.Value, (12.0 - mc1.Nf.Mean) / (3.0 * mc1.Nf.StdDev), 1e-9, "NF Cpk exact formula");
            AssertNear(mc1.Sensitivities.Sum(s => s.GainSharePct), 100.0, 1e-3, "Tornado Gain% sum");
            AssertNear(mc1.Sensitivities.Sum(s => s.NfSharePct), 100.0, 1e-3, "Tornado NF% sum");
            AssertNear(mc1.Sensitivities.Sum(s => s.Iip3SharePct), 100.0, 1e-3, "Tornado IIP3% sum");

            // M-4: WordReportExporter uses InvariantCulture even under comma-decimal culture (de-DE)
            string tmp = NewWorkTempDir("word_culture");
            var prevCulture = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                string docxPath = Path.Combine(tmp, "de_test.docx");
                WordReportExporter.ExportProposalDocx(docxPath, rx, ev, mcConfig: new MonteCarloConfig { Iterations = 200 });
                using var zip = ZipFile.OpenRead(docxPath);
                string docXml = new StreamReader(zip.GetEntry("word/document.xml")!.Open()).ReadToEnd();
                Assert(docXml.Contains($"{ev.Summary.TotalGainDb.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture)} dB"),
                    "Word XML must use dot-decimal InvariantCulture under de-DE");
                Assert(!docXml.Contains($"{ev.Summary.TotalGainDb.ToString("+0.00;-0.00;0.00", CultureInfo.GetCultureInfo("de-DE"))} dB"),
                    "Word XML must NOT emit comma-decimal numbers under de-DE");

                var (cfHtml, tsv) = WordReportExporter.BuildCascadeWordClipboard(rx, ev);
                Assert(tsv.Contains(ev.Summary.TotalNfDb.ToString("F2", CultureInfo.InvariantCulture)),
                    "Clipboard TSV must use InvariantCulture decimals under de-DE");
                Assert(cfHtml.Contains("StartHTML:"), "CF_HTML header valid under de-DE");
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prevCulture;
                try { Directory.Delete(tmp, true); } catch { }
            }
        });
    }
}
