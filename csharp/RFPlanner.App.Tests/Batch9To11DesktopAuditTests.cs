using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Tests;

/// <summary>
/// 100% silent headless Desktop regression tests covering Batch 9-11 UI/storage fixes (ZERO foreground popups).
/// </summary>
internal static class Batch9To11DesktopAuditTests
{
    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_app_b9_{tag}_{Guid.NewGuid():N}");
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

    private static T? FindNamed<T>(FrameworkElement root, string name) where T : class =>
        root.FindName(name) as T;

    private static void LayoutHeadless(FrameworkElement fe, double width, double height)
    {
        fe.Width = width;
        fe.Height = height;
        fe.Measure(new Size(width, height));
        fe.Arrange(new Rect(0, 0, width, height));
        fe.UpdateLayout();
    }

    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("b9_spur_view_cross_project_preserves_overrides_narrow_bw_exact_candidate_and_equality", app =>
        {
            string dir = CreateWorkTempDir("spur_cross_proj");
            try
            {
                // Prepare Project B with distinct mixer ID and saved manual Spur RF/BW/power/WhatIF overrides
                var projB = Presets.DualConversion20StageRx();
                var mixB = projB.Stages.First(s => s.Mixer != null);
                mixB.Id = "mixer-project-b";
                projB.AnalysisSettings = new ProjectAnalysisSettings
                {
                    SelectedMixerListIdx = 0,
                    SpurManualRangeOverride = true,
                    SpurRfStartMhz = 8800.0,
                    SpurRfStopMhz = 9200.0,
                    SpurIfBwMhz = 0.04, // 40 kHz narrowband override
                    SpurPreRejDb = 42.0,
                    SpurManualPowerOverride = true,
                    SpurRfInputDbm = -28.5,
                    WhatIfManualZoom = true,
                    WhatIfScanStartMhz = 100.0,
                    WhatIfScanStopMhz = 105.0 // 5 MHz span (B-09)
                };
                string pathB = Path.Combine(dir, "proj_b.rfp.json");
                ProjectStorage.SaveProject(pathB, projB);

                // A-03: Mount long-lived FreqSpurView on Project A, then load Project B -> must NOT wipe Project B's overrides!
                var spurView = new FreqWorkbenchView(app);
                LayoutHeadless(spurView, 1080, 720);

                app.LoadFromFile(pathB);
                spurView.Refresh();

                assert(app.SpurManualRangeOverride && Math.Abs(app.SpurRfStartMhz - 8800.0) < 1e-4 && Math.Abs(app.SpurRfStopMhz - 9200.0) < 1e-4,
                    $"Cross-project load must preserve Project B manual RF band (got ov={app.SpurManualRangeOverride}, {app.SpurRfStartMhz}..{app.SpurRfStopMhz})");
                assert(app.SpurManualPowerOverride && Math.Abs(app.SpurRfInputDbm - (-28.5)) < 1e-4,
                    $"Cross-project load must preserve Project B manual RF power (got {app.SpurRfInputDbm})");
                assert(app.WhatIfManualZoom && Math.Abs(app.WhatIfScanStartMhz - 100.0) < 1e-4 && Math.Abs(app.WhatIfScanStopMhz - 105.0) < 1e-4,
                    $"Cross-project load must preserve 5 MHz WhatIF zoom 100..105 MHz (got {app.WhatIfScanStartMhz}..{app.WhatIfScanStopMhz})");

                // B-08: Narrowband BW change from 0.01 MHz to 0.04 MHz (delta 0.03 < 0.05 MHz!) must stay overridden!
                app.Project.Config.BandwidthMhz = 0.01;
                app.SyncSpurFromActiveMixer();
                app.SpurIfBwMhz = 0.04;
                app.SpurManualRangeOverride = true;
                var updateOvFlags = typeof(FreqWorkbenchView).GetMethod("UpdateManualOverrideFlags", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var baseCfg = SpurAnalysisConfig.FromChainMixer(app.Project, app.GetCachedEval(), app.Project.Stages.FindIndex(s => s.Mixer != null))!;
                updateOvFlags.Invoke(spurView, [baseCfg]);
                assert(app.SpurManualRangeOverride, "0.01 -> 0.04 MHz narrowband BW override must not be cleared by 0.05 MHz tolerance");

                // B-07: SetMixerTargetIfMhz rejects UpConvert candidate that folds across DC even when LO >= 10 MHz
                int mIdx = app.Project.Stages.FindIndex(s => s.Mixer != null);
                app.Project.Stages[mIdx].Mixer!.Mode = MixerMode.UpConvert;
                app.Project.Stages[mIdx].Mixer!.AutoTrackLo = true;
                bool applied = app.SetMixerTargetIfMhz(mIdx, targetIfMhz: 150.0, refInputFreqMhz: 100.0, rfStartMhz: 90.0, rfStopMhz: 110.0, ifBwMhz: 320.0);
                assert(!applied, "UpConvert candidate targetIf=150 MHz with BW=320 MHz (DC foldover) must be rejected by SetMixerTargetIfMhz");
            }
            finally
            {
                TryCleanupDir(dir);
            }
        });

        check("b9_app_coupler_non_nominal_floor_and_s2p_save_embedded_priority", app =>
        {
            // A-02: Non-nominal inline gain edit on 20 dB Coupled Coupler cannot push above -20 dB
            app.InsertStageAt(StageKind.Coupler, 0);
            var cpl = app.Project.Stages[0];
            cpl.CouplerIsCoupledPort = true;
            cpl.CouplerCouplingDb = 20.0;
            cpl.GainDb = -24.0;
            app.Notify();

            app.SelectState(1);
            app.SetStageGainInline(0, -5.0);
            var eval1 = app.GetCachedEval();
            assert(eval1.Stages[0].StageGainDb <= -20.0 + 1e-6,
                $"Non-nominal inline edit on 20 dB Coupled Coupler must clamp to <= -20 dB, got {eval1.Stages[0].StageGainDb:F2}");

            // B-03: Embedded S2P project saved while a DIFFERENT sibling file with the same filename exists must NOT rebind to sibling!
            string dir = CreateWorkTempDir("s2p_embedded_pri");
            try
            {
                string embeddedS2p = "! Embedded 18dB\n# GHZ S DB R 50\n1 -20 0 18.0 0 -40 0 -20 0\n20 -20 0 18.0 0 -40 0 -20 0\n";
                string wrongSiblingS2p = "! Wrong Sibling 5dB\n# GHZ S DB R 50\n1 -20 0 5.0 0 -40 0 -20 0\n20 -20 0 5.0 0 -40 0 -20 0\n";
                string projPath = Path.Combine(dir, "embedded_test.rfp.json");
                File.WriteAllText(Path.Combine(dir, "lna.s2p"), wrongSiblingS2p);

                var proj = new ChainProject
                {
                    Config = new SystemConfig { Name = "EmbeddedPri", CenterFreqMhz = 10000.0, BandwidthMhz = 100.0, FollowS2pInCascade = true },
                    Stages =
                    [
                        new()
                        {
                            Id = "lna-emb", Name = "LNA", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 2.0,
                            S2pPath = @"Z:\nonexistent_folder\lna.s2p",
                            S2pEmbeddedText = embeddedS2p
                        }
                    ]
                };
                ProjectStorage.SaveProject(projPath, proj);

                app.LoadFromFile(projPath);
                assert(Math.Abs(app.GetCachedEval().Stages[0].StageGainDb - 18.0) < 0.1,
                    "Initial load should use embedded 18 dB S2P, not 5 dB sibling");

                // Save and reopen -> MUST still evaluate at 18 dB (embedded), NOT 5 dB (sibling)!
                app.SaveToFile(projPath);
                app.LoadFromFile(projPath);
                double afterSaveGain = app.GetCachedEval().Stages[0].StageGainDb;
                assert(Math.Abs(afterSaveGain - 18.0) < 0.1,
                    $"Reopen after Save must keep embedded 18 dB S2P instead of rebinding to 5 dB sibling (got {afterSaveGain:F2} dB)");
            }
            finally
            {
                TryCleanupDir(dir);
            }
        });

        check("b11_diagram_cancel_drag_preserves_redo_and_tracked_textblock_ellipsis_spacing", app =>
        {
            // A-11: Diagram cancel drag restores _customRedo AND evicted 41st undo entry!
            app.DiagramMode = DiagramViewMode.CustomEditor;
            var diagView = new DiagramView(app);
            LayoutHeadless(diagView, 1100, 720);

            var pushUndo = typeof(DiagramView).GetMethod("PushCustomUndo", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var popUndo = typeof(DiagramView).GetMethod("PopLastCustomUndo", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var mutated = typeof(DiagramView).GetMethod("OnCustomDocumentMutated", BindingFlags.NonPublic | BindingFlags.Instance)!;

            // Push 40 committed edits, undo 1 -> CanCustomRedo == true & _customUndo.Count == 39
            for (int i = 0; i < 40; i++)
            {
                pushUndo.Invoke(diagView, null);
                mutated.Invoke(diagView, null);
            }
            assert(diagView.TryCustomUndo(), "Should undo once to populate Redo stack");
            assert(diagView.CanCustomRedo, "Redo stack must be non-empty before drag");

            // Simulate drag start (PushCustomUndo) then Esc cancel (PopLastCustomUndo)
            pushUndo.Invoke(diagView, null);
            popUndo.Invoke(diagView, null);
            assert(diagView.CanCustomRedo, "Cancelling a drag via Esc must restore previous _customRedo stack!");

            // Also verify 40-item cap eviction rollback: redo back to 40, start drag (evicts oldest), cancel -> count stays 40!
            assert(diagView.TryCustomRedo(), "Should redo back to 40");
            var undoField = typeof(DiagramView).GetField("_customUndo", BindingFlags.NonPublic | BindingFlags.Instance)!;
            int beforeCount = ((System.Collections.ICollection)undoField.GetValue(diagView)!).Count;
            pushUndo.Invoke(diagView, null);
            popUndo.Invoke(diagView, null);
            int afterCount = ((System.Collections.ICollection)undoField.GetValue(diagView)!).Count;
            assert(afterCount == beforeCount, $"Cancelling drag at 40-entry cap must preserve oldest undo entry (before={beforeCount}, after={afterCount})");

            // A-13: TrackedTextBlock ellipsis measurement includes trailing spacing before ellipsis
            var ttb = new TrackedTextBlock
            {
                Text = "一级宽带低噪声放大器模块名称超长测试",
                FontSize = 11.0,
                LetterSpacing = 1.2,
                TextAlignment = TextAlignment.Center
            };
            ttb.Measure(new Size(84, 24));
            ttb.Arrange(new Rect(0, 0, 84, 24));
            ttb.UpdateLayout();
            assert(ttb.DesiredSize.Width <= 84.5 && ttb.ActualWidth <= 84.5,
                $"TrackedTextBlock must fit cleanly within 84px with ellipsis spacing (desired={ttb.DesiredSize.Width:F1})");
        });
    }
}
