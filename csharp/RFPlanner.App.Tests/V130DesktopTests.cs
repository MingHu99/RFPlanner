using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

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

        check("v130_bug2_trade_study_isolates_per_variant_s2p_for_shared_stage_id", app =>
        {
            string s2p10 = "# GHz S DB R 50\n2.0 -20 0 10.0 0 -40 0 -20 0\n12.0 -20 0 10.0 0 -40 0 -20 0\n";
            string s2p20 = "# GHz S DB R 50\n2.0 -20 0 20.0 0 -40 0 -20 0\n12.0 -20 0 20.0 0 -40 0 -20 0\n";

            app.LoadPreset(3); // Single-stage amplifier chain
            app.Project.Config.CenterFreqMhz = 6000.0;
            app.Project.Config.FollowS2pInCascade = true;
            var stA = app.Project.Stages[0];
            string sharedId = stA.Id;
            stA.GainDb = 5.0; // scalar differs from both S2Ps so S2P resolution is unmistakable
            stA.S2pPath = "lna_10db.s2p";
            stA.S2pEmbeddedText = s2p10;
            app.S2pMap[sharedId] = RFPlanner.Core.Engines.Touchstone2Port.Parse("lna_10db.s2p", s2p10);

            // Clone into Variant B keeping exact same Stage.Id but different embedded S2P (20 dB)
            var varB = app.CloneCurrentAsVariant("Variant B (20 dB S2P)");
            app.Project.Stages[0].S2pPath = "lna_20db.s2p";
            app.Project.Stages[0].S2pEmbeddedText = s2p20;
            app.S2pMap[sharedId] = RFPlanner.Core.Engines.Touchstone2Port.Parse("lna_20db.s2p", s2p20);

            // Evaluate while Variant B is active
            var tsWhenBActive = app.EvaluateTradeStudy();
            var rowA_fromB = tsWhenBActive.Rows.First(r => r.VariantId == "var-a");
            var rowB_fromB = tsWhenBActive.Rows.First(r => r.VariantId == varB.Id);
            assert(Math.Abs(rowA_fromB.TotalGainDb - 10.0) < 0.05 && Math.Abs(rowB_fromB.TotalGainDb - 20.0) < 0.05,
                $"When B is active, expected A=10 dB / B=20 dB, got A={rowA_fromB.TotalGainDb:F2} / B={rowB_fromB.TotalGainDb:F2}");

            // Switch to Variant A and evaluate again: results MUST be 100% invariant
            assert(app.SwitchVariant("var-a"), "SwitchVariant to var-a must succeed");
            var tsWhenAActive = app.EvaluateTradeStudy();
            var rowA_fromA = tsWhenAActive.Rows.First(r => r.VariantId == "var-a");
            var rowB_fromA = tsWhenAActive.Rows.First(r => r.VariantId == varB.Id);
            assert(Math.Abs(rowA_fromA.TotalGainDb - 10.0) < 0.05 && Math.Abs(rowB_fromA.TotalGainDb - 20.0) < 0.05,
                $"When A is active, expected A=10 dB / B=20 dB, got A={rowA_fromA.TotalGainDb:F2} / B={rowB_fromA.TotalGainDb:F2}");
        });

        check("v130_bug4a_stage_editor_apply_library_entry_resets_v130_fields_and_validates_freq_table", app =>
        {
            app.LoadPreset(3);
            var st = app.Project.Stages[0];
            st.DataProvenance = StageDataProvenance.Placeholder;
            st.TempDrift = StageTempDriftSpec.LnaTypical();
            st.FreqParamTable = [new StageFreqParamPoint { FreqMhz = 2000.0, GainDb = 21.0, NfDb = 1.5 }];

            var ed = new StageEditorDialog(app, 0);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;

            // 1. Replacing with a clean library part must reset Provenance, TempDrift, and FreqParamTable (zero stale leak)
            var cleanEntry = new RFPlanner.Core.Storage.LibraryEntry
            {
                Id = "lib-clean-lna",
                Vendor = "ADI",
                Stage = new Stage
                {
                    Name = "Clean LNA", PartNumber = "HMC902", Vendor = "ADI", Kind = StageKind.Amplifier,
                    GainDb = 19.0, NfDb = 1.8, Oip3Dbm = 28.0, Op1dbDbm = 16.0
                }
            };
            typeof(StageEditorDialog).GetMethod("ApplyLibraryEntry", flags)!.Invoke(ed, [cleanEntry]);
            var draft = (Stage)typeof(StageEditorDialog).GetMethod("BuildDraftStage", flags)!.Invoke(ed, null)!;
            assert(draft.PartNumber == "HMC902", "Library part number must be applied");
            assert(draft.DataProvenance == null, "Stale DataProvenance must be cleared on library replacement");
            assert(draft.TempDrift == null, "Stale TempDrift must be cleared on library replacement");
            assert(draft.FreqParamTable == null || draft.FreqParamTable.Count == 0, "Stale FreqParamTable must be cleared on library replacement");

            // 2. Malformed FreqParamTable row must block SaveBtn
            ((TextBox)ed.FindName("FreqParamTableBox")!).Text = "bad_row_only_two_cols, 12.0";
            assert(!((Button)ed.FindName("SaveBtn")!).IsEnabled, "Invalid FreqParamTable row must disable SaveBtn");
            ((TextBox)ed.FindName("FreqParamTableBox")!).Text = "2 GHz, 19.0, 1.8";
            assert(((Button)ed.FindName("SaveBtn")!).IsEnabled, "Valid GHz FreqParamTable row must re-enable SaveBtn");
        });

        check("v132_variant_switch_preserves_pn_analysis_save_and_corner_restore", app =>
        {
            app.LoadPreset(0);
            string firstMixId = app.Project.Stages.First(s => s.Mixer != null).Id;
            app.EvmConfig = ModulationEvmConfig.FromPreset(ModulationPreset.Qam64Ofdm);
            app.Project.PhaseNoiseProfiles = [new PhaseNoiseConfig { StageId = firstMixId, Profile = [new PhaseNoisePoint { OffsetHz = 1000, DbcHz = -115 }] }];
            app.CloneCurrentAsVariant("Variant B");
            app.EvmConfig = ModulationEvmConfig.FromPreset(ModulationPreset.Qam1024Ofdm);
            app.Project.PhaseNoiseProfiles = [new PhaseNoiseConfig { StageId = firstMixId, Profile = [new PhaseNoisePoint { OffsetHz = 1000, DbcHz = -85 }] }];

            // Switch back to Variant A and verify AnalysisSettings + PhaseNoiseProfiles restored
            string varAId = app.Project.Variants![0].Id;
            string varBId = app.Project.Variants![1].Id;
            app.SwitchVariant(varAId);
            assert(app.EvmConfig.Preset == ModulationPreset.Qam64Ofdm, "Switching variant must restore AnalysisSettings.ModulationEvm");
            assert(Math.Abs((app.Project.PhaseNoiseProfiles?.FirstOrDefault()?.Profile.FirstOrDefault()?.DbcHz ?? 0.0) - (-115.0)) < 1e-3,
                "Switching variant must restore PhaseNoiseProfiles");

            // Rename variant and verify SaveToFile syncs active variant
            assert(app.RenameVariant(varBId, "Variant B Renamed"), "RenameVariant must succeed");
            string tmpProj = Path.Combine(Path.GetTempPath(), $"rfp_v132_var_{Guid.NewGuid():N}.rfp.json");
            try
            {
                app.Project.Stages[0].GainDb = 13.5;
                app.SaveToFile(tmpProj);
                var reloaded = ProjectStorage.LoadProject(tmpProj);
                var savedActive = reloaded.Variants!.First(v => v.Id == varAId);
                assert(Math.Abs(savedActive.Stages[0].GainDb - 13.5) < 1e-6, "SaveToFile must sync live edits into active Variant on disk");
                assert(reloaded.Variants!.Any(v => v.Name == "Variant B Renamed"), "Renamed variant must persist on disk");
            }
            finally { try { File.Delete(tmpProj); } catch { } }

            // Compliance corner jump & RestorePreJumpCorner roundtrip
            double origFreq = app.Project.Config.CenterFreqMhz;
            double origTemp = app.Project.Config.TemperatureK;
            app.JumpToComplianceCorner(0, 85.0, 2500.0);
            assert(app.HasPreJumpCorner && Math.Abs(app.Project.Config.CenterFreqMhz - 2500.0) < 1e-6, "JumpToComplianceCorner must move active corner");
            assert(app.RestorePreJumpCorner(), "RestorePreJumpCorner must return true");
            assert(!app.HasPreJumpCorner && Math.Abs(app.Project.Config.CenterFreqMhz - origFreq) < 1e-6 && Math.Abs(app.Project.Config.TemperatureK - origTemp) < 1e-6,
                "RestorePreJumpCorner must restore original nominal operating point");
        });

        check("v132_system_settings_v130_validation_and_vva_slider_bounds_and_lang_cache", app =>
        {
            app.LoadPreset(0);

            // 1. SystemSettingsDialog must block invalid MaxGain / negative Flatness / inverted Min>Max
            var dlg = new SystemSettingsDialog(app);
            ((TextBox)dlg.FindName("TargetGainBox")!).Text = "25";
            ((TextBox)dlg.FindName("TargetGainMaxBox")!).Text = "abc";
            assert(!((Button)dlg.FindName("OkBtn")!).IsEnabled, "Non-numeric TargetMaxGainDb must disable OkBtn");
            ((TextBox)dlg.FindName("TargetGainMaxBox")!).Text = "10";
            assert(!((Button)dlg.FindName("OkBtn")!).IsEnabled, "TargetMaxGainDb < TargetMinGainDb must disable OkBtn");
            ((TextBox)dlg.FindName("TargetGainMaxBox")!).Text = "40";
            ((TextBox)dlg.FindName("TargetFlatnessBox")!).Text = "-1.5";
            assert(!((Button)dlg.FindName("OkBtn")!).IsEnabled, "Negative TargetMaxGainFlatnessDb must disable OkBtn");
            ((TextBox)dlg.FindName("TargetFlatnessBox")!).Text = "2.5";
            assert(((Button)dlg.FindName("OkBtn")!).IsEnabled, "Valid V1.3.0 spec bounds must re-enable OkBtn");

            // 2. StageEditorDialog editing VvaPointsBox must update VvaCtrlSlider Minimum/Maximum
            app.Project.Stages.Add(new Stage
            {
                Id = "vva1", Name = "VVA", Kind = StageKind.Attenuator, AttenuatorType = AttenuatorType.Vva,
                GainDb = -6.0, NfDb = 6.0, VvaCurve = VvaCurveSpec.DefaultPositive5V()
            });
            var ed = new StageEditorDialog(app, app.Project.Stages.Count - 1);
            var ptsBox = (TextBox)ed.FindName("VvaPointsBox")!;
            var slider = (Slider)ed.FindName("VvaCtrlSlider")!;
            ptsBox.Text = "-5, 2.0\n-2.5, 12.0\n0, 30.0";
            assert(Math.Abs(slider.Minimum - (-5.0)) < 1e-6 && Math.Abs(slider.Maximum - 0.0) < 1e-6,
                $"VvaCtrlSlider bounds must update to [-5, 0], got [{slider.Minimum}, {slider.Maximum}]");

            // 3. Compliance cache must invalidate across ZH <-> EN switch & TradeStudy view renders without TransparentBrush error
            var prevPref = AppLanguage.Preference;
            try
            {
                AppLanguage.SetPreference(AppLanguagePreference.ZhHans);
                var cmZh = app.GetCachedComplianceMatrix();
                AppLanguage.SetPreference(AppLanguagePreference.En);
                app.RefreshForLanguageChange(UiLanguage.En);
                var cmEn = app.GetCachedComplianceMatrix();
                assert(cmEn.WorstByMetric.All(w => !w.MetricName.Any(ch => ch >= 0x4E00 && ch <= 0x9FFF)),
                    "ComplianceMatrix cache must not retain Chinese metric names after switching to English");

                app.CloneCurrentAsVariant("Variant 2");
                app.VerifyCenterSubTab = 1;
                var vc = new VerificationCenterView(app);
                vc.Measure(new Size(1280, 720));
                vc.Arrange(new Rect(0, 0, 1280, 720));
                assert(((Panel)vc.FindName("TradeTableHost")!).Children.Count > 0, "TradeStudy table must render cleanly");
            }
            finally
            {
                AppLanguage.SetPreference(prevPref);
                app.RefreshForLanguageChange(AppLanguage.Current);
            }
        });
    }
}
