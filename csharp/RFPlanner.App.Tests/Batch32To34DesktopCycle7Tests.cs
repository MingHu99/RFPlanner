using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Tests;

internal static class Batch32To34DesktopCycle7Tests
{
    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("rf02_default_mixer_insertions_respect_active_bandwidth", app =>
        {
            app.LoadPreset(3);
            app.Project.Config.CenterFreqMhz = 10000.0;
            app.Project.Config.BandwidthMhz = 500.0;
            app.MarkChanged();

            app.InsertStageAt(StageKind.Mixer, app.Project.Stages.Count);
            app.InsertStageAt(StageKind.Mixer, app.Project.Stages.Count);

            var evaluation = app.GetCachedEval();
            assert(evaluation.Summary.ArchitectureWarningCount == 0,
                $"Default 10 GHz / 500 MHz two-mixer insertion must be feasible, got {evaluation.Summary.ArchitectureWarningCount} architecture warnings");
            assert(app.Project.Stages.Where(stage => !stage.Bypassed && stage.Mixer != null).All(stage => stage.Mixer!.TargetIfMhz > 250.0),
                "Automatically planned active mixer IF values must exceed the 250 MHz instantaneous half-bandwidth");
        });

        check("c7_stage_id_never_recycled_after_delete_save_reload_protecting_custom_diagram", app =>
        {
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.Amplifier, 1);
            string insertedId = app.Project.Stages[1].Id;
            assert(insertedId == "stage-201", $"Expected stage-201, got {insertedId}");

            // Import custom diagram keeping node linked to stage-201
            var doc = CustomDiagramEngine.ImportFromChain(app.Project, app.GetCachedEval());
            app.Project.CustomDiagram = doc;
            var ampNode = doc.Nodes.First(n => n.StageId == insertedId);
            assert(ampNode.Symbol == DiagramSymbolKind.Lna, "Expected LNA node linked to stage-201");

            // Delete stage-201, save, and reload into a fresh AppController
            app.DeleteStageAt(1);
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c7_id_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                string projPath = Path.Combine(dir, "id_reuse.rfp.json");
                app.SaveToFile(projPath);

                var app2 = new AppController();
                app2.LoadFromFile(projPath);
                app2.InsertStageAt(StageKind.Mixer, 1);
                string newMixerId = app2.Project.Stages[1].Id;
                assert(newMixerId != insertedId, $"Deleted Stage ID '{insertedId}' must NEVER be recycled after reload, got '{newMixerId}'");

                CustomDiagramEngine.SyncLinkedNodesFromChain(app2.Project.CustomDiagram!, app2.Project, app2.GetCachedEval());
                var oldNodeAfter = app2.Project.CustomDiagram!.Nodes.First(n => n.Id == ampNode.Id);
                assert(oldNodeAfter.Symbol == DiagramSymbolKind.Lna,
                    $"Old diagram node must NOT be overwritten by new Mixer (got {oldNodeAfter.Symbol})");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });

        check("c7_nominal_disable_auto_track_lo_pins_effective_lo_without_if_jump", app =>
        {
            app.LoadPreset(3);
            app.InsertStageAt(StageKind.Mixer, 0);
            app.Project.Config.CenterFreqMhz = 10000.0;
            var m = app.Project.Stages[0].Mixer!;
            m.Mode = MixerMode.HighSideDown;
            m.LoFreqMhz = 11200.0;
            m.TargetIfMhz = 1200.0;
            m.AutoTrackLo = true;
            app.Project.Config.CenterFreqMhz = 10100.0;
            app.MarkChanged();
            var evTracked = app.GetCachedEval();
            assert(Math.Abs((evTracked.Stages[0].EffectiveLoFreqMhz ?? 0) - 11300.0) < 1e-4, "Tracked LO should be 11300 MHz");
            assert(Math.Abs(evTracked.Stages[0].FreqOutMhz - 1200.0) < 1e-4, "Tracked IF should stay 1200 MHz");

            // Disable AutoTrackLo in nominal state -> must pin LO=11300 MHz so IF stays 1200 MHz (no jump to 1100!)
            app.SetMixerAutoTrack(0, false);
            var evPinned = app.GetCachedEval();
            assert(!app.Project.Stages[0].Mixer!.AutoTrackLo, "AutoTrackLo should now be false");
            assert(Math.Abs(app.Project.Stages[0].Mixer!.LoFreqMhz - 11300.0) < 1e-4,
                $"Pinned nominal LO must be 11300 MHz, got {app.Project.Stages[0].Mixer!.LoFreqMhz}");
            assert(Math.Abs(evPinned.Stages[0].FreqOutMhz - 1200.0) < 1e-4,
                $"IF must NOT jump when disabling AutoTrackLo (expected 1200, got {evPinned.Stages[0].FreqOutMhz})");

            // Single Undo restores AutoTrackLo = true cleanly
            assert(app.Undo() && app.Project.Stages[0].Mixer!.AutoTrackLo, "Undo must restore AutoTrackLo = true");
        });

        check("c7_custom_diagram_duplicate_keeps_s_title_and_stays_unlinked_after_sync", app =>
        {
            app.LoadPreset(3);
            var doc = CustomDiagramEngine.ImportFromChain(app.Project, app.GetCachedEval());
            var canvas = new CustomDiagramCanvas();
            canvas.SetDocument(doc);
            var linked = canvas.Document.Nodes.First(n => !string.IsNullOrEmpty(n.StageId) && !n.StageId.StartsWith("__", StringComparison.Ordinal));
            var sel = (HashSet<string>)typeof(CustomDiagramCanvas).GetField("_selectedNodeIds", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas)!;
            sel.Clear();
            sel.Add(linked.Id);

            // Duplicate WITHOUT renaming default "S1 ..." title, edit ParamText, then sync
            canvas.DuplicateSelection();
            var dup = canvas.Document.Nodes.First(n => sel.Contains(n.Id));
            assert(dup.StageId == null && dup.UnlinkedFromChain, "Duplicate must clear StageId and set UnlinkedFromChain=true");
            assert(dup.Title.StartsWith("S1 ", StringComparison.Ordinal), $"Expected preserved S1 title, got '{dup.Title}'");
            dup.ParamText = "CUSTOM_COPY_PARAM";

            CustomDiagramEngine.SyncLinkedNodesFromChain(canvas.Document, app.Project, app.GetCachedEval());
            assert(dup.StageId == null && dup.ParamText == "CUSTOM_COPY_PARAM",
                $"SyncLinkedNodesFromChain must NOT re-bind duplicate by legacy S1 title (StageId='{dup.StageId}', Param='{dup.ParamText}')");
        });

        check("c7_dark_mode_micro_icon_button_datagrid_triggers_and_canvas_renders", app =>
        {
            // 1. MicroIconButton style exists with custom template (no Aero2 hover override)
            var microStyle = Application.Current.TryFindResource("MicroIconButton") as Style;
            assert(microStyle != null && microStyle.Setters.OfType<Setter>().Any(s => s.Property == Control.TemplateProperty),
                "MicroIconButton style with custom ControlTemplate must exist");

            // Verify picker & library clear buttons use MicroIconButton
            var picker = new ComponentPickerDialog(app);
            try
            {
                assert(ReferenceEquals(picker.SearchClearBtn.Style, microStyle), "ComponentPickerDialog.SearchClearBtn must use MicroIconButton");
            }
            finally { picker.Close(); }

            var libView = new LibraryToolsView(app);
            assert(ReferenceEquals(libView.LibSearchClearBtn.Style, microStyle), "LibraryToolsView.LibSearchClearBtn must use MicroIconButton");
            assert(ReferenceEquals(libView.KindSearchClearBtn.Style, microStyle), "LibraryToolsView.KindSearchClearBtn must use MicroIconButton");

            // 2. Base DataGridRow triggers place IsSelected AFTER IsMouseOver; FreqSpurView & CascadedImagePage re-assert IsSelected
            var baseRowStyle = Application.Current.TryFindResource(typeof(DataGridRow)) as Style;
            assert(baseRowStyle != null, "Base DataGridRow style must exist");
            int hoverIdx = -1, selIdx = -1;
            for (int i = 0; i < baseRowStyle!.Triggers.Count; i++)
            {
                if (baseRowStyle.Triggers[i] is Trigger tr)
                {
                    if (tr.Property == UIElement.IsMouseOverProperty) hoverIdx = i;
                    if (tr.Property == DataGridRow.IsSelectedProperty) selIdx = i;
                }
            }
            assert(hoverIdx >= 0 && selIdx > hoverIdx, $"Base DataGridRow IsSelected ({selIdx}) must appear AFTER IsMouseOver ({hoverIdx})");

            var spurView = new FreqWorkbenchView(app);
            var spurTriggers = spurView.SpurTable.RowStyle.Triggers;
            assert(spurTriggers[^1] is Trigger lastSpurTr && lastSpurTr.Property == DataGridRow.IsSelectedProperty,
                "FreqSpurView SpurTable.RowStyle must end with IsSelected Trigger");

            var imgPage = new CascadedImagePage();
            var imgTriggers = imgPage.FormulaDetailGrid.RowStyle.Triggers;
            assert(imgTriggers[^1] is Trigger lastImgTr && lastImgTr.Property == DataGridRow.IsSelectedProperty,
                "CascadedImagePage FormulaDetailGrid.RowStyle must end with IsSelected Trigger");

            // 3. Dark Mode rendering smoke test across CustomDiagramCanvas, RfChartCanvas (Spur + Hist), and DiagramCanvas (SFB all-off)
            var origTheme = ThemeManager.Current;
            try
            {
                ThemeManager.Apply(AppThemeMode.Dark, persist: false);
                app.LoadPreset(0);

                var custom = new CustomDiagramCanvas { Width = 640, Height = 360 };
                custom.SetDocument(CustomDiagramEngine.ImportFromChain(app.Project, app.GetCachedEval()));
                custom.Measure(new Size(640, 360));
                custom.Arrange(new Rect(0, 0, 640, 360));
                var v1 = new DrawingVisual();
                using (var dc = v1.RenderOpen())
                    typeof(CustomDiagramCanvas).GetMethod("OnRender", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(custom, [dc]);

                var chart = new RfChartCanvas { Width = 640, Height = 360 };
                var spurRes = SpurEngine.AnalyzeSpurs(new SpurAnalysisConfig
                {
                    RfStartMhz = 1990, RfStopMhz = 2010, IfCenterMhz = 500, IfBwMhz = 20,
                    LoFreqMhz = 1500, Mode = MixerMode.LowSideDown, RfInputDbm = -30, LoDriveDbm = 13, MaxM = 5, MaxN = 5
                });
                chart.SetSpurChart(spurRes, selectedFormula: spurRes.ChartLines.FirstOrDefault(l => !l.IsDesired)?.Formula, useGhz: false, thresholdDbc: -65.0);
                chart.Measure(new Size(640, 360));
                chart.Arrange(new Rect(0, 0, 640, 360));
                var v2 = new DrawingVisual();
                using (var dc = v2.RenderOpen())
                    typeof(RfChartCanvas).GetMethod("OnRender", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(chart, [dc]);

                // SFB all-off branch in DiagramCanvas under Dark Mode
                app.LoadPreset(3);
                app.InsertStageAt(StageKind.SwitchFilterBank, 0);
                foreach (var ch in app.Project.Stages[0].FilterBank!.Channels) ch.Enabled = false;
                var diag = new DiagramCanvas { Width = 640, Height = 300 };
                diag.UpdateDiagram(app.Project, app.GetCachedEval(), detailed: true);
                diag.Measure(new Size(640, 300));
                diag.Arrange(new Rect(0, 0, 640, 300));
                var v3 = new DrawingVisual();
                using (var dc = v3.RenderOpen())
                    typeof(DiagramCanvas).GetMethod("OnRender", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(diag, [dc]);
            }
            finally
            {
                ThemeManager.Apply(origTheme, persist: false);
            }
        });

        check("c8_id_overflow_exhaustion_and_s2p_embedded_snapshot_refresh_on_save", app =>
        {
            // 1. int.MaxValue & long.MaxValue stage IDs must NEVER overflow into duplicate IDs across save/reload
            string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c8_app_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                app.LoadPreset(3);
                app.Project.Stages[0].Id = "stage-2147483647";
                string p1 = Path.Combine(dir, "maxint.rfp.json");
                app.SaveToFile(p1);
                var a2 = new AppController();
                a2.LoadFromFile(p1);
                a2.InsertStageAt(StageKind.Amplifier, 1);
                assert(a2.Project.Stages[1].Id == "stage-2147483648",
                    $"After stage-2147483647, next ID must widen to long 'stage-2147483648', got '{a2.Project.Stages[1].Id}'");

                // Also test long.MaxValue exhaustion fallback
                a2.Project.Stages[1].Id = $"stage-{long.MaxValue}";
                string p2 = Path.Combine(dir, "maxlong.rfp.json");
                a2.SaveToFile(p2);
                var a3 = new AppController();
                a3.LoadFromFile(p2);
                a3.InsertStageAt(StageKind.Filter, 2);
                a3.InsertStageAt(StageKind.Attenuator, 3);
                var allIds = a3.Project.Stages.Select(s => s.Id).ToList();
                assert(allIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() == allIds.Count,
                    $"Exhausted long.MaxValue fallback must still produce unique IDs: {string.Join(", ", allIds)}");

                // 2. Refreshing external S2P file must overwrite stale S2pEmbeddedText on save (and clear if > MaxEmbeddedS2pChars)
                app.LoadPreset(3);
                string s2pPath = Path.Combine(dir, "lna_live.s2p");
                File.WriteAllText(s2pPath, "# GHz S DB R 50\n10.0 -15 0 18.0 0 -30 0 -15 0\n");
                app.AttachS2p(0, s2pPath);
                string projPath = Path.Combine(dir, "s2p_refresh.rfp.json");
                app.SaveToFile(projPath);
                string? emb0 = app.Project.Stages[0].S2pEmbeddedText;
                assert(emb0 != null && emb0.Contains("18.0", StringComparison.Ordinal),
                    "Initial save should embed 18.0 dB S2P");

                // Update external file to 15.0 dB -> reload -> re-save -> delete external file -> reload from embedded
                File.WriteAllText(s2pPath, "# GHz S DB R 50\n10.0 -15 0 15.0 0 -30 0 -15 0\n");
                var b1 = new AppController();
                b1.LoadFromFile(projPath);
                b1.SaveToFile(projPath);
                File.Delete(s2pPath);

                var b2 = new AppController();
                b2.LoadFromFile(projPath);
                assert(b2.S2pMap.TryGetValue(b2.Project.Stages[0].Id, out var tsReloaded)
                    && Math.Abs(20.0 * Math.Log10(tsReloaded.SampleAt(10000.0).S21.Magnitude) - 15.0) < 0.05,
                    "Embedded S2P snapshot must refresh to 15.0 dB on save instead of retaining stale 18.0 dB");

                // Oversized (>256 KB) external replacement must clear obsolete embedded snapshot on save
                var sbBig = new System.Text.StringBuilder(RFPlanner.Core.Storage.ProjectStorage.MaxEmbeddedS2pChars + 4096);
                sbBig.AppendLine("# GHz S DB R 50");
                for (int k = 0; k < 4500; k++)
                    sbBig.AppendLine($"{1.0 + k * 0.004:F4} -15.0 0.0 12.0 0.0 -30.0 0.0 -15.0 0.0   ! padding line {k:D5}");
                File.WriteAllText(s2pPath, sbBig.ToString());
                var b3 = new AppController();
                b3.LoadFromFile(projPath);
                b3.SaveToFile(projPath);
                assert(b3.Project.Stages[0].S2pEmbeddedText == null,
                    "Replacing with an oversized external S2P must clear obsolete S2pEmbeddedText on save");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });
    }
}
