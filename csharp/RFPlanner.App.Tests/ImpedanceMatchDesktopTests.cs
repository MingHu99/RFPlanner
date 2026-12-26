using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Localization;

namespace RFPlanner.App.Tests;

internal static class ImpedanceMatchDesktopTests
{
    public static void RunAll(Action<string, Action<AppController>> check, Action<bool, string> assert)
    {
        check("match_tab_presets_localization_themes_and_exports", app =>
        {
            var language = AppLanguage.Preference;
            var theme = ThemeManager.Current;
            string csv = Path.GetTempFileName();
            try
            {
                var view = new RfToolsView(app);
                static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                void Layout()
                {
                    // Reserve space for the main shell at 1280 × 720.
                    var size = new Size(980, 580);
                    view.Measure(size);
                    view.Arrange(new Rect(size));
                    view.UpdateLayout();
                }

                Click(view.TabCalcBtn);
                assert(view.CalcPanel.Visibility == Visibility.Visible, "Calculator tab");
                Click(view.TabMatchBtn);
                Layout();
                assert(view.MatchPanel.Visibility == Visibility.Visible && view.CalcPanel.Visibility == Visibility.Collapsed &&
                    view.TLinePanel.Visibility == Visibility.Collapsed, "Match tab");
                var chart = view.MatchChart;
                assert(view.MatchCandidates.Items.Count == 10 && view.MatchExport.IsEnabled, "PA synthesis");
                chart.ExportCsv(csv);
                var pa = File.ReadAllLines(csv);
                assert(pa.Length == 67 && pa[1].Contains("SeriesL") && pa[1].Contains("ConstantR"), "PA series-first");
                view.MatchPreset.SelectedIndex = 2;
                chart.ExportCsv(csv);
                var high = File.ReadAllLines(csv);
                assert(view.MatchRl.Text == "200" && high[1].Contains("ShuntC") && high[1].Contains("ConstantG"),
                    "Preset should recompute shunt-first");
                view.MatchUnit.SelectedIndex = 1;
                assert(view.MatchFrequency.Text == "1", "Preserve frequency across unit switch");
                view.MatchPreset.SelectedIndex = 3;
                assert(view.MatchXl.Text == "25" && view.MatchCandidates.Items.Count == 12, "LNA complex overlap");
                view.MatchTopologyBox.SelectedIndex = 2;
                view.MatchQ.Text = "0";
                assert(view.MatchCandidates.Items.Count == 0 && !view.MatchExport.IsEnabled &&
                    view.MatchStatus.Text.Length > 0, "Invalid Q must clear stale result");
                view.MatchQ.Text = "3";
                view.MatchQl.Text = "45";
                view.MatchZ0.Text = "75";
                view.MatchCandidates.SelectedIndex = 1;
                foreach (var mode in new[] { AppThemeMode.Dark, AppThemeMode.Light })
                {
                    ThemeManager.Apply(mode, persist: false);
                    bool english = mode == AppThemeMode.Dark;
                    AppLanguage.SetPreference(english ? AppLanguagePreference.En : AppLanguagePreference.ZhHans);
                    view.Refresh();
                    Layout();
                    assert(Equals(view.TabMatchBtn.Content, english ? "Impedance Match" : "阻抗匹配"), "Live tab translation");
                    assert(view.MatchCandidates.SelectedItem?.ToString()?.Contains(english ? "Shunt" : "并联") == true,
                        "Live schematic translation");
                    assert(chart.ActualWidth > 400 && chart.ActualHeight > 200, "Chart layout");
                    var screen = new RenderTargetBitmap(980, 580, 96, 96, PixelFormats.Pbgra32);
                    screen.Render(view);
                    var print = chart.RenderToBitmap(600, 320, 1);
                    var pixel = new byte[4];
                    print.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
                    assert(pixel.All(v => v == 255), "Print-white Smith export");
                }
                chart.ExportCsv(csv);
                var pi = File.ReadAllLines(csv);
                assert(pi.Length == 101 && pi[1].StartsWith("1000,75,") && pi[^1].Contains("ActualZin"),
                    "Three ideal arcs and finite Q marker");
                view.MatchGrid.IsChecked = false;
                view.MatchGrid.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                Click(view.MatchResponseBtn);
                Layout();
                chart.RenderToBitmap();
                chart.ExportCsv(csv);
                var sweep = File.ReadAllLines(csv);
                assert(sweep.Length == 122 && sweep[0].Contains("S11") && sweep[0].Contains("S21"), "Sweep export");
                Click(view.MatchSmithBtn);
                Click(view.TabTLineBtn);
                assert(view.MatchPanel.Visibility == Visibility.Collapsed && view.TLinePanel.Visibility == Visibility.Visible,
                    "Return to transmission line");
            }
            finally
            {
                File.Delete(csv);
                AppLanguage.SetPreference(language);
                ThemeManager.Apply(theme, persist: false);
            }
        });
    }
}
