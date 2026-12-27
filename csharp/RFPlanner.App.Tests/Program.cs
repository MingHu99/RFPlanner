using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RFPlanner.App;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

if (args.Length >= 2 && string.Equals(args[0], "--capture-screenshots", StringComparison.OrdinalIgnoreCase))
{
    string shotDir = args[1];
    int shotExit = 0;
    var shotThread = new Thread(() =>
    {
        try { RFPlanner.App.Tests.ScreenshotGenerator.CaptureAll(shotDir); }
        catch (Exception ex) { shotExit = 1; Console.Error.WriteLine(ex); }
    });
    shotThread.SetApartmentState(ApartmentState.STA);
    shotThread.Start();
    shotThread.Join();
    return shotExit;
}

// Pin deterministic ZhHans baseline for legacy Chinese desktop regression tests on non-Chinese CI runners (e.g. GitHub Actions en-US).
// LocalizationDesktopTests explicitly exercises System culture auto-resolution (en-US / zh-CN) and full English mode.
RFPlanner.Core.Localization.AppLanguage.SetPreference(RFPlanner.Core.Localization.AppLanguagePreference.ZhHans, notify: false);
MainWindow.DisableStartupUpdateCheckForTests = true;

int failures = 0;

void Check(string name, Action<AppController> test)
{
    string prefsPath = Path.Combine(Path.GetTempPath(), $"rfp-prefs-{Guid.NewGuid():N}.json");
    try
    {
        test(new AppController(new ComponentLibrary(), UserPreferences.LoadOrDefault(prefsPath)));
        Console.WriteLine($"[PASS] {name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"[FAIL] {name}: {ex.GetBaseException().Message}");
    }
    finally { File.Delete(prefsPath); }
}

static void Assert(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

static void RoundTripSettings(AppController app)
{
    string path = Path.Combine(Path.GetTempPath(), $"rfp-{Guid.NewGuid():N}.rfp.json");
    try
    {
        app.SaveToFile(path);
        app.LoadPreset(3);
        app.LoadFromFile(path);
        Assert(!app.IsDirty && app.Preferences.RecentFiles[0] == path, "Unexpected session state after reopen");
    }
    finally { File.Delete(path); }
}

Check("duplicate_preserves_state_gain_and_undo", app =>
{
    app.SelectState(2);
    app.SelectStage(9);
    app.DuplicateSelectedStage();
    var copy = app.Project.Stages[10];
    Assert(copy.Id != "d10", "Duplicate reused source ID");
    var stages = app.GetCachedEval().Stages;
    Assert(stages[10].StageGainDb == stages[9].StageGainDb,
        $"Source {stages[9].StageGainDb} dB, duplicate {stages[10].StageGainDb} dB");
    Assert(app.Project.States[1].StageGainDeltas[copy.Id] == 4, "Inactive state lost");
    Assert(app.Undo() && !app.Project.States[2].StageGainDeltas.ContainsKey(copy.Id), "Undo left state data");
    Assert(app.Redo() && app.Project.States[2].StageGainDeltas[copy.Id] == -18, "Redo lost state data");
});

Check("duplicate_preserves_explicit_overrides", app =>
{
    int i = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Mixer);
    string id = app.Project.Stages[i].Id;
    var state = app.Project.States[0];
    state.StageLoOverrides[id] = 12345;
    state.StageNfDeltas[id] = 0.5;
    state.StageBypassOverrides[id] = false;
    app.SelectStage(i);
    app.DuplicateSelectedStage();
    string copy = app.Project.Stages[i + 1].Id;
    Assert(state.StageLoOverrides[copy] == 12345 && state.StageNfDeltas[copy] == 0.5
        && !state.StageBypassOverrides[copy], "Missing mixer settings");
    state.StageLoOverrides[copy] = 11000;
    Assert(state.StageLoOverrides[id] == 12345, "Editing duplicate changed original");
    app.InsertStageAt(StageKind.SwitchFilterBank, 0);
    state.StageChannelOverrides[app.Project.Stages[0].Id] = 2;
    app.DuplicateSelectedStage();
    Assert(state.StageChannelOverrides[app.Project.Stages[1].Id] == 2, "Missing channel");
});

Check("agc_tracks_attenuator_across_edits", app =>
{
    app.AgcStageIdx = 14;
    app.MoveStage(14, 9);
    Assert(app.AgcStageIdx == 9, $"Selected stage moved to S10, scan still points to S{app.AgcStageIdx + 1}");
    app.InsertStageAt(StageKind.Attenuator, 9);
    Assert(app.AgcStageIdx == 10, "Insertion redirected AGC");
    app.CaptureProjectAnalysisSettings();
    Assert(app.Project.AnalysisSettings!.AgcStageIdx == 10, "Stale AGC index saved");
    app.DeleteStageAt(10);
    Assert(app.AgcStageIdx == null, "Deleted AGC stage silently replaced");
    Assert(app.Undo() && app.AgcStageIdx == 10, "Undo lost AGC selection");
    Assert(app.Redo() && app.AgcStageIdx == null, "Redo restored a stale index");
    app.Undo();
    RoundTripSettings(app);
    Assert(app.AgcStageIdx == 10 && app.Project.Stages[10].Id == "d15", "Reopen lost AGC selection");
});

Check("spur_manual_settings_survive_two_saves", app =>
{
    app.SpurManualRangeOverride = true;
    app.SpurRfStartMhz = 9010;
    app.SpurRfStopMhz = 9400;
    app.SpurIfBwMhz = 187;
    app.SpurManualPowerOverride = true;
    app.SpurRfInputDbm = -47.5;
    app.WhatIfManualZoom = true;
    app.WhatIfScanStartMhz = 100;
    app.WhatIfScanStopMhz = 310;
    RoundTripSettings(app);
    RoundTripSettings(app);
    Assert(app.SpurManualRangeOverride && app.SpurRfStartMhz == 9010 && app.SpurRfStopMhz == 9400
        && app.SpurIfBwMhz == 187, "Manual RF band or IF bandwidth reverted to chain defaults");
    Assert(app.SpurManualPowerOverride && app.SpurRfInputDbm == -47.5, "Manual input power lost");
    Assert(app.WhatIfManualZoom && app.WhatIfScanStartMhz == 100 && app.WhatIfScanStopMhz == 310, "WhatIF zoom lost");
    app.SetStageNameInline(0, "Edit outside the spur view");
    Assert(app.Undo() && app.WhatIfManualZoom && app.WhatIfScanStopMhz == 310, "Unrelated undo reset manual zoom");
});

Check("preselector_override_without_power_override", app =>
{
    app.SpurManualRangeOverride = true;
    app.SpurPreRejDb = 27.5;
    RoundTripSettings(app);
    Assert(app.SpurPreRejDb == 27.5 && !app.SpurManualPowerOverride, "Preselector required unrelated power override");
});

Check("nominal_bypass_toggles_effective_value", app =>
{
    app.LoadPreset(3);
    string id = app.Project.Stages[0].Id;
    app.Project.States[0].StageBypassOverrides[id] = true;
    app.ToggleBypassAt(0);
    Assert(!app.GetCachedEval().Stages[0].Bypassed, "Nominal override masked the toggle");
    Assert(app.Undo() && app.GetCachedEval().Stages[0].Bypassed, "Undo lost nominal override");
});

Check("last_stage_deletion_is_rejected", app =>
{
    app.LoadPreset(3);
    Assert(!app.DeleteStageAt(0) && app.Project.Stages.Count == 1 && !app.CanUndo && !app.IsDirty,
        "Rejected delete changed project");
    Assert(app.StatusMessageSeverity == StatusSeverity.Warning, "No warning for last stage");
});

Check("null_recent_files_does_not_break_save", _ =>
{
    string path = Path.Combine(Path.GetTempPath(), $"rfp-prefs-{Guid.NewGuid():N}.json");
    try
    {
        File.WriteAllText(path, """{"recent_files":null,"sidebar_collapsed":true}""");
        var prefs = UserPreferences.LoadOrDefault(path);
        prefs.RecordRecentFile("test.rfp.json");
        prefs.Save();
        var reloaded = UserPreferences.LoadOrDefault(path);
        Assert(reloaded.SidebarCollapsed && reloaded.RecentFiles.Single() == "test.rfp.json", "Preference recovery failed");
    }
    finally { File.Delete(path); }
});

Check("phasenoise_profile_tracks_mixer_stage_id_across_bypass", app =>
{
    var mixers = app.Project.Stages.Select((s, i) => (s, i)).Where(x => x.s.Mixer != null).ToList();
    Assert(mixers.Count >= 2, "Default chain must have at least 2 mixers");
    app.GetPhaseNoiseProfile(0).Profile[0].DbcHz = -70.0;
    app.GetPhaseNoiseProfile(1).Profile[0].DbcHz = -130.0;
    app.ToggleBypassAt(mixers[0].i);
    Assert(Math.Abs(app.GetPhaseNoiseProfile(0).Profile[0].DbcHz - (-130.0)) < 1e-6,
        $"Bypassing LO1 shifted LO2 profile to {app.GetPhaseNoiseProfile(0).Profile[0].DbcHz}");
    app.ToggleBypassAt(mixers[0].i);
    Assert(Math.Abs(app.GetPhaseNoiseProfile(0).Profile[0].DbcHz - (-70.0)) < 1e-6
        && Math.Abs(app.GetPhaseNoiseProfile(1).Profile[0].DbcHz - (-130.0)) < 1e-6,
        "Un-bypassing LO1 did not restore both StageId-bound profiles");
});

Check("montecarlo_run_preserves_deterministic_seed", app =>
{
    app.McConfig.Iterations = 200;
    app.McConfig.Seed = 12345UL;
    app.RunMonteCarloNow();
    double firstMean = app.McResult!.Gain.Mean;
    Assert(app.McConfig.Seed == 12345UL, $"RunMonteCarloNow mutated Seed to {app.McConfig.Seed}");
    app.RunMonteCarloNow();
    Assert(app.McConfig.Seed == 12345UL && Math.Abs(app.McResult!.Gain.Mean - firstMean) < 1e-12,
        "Re-running MonteCarlo with identical seed was not deterministic");
});

Check("b2_save_as_cross_directory_preserves_large_external_s2p", app =>
{
    string root = Path.Combine(AppContext.BaseDirectory, $"_tmp_saveas_{Guid.NewGuid():N}");
    string dirA = Path.Combine(root, "DirA");
    string dirB = Path.Combine(root, "DirB");
    Directory.CreateDirectory(dirA);
    Directory.CreateDirectory(dirB);
    try
    {
        app.LoadPreset(3);
        string bigS2pPath = Path.Combine(dirA, "large_amp.s2p");
        var sb = new StringBuilder();
        sb.AppendLine("# MHz S DB R 50");
        // >260 KB so it exceeds MaxEmbeddedS2pBytes (256 KB) and relies purely on external S2pPath
        for (int f = 100; f <= 16000; f += 2)
            sb.AppendLine($"{f}.0 -22.0 0.0 17.5 0.0 -45.0 0.0 -22.0 0.0");
        File.WriteAllText(bigS2pPath, sb.ToString(), Encoding.UTF8);
        Assert(sb.Length > ProjectStorage.MaxEmbeddedS2pChars, "Synthetic S2P must exceed embedded threshold");

        app.AttachS2p(0, bigS2pPath);
        string stageId = app.Project.Stages[0].Id;
        Assert(app.Project.Stages[0].S2pEmbeddedText == null, "Large S2P must stay external");

        string projA = Path.Combine(dirA, "projA.rfp.json");
        string projB = Path.Combine(dirB, "projB.rfp.json");
        app.SaveToFile(projA);
        Assert(!Path.IsPathRooted(app.Project.Stages[0].S2pPath), $"Expected portable relative path in DirA, got '{app.Project.Stages[0].S2pPath}'");

        // SaveAs into sibling directory DirB: relative S2pPath must be resolved from DirA BEFORE rewriting for DirB!
        app.SaveToFile(projB);
        app.LoadPreset(3);
        app.LoadFromFile(projB);
        Assert(app.S2pMap.ContainsKey(stageId) && app.StatusMessageSeverity != StatusSeverity.Warning,
            $"Cross-directory SaveAs lost large external S2P (status={app.StatusMessage})");
        Assert(Math.Abs(app.GetCachedEval().Summary.TotalGainDb - 17.5) < 0.1,
            $"Reopened large external S2P gain mismatch: {app.GetCachedEval().Summary.TotalGainDb}");
    }
    finally
    {
        try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
    }
});

Check("b2_inline_oip3_input_referred_does_not_double_shift_under_attenuation", app =>
{
    app.LoadPreset(3);
    app.InsertStageAt(StageKind.Attenuator, 0);
    app.Project.Stages[0].GainDb = -1.5;
    app.Project.Stages[0].Oip3Dbm = 45.0;
    app.AddOperatingState();
    app.SelectState(1);
    app.Project.States[1].StageGainDeltas[app.Project.Stages[0].Id] = -10.0; // gainShift = -10 -> effective StageOip3 = 35.0
    app.Notify();

    double effBefore = app.GetCachedEval().Stages[0].StageOip3Dbm!.Value;
    Assert(Math.Abs(effBefore - 35.0) < 1e-6, $"Expected effective StageOip3=35.0 under -10 dB shift, got {effBefore}");

    // Inline edit entering displayed 37.0 dBm must map nominal Oip3Dbm to 47.0 dBm (NOT 37.0 dBm!)
    app.SetStageOip3Inline(0, 37.0);
    Assert(Math.Abs(app.Project.Stages[0].Oip3Dbm!.Value - 47.0) < 1e-6,
        $"Nominal Oip3Dbm double-shifted: expected 47.0, got {app.Project.Stages[0].Oip3Dbm}");
    Assert(Math.Abs(app.GetCachedEval().Stages[0].StageOip3Dbm!.Value - 37.0) < 1e-6,
        $"Effective StageOip3Dbm mismatch: expected 37.0, got {app.GetCachedEval().Stages[0].StageOip3Dbm}");
});

Check("b2_follow_s2p_inline_gain_edit_clears_phantom_delta_on_toggle_off", app =>
{
    string s2pPath = Path.Combine(AppContext.BaseDirectory, $"_tmp_s2p_{Guid.NewGuid():N}.s2p");
    try
    {
        app.LoadPreset(3);
        app.Project.Config.FollowS2pInCascade = true;
        File.WriteAllText(s2pPath, "# MHz S DB R 50\n10000 -25 0 12 0 -45 0 -25 0\n", Encoding.UTF8);
        app.AttachS2p(0, s2pPath);
        string stId = app.Project.Stages[0].Id;

        app.SetStageGainInline(0, 14.0);
        Assert(Math.Abs(app.GetCachedEval().Stages[0].StageGainDb - 14.0) < 1e-6, "Inline gain edit under S2P should evaluate to 14 dB");

        app.ToggleFollowS2pInCascade();
        Assert(!app.Project.Config.FollowS2pInCascade, "FollowS2pInCascade should now be false");
        Assert(!app.Project.States[0].StageGainDeltas.ContainsKey(stId),
            "Turning off FollowS2pInCascade left phantom State-0 gain delta");
        Assert(Math.Abs(app.GetCachedEval().Stages[0].StageGainDb - app.Project.Stages[0].GainDb) < 1e-6,
            $"After disabling FollowS2pInCascade, gain jumped to {app.GetCachedEval().Stages[0].StageGainDb} dB (nominal {app.Project.Stages[0].GainDb} dB)");
    }
    finally
    {
        try { if (File.Exists(s2pPath)) File.Delete(s2pPath); } catch { }
    }
});

Check("b2_undo_preserves_custom_diagram_and_select_state_marks_dirty", app =>
{
    app.Project.CustomDiagram = CustomDiagramEngine.ImportFromChain(app.Project, app.GetCachedEval());
    app.SetStageNameInline(0, "Temp Name");
    app.Project.CustomDiagram.Nodes.Add(new DiagramNode { Id = "custom-keep", Title = "User Block", X = 40, Y = 40 });
    Assert(app.Undo(), "Undo must succeed");
    Assert(app.Project.CustomDiagram.Nodes.Any(n => n.Id == "custom-keep"),
        "Chain Undo wiped independent CustomDiagram edits");

    string tmpFile = Path.Combine(AppContext.BaseDirectory, $"_tmp_dirty_{Guid.NewGuid():N}.rfp.json");
    try
    {
        app.SaveToFile(tmpFile);
        Assert(!app.IsDirty, "SaveToFile should clear IsDirty");
        app.SelectState(1);
        Assert(app.IsDirty, "Switching ActiveState must mark IsDirty so saved state stays consistent");
    }
    finally
    {
        try { if (File.Exists(tmpFile)) File.Delete(tmpFile); } catch { }
    }
});

Check("b2_multi_mixer_edits_do_not_corrupt_selected_mixer_spur_state", app =>
{
    var mixers = app.Project.Stages.Select((s, i) => (s, i)).Where(x => x.s.Mixer != null).ToList();
    Assert(mixers.Count >= 2, "Default dual-conversion preset must have >= 2 mixers");
    app.SelectedMixerListIdx = 0;
    app.SyncSpurFromActiveMixer();
    double m0IfBefore = app.SpurIfCenterMhz;
    double m0LoDriveBefore = app.SpurLoDriveDbm;

    // Edit Mixer 2 while Mixer 1 is selected in FreqSpurView
    int m1StageIdx = mixers[1].i;
    double m1InFreq = app.GetCachedEval().Stages[m1StageIdx].FreqInMhz;
    Assert(app.SetMixerTargetIfMhz(m1StageIdx, 140.0, m1InFreq), "Mixer 2 target IF update must succeed");
    app.SetMixerLoDriveDbm(m1StageIdx, 17.0);

    Assert(Math.Abs(app.SpurIfCenterMhz - m0IfBefore) < 1e-6,
        $"Editing Mixer 2 overwrote Mixer 1 SpurIfCenterMhz: {m0IfBefore} -> {app.SpurIfCenterMhz}");
    Assert(Math.Abs(app.SpurLoDriveDbm - m0LoDriveBefore) < 1e-6,
        $"Editing Mixer 2 overwrote Mixer 1 SpurLoDriveDbm: {m0LoDriveBefore} -> {app.SpurLoDriveDbm}");
});

// Exercise real XAML and event handlers without showing any windows.
void CheckViews()
{
    RFPlanner.Core.Localization.AppLanguage.SetPreference(RFPlanner.Core.Localization.AppLanguagePreference.ZhHans, notify: false);
    var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
    foreach (var theme in new[] { "LightPrecisionPalette", "LightGlassTheme" })
        application.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"/RFPlanner;component/Theme/{theme}.xaml", UriKind.Relative)
        });

    Check("sweep_edit_preserves_other_endpoint", app =>
    {
        app.PinSweepStopDbm = -0.12345;
        var plots = new PlotsView(app);
        Assert(!app.IsDirty, "Opening plots marked project dirty");
        plots.PinStartBox.Text = "-71";
        Assert(app.IsDirty && app.PinSweepStartDbm == -71, "Sweep edit missing from save prompt");
        Assert(app.PinSweepStopDbm == -0.12345, "Unedited endpoint rounded");
    });

    Check("spur_view_preserves_overrides_and_tracks_order", app =>
    {
        app.SpurManualRangeOverride = true;
        app.SpurPreRejDb = 27.5;
        RoundTripSettings(app);
        var view = new FreqWorkbenchView(app);
        view.Refresh();
        Assert(!app.IsDirty && app.SpurPreRejDb == 27.5, "Refresh overwrote preselection");
        view.SpurOrderCombo.SelectedIndex = 2;
        Assert(app.IsDirty && app.SpurMaxOrder == 9, "Order edit missing from save prompt");
    });

    Check("renaming_stage_preserves_engineering_precision", app =>
    {
        app.LoadPreset(3);
        var original = app.Project.Stages[0];
        original.GainDb = 18.24;
        original.NfDb = 1.278;
        original.Oip3Dbm = 30.25;
        original.VswrIn = 1.237;
        original.GainTolDb = 0.125;
        var dialog = new StageEditorDialog(app, 0);
        dialog.NameBox.Text = "Renamed amplifier";
        Assert(dialog.TryApplyEdits(out bool changed) && changed, "Rename failed");
        var saved = app.Project.Stages[0];
        Assert(saved.GainDb == original.GainDb && saved.NfDb == original.NfDb
            && saved.Oip3Dbm == original.Oip3Dbm && saved.VswrIn == original.VswrIn
            && saved.GainTolDb == original.GainTolDb, $"Rename changed gain to {saved.GainDb} dB, NF to {saved.NfDb} dB");
        dialog.Close();
    });

    Check("editor_preview_uses_current_state_draft", app =>
    {
        app.LoadPreset(3);
        app.AddOperatingState();
        var original = app.GetCachedEval().Summary.TotalGainDb;
        var dialog = new StageEditorDialog(app, 0);
        var gain = dialog.StateDeltaGainBox;
        gain.Text = "-5";
        var row = (StackPanel)((Border)dialog.ImpactSidePanel.Children[0]).Child;
        var label = ((TextBlock)row.Children[^1]).Text;
        Assert(label.Contains($"{original - 5:0.00} dB"), $"Preview for -5 dB offset: {label}");
        Assert(app.Project.States[1].StageGainDeltas.Count == 0, "Preview mutated saved state");
        gain.Text = "invalid";
        Assert(!dialog.SaveBtn.IsEnabled && !dialog.TryApplyEdits(out _), "Invalid offset accepted");
        Assert(!dialog.DeleteStageButton.IsEnabled, "Last stage deletion enabled");
        gain.Text = "-5";
        Assert(dialog.TryApplyEdits(out bool changed) && changed, "Valid edit rejected");
        Assert(app.GetCachedEval().Summary.TotalGainDb == original - 5, "Saved gain differs from preview");
        Assert(app.Undo() && app.GetCachedEval().Summary.TotalGainDb == original, "Undo did not restore gain");
        dialog.Close();
    });

    Check("editor_replacement_validates_s2p_before_commit", app =>
    {
        string path = Path.Combine(Path.GetTempPath(), $"rfp-{Guid.NewGuid():N}.s2p");
        static string Sample(int db) => $"# MHz S DB R 50\n10000 -30 0 {db} 0 -50 0 -30 0\n";
        try
        {
            app.LoadPreset(3);
            app.Project.Config.FollowS2pInCascade = true;
            File.WriteAllText(path, Sample(12));
            app.AttachS2p(0, path);
            var dialog = new StageEditorDialog(app, 0);
            dialog.SetDraftS2pPath(path);
            File.WriteAllText(path, "invalid");
            Assert(!dialog.TryApplyEdits(out _) && !dialog.SaveBtn.IsEnabled, "Invalid replacement accepted");
            Assert(app.Project.Stages[0].S2pEmbeddedText == Sample(12), "Failed edit destroyed previous attachment");
            File.WriteAllText(path, Sample(24));
            dialog.SetDraftS2pPath(path);
            var row = (StackPanel)((Border)dialog.ImpactSidePanel.Children[0]).Child;
            Assert(((TextBlock)row.Children[^1]).Text.Contains($"{24:0.00} dB"), "S2P preview used old measurement");
            Assert(dialog.TryApplyEdits(out bool changed) && changed, "Rebinding the same path failed");
            Assert(app.Project.Stages[0].S2pEmbeddedText == Sample(24)
                && Math.Abs(app.GetCachedEval().Summary.TotalGainDb - 24) < 1e-6, "Attachment and evaluation differ");
            Assert(app.Undo() && Math.Abs(app.GetCachedEval().Summary.TotalGainDb - 12) < 1e-6, "Undo lost previous S2P");
            dialog.Close();
        }
        finally { File.Delete(path); }
    });

    Check("agc_view_keeps_bypassed_selection", app =>
    {
        app.AgcStageIdx = 14;
        app.ToggleBypassAt(14);
        app.ActiveChartMetric = ChartMetric.AgcSweep;
        var plots = new PlotsView(app);
        Assert(plots.InsightText.Text.Contains("S15 已旁路"), "Switched AGC target without warning");
        app.Undo();
        plots.Refresh();
        Assert(plots.InsightText.Text.Contains("扫描对象 S15"), "AGC did not resume after undo");
    });

    Check("editor_revalidates_after_filter_and_mixer_corrections", app =>
    {
        app.LoadPreset(3);
        app.InsertStageAt(StageKind.Filter, 0, FilterType.BandPass);
        var filter = new StageEditorDialog(app, 0);
        filter.FilterStartBox.Text = "1100";
        filter.FilterStopBox.Text = "1000";
        Assert(!filter.SaveBtn.IsEnabled, "Inverted filter band accepted");
        filter.FilterStopBox.Text = "1200";
        Assert(filter.SaveBtn.IsEnabled, "Corrected band rejected");
        filter.FilterStartBox.Text = "6G";
        filter.FilterStopBox.Text = "2G";
        Assert(!filter.SaveBtn.IsEnabled, "Unit-suffixed inverted filter band (6G..2G) accepted");
        filter.FilterStopBox.Text = "8G";
        Assert(filter.SaveBtn.IsEnabled, "Unit-suffixed valid filter band (6G..8G) rejected");
        filter.Close();
        app.InsertStageAt(StageKind.Mixer, 0);
        var mixer = new StageEditorDialog(app, 0);
        mixer.MixerLoBox.Text = "bad";
        Assert(!mixer.SaveBtn.IsEnabled, "Invalid LO accepted");
        mixer.MixerLoBox.Text = "12000";
        Assert(mixer.SaveBtn.IsEnabled, "Corrected LO rejected");
        mixer.Close();
    });

    Check("b2_editor_sfb_non_nominal_keeps_nominal_and_remaps_inactive_channels", app =>
    {
        app.LoadPreset(3);
        app.InsertStageAt(StageKind.SwitchFilterBank, 0);
        var sfbStage = app.Project.Stages[0];
        var bank = sfbStage.FilterBank!;
        Assert(bank.Channels.Count >= 3, "Default SFB should have >= 3 channels");
        bank.Channels[0].InsertionLossDb = 2.0;
        bank.Channels[1].InsertionLossDb = 4.5;
        bank.Channels[2].InsertionLossDb = 7.0;
        bank.ActiveChannel = 0;
        sfbStage.GainDb = -2.0;
        sfbStage.NfDb = 2.0;

        app.AddOperatingState(); // State 1
        app.AddOperatingState(); // State 2
        app.Project.States[1].StageChannelOverrides[sfbStage.Id] = 2; // points to ch2 (IL=7.0)
        app.Project.States[2].StageChannelOverrides[sfbStage.Id] = 1; // points to ch1 (IL=4.5)
        app.SelectState(1);

        var dlg = new StageEditorDialog(app, 0);
        // Delete channel 0 in UI (column 9 button on first row)
        var firstRowBorder = (Border)dlg.SfbChannelsPanel.Children[0];
        var firstRowGrid = (Grid)firstRowBorder.Child;
        var delBtn = firstRowGrid.Children.OfType<Button>().Last();
        delBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert(dlg.TryApplyEdits(out bool changed) && changed, "SFB edit apply failed");
        dlg.Close();

        // After deleting old ch0: old ch1 (IL=4.5) is now index 0, old ch2 (IL=7.0) is now index 1!
        Assert(app.Project.States[1].StageChannelOverrides[sfbStage.Id] == 1,
            $"Active State 1 override expected index 1, got {app.Project.States[1].StageChannelOverrides[sfbStage.Id]}");
        Assert(app.Project.States[2].StageChannelOverrides[sfbStage.Id] == 0,
            $"Inactive State 2 override was not remapped to index 0, got {app.Project.States[2].StageChannelOverrides[sfbStage.Id]}");
        // Nominal Stage GainDb must stay synced to State-0 resolved channel (NOT State 1's 7.0 dB!)
        Assert(Math.Abs(app.Project.Stages[0].GainDb - (-7.0)) > 0.5,
            $"Non-nominal SFB save overwrote nominal GainDb with State 1 loss: {app.Project.Stages[0].GainDb}");
    });

    Check("b2_editor_non_nominal_mixer_mode_switch_preserves_entered_lo", app =>
    {
        app.LoadPreset(3);
        app.InsertStageAt(StageKind.Mixer, 0);
        app.AddOperatingState();
        app.SelectState(1);

        var dlg = new StageEditorDialog(app, 0);
        dlg.MixerModeCombo.SelectedIndex = 1; // LowSideDown
        dlg.MixerLoBox.Text = "8500";
        Assert(dlg.TryApplyEdits(out bool changed) && changed, "Mixer mode + LO edit in non-nominal state failed");
        dlg.Close();

        string mixId = app.Project.Stages[0].Id;
        Assert(app.Project.States[1].StageLoOverrides.TryGetValue(mixId, out double st1Lo) && Math.Abs(st1Lo - 8500.0) < 1e-3,
            $"Non-nominal Mixer LO override expected 8500, got {(app.Project.States[1].StageLoOverrides.TryGetValue(mixId, out double v) ? v.ToString() : "missing")}");
    });

    Check("b2_spur_view_clears_override_when_restoring_chain_values", app =>
    {
        var view = new FreqWorkbenchView(app);
        view.Refresh();
        string origStartText = view.RfStartBox.Text;
        using var hwnd = new System.Windows.Interop.HwndSource(0, 0, 0, 0, 0, "t", IntPtr.Zero);
        view.RfStartBox.Text = "9123";
        view.RfStartBox.RaiseEvent(new System.Windows.Input.KeyEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice,
            hwnd,
            0,
            System.Windows.Input.Key.Enter) { RoutedEvent = UIElement.PreviewKeyDownEvent });
        Assert(app.SpurManualRangeOverride, "Custom RF start must set SpurManualRangeOverride");

        view.RfStartBox.Text = origStartText;
        view.RfStartBox.RaiseEvent(new System.Windows.Input.KeyEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice,
            hwnd,
            0,
            System.Windows.Input.Key.Enter) { RoutedEvent = UIElement.PreviewKeyDownEvent });
        Assert(!app.SpurManualRangeOverride, "Restoring original chain RF start must clear SpurManualRangeOverride");
    });

    Check("b2_phasenoise_decimal_precision_extreme_clamp_and_logpn_render", app =>
    {
        app.PnConfig.Profile[0].DbcHz = -85.5;
        app.PnConfig.IntStartHz = 10.0; // 0.01 kHz
        var view = new PhaseNoiseView(app);
        view.Refresh();

        Assert(view.Pn100Box.Text == "-85.5", $"Expected '-85.5', got '{view.Pn100Box.Text}'");
        Assert(view.IntStartBox.Text == "0.01", $"Expected '0.01' kHz for 10 Hz, got '{view.IntStartBox.Text}'");

        // Editing MultNBox must NOT round/corrupt Pn100Box
        view.MultNBox.Text = "2";
        Assert(Math.Abs(app.PnConfig.Profile[0].DbcHz - (-85.5)) < 1e-6,
            $"Editing MultN corrupted Pn100Box to {app.PnConfig.Profile[0].DbcHz}");

        // Extreme negative input must clamp to -220 dBc/Hz and render cleanly without hanging
        view.Pn100Box.Text = "-10000000";
        Assert(Math.Abs(app.PnConfig.Profile[0].DbcHz - (-220.0)) < 1e-6,
            $"Extreme phase noise not clamped: {app.PnConfig.Profile[0].DbcHz}");
        view.Refresh();
        view.PnChart.Measure(new Size(640, 320));
        view.PnChart.Arrange(new Rect(0, 0, 640, 320));
        var rtb = new RenderTargetBitmap(640, 320, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(view.PnChart);
    });

    Check("b2_montecarlo_view_marks_dirty_on_config_edit", app =>
    {
        string tmpFile = Path.Combine(AppContext.BaseDirectory, $"_tmp_mc_{Guid.NewGuid():N}.rfp.json");
        try
        {
            app.SaveToFile(tmpFile);
            var view = new MonteCarloView(app);
            Assert(!app.IsDirty, "Opening MonteCarloView must not mark dirty");
            view.McSeedBox.Text = "987654";
            Assert(app.IsDirty && app.McConfig.Seed == 987654UL, "Editing MC Seed must mark IsDirty");
            app.SaveToFile(tmpFile);
            view.BtnUnif.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(app.IsDirty && app.McConfig.Distribution == McDistribution.Uniform, "Switching MC distribution must mark IsDirty");
        }
        finally
        {
            try { if (File.Exists(tmpFile)) File.Delete(tmpFile); } catch { }
        }
    });

    Check("b2_library_s2p_chip_clears_only_with_s2p_scope", _ =>
    {
        string prefsPath = Path.Combine(AppContext.BaseDirectory, $"_tmp_libp_{Guid.NewGuid():N}.json");
        try
        {
            var lib = ComponentLibrary.BuiltinBroadbandCatalog();
            var libApp = new AppController(lib, UserPreferences.LoadOrDefault(prefsPath));
            var view = new LibraryToolsView(libApp);
            view.Refresh();
            int fullCount = lib.Entries.Count;
            Assert(fullCount > 0, "Builtin catalog must be non-empty");

            // Click "含 S2P" option inside AssetFilterPopup
            var popupPanel = ((Border)view.AssetFilterPopup.Child).Child as StackPanel;
            var s2pOpt = popupPanel!.Children.OfType<Button>().First(b => (b.Content?.ToString() ?? "").Contains("S2P"));
            s2pOpt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            // ActiveChipsPanel must show "含 S2P ×" chip; clicking it must clear BOTH AssetFilter and OnlyWithS2pScope
            var chipBtn = view.ActiveChipsPanel.Children.OfType<Button>().FirstOrDefault(b => (b.Content?.ToString() ?? "").Contains("S2P"));
            Assert(chipBtn != null, "Expected '含 S2P' active chip");
            chipBtn!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(!view.ActiveChipsPanel.Children.OfType<Button>().Any(b => (b.Content?.ToString() ?? "").Contains("S2P")),
                "Clearing '含 S2P' chip must remove chip and reset OnlyWithS2pScope");
            Assert(view.LibraryTable.ItemCount == fullCount,
                $"Clearing '含 S2P' chip left OnlyWithS2pScope active: expected {fullCount} rows, got {view.LibraryTable.ItemCount}");
        }
        finally
        {
            try { if (File.Exists(prefsPath)) File.Delete(prefsPath); } catch { }
        }
    });

    Check("b4_spur_matrix_and_virtual_table_theme_switch_invalidates_cache", _ =>
    {
        try
        {
            ThemeManager.Apply(AppThemeMode.Light, persist: false);
            var table = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            var mat = new SpurMatrixControl();
            mat.Bind(table, 5, -30.0, 13.0, editBaseline: true, forceRefresh: false);
            var cell21 = mat.Children.OfType<Border>()
                .First(b => Grid.GetRow(b) == 3 && Grid.GetColumn(b) == 2);
            var lightBg = ((SolidColorBrush)cell21.Background).Color;

            ThemeManager.Apply(AppThemeMode.Dark, persist: false);
            // Re-binding the exact same mixer table in Dark mode must NOT hit a stale Light signature cache!
            mat.Bind(table, 5, -30.0, 13.0, editBaseline: true, forceRefresh: false);
            var darkBg = ((SolidColorBrush)cell21.Background).Color;
            Assert(lightBg != darkBg, $"SpurMatrixControl retained stale Light background {lightBg} after Dark theme switch");

            // FastVirtualTable must invalidate cached FormattedText brushes when theme changes while off-screen
            var vt = new FastVirtualTable();
            vt.ConfigureColumns(new[]
            {
                new FastTableColumn { HeaderText = "Col1", Width = new GridLength(120) },
                new FastTableColumn { HeaderText = "Col2", Width = new GridLength(80) }
            });
            vt.SetItems(new IFastTableRow[] { new DummyTableRow("Item", "+10.0") });
            vt.Measure(new Size(300, 120));
            vt.Arrange(new Rect(0, 0, 300, 120));
            var rtb1 = new RenderTargetBitmap(300, 120, 96, 96, PixelFormats.Pbgra32);
            rtb1.Render(vt);

            ThemeManager.Apply(AppThemeMode.Light, persist: false);
            vt.Measure(new Size(300, 120));
            vt.Arrange(new Rect(0, 0, 300, 120));
            var rtb2 = new RenderTargetBitmap(300, 120, 96, 96, PixelFormats.Pbgra32);
            rtb2.Render(vt);
        }
        finally
        {
            ThemeManager.Apply(AppThemeMode.Light, persist: false);
        }
    });

    Check("b4_chart_callout_context_isolation_and_print_white_export", app =>
    {
        try
        {
            var plots = new PlotsView(app);
            plots.Refresh();
            Assert(plots.ChartCanvas.CalloutContextKey == ChartMetric.CascadeCurves.ToString(),
                $"Expected CalloutContextKey 'CascadeCurves', got '{plots.ChartCanvas.CalloutContextKey}'");

            plots.ChartCanvas.ImportPinnedCallouts(new[]
            {
                new PinnedCalloutRecord
                {
                    ChartKey = "plots",
                    ChartMode = "Line",
                    ContextKey = "CascadeCurves",
                    HasDataCoords = true,
                    DataX = 2.0,
                    DataY = 10.0,
                    Lines = [new PinnedCalloutLine { Text = "CascadePin", ColorHex = "#FF38BDF8" }]
                },
                new PinnedCalloutRecord
                {
                    ChartKey = "plots",
                    ChartMode = "Line",
                    ContextKey = "PinSweep",
                    HasDataCoords = true,
                    DataX = -30.0,
                    DataY = -10.0,
                    Lines = [new PinnedCalloutLine { Text = "PinSweepPin", ColorHex = "#FFFBBF24" }]
                }
            });
            var exported = plots.ChartCanvas.ExportPinnedCallouts("plots");
            Assert(exported.Count == 2 && exported.Any(c => c.ContextKey == "CascadeCurves") && exported.Any(c => c.ContextKey == "PinSweep"),
                "ExportPinnedCallouts must preserve context-isolated callouts across sub-metrics");

            app.ActiveChartMetric = ChartMetric.PinSweep;
            plots.Refresh();
            Assert(plots.ChartCanvas.CalloutContextKey == ChartMetric.PinSweep.ToString(),
                $"Expected CalloutContextKey 'PinSweep', got '{plots.ChartCanvas.CalloutContextKey}'");

            // Print-White guarantee even while UI is in Dark mode
            ThemeManager.Apply(AppThemeMode.Dark, persist: false);
            plots.Refresh();
            var bmp = plots.ChartCanvas.RenderToBitmap(480, 260, 1.0);
            var px = new byte[4];
            bmp.CopyPixels(new Int32Rect(4, 4, 1, 1), px, 4, 0);
            Assert(px[2] > 245 && px[1] > 245 && px[0] > 245,
                $"Dark-mode RenderToBitmap did not produce Print-White background (RGB={px[2]},{px[1]},{px[0]})");
        }
        finally
        {
            ThemeManager.Apply(AppThemeMode.Light, persist: false);
        }
    });

    Check("b4_custom_diagram_flipped_symbols_render_cleanly", _ =>
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 640, 420));
            int col = 0, row = 0;
            foreach (DiagramSymbolKind kind in Enum.GetValues<DiagramSymbolKind>())
            {
                double cx = 44 + col * 92;
                double cy = 36 + row * 64;
                CustomDiagramSymbols.DrawSymbol(dc, kind, cx, cy, 1.0, scale: 1.0, flipH: true);
                col++;
                if (col >= 6) { col = 0; row++; }
            }
        }
        var rtb = new RenderTargetBitmap(640, 420, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        Assert(rtb.PixelWidth == 640 && rtb.PixelHeight == 420, "Flipped symbol render failed");
    });

    Check("b4_cascade_s2p_badge_loaded_only_and_numeric_sorting", app =>
    {
        app.LoadPreset(3);
        app.InsertStageAt(StageKind.Amplifier, 0);
        app.InsertStageAt(StageKind.Amplifier, 1);
        app.Project.Stages[0].GainDb = 2.0;
        app.Project.Stages[1].GainDb = 10.0;
        app.Project.Stages[0].S2pPath = "missing_nonexistent_file.s2p";
        app.S2pMap.Clear();
        app.MarkChanged();

        var view = new CascadeView(app);
        view.Refresh();
        var rows = view.GridPanoramic.ItemsSource.Cast<CascadeView.CascadeRowVm>().ToList();
        Assert(!rows[0].NameAndPart.Contains("[S2P]"),
            $"Unloaded/missing S2pPath must NOT display [S2P] badge: '{rows[0].NameAndPart}'");

        // Embedded-only S2P (S2pPath empty, loaded in S2pMap) MUST show [S2P]
        app.Project.Stages[0].S2pPath = "";
        var sampleS2p = Touchstone2Port.Parse("emb.s2p", "# MHz S DB R 50\n1000 -20 0 2 0 -40 0 -20 0\n20000 -20 0 2 0 -40 0 -20 0\n");
        app.S2pMap[app.Project.Stages[0].Id] = sampleS2p;
        app.MarkChanged();
        view.Refresh();
        Assert(rows[0].NameAndPart.Contains("[S2P]"),
            $"Loaded embedded S2P must display [S2P] badge: '{rows[0].NameAndPart}'");

        // Verify numeric sort backing values (+2.0 < +10.0 numerically even though "+10.0" < "+2.0" lexicographically)
        Assert(string.CompareOrdinal(rows[1].Gain, rows[0].Gain) < 0,
            $"Sanity check: string '{rows[1].Gain}' should sort before '{rows[0].Gain}' alphabetically");
        Assert(rows[0].SortGain < rows[1].SortGain,
            $"Numeric SortGain failed: {rows[0].SortGain} vs {rows[1].SortGain}");
        Assert(view.ColPanGain.SortMemberPath == "SortGain",
            $"Expected ColPanGain.SortMemberPath == 'SortGain', got '{view.ColPanGain.SortMemberPath}'");
    });

    Check("b4_cascade_kpi_backoff_matches_engine_thresholds", app =>
    {
        Assert(AppController.MarginBrushKey(0.0) == "DangerTextBrush", "0.0 dB backoff must be Danger");
        Assert(AppController.MarginBrushKey(0.5) == "WarningTextBrush", "0.5 dB backoff must be Warning");
        Assert(AppController.MarginBrushKey(5.0) == "SuccessTextBrush", "5.0 dB backoff must be Success");

        app.LoadPreset(3);
        app.Project.Stages.Clear();
        app.Project.Stages.Add(new Stage
        {
            Id = "amp-bo",
            Name = "TestAmp",
            Kind = StageKind.Amplifier,
            GainDb = 10.0,
            NfDb = 2.0,
            Op1dbDbm = 0.5,
            Oip3Dbm = 15.0
        });
        app.Project.Config.EnableCompressionPropagation = false;
        app.Project.Config.InputPowerDbm = -10.0; // Pout = 0.0 dBm => Backoff = +0.5 dB (NearCompression, NOT Overload)
        app.MarkChanged();

        var view = new CascadeView(app);
        view.Refresh();
        string allKpiText = string.Join(" | ", FindTextBlocks(view.TopKpiRibbon).Select(t => t.Text));
        Assert(allKpiText.Contains("临近") && !allKpiText.Contains("过载"),
            $"At +0.5 dB backoff KPI ribbon should say '临近' (not '过载'), got: {allKpiText}");

        app.Project.Config.InputPowerDbm = -14.5; // Pout = -4.5 dBm => Backoff = +5.0 dB (Normal)
        app.MarkChanged();
        view.Refresh();
        allKpiText = string.Join(" | ", FindTextBlocks(view.TopKpiRibbon).Select(t => t.Text));
        Assert(allKpiText.Contains("充足") && !allKpiText.Contains("临近"),
            $"At +5.0 dB backoff KPI ribbon should say '充足' (not '临近'), got: {allKpiText}");
    });

    Check("b4_spur_table_editor_preserves_ref_powers_across_cell_commit", _ =>
    {
        var initial = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
        var dlg = new SpurTableEditorDialog("Mix1", initial, 7);
        dlg.RefRfBox.Text = "-12.5";
        dlg.RefLoBox.Text = "15.25";
        // Editing a matrix cell triggers SyncControlsFromDraft() — must NOT wipe RefRfBox / RefLoBox!
        dlg.SpurMatrix.EditAndCommitCell(2, 1, "-58.5");
        Assert(Math.Abs(dlg.ResultTable.RefRfPinDbm - (-12.5)) < 1e-6 && dlg.RefRfBox.Text == "-12.5",
            $"RefRfPinDbm was overwritten after cell commit: draft={dlg.ResultTable.RefRfPinDbm}, box='{dlg.RefRfBox.Text}'");
        Assert(Math.Abs(dlg.ResultTable.RefLoDriveDbm - 15.25) < 1e-6 && dlg.RefLoBox.Text == "15.25",
            $"RefLoDriveDbm was overwritten after cell commit: draft={dlg.ResultTable.RefLoDriveDbm}, box='{dlg.RefLoBox.Text}'");
        Assert(Math.Abs(dlg.ResultTable.GetBaseDbc(2, 1) - (-58.5)) < 1e-6,
            $"Committed cell (2,1) expected -58.5, got {dlg.ResultTable.GetBaseDbc(2, 1)}");
        dlg.Close();
    });

    Check("ux02_definition_preview_undo_state_and_report", app =>
    {
        app.LoadPreset(AppController.RequirementsPreset);
        app.InsertStageAt(StageKind.Mixer, 0);
        var dialog = new SystemSettingsDialog(app, SystemSettingsDialog.RequirementsTab);
        var defaults = app.Project.Config;
        Assert(defaults.WorkFrequencyStartMhz == 2000 && defaults.WorkFrequencyStopMhz == 18000 &&
            defaults.MinTemperatureC == -40 && defaults.MaxTemperatureC == 70 &&
            defaults.MinInputPowerDbm == -80 && defaults.MaxInputPowerDbm == -50 &&
            defaults.TypicalInputPowerDbm == -65 && defaults.Direction == ChainDirection.Receive &&
            dialog.ReferenceImpedanceOhmBox.SelectedIndex == 0, "Wrong initial RF conditions");
        var content = (FrameworkElement)dialog.Content;
        foreach (int width in new[] { 620, 720, 960 })
        {
            content.Measure(new Size(width, 610));
            content.Arrange(new Rect(0, 0, width, 610));
            content.UpdateLayout();
            var field = dialog.BandwidthMhzBox;
            foreach (var combo in new[] { dialog.DirectionBox, dialog.ReferenceImpedanceOhmBox })
                Assert(combo.ActualWidth > 0 && Math.Abs(combo.ActualWidth - field.ActualWidth) <= 1 &&
                    combo.ActualHeight == field.ActualHeight &&
                    Math.Abs(combo.TranslatePoint(new Point(), content).X - field.TranslatePoint(new Point(), content).X) <= 1,
                    $"{combo.Name} at {width}: {combo.RenderSize} vs {field.RenderSize}");
        }
        dialog.TypicalInputPowerDbmBox.Text = "-40";
        Assert(!dialog.ApplyBtn.IsEnabled, "Out-of-range typical power accepted");
        dialog.TypicalInputPowerDbmBox.Text = "-61.5";
        dialog.WorkFrequencyStartMhzBox.Text = "2G";
        dialog.WorkFrequencyStopMhzBox.Text = "1G";
        Assert(!dialog.ApplyBtn.IsEnabled, "Reversed band must block apply");
        dialog.WorkFrequencyStopMhzBox.Text = "18G";
        dialog.BandwidthMhzBox.Text = "200M";
        dialog.MinInputPowerDbmBox.Text = "-90";
        dialog.MaxInputPowerDbmBox.Text = "-20";
        dialog.MinTemperatureCBox.Text = "-40";
        dialog.MaxTemperatureCBox.Text = "85";
        dialog.ReferenceImpedanceOhmBox.SelectedIndex = 1;
        Assert(dialog.ApplyBtn.IsEnabled && app.Project.Config.BandwidthMhz == 1000, "Draft leaked into project");
        dialog.ApplyBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        dialog.Close();
        Assert(app.Project.Config.BandwidthMhz == 200 && app.Undo(), "Apply and undo");
        Assert(app.Project.Config.BandwidthMhz == 1000 && app.Project.Config.TypicalInputPowerDbm == -65, "Incomplete undo");
        Assert(app.Redo(), "Redo failed");
        app.AddOperatingState();
        app.SelectState(1);
        app.Project.States[1].BandwidthMhz = 100;
        app.MarkChanged();
        RoundTripSettings(app);
        var cfg = app.Project.Config;
        Assert(cfg.WorkFrequencyStartMhz == 2000 && cfg.WorkFrequencyStopMhz == 18000 &&
            cfg.CenterFreqMhz == 10000 && cfg.BandwidthMhz == 200 && cfg.PlotImpedanceOhm() == 75 &&
            cfg.TypicalInputPowerDbm == -61.5,
            "Definition must persist independently of working point");
        Assert(app.GetCachedEval().Summary.EffectiveBandwidthMhz == 100, "Lost state override");
        Assert(cfg.OperatingPointWarning(19000, -95, 400).Contains("温度"), "Missed range warning");
        var snapshot = RFPlanner.Core.Export.EngineeringReportSnapshot.Build(app.Project, app.GetCachedEval(), includeHeavyAnalytics: false);
        Assert(snapshot.BandSweepSummary?.Contains("步长 400 MHz") == true &&
            snapshot.BandSweepSummary.Contains("/41") && snapshot.BandSweepSummary.Contains("最低增益"),
            "Expected full work-band sampling summary");
    });

    Check("b4_system_settings_and_library_editor_preserve_decimal_precision", app =>
    {
        app.Project.Config.RequiredSnrDb = 10.25;
        app.Project.Config.TargetMaxNfDb = 6.25;
        app.Project.Config.TargetMaxVswr = 1.375;

        var sysDlg = new SystemSettingsDialog(app);
        Assert(sysDlg.SnrBox.Text == "10.25", $"Expected SnrBox '10.25', got '{sysDlg.SnrBox.Text}'");
        Assert(sysDlg.TargetNfBox.Text == "6.25", $"Expected TargetNfBox '6.25', got '{sysDlg.TargetNfBox.Text}'");
        Assert(sysDlg.TargetVswrBox.Text == "1.375", $"Expected TargetVswrBox '1.375', got '{sysDlg.TargetVswrBox.Text}'");
        sysDlg.ProjectNameBox.Text = "PrecisionCheck";
        sysDlg.MirrorInterfererBox.Text = "-30";
        sysDlg.MirrorWantedBox.Text = "-80";
        sysDlg.MirrorAllowedBox.Text = "-60";
        sysDlg.MirrorIntrinsicBox.Text = "0";
        sysDlg.ApplyBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        sysDlg.Close();
        var imageConfig = app.Project.Config.Clone();
        Assert(imageConfig.RequiredImageFilterRejectionDb() == 110, "Expected 110 dB image rejection");
        imageConfig.TargetMaxSpurDbc = -90;
        Assert(imageConfig.RequiredImageFilterRejectionDb() == 110, "Spur limit changed image rejection");
        imageConfig.MirrorInterfererDbm = -20;
        Assert(imageConfig.RequiredImageFilterRejectionDb() == 120, "Image level sensitivity");
        imageConfig.MirrorIntrinsicRejectionDb = 15;
        Assert(imageConfig.RequiredImageFilterRejectionDb() == 105, "Intrinsic rejection credit");
        imageConfig.MirrorAllowedDbc = null;
        Assert(imageConfig.RequiredImageFilterRejectionDb() == null, "Incomplete image budget");

        Assert(Math.Abs(app.Project.Config.RequiredSnrDb - 10.25) < 1e-9
            && Math.Abs(app.Project.Config.TargetMaxNfDb!.Value - 6.25) < 1e-9
            && Math.Abs(app.Project.Config.TargetMaxVswr!.Value - 1.375) < 1e-9,
            "SystemSettingsDialog rounded decimals on save");

        var entry = new LibraryEntry
        {
            Id = "lib-prec-1",
            Vendor = "TestVendor",
            FreqRange = "2–18 GHz",
            Stage = new Stage
            {
                Id = "lib-prec-1",
                Name = "PrecAmp",
                PartNumber = "PA-1278",
                Kind = StageKind.Amplifier,
                GainDb = 18.245,
                NfDb = 1.278,
                Oip3Dbm = 30.25,
                MaxPinDbm = 12.25,
                DcVoltageV = 3.35,
                DcCurrentMa = 105.75
            }
        };
        var libDlg = new LibraryEntryEditorDialog(entry);
        Assert(libDlg.GainBox.Text == "18.245", $"Expected GainBox '18.245', got '{libDlg.GainBox.Text}'");
        Assert(libDlg.NfBox.Text == "1.278", $"Expected NfBox '1.278', got '{libDlg.NfBox.Text}'");
        Assert(libDlg.MaxPinBox.Text == "12.25", $"Expected MaxPinBox '12.25', got '{libDlg.MaxPinBox.Text}'");
        Assert(libDlg.DcCurrBox.Text == "105.75", $"Expected DcCurrBox '105.75', got '{libDlg.DcCurrBox.Text}'");
        libDlg.Close();
    });

    Check("b4_mainwindow_sidebar_collapse_recent_files_and_precision", _ =>
    {
        string prefsPath = Path.Combine(AppContext.BaseDirectory, $"_tmp_mw_prefs_{Guid.NewGuid():N}.json");
        try
        {
            var prefs = UserPreferences.LoadOrDefault(prefsPath);
            prefs.SidebarCollapsed = true;
            prefs.RecordRecentFile(Path.Combine(AppContext.BaseDirectory, "projects", "rx_band_test.rfp.json"));
            prefs.Save();

            var reloaded = UserPreferences.LoadOrDefault(prefsPath);
            var mwApp = new AppController(new ComponentLibrary(), reloaded);
            mwApp.Project.Config.CenterFreqMhz = 10000.25;
            mwApp.Project.Config.InputPowerDbm = -55.25;
            var win = new MainWindow(mwApp);
            Assert(mwApp.SidebarCollapsed, "Saved SidebarCollapsed=true should be restored");

            win.PopulateRecentFilesMenu();
            var recentItems = win.MiRecentFiles.Items.OfType<MenuItem>().ToList();
            Assert(recentItems.Count >= 2, $"Expected recent file item + clear item, got {recentItems.Count}");
            string firstHeader = recentItems[0].Header?.ToString() ?? "";
            Assert(firstHeader.Contains("rx__band__test.rfp.json", StringComparison.Ordinal),
                $"RecentFiles MenuItem must escape underscores for WPF mnemonics, got '{firstHeader}'");

            // Expand sidebar and verify lossless precision display in sidebar condition boxes
            mwApp.SidebarCollapsed = false;
            mwApp.Notify();
            Assert(win.SideFreqBox.Text == "10000.25", $"Expected SideFreqBox '10000.25', got '{win.SideFreqBox.Text}'");
            Assert(win.SidePinBox.Text == "-55.25", $"Expected SidePinBox '-55.25', got '{win.SidePinBox.Text}'");
            mwApp.LoadPreset(AppController.RequirementsPreset);
            Assert(mwApp.Project.Stages.Count == 0 && mwApp.ActiveNav == NavSection.FreqPlan, "Expected empty frequency plan");
            Assert(win.TopSpecText.Text == "未计算" && win.ArchitectureButton.Content.ToString() == "待添加器件", "Empty chain showed a verdict");
            RoundTripSettings(mwApp);
            Assert(mwApp.Project.Stages.Count == 0, "Empty chain gained a stage on reload");
            mwApp.InsertStageAt(StageKind.Mixer, 0);
            Assert(mwApp.GetCachedEval().Stages.Single().PinDbm == -50, "Unexpected pre-mixer gain");
            Assert(mwApp.Undo() && mwApp.Project.Stages.Count == 0, "Undo must restore empty chain");
            Assert(win.SideOutFreqBox.IsReadOnly && !win.SideBwBox.IsReadOnly, "Unexpected sidebar editability");
            win.SideBwBox.Text = "200M";
            win.FinishSideEdit(win.SideBwBox);
            Assert(mwApp.Project.Config.BandwidthMhz == 200, "Bandwidth edit failed");
            mwApp.Project.Config.TypicalInputPowerDbm = -61.5;
            var power = win.BuildSidePresetMenu(win.SidePinMenu);
            ((MenuItem)power.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert(mwApp.Project.Config.InputPowerDbm == -61.5, "Typical level ignored");
            var temp = win.BuildSidePresetMenu(win.SideTempCMenu);
            ((MenuItem)temp.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert(mwApp.Project.Config.TemperatureK == 343.15, "High temperature preset ignored");
            mwApp.InsertStageAt(StageKind.Mixer, 0);
            Assert(!win.SideOutFreqBox.IsReadOnly, "Output edit disabled with mixer");
            win.SideOutFreqBox.Text = "400M";
            win.FinishSideEdit(win.SideOutFreqBox);
            Assert(mwApp.GetCachedEval().Summary.FinalFreqMhz == 400 && mwApp.Project.Stages[0].Mixer!.LoFreqMhz == 10400,
                "Output target did not solve the LO");
            win.SideOutFreqBox.Text = "70";
            win.FinishSideEdit(win.SideOutFreqBox);
            Assert(win.SideOutFreqBox.Text == "400" && mwApp.GetCachedEval().Summary.FinalFreqMhz == 400,
                "Invalid output target changed the plan");
            mwApp.IsDirty = false; // Discard the test-only edits before closing the headless window.
            win.Close();
        }
        finally
        {
            try { if (File.Exists(prefsPath)) File.Delete(prefsPath); } catch { }
        }
    });

    RFPlanner.App.Tests.Batch5DesktopAuditTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch6DesktopMechanismTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch7DesktopAuditTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch8DesktopAuditTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch9To11DesktopAuditTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch12To14DesktopAuditTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch15To17DesktopAuditTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Cycle3HeadlessUiStressTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch18To21DesktopCycle3Tests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch22To24DesktopCycle4Tests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch25To27DesktopCycle5Tests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch28To31DesktopCycle6Tests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch32To34DesktopCycle7Tests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch45FinalSweepDesktopTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.Batch47To49UiAuditDesktopTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.UnifiedFreqWorkbenchDesktopTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.V110DesktopTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.V120BlockerLibraryDesktopTests.RunAll(Check, Assert, FindTextBlocks);
    RFPlanner.App.Tests.V121EngineeringDesktopTests.RunAll(Check, Assert);
    RFPlanner.App.Tests.V122DesktopEnhancementsTests.RunAll(Check, Assert);
    RFPlanner.App.Tests.ImpedanceMatchDesktopTests.RunAll(Check, Assert);
    RFPlanner.App.Tests.V130DesktopTests.RunAll(Check, Assert);
    RFPlanner.App.Tests.LocalizationDesktopTests.RunAll(Check, Assert);

    application.Shutdown();
}

static IEnumerable<TextBlock> FindTextBlocks(DependencyObject root)
{
    if (root is TextBlock tb) yield return tb;
    if (root is ContentControl cc && cc.Content is DependencyObject childObj)
    {
        foreach (var t in FindTextBlocks(childObj)) yield return t;
    }
    else if (root is Decorator dec && dec.Child != null)
    {
        foreach (var t in FindTextBlocks(dec.Child)) yield return t;
    }
    else if (root is Panel panel)
    {
        foreach (UIElement child in panel.Children)
            foreach (var t in FindTextBlocks(child)) yield return t;
    }
}

var uiThread = new Thread(() =>
{
    try { CheckViews(); }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"[FAIL] WPF initialization: {ex}");
    }
});
uiThread.SetApartmentState(ApartmentState.STA);
uiThread.Start();
uiThread.Join();
return failures == 0 ? 0 : 1;

sealed class DummyTableRow(params string[] cells) : IFastTableRow
{
    public string GetCellText(int columnIndex) => columnIndex >= 0 && columnIndex < cells.Length ? cells[columnIndex] : "";
}
