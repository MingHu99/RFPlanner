using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RFPlanner.App.Controls;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Tests;

/// <summary>
/// V1.2.1 desktop engineering &amp; lifecycle regression tests:
/// - Blocker / EVM / Bathtub / Constellation memoization &amp; invalidation in AppController.
/// - Async Monte Carlo mid-run McConfig mutation detection &amp; clean state/status recovery.
/// - DiagramView does not leak AppController.ProjectSaved subscription before Loaded.
/// </summary>
internal static class V121EngineeringDesktopTests
{
    public static void RunAll(Action<string, Action<AppController>> check, Action<bool, string> assert)
    {
        check("v121_controller_blocker_evm_bathtub_constellation_caching", app =>
        {
            app.LoadPreset(0);

            var blk1 = app.AnalyzeBlockers();
            var blk2 = app.AnalyzeBlockers();
            assert(ReferenceEquals(blk1, blk2), "Repeated AnalyzeBlockers with unchanged state must hit cache");

            app.Blockers[0].PowerDbm += 3.0;
            var blk3 = app.AnalyzeBlockers();
            assert(!ReferenceEquals(blk1, blk3), "Mutating Blocker power must invalidate AnalyzeBlockers cache");

            var evm1 = app.AnalyzeModulationEvm();
            var evm2 = app.AnalyzeModulationEvm();
            assert(ReferenceEquals(evm1, evm2), "Repeated AnalyzeModulationEvm must hit cache");

            var bt1 = app.SweepModulationEvmBathtub();
            var bt2 = app.SweepModulationEvmBathtub();
            assert(ReferenceEquals(bt1, bt2), "Repeated SweepModulationEvmBathtub must hit cache");

            var con1 = app.AnalyzeModulationConstellation();
            var con2 = app.AnalyzeModulationConstellation();
            assert(ReferenceEquals(con1, con2), "Repeated AnalyzeModulationConstellation must hit cache");

            // Display-only toggles must NOT invalidate physical calculation caches
            app.EvmUseDbUnit = !app.EvmUseDbUnit;
            app.EvmShowIdealPoints = !app.EvmShowIdealPoints;
            assert(ReferenceEquals(evm1, app.AnalyzeModulationEvm()), "Display-only EVM unit toggle must keep EVM cache");
            assert(ReferenceEquals(con1, app.AnalyzeModulationConstellation()), "Display-only ideal-point toggle must keep Constellation cache");

            // Changing EVM physics config MUST invalidate all 3 EVM caches
            app.EvmConfig.PaprDb += 1.5;
            var evm3 = app.AnalyzeModulationEvm();
            var bt3 = app.SweepModulationEvmBathtub();
            var con3 = app.AnalyzeModulationConstellation();
            assert(!ReferenceEquals(evm1, evm3), "Mutating EvmConfig must invalidate AnalyzeModulationEvm cache");
            assert(!ReferenceEquals(bt1, bt3), "Mutating EvmConfig must invalidate SweepModulationEvmBathtub cache");
            assert(!ReferenceEquals(con1, con3), "Mutating EvmConfig must invalidate AnalyzeModulationConstellation cache");
        });

        check("v121_async_monte_carlo_detects_midrun_config_mutation_and_clears_running_flag", app =>
        {
            app.LoadPreset(0);
            app.McConfig.Iterations = 1500;
            app.McDirty = true;

            bool sawNotRunningOnNotify = false;
            void OnStateChanged()
            {
                if (!app.IsMonteCarloRunning) sawNotRunningOnNotify = true;
            }
            app.StateChanged += OnStateChanged;
            try
            {
                var task = app.RunMonteCarloAsync();
                assert(app.IsMonteCarloRunning, "IsMonteCarloRunning should be true immediately after starting async run");
                // Mutate McConfig mid-run without touching ProjectRev
                app.McConfig.Seed += 99;

                // Pump WPF dispatcher until the async continuation finishes on STA thread
                var dispatcher = Dispatcher.CurrentDispatcher;
                var frame = new DispatcherFrame();
                _ = task.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
                Dispatcher.PushFrame(frame);
                task.GetAwaiter().GetResult();

                assert(!app.IsMonteCarloRunning, "IsMonteCarloRunning must be false after stale discard");
                assert(app.McDirty, "Mid-run McConfig edit must keep McDirty=true");
                assert(app.McResult == null, "Stale MC result must not overwrite McResult");
                assert(sawNotRunningOnNotify, "IsMonteCarloRunning must already be false when Notify() fires");
                assert(app.StatusMessageSeverity == StatusSeverity.Warning, $"Stale MC discard should update status bar to Warning, got {app.StatusMessageSeverity}");
            }
            finally
            {
                app.StateChanged -= OnStateChanged;
            }
        });

        check("v121_diagram_view_no_preload_event_subscription_leak", app =>
        {
            var field = typeof(AppController).GetField("ProjectSaved", BindingFlags.Instance | BindingFlags.NonPublic);
            assert(field != null, "Expected backing delegate field for AppController.ProjectSaved");
            int before = ((Delegate?)field!.GetValue(app))?.GetInvocationList().Length ?? 0;

            var dv = new DiagramView(app, initialRefresh: false);
            int afterCtor = ((Delegate?)field.GetValue(app))?.GetInvocationList().Length ?? 0;
            assert(afterCtor == before, $"Constructing unloaded DiagramView must not subscribe to ProjectSaved (before={before}, after={afterCtor})");
            _ = dv;
        });

        check("v121_mc_view_blocks_invalid_op1db_target", app =>
        {
            var mv = new MonteCarloView(app);
            app.McUseTempTargets = true;
            app.McConfig.TargetMinOp1dbDbm = 20.0;
            mv.Refresh();

            var op1Box = (System.Windows.Controls.TextBox?)mv.FindName("TgtOp1Box");
            var runBtn = (System.Windows.Controls.Button?)mv.FindName("RunMcBtn");
            assert(op1Box != null && runBtn != null, "Expected TgtOp1Box and RunMcBtn in MonteCarloView");

            op1Box!.Text = "not-a-number";
            assert(Equals(op1Box.Tag, "Invalid"), "Malformed TgtOp1Box must set Tag=Invalid");
            var runClick = typeof(MonteCarloView).GetMethod("RunMc_Click", BindingFlags.Instance | BindingFlags.NonPublic);
            assert(runClick != null, "Expected RunMc_Click handler");
            runClick!.Invoke(mv, new object?[] { runBtn, new System.Windows.RoutedEventArgs() });

            assert(app.McResult == null, "B-P0-04 invalid OP1dB threshold must block Monte Carlo execution");
            assert(app.StatusMessageSeverity == StatusSeverity.Warning, "Blocked MC run must report Warning status");
        });

        check("v121_charts_p1_p2_evm_no_50pct_trunc_db_breakdown_logpn_and_zero_var_mc", app =>
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;

            // 1. A-P1-01 & A-P1-02: EVM % bathtub retains raw values > 50% (viewport clipped, not data truncated) & dB breakdown uses horizontal negative-dB bars
            app.LoadPreset(3); // Blank chain
            app.Project.States.Clear();
            app.Project.Config.BandwidthMhz = 100.0;
            app.Project.Config.InputPowerDbm = -104.0;
            app.Project.Stages = [new Stage { Id = "a", Name = "A", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 0.0, Oip3Dbm = 40.0, Op1dbDbm = 25.0 }];
            app.PushUndo();
            app.Notify();
            app.EvmConfig = ModulationEvmConfig.FromPreset(ModulationPreset.Qam256Ofdm);
            app.EvmConfig.SourceEvmPct = 0.0;
            app.ActiveChartMetric = ChartMetric.ModulationEvm;
            app.EvmSubViewMode = 0;
            app.EvmUseDbUnit = false;
            var pv = new PlotsView(app);
            pv.Width = 1200; pv.Height = 720;
            pv.Measure(new System.Windows.Size(1200, 720)); pv.Arrange(new System.Windows.Rect(0, 0, 1200, 720)); pv.UpdateLayout();
            pv.Refresh();
            var cc = (RfChartCanvas)pv.FindName("ChartCanvas")!;
            var serList = ((IEnumerable<ChartSeries>)typeof(RfChartCanvas).GetField("_series", flags)!.GetValue(cc)!).ToList();
            double maxVal = serList[0].Values.Where(v => v.HasValue).Max(v => v!.Value);
            assert(maxVal > 100.0, $"A-P1-01 EVM % curve must preserve raw values >50%, got max={maxVal:F2}%");

            app.EvmSubViewMode = 2;
            app.EvmUseDbUnit = true;
            pv.Refresh();
            var hMin = (double?)typeof(RfChartCanvas).GetField("_hbarBaselineMin", flags)!.GetValue(cc);
            assert(hMin.HasValue && hMin.Value <= -79.0, $"A-P1-02 EVM breakdown in dB mode must use negative floor baseline, got {hMin}");

            // 2. B-P1-09: Log phase-noise chart preserves exact narrow integration span [1.00, 1.01] MHz without 1.1x expansion
            cc.SetLogPhaseNoiseChart("PN", [new RfChartCanvas.LogPnSeries { Name = "LO", Color = System.Windows.Media.Colors.Blue, Points = [(1e3, -100.0), (1e7, -140.0)] }], 1_000_000.0, 1_010_000.0);
            double stopHz = (double)typeof(RfChartCanvas).GetField("_logPnIntStopHz", flags)!.GetValue(cc)!;
            assert(Math.Abs(stopHz - 1_010_000.0) < 1.0, $"B-P1-09 narrow integration stop must stay 1.01 MHz (not 1.10 MHz), got {stopHz}");

            // 3. B-P2-03: Zero-variance Monte Carlo renders strict 4-point vertical step CDF and empty-state Tornado
            app.Project.Stages[0].GainTolDb = 0.0;
            app.Project.Stages[0].NfTolDb = 0.0;
            app.Project.Stages[0].Oip3TolDb = 0.0;
            app.McConfig.Iterations = 100;
            app.RunMonteCarloNow();
            var mv = new MonteCarloView(app);
            typeof(MonteCarloView).GetField("_mcViewTab", flags)!.SetValue(mv, 1);
            mv.Refresh();
            var hc = (RfChartCanvas)mv.FindName("HistChart")!;
            var cdfSeries = ((IEnumerable<ChartSeries>)typeof(RfChartCanvas).GetField("_series", flags)!.GetValue(hc)!).ToList();
            assert(cdfSeries.Count == 1 && cdfSeries[0].Values.Count == 4 && cdfSeries[0].Values[1] == 0.0 && cdfSeries[0].Values[2] == 100.0,
                "B-P2-03 zero-variance MC CDF must be a 4-point vertical step (0% -> 100%)");
        });

