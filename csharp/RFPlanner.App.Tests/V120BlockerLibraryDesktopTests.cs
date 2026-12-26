using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Tests;

internal static class V120BlockerLibraryDesktopTests
{
    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("v120_blocker_plots_view_and_library_s2p_preview_match_replace", app =>
        {
            var prevPref = AppLanguage.Preference;
            string tmpDir = Path.Combine(Path.GetTempPath(), $"rfp_v120_ui_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpDir);
            try
            {
                // 1. PlotsView Blocker mode: KPI swap, presets, add blocker, chart render in Light & Dark, EN/ZH switch
                app.LoadPreset(0);
                var plots = new PlotsView(app);
                plots.Width = 1280;
                plots.Height = 760;
                app.ActiveChartMetric = ChartMetric.BlockerDesense;
                plots.Refresh();
                plots.Measure(new Size(1280, 760));
                plots.Arrange(new Rect(0, 0, 1280, 760));
                plots.UpdateLayout();

                var blockerRail = (Grid)plots.FindName("BlockerRailPanel")!;
                var curveRail = (Grid)plots.FindName("CurveRailContent")!;
                var kpiLbl = (TextBlock)plots.FindName("PlotKpiGainLbl")!;
                var kpiVal = (TextBlock)plots.FindName("PlotKpiGain")!;
                var chart = (RfChartCanvas)plots.FindName("ChartCanvas")!;
                assert(blockerRail.Visibility == Visibility.Visible && curveRail.Visibility == Visibility.Collapsed,
                    "BlockerDesense mode must show BlockerRailPanel and hide CurveRailContent");
                assert(kpiVal.Text.Contains("dB", StringComparison.Ordinal),
                    $"Blocker mode KPI must show desense in dB, got '{kpiVal.Text}'");
                var bmp = chart.RenderToBitmap(900, 400, 1.0);
                assert(bmp.PixelWidth == 900 && bmp.PixelHeight == 400, "Blocker chart must render cleanly to bitmap");

                AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);
                plots.Refresh();
                assert(kpiLbl.Text.Contains("Desense", StringComparison.Ordinal),
                    $"EN Blocker mode KPI label must localize to English, got '{kpiLbl.Text}'");

                // 2. LibraryToolsView: S2P mini-curve preview, Match Active Stage filter & direct footer Replace S{n}
                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                string s2pName = $"v120_lna_demo_{Guid.NewGuid():N}.s2p";
                string s2pFullPath = Path.Combine(WorkspacePaths.LibraryDir(), s2pName);
                Directory.CreateDirectory(WorkspacePaths.LibraryDir());
                File.WriteAllText(s2pFullPath,
                    "# MHz S dB R 50\n" +
                    "8000 -18 0 21.0 -45 -40 0 -16 0\n" +
                    "10000 -20 0 21.5 -90 -42 0 -18 0\n" +
                    "12000 -17 0 20.5 -135 -39 0 -15 0\n");

                var customEntry = new LibraryEntry
                {
                    Id = $"lib-v120-{Guid.NewGuid():N}",
                    Vendor = "V120Test",
                    FreqRange = "8-12 GHz",
                    Stage = new Stage
                    {
                        Kind = StageKind.Amplifier,
                        Name = "V120 S2P LNA",
                        PartNumber = "V120-LNA-S2P",
                        GainDb = 21.5,
                        NfDb = 1.4,
                        Op1dbDbm = 16.0,
                        Oip3Dbm = 30.0
                    }
                };
                customEntry.Assets.Add(new LibraryAsset
                {
                    Id = $"ast-v120-{Guid.NewGuid():N}",
                    ComponentId = customEntry.Id,
                    Kind = LibraryAssetKind.S2p,
                    Label = "lna_demo.s2p",
                    RelativePath = s2pName,
                    IsDefault = true
                });
                app.Library.UpsertEntry(customEntry);
                try
                {
                    int ampIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Amplifier);
                    assert(ampIdx >= 0, "Preset 0 must have an amplifier stage");
                    app.SelectStage(ampIdx);

                    var libView = new LibraryToolsView(app);
                    libView.Width = 1120;
                    libView.Height = 720;
                    libView.Measure(new Size(1120, 720));
                    libView.Arrange(new Rect(0, 0, 1120, 720));
                    libView.UpdateLayout();

                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    // Click "Match Active Stage"
                    var matchBtn = (Button)libView.FindName("MatchActiveStageBtn")!;
                    typeof(LibraryToolsView).GetMethod("MatchActiveStage_Click", flags)!.Invoke(libView, [matchBtn, new RoutedEventArgs()]);
                    var queryField = (LibraryQuery)typeof(LibraryToolsView).GetField("_query", flags)!.GetValue(libView)!;
                    assert(queryField.CoverFreqMhz.HasValue && queryField.CoverFreqMhz.Value > 0.0,
                        "MatchActiveStage must set CoverFreqMhz to active stage operating frequency");

                    // Select our S2P entry and open detail drawer -> S2P mini preview must become Visible and render
                    typeof(LibraryToolsView).GetField("_selectedEntryId", flags)!.SetValue(libView, customEntry.Id);
                    typeof(LibraryToolsView).GetField("_drawerOpen", flags)!.SetValue(libView, true);
                    typeof(LibraryToolsView).GetMethod("UpdateSelectedBarAndDrawer", flags)!.Invoke(libView, null);

                    var previewHost = (StackPanel)libView.FindName("DrawerS2pPreviewHost")!;
                    var previewCanvas = (S2pMiniPreviewCanvas)libView.FindName("DrawerS2pPreview")!;
                    var previewMeta = (TextBlock)libView.FindName("DrawerS2pPreviewMeta")!;
                    assert(previewHost.Visibility == Visibility.Visible && previewMeta.Text.Contains("S21", StringComparison.Ordinal),
                        $"Drawer S2P mini preview must appear with S21 summary, got vis={previewHost.Visibility}, meta='{previewMeta.Text}'");
                    previewCanvas.Measure(new Size(280, 124));
                    previewCanvas.Arrange(new Rect(0, 0, 280, 124));

                    // Direct replace stage via QuickReplaceBtn handler
                    var quickRepBtn = (Button)libView.FindName("QuickReplaceBtn")!;
                    typeof(LibraryToolsView).GetMethod("DrawerReplaceStage_Click", flags)!.Invoke(libView, [quickRepBtn, new RoutedEventArgs()]);
                    assert(app.Project.Stages[ampIdx].PartNumber == "V120-LNA-S2P",
                        $"Quick replace must update stage {ampIdx} to V120-LNA-S2P, got '{app.Project.Stages[ampIdx].PartNumber}'");
                }
                finally
                {
                    app.Library.RemoveById(customEntry.Id);
                    try { File.Delete(s2pFullPath); } catch { }
                }
            }
            finally
            {
                AppLanguage.SetPreference(prevPref, notify: false);
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        });

