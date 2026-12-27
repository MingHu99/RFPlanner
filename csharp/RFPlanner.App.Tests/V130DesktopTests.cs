using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Tests;

internal static class V130DesktopTests
{
    public static void RunAll(Action<string, Action<AppController>> check, Action<bool, string> assert)
    {
        check("v130_verification_center_all_3_tabs_bilingual_and_corner_jump", app =>
        {
            var prevPref = AppLanguage.Preference;
            try
            {
                app.LoadPreset(0);
                var view = new VerificationCenterView(app);
                view.Measure(new Size(1200, 760));
                view.Arrange(new Rect(0, 0, 1200, 760));

                // Tab 0: Compliance Matrix Heatmap & Jump to Worst Corner
                app.VerifyCenterSubTab = 0;
                view.Refresh();
                var heatmapHost = (StackPanel)view.FindName("HeatmapHost")!;
                assert(heatmapHost.Children.Count > 0, "Compliance heatmap must render grid");

                // Test Corner Jump switches to Cascade and applies corner temp/freq
                app.JumpToComplianceCorner(0, 85.0, 12000.0);
                assert(app.ActiveNav == NavSection.Cascade, "Corner jump must navigate to CascadeView");
                assert(Math.Abs((app.Project.Config.TemperatureK - 273.15) - 85.0) < 0.1 && Math.Abs(app.Project.Config.CenterFreqMhz - 12000.0) < 0.1,
                    "Corner jump must apply target temperature and frequency");

                // Tab 1: Trade Study & Baseline Diff
                app.PinBaseline("Test Base");
                app.CloneCurrentAsVariant("Alt Arch B");
                assert(app.Project.Variants != null && app.Project.Variants.Count == 2, "CloneCurrentAsVariant must create 2nd variant");
                app.VerifyCenterSubTab = 1;
                view.Refresh();
                var tradeHost = (StackPanel)view.FindName("TradeTableHost")!;
                assert(tradeHost.Children.Count > 0, "Trade study table must render");

                // Switch back to Variant A and delete Variant B cleanly
                assert(app.SwitchVariant("var-a"), "Must switch back to var-a");
                assert(app.DeleteVariant(app.Project.Variants![1].Id) && app.Project.Variants.Count == 1, "Must delete 2nd variant");

                // Tab 2: Inverse Budget & 2D Feasible Region
                app.VerifyCenterSubTab = 2;
                view.Refresh();
                var invLimits = (StackPanel)view.FindName("InvLimitsHost")!;
                var segBudget = (StackPanel)view.FindName("SegmentBudgetHost")!;
                assert(invLimits.Children.Count >= 4 && segBudget.Children.Count > 0, "Inverse budget limits and segment allocation must render");

                // English mode zero CJK leak check on VerificationCenterView
                AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);
                app.VerifyCenterSubTab = 0;
                view.Refresh();
                string passBadge = ((TextBlock)view.FindName("CompPassBadgeText")!).Text;
                assert(!passBadge.Any(ch => ch >= 0x4E00 && ch <= 0x9FFF), $"English Compliance badge leaked CJK: {passBadge}");
            }
            finally
            {
                AppLanguage.SetPreference(prevPref, notify: false);
            }
        });

        check("v130_stage_editor_and_system_settings_v130_persistence_and_cascade_baseline", app =>
        {
            app.LoadPreset(0);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;

            // 1. StageEditorDialog V1.3.0 temp drift preset, multi-freq table & provenance persistence
            var ed = new StageEditorDialog(app, 6);
            typeof(StageEditorDialog).GetMethod("TdPresetLna_Click", flags)!.Invoke(ed, [ed, new RoutedEventArgs()]);
            ((ComboBox)ed.FindName("V130ProvenanceCombo")!).SelectedIndex = 2; // Datasheet
            ((TextBox)ed.FindName("FreqParamTableBox")!).Text = "2000, 21.0, 1.5, 30, 18\n18000, 18.0, 2.2, 28, 16";
            var draft = (Stage)typeof(StageEditorDialog).GetMethod("BuildDraftStage", flags)!.Invoke(ed, null)!;
            assert(draft.DataProvenance == StageDataProvenance.Datasheet, "StageEditor must persist DataProvenance");
            assert(draft.TempDrift != null && draft.TempDrift.HasAnyDrift, "StageEditor must persist LNA TempDrift preset");
            assert(draft.FreqParamTable != null && draft.FreqParamTable.Count == 2, "StageEditor must persist 2-row FreqParamTable");

            // 2. SystemSettingsDialog V1.3.0 GainMax, Flatness & BandSpecRules persistence
            var ss = new SystemSettingsDialog(app, 0);
            ((TextBox)ss.FindName("TargetGainMaxBox")!).Text = "42";
            ((TextBox)ss.FindName("TargetFlatnessBox")!).Text = "2.5";
            typeof(SystemSettingsDialog).GetMethod("AddBandRule_Click", flags)!.Invoke(ss, [ss, new RoutedEventArgs()]);
            bool ok = (bool)typeof(SystemSettingsDialog).GetMethod("CommitChanges", flags)!.Invoke(ss, null)!;
            assert(ok, "SystemSettingsDialog CommitChanges must succeed");
            assert(app.Project.Config.TargetMaxGainDb == 42.0 && app.Project.Config.TargetMaxGainFlatnessDb == 2.5,
                "SystemSettingsDialog must persist TargetMaxGainDb & TargetMaxGainFlatnessDb");
            assert(app.Project.Config.BandSpecRules != null && app.Project.Config.BandSpecRules.Count == 1,
                "SystemSettingsDialog must persist added BandSpecRule");

            // 3. CascadeView live Baseline Diff Pill
            var cv = new CascadeView(app);
            var pill = (Border)cv.FindName("BaselineDiffPill")!;
            assert(pill.Visibility == Visibility.Collapsed, "Baseline pill must be hidden before pinning");
            app.PinBaseline();
            cv.Refresh();
            assert(pill.Visibility == Visibility.Visible, "Baseline pill must be visible after pinning");
            app.ClearBaseline();
            cv.Refresh();
            assert(pill.Visibility == Visibility.Collapsed, "Baseline pill must collapse after clearing");
        });
    }
}
