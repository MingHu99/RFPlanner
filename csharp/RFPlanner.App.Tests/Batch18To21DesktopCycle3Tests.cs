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

/// <summary>
/// 100% silent headless Desktop regression tests covering Cycle 3 (Batch 21).
/// ZERO foreground windows; zero C: temp files.
/// </summary>
internal static class Batch18To21DesktopCycle3Tests
{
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

    private static void InvokePrivate(object target, string methodName, params object?[] args)
    {
        var mi = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Private method '{methodName}' not found on {target.GetType().Name}");
        mi.Invoke(target, args);
    }

    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("b21_plots_view_flags_incomplete_op1db_and_oip3_data", app =>
        {
            app.LoadPreset(3); // Single-stage or blank-style preset
            app.Project.Stages = new List<Stage>
            {
                new()
                {
                    Id = "amp-inc", Group = "RF", Name = "缺参功放", PartNumber = "PA-INC",
                    Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 3.0,
                    Oip3Dbm = null, Op1dbDbm = null
                }
            };
            app.Project.Config.TargetMinOp1dbDbm = 10.0;
            app.Project.Config.TargetMinIip3Dbm = 0.0;
            app.MarkChanged();

            var view = new PlotsView(app);
            LayoutHeadless(view, 1280, 760);
            view.Refresh();

            var op1Sub = FindNamed<TextBlock>(view, "PlotKpiBackoffSub")!;
            var ip3Sub = FindNamed<TextBlock>(view, "PlotKpiIp3Sub")!;
            assert(op1Sub.Text.Contains("缺 OP1dB", StringComparison.Ordinal) && !op1Sub.Text.Contains('✓'),
                $"Expected incomplete OP1dB danger text, got '{op1Sub.Text}'");
            assert(ip3Sub.Text.Contains("缺 OIP3", StringComparison.Ordinal) && !ip3Sub.Text.Contains('✓'),
                $"Expected incomplete OIP3 danger text, got '{ip3Sub.Text}'");

            // Even with no target set, must NOT claim "全级线性无压缩"
            app.Project.Config.TargetMinOp1dbDbm = null;
            app.Project.Config.TargetMinIip3Dbm = null;
            app.MarkChanged();
            view.Refresh();
            assert(op1Sub.Text.Contains("缺 OP1dB", StringComparison.Ordinal) && !op1Sub.Text.Contains("全级线性无压缩", StringComparison.Ordinal),
                $"Expected incomplete OP1dB warning without target, got '{op1Sub.Text}'");
        });

        check("b21_system_settings_live_model_preview_updates_before_apply", app =>
        {
            // Set high input power so CompPropCheck visibly changes Pout immediately in draft preview
            app.Project.Config.InputPowerDbm = -5.0;
            app.Project.Config.Iip3Method = Iip3Method.CoherentVoltage;
            app.Project.Config.EnableCompressionPropagation = false;
            app.MarkChanged();

            var dlg = new SystemSettingsDialog(app);
            if (dlg.Content is FrameworkElement content)
                LayoutHeadless(content, 720, 610);

            var actIip3 = FindNamed<TextBlock>(dlg, "ActIip3Text")!;
            var compChk = FindNamed<CheckBox>(dlg, "CompPropCheck")!;
            var gainBox = FindNamed<TextBox>(dlg, "TargetGainBox")!;
            var getDraft = typeof(SystemSettingsDialog).GetMethod("GetDraftProjectAndEval", BindingFlags.NonPublic | BindingFlags.Instance)!;

            string iip3Coh = actIip3.Text;
            var draftBefore = ((ChainProject Proj, EvaluationResult Eval, bool ModelChanged))getDraft.Invoke(dlg, null)!;
            double poutLin = draftBefore.Eval.Summary.OutputPowerDbm;
            int spurCountBeforeGainEdit = dlg.SpurPreviewComputeCount;

            // Typing in non-spur spec box must NOT trigger extra spur recomputation
            gainBox.Text = "12.5";
            assert(dlg.SpurPreviewComputeCount == spurCountBeforeGainEdit,
                $"Editing non-spur spec box must preserve spur preview cache, count jumped {spurCountBeforeGainEdit} -> {dlg.SpurPreviewComputeCount}");

            // Clicking NonCoherentPower must update ActIip3Text immediately BEFORE Apply/OK
            InvokePrivate(dlg, "Iip3Rss_Click", dlg, new RoutedEventArgs());
            string iip3Rss = actIip3.Text;
            assert(!string.Equals(iip3Coh, iip3Rss, StringComparison.Ordinal),
                $"Switching to NonCoherentPower must immediately update live IIP3 preview (both were '{iip3Coh}')");
            assert(app.Project.Config.Iip3Method == Iip3Method.CoherentVoltage,
                "Live preview must NOT mutate live Project.Config before Apply/OK");

            // Toggling CompPropCheck must immediately update draft compressed OutputPowerDbm BEFORE Apply/OK
            compChk.IsChecked = true;
            var draftAfter = ((ChainProject Proj, EvaluationResult Eval, bool ModelChanged))getDraft.Invoke(dlg, null)!;
            double poutComp = draftAfter.Eval.Summary.OutputPowerDbm;
            assert(Math.Abs(poutLin - poutComp) > 0.1,
                $"Enabling CompPropCheck must immediately update draft compressed output power ({poutLin:F2} vs {poutComp:F2})");
        });