        check("v120_astra_u1_u2_p5_plots_sweep_toggles_tx_agc_and_mc_op1db", app =>
        {
            // U1: TX FreqSweep shows explicit RF Out / IF In & SFB Auto / Lock toggles
            app.LoadPreset(1); // Broadband2To18GHzTx (has upconverter & SFB)
            app.ActiveChartMetric = ChartMetric.FreqSweep;
            var pv = new PlotsView(app);
            pv.Width = 1120;
            pv.Height = 720;
            pv.Measure(new Size(1120, 720));
            pv.Arrange(new Rect(0, 0, 1120, 720));
            pv.UpdateLayout();

            var txBtn = (Button)pv.FindName("FreqTxSweepModeBtn")!;
            var sfbBtn = (Button)pv.FindName("FreqSfbTrackBtn")!;
            assert(txBtn.Visibility == Visibility.Visible, "U1 TX FreqSweep must show explicit RF Out / IF In toggle");
            assert(sfbBtn.Visibility == Visibility.Visible, "U1 FreqSweep with SFB must show explicit SFB Auto / Lock toggle");
            bool origTxOut = app.FreqSweepTxOutputBand;
            typeof(PlotsView).GetMethod("ToggleFreqTxMode_Click", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(pv, [txBtn, new RoutedEventArgs()]);
            assert(app.FreqSweepTxOutputBand == !origTxOut, "ToggleFreqTxMode_Click must toggle FreqSweepTxOutputBand");

            // U2: TX AGC sweep highlights Pout/OIP3 pass step count & applies recommended step
            app.Project.Config.TargetMinPoutDbm = 10.0;
            app.ActiveChartMetric = ChartMetric.AgcSweep;
            pv.Refresh();
            var insight = (TextBlock)pv.FindName("InsightText")!;
            assert(insight.Text.Contains("达标", StringComparison.Ordinal) || insight.Text.Contains("Pass Steps", StringComparison.Ordinal) || insight.Text.Contains("门限", StringComparison.Ordinal),
                $"U2 TX AGC insight must report Pout/OIP3 pass step summary, got '{insight.Text}'");

            // P5: MonteCarloView exposes TgtOp1Box and displays OP1dB yield when configured
            app.Project.Config.TargetMinOp1dbDbm = 20.0;
            var mcv = new MonteCarloView(app);
            mcv.Refresh();
            var op1Box = (TextBox)mcv.FindName("TgtOp1Box")!;
            assert(op1Box.Text == "20", $"P5 MonteCarloView TgtOp1Box must mirror Project.Config.TargetMinOp1dbDbm, got '{op1Box.Text}'");
        });

        check("v120_modulation_evm_plots_view_3_subcharts_unit_toggle_and_bilingual", app =>
        {
            var prevPref = AppLanguage.Preference;
            try
            {
                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                app.LoadPreset(0);
                app.ActiveChartMetric = ChartMetric.ModulationEvm;
                var pv = new PlotsView(app);
                pv.Width = 1120;
                pv.Height = 720;
                pv.Measure(new Size(1120, 720));
                pv.Arrange(new Rect(0, 0, 1120, 720));
                pv.UpdateLayout();

                var evmRail = (Grid)pv.FindName("EvmRailPanel")!;
                var evmBar = (StackPanel)pv.FindName("EvmBar")!;
                var kpiLbl = (TextBlock)pv.FindName("PlotKpiGainLbl")!;
                var kpiVal = (TextBlock)pv.FindName("PlotKpiGain")!;
                var bdList = (StackPanel)pv.FindName("EvmBreakdownList")!;
                assert(evmRail.Visibility == Visibility.Visible && evmBar.Visibility == Visibility.Visible,
                    "ModulationEvm mode must display EvmRailPanel and EvmBar");
                assert(kpiLbl.Text.Contains("EVM", StringComparison.Ordinal) && kpiVal.Text.Contains("%", StringComparison.Ordinal),
                    $"EVM KPI must show % by default, got '{kpiLbl.Text}' = '{kpiVal.Text}'");
                assert(bdList.Children.Count == 6, $"Expected 6 error breakdown rows in right rail, got {bdList.Children.Count}");

                // Toggle % -> dB
                var unitBtn = (Button)pv.FindName("EvmUnitToggleBtn")!;
                typeof(PlotsView).GetMethod("EvmUnitToggle_Click", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(pv, [unitBtn, new RoutedEventArgs()]);
                assert(app.EvmUseDbUnit && kpiVal.Text.Contains("dB", StringComparison.Ordinal),
                    $"Toggling EVM unit must switch KPI to dB, got '{kpiVal.Text}'");

                // Switch through all 4 sub-charts (Bathtub, By Stage, Breakdown, Constellation)
                var idealBtn = (Button)pv.FindName("EvmIdealToggleBtn")!;
                var constBtn = (Button)pv.FindName("EvmSubConstellationBtn")!;
                app.EvmSubViewMode = 1;
                pv.Refresh();
                assert(idealBtn.Visibility == Visibility.Collapsed, "Ideal toggle must stay hidden outside Constellation view");
                app.EvmSubViewMode = 2;
                pv.Refresh();
                app.EvmSubViewMode = 3;
                pv.Refresh();
                assert(idealBtn.Visibility == Visibility.Visible, "Ideal toggle must appear in Constellation view");

                // Toggle Ideal markers & render 2x print-white PNG + CSV export on Constellation mode
                typeof(PlotsView).GetMethod("EvmIdealToggle_Click", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(pv, [idealBtn, new RoutedEventArgs()]);
                assert(!app.EvmShowIdealPoints, "Clicking Ideal toggle must flip EvmShowIdealPoints");
                typeof(PlotsView).GetMethod("EvmIdealToggle_Click", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(pv, [idealBtn, new RoutedEventArgs()]);

                var chartCanvas = (RfChartCanvas)pv.FindName("ChartCanvas")!;
                var bmp256 = chartCanvas.RenderToBitmap(640, 420, scale: 2.0);
                assert(bmp256.PixelWidth == 1280 && bmp256.PixelHeight == 840, "Constellation 2x PNG bitmap dimensions mismatch");

                // Verify high-order 4096-QAM renders cleanly and exports valid CSV
                app.EvmConfig.ApplyPreset(ModulationPreset.Qam4096Ofdm);
                pv.Refresh();
                var bmp4096 = chartCanvas.RenderToBitmap(640, 420, scale: 2.0);
                assert(bmp4096.PixelWidth == 1280 && bmp4096.PixelHeight == 840, "4096-QAM constellation bitmap mismatch");
                string csvPath = Path.Combine(AppContext.BaseDirectory, $"_tmp_constel_{Guid.NewGuid():N}.csv");
                try
                {
                    chartCanvas.ExportCsv(csvPath);
                    var lines = File.ReadAllLines(csvPath);
                    assert(lines.Length == 4097 && lines[0].StartsWith("SampleIndex,Ideal_I,Ideal_Q", StringComparison.Ordinal),
                        $"Expected 4097 CSV lines for 4096-QAM constellation, got {lines.Length}");
                }
                finally { try { File.Delete(csvPath); } catch { } }

                // Switch to English and verify zero CJK leak in EVM KPI & Constellation labels
                AppLanguage.SetPreference(AppLanguagePreference.En, notify: true);
                pv.Refresh();
                assert(kpiLbl.Text == "Total Link EVM", $"Expected English EVM KPI title, got '{kpiLbl.Text}'");
                assert(constBtn.Content?.ToString() == "Constellation", $"Expected English Constellation tab, got '{constBtn.Content}'");
                var insightTb = (TextBlock)pv.FindName("InsightText")!;
                assert(!insightTb.Text.Any(ch => ch >= 0x4E00 && ch <= 0x9FFF),
                    $"Constellation English insight must contain zero CJK, got '{insightTb.Text}'");
            }
            finally
            {
                AppLanguage.SetPreference(prevPref, notify: true);
            }
        });
    }
}