        check("v121_vva_curve_editor_bidirectional_sync_and_evm_power_share_precision", app =>
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            app.LoadPreset(0);
            int attIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Attenuator && s.EffectiveAttenuatorType() == AttenuatorType.Dsa);
            assert(attIdx >= 0, "Preset 0 must have a DSA attenuator stage");

            // 1. StageEditorDialog: DSA shows step row & hides VVA curve; VVA hides step row & shows VVA curve with live bidirectional sync
            var dlg = new StageEditorDialog(app, attIdx);
            var stepRow = (System.Windows.UIElement)dlg.FindName("AttenStepRow")!;
            var vvaPanel = (System.Windows.UIElement)dlg.FindName("VvaCurvePanel")!;
            var vvaVBox = (TextBox)dlg.FindName("VvaCtrlVoltageBox")!;
            var gainBox = (TextBox)dlg.FindName("GainBox")!;
            var vvaCanvas = (Canvas)dlg.FindName("VvaCurveCanvas")!;

            assert(stepRow.Visibility == System.Windows.Visibility.Visible && vvaPanel.Visibility == System.Windows.Visibility.Collapsed,
                "DSA mode must show AttenStepRow and hide VvaCurvePanel");

            typeof(StageEditorDialog).GetMethod("AttVva_Click", flags)!.Invoke(dlg, [dlg, new System.Windows.RoutedEventArgs()]);
            assert(stepRow.Visibility == System.Windows.Visibility.Collapsed && vvaPanel.Visibility == System.Windows.Visibility.Visible,
                "VVA mode must hide AttenStepRow and show VvaCurvePanel");
            assert(vvaCanvas.Children.Count > 4, "VVA curve preview canvas must draw axes, polyline and operating marker");

