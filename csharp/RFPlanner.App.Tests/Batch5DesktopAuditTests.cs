using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Tests;

internal static class Batch5DesktopAuditTests
{
    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("b5_app_icon_decodes_multires_new_ico", app =>
        {
            var bmp16 = AppIconHelper.CreateAppIcon(16) as BitmapSource;
            var bmp32 = AppIconHelper.CreateAppIcon(32) as BitmapSource;
            var bmp64 = AppIconHelper.CreateAppIcon(64) as BitmapSource;
            var bmp256 = AppIconHelper.CreateAppIcon(256) as BitmapSource;
            assert(bmp16 != null && bmp16.PixelWidth == 16 && bmp16.PixelHeight == 16,
                $"Expected 16x16 frame in RFPlanner.ico, got {bmp16?.PixelWidth}x{bmp16?.PixelHeight}");
            assert(bmp32 != null && bmp32.PixelWidth == 32 && bmp32.PixelHeight == 32,
                $"Expected 32x32 frame in RFPlanner.ico, got {bmp32?.PixelWidth}x{bmp32?.PixelHeight}");
            assert(bmp64 != null && bmp64.PixelWidth == 64 && bmp64.PixelHeight == 64,
                $"Expected 64x64 frame in RFPlanner.ico, got {bmp64?.PixelWidth}x{bmp64?.PixelHeight}");
            assert(bmp256 != null && bmp256.PixelWidth == 256 && bmp256.PixelHeight == 256,
                $"Expected 256x256 frame in RFPlanner.ico, got {bmp256?.PixelWidth}x{bmp256?.PixelHeight}");

            var converted = new FormatConvertedBitmap(bmp64!, PixelFormats.Bgra32, null, 0);
            byte[] pixels = new byte[converted.PixelWidth * converted.PixelHeight * 4];
            converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);
            int opaquePixels = 0;
            for (int i = 3; i < pixels.Length; i += 4)
                if (pixels[i] > 200) opaquePixels++;
            assert(opaquePixels > (converted.PixelWidth * converted.PixelHeight) / 3,
                $"Decoded RFPlanner.ico appears mostly empty (opaque={opaquePixels})");

            // Every window and modal dialog must share the exact same unified AppIconHelper icon source
            var mw = new MainWindow(app);
            var sysDlg = new SystemSettingsDialog(app);
            var stageDlg = new StageEditorDialog(app, 0);
            var spurDlg = new SpurTableEditorDialog("Mix", MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced));
            var libDlg = new LibraryEntryEditorDialog(null);
            assert(ReferenceEquals(mw.Icon, bmp64), "MainWindow.Icon must use AppIconHelper.CreateAppIcon(64)");
            assert(ReferenceEquals(sysDlg.Icon, bmp32) && ReferenceEquals(stageDlg.Icon, bmp32)
                && ReferenceEquals(spurDlg.Icon, bmp32) && ReferenceEquals(libDlg.Icon, bmp32),
                "All modal dialogs must share the exact same unified AppIconHelper.CreateAppIcon(32)");
            mw.Close(); sysDlg.Close(); stageDlg.Close(); spurDlg.Close(); libDlg.Close();
        });

        check("b5_narrow_canvas_clamp_guards_prevent_render_crash", app =>
        {
            var chart = new RfChartCanvas();
            var pnSeries = new List<RfChartCanvas.LogPnSeries>
            {
                new()
                {
                    Name = "LO1", Color = Colors.DodgerBlue,
                    Points = [(100.0, -70.0), (1000.0, -95.0), (10000.0, -115.0), (1e6, -135.0)]
                }
            };
            void RenderTight(FrameworkElement el, int w, int h, string label)
            {
                el.Measure(new Size(w, h));
                el.Arrange(new Rect(0, 0, w, h));
                var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(el);
                assert(rtb.PixelWidth == w && rtb.PixelHeight == h, $"{label} failed to render at {w}x{h}");
            }

            chart.SetLogPhaseNoiseChart("超长相位噪声标题用于测试窄屏截断与无崩溃渲染", pnSeries, 1000.0, 1e6, 10000.0, -115.0);
            RenderTight(chart, 140, 70, "Tight LogPn chart");

            var eval = app.GetCachedEval();
            int mxIdx = app.Project.Stages.FindIndex(s => s.Mixer != null);
            var spCfg = SpurAnalysisConfig.FromChainMixer(app.Project, eval, mxIdx)!;
            var spRes = SpurEngine.AnalyzeSpurs(spCfg);
            chart.SetSpurChart(spRes, null, useGhz: true, thresholdDbc: -65.0);
            RenderTight(chart, 140, 70, "Tight SpurChart");

            chart.SetSpurSpectrumChart(spRes, null, useGhz: true, thresholdDbc: -65.0);
            RenderTight(chart, 140, 70, "Tight SpurSpectrumChart");

            var activeMixers = new List<ActiveMixerNode>();
            for (int i = 0; i < app.Project.Stages.Count && i < eval.Stages.Count; i++)
            {
                if (app.Project.Stages[i].Mixer is { } mx && !eval.Stages[i].Bypassed)
                {
                    double fIn = eval.Stages[i].FreqInMhz;
                    double fLo = eval.Stages[i].EffectiveLoFreqMhz ?? mx.LoFreqMhz;
                    activeMixers.Add(new ActiveMixerNode
                    {
                        StageIndex = i, StageNumber = i + 1, StageName = app.Project.Stages[i].Name,
                        Mode = mx.Mode, FreqInMhz = fIn, LoFreqMhz = fLo,
                        FreqOutMhz = eval.Stages[i].FreqOutMhz,
                        LocalImageMhz = FreqPlanEngine.ComputeLocalImageMhz(fIn, fLo, mx.Mode)
                    });
                }
            }
            var fpAnalysis = FreqPlanEngine.Analyze(activeMixers, eval.Summary.EffectiveFreqMhz, eval.Summary.EffectiveBandwidthMhz, includeCascaded: true);
            var fpRows = activeMixers.Select((m, idx) => new FreqPlanMapCanvas.StageBandRow
            {
                ActiveOrdinal = idx,
                Label = $"S{m.StageNumber} {m.StageName}",
                ModeShort = m.Mode == MixerMode.UpConvert ? "上变频" : "下变频",
                FreqInMhz = m.FreqInMhz,
                FreqOutMhz = m.FreqOutMhz,
                LoFreqMhz = m.LoFreqMhz,
                ImageFreqMhz = m.LocalImageMhz,
                BandwidthMhz = eval.Summary.EffectiveBandwidthMhz,
                CascadedResponses = fpAnalysis.GetForMixer(idx).ToList()
            }).ToList();
            var fpCanvas = new FreqPlanMapCanvas();
            fpCanvas.UpdateData(fpRows, fpAnalysis, FreqDisplayUnit.Ghz, perStageAutoScale: false);
            fpCanvas.Measure(new Size(180, 90));
            fpCanvas.Arrange(new Rect(0, 0, 180, 90));
            var rtb = new RenderTargetBitmap(180, 90, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(fpCanvas);
            assert(rtb.PixelWidth == 180 && rtb.PixelHeight == 90, "Tight FreqPlanMapCanvas failed to render");
        });

        check("b5_cascade_tx_kpi_and_state_compare_oip3_isolation", app =>
        {
            app.LoadPreset(2); // TX preset
            app.Project.Config.Direction = ChainDirection.Transmit;
            app.Project.Config.TargetMinIip3Dbm = 99.0; // RX-only spec that would FAIL if mistakenly attached to TX OIP3!
            app.ShowStateCompare = true;
            app.MarkChanged();

            var view = new CascadeView(app);
            view.Refresh();

            // Locate the ∑OIP3 KPI card and ensure it does NOT carry an RX IIP3 failure badge
            bool foundOip3Card = false;
            foreach (UIElement child in view.TopKpiRibbon.Children)
            {
                string cardText = string.Join(" | ", findTextBlocks(child).Select(t => t.Text));
                if (cardText.Contains("∑OIP3"))
                {
                    foundOip3Card = true;
                    assert(!cardText.Contains("✗") && !cardText.Contains("IIP3"),
                        $"TX ∑OIP3 KPI card leaked RX IIP3 fail badge: '{cardText}'");
                }
            }
            assert(foundOip3Card, "TX CascadeView did not render ∑OIP3 KPI card");
            assert(Equals(view.ColStateIp3.Header, "OIP3"), $"TX StateCompareGrid header expected 'OIP3', got '{view.ColStateIp3.Header}'");
            var rows = view.StateCompareGrid.ItemsSource.Cast<CascadeView.StateCompareRowVm>().ToList();
            var eval0 = app.GetCachedEval();
            string expectedOip3 = CascadeEngine.FormatOpt(eval0.Summary.TotalOip3Dbm);
            assert(rows.Count > 0 && rows[0].Iip3 == expectedOip3,
                $"TX StateCompareGrid expected OIP3 '{expectedOip3}', got '{rows.FirstOrDefault()?.Iip3}'");
        });

        check("b5_freqplan_hides_cascaded_btn_and_views_isolate_callout_context_keys", app =>
        {
            // FreqWorkbenchView switches cleanly to NoMixerPanel when switching to 0-mixer blank preset
            var fpView = new FreqWorkbenchView(app);
            fpView.Refresh();
            assert(fpView.MainWorkbenchGrid.Visibility == Visibility.Visible && fpView.NoMixerPanel.Visibility == Visibility.Collapsed,
                "Dual-conversion preset should show MainWorkbenchGrid");
            app.LoadPreset(3); // blank single-amp chain (0 mixers)
            fpView.Refresh();
            assert(fpView.MainWorkbenchGrid.Visibility == Visibility.Collapsed && fpView.NoMixerPanel.Visibility == Visibility.Visible,
                "0-mixer preset must hide MainWorkbenchGrid and show NoMixerPanel");

            // SParamView, MonteCarloView, PhaseNoiseView, FreqSpurView isolate CalloutContextKey
            app.LoadPreset(0);
            var spView = new SParamView(app);
            spView.Refresh();
            string spKey0 = spView.SParamChart.CalloutContextKey;
            assert(spKey0.Contains("seg0:tab0", StringComparison.Ordinal), $"Expected SParam CalloutContextKey 'seg0:tab0', got '{spKey0}'");
            spView.SpTabSmithBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            assert(spView.SParamChart.CalloutContextKey != spKey0, "SParamView tab switch must change CalloutContextKey");

            app.RunMonteCarloNow();
            var mcView = new MonteCarloView(app);
            mcView.Refresh();
            string mcHistGain = mcView.HistChart.CalloutContextKey;
            string mcTornGain = mcView.TornadoChart.CalloutContextKey;
            app.ActiveMcMetric = McMetric.Nf;
            mcView.Refresh();
            assert(mcView.HistChart.CalloutContextKey != mcHistGain && mcView.TornadoChart.CalloutContextKey != mcTornGain,
                "MonteCarloView metric switch must change HistChart & TornadoChart CalloutContextKey");

            var pnView = new PhaseNoiseView(app);
            pnView.Refresh();
            string pnKeySingle = pnView.PnChart.CalloutContextKey;
            app.PnLoMode = PhaseNoiseLoMode.CombinedDual;
            pnView.Refresh();
            assert(pnView.PnChart.CalloutContextKey == "dual" && pnView.PnChart.CalloutContextKey != pnKeySingle,
                $"PhaseNoiseView CalloutContextKey expected 'dual' != '{pnKeySingle}', got '{pnView.PnChart.CalloutContextKey}'");

            var spurView = new FreqWorkbenchView(app);
            spurView.Refresh();
            string spurKey0 = spurView.SpurChart.CalloutContextKey;
            app.SpurChartViewMode = SpurChartMode.SpurLines;
            spurView.Refresh();
            assert(spurView.SpurChart.CalloutContextKey != spurKey0, "FreqWorkbenchView mode switch must change CalloutContextKey");
        });

        check("b5_dialogs_validation_adc_rendering_and_dark_theme_symbols", app =>
        {
            // 1. SpurTableEditorDialog disables OkBtn on invalid RefRfBox
            var spurDlg = new SpurTableEditorDialog("MixTest", MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced));
            spurDlg.RefRfBox.Text = "not-a-number";
            assert(!spurDlg.OkBtn.IsEnabled, "SpurTableEditorDialog must disable OkBtn on invalid RefRfBox");
            spurDlg.RefRfBox.Text = "-10";
            assert(spurDlg.OkBtn.IsEnabled, "SpurTableEditorDialog must re-enable OkBtn after fixing RefRfBox");
            spurDlg.Close();

            // 2. LibraryEntryEditorDialog rejects inverted BPF start >= stop, and allows clearing FilterRejectionDb to null
            var fltEntry = new LibraryEntry
            {
                Id = "lib-flt-b5", Vendor = "Mini-Circuits", FreqRange = "1–2 GHz",
                Stage = new Stage
                {
                    Id = "lib-flt-b5", Name = "BPF", PartNumber = "BPF-1500", Kind = StageKind.Filter,
                    FilterType = FilterType.BandPass, GainDb = -2.0, NfDb = 2.0,
                    FilterPassbandStartMhz = 1000.0, FilterPassbandStopMhz = 2000.0, FilterRejectionDb = 55.0
                }
            };
            var libDlg = new LibraryEntryEditorDialog(fltEntry);
            libDlg.LibFltStartBox.Text = "2500";
            libDlg.LibFltStopBox.Text = "1500";
            assert(!libDlg.SaveBtn.IsEnabled, "LibraryEntryEditorDialog must block BPF with fStart >= fStop");
            libDlg.LibFltStartBox.Text = "1000";
            libDlg.LibFltStopBox.Text = "2000";
            libDlg.LibFltRejBox.Text = "";
            assert(libDlg.SaveBtn.IsEnabled, "LibraryEntryEditorDialog should allow empty FilterRejectionDb");
            libDlg.Close();

            // 3. StageEditorDialog: Amplifier shows DC power & hides NavSpecificBtn; Mixer flags unachievable IF
            app.LoadPreset(3);
            app.Project.Stages.Add(new Stage
            {
                Id = "amp-b5", Name = "DriverAmp", PartNumber = "QPA2212", Kind = StageKind.Amplifier,
                GainDb = 16.0, NfDb = 3.5, DcVoltageV = 5.0, DcCurrentMa = 180
            });
            app.MarkChanged();
            int ampIdx = app.Project.Stages.Count - 1;
            var ampDlg = new StageEditorDialog(app, ampIdx);
            assert(ampDlg.DcVoltPanel.Visibility == Visibility.Visible, "Amplifier stage must show DC power inputs");
            assert(ampDlg.FilterTypeSection.Visibility == Visibility.Collapsed
                && ampDlg.MixerSection.Visibility == Visibility.Collapsed
                && ampDlg.FilterBankSection.Visibility == Visibility.Collapsed,
                "Amplifier stage must hide subtype-specific sections");
            ampDlg.Close();

            // 3b. StageEditorDialog Mixer flags unachievable target IF under LowSideDown and disables SaveBtn
            app.LoadPreset(0);
            int mxIdx = app.Project.Stages.FindIndex(s => s.Kind == StageKind.Mixer);
            var mxDlg = new StageEditorDialog(app, mxIdx);
            mxDlg.MixerModeCombo.SelectedIndex = 1; // LowSideDown (requires IF < RF - 10)
            mxDlg.MixerTargetIfBox.Text = "999999"; // impossible IF > RF
            assert(Equals(mxDlg.MixerTargetIfBox.Tag, "Invalid") && !mxDlg.SaveBtn.IsEnabled,
                "StageEditorDialog must flag unachievable Mixer target IF as Invalid and disable SaveBtn");
            mxDlg.Close();

            // 4. RfSymbolIcon & DiagramCanvas render all active StageKinds cleanly, and CustomDiagramSymbols renders every kind in dark mode
            var sym = new RfSymbolIcon { Kind = StageKind.Coupler, Width = 54, Height = 36 };
            sym.Measure(new Size(54, 36));
            sym.Arrange(new Rect(0, 0, 54, 36));
            var symBmp = new RenderTargetBitmap(54, 36, 96, 96, PixelFormats.Pbgra32);
            symBmp.Render(sym);

            var singleProj = new ChainProject
            {
                Config = new SystemConfig { CenterFreqMhz = 1000.0, BandwidthMhz = 20.0 },
                Stages = [Stage.DefaultForKind(StageKind.Coupler, "cpl-b5")]
            };
            var diagBmp = DiagramCanvas.RenderToBitmap(singleProj, CascadeEngine.EvaluateChain(singleProj), detailed: true, scale: 1.0);
            assert(diagBmp != null && diagBmp.PixelWidth > 100, "DiagramCanvas failed to render single-stage Coupler chain");

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                foreach (var kind in Enum.GetValues<DiagramSymbolKind>())
                    CustomDiagramSymbols.DrawSymbol(dc, kind, 32, 32, dpi: 1.0, scale: 1.0, flipH: false, darkMode: true);
            }
            var darkSymBmp = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
            darkSymBmp.Render(dv);
            assert(darkSymBmp.PixelWidth == 64, "Dark-mode CustomDiagramSymbols failed to render");

            // 5. CustomDiagramCanvas.RenderToBitmap populates explicit group bounds via EnsureExplicitGroups
            var customDoc = new CustomDiagramDocument
            {
                Nodes = [new DiagramNode { Id = "n1", Title = "LNA", Group = "FrontEnd", X = 120, Y = 120, Width = 100, Height = 60 }]
            };
            var customBmp = CustomDiagramCanvas.RenderToBitmap(customDoc, scale: 1.0);
            assert(customBmp != null && customBmp.PixelWidth > 100, "CustomDiagramCanvas.RenderToBitmap failed");
        });
    }
}
