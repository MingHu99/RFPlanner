using System.IO;
using System.IO.Compression;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class Cycle7CoreAndStorageTests
{
    public static void RunAll()
    {
        RunTest("c7_custom_diagram_unlinked_duplicate_ignores_legacy_s_title_fallback", () =>
        {
            var proj = TwoStageGolden(Iip3Method.CoherentVoltage);
            var ev = CascadeEngine.EvaluateChain(proj);
            var doc = CustomDiagramEngine.ImportFromChain(proj, ev);
            var linked = doc.Nodes.First(n => n.StageId == "1");
            Assert(linked.Title.StartsWith("S1 ", StringComparison.Ordinal), "Expected S1 title on imported node");

            // Duplicate keeps original S1 title, clears StageId, sets UnlinkedFromChain = true
            var dup = linked.Clone();
            dup.Id = "n-dup-1";
            dup.StageId = null;
            dup.UnlinkedFromChain = true;
            dup.ParamText = "CUSTOM-BACKUP";
            doc.Nodes.Add(dup);

            // Legacy node without UnlinkedFromChain flag & StageId == null still auto-links for backward compatibility
            var legacy = linked.Clone();
            legacy.Id = "n-legacy-1";
            legacy.StageId = null;
            legacy.UnlinkedFromChain = false;
            legacy.ParamText = "OLD";
            doc.Nodes.Add(legacy);

            // Round-trip through ProjectStorage JSON to confirm UnlinkedFromChain persists
            proj.CustomDiagram = doc;
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c7_diag_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "diag.rfp.json");
                ProjectStorage.SaveProject(path, proj);
                var reloaded = ProjectStorage.LoadProject(path);
                var ev2 = CascadeEngine.EvaluateChain(reloaded);
                CustomDiagramEngine.SyncLinkedNodesFromChain(reloaded.CustomDiagram!, reloaded, ev2);

                var dupAfter = reloaded.CustomDiagram!.Nodes.First(n => n.Id == "n-dup-1");
                Assert(dupAfter.UnlinkedFromChain && dupAfter.StageId == null && dupAfter.ParamText == "CUSTOM-BACKUP",
                    $"Unlinked duplicate must NOT re-bind on SyncLinkedNodesFromChain (StageId='{dupAfter.StageId}', Param='{dupAfter.ParamText}')");

                var legacyAfter = reloaded.CustomDiagram!.Nodes.First(n => n.Id == "n-legacy-1");
                Assert(legacyAfter.StageId == "1", $"Legacy S1 node should still auto-link, got '{legacyAfter.StageId}'");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });

        RunTest("c7_sqlite_legacy_seed_migration_upgrades_untouched_and_preserves_user_edits_and_assets", () =>
        {
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c7_mig_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                static LibraryEntry MkLegacy(string id, string vendor, string freq, string notes, Stage st, string matching = "")
                {
                    st.Id = id;
                    st.Vendor = vendor;
                    return new LibraryEntry { Id = id, Vendor = vendor, FreqRange = freq, Notes = notes, MatchingNotes = matching, Stage = st };
                }

                // DB 1: exact untouched historical rows (commit 12135da / 7151f20) -> must upgrade cleanly
                string db1Path = Path.Combine(dir, "db1", "lib.db");
                string root1 = Path.Combine(dir, "db1");
                Directory.CreateDirectory(root1);
                var raw1 = new LibraryDatabase(db1Path, root1);
                raw1.SetMeta("legacy_json_migrated", "1");

                var sCmd = Stage.DefaultForKind(StageKind.Amplifier, "lib-cmd297");
                sCmd.Group = "前置放大"; sCmd.Name = "超宽带低噪放"; sCmd.PartNumber = "CMD297P34";
                sCmd.GainDb = 21.0; sCmd.NfDb = 1.8; sCmd.Oip3Dbm = 29.0; sCmd.Oip2Dbm = 48.0; sCmd.Op1dbDbm = 17.0; sCmd.MaxPinDbm = 12.0; sCmd.VswrIn = 1.6; sCmd.VswrOut = 1.5; sCmd.DcVoltageV = 3.0; sCmd.DcCurrentMa = 45.0; sCmd.UnitCost = 390;
                raw1.UpsertEntry(MkLegacy("lib-cmd297", "Qorvo", "2–18 GHz", "宽带低噪声放大器", sCmd, "宽带内匹配 50 Ω，输入端口 0201 隔直电容"));

                var sQpa = Stage.DefaultForKind(StageKind.Amplifier, "lib-qpa2212");
                sQpa.Group = "末级功放"; sQpa.Name = "GaN 宽带功放 PA"; sQpa.PartNumber = "QPA2212";
                sQpa.GainDb = 24.0; sQpa.NfDb = 5.5; sQpa.Oip3Dbm = 42.0; sQpa.Oip2Dbm = 62.0; sQpa.Op1dbDbm = 34.0; sQpa.MaxPinDbm = 20.0; sQpa.VswrIn = 1.6; sQpa.VswrOut = 1.6; sQpa.DcVoltageV = 28.0; sQpa.DcCurrentMa = 320.0; sQpa.UnitCost = 1850;
                raw1.UpsertEntry(MkLegacy("lib-qpa2212", "Qorvo", "2–18 GHz", "宽带 GaN 末级发射功放", sQpa));

                var sLim = Stage.DefaultForKind(StageKind.Limiter, "lib-hmcc019");
                sLim.Group = "射频前端"; sLim.Name = "宽带高耐受限幅器"; sLim.PartNumber = "HMC-C019";
                sLim.GainDb = -1.2; sLim.NfDb = 1.2; sLim.Oip3Dbm = 40.0; sLim.Op1dbDbm = 17.0; sLim.MaxPinDbm = 36.0;
                raw1.UpsertEntry(MkLegacy("lib-hmcc019", "ADI", "2–20 GHz", "高功率承受前端限幅保护模块", sLim));

                var sSw1 = Stage.DefaultForKind(StageKind.Switch, "lib-adrf5019");
                sSw1.Group = "通道通断"; sSw1.Name = "宽带 SPST 开关"; sSw1.PartNumber = "ADRF5019"; sSw1.SwitchType = SwitchType.Spst;
                sSw1.GainDb = -1.2; sSw1.NfDb = 1.2; sSw1.Oip3Dbm = 52.0; sSw1.Oip2Dbm = 76.0; sSw1.Op1dbDbm = 27.5; sSw1.MaxPinDbm = 30.0;
                raw1.UpsertEntry(MkLegacy("lib-adrf5019", "ADI", "0.1–20 GHz", "高隔离单刀单掷开关", sSw1));

                var sSw6 = Stage.DefaultForKind(StageKind.Switch, "lib-adrf5060");
                sSw6.Group = "开关矩阵"; sSw6.Name = "宽带 SP6T 开关"; sSw6.PartNumber = "ADRF5060"; sSw6.SwitchType = SwitchType.Sp6t;
                sSw6.GainDb = -3.0; sSw6.NfDb = 3.0; sSw6.Oip3Dbm = 46.0; sSw6.Oip2Dbm = 70.0; sSw6.Op1dbDbm = 25.0; sSw6.MaxPinDbm = 29.0;
                raw1.UpsertEntry(MkLegacy("lib-adrf5060", "ADI", "0.1–20 GHz", "六选一多路切换开关", sSw6));

                var sTga = Stage.DefaultForKind(StageKind.Amplifier, "lib-tga2590");
                sTga.Group = "输出驱动"; sTga.Name = "高线性宽带驱动"; sTga.PartNumber = "TGA2590";
                sTga.GainDb = 22.0; sTga.NfDb = 4.2; sTga.Oip3Dbm = 37.0; sTga.Oip2Dbm = 54.0; sTga.Op1dbDbm = 26.0; sTga.MaxPinDbm = 20.0; sTga.DcVoltageV = 20.0; sTga.DcCurrentMa = 200.0; sTga.UnitCost = 1280;
                raw1.UpsertEntry(MkLegacy("lib-tga2590", "Qorvo", "6–18 GHz", "高 P1dB 功率驱动", sTga));

                var sHpf = Stage.DefaultForKind(StageKind.Filter, "lib-hpf2000");
                sHpf.Group = "射频前端"; sHpf.Name = "高通滤波器 HPF"; sHpf.PartNumber = "HFCN-2000+"; sHpf.FilterType = FilterType.HighPass;
                sHpf.GainDb = -1.5; sHpf.NfDb = 1.5; sHpf.VswrIn = 1.4; sHpf.VswrOut = 1.4; sHpf.FilterPassbandStartMhz = 2000.0; sHpf.FilterRejectionDb = 40.0;
                raw1.UpsertEntry(MkLegacy("lib-hpf2000", "Mini-Circuits", "2–18 GHz", "LTCC 射频高通滤波器", sHpf));

                // Historical lib-ltc5548 had SpurTable == null and MaxPinDbm == 20.0!
                var sLtc = Stage.DefaultForKind(StageKind.Mixer, "lib-ltc5548");
                sLtc.Group = "下变频段"; sLtc.Name = "宽带 I/Q 混频器"; sLtc.PartNumber = "LTC5548";
                sLtc.GainDb = -7.5; sLtc.NfDb = 8.0; sLtc.Oip3Dbm = 17.0; sLtc.Oip2Dbm = 44.0; sLtc.Op1dbDbm = 8.5; sLtc.MaxPinDbm = 20.0;
                sLtc.Mixer = new MixerSpec { LoFreqMhz = 11200.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, LoDriveDbm = 13.0, SpurTable = null! };
                raw1.UpsertEntry(MkLegacy("lib-ltc5548", "ADI", "2–14 GHz", "集成倍频 LO 缓冲混频器", sLtc));

                // DB 2: user-customized OIP3/Cost/Notes (same Gain/NF!), user custom spur override, and user-attached S2P must NEVER be overwritten!
                string db2Path = Path.Combine(dir, "db2", "lib.db");
                string root2 = Path.Combine(dir, "db2");
                Directory.CreateDirectory(root2);
                var raw2 = new LibraryDatabase(db2Path, root2);
                raw2.SetMeta("legacy_json_migrated", "1");

                var sQpaEdited = sQpa.Clone();
                sQpaEdited.Oip3Dbm = 45.0; sQpaEdited.UnitCost = 2500;
                raw2.UpsertEntry(MkLegacy("lib-qpa2212", "Qorvo", "2–18 GHz", "用户工程备注", sQpaEdited));

                var sLtcEdited = sLtc.Clone();
                sLtcEdited.Mixer!.SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
                sLtcEdited.Mixer.SpurTable.CustomOverrides["2x2"] = -55.0;
                raw2.UpsertEntry(MkLegacy("lib-ltc5548", "ADI", "2–14 GHz", "集成倍频 LO 缓冲混频器", sLtcEdited));

                raw2.UpsertEntry(MkLegacy("lib-hmcc019", "ADI", "2–20 GHz", "高功率承受前端限幅保护模块", sLim.Clone()));
                string userS2p = Path.Combine(dir, "my_hmcc019_measured.s2p");
                File.WriteAllText(userS2p, "# GHz S MA R 50\n2.0 0.1 0 0.85 0 0.85 0 0.1 0\n");
                raw2.AttachAssetFile("lib-hmcc019", LibraryAssetKind.S2p, userS2p, "我的实测", makeDefault: true);

                var lib1 = ComponentLibrary.OpenDatabase(db1Path, root1, migrateLegacyJson: false, seedBuiltins: true);
                var m1 = lib1.Entries.ToDictionary(e => e.Id, StringComparer.Ordinal);
                Assert(m1["lib-cmd297"].Stage.PartNumber == "TGA2525", $"Expected TGA2525, got {m1["lib-cmd297"].Stage.PartNumber}");
                Assert(m1["lib-qpa2212"].Stage.PartNumber == "QPA2966", $"Expected QPA2966, got {m1["lib-qpa2212"].Stage.PartNumber}");
                Assert(m1["lib-hmcc019"].Stage.PartNumber == "TGL2201-SM", $"Expected TGL2201-SM, got {m1["lib-hmcc019"].Stage.PartNumber}");
                Assert(m1["lib-adrf5019"].Stage.PartNumber == "ADRF5010", $"Expected ADRF5010, got {m1["lib-adrf5019"].Stage.PartNumber}");
                Assert(m1["lib-adrf5060"].Stage.PartNumber == "HMC252AQS24E", $"Expected HMC252AQS24E, got {m1["lib-adrf5060"].Stage.PartNumber}");
                Assert(m1["lib-tga2590"].FreqRange == "6–12 GHz", $"Expected 6–12 GHz, got {m1["lib-tga2590"].FreqRange}");
                Assert(m1["lib-hpf2000"].FreqRange == "2.26–6.25 GHz" && Math.Abs((m1["lib-hpf2000"].Stage.FilterPassbandStartMhz ?? 0) - 2260.0) < 1e-3,
                    "Expected HFCN-2000+ range & 2260 MHz passband start");
                AssertNear(m1["lib-ltc5548"].Stage.Mixer!.LoDriveDbm, 0.0, 1e-6, "Historical null-SpurTable LTC5548 must migrate LoDriveDbm to 0 dBm");
                AssertNear(m1["lib-ltc5548"].Stage.MaxPinDbm ?? 0.0, 17.0, 1e-6, "Historical LTC5548 must migrate MaxPinDbm to 17 dBm");

                var lib2 = ComponentLibrary.OpenDatabase(db2Path, root2, migrateLegacyJson: false, seedBuiltins: true);
                var m2 = lib2.Entries.ToDictionary(e => e.Id, StringComparer.Ordinal);
                Assert(m2["lib-qpa2212"].Stage.PartNumber == "QPA2212"
                    && Math.Abs((m2["lib-qpa2212"].Stage.Oip3Dbm ?? 0) - 45.0) < 1e-6
                    && Math.Abs(m2["lib-qpa2212"].Stage.UnitCost - 2500.0) < 1e-6
                    && m2["lib-qpa2212"].Notes == "用户工程备注",
                    "User-customized OIP3/Cost/Notes on QPA2212 (even with unchanged Gain/NF) must NOT be overwritten");
                Assert(Math.Abs(m2["lib-ltc5548"].Stage.Mixer!.LoDriveDbm - 13.0) < 1e-6
                    && (m2["lib-ltc5548"].Stage.Mixer!.SpurTable?.CustomOverrides?.ContainsKey("2x2") ?? false),
                    "LTC5548 with custom spur overrides must NOT be overwritten");
                Assert(m2["lib-hmcc019"].Stage.PartNumber == "HMC-C019" && m2["lib-hmcc019"].Assets.Count == 1,
                    "Row with user-attached S2P must NOT be replaced with a different part number");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });

        RunTest("c7_html_and_word_reports_omit_iip3_yield_when_no_target_even_with_missing_oip3", () =>
        {
            var proj = new ChainProject
            {
                Config = new SystemConfig
                {
                    Name = "No IIP3 Target Missing OIP3",
                    CenterFreqMhz = 2400.0,
                    BandwidthMhz = 20.0,
                    InputPowerDbm = -60.0,
                    TargetMinGainDb = 15.0,
                    TargetMaxNfDb = 6.5,
                    TargetMinIip3Dbm = null
                },
                Stages =
                [
                    new Stage { Id = "a1", Name = "LNA", PartNumber = "LNA-X", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 2.0, Oip3Dbm = null, Op1dbDbm = 15.0 }
                ]
            };
            var ev = CascadeEngine.EvaluateChain(proj);
            var mcCfg = new MonteCarloConfig { Iterations = 60, Seed = 11 };
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c7_rep_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                string htmlPath = Path.Combine(dir, "r.html");
                string docxPath = Path.Combine(dir, "r.docx");
                ReportExporter.ExportReviewReportHtml(htmlPath, proj, ev, s2pMap: null, mcConfig: mcCfg);
                WordReportExporter.ExportProposalDocx(docxPath, proj, ev, s2pMap: null, mcConfig: mcCfg);

                string html = File.ReadAllText(htmlPath);
                Assert(!html.Contains("IIP3 100.0%", StringComparison.Ordinal), "HTML must not print 'IIP3 100.0%' when TargetMinIip3Dbm is null");

                using var zip = ZipFile.OpenRead(docxPath);
                using var sr = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
                string docXml = sr.ReadToEnd();
                Assert(!docXml.Contains("IIP3 100.0%", StringComparison.Ordinal), "Word report must not print 'IIP3 100.0%' when TargetMinIip3Dbm is null");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });

        RunTest("c7_rflib_export_enforces_single_asset_quota_and_preserves_existing_file", () =>
        {
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c7_quota_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                var db = new LibraryDatabase(Path.Combine(dir, "lib.db"), dir);
                var entry = new LibraryEntry
                {
                    Id = "lib-huge", Vendor = "Test", FreqRange = "1–2 GHz",
                    Stage = new Stage { Id = "lib-huge", Kind = StageKind.Amplifier, Name = "HugePDF", PartNumber = "HUGE-1", GainDb = 10.0, NfDb = 2.0 }
                };
                db.UpsertEntry(entry);

                string assetsPdfDir = Path.Combine(dir, "assets", "pdf");
                Directory.CreateDirectory(assetsPdfDir);
                string hugePdf = Path.Combine(assetsPdfDir, "oversized.pdf");
                using (var fs = new FileStream(hugePdf, FileMode.Create, FileAccess.Write, FileShare.None))
                    fs.SetLength(LibraryDatabase.MaxRflibSingleAssetBytes + 1024);

                entry.Assets.Add(new LibraryAsset
                {
                    Id = "a-huge", ComponentId = "lib-huge", Kind = LibraryAssetKind.DatasheetPdf,
                    Label = "Oversized", RelativePath = "assets/pdf/oversized.pdf", IsDefault = true
                });

                string pkgPath = Path.Combine(dir, "existing.rflib");
                File.WriteAllText(pkgPath, "SENTINEL_ORIGINAL_PACKAGE");

                bool threw = false;
                try
                {
                    db.ExportRflibPackage(pkgPath, [entry]);
                }
                catch (InvalidDataException ex)
                {
                    threw = ex.Message.Contains("oversized.pdf", StringComparison.OrdinalIgnoreCase);
                }
                Assert(threw, "ExportRflibPackage must reject >50 MiB single asset with InvalidDataException naming the file");
                Assert(File.ReadAllText(pkgPath) == "SENTINEL_ORIGINAL_PACKAGE",
                    "Failed quota-checked export must preserve existing target .rflib file intact");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });

        RunTest("c7_project_storage_prunes_orphan_state_overrides_and_nonfinite_values", () =>
        {
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c7_orphan_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                string json = """
                {
                  "schema_version": 2,
                  "config": { "name": "Orphan Test", "center_freq_mhz": 1000, "bandwidth_mhz": 20 },
                  "stages": [
                    { "id": "s1", "name": "LNA", "kind": "Amplifier", "gain_db": 20, "nf_db": 2 }
                  ],
                  "states": [
                    {
                      "id": "st-nom",
                      "name": "标称",
                      "stage_gain_deltas": { "s1": -2.0, "stage-201": -30.0 },
                      "stage_nf_deltas": { "s1": 0.5, "stage-201": 5.0 },
                      "stage_bypass_overrides": { "stage-201": true },
                      "stage_channel_overrides": { "stage-201": 2 },
                      "stage_lo_overrides": { "s1": -5.0, "stage-201": 5000.0 }
                    }
                  ],
                  "active_state": 0
                }
                """;
                string path = Path.Combine(dir, "orphan.rfp.json");
                File.WriteAllText(path, json);
                var loaded = ProjectStorage.LoadProject(path);
                var st0 = loaded.States[0];
                Assert(!st0.StageGainDeltas.ContainsKey("stage-201") && st0.StageGainDeltas.ContainsKey("s1"), "Orphan gain delta must be pruned while keeping s1");
                Assert(!st0.StageNfDeltas.ContainsKey("stage-201") && st0.StageNfDeltas.ContainsKey("s1"), "Orphan NF delta must be pruned while keeping s1");
                Assert(!st0.StageBypassOverrides.ContainsKey("stage-201"), "Orphan bypass override must be pruned");
                Assert(!st0.StageChannelOverrides.ContainsKey("stage-201"), "Orphan channel override must be pruned");
                Assert(!st0.StageLoOverrides.ContainsKey("stage-201") && !st0.StageLoOverrides.ContainsKey("s1"),
                    "Orphan & non-positive LO overrides must be pruned");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });

        RunTest("c8_duplicate_rf_ports_stay_unlinked_rflib_missing_asset_rejected_and_mc_report_thresholds", () =>
        {
            // 1. Duplicated RF IN and RF OUT ports with UnlinkedFromChain=true must NOT re-bind on SyncLinkedNodesFromChain
            var proj = TwoStageGolden(Iip3Method.CoherentVoltage);
            var ev = CascadeEngine.EvaluateChain(proj);
            var doc = CustomDiagramEngine.ImportFromChain(proj, ev);
            var rfIn = doc.Nodes.First(n => n.StageId == "__IN__");
            var rfOut = doc.Nodes.First(n => n.StageId == "__OUT__");
            var dupIn = rfIn.Clone(); dupIn.Id = "n-dup-in"; dupIn.StageId = null; dupIn.UnlinkedFromChain = true; dupIn.Subtitle = "AUX_IN"; dupIn.ParamText = "-99 dBm";
            var dupOut = rfOut.Clone(); dupOut.Id = "n-dup-out"; dupOut.StageId = null; dupOut.UnlinkedFromChain = true; dupOut.Subtitle = "AUX_OUT"; dupOut.ParamText = "+12 dBm";
            doc.Nodes.Add(dupIn);
            doc.Nodes.Add(dupOut);
            CustomDiagramEngine.SyncLinkedNodesFromChain(doc, proj, ev);
            Assert(dupIn.StageId == null && dupIn.Subtitle == "AUX_IN" && dupIn.ParamText == "-99 dBm",
                $"Unlinked RF IN duplicate must not re-bind (StageId='{dupIn.StageId}', Sub='{dupIn.Subtitle}')");
            Assert(dupOut.StageId == null && dupOut.Subtitle == "AUX_OUT" && dupOut.ParamText == "+12 dBm",
                $"Unlinked RF OUT duplicate must not re-bind (StageId='{dupOut.StageId}', Sub='{dupOut.Subtitle}')");

            // 2. .rflib export must throw InvalidDataException when a referenced managed asset file is missing on disk
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c8_misc_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                var db = new LibraryDatabase(Path.Combine(dir, "lib.db"), dir);
                var entry = new LibraryEntry
                {
                    Id = "lib-miss", Vendor = "Test", FreqRange = "1–2 GHz",
                    Stage = new Stage { Id = "lib-miss", Kind = StageKind.Amplifier, Name = "Miss", PartNumber = "MISS-1", GainDb = 10.0, NfDb = 2.0 }
                };
                db.UpsertEntry(entry);
                entry.Assets.Add(new LibraryAsset
                {
                    Id = "a-miss", ComponentId = "lib-miss", Kind = LibraryAssetKind.S2p,
                    Label = "Deleted S2P", RelativePath = "assets/s2p/deleted_file.s2p", IsDefault = true
                });
                string pkgPath = Path.Combine(dir, "keep.rflib");
                File.WriteAllText(pkgPath, "KEEP_ORIGINAL");
                bool threw = false;
                try { db.ExportRflibPackage(pkgPath, [entry]); }
                catch (InvalidDataException ex) { threw = ex.Message.Contains("deleted_file.s2p", StringComparison.OrdinalIgnoreCase); }
                Assert(threw, "ExportRflibPackage must reject missing managed attachment with InvalidDataException");
                Assert(File.ReadAllText(pkgPath) == "KEEP_ORIGINAL", "Failed export must leave existing .rflib intact");

                // 3. HTML & Word reports omit Gain 100.0% / NF 100.0% when Gain/NF targets are null
                proj.Config.TargetMinGainDb = null;
                proj.Config.TargetMaxNfDb = null;
                proj.Config.TargetMinIip3Dbm = -10.0;
                var mcCfg = new MonteCarloConfig { Iterations = 60, Seed = 5 };
                string htmlPath = Path.Combine(dir, "mc.html");
                string docxPath = Path.Combine(dir, "mc.docx");
                ReportExporter.ExportReviewReportHtml(htmlPath, proj, ev, s2pMap: null, mcConfig: mcCfg);
                WordReportExporter.ExportProposalDocx(docxPath, proj, ev, s2pMap: null, mcConfig: mcCfg);

                string html = File.ReadAllText(htmlPath);
                Assert(!html.Contains("Gain 100.0%", StringComparison.Ordinal) && !html.Contains("NF 100.0%", StringComparison.Ordinal),
                    "HTML report must not print 'Gain 100.0%' or 'NF 100.0%' when those targets are unset");
                Assert(html.Contains("IIP3 ", StringComparison.Ordinal), "HTML report should still include configured IIP3 yield");

                using var zip = ZipFile.OpenRead(docxPath);
                using var sr = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
                string docXml = sr.ReadToEnd();
                Assert(!docXml.Contains("Gain 100.0%", StringComparison.Ordinal) && !docXml.Contains("NF 100.0%", StringComparison.Ordinal),
                    "Word report must not print 'Gain 100.0%' or 'NF 100.0%' when those targets are unset");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });

        RunTest("c9_seed_4dec_precision_zero_cost_spur_ref_and_passive_only_mc_iip3_report", () =>
        {
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c9_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                static LibraryEntry MkLegacy(string id, string vendor, string freq, string notes, Stage st)
                {
                    st.Id = id; st.Vendor = vendor;
                    return new LibraryEntry { Id = id, Vendor = vendor, FreqRange = freq, Notes = notes, Stage = st };
                }

                // 1. Small 4-decimal user edits (42.0005), user-cleared UnitCost=0, and custom SpurTable RefRfPinDbm=-20 must ALL survive DB reopen!
                string dbPath = Path.Combine(dir, "lib.db");
                var raw = new LibraryDatabase(dbPath, dir);
                raw.SetMeta("legacy_json_migrated", "1");

                // 4-decimal OIP3 edit on lib-cmd297 (29.0 -> 29.0005)
                var sCmd = Stage.DefaultForKind(StageKind.Amplifier, "lib-cmd297");
                sCmd.Group = "前置放大"; sCmd.Name = "超宽带低噪放"; sCmd.PartNumber = "CMD297P34";
                sCmd.GainDb = 21.0; sCmd.NfDb = 1.8; sCmd.Oip3Dbm = 29.0005; sCmd.Oip2Dbm = 48.0; sCmd.Op1dbDbm = 17.0; sCmd.MaxPinDbm = 12.0; sCmd.VswrIn = 1.6; sCmd.VswrOut = 1.5; sCmd.DcVoltageV = 3.0; sCmd.DcCurrentMa = 45.0; sCmd.UnitCost = 390;
                var eCmd = MkLegacy("lib-cmd297", "Qorvo", "2–18 GHz", "宽带低噪声放大器", sCmd);
                eCmd.MatchingNotes = "宽带内匹配 50 Ω，输入端口 0201 隔直电容";
                raw.UpsertEntry(eCmd);

                // User-cleared UnitCost = 0 on historical lib-qpa2212 (must NOT be restored back to 1850!)
                var sQpa = Stage.DefaultForKind(StageKind.Amplifier, "lib-qpa2212");
                sQpa.Group = "末级功放"; sQpa.Name = "GaN 宽带功放 PA"; sQpa.PartNumber = "QPA2212";
                sQpa.GainDb = 24.0; sQpa.NfDb = 5.5; sQpa.Oip3Dbm = 42.0; sQpa.Oip2Dbm = 62.0; sQpa.Op1dbDbm = 34.0; sQpa.MaxPinDbm = 20.0; sQpa.VswrIn = 1.6; sQpa.VswrOut = 1.6; sQpa.DcVoltageV = 28.0; sQpa.DcCurrentMa = 320.0; sQpa.UnitCost = 0.0;
                raw.UpsertEntry(MkLegacy("lib-qpa2212", "Qorvo", "2–18 GHz", "宽带 GaN 末级发射功放", sQpa));

                // Custom SpurTable.RefRfPinDbm = -20 on historical lib-adi-ltc5552
                var sMix = Stage.DefaultForKind(StageKind.Mixer, "lib-adi-ltc5552");
                sMix.Group = "下变频段"; sMix.Name = "3-20G 宽带混频器"; sMix.PartNumber = "LTC5552";
                sMix.GainDb = -8.0; sMix.NfDb = 11.7; sMix.Oip3Dbm = 10.0; sMix.Oip2Dbm = 36.0; sMix.Op1dbDbm = 4.0; sMix.MaxPinDbm = 21.0; sMix.VswrIn = 1.75; sMix.VswrOut = 1.75;
                var tbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
                tbl.RefRfPinDbm = -20.0;
                sMix.Mixer = new MixerSpec { LoFreqMhz = 11200.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, LoDriveDbm = 15.0, SpurTable = tbl };
                raw.UpsertEntry(MkLegacy("lib-adi-ltc5552", "ADI", "3–20 GHz", "3–20 GHz 宽带无源混频器 (IF DC–6 GHz)", sMix));

                var lib = ComponentLibrary.OpenDatabase(dbPath, dir, migrateLegacyJson: false, seedBuiltins: true);
                var map = lib.Entries.ToDictionary(e => e.Id, StringComparer.Ordinal);
                Assert(map["lib-cmd297"].Stage.PartNumber == "CMD297P34" && Math.Abs((map["lib-cmd297"].Stage.Oip3Dbm ?? 0) - 29.0005) < 1e-9,
                    "4-decimal user edit 29.0005 on Oip3Dbm must NOT be overwritten by seed migration");
                Assert(map["lib-qpa2212"].Stage.PartNumber == "QPA2212" && Math.Abs(map["lib-qpa2212"].Stage.UnitCost) < 1e-9,
                    "User-cleared UnitCost=0 on historical lib-qpa2212 must NOT be restored to 1850 by generic backfill");
                Assert(Math.Abs(map["lib-adi-ltc5552"].Stage.Mixer!.LoDriveDbm - 15.0) < 1e-9
                    && Math.Abs(map["lib-adi-ltc5552"].Stage.Mixer!.SpurTable!.RefRfPinDbm - (-20.0)) < 1e-9,
                    "Custom SpurTable.RefRfPinDbm=-20 on lib-adi-ltc5552 must NOT be overwritten");

                // 2. Passive-only chain with ONLY TargetMinIip3Dbm configured must NOT report "未配置单项门限"
                var passiveProj = new ChainProject
                {
                    Config = new SystemConfig
                    {
                        Name = "Passive Only IIP3 Spec",
                        CenterFreqMhz = 2400.0, BandwidthMhz = 20.0, InputPowerDbm = -40.0,
                        TargetMinGainDb = null, TargetMaxNfDb = null, TargetMinIip3Dbm = -10.0
                    },
                    Stages =
                    [
                        new Stage { Id = "f1", Name = "BPF", PartNumber = "BPF-1", Kind = StageKind.Filter, GainDb = -2.0, NfDb = 2.0, Oip3Dbm = null }
                    ]
                };
                var pEv = CascadeEngine.EvaluateChain(passiveProj);
                var mcCfg = new MonteCarloConfig { Iterations = 60, Seed = 3 };
                string htmlPath = Path.Combine(dir, "passive.html");
                string docxPath = Path.Combine(dir, "passive.docx");
                ReportExporter.ExportReviewReportHtml(htmlPath, passiveProj, pEv, s2pMap: null, mcConfig: mcCfg);
                WordReportExporter.ExportProposalDocx(docxPath, passiveProj, pEv, s2pMap: null, mcConfig: mcCfg);

                string html = File.ReadAllText(htmlPath);
                Assert(!html.Contains("未配置单项门限", StringComparison.Ordinal) && html.Contains("IIP3 100.0% (无源线性)", StringComparison.Ordinal),
                    "HTML report on passive-only chain with TargetMinIip3Dbm must show 'IIP3 100.0% (无源线性)', not '未配置单项门限'");
                using var zip = ZipFile.OpenRead(docxPath);
                using var sr = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
                string docXml = sr.ReadToEnd();
                Assert(!docXml.Contains("未配置单项门限", StringComparison.Ordinal) && docXml.Contains("IIP3 100.0% (无源线性)", StringComparison.Ordinal),
                    "Word report on passive-only chain with TargetMinIip3Dbm must show 'IIP3 100.0% (无源线性)', not '未配置单项门限'");

                // 3. First-upgrade zero UnitCost preservation on non-fingerprinted modern built-in (lib-hmc902 with Vendor/MaxPinDbm already populated)
                string db3Path = Path.Combine(dir, "lib3.db");
                var raw3 = new LibraryDatabase(db3Path, dir);
                raw3.SetMeta("legacy_json_migrated", "1");
                var hmcZeroCost = ComponentLibrary.BuiltinBroadbandCatalog().GetById("lib-hmc902")!;
                hmcZeroCost.Stage.UnitCost = 0.0;
                raw3.UpsertEntry(hmcZeroCost);
                var lib3 = ComponentLibrary.OpenDatabase(db3Path, dir, migrateLegacyJson: false, seedBuiltins: true);
                Assert(Math.Abs(lib3.GetById("lib-hmc902")!.Stage.UnitCost) < 1e-9,
                    "First upgrade without builtin_backfill_v1 must preserve user-cleared UnitCost=0 on modern built-ins like lib-hmc902");

                // 4. Empty chain with TargetMinIip3Dbm must report 'IIP3 不适用 (空链路)', NOT '(无源线性)'
                var emptyProj = new ChainProject
                {
                    Config = new SystemConfig
                    {
                        Name = "Empty Chain IIP3 Spec",
                        CenterFreqMhz = 2400.0, BandwidthMhz = 20.0, InputPowerDbm = -40.0,
                        TargetMinGainDb = null, TargetMaxNfDb = null, TargetMinIip3Dbm = -10.0
                    },
                    Stages = []
                };
                var eEv = CascadeEngine.EvaluateChain(emptyProj);
                string emptyHtmlPath = Path.Combine(dir, "empty.html");
                string emptyDocxPath = Path.Combine(dir, "empty.docx");
                ReportExporter.ExportReviewReportHtml(emptyHtmlPath, emptyProj, eEv, s2pMap: null, mcConfig: mcCfg);
                WordReportExporter.ExportProposalDocx(emptyDocxPath, emptyProj, eEv, s2pMap: null, mcConfig: mcCfg);
                string emptyHtml = File.ReadAllText(emptyHtmlPath);
                Assert(emptyHtml.Contains("IIP3 不适用 (空链路)", StringComparison.Ordinal) && !emptyHtml.Contains("(无源线性)", StringComparison.Ordinal),
                    "HTML report on empty chain must show 'IIP3 不适用 (空链路)', never '(无源线性)'");
                using var eZip = ZipFile.OpenRead(emptyDocxPath);
                using var eSr = new StreamReader(eZip.GetEntry("word/document.xml")!.Open());
                string emptyDocXml = eSr.ReadToEnd();
                Assert(emptyDocXml.Contains("IIP3 不适用 (空链路)", StringComparison.Ordinal) && !emptyDocXml.Contains("(无源线性)", StringComparison.Ordinal),
                    "Word report on empty chain must show 'IIP3 不适用 (空链路)', never '(无源线性)'");

                // 5. Fresh SQLite DB migrated from ancient components.json must backfill pre-SWaP-C built-ins while preserving modern zero costs
                string jsonMigDir = Path.Combine(dir, "json_mig");
                Directory.CreateDirectory(jsonMigDir);
                var ancHmc = ComponentLibrary.BuiltinBroadbandCatalog().GetById("lib-hmc902")!;
                ancHmc.Stage.Vendor = ""; ancHmc.Stage.MaxPinDbm = null;
                ancHmc.Stage.DcVoltageV = 0.0; ancHmc.Stage.DcCurrentMa = 0.0; ancHmc.Stage.UnitCost = 0.0;
                var modHmc462 = ComponentLibrary.BuiltinBroadbandCatalog().GetById("lib-hmc462")!;
                modHmc462.Stage.UnitCost = 0.0;
                // Also include null Assets on a built-in, a custom entry, AND a legacy lib-cmd297 with embedded S2P customization!
                ancHmc.Assets = null!;
                var customJsonEntry = new LibraryEntry
                {
                    Id = "user-custom-1", Vendor = "Lab", FreqRange = "1–6 GHz",
                    Stage = new Stage { Id = "user-custom-1", Kind = StageKind.Amplifier, Name = "Lab Amp", PartNumber = "LAB-AMP-1", GainDb = 15.0, NfDb = 1.5 }
                };
                var legacyCmdWithEmb = new LibraryEntry
                {
                    Id = "lib-cmd297", Vendor = "Qorvo", FreqRange = "2–18 GHz", Notes = "宽带低噪声放大器",
                    MatchingNotes = "宽带内匹配 50 Ω，输入端口 0201 隔直电容",
                    Stage = sCmd.Clone()
                };
                legacyCmdWithEmb.Stage.Oip3Dbm = 29.0; // exact legacy spec EXCEPT embedded S2P!
                legacyCmdWithEmb.Stage.S2pEmbeddedText = "# GHz S DB R 50\n10.0 -15 0 21.0 0 -30 0 -15 0\n";
                var jsonLibObj = new ComponentLibrary { Entries = [ancHmc, modHmc462, customJsonEntry, legacyCmdWithEmb] };
                File.WriteAllText(Path.Combine(jsonMigDir, "components.json"),
                    System.Text.Json.JsonSerializer.Serialize(jsonLibObj, ProjectStorage.JsonOptions));
                string jsonDbPath = Path.Combine(jsonMigDir, "lib.db");
                var migLib = ComponentLibrary.OpenDatabase(jsonDbPath, jsonMigDir, migrateLegacyJson: true, seedBuiltins: true);
                var migHmc = migLib.GetById("lib-hmc902")!;
                Assert(migHmc.Stage.Vendor == "ADI" && migHmc.Stage.MaxPinDbm == 10.0 && Math.Abs(migHmc.Stage.DcVoltageV - 3.5) < 1e-6 && Math.Abs(migHmc.Stage.UnitCost - 420.0) < 1e-6,
                    "Ancient components.json built-in (even with null Assets) must receive SWaP-C backfill during initial JSON-to-SQLite migration");
                Assert(migLib.GetById("user-custom-1") != null,
                    "Null Assets on a built-in in components.json must NOT abort migration and discard custom components");
                Assert(Math.Abs(migLib.GetById("lib-hmc462")!.Stage.UnitCost) < 1e-9,
                    "Modern components.json built-in with explicitly cleared UnitCost=0 must stay 0");
                var migCmd = migLib.GetById("lib-cmd297")!;
                Assert(migCmd.Stage.PartNumber == "CMD297P34" && !string.IsNullOrWhiteSpace(migCmd.Stage.S2pEmbeddedText),
                    "Historical lib-cmd297 with embedded S2P customization must NOT be replaced during JSON migration");

                // 6. Null Asset.RelativePath in components.json must NOT throw NRE or discard custom entries;
                //    AND custom S2P named my_measurement.s2p with label '25°C 标称实测' on lib-cmd297 must NOT be exempted as bundled sample!
                string jsonMigDir2 = Path.Combine(dir, "json_mig2");
                Directory.CreateDirectory(jsonMigDir2);
                var cmdNullRel = new LibraryEntry
                {
                    Id = "lib-cmd297", Vendor = "Qorvo", FreqRange = "2–18 GHz", Notes = "宽带低噪声放大器",
                    MatchingNotes = "宽带内匹配 50 Ω，输入端口 0201 隔直电容",
                    Stage = sCmd.Clone(),
                    Assets = [new LibraryAsset { Id = "a-null", ComponentId = "lib-cmd297", Kind = LibraryAssetKind.S2p, Label = "Custom", RelativePath = null! }]
                };
                cmdNullRel.Stage.Oip3Dbm = 29.0;
                var jsonLibObj2 = new ComponentLibrary { Entries = [cmdNullRel, customJsonEntry] };
                File.WriteAllText(Path.Combine(jsonMigDir2, "components.json"),
                    System.Text.Json.JsonSerializer.Serialize(jsonLibObj2, ProjectStorage.JsonOptions));
                string jsonDb2Path = Path.Combine(jsonMigDir2, "lib.db");
                var migLib2 = ComponentLibrary.OpenDatabase(jsonDb2Path, jsonMigDir2, migrateLegacyJson: true, seedBuiltins: true);
                Assert(migLib2.GetById("user-custom-1") != null,
                    "Null Asset.RelativePath in components.json must NOT throw NRE and discard custom components");
                Assert(migLib2.GetById("lib-cmd297")!.Stage.PartNumber == "CMD297P34",
                    "Historical lib-cmd297 with custom asset (even with null RelativePath) must NOT be replaced");
                // Reopen the SAME migrated SQLite DB a second time -> pinned customization must survive across reopens!
                var migLib2Reopen = ComponentLibrary.OpenDatabase(jsonDb2Path, jsonMigDir2, migrateLegacyJson: true, seedBuiltins: true);
                Assert(migLib2Reopen.GetById("lib-cmd297")!.Stage.PartNumber == "CMD297P34",
                    "Pinned null-path customization on lib-cmd297 must survive subsequent database reopens");

                string nullIdDir = Path.Combine(dir, "json_null_id");
                Directory.CreateDirectory(nullIdDir);
                File.WriteAllText(Path.Combine(nullIdDir, "components.json"),
                    """{"entries":[{"id":null,"stage":{"kind":"Amplifier","name":"NullIdAmp","part_number":"NID-1","gain_db":12,"nf_db":2}}]}""");
                var nullIdLib = ComponentLibrary.OpenDatabase(Path.Combine(nullIdDir, "lib.db"), nullIdDir, migrateLegacyJson: true, seedBuiltins: true);
                Assert(nullIdLib.Entries.Any(e => e.Stage.PartNumber == "NID-1"),
                    "Legacy components.json entry with explicit null id must migrate cleanly instead of throwing ArgumentNullException");

                string dbSameLabelPath = Path.Combine(dir, "same_label.db");
                string sameLabelRoot = Path.Combine(dir, "same_label_root");
                Directory.CreateDirectory(sameLabelRoot);
                var rawSameLbl = new LibraryDatabase(dbSameLabelPath, sameLabelRoot);
                rawSameLbl.SetMeta("legacy_json_migrated", "1");
                var cmdCustomSameLbl = new LibraryEntry
                {
                    Id = "lib-cmd297", Vendor = "Qorvo", FreqRange = "2–18 GHz", Notes = "宽带低噪声放大器",
                    MatchingNotes = "宽带内匹配 50 Ω，输入端口 0201 隔直电容",
                    Stage = sCmd.Clone()
                };
                cmdCustomSameLbl.Stage.Oip3Dbm = 29.0;
                rawSameLbl.UpsertEntry(cmdCustomSameLbl);
                string customS2pPath = Path.Combine(dir, "my_LNA_2_18GHz_sample.s2p");
                File.WriteAllText(customS2pPath, "# GHz S MA R 50\n10.0 0.1 0 0.9 0 0.9 0 0.1 0\n");
                rawSameLbl.AttachAssetFile("lib-cmd297", LibraryAssetKind.S2p, customS2pPath, "25°C 标称实测", makeDefault: true);
                var libSameLbl = ComponentLibrary.OpenDatabase(dbSameLabelPath, sameLabelRoot, migrateLegacyJson: false, seedBuiltins: true);
                Assert(libSameLbl.GetById("lib-cmd297")!.Stage.PartNumber == "CMD297P34",
                    "Custom my_LNA_2_18GHz_sample.s2p reusing label '25°C 标称实测' must NOT trigger part replacement to TGA2525");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });
    }
}