        check("b21_undo_redo_restores_whatif_threshold_when_target_null", app =>
        {
            app.Project.Config.TargetMaxSpurDbc = null;
            app.WhatIfThresholdDbc = -65.0;
            app.MarkChanged();

            app.PushUndo();
            app.Project.Config.TargetMaxSpurDbc = -90.0;
            app.WhatIfThresholdDbc = -90.0;

            assert(app.Undo(), "Undo must succeed");
            assert(app.Project.Config.TargetMaxSpurDbc == null, "Undo must restore null TargetMaxSpurDbc");
            assert(Math.Abs(app.WhatIfThresholdDbc - (-65.0)) < 1e-6,
                $"Undo must restore WhatIfThresholdDbc=-65.0 even when TargetMaxSpurDbc is null, got {app.WhatIfThresholdDbc}");

            assert(app.Redo(), "Redo must succeed");
            assert(app.Project.Config.TargetMaxSpurDbc == -90.0, "Redo must restore -90.0 TargetMaxSpurDbc");
            assert(Math.Abs(app.WhatIfThresholdDbc - (-90.0)) < 1e-6,
                $"Redo must restore WhatIfThresholdDbc=-90.0, got {app.WhatIfThresholdDbc}");
        });

        check("b21_narrowband_sfb_and_spur_ui_preserve_sub_khz_precision", app =>
        {
            // 1. Narrowband SFB channel (10.001..10.009 MHz) reopened in StageEditorDialog preserves exact frequencies
            var sfb = new Stage
            {
                Id = "sfb-nb", Group = "IF", Name = "窄带滤波组", PartNumber = "SFB-NB",
                Kind = StageKind.SwitchFilterBank, GainDb = -2.0, NfDb = 2.0,
                FilterBank = new FilterBankSpec
                {
                    AutoSelectByFreq = true,
                    Channels = new List<FilterBankChannel>
                    {
                        new()
                        {
                            Id = "c1", Name = "CH1", Enabled = true, FilterType = FilterType.BandPass,
                            FreqStartMhz = 10.001, FreqStopMhz = 10.009, InsertionLossDb = 2.15, RejectionDb = 55.5,
                            StopbandBands = new List<FilterStopbandSpec>
                            {
                                new() { FreqStartMhz = 10.025, FreqStopMhz = 10.075, RejectionDb = 62.5 }
                            }
                        }
                    }
                }
            };
            app.Project.Config.CenterFreqMhz = 10.005;
            app.Project.Config.BandwidthMhz = 0.001;
            app.Project.Stages = new List<Stage> { sfb };
            app.MarkChanged();

            var dlg = new StageEditorDialog(app, 0);
            if (dlg.Content is FrameworkElement content)
                LayoutHeadless(content, 860, 680);

            var saveBtn = FindNamed<Button>(dlg, "SaveBtn")!;
            assert(saveBtn.IsEnabled, "Narrowband SFB (10.001..10.009 MHz) must pass StageEditorDialog validation");
            var buildMi = typeof(StageEditorDialog).GetMethod("BuildDraftStage", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var built = (Stage)buildMi.Invoke(dlg, null)!;
            var ch = built.FilterBank!.Channels[0];
            assert(Math.Abs(ch.FreqStartMhz - 10.001) < 1e-6 && Math.Abs(ch.FreqStopMhz - 10.009) < 1e-6,
                $"Narrowband SFB channel collapsed on reopen: {ch.FreqStartMhz}..{ch.FreqStopMhz}");
            assert(Math.Abs(ch.StopbandBands[0].FreqStartMhz - 10.025) < 1e-6 && Math.Abs(ch.StopbandBands[0].FreqStopMhz - 10.075) < 1e-6,
                $"Narrowband SFB stopband collapsed on reopen: {ch.StopbandBands[0].FreqStartMhz}..{ch.StopbandBands[0].FreqStopMhz}");

            // 2. Narrowband HF/455kHz FreqSpurView preserves 1 kHz BW and LO < 10 MHz
            app.Project.Config.CenterFreqMhz = 2.0;
            app.Project.Config.BandwidthMhz = 0.001;
            app.Project.Stages = new List<Stage>
            {
                new()
                {
                    Id = "mx-hf", Group = "变频", Name = "短波混频", PartNumber = "MX-HF", Kind = StageKind.Mixer,
                    GainDb = -6.0, NfDb = 6.5, Oip3Dbm = 20.0, Op1dbDbm = 10.0,
                    Mixer = new MixerSpec { Mode = MixerMode.LowSideDown, LoFreqMhz = 1.545, AutoTrackLo = false, TargetIfMhz = 0.455 }
                }
            };
            app.SyncSpurFromActiveMixer();
            app.MarkChanged();

            var spurView = new FreqWorkbenchView(app);
            LayoutHeadless(spurView, 1280, 760);
            spurView.Refresh();
            var ifBwBox = FindNamed<TextBox>(spurView, "IfBwBox")!;
            assert(ifBwBox.Text == "0.001", $"Expected narrowband IfBwBox '0.001', got '{ifBwBox.Text}'");
            var cfgField = typeof(FreqWorkbenchView).GetField("_lastActiveSpurConfig", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var activeCfg = (SpurAnalysisConfig?)cfgField.GetValue(spurView);
            assert(activeCfg != null && activeCfg.LoFreqMhz < 2.0 && Math.Abs(activeCfg.IfBwMhz - 0.001) < 1e-6,
                $"FreqSpurView must preserve LO=1.545 MHz & BW=0.001 MHz (got LO={activeCfg?.LoFreqMhz}, BW={activeCfg?.IfBwMhz})");
        });

        check("b21_callout_nan_sanitization_and_hidden_theme_dirty_deferral", _ =>
        {
            // 1. Corrupt NaN/Infinity pinned callout must sanitize safely and render without throwing
            var chart = new RfChartCanvas();
            chart.SetLineChart("Sanitize", "dB", new List<string> { "S1", "S2" }, new List<ChartSeries>
            {
                new() { Name = "G", Values = new List<double?> { 10.0, 20.0 }, Color = Colors.DeepSkyBlue }
            });
            chart.ImportPinnedCallouts(new[]
            {
                new PinnedCalloutRecord
                {
                    ChartKey = "test",
                    ChartMode = "Line",
                    NormX = double.NaN,
                    NormY = double.PositiveInfinity,
                    HasDataCoords = true,
                    DataX = double.NaN,
                    DataY = double.NegativeInfinity,
                    OffsetX = double.NegativeInfinity,
                    OffsetY = double.NaN,
                    Lines = new List<PinnedCalloutLine> { new() { Text = null!, ColorHex = "invalid-hex" } }
                }
            });
            var bmp = chart.RenderToBitmap(420, 240, scale: 1.0);
            assert(bmp != null && bmp.PixelWidth == 420 && bmp.PixelHeight == 240,
                "RfChartCanvas must render cleanly after importing corrupt NaN/Infinity callout");

            // 2. Hidden custom controls must set IsThemeDirty when theme changes while collapsed
            chart.Visibility = Visibility.Collapsed;
            var map = new FreqPlanMapCanvas { Visibility = Visibility.Collapsed };
            var conn = new ChainConnectorOverlay { Visibility = Visibility.Collapsed };

            static void InvokeAppThemeChanged(object target)
            {
                var mi = target.GetType().GetMethod(
                    "OnThemeChanged",
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    binder: null,
                    types: [typeof(AppThemeMode)],
                    modifiers: null)
                    ?? throw new InvalidOperationException($"OnThemeChanged(AppThemeMode) not found on {target.GetType().Name}");
                mi.Invoke(target, [AppThemeMode.Dark]);
            }

            InvokeAppThemeChanged(chart);
            InvokeAppThemeChanged(map);
            InvokeAppThemeChanged(conn);

            assert(chart.IsThemeDirty, "Collapsed RfChartCanvas must record deferred _themeDirty");
            assert(map.IsThemeDirty, "Collapsed FreqPlanMapCanvas must record deferred _themeDirty");
            assert(conn.IsThemeDirty, "Collapsed ChainConnectorOverlay must record deferred _themeDirty");
        });
    }
}
