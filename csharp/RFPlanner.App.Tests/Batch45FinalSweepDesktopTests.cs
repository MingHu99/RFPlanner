using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Tests;

internal static class Batch45FinalSweepDesktopTests
{
    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("c8_dialog_sizing_and_stage_editor_high_dpi_no_crash_and_clamps_min_height", _ =>
        {
            foreach (double workH in new[] { 561.0, 564.0, 567.5, 492.0, 472.0, 400.0, 1040.0 })
            {
                double h = StageEditorDialog.ComputeClampedInitialHeight(760.0, 520.0, 840.0, workH, out double effMinH);
                assert(effMinH <= h && h <= 840.0, $"Invalid clamped height h={h}, effMinH={effMinH} for workH={workH}");
                if (workH > 460.0)
                    assert(h <= Math.Max(360.0, workH - 48.0) + 1e-6, $"Height {h} overflowed work area {workH}");
            }

            var win = new Window { MinHeight = 520.0, MinWidth = 760.0, Height = 760.0, Width = 920.0 };
            DialogSizing.ApplyWorkAreaClamp(win, new Rect(0, 0, 720.0, 492.0));
            assert(win.MaxHeight <= 452.0 + 1e-6, $"MaxHeight should be <= 452, got {win.MaxHeight}");
            assert(win.MinHeight <= win.MaxHeight + 1e-6, $"MinHeight {win.MinHeight} must be <= MaxHeight {win.MaxHeight}");
            assert(win.Height <= win.MaxHeight + 1e-6, $"Height {win.Height} must be <= MaxHeight {win.MaxHeight}");
            assert(win.MinWidth <= win.MaxWidth + 1e-6, $"MinWidth {win.MinWidth} must be <= MaxWidth {win.MaxWidth}");
            assert(win.Width <= win.MaxWidth + 1e-6, $"Width {win.Width} must be <= MaxWidth {win.MaxWidth}");
        });

