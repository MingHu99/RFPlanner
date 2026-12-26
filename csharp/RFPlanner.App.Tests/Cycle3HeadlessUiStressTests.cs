using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Tests;

/// <summary>
/// Cycle 3 headless multi-resolution (800x600 .. 1920x1080) x Light/Dark theme stress suite
/// across all presets (including empty 0-stage BlankChain), all 9 views, and all 5 dialogs.
/// 100% silent — ZERO foreground windows.
/// </summary>
internal static class Cycle3HeadlessUiStressTests
{
    private static void LayoutHeadless(FrameworkElement fe, double width, double height)
    {
        fe.Width = width;
        fe.Height = height;
        fe.Measure(new Size(width, height));
        fe.Arrange(new Rect(0, 0, width, height));
        fe.UpdateLayout();
    }

    private static void LayoutDialogHeadless(Window dlg, double width, double height, string context, Action<bool, string> assert, Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        if (dlg.Content is FrameworkElement content)
        {
            LayoutHeadless(content, width, height);
            AuditRenderedTree(context, content, assert, findTextBlocks);
        }
        else
        {
            assert(false, $"{context}: dialog Content is not a FrameworkElement");
        }
    }

    private static void AuditRenderedTree(
        string context,
        FrameworkElement root,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        assert(double.IsFinite(root.DesiredSize.Width) && double.IsFinite(root.DesiredSize.Height),
            $"{context}: non-finite DesiredSize ({root.DesiredSize})");
        assert(root.ActualWidth > 0 && root.ActualHeight > 0,
            $"{context}: collapsed ActualSize ({root.ActualWidth}x{root.ActualHeight})");

        foreach (var tb in findTextBlocks(root))
        {
            if (tb.Visibility == Visibility.Collapsed) continue;
            assert(tb.FontSize >= 10.0 - 1e-6,
                $"{context}: runtime TextBlock FontSize={tb.FontSize} < 10 ('{tb.Text}')");
            string txt = tb.Text ?? "";
            assert(!txt.Contains("NaN", StringComparison.Ordinal) && !txt.Contains("Infinity", StringComparison.Ordinal),
                $"{context}: leaked NaN/Infinity in TextBlock ('{txt}')");
            assert(!txt.Contains("— dBm", StringComparison.Ordinal) && !txt.Contains("— dB", StringComparison.Ordinal),
                $"{context}: unit attached to dash placeholder ('{txt}')");
            assert(!txt.Contains("当前实测", StringComparison.Ordinal),
                $"{context}: legacy '当前实测' terminology leaked ('{txt}')");
        }
    }

    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert,
        Func<DependencyObject, IEnumerable<TextBlock>> findTextBlocks)
    {
        check("c3_headless_all_views_presets_themes_and_resolutions_stress", app =>
        {
            var prevTheme = ThemeManager.Current;
            try
            {
                (double W, double H)[] viewports = [(800, 600), (1024, 768), (1280, 800), (1920, 1080)];
                AppThemeMode[] themes = [AppThemeMode.Light, AppThemeMode.Dark];
                int[] presets = [0, 1, 2, 3, AppController.RequirementsPreset];

                var views = new (string Name, UserControl Ctrl, Action Refresh)[]
                {
                    ("FreqWorkbenchView", new FreqWorkbenchView(app, initialRefresh: false), null!),
                    ("CascadeView", new CascadeView(app, initialRefresh: false), null!),
                    ("PlotsView", new PlotsView(app, initialRefresh: false), null!),
                    ("SParamView", new SParamView(app, initialRefresh: false), null!),
                    ("PhaseNoiseView", new PhaseNoiseView(app, initialRefresh: false), null!),
                    ("MonteCarloView", new MonteCarloView(app, initialRefresh: false), null!),
                    ("DiagramView", new DiagramView(app, initialRefresh: false), null!),
                    ("RfToolsView", new RfToolsView(app, initialRefresh: false), null!),
                    ("LibraryToolsView", new LibraryToolsView(app, initialRefresh: false), null!)
                };

                void RefreshView(UserControl uc)
                {
                    switch (uc)
                    {
                        case FreqWorkbenchView v: v.Refresh(); break;
                        case CascadeView v: v.Refresh(); break;
                        case PlotsView v: v.Refresh(); break;
                        case SParamView v: v.Refresh(); break;
                        case PhaseNoiseView v: v.Refresh(); break;
                        case MonteCarloView v: v.Refresh(); break;
                        case DiagramView v: v.Refresh(); break;
                        case RfToolsView v: v.Refresh(); break;
                        case LibraryToolsView v: v.Refresh(); break;
                    }
                }

                foreach (var theme in themes)
                {
                    ThemeManager.Apply(theme);
                    foreach (int pIdx in presets)
                    {
                        app.LoadPreset(pIdx);
                        assert(!app.IsDirty, $"Preset {pIdx} should start clean");

                        foreach (var (name, ctrl, _) in views)
                        {
                            RefreshView(ctrl);
                            // Check both narrowest and desktop resolutions on every preset/theme; all 4 on DualRX
                            var sizesToCheck = pIdx == 0 ? viewports : new[] { viewports[0], viewports[2] };
                            foreach (var (w, h) in sizesToCheck)
                            {
                                LayoutHeadless(ctrl, w, h);
                                AuditRenderedTree($"{theme}/Preset{pIdx}/{name}/{w}x{h}", ctrl, assert, findTextBlocks);
                            }
                            assert(!app.IsDirty, $"{theme}/Preset{pIdx}/{name}: passive Refresh/Layout must NOT flip IsDirty!");
                        }

                        // Also test DiagramView in Detailed and CustomEditor modes
                        var dv = views.Select(v => v.Ctrl).OfType<DiagramView>().First();
                        foreach (var dm in new[] { DiagramViewMode.Brief, DiagramViewMode.Detailed, DiagramViewMode.CustomEditor })
                        {
                            app.DiagramMode = dm;
                            dv.Refresh();
                            LayoutHeadless(dv, 1024, 768);
                            AuditRenderedTree($"{theme}/Preset{pIdx}/DiagramView.{dm}", dv, assert, findTextBlocks);
                        }
                        app.DiagramMode = DiagramViewMode.Brief;
                        assert(!app.IsDirty, $"{theme}/Preset{pIdx}: DiagramView mode switch must NOT flip IsDirty!");
                    }
                }
            }
            finally
            {
                ThemeManager.Apply(prevTheme);
            }
        });

        check("c3_headless_all_dialogs_light_and_dark_theme_integrity", app =>
        {
            var prevTheme = ThemeManager.Current;
            try
            {
                foreach (var theme in new[] { AppThemeMode.Light, AppThemeMode.Dark })
                {
                    ThemeManager.Apply(theme);
                    app.LoadPreset(0);

                    // 1. SystemSettingsDialog (all 3 tabs)
                    for (int tab = 0; tab < 3; tab++)
                    {
                        var sysDlg = new SystemSettingsDialog(app, initialTab: tab);
                        LayoutDialogHeadless(sysDlg, 700, 620, $"{theme}/SystemSettingsDialog.Tab{tab}", assert, findTextBlocks);
                    }

                    // 2. StageEditorDialog across representative stage kinds (Amp, Filter, Mixer, Coupler)
                    int[] sampleIndices =
                    [
                        app.Project.Stages.FindIndex(s => s.Kind == StageKind.Amplifier),
                        app.Project.Stages.FindIndex(s => s.Kind == StageKind.Filter),
                        app.Project.Stages.FindIndex(s => s.Kind == StageKind.Mixer),
                        app.Project.Stages.FindIndex(s => s.Kind == StageKind.Coupler)
                    ];
                    foreach (int sIdx in sampleIndices.Where(i => i >= 0))
                    {
                        var stDlg = new StageEditorDialog(app, sIdx);
                        LayoutDialogHeadless(stDlg, 960, 720, $"{theme}/StageEditorDialog.{app.Project.Stages[sIdx].Kind}", assert, findTextBlocks);
                    }

                    // 3. ComponentPickerDialog
                    var picker = new ComponentPickerDialog(app, StageKind.Amplifier, "");
                    LayoutDialogHeadless(picker, 920, 620, $"{theme}/ComponentPickerDialog", assert, findTextBlocks);

                    // 4. LibraryEntryEditorDialog (new & existing Filter)
                    var libDlg = new LibraryEntryEditorDialog(null);
                    LayoutDialogHeadless(libDlg, 600, 640, $"{theme}/LibraryEntryEditorDialog", assert, findTextBlocks);

                    // 5. SpurTableEditorDialog
                    var spurDlg = new SpurTableEditorDialog("S12 混频器", MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced), 7);
                    LayoutDialogHeadless(spurDlg, 740, 560, $"{theme}/SpurTableEditorDialog", assert, findTextBlocks);

                    assert(!app.IsDirty, $"{theme}: opening headless dialogs without saving must NOT flip IsDirty");
                }
            }
            finally
            {
                ThemeManager.Apply(prevTheme);
            }
        });
    }
}
