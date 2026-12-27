using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Tests;

internal static class ScreenshotGenerator
{
    public static void CaptureAll(string outDir)
    {
        Directory.CreateDirectory(outDir);
        MainWindow.DisableStartupUpdateCheckForTests = true;

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var theme in new[] { "LightPrecisionPalette", "LightGlassTheme" })
        {
            application.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"/RFPlanner;component/Theme/{theme}.xaml", UriKind.Relative)
            });
        }

        string tempPrefs = Path.Combine(Path.GetTempPath(), $"rfp-shots-{Guid.NewGuid():N}.json");
        var prevPref = AppLanguage.Preference;
        try
        {
            // 1. English shots (Light + Dark)
            AppLanguage.SetPreference(AppLanguagePreference.En, notify: true);
            CaptureSet(outDir, tempPrefs, "en", includeSParamAndDiagram: true);

            // 2. Simplified Chinese shots (Light)
            AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: true);
            CaptureSet(outDir, tempPrefs, "zh", includeSParamAndDiagram: false);
        }
        finally
        {
            AppLanguage.SetPreference(prevPref, notify: false);
            try { if (File.Exists(tempPrefs)) File.Delete(tempPrefs); } catch { }
            application.Shutdown();
        }
    }

    private static void CaptureSet(string outDir, string tempPrefs, string prefix, bool includeSParamAndDiagram)
    {
        ThemeManager.Apply(AppThemeMode.Light, persist: false);
        var prefs = UserPreferences.LoadOrDefault(tempPrefs);
        prefs.SidebarCollapsed = false;
        var app = new AppController(new ComponentLibrary(), prefs);
        app.LoadPreset(0); // 2-18 GHz Dual-Conversion Wideband Receiver

        var mw = new MainWindow(app);
        try
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var rootGrid = (Grid)mw.Content;

            // Shot 1: Cascade Link Budget (Light)
            app.ActiveNav = NavSection.Cascade;
            app.Notify();
            SaveOffscreen(mw, rootGrid, Path.Combine(outDir, $"{prefix}-cascade-light.png"));

            // Shot 2: Frequency Planning & Spur Workbench (Dark for EN, Light for ZH)
            var freqTheme = includeSParamAndDiagram ? AppThemeMode.Dark : AppThemeMode.Light;
            ThemeManager.Apply(freqTheme, persist: false);
            app.ActiveNav = NavSection.FreqPlan;
            app.Notify();
            var freqView = (FreqWorkbenchView)typeof(MainWindow).GetField("_freqWorkbenchView", flags)!.GetValue(mw)!;
            var btnSpurTable = typeof(FreqWorkbenchView).GetField("RightTabMatrixBtn", flags)?.GetValue(freqView) as Button;
            btnSpurTable?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            string freqSuffix = freqTheme == AppThemeMode.Dark ? "dark" : "light";
            SaveOffscreen(mw, rootGrid, Path.Combine(outDir, $"{prefix}-freq-workbench-{freqSuffix}.png"));

            if (includeSParamAndDiagram)
            {
                ThemeManager.Apply(AppThemeMode.Light, persist: false);

                // Shot 3: S-Parameters & Smith Chart (Light)
                app.ActiveNav = NavSection.SParam;
                app.Notify();
                SaveOffscreen(mw, rootGrid, Path.Combine(outDir, $"{prefix}-sparam-light.png"));

                // Shot 4: Detailed RF Block Diagram (Light, Fitted)
                app.ActiveNav = NavSection.Diagram;
                app.Notify();
                var diagView = (DiagramView)typeof(MainWindow).GetField("_diagramView", flags)!.GetValue(mw)!;
                typeof(DiagramView).GetMethod("ModeDetailed_Click", flags)?.Invoke(diagView, [diagView, new RoutedEventArgs()]);
                LayoutTree(mw, rootGrid, 1440, 860);
                typeof(DiagramView).GetMethod("ZoomFit_Click", flags)?.Invoke(diagView, [diagView, new RoutedEventArgs()]);
                SaveOffscreen(mw, rootGrid, Path.Combine(outDir, $"{prefix}-diagram-light.png"));
            }

            ThemeManager.Apply(AppThemeMode.Light, persist: false);

            // Shot 5: Out-of-Band Blocker & Desense Analysis (Light)
            app.ActiveNav = NavSection.Plots;
            app.ActiveChartMetric = ChartMetric.BlockerDesense;
            app.Notify();
            SaveOffscreen(mw, rootGrid, Path.Combine(outDir, $"{prefix}-blocker-light.png"));

            // Shot 6: Modulation EVM & Vector I/Q Constellation (Light)
            app.ActiveChartMetric = ChartMetric.ModulationEvm;
            app.EvmConfig.ApplyPreset(RFPlanner.Core.Engines.ModulationPreset.Qam256Ofdm);
            app.EvmSubViewMode = 3;
            app.Notify();
            SaveOffscreen(mw, rootGrid, Path.Combine(outDir, $"{prefix}-evm-constellation-light.png"));

            // Shot 7: Sidebar RF Tools — L/Pi/T Impedance Matching + Smith Chart Trajectory (Light)
            app.ActiveNav = NavSection.RfTools;
            app.Notify();
            var toolsView = (RfToolsView)typeof(MainWindow).GetField("_rfToolsView", flags)!.GetValue(mw)!;
            if (!includeSParamAndDiagram)
            {
                // Also capture Microstrip / Transmission Line Impedance Workbench in ZH
                toolsView.TabTLineBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                SaveOffscreen(mw, rootGrid, Path.Combine(outDir, $"{prefix}-rftools-tline-light.png"));
            }
            toolsView.TabMatchBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            SaveOffscreen(mw, rootGrid, Path.Combine(outDir, $"{prefix}-matching-light.png"));

            // Shot 8-10 (V1.3.0): Verification Center — Compliance Matrix, Variants Trade Study & 2D Inverse Feasible Region
            app.Project.Config.TargetMaxNfDb = 11.2;
            app.Project.Config.TargetMaxGainDb = 30.0;
            app.Project.Config.TargetMaxGainFlatnessDb = 3.2;
            if (app.Project.Stages.Count > 6)
            {
                var lnaMod = app.Project.Stages[6].Clone();
                lnaMod.TempDrift = RFPlanner.Core.Models.StageTempDriftSpec.LnaTypical();
                lnaMod.FreqParamTable =
                [
                    new RFPlanner.Core.Models.StageFreqParamPoint { FreqMhz = 2000.0, GainDb = 21.5, NfDb = 1.5, Oip3Dbm = 30.0, Op1dbDbm = 18.0 },
                    new RFPlanner.Core.Models.StageFreqParamPoint { FreqMhz = 10000.0, GainDb = 20.0, NfDb = 1.8, Oip3Dbm = 29.0, Op1dbDbm = 17.0 },
                    new RFPlanner.Core.Models.StageFreqParamPoint { FreqMhz = 18000.0, GainDb = 18.0, NfDb = 2.4, Oip3Dbm = 27.5, Op1dbDbm = 15.5 }
                ];
                app.PushUndo();
                app.Project.Stages[6] = lnaMod;
            }
            app.ActiveNav = NavSection.VerifyCenter;
            app.VerifyCenterSubTab = 0;
            app.Notify();
            SaveOffscreen(mw, rootGrid, Path.Combine(outDir, $"{prefix}-verify-compliance-light.png"));

            // Tab 1: Variants & Baseline Trade Study (Dual-Conv vs Low-NF Optimized Variant B + Pinned Baseline)
            app.PinBaseline(prefix == "zh" ? "初始设计基线" : "Initial Baseline");
            _ = app.CloneCurrentAsVariant(prefix == "zh" ? "方案 B（低噪宽带优化）" : "Variant B (Low-NF Opt)");
            if (app.Project.Stages.Count > 6)
            {
                var optLna = app.Project.Stages[6].Clone();
                optLna.NfDb = 1.1;
                optLna.GainDb = 22.0;
                optLna.FreqParamTable = null;
                optLna.DcVoltageV = 5.0;
                optLna.DcCurrentMa = 95.0;
                app.PushUndo();
                app.Project.Stages[6] = optLna;
            }
            app.VerifyCenterSubTab = 1;
            app.Notify();
            SaveOffscreen(mw, rootGrid, Path.Combine(outDir, $"{prefix}-verify-trade-light.png"));

            // Tab 2: Inverse Budget & 2D Feasible Region (focused on S7 1st-Stage LNA)
            app.SelectedStageIndex = Math.Min(6, Math.Max(app.Project.Stages.Count - 1, 0));
            app.VerifyCenterSubTab = 2;
            app.Notify();
            SaveOffscreen(mw, rootGrid, Path.Combine(outDir, $"{prefix}-verify-inverse-light.png"));
        }
        finally
        {
            app.IsDirty = false;
            mw.Close();
        }
    }

    private static void LayoutTree(Window mw, Grid rootGrid, double dipW, double dipH)
    {
        rootGrid.Width = dipW;
        rootGrid.Height = dipH;
        for (int pass = 0; pass < 3; pass++)
        {
            rootGrid.Measure(new Size(dipW, dipH));
            rootGrid.Arrange(new Rect(0, 0, dipW, dipH));
            rootGrid.UpdateLayout();
            FlushDispatcher();
        }
    }

    private static void SaveOffscreen(Window mw, Grid rootGrid, string path, double dipW = 1440, double dipH = 860, double dpi = 96)
    {
        var bgBrush = mw.Background ?? (Brush)Application.Current.Resources["BgCanvasBrush"];
        var origBg = rootGrid.Background;
        rootGrid.Background = bgBrush;
        try
        {
            LayoutTree(mw, rootGrid, dipW, dipH);

            int pxW = (int)Math.Round(dipW * dpi / 96.0);
            int pxH = (int)Math.Round(dipH * dpi / 96.0);
            var rtb = new RenderTargetBitmap(pxW, pxH, dpi, dpi, PixelFormats.Pbgra32);
            var bgVis = new DrawingVisual();
            using (var dc = bgVis.RenderOpen())
                dc.DrawRectangle(bgBrush, null, new Rect(0, 0, dipW, dipH));
            rtb.Render(bgVis);
            rtb.Render(rootGrid);

            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(path);
            enc.Save(fs);
            Console.WriteLine($"[SHOT] {path} ({pxW}x{pxH}, {new FileInfo(path).Length / 1024} KB)");
        }
        finally
        {
            rootGrid.Background = origBg;
        }
    }

    private static void FlushDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new DispatcherOperationCallback(_ =>
        {
            frame.Continue = false;
            return null;
        }), null);
        Dispatcher.PushFrame(frame);
    }
}
