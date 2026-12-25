using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;

namespace RFPlanner.Tests;

internal static class LocalizationTests
{
    public static void RunAll()
    {
        TestHarness.RunTest("localization_catalog_has_complete_parity_and_valid_placeholders", () =>
        {
            TestHarness.Assert(Loc.Count > 0, "Localization catalog must not be empty");
            var issues = Loc.ValidateCatalog();
            TestHarness.Assert(issues.Count == 0,
                $"Localization catalog validation failed ({issues.Count}): {string.Join("; ", issues)}");

            TestHarness.Assert(Loc.HasKey("Menu.Language"), "Expected Menu.Language key");
            TestHarness.Assert(Loc.Get("Menu.Language.System", UiLanguage.ZhHans) == "跟随系统", "Unexpected zh-Hans Menu.Language.System");
            TestHarness.Assert(Loc.Get("Menu.Language.System", UiLanguage.En) == "Follow System", "Unexpected en Menu.Language.System");
        });

        TestHarness.RunTest("localization_system_culture_resolution_parsing_and_fallback", () =>
        {
            var prevPref = AppLanguage.Preference;
            try
            {
                TestHarness.Assert(AppLanguage.Resolve(AppLanguagePreference.System, CultureInfo.GetCultureInfo("zh-CN")) == UiLanguage.ZhHans, "zh-CN should resolve to ZhHans");
                TestHarness.Assert(AppLanguage.Resolve(AppLanguagePreference.System, CultureInfo.GetCultureInfo("zh-Hans")) == UiLanguage.ZhHans, "zh-Hans should resolve to ZhHans");
                TestHarness.Assert(AppLanguage.Resolve(AppLanguagePreference.System, CultureInfo.GetCultureInfo("zh-TW")) == UiLanguage.ZhHans, "zh-TW should fall back to ZhHans");
                TestHarness.Assert(AppLanguage.Resolve(AppLanguagePreference.System, CultureInfo.GetCultureInfo("en-US")) == UiLanguage.En, "en-US should resolve to En");
                TestHarness.Assert(AppLanguage.Resolve(AppLanguagePreference.System, CultureInfo.GetCultureInfo("de-DE")) == UiLanguage.En, "Non-Chinese OS should resolve to En");
                TestHarness.Assert(AppLanguage.Resolve(AppLanguagePreference.System, CultureInfo.GetCultureInfo("ja-JP")) == UiLanguage.En, "ja-JP should resolve to En");

                TestHarness.Assert(AppLanguage.Resolve(AppLanguagePreference.En, CultureInfo.GetCultureInfo("zh-CN")) == UiLanguage.En, "Manual En must override zh-CN");
                TestHarness.Assert(AppLanguage.Resolve(AppLanguagePreference.ZhHans, CultureInfo.GetCultureInfo("en-US")) == UiLanguage.ZhHans, "Manual ZhHans must override en-US");

                TestHarness.Assert(AppLanguage.ParsePreference(null) == AppLanguagePreference.System, "null -> System");
                TestHarness.Assert(AppLanguage.ParsePreference("auto") == AppLanguagePreference.System, "auto -> System");
                TestHarness.Assert(AppLanguage.ParsePreference("ZH_CN") == AppLanguagePreference.ZhHans, "ZH_CN -> ZhHans");
                TestHarness.Assert(AppLanguage.ParsePreference("zh-Hans") == AppLanguagePreference.ZhHans, "zh-Hans -> ZhHans");
                TestHarness.Assert(AppLanguage.ParsePreference("en-US") == AppLanguagePreference.En, "en-US -> En");
                TestHarness.Assert(AppLanguage.ParsePreference("invalid-locale") == AppLanguagePreference.System, "Unknown -> System");

                TestHarness.Assert(Loc.Get("NonExistent.Key.Check") == "NonExistent.Key.Check", "Missing key should safely return key");
                TestHarness.Assert(Loc.Format("Status.LanguageChanged.Manual", "English") != "", "Formatted output must be non-empty");

                int eventsFired = 0;
                void OnChanged(UiLanguage _) => eventsFired++;
                AppLanguage.LanguageChanged += OnChanged;
                try
                {
                    AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                    var resolvedEn = AppLanguage.SetPreference(AppLanguagePreference.En, notify: true);
                    TestHarness.Assert(resolvedEn == UiLanguage.En && AppLanguage.IsEnglish, "Expected En after SetPreference");
                    TestHarness.Assert(eventsFired == 1, $"Expected 1 LanguageChanged event, got {eventsFired}");

                    // Re-applying identical preference should not spam events
                    AppLanguage.SetPreference(AppLanguagePreference.En, notify: true);
                    TestHarness.Assert(eventsFired == 1, "Idempotent SetPreference should not re-fire LanguageChanged");

                    // Switching back to System with simulated zh-CN resolves back to ZhHans
                    var resolvedSys = AppLanguage.SetPreference(AppLanguagePreference.System, CultureInfo.GetCultureInfo("zh-CN"), notify: true);
                    TestHarness.Assert(resolvedSys == UiLanguage.ZhHans && AppLanguage.IsChinese, "System + zh-CN should resolve to ZhHans");
                    TestHarness.Assert(eventsFired == 2, $"Expected 2 LanguageChanged events, got {eventsFired}");
                }
                finally
                {
                    AppLanguage.LanguageChanged -= OnChanged;
                }
            }
            finally
            {
                AppLanguage.SetPreference(prevPref, notify: false);
            }
        });

        TestHarness.RunTest("localization_preserves_invariant_numbers_and_rf_physics_parity", () =>
        {
            var prevPref = AppLanguage.Preference;
            var prevCulture = Thread.CurrentThread.CurrentCulture;
            try
            {
                // Even under a comma-decimal thread culture, Loc.Format and RF calculations must stay InvariantCulture
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                var proj = TestHarness.TwoStageGolden(Iip3Method.CoherentVoltage);

                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                var evalZh = CascadeEngine.EvaluateChain(proj);
                string formattedZh = Loc.Format("Status.LanguageChanged.Manual", 12.5);

                AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);
                var evalEn = CascadeEngine.EvaluateChain(proj);
                string formattedEn = Loc.Format("Status.LanguageChanged.Manual", 12.5);

                TestHarness.Assert(formattedZh.Contains("12.5", StringComparison.Ordinal), $"Expected invariant decimal in zh: {formattedZh}");
                TestHarness.Assert(formattedEn.Contains("12.5", StringComparison.Ordinal), $"Expected invariant decimal in en: {formattedEn}");
                TestHarness.AssertNear(evalEn.Summary.TotalGainDb, evalZh.Summary.TotalGainDb, 1e-12, "Gain parity");
                TestHarness.AssertNear(evalEn.Summary.TotalNfDb, evalZh.Summary.TotalNfDb, 1e-12, "NF parity");
                TestHarness.AssertNear(evalEn.Summary.TotalIip3Dbm ?? 0.0, evalZh.Summary.TotalIip3Dbm ?? 0.0, 1e-12, "IIP3 parity");
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prevCulture;
                AppLanguage.SetPreference(prevPref, notify: false);
            }
        });