        check("c8_sfb_negative_il_and_rejection_normalize_to_magnitude", app =>
        {
            app.LoadPreset(1); // DualConversionTx has SwitchFilterBank
            int sfbIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.SwitchFilterBank);
            assert(sfbIdx >= 0, "Expected SwitchFilterBank in preset 1");
            var dlg = new StageEditorDialog(app, sfbIdx);

            var rowsField = typeof(StageEditorDialog).GetField("_sfbRowControls", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var rows = (System.Collections.IList)rowsField.GetValue(dlg)!;
            assert(rows.Count > 0, "Expected SFB channel row controls");
            var row0 = rows[0]!;
            var ilBox = (TextBox)row0.GetType().GetProperty("IlBox")!.GetValue(row0)!;
            var rejBox = (TextBox)row0.GetType().GetProperty("RejBox")!.GetValue(row0)!;

            ilBox.Text = "-4.5";
            rejBox.Text = "-55";

            // Add a stopband row to active channel and set negative rejection
            var addSb = typeof(StageEditorDialog).GetMethod("SfbAddStopband_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            addSb.Invoke(dlg, new object?[] { dlg, new RoutedEventArgs() });
            var sbRowsField = typeof(StageEditorDialog).GetField("_sfbActiveStopbandControls", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var sbRows = (System.Collections.IList)sbRowsField.GetValue(dlg)!;
            assert(sbRows.Count > 0, "Expected SFB active stopband row");
            var lastSb = sbRows[sbRows.Count - 1]!;
            var sbRejBox = (TextBox)lastSb.GetType().GetProperty("RejBox")!.GetValue(lastSb)!;
            sbRejBox.Text = "-62";

            assert(dlg.SaveBtn.IsEnabled, "Negative IL/Rejection inputs should normalize cleanly and allow Save");
            bool ok = dlg.TryApplyEdits(out bool changed);
            assert(ok && changed, "TryApplyEdits must succeed with normalized magnitudes");

            var savedCh0 = app.Project.Stages[sfbIdx].FilterBank!.Channels[0];
            assert(Math.Abs(savedCh0.InsertionLossDb - 4.5) < 1e-6, $"Expected IL 4.5 dB, got {savedCh0.InsertionLossDb}");
            assert(Math.Abs(savedCh0.RejectionDb - 55.0) < 1e-6, $"Expected Rejection 55 dB, got {savedCh0.RejectionDb}");
            var activeIdx = app.GetCachedEval().Stages[sfbIdx].ActiveSfbChannelIndex;
            var savedAct = app.Project.Stages[sfbIdx].FilterBank!.Channels[Math.Clamp(activeIdx, 0, app.Project.Stages[sfbIdx].FilterBank!.Channels.Count - 1)];
            assert(savedAct.StopbandBands.Any(b => Math.Abs(b.RejectionDb - 62.0) < 1e-6),
                "Expected active channel stopband rejection normalized to 62 dB (not 0 dB)");
        });

        check("c8_sfb_hides_s2p_and_no_noop_dirty_or_undo", app =>
        {
            app.LoadPreset(1);
            int sfbIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.SwitchFilterBank);
            assert(sfbIdx >= 0, "Expected SwitchFilterBank in preset 1");
            app.IsDirty = false;
            var undoStackField = typeof(AppController).GetField("_undoStack", BindingFlags.Instance | BindingFlags.NonPublic)!;
            ((System.Collections.IList)undoStackField.GetValue(app)!).Clear();
            assert(!app.IsDirty && !app.CanUndo, "Precondition: clean project");

            var dlg = new StageEditorDialog(app, sfbIdx);
            var secS2p = (UIElement)dlg.FindName("SecS2p")!;
            assert(secS2p.Visibility == Visibility.Collapsed, "SecS2p must be Collapsed for SwitchFilterBank");

            // Even if S2P path is set programmatically on SFB without pre-existing S2P, saving must be a clean no-op
            string sampleDir = WorkspacePaths.EnsureSampleS2pFiles();
            string sampleS2p = Path.Combine(sampleDir, "BPF_6_12GHz_sample.s2p");
            var setDraftS2p = typeof(StageEditorDialog).GetMethod("SetDraftS2pPath", BindingFlags.Instance | BindingFlags.NonPublic)!;
            setDraftS2p.Invoke(dlg, new object?[] { sampleS2p });

            bool ok = dlg.TryApplyEdits(out bool changed);
            assert(ok && !changed, $"Saving unchanged SFB must report changed=false (ok={ok}, changed={changed})");
            assert(!app.IsDirty && !app.CanUndo, "Saving unchanged SFB must not dirty project or push no-op Undo");
            assert(!app.S2pMap.ContainsKey(app.Project.Stages[sfbIdx].Id), "SFB must never acquire an S2P entry");

            // If an SFB somehow had a pre-existing stale S2P, saving MUST clear it
            var ts = ProjectStorage.LoadTouchstoneFile(sampleS2p);
            app.S2pMap[app.Project.Stages[sfbIdx].Id] = ts;
            app.Project.Stages[sfbIdx].S2pPath = sampleS2p;
            var dlg2 = new StageEditorDialog(app, sfbIdx);
            assert(dlg2.TryApplyEdits(out bool cleared) && cleared, "Pre-existing stale S2P on SFB must be cleared on Save");
            assert(!app.S2pMap.ContainsKey(app.Project.Stages[sfbIdx].Id) && app.Project.Stages[sfbIdx].S2pPath == null,
                "Stale S2P on SFB must be stripped from both S2pMap and stage");
        });

        check("c8_stopband_row_invalid_text_blocks_save_instead_of_silently_reverting", app =>
        {
            app.LoadPreset(0); // DualConversion20StageRx
            int fltIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Filter);
            assert(fltIdx >= 0, "Expected standalone Filter in preset 0");
            var dlg = new StageEditorDialog(app, fltIdx);

            var addSb = typeof(StageEditorDialog).GetMethod("AddStopband_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            addSb.Invoke(dlg, new object?[] { dlg, new RoutedEventArgs() });
            var ctrlField = typeof(StageEditorDialog).GetField("_filterStopbandControls", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var ctrls = (System.Collections.IList)ctrlField.GetValue(dlg)!;
            assert(ctrls.Count > 0, "Expected standalone filter stopband row");
            var row = ctrls[ctrls.Count - 1]!;
            var f1Box = (TextBox)row.GetType().GetProperty("F1Box")!.GetValue(row)!;

            f1Box.Text = "abc";
            assert(!dlg.SaveBtn.IsEnabled, "Invalid stopband start text must disable SaveBtn");
            assert(!dlg.TryApplyEdits(out _), "TryApplyEdits must reject invalid stopband text instead of silently saving");
            assert(f1Box.Text == "abc", "Invalid stopband text must be preserved for user correction");

            f1Box.Text = "100";
            assert(dlg.SaveBtn.IsEnabled, "Valid stopband start text must re-enable SaveBtn");
            assert(dlg.TryApplyEdits(out bool saved) && saved, "Valid stopband edit must save");
        });

        check("c8_sfb_inactive_channel_invalid_stopband_blocks_save_and_restores_text", app =>
        {
            app.LoadPreset(1);
            int sfbIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.SwitchFilterBank);
            assert(sfbIdx >= 0, "Expected SwitchFilterBank in preset 1");
            var dlg = new StageEditorDialog(app, sfbIdx);

            // Add stopband row on initially active CH3 (idx 2) and enter invalid text
            var addSb = typeof(StageEditorDialog).GetMethod("SfbAddStopband_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            addSb.Invoke(dlg, new object?[] { dlg, new RoutedEventArgs() });
            var sbCtrlsField = typeof(StageEditorDialog).GetField("_sfbActiveStopbandControls", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var sbCtrls = (System.Collections.IList)sbCtrlsField.GetValue(dlg)!;
            assert(sbCtrls.Count > 0, "Expected SFB active stopband row");
            var row0 = sbCtrls[sbCtrls.Count - 1]!;
            var f1Box = (TextBox)row0.GetType().GetProperty("F1Box")!.GetValue(row0)!;
            f1Box.Text = "abc";
            assert(!dlg.SaveBtn.IsEnabled, "Invalid stopband on active CH3 must disable SaveBtn");

            // Switch active channel to CH1 (idx 0) -> CH3 is now inactive, but Save MUST remain blocked!
            var chRowsField = typeof(StageEditorDialog).GetField("_sfbRowControls", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var chRows = (System.Collections.IList)chRowsField.GetValue(dlg)!;
            var ch0SelBtn = (Button)chRows[0]!.GetType().GetProperty("SelBtn")!.GetValue(chRows[0]!)!;
            ch0SelBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(!dlg.SaveBtn.IsEnabled, "Switching to CH1 must NOT clear pending invalid stopband error on inactive CH3");
            assert(!dlg.TryApplyEdits(out _), "TryApplyEdits must stay blocked while inactive CH3 has invalid stopband text");

            // Switch back to CH3 (idx 2) -> pending invalid text "abc" must be restored for user correction
            chRows = (System.Collections.IList)chRowsField.GetValue(dlg)!;
            var ch2SelBtn = (Button)chRows[2]!.GetType().GetProperty("SelBtn")!.GetValue(chRows[2]!)!;
            ch2SelBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            sbCtrls = (System.Collections.IList)sbCtrlsField.GetValue(dlg)!;
            var restoredRow = sbCtrls[sbCtrls.Count - 1]!;
            var restoredF1 = (TextBox)restoredRow.GetType().GetProperty("F1Box")!.GetValue(restoredRow)!;
            assert(restoredF1.Text == "abc", $"Switching back to CH3 must restore invalid text 'abc', got '{restoredF1.Text}'");

            // Fix text -> Save succeeds
            restoredF1.Text = "100";
            assert(dlg.SaveBtn.IsEnabled, "Fixing restored CH3 stopband text must re-enable SaveBtn");
            assert(dlg.TryApplyEdits(out bool saved) && saved, "Saving after fixing CH3 stopband text must succeed");
        });

        check("c8_sfb_lpf_and_hpf_auto_stopband_ignore_stale_disabled_bound", app =>
        {
            app.LoadPreset(1);
            int sfbIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.SwitchFilterBank);
            assert(sfbIdx >= 0, "Expected SwitchFilterBank in preset 1");
            var stage = app.Project.Stages[sfbIdx];
            var fb = stage.FilterBank!;
            fb.AutoSelectByFreq = false;
            fb.ActiveChannel = 0;

            // LPF with stale FreqStartMhz=8000 > enabled cutoff FreqStopMhz=4000
            fb.Channels[0].IsThru = false;
            fb.Channels[0].FilterType = FilterType.LowPass;
            fb.Channels[0].FreqStartMhz = 8000.0;
            fb.Channels[0].FreqStopMhz = 4000.0;

            var dlgLpf = new StageEditorDialog(app, sfbIdx);
            var autoMethod = typeof(StageEditorDialog).GetMethod("SfbAutoStopbands_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            autoMethod.Invoke(dlgLpf, new object?[] { dlgLpf, new RoutedEventArgs() });
            assert(dlgLpf.TryApplyEdits(out _), "LPF auto-stopband save should succeed");
            var lpfBands = app.Project.Stages[sfbIdx].FilterBank!.Channels[0].StopbandBands;
            assert(lpfBands.Count == 2 && Math.Abs(lpfBands[0].FreqStartMhz - 4600.0) < 1e-6,
                $"LPF auto-stopband must derive from FreqStopMhz=4000 (4600 MHz), got {lpfBands.FirstOrDefault()?.FreqStartMhz}");

            // HPF with stale FreqStopMhz=4000 < enabled cutoff FreqStartMhz=8000
            var fb2 = app.Project.Stages[sfbIdx].FilterBank!;
            fb2.Channels[0].FilterType = FilterType.HighPass;
            fb2.Channels[0].FreqStartMhz = 8000.0;
            fb2.Channels[0].FreqStopMhz = 4000.0;

            var dlgHpf = new StageEditorDialog(app, sfbIdx);
            autoMethod.Invoke(dlgHpf, new object?[] { dlgHpf, new RoutedEventArgs() });
            assert(dlgHpf.TryApplyEdits(out _), "HPF auto-stopband save should succeed");
            var hpfBands = app.Project.Stages[sfbIdx].FilterBank!.Channels[0].StopbandBands;
            assert(hpfBands.Count == 2 && Math.Abs(hpfBands[1].FreqStopMhz - 6800.0) < 1e-6,
                $"HPF auto-stopband must derive from FreqStartMhz=8000 (6800 MHz), got {hpfBands.LastOrDefault()?.FreqStopMhz}");
        });

        check("c8_library_entry_editor_freqbox_textchanged_reenables_save", app =>
        {
            var dlg = new LibraryEntryEditorDialog(existing: null);
            var partBox = (TextBox)dlg.FindName("PartBox")!;
            var freqBox = (TextBox)dlg.FindName("FreqBox")!;
            var kindCombo = (ComboBox)dlg.FindName("KindCombo")!;
            var fltTypeCombo = (ComboBox)dlg.FindName("LibFilterTypeCombo")!;
            var fltStartBox = (TextBox)dlg.FindName("LibFltStartBox")!;
            var fltStopBox = (TextBox)dlg.FindName("LibFltStopBox")!;
            var saveBtn = (Button)dlg.FindName("SaveBtn")!;

            partBox.Text = "BPF-24G";
            freqBox.Text = "2–18 GHz";
            // Select Filter kind (ItemsSource is EditableKinds.Select(k => k.DisplayName()))
            string fltLabel = StageKind.Filter.DisplayName();
            for (int i = 0; i < kindCombo.Items.Count; i++)
            {
                if (string.Equals(kindCombo.Items[i]?.ToString(), fltLabel, StringComparison.Ordinal))
                {
                    kindCombo.SelectedIndex = i;
                    break;
                }
            }
            fltTypeCombo.SelectedIndex = 0; // BPF
            fltStartBox.Text = "20000";
            fltStopBox.Text = "";
            assert(!saveBtn.IsEnabled, "Passband start 20000 MHz >= inherited FreqBox upper 18000 MHz must disable SaveBtn");

            freqBox.Text = "20–30 GHz";
            assert(saveBtn.IsEnabled, "Updating FreqBox to '20–30 GHz' must immediately re-enable SaveBtn");
        });

        check("c8_cascade_grid_and_summary_show_overload_on_limiter_maxpin_exceed", app =>
        {
            app.LoadPreset(3);
            app.Project.Config.EnableLimiterClamping = true;
            app.Project.Config.InputPowerDbm = 25.0;
            app.Project.Stages = new List<Stage>
            {
                new()
                {
                    Id = "lim-ov", Group = "FE", Name = "PIN Limiter", PartNumber = "VLM-183",
                    Kind = StageKind.Limiter, GainDb = -1.0, NfDb = 1.0,
                    Op1dbDbm = 15.0, Oip3Dbm = 25.0, MaxPinDbm = 20.0
                }
            };
            app.Project.States.Clear();
            app.MarkChanged();
            app.SelectStage(0);
            app.Notify();

            var view = new CascadeView(app);
            view.Measure(new Size(1280, 820));
            view.Arrange(new Rect(0, 0, 1280, 820));
            view.UpdateLayout();

            var texts = findTextBlocks(view).Select(t => t.Text).ToList();
            assert(texts.Contains("过载"), "CascadeView summary must display '过载' when limiter exceeds MaxPinDbm");
            assert(!texts.Contains("限幅") && !texts.Contains("限幅钳位"),
                "CascadeView must not mask limiter MaxPinDbm overload as '限幅'/'限幅钳位'");
        });
    }
}
