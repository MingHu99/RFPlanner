using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.Localization;
using RFPlanner.App.State;
using RFPlanner.App.Views;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Tests;

internal static class LocalizationDesktopTests
{
    public static void RunAll(
        Action<string, Action<AppController>> check,
        Action<bool, string> assert)
    {
        check("gh03_user_preferences_language_roundtrip_sanitization_and_preservation", _ =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"rfp-loc-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            var prevPref = AppLanguage.Preference;
            try
            {
                string prefsPath = Path.Combine(tempDir, "user_settings.json");

                var p = UserPreferences.LoadOrDefault(prefsPath);
                assert(p.GetLanguagePreference() == AppLanguagePreference.System, "Default language should be System");
                p.WindowWidth = 1600.0;
                p.RecordRecentFile(Path.Combine(tempDir, "demo.rfp.json"));
                p.Save();

                LanguageManager.Apply(AppLanguagePreference.En, persist: true, settingsPath: prefsPath);
                var reloadedEn = UserPreferences.LoadOrDefault(prefsPath);
                assert(reloadedEn.GetLanguagePreference() == AppLanguagePreference.En, "Persisted En preference failed to reload");
                assert(Math.Abs(reloadedEn.WindowWidth - 1600.0) < 0.01, "Persisting language must preserve WindowWidth");
                assert(reloadedEn.RecentFiles.Count == 1, "Persisting language must preserve RecentFiles");

                LanguageManager.Apply(AppLanguagePreference.ZhHans, persist: true, settingsPath: prefsPath);
                var reloadedZh = UserPreferences.LoadOrDefault(prefsPath);
                assert(reloadedZh.GetLanguagePreference() == AppLanguagePreference.ZhHans, "Persisted ZhHans preference failed to reload");

                // Initialize respects simulated system culture when preference is System
                LanguageManager.Apply(AppLanguagePreference.System, persist: true, settingsPath: prefsPath,
                    systemCultureOverride: CultureInfo.GetCultureInfo("en-US"));
                var initEn = LanguageManager.Initialize(prefsPath, CultureInfo.GetCultureInfo("en-US"));
                assert(initEn == UiLanguage.En, "System + en-US should initialize to En");
                var initZh = LanguageManager.Initialize(prefsPath, CultureInfo.GetCultureInfo("zh-CN"));
                assert(initZh == UiLanguage.ZhHans, "System + zh-CN should initialize to ZhHans");

                // Corrupt ui_language value sanitizes back to "system"
                File.WriteAllText(prefsPath, """{"ui_language":"xx-CORRUPT","window_width":1500}""");
                var sanitized = UserPreferences.LoadOrDefault(prefsPath);
                assert(sanitized.UiLanguage == "system" && sanitized.GetLanguagePreference() == AppLanguagePreference.System,
                    $"Expected corrupt language to sanitize to system, got '{sanitized.UiLanguage}'");
                assert(Math.Abs(sanitized.WindowWidth - 1500.0) < 0.01, "Valid sibling fields should survive sanitization");
            }
            finally
            {
                AppLanguage.SetPreference(prevPref, notify: false);
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });

        check("gh03_xaml_tr_extension_live_switching_and_all_xaml_keys_audited", _ =>
        {
            var prevPref = AppLanguage.Preference;
            try
            {
                // 1. Audit every {loc:Tr ...} key across all XAML files in RFPlanner.App
                string appDir = Path.Combine(WorkspacePaths.WorkspaceRootDir(), "csharp", "RFPlanner.App");
                assert(Directory.Exists(appDir), $"RFPlanner.App directory not found: {appDir}");
                var rx = new Regex(@"\{loc:Tr\s+(?:Key=)?([A-Za-z0-9_.-]+)\s*\}", RegexOptions.Compiled);
                var xamlFiles = Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories)
                    .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                             && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                int keyUsages = 0;
                var missingKeys = new List<string>();
                foreach (string file in xamlFiles)
                {
                    string raw = File.ReadAllText(file);
                    foreach (Match m in rx.Matches(raw))
                    {
                        keyUsages++;
                        string key = m.Groups[1].Value;
                        if (!Loc.HasKey(key))
                            missingKeys.Add($"{Path.GetFileName(file)}:{key}");
                    }
                }
                assert(keyUsages >= 4, $"Expected at least 4 XAML {{loc:Tr}} usages, found {keyUsages}");
                assert(missingKeys.Count == 0, $"Missing XAML localization keys: {string.Join(", ", missingKeys)}");

                // 2. Verify real WPF XAML elements update live when AppLanguage switches
                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: true);
                const string xaml = """
                    <StackPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                xmlns:loc="clr-namespace:RFPlanner.App.Localization;assembly=RFPlanner">
                        <TextBlock Text="{loc:Tr Menu.Language.System}" />
                        <Button Content="{loc:Tr Common.Save}" ToolTip="{loc:Tr Menu.Language}" />
                        <MenuItem Header="{loc:Tr Menu.Language}" />
                        <ComboBoxItem Content="{loc:Tr Common.Cancel}" />
                    </StackPanel>
                    """;
                var panel = (StackPanel)XamlReader.Parse(xaml);
                var tb = (TextBlock)panel.Children[0];
                var btn = (Button)panel.Children[1];
                var mi = (MenuItem)panel.Children[2];
                var cbi = (ComboBoxItem)panel.Children[3];

                assert(tb.Text == "跟随系统", $"Expected zh TextBlock, got '{tb.Text}'");
                assert((string)btn.Content == "保存", $"Expected zh Button.Content, got '{btn.Content}'");
                assert((string)btn.ToolTip == "语言 / Language", $"Expected zh Button.ToolTip, got '{btn.ToolTip}'");
                assert((string)mi.Header == "语言 / Language", $"Expected zh MenuItem.Header, got '{mi.Header}'");
                assert((string)cbi.Content == "取消", $"Expected zh ComboBoxItem.Content, got '{cbi.Content}'");

                AppLanguage.SetPreference(AppLanguagePreference.En, notify: true);
                assert(tb.Text == "Follow System", $"Expected en TextBlock after live switch, got '{tb.Text}'");
                assert((string)btn.Content == "Save", $"Expected en Button.Content after live switch, got '{btn.Content}'");
                assert((string)btn.ToolTip == "Language / 语言", $"Expected en Button.ToolTip after live switch, got '{btn.ToolTip}'");
                assert((string)mi.Header == "Language / 语言", $"Expected en MenuItem.Header after live switch, got '{mi.Header}'");
                assert((string)cbi.Content == "Cancel", $"Expected en ComboBoxItem.Content after live switch, got '{cbi.Content}'");

                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: true);
                assert(tb.Text == "跟随系统", $"Expected zh TextBlock after switch-back, got '{tb.Text}'");
            }
            finally
            {
                AppLanguage.SetPreference(prevPref, notify: true);
            }
        });

        check("gh03_mainwindow_language_menu_persists_syncs_and_switches_live", _ =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"rfp-mwloc-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string prefsPath = Path.Combine(tempDir, "user_settings.json");
            var prevPref = AppLanguage.Preference;
            try
            {
                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: true);
                var mwApp = new AppController(new ComponentLibrary(), UserPreferences.LoadOrDefault(prefsPath));
                var mw = new MainWindow(mwApp);
                try
                {
                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var miLang = (MenuItem)typeof(MainWindow).GetField("MiLanguageMenu", flags)!.GetValue(mw)!;
                    var miSys = (MenuItem)typeof(MainWindow).GetField("MiLangSystem", flags)!.GetValue(mw)!;
                    var miZh = (MenuItem)typeof(MainWindow).GetField("MiLangZhHans", flags)!.GetValue(mw)!;
                    var miEn = (MenuItem)typeof(MainWindow).GetField("MiLangEn", flags)!.GetValue(mw)!;
                    var miTheme = (MenuItem)typeof(MainWindow).GetField("MiThemeToggle", flags)!.GetValue(mw)!;

                    assert(miZh.IsChecked && !miEn.IsChecked && !miSys.IsChecked, "Initial menu check should be ZhHans");
                    assert((string)miLang.Header == "语言 / Language", $"Unexpected zh MiLanguageMenu header: '{miLang.Header}'");

                    mw.ApplyLanguagePreference(AppLanguagePreference.En, persist: true);
                    assert(miEn.IsChecked && !miZh.IsChecked && !miSys.IsChecked, "Menu check should switch to En");
                    assert((string)miLang.Header == "Language / 语言", $"Expected en MiLanguageMenu header, got '{miLang.Header}'");
                    assert(((string)miTheme.Header).StartsWith("Appearance:", StringComparison.Ordinal),
                        $"Expected en theme toggle header, got '{miTheme.Header}'");
                    assert(UserPreferences.LoadOrDefault(prefsPath).GetLanguagePreference() == AppLanguagePreference.En,
                        "MainWindow language switch must persist to user_settings.json");

                    mw.ApplyLanguagePreference(AppLanguagePreference.System, persist: true);
                    assert(miSys.IsChecked && !miEn.IsChecked && !miZh.IsChecked, "Menu check should switch to System");
                    assert(UserPreferences.LoadOrDefault(prefsPath).GetLanguagePreference() == AppLanguagePreference.System,
                        "MainWindow System switch must persist to user_settings.json");

                    // CapturePreferencesTo must preserve current AppLanguage.Preference on window close
                    mw.ApplyLanguagePreference(AppLanguagePreference.En, persist: false);
                    var captured = new UserPreferences();
                    mwApp.CapturePreferencesTo(captured);
                    assert(captured.GetLanguagePreference() == AppLanguagePreference.En,
                        "CapturePreferencesTo must capture active AppLanguage.Preference");
                }
                finally
                {
                    mw.Close();
                }
            }
            finally
            {
                AppLanguage.SetPreference(prevPref, notify: true);
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });

        check("gh04_shell_dialogs_and_shared_controls_english_adaptation", app =>
        {
            var prevPref = AppLanguage.Preference;
            var prevTheme = ThemeManager.Current;
            var cjkRx = new Regex(@"[\u4e00-\u9fff]", RegexOptions.Compiled);
            try
            {
                AppLanguage.SetPreference(AppLanguagePreference.En, notify: true);

                // 1. MainWindow shell chrome & menus in English at 1280x720 and 1440x900
                var mw = new MainWindow(app);
                try
                {
                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var lblCascade = (TextBlock)typeof(MainWindow).GetField("LblCascade", flags)!.GetValue(mw)!;
                    var lblFreq = (TextBlock)typeof(MainWindow).GetField("LblFreqPlan", flags)!.GetValue(mw)!;
                    var lblSParam = (TextBlock)typeof(MainWindow).GetField("LblSParam", flags)!.GetValue(mw)!;
                    var topSpecText = (TextBlock)typeof(MainWindow).GetField("TopSpecText", flags)!.GetValue(mw)!;
                    var statusChain = (TextBlock)typeof(MainWindow).GetField("StatusBarChainText", flags)!.GetValue(mw)!;
                    var statusMsg = (TextBlock)typeof(MainWindow).GetField("StatusBarMsgText", flags)!.GetValue(mw)!;
                    var archBtn = (Button)typeof(MainWindow).GetField("ArchitectureButton", flags)!.GetValue(mw)!;
                    var sideFreqLbl = (TextBlock)typeof(MainWindow).GetField("SideFreqLbl", flags)!.GetValue(mw)!;
                    var fileMenu = (ContextMenu)typeof(MainWindow).GetField("FileContextMenu", flags)!.GetValue(mw)!;

                    assert(lblCascade.Text == "Link Budget", $"Expected English LblCascade, got '{lblCascade.Text}'");
                    assert(lblFreq.Text == "Freq Planning", $"Expected English LblFreqPlan, got '{lblFreq.Text}'");
                    assert(lblSParam.Text == "S-Parameters", $"Expected English LblSParam, got '{lblSParam.Text}'");
                    assert(!cjkRx.IsMatch(topSpecText.Text), $"TopSpecText leaked CJK in EN: '{topSpecText.Text}'");
                    assert(!cjkRx.IsMatch(statusChain.Text), $"StatusBarChainText leaked CJK in EN: '{statusChain.Text}'");
                    assert(statusMsg.Text == "Ready" || !cjkRx.IsMatch(statusMsg.Text), $"StatusBarMsgText leaked CJK in EN: '{statusMsg.Text}'");
                    assert(!cjkRx.IsMatch(archBtn.Content?.ToString() ?? ""), $"ArchitectureButton leaked CJK in EN: '{archBtn.Content}'");
                    assert(sideFreqLbl.Text == "Freq In (MHz)", $"Expected compact English SideFreqLbl, got '{sideFreqLbl.Text}'");

                    // Check File menu headers (ignoring MiLanguageMenu / MiLangZhHans which intentionally show endonyms)
                    foreach (object obj in fileMenu.Items)
                    {
                        if (obj is MenuItem mi && mi.Name != "MiLanguageMenu")
                        {
                            string hdr = mi.Header?.ToString() ?? "";
                            assert(!cjkRx.IsMatch(hdr), $"File menu item leaked CJK in EN: '{hdr}'");
                        }
                    }

                    // Measure/Arrange smoke at 1280x720 and 1440x900 under Light & Dark themes
                    foreach (var theme in new[] { AppThemeMode.Light, AppThemeMode.Dark })
                    {
                        ThemeManager.Apply(theme, persist: false);
                        foreach (var (w, h) in new[] { (1280.0, 720.0), (1440.0, 900.0) })
                        {
                            mw.Width = w;
                            mw.Height = h;
                            mw.Measure(new Size(w, h));
                            mw.Arrange(new Rect(0, 0, w, h));
                        }
                    }
                }
                finally
                {
                    mw.Close();
                }

                // 2. SystemSettingsDialog in English (all 4 tabs + validation error)
                var settingsDlg = new SystemSettingsDialog(app);
                try
                {
                    assert(settingsDlg.Title == "Project Definition & System Settings", $"Unexpected English Settings Title: '{settingsDlg.Title}'");
                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var specBadge = (TextBlock)typeof(SystemSettingsDialog).GetField("SpecOverallBadge", flags)!.GetValue(settingsDlg)!;
                    var liveReadout = (TextBlock)typeof(SystemSettingsDialog).GetField("SpecLiveReadout", flags)!.GetValue(settingsDlg)!;
                    var tabSpec = (Button)typeof(SystemSettingsDialog).GetField("TabSpecBtn", flags)!.GetValue(settingsDlg)!;
                    var targetGain = (TextBox)typeof(SystemSettingsDialog).GetField("TargetGainBox", flags)!.GetValue(settingsDlg)!;
                    var errText = (TextBlock)typeof(SystemSettingsDialog).GetField("SettingsErrText", flags)!.GetValue(settingsDlg)!;

                    assert((string)tabSpec.Content == "Specs", $"Unexpected English TabSpecBtn: '{tabSpec.Content}'");
                    assert(!cjkRx.IsMatch(specBadge.Text), $"SpecOverallBadge leaked CJK in EN: '{specBadge.Text}'");
                    assert(!cjkRx.IsMatch(liveReadout.Text), $"SpecLiveReadout leaked CJK in EN: '{liveReadout.Text}'");

                    targetGain.Text = "bad-num";
                    assert(!string.IsNullOrWhiteSpace(errText.Text) && !cjkRx.IsMatch(errText.Text),
                        $"Settings validation error leaked CJK in EN: '{errText.Text}'");
                }
                finally
                {
                    settingsDlg.Close();
                }

                // 3. ComponentPickerDialog in English
                var picker = new ComponentPickerDialog(app, StageKind.Amplifier);
                try
                {
                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var hdr = (TextBlock)typeof(ComponentPickerDialog).GetField("HeaderTitleText", flags)!.GetValue(picker)!;
                    var sameChk = (CheckBox)typeof(ComponentPickerDialog).GetField("SameKindOnlyCheck", flags)!.GetValue(picker)!;
                    var confirmBtn = (Button)typeof(ComponentPickerDialog).GetField("ConfirmBtn", flags)!.GetValue(picker)!;
                    assert(!cjkRx.IsMatch(hdr.Text), $"Picker HeaderTitleText leaked CJK in EN: '{hdr.Text}'");
                    assert(!cjkRx.IsMatch(sameChk.Content?.ToString() ?? ""), $"Picker SameKindOnlyCheck leaked CJK in EN: '{sameChk.Content}'");
                    assert((string)confirmBtn.Content == "Select Part", $"Unexpected Picker ConfirmBtn: '{confirmBtn.Content}'");
                }
                finally
                {
                    picker.Close();
                }

                // 4. Shared PlotCurveSelectorList + PlotCurveConfig live ZH <-> EN switching
                var curves = PlotAxisResolver.CreateDefaultSParamCurves();
                curves[0].Enabled = true; // S21 (dB)
                curves[6].Enabled = true; // mu (Unitless)
                var assignEn = PlotAxisResolver.AssignAxes(curves);
                var list = new PlotCurveSelectorList();
                list.Bind(curves, assignEn);
                string summaryEn = PlotCurveSelectorList.FormatAxisSummary(assignEn);
                assert(curves[0].DisplayName == "Forward Gain S21", $"Expected EN curve name, got '{curves[0].DisplayName}'");
                assert(summaryEn.Contains("Unitless", StringComparison.Ordinal) && !cjkRx.IsMatch(summaryEn),
                    $"Unexpected EN axis summary: '{summaryEn}'");

                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: true);
                var assignZh = PlotAxisResolver.AssignAxes(curves);
                list.SyncInPlace(assignZh);
                string summaryZh = PlotCurveSelectorList.FormatAxisSummary(assignZh);
                assert(curves[0].DisplayName == "传输增益 S21", $"Expected ZH curve name after live switch, got '{curves[0].DisplayName}'");
                assert(summaryZh.Contains("无量纲", StringComparison.Ordinal), $"Expected ZH axis summary, got '{summaryZh}'");

                // 5. Shared FastVirtualTable & SpurMatrixControl in English
                AppLanguage.SetPreference(AppLanguagePreference.En, notify: true);
                var fvt = new FastVirtualTable();
                assert(fvt.EmptyText == "No matching components found", $"Unexpected EN FastVirtualTable.EmptyText: '{fvt.EmptyText}'");
                var matrix = new SpurMatrixControl();
                var spurTable = new MixerSpurTable();
                matrix.Bind(spurTable, 7, -30, 13, editBaseline: true, thresholdDbc: -65);
                var cells = (Border[,])typeof(SpurMatrixControl).GetField("_cellBorders", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(matrix)!;
                string tip11 = cells[1, 1].ToolTip?.ToString() ?? "";
                string tip21 = cells[2, 1].ToolTip?.ToString() ?? "";
                assert(!cjkRx.IsMatch(tip11) && !cjkRx.IsMatch(tip21), $"SpurMatrix tooltips leaked CJK in EN: '{tip11}' | '{tip21}'");
            }
            finally
            {
                ThemeManager.Apply(prevTheme, persist: false);
                AppLanguage.SetPreference(prevPref, notify: true);
            }
        });

        check("gh05_freqworkbench_mainwindow_right_edge_non_clipping_and_narrow_hardening", _ =>
        {
            var prevPref = AppLanguage.Preference;
            var prevTheme = ThemeManager.Current;
            try
            {
                var mwApp = new AppController();
                var mw = new MainWindow(mwApp);
                try
                {
                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var mainViewGrid = (Grid)typeof(MainWindow).GetField("MainViewGrid", flags)!.GetValue(mw)!;
                    var freqView = (FreqWorkbenchView)typeof(MainWindow).GetField("_freqWorkbenchView", flags)!.GetValue(mw)!;
                    var topBar = (Border)typeof(FreqWorkbenchView).GetField("FreqWorkbenchTopBar", flags)!.GetValue(freqView)!;
                    var addMixerBtn = (Button)typeof(FreqWorkbenchView).GetField("AppendMixerButton", flags)!.GetValue(freqView)!;
                    var toggleUpperBtn = (Button)typeof(FreqWorkbenchView).GetField("ToggleUpperBtn", flags)!.GetValue(freqView)!;
                    var loStrip = (Border)typeof(FreqWorkbenchView).GetField("LoCompareStrip", flags)!.GetValue(freqView)!;

                    var rootGrid = (FrameworkElement)mw.Content;
                    void ArrangeWindow(double w, double h, bool sidebarCollapsed)
                    {
                        mwApp.SidebarCollapsed = sidebarCollapsed;
                        mwApp.ActiveNav = NavSection.FreqPlan;
                        mwApp.Notify();
                        rootGrid.Width = w;
                        rootGrid.Height = h;
                        rootGrid.Measure(new Size(w, h));
                        rootGrid.Arrange(new Rect(0, 0, w, h));
                        rootGrid.UpdateLayout();
                        // Second pass settles SizeChanged-driven responsive splitters/widths
                        rootGrid.Measure(new Size(w, h));
                        rootGrid.Arrange(new Rect(0, 0, w, h));
                        rootGrid.UpdateLayout();
                    }

                    foreach (var lang in new[] { AppLanguagePreference.ZhHans, AppLanguagePreference.En })
                    {
                        AppLanguage.SetPreference(lang, notify: true);
                        foreach (int preset in new[] { 0, 1 }) // Dual-Conv RX & Dual-Conv TX
                        {
                            mwApp.LoadPreset(preset);
                            foreach (bool collapsed in new[] { false, true, false })
                            {
                                foreach (var (w, h) in new[] { (1600.0, 900.0), (1440.0, 900.0), (1280.0, 720.0), (1040.0, 700.0), (960.0, 600.0), (1440.0, 900.0) })
                                {
                                    ArrangeWindow(w, h, collapsed);
                                    double expectedHostW = w - (collapsed ? 58.0 : 228.0);
                                    double hostW = mainViewGrid.ActualWidth;
                                    assert(Math.Abs(hostW - expectedHostW) <= 2.0,
                                        $"MainViewGrid width mismatch ({lang}, {w}x{h}, collapsed={collapsed}): host={hostW:F1}, expected={expectedHostW:F1}");
                                    assert(double.IsNaN(freqView.Width),
                                        $"FreqWorkbenchView.Width must remain NaN (never pinned to Window width), got {freqView.Width}");
                                    assert(freqView.ActualWidth > 600.0 && freqView.ActualWidth <= hostW + 0.5,
                                        $"FreqWorkbenchView overflowed right edge ({lang}, preset={preset}, collapsed={collapsed}, {w}x{h}): view={freqView.ActualWidth:F1}, host={hostW:F1}");

                                    double RightEdge(FrameworkElement el) => el.TranslatePoint(new Point(el.ActualWidth, 0), mainViewGrid).X;
                                    assert(RightEdge(topBar) <= hostW + 1.0,
                                        $"TopBar clipped right ({lang}, {w}x{h}, collapsed={collapsed}): {RightEdge(topBar):F1} > {hostW:F1}");
                                    assert(RightEdge(addMixerBtn) <= hostW + 1.0,
                                        $"AddMixerBtn clipped right ({lang}, {w}x{h}, collapsed={collapsed}): {RightEdge(addMixerBtn):F1} > {hostW:F1}");
                                    assert(RightEdge(toggleUpperBtn) <= hostW + 1.0,
                                        $"ToggleUpperBtn clipped right ({lang}, {w}x{h}, collapsed={collapsed}): {RightEdge(toggleUpperBtn):F1} > {hostW:F1}");
                                    if (loStrip.Visibility == Visibility.Visible)
                                    {
                                        assert(RightEdge(loStrip) <= hostW + 1.0 && loStrip.ActualHeight <= 38.0,
                                            $"LoCompareStrip overflow/height mismatch ({lang}, {w}x{h}): right={RightEdge(loStrip):F1}/{hostW:F1}, h={loStrip.ActualHeight:F1}");
                                    }

                                    double chartRight = RightEdge(freqView.SpurChart);
                                    double tableLeft = freqView.SpurTable.TranslatePoint(new Point(0, 0), mainViewGrid).X;
                                    double tableRight = RightEdge(freqView.SpurTable);
                                    assert(chartRight <= tableLeft + 1.0,
                                        $"SpurChart overlapped SpurTable ({lang}, {w}x{h}, collapsed={collapsed}): {chartRight:F1} > {tableLeft:F1}");
                                    assert(tableRight <= hostW + 1.0,
                                        $"SpurTable clipped past right window edge ({lang}, {w}x{h}, collapsed={collapsed}): {tableRight:F1} > {hostW:F1}");
                                }
                            }
                        }
                    }
                }
                finally
                {
                    mw.Close();
                }
            }
            finally
            {
                ThemeManager.Apply(prevTheme, persist: false);
                AppLanguage.SetPreference(prevPref, notify: true);
            }
        });

        check("gh05_all_analysis_views_dialogs_bilingual_themes_dpi_and_zero_cjk_leak", _ =>
        {
            var prevPref = AppLanguage.Preference;
            var prevTheme = ThemeManager.Current;
            var cjkRx = new Regex(@"[\u4e00-\u9fff]", RegexOptions.Compiled);
            try
            {
                AppLanguage.SetPreference(AppLanguagePreference.En, notify: true);
                var enApp = new AppController();
                enApp.LoadPreset(0); // Loads English-localized dual-conversion RX preset!
                var mw = new MainWindow(enApp);
                try
                {
                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var mainViewGrid = (Grid)typeof(MainWindow).GetField("MainViewGrid", flags)!.GetValue(mw)!;
                    var cascadeView = (CascadeView)typeof(MainWindow).GetField("_cascadeView", flags)!.GetValue(mw)!;
                    var freqView = (FreqWorkbenchView)typeof(MainWindow).GetField("_freqWorkbenchView", flags)!.GetValue(mw)!;
                    var plotsView = (PlotsView)typeof(MainWindow).GetField("_plotsView", flags)!.GetValue(mw)!;
                    var sParamView = (SParamView)typeof(MainWindow).GetField("_sParamView", flags)!.GetValue(mw)!;
                    var pnView = (PhaseNoiseView)typeof(MainWindow).GetField("_phaseNoiseView", flags)!.GetValue(mw)!;
                    var mcView = (MonteCarloView)typeof(MainWindow).GetField("_monteCarloView", flags)!.GetValue(mw)!;
                    var diagramView = (DiagramView)typeof(MainWindow).GetField("_diagramView", flags)!.GetValue(mw)!;
                    var libView = (LibraryToolsView)typeof(MainWindow).GetField("_libraryToolsView", flags)!.GetValue(mw)!;

                    var rootGrid = (FrameworkElement)mw.Content;
                    void LayoutRoot(double w, double h)
                    {
                        rootGrid.Width = w;
                        rootGrid.Height = h;
                        rootGrid.Measure(new Size(w, h));
                        rootGrid.Arrange(new Rect(0, 0, w, h));
                        rootGrid.UpdateLayout();
                    }

                    // Verify CascadeView KPI spec badges work in English (SpecMetric enum match)
                    enApp.ActiveNav = NavSection.Cascade;
                    enApp.Notify();
                    LayoutRoot(1440, 900);
                    var kpiRibbon = (Panel)typeof(CascadeView).GetField("TopKpiRibbon", flags)!.GetValue(cascadeView)!;
                    var kpiTexts = FindVisibleTextBlocks(kpiRibbon).Select(t => t.Text).ToList();
                    assert(kpiTexts.Any(t => t.StartsWith("Goal ", StringComparison.Ordinal)),
                        $"CascadeView TopKpiRibbon missing English spec Goal badges: {string.Join(" | ", kpiTexts)}");
                    assert(kpiTexts.All(t => !cjkRx.IsMatch(t)),
                        $"CascadeView TopKpiRibbon leaked CJK in EN: {string.Join(" | ", kpiTexts)}");

                    // Cycle all 8 views across Light & Dark themes and 100%/125%/150% DPI-equivalent DIP sizes (1440x900, 1280x720, 1024x640)
                    var allNavs = new[]
                    {
                        NavSection.Cascade, NavSection.FreqPlan, NavSection.Plots,
                        NavSection.SParam, NavSection.PhaseNoise, NavSection.MonteCarlo, NavSection.Diagram, NavSection.RfTools
                    };
                    foreach (var theme in new[] { AppThemeMode.Light, AppThemeMode.Dark })
                    {
                        ThemeManager.Apply(theme, persist: false);
                        foreach (var nav in allNavs)
                        {
                            enApp.ActiveNav = nav;
                            enApp.Notify();
                            foreach (var (w, h) in new[] { (1440.0, 900.0), (1280.0, 720.0), (1024.0, 640.0) })
                            {
                                LayoutRoot(w, h);
                                assert(mainViewGrid.ActualWidth > 400 && mainViewGrid.ActualHeight > 300,
                                    $"MainViewGrid collapsed on {nav} ({theme}, {w}x{h}): {mainViewGrid.RenderSize}");
                            }

                            // Scan visible TextBlocks in active view for CJK leaks in English mode
                            var activeView = mainViewGrid.Children.OfType<FrameworkElement>().First(c => c.Visibility == Visibility.Visible);
                            foreach (var tb in FindVisibleTextBlocks(activeView))
                            {
                                string txt = tb.Text ?? "";
                                if (string.IsNullOrWhiteSpace(txt)) continue;
                                assert(!cjkRx.IsMatch(txt),
                                    $"English UI leaked CJK in {nav} ({theme}): '{txt}' (name='{tb.Name}')");
                            }
                        }
                    }

                    // LibraryToolsView drawer in English + live language switch back to ZH and EN
                    enApp.GlobalLibraryDrawerOpen = true;
                    enApp.Notify();
                    LayoutRoot(1440, 900);
                    var libTable = (FastVirtualTable)typeof(LibraryToolsView).GetField("LibraryTable", flags)!.GetValue(libView)!;
                    var libVendorPanel = (Panel)typeof(LibraryToolsView).GetField("LibVendorPanel", flags)!.GetValue(libView)!;
                    foreach (var tb in FindVisibleTextBlocks(libView, libTable, libVendorPanel))
                    {
                        if (!string.IsNullOrWhiteSpace(tb.Text))
                            assert(!cjkRx.IsMatch(tb.Text), $"LibraryToolsView chrome leaked CJK in EN: '{tb.Text}'");
                    }

                    // Live ZH <-> EN switching updates view labels without restart
                    mw.ApplyLanguagePreference(AppLanguagePreference.ZhHans, persist: false);
                    enApp.GlobalLibraryDrawerOpen = false;
                    enApp.ActiveNav = NavSection.FreqPlan;
                    enApp.Notify();
                    var loHighLbl = (TextBlock)typeof(FreqWorkbenchView).GetField("LoHighLabelText", flags)!.GetValue(freqView)!;
                    assert(loHighLbl.Text == "高本振", $"Expected ZH LoHighLabelText after live switch, got '{loHighLbl.Text}'");

                    mw.ApplyLanguagePreference(AppLanguagePreference.En, persist: false);
                    assert(loHighLbl.Text == "High LO", $"Expected EN LoHighLabelText after live switch, got '{loHighLbl.Text}'");

                    // 3 Editor Dialogs in English (Amplifier, Filter, Mixer, SwitchFilterBank + LibraryEntry + SpurTable)
                    static void LayoutDialogContent(Window dlg, double w, double h)
                    {
                        var content = (FrameworkElement)dlg.Content;
                        content.Width = w;
                        content.Height = h;
                        content.Measure(new Size(w, h));
                        content.Arrange(new Rect(0, 0, w, h));
                        content.UpdateLayout();
                    }
                    int mixIdx = enApp.Project.Stages.FindIndex(s => s.Mixer != null);
                    int sfbIdx = enApp.Project.Stages.FindIndex(s => s.Kind == StageKind.SwitchFilterBank);
                    int fltIdx = enApp.Project.Stages.FindIndex(s => s.Kind == StageKind.Filter);
                    foreach (int idx in new[] { 0, fltIdx, mixIdx, sfbIdx }.Where(i => i >= 0).Distinct())
                    {
                        var stgDlg = new StageEditorDialog(enApp, idx);
                        try
                        {
                            // DPI clamp smoke across 100% (1040), 125% (832), 150% (690) work-area heights
                            foreach (double workH in new[] { 1040.0, 832.0, 690.0 })
                            {
                                double clamped = StageEditorDialog.ComputeClampedInitialHeight(760.0, 480.0, 860.0, workH, out double effMin);
                                assert(clamped <= workH - 48.0 + 0.5 && effMin <= clamped, $"StageEditorDialog DPI clamp failed at workH={workH}");
                            }
                            LayoutDialogContent(stgDlg, 920, 740);
                            foreach (var tb in FindVisibleTextBlocks((DependencyObject)stgDlg.Content))
                            {
                                if (!string.IsNullOrWhiteSpace(tb.Text))
                                    assert(!cjkRx.IsMatch(tb.Text), $"StageEditorDialog(idx={idx}) leaked CJK in EN: '{tb.Text}'");
                            }
                        }
                        finally { stgDlg.Close(); }
                    }

                    var libEd = new LibraryEntryEditorDialog();
                    try
                    {
                        LayoutDialogContent(libEd, 840, 680);
                        foreach (var tb in FindVisibleTextBlocks((DependencyObject)libEd.Content))
                        {
                            if (!string.IsNullOrWhiteSpace(tb.Text))
                                assert(!cjkRx.IsMatch(tb.Text), $"LibraryEntryEditorDialog leaked CJK in EN: '{tb.Text}'");
                        }
                    }
                    finally { libEd.Close(); }

                    var spurEd = new SpurTableEditorDialog("Test Mixer", MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced), 7);
                    try
                    {
                        LayoutDialogContent(spurEd, 760, 560);
                        foreach (var tb in FindVisibleTextBlocks((DependencyObject)spurEd.Content))
                        {
                            if (!string.IsNullOrWhiteSpace(tb.Text))
                                assert(!cjkRx.IsMatch(tb.Text), $"SpurTableEditorDialog leaked CJK in EN: '{tb.Text}'");
                        }
                    }
                    finally { spurEd.Close(); }
                }
                finally
                {
                    mw.Close();
                }
            }
            finally
            {
                ThemeManager.Apply(prevTheme, persist: false);
                AppLanguage.SetPreference(prevPref, notify: true);
            }
        });

        check("gh06_charts_and_diagram_canvases_bilingual_render_csv_and_live_context_menus", _ =>
        {
            var prevPref = AppLanguage.Preference;
            var prevTheme = ThemeManager.Current;
            var cjkRx = new Regex(@"[\u4e00-\u9fff]", RegexOptions.Compiled);
            string tempDir = Path.Combine(Path.GetTempPath(), $"rfp-gh06-ui-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                static IEnumerable<string> CollectMenuHeaders(ItemsControl menu)
                {
                    foreach (object item in menu.Items)
                    {
                        if (item is MenuItem mi)
                        {
                            string hdr = mi.Header?.ToString() ?? "";
                            if (!string.IsNullOrWhiteSpace(hdr)) yield return hdr;
                            foreach (string sub in CollectMenuHeaders(mi)) yield return sub;
                        }
                    }
                }

                // 1. Live ZH -> EN -> ZH context menu refresh on RfChartCanvas & CustomDiagramCanvas
                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: true);
                var chart = new RfChartCanvas();
                var customCanvas = new CustomDiagramCanvas();
                assert(chart.ContextMenu != null && customCanvas.ContextMenu != null, "Canvases must initialize ContextMenu");

                chart.ContextMenu!.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
                customCanvas.ContextMenu!.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
                var chartHdrZh = CollectMenuHeaders(chart.ContextMenu!).ToList();
                var customHdrZh = CollectMenuHeaders(customCanvas.ContextMenu!).ToList();
                assert(chartHdrZh.Any(h => h.Contains("导出", StringComparison.Ordinal)), $"Expected ZH RfChartCanvas menu, got: {string.Join(" | ", chartHdrZh)}");
                assert(customHdrZh.Any(h => h.Contains("删除", StringComparison.Ordinal)), $"Expected ZH CustomDiagramCanvas menu, got: {string.Join(" | ", customHdrZh)}");

                AppLanguage.SetPreference(AppLanguagePreference.En, notify: true);
                chart.ContextMenu!.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
                customCanvas.ContextMenu!.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
                var chartHdrEn = CollectMenuHeaders(chart.ContextMenu!).ToList();
                var customHdrEn = CollectMenuHeaders(customCanvas.ContextMenu!).ToList();
                assert(chartHdrEn.Any(h => h.Contains("Export PNG", StringComparison.Ordinal)) && chartHdrEn.All(h => !cjkRx.IsMatch(h)),
                    $"EN RfChartCanvas menu leaked CJK: {string.Join(" | ", chartHdrEn)}");
                assert(customHdrEn.Any(h => h.Contains("Delete", StringComparison.Ordinal)) && customHdrEn.All(h => !cjkRx.IsMatch(h)),
                    $"EN CustomDiagramCanvas menu leaked CJK: {string.Join(" | ", customHdrEn)}");

                // 2. Render all RfChartCanvas modes, DiagramCanvas, FreqPlanMapCanvas, and CustomDiagramCanvas in EN & ZH + Light & Dark
                foreach (var lang in new[] { AppLanguagePreference.En, AppLanguagePreference.ZhHans })
                {
                    AppLanguage.SetPreference(lang, notify: true);
                    bool isEn = lang == AppLanguagePreference.En;
                    var proj = Presets.DualConversion20StageRx();
                    var eval = CascadeEngine.EvaluateChain(proj);
                    int mixIdx = proj.Stages.FindIndex(s => s.Mixer != null);
                    var spurCfg = SpurAnalysisConfig.FromChainMixer(proj, eval, mixIdx)!;
                    var spurRes = SpurEngine.AnalyzeSpurs(spurCfg);
                    var whatIf = SpurEngine.RunWhatIfScan(spurCfg, 100, 1200, -65.0, 35);
                    var spAll = SParamEngine.EvaluateAllSegments(proj, eval, null, 25);
                    var pnCfg = PhaseNoiseConfig.DefaultBroadbandLo(eval.Stages[mixIdx].EffectiveLoFreqMhz ?? 13600.0, proj.Config.BandwidthMhz, eval.Summary.MdsDbm);
                    var pnRes = PhaseNoiseEngine.Evaluate(pnCfg);
                    var mcRes = MonteCarloEngine.Run(proj, new MonteCarloConfig { Iterations = 80, Seed = 11 });
                    var customDoc = CustomDiagramEngine.ImportFromChain(proj, eval);

                    // CSV export localization checks (Line, GroupedBars, HorizontalBars, Histogram, Spur, SpurSpectrum, WhatIf, Smith, LogPhaseNoise)
                    chart.SetLineChart("Gain Profile", "dB", ["S1", "S2"], [
                        new ChartSeries { Name = "Gain", Values = [10.0, 22.0], Color = Colors.DodgerBlue }
                    ]);
                    string csvLine = Path.Combine(tempDir, $"line_{lang}.csv");
                    chart.ExportCsv(csvLine);
                    string lineText = File.ReadAllText(csvLine);
                    assert(lineText.Contains("X,Gain (dB)", StringComparison.Ordinal) && (!isEn || !cjkRx.IsMatch(lineText)), $"Line CSV check failed: {lineText}");

                    chart.SetGroupedBarChart("Contributions", "%", [
                        new BarCategoryItem { Label = "S1", SubLabel = "LNA", ValueA = 70.0, ValueB = 20.0 },
                        new BarCategoryItem { Label = "S2", SubLabel = "MIX", ValueA = 30.0, ValueB = 80.0 }
                    ], "NF", Colors.Coral, "IIP3", Colors.DodgerBlue);
                    string csvBar = Path.Combine(tempDir, $"bar_{lang}.csv");
                    chart.ExportCsv(csvBar);
                    string barText = File.ReadAllText(csvBar);
                    if (isEn) assert(barText.StartsWith("Category,Note,", StringComparison.Ordinal) && !cjkRx.IsMatch(barText), $"EN GroupedBars CSV failed: {barText}");
                    else assert(barText.StartsWith("类别,说明,", StringComparison.Ordinal), $"ZH GroupedBars CSV failed: {barText}");

                    chart.SetHorizontalBarChart("Sensitivity", "%", [
                        new BarCategoryItem { Label = "S1", SubLabel = "LNA", ValueA = 65.0 }
                    ], Colors.Teal);
                    string csvHbar = Path.Combine(tempDir, $"hbar_{lang}.csv");
                    chart.ExportCsv(csvHbar);
                    string hbarText = File.ReadAllText(csvHbar);
                    if (isEn) assert(hbarText.StartsWith("Item,Value(%)", StringComparison.Ordinal) && !cjkRx.IsMatch(hbarText), "EN HorizontalBars CSV failed");
                    else assert(hbarText.StartsWith("项目,数值(%)", StringComparison.Ordinal), "ZH HorizontalBars CSV failed");

                    chart.SetHistogram("Gain Distribution", new HistogramData
                    {
                        Unit = "dB",
                        Bins = [(mcRes.Gain.P5, 12), (mcRes.Gain.Nominal, 36), (mcRes.Gain.P95, 14)],
                        Nominal = mcRes.Gain.Nominal,
                        P5 = mcRes.Gain.P5,
                        P95 = mcRes.Gain.P95,
                        TargetLine = proj.Config.TargetMinGainDb
                    });
                    string csvHist = Path.Combine(tempDir, $"hist_{lang}.csv");
                    chart.ExportCsv(csvHist);
                    string histText = File.ReadAllText(csvHist);
                    if (isEn) assert(histText.StartsWith("BinCenter(dB),Count", StringComparison.Ordinal) && !cjkRx.IsMatch(histText), "EN Histogram CSV failed");
                    else assert(histText.StartsWith("区间中心(dB),样本次数", StringComparison.Ordinal), "ZH Histogram CSV failed");

                    chart.SetSpurChart(spurRes, null, false, -65.0);
                    string csvSpur = Path.Combine(tempDir, $"spur_{lang}.csv");
                    chart.ExportCsv(csvSpur);
                    string spurText = File.ReadAllText(csvSpur);
                    if (isEn) assert(spurText.StartsWith("SpurFormula,Type,", StringComparison.Ordinal) && !cjkRx.IsMatch(spurText), "EN Spur CSV failed");
                    else assert(spurText.StartsWith("杂散公式,类型,", StringComparison.Ordinal), "ZH Spur CSV failed");

                    chart.SetSpurSpectrumChart(spurRes, null, false, -65.0);
                    string csvSpec = Path.Combine(tempDir, $"spec_{lang}.csv");
                    chart.ExportCsv(csvSpec);
                    string specText = File.ReadAllText(csvSpec);
                    if (isEn) assert(specText.StartsWith("Formula,Type,", StringComparison.Ordinal) && !cjkRx.IsMatch(specText), "EN SpurSpectrum CSV failed");
                    else assert(specText.StartsWith("信号/杂散公式,类型,", StringComparison.Ordinal), "ZH SpurSpectrum CSV failed");

                    chart.SetWhatIfChart(whatIf, spurCfg.IfCenterMhz, false, null);
                    string csvWhatIf = Path.Combine(tempDir, $"whatif_{lang}.csv");
                    chart.ExportCsv(csvWhatIf);
                    string whatIfText = File.ReadAllText(csvWhatIf);
                    if (isEn) assert(whatIfText.StartsWith("CandidateIF(MHz),RequiredLO(MHz),", StringComparison.Ordinal) && !cjkRx.IsMatch(whatIfText), "EN WhatIf CSV failed");
                    else assert(whatIfText.StartsWith("候选IF(MHz),所需LO(MHz),", StringComparison.Ordinal), "ZH WhatIf CSV failed");

                    chart.SetSmithChart("Smith", spAll.Segments[0].Res, false, true, true);
                    string csvSmith = Path.Combine(tempDir, $"smith_{lang}.csv");
                    chart.ExportCsv(csvSmith);
                    if (isEn) assert(!cjkRx.IsMatch(File.ReadAllText(csvSmith)), "EN Smith CSV leaked CJK");

                    chart.SetLogPhaseNoiseChart("Phase Noise", [
                        new RfChartCanvas.LogPnSeries { Name = "LO1", Color = Colors.DodgerBlue, Points = pnCfg.Profile.Select(p => (p.OffsetHz, p.DbcHz)).ToList() }
                    ], pnCfg.IntStartHz, pnCfg.IntStopHz, 1e6, -135.0);
                    string csvPn = Path.Combine(tempDir, $"pn_{lang}.csv");
                    chart.ExportCsv(csvPn);
                    if (isEn) assert(!cjkRx.IsMatch(File.ReadAllText(csvPn)), "EN Phase Noise CSV leaked CJK");

                    // Offscreen bitmap renders across Light & Dark themes
                    foreach (var theme in new[] { AppThemeMode.Light, AppThemeMode.Dark })
                    {
                        ThemeManager.Apply(theme, persist: false);
                        bool isDark = theme == AppThemeMode.Dark;

                        chart.SetLineChart("Gain Profile", "dB", ["S1", "S2"], [new ChartSeries { Name = "Gain", Values = [10.0, 22.0], Color = Colors.DodgerBlue }]);
                        assert(chart.RenderToBitmap(640, 320, 1.0).PixelWidth == 640, "Line render failed");
                        chart.SetSpurSpectrumChart(spurRes, null, false, -65.0);
                        assert(chart.RenderToBitmap(640, 320, 1.0).PixelWidth == 640, "SpurSpectrum render failed");
                        chart.SetWhatIfChart(whatIf, spurCfg.IfCenterMhz, false, null);
                        assert(chart.RenderToBitmap(640, 320, 1.0).PixelWidth == 640, "WhatIf render failed");
                        chart.SetSmithChart("Smith", spAll.Segments[0].Res, false, true, true);
                        assert(chart.RenderToBitmap(480, 360, 1.0).PixelWidth == 480, "Smith render failed");
                        chart.SetEmptyState("Empty", "No data");
                        assert(chart.RenderToBitmap(480, 240, 1.0).PixelWidth == 480, "Empty state render failed");

                        assert(DiagramCanvas.RenderToBitmap(proj, eval, detailed: false, scale: 1.0, dark: isDark).PixelWidth > 200, "Brief DiagramCanvas render failed");
                        assert(DiagramCanvas.RenderToBitmap(proj, eval, detailed: true, scale: 1.0, dark: isDark).PixelWidth > 200, "Detailed DiagramCanvas render failed");
                        assert(CustomDiagramCanvas.RenderToBitmap(customDoc, scale: 1.0).PixelWidth > 200, "CustomDiagramCanvas render failed");

                        var mapCanvas = new FreqPlanMapCanvas { Width = 760, Height = 360 };
                        double rfMid = 0.5 * (spurCfg.RfStartMhz + spurCfg.RfStopMhz);
                        var bandRows = new List<FreqPlanMapCanvas.StageBandRow>
                        {
                            new()
                            {
                                ActiveOrdinal = 1,
                                Label = "S12 · Mixer 1",
                                ModeShort = "LO-RF",
                                FreqInMhz = rfMid,
                                FreqOutMhz = spurCfg.IfCenterMhz,
                                LoFreqMhz = spurCfg.LoFreqMhz,
                                ImageFreqMhz = Math.Abs(2 * spurCfg.LoFreqMhz - rfMid),
                                BandwidthMhz = spurCfg.IfBwMhz,
                                PreselectorRejDb = 50.0,
                                Highlighted = true
                            }
                        };
                        mapCanvas.UpdateData(bandRows, null, FreqDisplayUnit.Mhz, perStageAutoScale: false);
                        mapCanvas.Measure(new Size(760, 360));
                        mapCanvas.Arrange(new Rect(0, 0, 760, 360));
                        var rtb = new RenderTargetBitmap(760, 360, 96, 96, PixelFormats.Pbgra32);
                        rtb.Render(mapCanvas);
                        assert(rtb.PixelWidth == 760, "FreqPlanMapCanvas render failed");
                    }
                }
            }
            finally
            {
                ThemeManager.Apply(prevTheme, persist: false);
                AppLanguage.SetPreference(prevPref, notify: true);
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });

        check("gh11_live_language_switch_translates_opened_project_content_caches_and_library_without_dirtying", _ =>
        {
            var prevPref = AppLanguage.Preference;
            var cjkRx = new Regex(@"[\u4e00-\u9fff]", RegexOptions.Compiled);
            try
            {
                // 1. Open in Simplified Chinese -> live-switch to English -> live-switch back to Chinese
                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: true);
                var mwApp = new AppController();
                mwApp.LoadPreset(0);
                mwApp.Project.Stages[1].Name = "My Custom Limiter 99"; // User custom text must survive untouched
                mwApp.IsDirty = false;
                var mw = new MainWindow(mwApp);
                try
                {
                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var sideStateCombo = (ComboBox)typeof(MainWindow).GetField("SideStateCombo", flags)!.GetValue(mw)!;
                    var titleText = (TextBlock)typeof(MainWindow).GetField("HeaderProjectTitle", flags)!.GetValue(mw)!;
                    assert(cjkRx.IsMatch(mwApp.Project.Config.Name) && mwApp.Project.Stages[0].Name == "输入射频电缆",
                        $"Expected ZH initial opened content, got '{mwApp.Project.Config.Name}' / '{mwApp.Project.Stages[0].Name}'");

                    // Prime caches in ZH
                    var evZh = mwApp.GetCachedEval();
                    assert(evZh.Summary.ActiveStateName == "标称态", $"Expected ZH cached state, got '{evZh.Summary.ActiveStateName}'");

                    // Live switch ZH -> EN
                    mw.ApplyLanguagePreference(AppLanguagePreference.En, persist: false);
                    assert(!mwApp.IsDirty, "Live language switch must not mark project dirty");
                    assert(!cjkRx.IsMatch(mwApp.Project.Config.Name) && !cjkRx.IsMatch(titleText.Text),
                        $"Project title stayed Chinese after ZH->EN switch: '{mwApp.Project.Config.Name}' / '{titleText.Text}'");
                    assert(mwApp.Project.Stages[0].Name == "Input RF Cable",
                        $"Stage[0].Name stayed Chinese after ZH->EN switch: '{mwApp.Project.Stages[0].Name}'");
                    assert(mwApp.Project.Stages[1].Name == "My Custom Limiter 99",
                        $"User custom stage name must be preserved, got '{mwApp.Project.Stages[1].Name}'");
                    assert(mwApp.Project.Stages.All(s => !cjkRx.IsMatch(s.Name) && !cjkRx.IsMatch(s.Group)),
                        "Built-in stages/groups leaked CJK after ZH->EN live switch");
                    assert(mwApp.Project.States.All(s => !cjkRx.IsMatch(s.Name)),
                        "Built-in operating states leaked CJK after ZH->EN live switch");
                    assert(sideStateCombo.Items.Cast<string>().All(s => !cjkRx.IsMatch(s)),
                        "Sidebar state dropdown leaked CJK after ZH->EN live switch");
                    var evEn = mwApp.GetCachedEval();
                    assert(!cjkRx.IsMatch(evEn.Summary.ActiveStateName),
                        $"Cached EvaluationResult stayed Chinese after ZH->EN switch: '{evEn.Summary.ActiveStateName}'");

                    // Built-in library entries localized cleanly in English even if seeded in Chinese
                    string locLibName = PresetTextLocalizer.Localize("宽带低噪放 LNA", UiLanguage.En);
                    assert(!cjkRx.IsMatch(locLibName) && locLibName.Contains("LNA", StringComparison.Ordinal),
                        $"Expected English library name for built-in entry, got '{locLibName}'");

                    // Live switch EN -> ZH
                    mw.ApplyLanguagePreference(AppLanguagePreference.ZhHans, persist: false);
                    assert(!mwApp.IsDirty, "Live switch back to ZH must not mark project dirty");
                    assert(mwApp.Project.Stages[0].Name == "输入射频电缆",
                        $"Stage[0].Name failed to switch back to ZH: '{mwApp.Project.Stages[0].Name}'");
                    assert(mwApp.Project.States[0].Name == "标称态",
                        $"State[0].Name failed to switch back to ZH: '{mwApp.Project.States[0].Name}'");
                    assert(mwApp.Project.Stages[1].Name == "My Custom Limiter 99",
                        $"User custom stage name must stay preserved after EN->ZH, got '{mwApp.Project.Stages[1].Name}'");

                    // 2. Open English example .rfp.json while in EN -> live switch to ZH
                    mw.ApplyLanguagePreference(AppLanguagePreference.En, persist: false);
                    string rxExample = Path.Combine(WorkspacePaths.WorkspaceRootDir(), "examples", "01_rx_dual_conversion_2_18ghz.rfp.json");
                    mwApp.LoadFromFile(rxExample);
                    assert(!cjkRx.IsMatch(mwApp.Project.Config.Name), "Loaded EN example should start in English");
                    mw.ApplyLanguagePreference(AppLanguagePreference.ZhHans, persist: false);
                    assert(cjkRx.IsMatch(mwApp.Project.Config.Name) && mwApp.Project.Stages[0].Name == "输入射频电缆",
                        $"Opened English example failed to translate to ZH: '{mwApp.Project.Config.Name}' / '{mwApp.Project.Stages[0].Name}'");
                }
                finally
                {
                    mw.Close();
                }
            }
            finally
            {
                AppLanguage.SetPreference(prevPref, notify: true);
            }
        });
    }

    private static IEnumerable<TextBlock> FindVisibleTextBlocks(DependencyObject root, params DependencyObject[] skipSubtrees)
    {
        foreach (var skip in skipSubtrees)
            if (ReferenceEquals(root, skip)) yield break;
        if (root is UIElement ue && ue.Visibility != Visibility.Visible) yield break;
        if (root is TextBlock tb) yield return tb;
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            foreach (var child in FindVisibleTextBlocks(System.Windows.Media.VisualTreeHelper.GetChild(root, i), skipSubtrees))
                yield return child;
        }
    }
}