        TestHarness.RunTest("gh05_core_engines_english_terminology_physics_parity_and_rfp_roundtrip", () =>
        {
            var prevPref = AppLanguage.Preference;
            var cjkRx = new System.Text.RegularExpressions.Regex(@"[\u4e00-\u9fff]");
            string tempDir = Path.Combine(Path.GetTempPath(), $"rfp-gh05-core-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                var projZh = Presets.DualConversion20StageRx();
                string savedPath = Path.Combine(tempDir, "rx_zh_roundtrip.rfp.json");
                RFPlanner.Core.Storage.ProjectStorage.SaveProject(savedPath, projZh);

                static List<ActiveMixerNode> BuildNodes(ChainProject p, EvaluationResult ev) =>
                    p.Stages.Select((s, i) => (s, i))
                        .Where(x => x.s.Mixer != null && x.i < ev.Stages.Count && !ev.Stages[x.i].Bypassed)
                        .Select(x =>
                        {
                            double fLo = ev.Stages[x.i].EffectiveLoFreqMhz ?? x.s.Mixer!.LoFreqMhz;
                            return new ActiveMixerNode
                            {
                                StageIndex = x.i,
                                StageNumber = x.i + 1,
                                StageName = x.s.Name,
                                Mode = x.s.Mixer!.Mode,
                                FreqInMhz = ev.Stages[x.i].FreqInMhz,
                                LoFreqMhz = fLo,
                                FreqOutMhz = ev.Stages[x.i].FreqOutMhz,
                                LocalImageMhz = FreqPlanEngine.ComputeLocalImageMhz(ev.Stages[x.i].FreqInMhz, fLo, x.s.Mixer!.Mode)
                            };
                        })
                        .ToList();

                var evalZh = CascadeEngine.EvaluateChain(projZh);
                var specsZh = CascadeEngine.EvaluateSpecCompliance(projZh, evalZh);
                var freqZh = FreqPlanEngine.Analyze(BuildNodes(projZh, evalZh), projZh.Config.CenterFreqMhz, projZh.Config.BandwidthMhz, includeCascaded: true);
                int mix1Idx = projZh.Stages.FindIndex(s => s.Mixer != null);
                var spurCfgZh = SpurAnalysisConfig.FromChainMixer(projZh, evalZh, mix1Idx)!;
                var spurZh = SpurEngine.AnalyzeSpurs(spurCfgZh);
                var loZh = LoInjectionAdvisor.CompareDownConversion(projZh, evalZh, mix1Idx, -65.0, 7, spurCfgZh);
                var spZh = SParamEngine.EvaluateAllSegments(projZh, evalZh, null, 41);
                var pnCfgZh = PhaseNoiseConfig.DefaultBroadbandLo(evalZh.Stages[mix1Idx].EffectiveLoFreqMhz ?? 13600.0, projZh.Config.BandwidthMhz, evalZh.Summary.MdsDbm);
                var pnZh = PhaseNoiseEngine.Evaluate(pnCfgZh);
                var mcCfg = new MonteCarloConfig { Iterations = 200, Seed = 42 };
                var mcZh = MonteCarloEngine.Run(projZh, mcCfg);

                // Switch to English and reload the ZH-saved .rfp.json project
                AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);
                var projEn = RFPlanner.Core.Storage.ProjectStorage.LoadProject(savedPath);
                TestHarness.Assert(projEn.Stages.Count == projZh.Stages.Count, "Stage count must match across ZH->EN .rfp.json roundtrip");
                TestHarness.Assert(projEn.States.Count == projZh.States.Count, "State count must match across ZH->EN .rfp.json roundtrip");

                var evalEn = CascadeEngine.EvaluateChain(projEn);
                var specsEn = CascadeEngine.EvaluateSpecCompliance(projEn, evalEn);
                var freqEn = FreqPlanEngine.Analyze(BuildNodes(projEn, evalEn), projEn.Config.CenterFreqMhz, projEn.Config.BandwidthMhz, includeCascaded: true);
                var spurCfgEn = SpurAnalysisConfig.FromChainMixer(projEn, evalEn, mix1Idx)!;
                var spurEn = SpurEngine.AnalyzeSpurs(spurCfgEn);
                var loEn = LoInjectionAdvisor.CompareDownConversion(projEn, evalEn, mix1Idx, -65.0, 7, spurCfgEn);
                var spEn = SParamEngine.EvaluateAllSegments(projEn, evalEn, null, 41);
                var pnCfgEn = PhaseNoiseConfig.DefaultBroadbandLo(evalEn.Stages[mix1Idx].EffectiveLoFreqMhz ?? 13600.0, projEn.Config.BandwidthMhz, evalEn.Summary.MdsDbm);
                var pnEn = PhaseNoiseEngine.Evaluate(pnCfgEn);
                var mcEn = MonteCarloEngine.Run(projEn, mcCfg);

                // Exact RF math parity across languages
                TestHarness.AssertNear(evalEn.Summary.TotalGainDb, evalZh.Summary.TotalGainDb, 1e-10, "Cascade Gain parity");
                TestHarness.AssertNear(evalEn.Summary.TotalNfDb, evalZh.Summary.TotalNfDb, 1e-10, "Cascade NF parity");
                TestHarness.AssertNear(evalEn.Summary.TotalIip3Dbm ?? 0.0, evalZh.Summary.TotalIip3Dbm ?? 0.0, 1e-10, "Cascade IIP3 parity");
                TestHarness.AssertNear(evalEn.Summary.FinalFreqMhz, evalZh.Summary.FinalFreqMhz, 1e-10, "FinalFreq parity");
                TestHarness.Assert(specsEn.Count == specsZh.Count, "Spec check count parity");
                TestHarness.Assert(spurEn.InBandSpurs.Count == spurZh.InBandSpurs.Count, "In-band spur count parity");
                TestHarness.AssertNear(loEn.ActiveLoMhz, loZh.ActiveLoMhz, 1e-10, "Active LO parity");
                TestHarness.AssertNear(spEn.Segments[0].Res.Points[^1].S21Db, spZh.Segments[0].Res.Points[^1].S21Db, 1e-10, "S21 parity");
                TestHarness.AssertNear(pnEn.RmsJitterFs, pnZh.RmsJitterFs, 1e-8, "RMS Jitter parity");
                TestHarness.AssertNear(mcEn.Gain.Mean, mcZh.Gain.Mean, 1e-10, "Monte Carlo Gain mean parity");
                TestHarness.AssertNear(mcEn.YieldPct, mcZh.YieldPct, 1e-10, "Monte Carlo yield parity");

                // Zero CJK leaks in English engine-generated diagnostics & labels
                foreach (var sp in specsEn)
                {
                    TestHarness.Assert(!cjkRx.IsMatch(sp.Name), $"SpecCheckItem.Name leaked CJK in EN: {sp.Name}");
                    TestHarness.Assert(!cjkRx.IsMatch(sp.RequirementText), $"SpecCheckItem.RequirementText leaked CJK in EN: {sp.RequirementText}");
                }
                foreach (var resp in freqEn.Responses)
                {
                    TestHarness.Assert(!cjkRx.IsMatch(resp.ShortTag), $"FreqPlan ShortTag leaked CJK in EN: {resp.ShortTag}");
                    TestHarness.Assert(!cjkRx.IsMatch(resp.RiskNote), $"FreqPlan RiskNote leaked CJK in EN: {resp.RiskNote}");
                }
                foreach (var spur in spurEn.SpectrumSpurs.Take(20))
                    TestHarness.Assert(!cjkRx.IsMatch(spur.Category), $"Spur.Category leaked CJK in EN: {spur.Category}");
                TestHarness.Assert(!cjkRx.IsMatch(loEn.SummaryReason), $"LoCompare SummaryReason leaked CJK in EN: {loEn.SummaryReason}");
                if (!string.IsNullOrEmpty(pnEn.BlockerWarning))
                    TestHarness.Assert(!cjkRx.IsMatch(pnEn.BlockerWarning), $"PhaseNoise warning leaked CJK in EN: {pnEn.BlockerWarning}");

                // English preset generates zero CJK in stage/state names
                var enPreset = Presets.DualConversion20StageRx();
                TestHarness.Assert(!cjkRx.IsMatch(enPreset.Config.Name), $"EN Preset Config.Name leaked CJK: {enPreset.Config.Name}");
                TestHarness.Assert(!cjkRx.IsMatch(enPreset.States[0].Name), $"EN Preset State[0].Name leaked CJK: {enPreset.States[0].Name}");
                foreach (var st in enPreset.Stages)
                    TestHarness.Assert(!cjkRx.IsMatch(st.Name), $"EN Preset Stage.Name leaked CJK: {st.Name}");

                // Re-save in EN and reload in ZH -> exact parameter fidelity
                string savedEnPath = Path.Combine(tempDir, "rx_en_roundtrip.rfp.json");
                RFPlanner.Core.Storage.ProjectStorage.SaveProject(savedEnPath, projEn);
                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                var projBackZh = RFPlanner.Core.Storage.ProjectStorage.LoadProject(savedEnPath);
                var evalBackZh = CascadeEngine.EvaluateChain(projBackZh);
                TestHarness.AssertNear(evalBackZh.Summary.TotalGainDb, evalZh.Summary.TotalGainDb, 1e-10, "ZH->EN->ZH Gain parity");
                TestHarness.AssertNear(evalBackZh.Summary.FinalFreqMhz, evalZh.Summary.FinalFreqMhz, 1e-10, "ZH->EN->ZH FinalFreq parity");
            }
            finally
            {
                AppLanguage.SetPreference(prevPref, notify: false);
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });

        TestHarness.RunTest("gh06_exporters_bilingual_html_xlsx_docx_svg_drawio_clipboard_and_zero_cjk_leak", () =>
        {
            var prevPref = AppLanguage.Preference;
            var cjkRx = new Regex(@"[\u4e00-\u9fff]", RegexOptions.Compiled);
            string tempDir = Path.Combine(Path.GetTempPath(), $"rfp-gh06-exp-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                static string ReadZipEntry(string zipPath, string entryPath)
                {
                    using var fs = File.OpenRead(zipPath);
                    using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
                    var entry = zip.GetEntry(entryPath);
                    TestHarness.Assert(entry != null, $"Missing zip entry '{entryPath}' in {Path.GetFileName(zipPath)}");
                    using var sr = new StreamReader(entry!.Open());
                    return sr.ReadToEnd();
                }

                // 1. English mode across all exporters (RX + TX + Empty chain + Custom diagram)
                AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);
                var projEn = Presets.DualConversion20StageRx();
                projEn.Config.DocNumber = "DOC-RF-001";
                projEn.Config.Author = "RF Team";
                projEn.Config.DesignNotes = "Dual-conversion wideband receiver baseline.";
                var evalEn = CascadeEngine.EvaluateChain(projEn);
                var emptyProjEn = new ChainProject { Config = new SystemConfig { Name = "Empty RX" } };
                var emptyEvalEn = CascadeEngine.EvaluateChain(emptyProjEn);
                var customDocEn = CustomDiagramEngine.ImportFromChain(projEn, evalEn);

                // EngineeringReportSnapshot handles English "Default State" without leaking CJK
                var snapEn = EngineeringReportSnapshot.Build(projEn, evalEn, includeHeavyAnalytics: false);
                TestHarness.Assert(snapEn.SpecChecks.All(ck => !cjkRx.IsMatch(ck.Name) && !cjkRx.IsMatch(ck.RequirementText)),
                    "EngineeringReportSnapshot SpecChecks leaked CJK in EN");
                var defaultOnlyProj = new ChainProject { Config = new SystemConfig { Name = "Single State" }, Stages = projEn.Stages.Take(2).ToList() };
                var defaultOnlyEval = CascadeEngine.EvaluateChain(defaultOnlyProj);
                var defaultSnap = EngineeringReportSnapshot.Build(defaultOnlyProj, defaultOnlyEval, includeHeavyAnalytics: false);
                TestHarness.Assert(defaultSnap.AllStates.Count == 1 && defaultSnap.AllStates[0].Summary.ActiveStateName == "Default",
                    $"Expected English Default state, got '{defaultSnap.AllStates[0].Summary.ActiveStateName}'");

                // SVG Brief & Detailed + Empty Detailed + Draw.io XML
                string briefSvgEn = DiagramExporter.RenderBriefDiagramSvg(projEn, evalEn);
                string detSvgEn = DiagramExporter.RenderDetailedDiagramSvg(projEn, evalEn);
                string emptySvgEn = DiagramExporter.RenderDetailedDiagramSvg(emptyProjEn, emptyEvalEn);
                string drawioBriefEn = DiagramExporter.RenderDrawioXml(projEn, evalEn, detailed: false);
                string drawioDetEn = DiagramExporter.RenderDrawioXml(projEn, evalEn, detailed: true);

                TestHarness.Assert(briefSvgEn.Contains("Brief Block Diagram", StringComparison.Ordinal) && !cjkRx.IsMatch(briefSvgEn),
                    "Brief SVG leaked CJK or missing EN title");
                TestHarness.Assert(detSvgEn.Contains("Detailed Engineering Block Diagram", StringComparison.Ordinal) && !cjkRx.IsMatch(detSvgEn),
                    "Detailed SVG leaked CJK or missing EN title");
                TestHarness.Assert(emptySvgEn.Contains("Empty 0-stage chain", StringComparison.Ordinal) && !cjkRx.IsMatch(emptySvgEn),
                    "Empty Detailed SVG leaked CJK or missing EN placeholder");
                TestHarness.Assert(drawioBriefEn.Contains("Brief Diagram", StringComparison.Ordinal) && !cjkRx.IsMatch(drawioBriefEn),
                    "Brief Draw.io XML leaked CJK in EN");
                TestHarness.Assert(drawioDetEn.Contains("Detailed Diagram", StringComparison.Ordinal) && !cjkRx.IsMatch(drawioDetEn),
                    "Detailed Draw.io XML leaked CJK in EN");

                // HTML Engineering Review Report
                string htmlEnPath = Path.Combine(tempDir, "report_en.html");
                ReportExporter.ExportReviewReportHtml(htmlEnPath, projEn, evalEn, mcConfig: new MonteCarloConfig { Iterations = 100, Seed = 7 });
                string htmlEn = File.ReadAllText(htmlEnPath);
                TestHarness.Assert(htmlEn.Contains("<html lang=\"en\">", StringComparison.Ordinal), "English HTML report must set lang=\"en\"");
                TestHarness.Assert(htmlEn.Contains("RF Link Engineering Proposal Report", StringComparison.Ordinal), "Missing English HTML title");
                TestHarness.Assert(!cjkRx.IsMatch(htmlEn), "English HTML review report leaked CJK");

                // Excel XLSX Workbook (sheet tab names + all 4 sheets + live formulas)
                string xlsxEnPath = Path.Combine(tempDir, "budget_en.xlsx");
                ExcelExporter.ExportWorkbookXlsx(xlsxEnPath, projEn, evalEn);
                string wbEn = ReadZipEntry(xlsxEnPath, "xl/workbook.xml");
                TestHarness.Assert(wbEn.Contains("Overview &amp; Specs", StringComparison.Ordinal)
                    && wbEn.Contains("Cascade Budget", StringComparison.Ordinal)
                    && wbEn.Contains("Operating States", StringComparison.Ordinal)
                    && wbEn.Contains("BOM &amp; SWaP-C", StringComparison.Ordinal),
                    $"Unexpected English XLSX sheet tabs: {wbEn}");
                TestHarness.Assert(!cjkRx.IsMatch(wbEn), "English XLSX workbook.xml leaked CJK");
                for (int si = 1; si <= 4; si++)
                {
                    string sheetXml = ReadZipEntry(xlsxEnPath, $"xl/worksheets/sheet{si}.xml");
                    TestHarness.Assert(!cjkRx.IsMatch(sheetXml), $"English XLSX sheet{si}.xml leaked CJK");
                    if (si == 2)
                        TestHarness.Assert(sheetXml.Contains("<f>", StringComparison.Ordinal), "English Cascade Budget sheet must preserve live Excel formulas");
                }

                // Word DOCX Proposal + Single Diagram DOCX + CF_HTML/TSV Clipboard
                string docxEnPath = Path.Combine(tempDir, "proposal_en.docx");
                WordReportExporter.ExportProposalDocx(docxEnPath, projEn, evalEn, mcConfig: new MonteCarloConfig { Iterations = 100, Seed = 7 });
                string docXmlEn = ReadZipEntry(docxEnPath, "word/document.xml");
                TestHarness.Assert(docXmlEn.Contains("RF Link Engineering Proposal Report", StringComparison.Ordinal), "Missing English DOCX report title");
                TestHarness.Assert(!cjkRx.IsMatch(docXmlEn), "English proposal DOCX leaked CJK");

                string diagDocxEnPath = Path.Combine(tempDir, "diagram_en.docx");
                WordReportExporter.ExportSingleDiagramDocx(diagDocxEnPath, "", "System Architecture", Array.Empty<byte>(), customDocEn);
                string diagXmlEn = ReadZipEntry(diagDocxEnPath, "word/document.xml");
                TestHarness.Assert(diagXmlEn.Contains("RF System Block Diagram", StringComparison.Ordinal)
                    && diagXmlEn.Contains("Diagram Modules &amp; Functional Zones", StringComparison.Ordinal),
                    "Missing English single-diagram DOCX headings");
                TestHarness.Assert(!cjkRx.IsMatch(diagXmlEn), "English single-diagram DOCX leaked CJK");

                var (cfHtmlEn, tsvEn) = WordReportExporter.BuildCascadeWordClipboard(projEn, evalEn);
                TestHarness.Assert(cfHtmlEn.Contains("Cascade Link Budget", StringComparison.Ordinal) && !cjkRx.IsMatch(cfHtmlEn),
                    "English CF_HTML clipboard leaked CJK");
                TestHarness.Assert(tsvEn.Contains("Stage & Part", StringComparison.Ordinal) && !cjkRx.IsMatch(tsvEn),
                    "English TSV clipboard leaked CJK");

                // 2. Simplified Chinese parity check (ensure ZH outputs remain intact)
                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                var projZh = Presets.DualConversion20StageRx();
                var evalZh = CascadeEngine.EvaluateChain(projZh);

                string briefSvgZh = DiagramExporter.RenderBriefDiagramSvg(projZh, evalZh);
                TestHarness.Assert(briefSvgZh.Contains("简要原理框图", StringComparison.Ordinal), "ZH brief SVG title regression");

                string htmlZhPath = Path.Combine(tempDir, "report_zh.html");
                ReportExporter.ExportReviewReportHtml(htmlZhPath, projZh, evalZh, mcConfig: new MonteCarloConfig { Iterations = 60, Seed = 7 });
                string htmlZh = File.ReadAllText(htmlZhPath);
                TestHarness.Assert(htmlZh.Contains("<html lang=\"zh-CN\">", StringComparison.Ordinal)
                    && htmlZh.Contains("射频链路工程方案报告", StringComparison.Ordinal),
                    "ZH HTML report regression");

                string xlsxZhPath = Path.Combine(tempDir, "budget_zh.xlsx");
                ExcelExporter.ExportWorkbookXlsx(xlsxZhPath, projZh, evalZh);
                string wbZh = ReadZipEntry(xlsxZhPath, "xl/workbook.xml");
                TestHarness.Assert(wbZh.Contains("总览与指标核查", StringComparison.Ordinal)
                    && wbZh.Contains("级联链路预算", StringComparison.Ordinal)
                    && wbZh.Contains("多状态对比", StringComparison.Ordinal)
                    && wbZh.Contains("BOM与功耗清单", StringComparison.Ordinal),
                    "ZH XLSX sheet tab regression");

                string docxZhPath = Path.Combine(tempDir, "proposal_zh.docx");
                WordReportExporter.ExportProposalDocx(docxZhPath, projZh, evalZh, mcConfig: new MonteCarloConfig { Iterations = 60, Seed = 7 });
                string docXmlZh = ReadZipEntry(docxZhPath, "word/document.xml");
                TestHarness.Assert(docXmlZh.Contains("射频链路工程方案报告", StringComparison.Ordinal), "ZH DOCX report title regression");
            }
            finally
            {
                AppLanguage.SetPreference(prevPref, notify: false);
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });

        TestHarness.RunTest("gh09_curated_example_projects_load_evaluate_and_pass_integrity_checks", () =>
        {
            var prevPref = AppLanguage.Preference;
            try
            {
                string exDir = Path.Combine(RFPlanner.Core.Storage.WorkspacePaths.WorkspaceRootDir(), "examples");
                string rxPath = Path.Combine(exDir, "01_rx_dual_conversion_2_18ghz.rfp.json");
                string txPath = Path.Combine(exDir, "02_tx_dual_conversion_upconverter.rfp.json");
                string limPath = Path.Combine(exDir, "03_limiter_lna_front_end.rfp.json");

                foreach (string p in new[] { rxPath, txPath, limPath })
                {
                    TestHarness.Assert(File.Exists(p), $"Missing curated example file: {p}");
                    string raw = File.ReadAllText(p);
                    TestHarness.Assert(!Regex.IsMatch(raw, @"[A-Za-z]:\\|/Users/|\\Users\\", RegexOptions.IgnoreCase),
                        $"Example file leaked absolute local path: {Path.GetFileName(p)}");
                }

                // Verify RX, TX, Limiter+LNA load and produce identical RF physics under EN and ZH
                AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);
                var rxEn = RFPlanner.Core.Storage.ProjectStorage.LoadProject(rxPath);
                var txEn = RFPlanner.Core.Storage.ProjectStorage.LoadProject(txPath);
                var limEn = RFPlanner.Core.Storage.ProjectStorage.LoadProject(limPath);

                TestHarness.Assert(rxEn.Config.Direction == ChainDirection.Receive && rxEn.Stages.Count == 19 && rxEn.States.Count == 4, "RX example structure mismatch");
                TestHarness.Assert(txEn.Config.Direction == ChainDirection.Transmit && txEn.Stages.Count == 12 && txEn.States.Count == 3, "TX example structure mismatch");
                TestHarness.Assert(limEn.Config.Direction == ChainDirection.Receive && limEn.Stages.Count == 6 && limEn.States.Count == 3, "Limiter+LNA example structure mismatch");

                var evRxNom = CascadeEngine.EvaluateState(rxEn, 0);
                TestHarness.AssertNear(evRxNom.Summary.TotalGainDb, 26.40, 1e-3, "RX Nominal Gain");
                TestHarness.AssertNear(evRxNom.Summary.FinalFreqMhz, 400.0, 1e-6, "RX Final IF");

                var evTxFull = CascadeEngine.EvaluateState(txEn, 2);
                TestHarness.AssertNear(evTxFull.Summary.FinalFreqMhz, 10000.0, 1e-6, "TX Final RF");
                TestHarness.Assert(evTxFull.Summary.PaePct is > 10.0 and < 25.0, $"Unexpected TX Full Power PAE: {evTxFull.Summary.PaePct}");
                TestHarness.Assert(evTxFull.Summary.OutputPowerDbm < 32.8 && evTxFull.Summary.OutputPowerDbm > 31.5,
                    $"Expected soft-compressed TX Full Power Pout ~32.01 dBm, got {evTxFull.Summary.OutputPowerDbm}");

                var evLimStrong = CascadeEngine.EvaluateState(limEn, 1);
                TestHarness.Assert(evLimStrong.Stages[1].LimiterClamped, "Limiter+LNA strong-signal state must actively clamp PIN limiter");
                TestHarness.Assert(evLimStrong.Stages[3].PinDbm < (limEn.Stages[3].MaxPinDbm ?? 15.0),
                    $"Limiter must protect downstream LNA MaxPin: Pin={evLimStrong.Stages[3].PinDbm:F2} dBm");

                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                var evRxZh = CascadeEngine.EvaluateState(RFPlanner.Core.Storage.ProjectStorage.LoadProject(rxPath), 0);
                var evTxZh = CascadeEngine.EvaluateState(RFPlanner.Core.Storage.ProjectStorage.LoadProject(txPath), 2);
                var evLimZh = CascadeEngine.EvaluateState(RFPlanner.Core.Storage.ProjectStorage.LoadProject(limPath), 1);

                TestHarness.AssertNear(evRxZh.Summary.TotalGainDb, evRxNom.Summary.TotalGainDb, 1e-10, "RX EN/ZH Gain parity");
                TestHarness.AssertNear(evTxZh.Summary.OutputPowerDbm, evTxFull.Summary.OutputPowerDbm, 1e-10, "TX EN/ZH Pout parity");
                TestHarness.AssertNear(evLimZh.Summary.OutputPowerDbm, evLimStrong.Summary.OutputPowerDbm, 1e-10, "Limiter+LNA EN/ZH Pout parity");
            }
            finally
            {
                AppLanguage.SetPreference(prevPref, notify: false);
            }
        });
    }
}