            // Control voltage -> GainBox forward linkage (DefaultPositive5V: 3.0 V -> 16.5 dB attenuation -> -16.5 dB gain)
            vvaVBox.Text = "3.0";
            assert(double.TryParse(gainBox.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double gFromV)
                && Math.Abs(gFromV - (-16.5)) < 0.05,
                $"Setting VVA Vctrl=3.0V must update GainBox to -16.5 dB, got '{gainBox.Text}'");

            // GainBox -> Control voltage inverse linkage (-8.5 dB -> 2.0 V)
            gainBox.Text = "-8.5";
            assert(double.TryParse(vvaVBox.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double vFromG)
                && Math.Abs(vFromG - 2.0) < 0.05,
                $"Setting GainBox=-8.5 dB must back-solve Vctrl=2.0V, got '{vvaVBox.Text}'");

            // 2. EVM breakdown right-rail power share never rounds non-zero small shares (e.g. 0.11%, 0.02%) to misleading "0%"
            app.ActiveChartMetric = ChartMetric.ModulationEvm;
            app.EvmSubViewMode = 3;
            var pv = new PlotsView(app);
            pv.Width = 1280; pv.Height = 760;
            pv.Measure(new System.Windows.Size(1280, 760)); pv.Arrange(new System.Windows.Rect(0, 0, 1280, 760)); pv.UpdateLayout();
            pv.Refresh();
            var list = (StackPanel)pv.FindName("EvmBreakdownList")!;
            var shares = list.Children.OfType<Grid>()
                .Select(r => (Val: ((TextBlock)r.Children[1]).Text, Share: ((TextBlock)r.Children[2]).Text))
                .ToList();
            assert(shares.Count == 6, $"Expected 6 EVM breakdown rows, got {shares.Count}");
            foreach (var row in shares)
            {
                if (row.Val == "0.00%")
                    assert(row.Share == "0%", $"Displayed 0.00% EVM source must show '0%' share, got '{row.Share}'");
                else if (!row.Val.StartsWith("-120"))
                    assert(row.Share != "0%", $"Non-zero EVM source ({row.Val}) must not display misleading '0%' share, got '{row.Share}'");
            }
        });
    }
}
