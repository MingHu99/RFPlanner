using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Tests;

internal static class V110DesktopTests
{
    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("v110_tx_freqworkbench_matrix_phasenoise_settings_and_dialogs", app =>
        {
            // 1. TX Dual-Conversion preset in FreqWorkbenchView: IF\LO matrix + interactive High/Low LO switch
            app.LoadPreset(1); // DualConversionTx
            app.FreqRightTab = FreqWorkbenchRightTab.SpurMatrix;
            var fwb = new FreqWorkbenchView(app);
            fwb.Width = 1280; fwb.Height = 760;
            fwb.Measure(new Size(1280, 760)); fwb.Arrange(new Rect(0, 0, 1280, 760)); fwb.UpdateLayout();
            fwb.Refresh();

            var matrixCtrl = (SpurMatrixControl)fwb.FindName("SpurMatrix")!;
            var cornerTexts = findTextBlocks(matrixCtrl).Select(t => t.Text).ToList();
            assert(cornerTexts.Contains("IF\\LO"), $"TX SpurMatrixControl must display IF\\LO corner, got: {string.Join(", ", cornerTexts.Take(6))}");
            assert(cornerTexts.Contains("1IF") && !cornerTexts.Contains("1RF"), "TX SpurMatrixControl rows must be mIF, not mRF");

            // Clicking TX High-LO button switches active upconverter to MixerMode.UpConvertDiff!
            var hiBtn = (Button)fwb.FindName("LoCompareHighBtn")!;
            assert(hiBtn.Visibility == Visibility.Visible && hiBtn.IsEnabled, "TX High-LO button must be visible and enabled");
            var clickMethod = typeof(FreqWorkbenchView).GetMethod("LoCompareHigh_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            clickMethod.Invoke(fwb, [hiBtn, new RoutedEventArgs()]);
            var activeIdxField = typeof(FreqWorkbenchView).GetField("_activeMixerStageIdx", BindingFlags.Instance | BindingFlags.NonPublic)!;
            int selMix = (int)activeIdxField.GetValue(fwb)!;
            assert(app.Project.Stages[selMix].Mixer!.Mode == MixerMode.UpConvertDiff,
                $"Clicking TX High-LO button must switch mixer to UpConvertDiff, got {app.Project.Stages[selMix].Mixer!.Mode}");

            // 2. TX PhaseNoiseView switches Card 5 to TX OOB emission (dBm/Hz)
            var pnView = new PhaseNoiseView(app);
            pnView.Width = 1280; pnView.Height = 760;
            pnView.Measure(new Size(1280, 760)); pnView.Arrange(new Rect(0, 0, 1280, 760)); pnView.UpdateLayout();
            pnView.Refresh();
            var pnTexts = findTextBlocks(pnView).Select(t => t.Text).ToList();
            assert(pnTexts.Any(t => t.Contains("dBm/Hz", StringComparison.Ordinal)),
                "TX PhaseNoiseView must display TX OOB emission density in dBm/Hz");

            // 3. SystemSettingsDialog in TX mode shows OIP3 row and highlights cross-field range errors
            var sysDlg = new SystemSettingsDialog(app);
            try
            {
                var ip3Lbl = (TextBlock)sysDlg.FindName("RowIp3Label")!;
                assert(ip3Lbl.Text.Contains("OIP3", StringComparison.Ordinal), $"TX SystemSettingsDialog Row 4 must show OIP3, got '{ip3Lbl.Text}'");
                var fStart = (TextBox)sysDlg.FindName("WorkFrequencyStartMhzBox")!;
                var fStop = (TextBox)sysDlg.FindName("WorkFrequencyStopMhzBox")!;
                fStart.Text = "18000";
                fStop.Text = "2000";
                assert(Equals(fStart.Tag, "Invalid") && Equals(fStop.Tag, "Invalid"),
                    "Inverted work frequency range must tag both Start and Stop TextBoxes as Invalid");
            }
            finally { sysDlg.Close(); }

            // 4. SpurTableEditorDialog: Ref IF label for upconverters + Clamped (>0) input must NOT block OK!
            var tbl = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
            var spurDlg = new SpurTableEditorDialog("TX UpMixer", tbl, 7, isUpConvert: true);
            try
            {
                var refLbl = (TextBlock)spurDlg.FindName("RefInLbl")!;
                assert(refLbl.Text.Contains("IF", StringComparison.Ordinal), $"TX SpurTableEditorDialog must label Ref IF, got '{refLbl.Text}'");
                var refRfBox = (TextBox)spurDlg.FindName("RefRfBox")!;
                refRfBox.Text = "99"; // Exceeds max +20 -> gets Tag = "Clamped"
                assert(Equals(refRfBox.Tag, "Clamped"), $"Expected Tag='Clamped' for out-of-range Ref IF, got '{refRfBox.Tag}'");
                var okBtn = (Button)spurDlg.FindName("OkBtn")!;
                assert(okBtn.IsEnabled, "Clamped spur table Ref input must keep OkBtn enabled");
            }
            finally { spurDlg.Close(); }

            // 5. PlotsView dual-axis PinSweep snr_out & AgcSweep sfdr + RfChartCanvas right-axis callout persistence
            app.LoadPreset(0);
            var plotsView = new PlotsView(app);
            plotsView.Width = 1280; plotsView.Height = 760;
            plotsView.Measure(new Size(1280, 760)); plotsView.Arrange(new Rect(0, 0, 1280, 760)); plotsView.UpdateLayout();
            foreach (var opt in app.PinSweepCurveOptions)
                opt.Enabled = opt.Key is "pout_comp" or "snr_out";
            app.ActiveChartMetric = ChartMetric.PinSweep;
            plotsView.Refresh();
            var chart = (RfChartCanvas)plotsView.FindName("ChartCanvas")!;
            var seriesField = typeof(RfChartCanvas).GetField("_series", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var pinSeries = ((IEnumerable<ChartSeries>)seriesField.GetValue(chart)!).ToList();
            assert(pinSeries.Count == 2 && pinSeries.Any(s => s.UseRightAxis),
                $"PinSweep with pout_comp + snr_out enabled must plot 2 dual-axis series, got count={pinSeries.Count}, right={pinSeries.Count(s => s.UseRightAxis)}");

            foreach (var opt in app.AgcSweepCurveOptions)
                opt.Enabled = opt.Key is "gain" or "sfdr";
            app.ActiveChartMetric = ChartMetric.AgcSweep;
            plotsView.Refresh();
            var agcSeries = ((IEnumerable<ChartSeries>)seriesField.GetValue(chart)!).ToList();
            assert(agcSeries.Count == 2, $"AgcSweep with gain + sfdr enabled must plot 2 series, got {agcSeries.Count}");

            // Right-axis callout export/import roundtrip
            var rec = new PinnedCalloutRecord
            {
                ChartKey = "plots", ChartMode = "Line", ContextKey = "PinSweep",
                NormX = 0.5, NormY = 0.5, HasDataCoords = true, DataX = -30.0, DataY = 25.0,
                UseRightAxis = true, AxisUnitSig = "dB",
                Lines = [new PinnedCalloutLine { Text = "SNR 25 dB" }]
            };
            chart.ImportPinnedCallouts([rec]);
            var exported = chart.ExportPinnedCallouts("plots");
            assert(exported.Count == 1 && exported[0].UseRightAxis && exported[0].AxisUnitSig == "dB",
                "PinnedCalloutRecord must preserve UseRightAxis and AxisUnitSig across export/import roundtrip");
        });

        check("v110_rftools_sidebar_microstrip_synthesis_units_and_calculators_live_lang", app =>
        {
            var prevPref = AppLanguage.Preference;
            try
            {
                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                var mw = new MainWindow(app);
                try
                {
                    app.ActiveNav = NavSection.RfTools;
                    app.Notify();
                    var root = (FrameworkElement)mw.Content;
                    root.Width = 1280; root.Height = 760;
                    root.Measure(new Size(1280, 760)); root.Arrange(new Rect(0, 0, 1280, 760)); root.UpdateLayout();

                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var rfTools = (RfToolsView)typeof(MainWindow).GetField("_rfToolsView", flags)!.GetValue(mw)!;
                    assert(rfTools.Visibility == Visibility.Visible, "MainWindow must display RfToolsView when ActiveNav == RfTools");

                    // 1. Default RO4350B 20mil Microstrip -> Synthesize 50 Ohm & 90 deg
                    var kpiZ = (TextBlock)rfTools.FindName("KpiZVal")!;
                    assert(kpiZ.Text.Contains("Ω", StringComparison.Ordinal), $"RfToolsView KPI Z0 must render impedance, got '{kpiZ.Text}'");
                    var targetZ = (TextBox)rfTools.FindName("TlTargetZBox")!;
                    var targetDeg = (TextBox)rfTools.FindName("TlTargetDegBox")!;
                    targetZ.Text = "50.0";
                    targetDeg.Text = "90";
                    var synthMethod = typeof(RfToolsView).GetMethod("Synthesize_Click", flags)!;
                    synthMethod.Invoke(rfTools, [rfTools, new RoutedEventArgs()]);
                    assert(kpiZ.Text.StartsWith("50.00", StringComparison.Ordinal), $"After 50 Ω synthesis, KpiZVal should be 50.00 Ω, got '{kpiZ.Text}'");
                    var kpiElec = (TextBlock)rfTools.FindName("KpiElecVal")!;
                    assert(kpiElec.Text.StartsWith("90.0", StringComparison.Ordinal), $"After 90° synthesis, KpiElecVal should be 90.0°, got '{kpiElec.Text}'");

                    // 2. Unit conversion mm <-> mil preserves Z0 identically
                    var unitMilMethod = typeof(RfToolsView).GetMethod("UnitMil_Click", flags)!;
                    unitMilMethod.Invoke(rfTools, [rfTools, new RoutedEventArgs()]);
                    assert(kpiZ.Text.StartsWith("50.00", StringComparison.Ordinal), $"Switching mm -> mil must preserve 50.00 Ω, got '{kpiZ.Text}'");

                    // 3. Topology switch to Coupled Microstrip (100 Ohm diff)
                    var kindCombo = (ComboBox)rfTools.FindName("TLineKindCombo")!;
                    kindCombo.SelectedIndex = 1; // CoupledMicrostrip
                    synthMethod.Invoke(rfTools, [rfTools, new RoutedEventArgs()]);
                    assert(double.TryParse(kpiZ.Text.Replace(" Ω", "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double diffZ)
                        && Math.Abs(diffZ - 100.0) < 0.02,
                        $"Coupled differential synthesis expected ~100.00 Ω, got '{kpiZ.Text}'");

                    // 4. Switch to RF Calculators tab + verify live language switch re-localizes total-reflection ("∞") readout
                    var tabCalc = typeof(RfToolsView).GetMethod("TabCalc_Click", flags)!;
                    tabCalc.Invoke(rfTools, [rfTools, new RoutedEventArgs()]);
                    rfTools.CalcRlBox.Text = "0";
                    assert(rfTools.CalcVswrBox.Text == "∞" && rfTools.CalcVswrResult.Text.Contains("全反射", StringComparison.Ordinal),
                        $"ZH RL=0 must show 全反射, got '{rfTools.CalcVswrResult.Text}'");

                    mw.ApplyLanguagePreference(AppLanguagePreference.En, persist: false);
                    assert(rfTools.CalcVswrResult.Text.Contains("Total Reflection", StringComparison.Ordinal),
                        $"Switching live to EN must re-localize RL=0 ∞ readout, got '{rfTools.CalcVswrResult.Text}'");
                    assert(PresetTextLocalizer.Localize("用户自定义") == "User Custom",
                        $"Expected User Custom PackName localization, got '{PresetTextLocalizer.Localize("用户自定义")}'");

                    // 5. TX MonteCarloView switches metric button & target label to OIP3 + AppController.McConfig syncs OIP3/Pout
                    app.LoadPreset(1); // DualConversionTx
                    app.Project.Config.TargetMinOip3Dbm = 25.0;
                    app.Project.Config.TargetMinPoutDbm = 10.0;
                    assert(app.McConfig.TargetMinOip3Dbm == 25.0 && app.McConfig.TargetMinPoutDbm == 10.0,
                        "AppController.McConfig must sync TargetMinOip3Dbm and TargetMinPoutDbm directly from Project.Config");
                    var mcView = new MonteCarloView(app);
                    mcView.Width = 1280; mcView.Height = 760;
                    mcView.Measure(new Size(1280, 760)); mcView.Arrange(new Rect(0, 0, 1280, 760)); mcView.UpdateLayout();
                    app.McConfig.Iterations = 100;
                    app.RunMonteCarloNow();
                    app.ActiveMcMetric = McMetric.Iip3;
                    mcView.Refresh();
                    var btnI3 = (Button)mcView.FindName("BtnMcI3")!;
                    var lblIp3 = (TextBlock)mcView.FindName("TgtIp3Lbl")!;
                    assert(Equals(btnI3.Content, "OIP3") && lblIp3.Text.Contains("OIP3", StringComparison.Ordinal),
                        $"TX MonteCarloView must switch IP3 button/label to OIP3, got '{btnI3.Content}' / '{lblIp3.Text}'");

                    // 6. PlotsView FreqSweep with gain + oip3 assigns oip3 to right axis (dBm vs dB)
                    var plotsTx = new PlotsView(app);
                    plotsTx.Width = 1280; plotsTx.Height = 760;
                    plotsTx.Measure(new Size(1280, 760)); plotsTx.Arrange(new Rect(0, 0, 1280, 760)); plotsTx.UpdateLayout();
                    foreach (var opt in app.FreqSweepCurveOptions)
                        opt.Enabled = opt.Key is "gain" or "oip3";
                    app.ActiveChartMetric = ChartMetric.FreqSweep;
                    plotsTx.Refresh();
                    var txChart = (RfChartCanvas)plotsTx.FindName("ChartCanvas")!;
                    var txSeries = ((IEnumerable<ChartSeries>)typeof(RfChartCanvas).GetField("_series", flags)!.GetValue(txChart)!).ToList();
                    assert(txSeries.Count == 2 && txSeries.Any(s => s.UseRightAxis),
                        $"FreqSweep with gain + oip3 must assign oip3 to right axis (count={txSeries.Count}, right={txSeries.Count(s => s.UseRightAxis)})");

                    // 7. RfToolsView regressions: Microstrip<->Stripline does not compound H, blank W synthesis works, IM3 rejects 1e308
                    var tabTl = typeof(RfToolsView).GetMethod("TabTLine_Click", flags)!;
                    tabTl.Invoke(rfTools, [rfTools, new RoutedEventArgs()]);
                    var unitMmMethod = typeof(RfToolsView).GetMethod("UnitMm_Click", flags)!;
                    unitMmMethod.Invoke(rfTools, [rfTools, new RoutedEventArgs()]);
                    kindCombo.SelectedIndex = 0; // Microstrip
                    var presetCombo = (ComboBox)rfTools.FindName("TLinePresetCombo")!;
                    presetCombo.SelectedIndex = 1; // RO4350B 10mil (0.254mm)
                    var hBox = (TextBox)rfTools.FindName("TlHeightBox")!;
                    string hBefore = hBox.Text;
                    kindCombo.SelectedIndex = 3; // Stripline (B=0.508)
                    kindCombo.SelectedIndex = 0; // Back to Microstrip (H=0.254)
                    kindCombo.SelectedIndex = 3; // Stripline again (B=0.508, NOT 1.016!)
                    kindCombo.SelectedIndex = 0; // Back to Microstrip (H=0.254)
                    assert(hBox.Text == hBefore, $"Microstrip<->Stripline toggling must not compound H: before='{hBefore}', after='{hBox.Text}'");

                    var wBox = (TextBox)rfTools.FindName("TlWidthBox")!;
                    wBox.Text = ""; // Blank W must NOT block Synthesize!
                    targetZ.Text = "50.0";
                    targetDeg.Text = "";
                    synthMethod.Invoke(rfTools, [rfTools, new RoutedEventArgs()]);
                    assert(!string.IsNullOrWhiteSpace(wBox.Text) && kpiZ.Text.StartsWith("50.00", StringComparison.Ordinal),
                        $"Synthesize must solve W even when W was blank, got W='{wBox.Text}', Z='{kpiZ.Text}'");

                    rfTools.CalcImPoutBox.Text = "1e308";
                    assert(Equals(rfTools.CalcImPoutBox.Tag, "Invalid") && !rfTools.CalcIm3Result.Text.Contains("∞", StringComparison.Ordinal),
                        $"IM3 calculator must reject 1e308 overflow, got Tag='{rfTools.CalcImPoutBox.Tag}', text='{rfTools.CalcIm3Result.Text}'");

                    // 8. PhaseNoiseView in TX hides RX-only Blocker/Pre-Rej fields & clears stale IntStopBox invalid tag
                    var pnTx = new PhaseNoiseView(app);
                    pnTx.Width = 1280; pnTx.Height = 760;
                    pnTx.Measure(new Size(1280, 760)); pnTx.Arrange(new Rect(0, 0, 1280, 760)); pnTx.UpdateLayout();
                    pnTx.Refresh();
                    var blkPanel = (FrameworkElement)pnTx.FindName("PnBlockerDbmPanel")!;
                    var rejPanel = (FrameworkElement)pnTx.FindName("PnBlockerRejPanel")!;
                    assert(blkPanel.Visibility == Visibility.Collapsed && rejPanel.Visibility == Visibility.Collapsed,
                        "TX PhaseNoiseView must hide RX-only Blocker Power & Preselector Rejection panels");
                    var intStart = (TextBox)pnTx.FindName("IntStartBox")!;
                    var intStop = (TextBox)pnTx.FindName("IntStopBox")!;
                    intStart.Text = "50000"; // > intStop (10 MHz) -> marks both Invalid
                    assert(Equals(intStart.Tag, "Invalid") && Equals(intStop.Tag, "Invalid"), "Inverted integration band must mark both boxes Invalid");
                    intStart.Text = ""; // Clearing start must clear stale Invalid tag on valid stop box
                    assert(Equals(intStart.Tag, "Invalid") && intStop.Tag == null, "Clearing IntStartBox must clear stale Invalid tag on valid IntStopBox");

                    // 9. SParamView plotting ONLY vswr_out still displays TargetMaxVswr reference line
                    app.Project.Config.TargetMaxVswr = 2.0;
                    var spView = new SParamView(app);
                    spView.Width = 1280; spView.Height = 760;
                    spView.Measure(new Size(1280, 760)); spView.Arrange(new Rect(0, 0, 1280, 760)); spView.UpdateLayout();
                    foreach (var opt in app.SParamCurveOptions)
                        opt.Enabled = opt.Key == "vswr_out";
                    spView.Refresh();
                    var spChart = (RfChartCanvas)spView.FindName("SParamChart")!;
                    var spRefs = ((IEnumerable<ChartReferenceLine>)typeof(RfChartCanvas).GetField("_refLines", flags)!.GetValue(spChart)!).ToList();
                    assert(spRefs.Any(r => r.Label.Contains("VSWR", StringComparison.Ordinal)),
                        "SParamView with only vswr_out enabled must still emit TargetMaxVswr reference line");

                    // 10. Regression: TX CustomDiagram linked stage stays Synced (not Out of Sync) & StageEditor State 0 mixer mode edit keeps entered LO
                    app.LoadPreset(1); // DualConversionTx
                    var diagView = new DiagramView(app);
                    app.DiagramMode = DiagramViewMode.CustomEditor;
                    diagView.Width = 1280; diagView.Height = 760;
                    diagView.Measure(new Size(1280, 760)); diagView.Arrange(new Rect(0, 0, 1280, 760)); diagView.UpdateLayout();
                    diagView.Refresh();
                    var customCanvas = (CustomDiagramCanvas)diagView.FindName("CustomCanvas")!;
                    var linkedTxNode = customCanvas.Document.Nodes.First(n => !string.IsNullOrEmpty(n.StageId) && !n.StageId.StartsWith("__", StringComparison.Ordinal));
                    customCanvas.SelectSingleNode(linkedTxNode.Id);
                    var syncBadge = (TextBlock)diagView.FindName("LinkedStageSyncBadge")!;
                    assert(syncBadge.Text.Contains("✓", StringComparison.Ordinal),
                        $"TX linked stage in CustomDiagram must show Synced ✓ right after import, got '{syncBadge.Text}'");

                    // 11. Regression: ReconcileOtherStatesAfterMixerModeEdit in State 0 preserves State 0 entered LO/IF while updating State 1
                    app.LoadPreset(0); // RX Dual Conversion
                    int mx0 = app.Project.Stages.FindIndex(s => s.Mixer != null);
                    app.Project.ActiveState = 0;
                    var mxSpec = app.Project.Stages[mx0].Mixer!;
                    mxSpec.Mode = MixerMode.UpConvert;
                    mxSpec.LoFreqMhz = 4000.0;
                    mxSpec.TargetIfMhz = 14000.0;
                    app.ReconcileOtherStatesAfterMixerModeEdit(mx0, MixerMode.HighSideDown, MixerMode.UpConvert);
                    assert(Math.Abs(mxSpec.LoFreqMhz - 4000.0) < 1e-4 && Math.Abs(mxSpec.TargetIfMhz - 14000.0) < 1e-4,
                        $"State 0 mixer mode reconciliation must preserve State 0 entered LO/IF, got LO={mxSpec.LoFreqMhz}, IF={mxSpec.TargetIfMhz}");

                    // 12. Audit4 Regression: SystemSettingsDialog exposes TX-only TargetPoutBox & hides RX SnrBox; PhaseNoiseView edits do not bump ProjectRev or McDirty
                    app.LoadPreset(1); // TX
                    var txDlg = new SystemSettingsDialog(app);
                    try
                    {
                        var txPoutRow = (Grid)txDlg.FindName("RowPoutGrid")!;
                        var txPoutBox = (TextBox)txDlg.FindName("TargetPoutBox")!;
                        var txSnrBox = (TextBox)txDlg.FindName("SnrBox")!;
                        assert(txPoutRow.Visibility == Visibility.Visible && txSnrBox.Visibility == Visibility.Collapsed,
                            "TX SystemSettingsDialog must show RowPoutGrid and hide RX-only SnrBox");
                        txPoutBox.Text = "12.5";
                        typeof(SystemSettingsDialog).GetMethod("CommitChanges", flags)!.Invoke(txDlg, null);
                        assert(app.Project.Config.TargetMinPoutDbm == 12.5, $"TX TargetPoutBox must save TargetMinPoutDbm=12.5, got {app.Project.Config.TargetMinPoutDbm}");
                    }
                    finally { txDlg.Close(); }

                    app.McDirty = false;
                    ulong revBeforePn = app.ProjectRev;
                    var pnViewPerf = new PhaseNoiseView(app);
                    var multBox = (TextBox)pnViewPerf.FindName("MultNBox")!;
                    multBox.Text = "2";
                    assert(app.ProjectRev == revBeforePn && !app.McDirty,
                        $"PhaseNoiseView edit must not bump ProjectRev ({revBeforePn}->{app.ProjectRev}) or dirty Monte Carlo ({app.McDirty})");

                    // 13. Remote Update UI: top-bar badge shows/localizes/hides on skip, UpdateDialog binds assets & auto-check preference persists
                    var fakeUpdate = new RFPlanner.Core.Services.AppUpdateInfo(
                        CurrentVersion: "1.0.0",
                        LatestVersion: "1.1.0",
                        TagName: "v1.1.0",
                        ReleaseName: "RFPlanner v1.1.0",
                        PublishedAtUtc: new DateTimeOffset(2026, 12, 26, 2, 0, 0, TimeSpan.Zero),
                        ReleaseNotes: "TX frequency planning & microstrip tool",
                        HtmlUrl: "https://github.com/MingHu99/RFPlanner/releases/tag/v1.1.0",
                        IsUpdateAvailable: true,
                        InstallerAsset: new RFPlanner.Core.Services.ReleaseAssetInfo("RFPlanner_Setup_v1.1.0_win-x64.exe", "https://github.com/MingHu99/RFPlanner/releases/download/v1.1.0/RFPlanner_Setup_v1.1.0_win-x64.exe", 64_000_000),
                        PortableAsset: new RFPlanner.Core.Services.ReleaseAssetInfo("RFPlanner_Portable_v1.1.0_win-x64.zip", "https://github.com/MingHu99/RFPlanner/releases/download/v1.1.0/RFPlanner_Portable_v1.1.0_win-x64.zip", 60_000_000),
                        ChecksumsAsset: new RFPlanner.Core.Services.ReleaseAssetInfo("SHA256SUMS.txt", "https://github.com/MingHu99/RFPlanner/releases/download/v1.1.0/SHA256SUMS.txt", 256));
                    mw.ApplyPendingUpdateInfo(fakeUpdate);
                    var updBadge = (Button)mw.FindName("UpdateBadgeBtn")!;
                    var updBadgeTxt = (TextBlock)mw.FindName("UpdateBadgeText")!;
                    assert(updBadge.Visibility == Visibility.Visible && updBadgeTxt.Text.Contains("1.1.0", StringComparison.Ordinal),
                        $"MainWindow UpdateBadgeBtn must appear for newer release, got vis={updBadge.Visibility}, txt='{updBadgeTxt.Text}'");
                    var updDlg = new UpdateDialog(app, fakeUpdate, "1.0.0");
                    try
                    {
                        var headline = (TextBlock)updDlg.FindName("HeadlineText")!;
                        var notesBox = (TextBox)updDlg.FindName("ReleaseNotesBox")!;
                        assert(headline.Text.Contains("1.1.0", StringComparison.Ordinal) && notesBox.Text.Contains("microstrip", StringComparison.Ordinal),
                            $"UpdateDialog must display latest version & release notes, got '{headline.Text}'");
                        typeof(UpdateDialog).GetMethod("Skip_Click", flags)!.Invoke(updDlg, [updDlg, new RoutedEventArgs()]);
                    }
                    finally { updDlg.Close(); }
                    mw.SyncUpdateMenuChecks();
                    assert(app.Preferences.SkippedUpdateVersion == "1.1.0" && updBadge.Visibility == Visibility.Collapsed,
                        "Skipping v1.1.0 must persist SkippedUpdateVersion and hide UpdateBadgeBtn");

                    app.LoadPreset(0); // Reset IsDirty=false so mw.Close() does not trigger modal unsaved-changes prompt
                }
                finally { mw.Close(); }
            }
            finally { AppLanguage.SetPreference(prevPref, notify: false); }
        });
    }
}
