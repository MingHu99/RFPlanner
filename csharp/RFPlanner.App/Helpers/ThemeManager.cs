using System.IO;
using System.Text.Json;
using System.Windows;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Helpers;

public enum AppThemeMode
{
    Light,
    Dark
}

/// <summary>
/// Runtime dual-theme manager switching seamlessly between Apple Precision Daylight (Light)
/// and Linear Dark Precision (Dark). Swaps the root palette ResourceDictionary, updates Win11
/// DWM immersive dark/light titlebars across all open windows, persists choice across launches,
/// and notifies custom DrawingContext controls while preserving forced Print-White exports.
/// </summary>
public static class ThemeManager
{
    private sealed class UiPrefs
    {
        public string Theme { get; set; } = "Light";
    }

    private static readonly Uri LightPaletteUri = new("pack://application:,,,/RFPlanner;component/Theme/LightPrecisionPalette.xaml", UriKind.Absolute);
    private static readonly Uri DarkPaletteUri = new("pack://application:,,,/RFPlanner;component/Theme/DarkPrecisionPalette.xaml", UriKind.Absolute);
    private static ResourceDictionary? _lightPaletteCache;
    private static ResourceDictionary? _darkPaletteCache;

    public static AppThemeMode Current { get; private set; } = AppThemeMode.Light;
    public static bool IsDark => Current == AppThemeMode.Dark;

    public static event Action<AppThemeMode>? ThemeChanged;

    internal static string PrefsFilePath => WorkspacePaths.IsPortableMode()
        ? Path.Combine(WorkspacePaths.WorkspaceRootDir(), "config", "ui_prefs.json")
        : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RFPlanner",
            "ui_prefs.json");

    public static void Initialize()
    {
        var saved = LoadSavedTheme();
        Apply(saved, persist: false);
    }

    public static void Toggle() => Apply(IsDark ? AppThemeMode.Light : AppThemeMode.Dark, persist: true);

    private static ResourceDictionary GetPalette(bool isDark)
    {
        if (isDark)
            return _darkPaletteCache ??= new ResourceDictionary { Source = DarkPaletteUri };
        return _lightPaletteCache ??= new ResourceDictionary { Source = LightPaletteUri };
    }

    private static readonly object SaveGate = new();
    private static AppThemeMode? _pendingSaveMode;
    private static bool _saveWorkerRunning;

    public static void Apply(AppThemeMode mode, bool persist = true)
    {
        Current = mode;
        bool isDark = mode == AppThemeMode.Dark;

        var app = Application.Current;
        if (app?.Resources?.MergedDictionaries != null && app.Resources.MergedDictionaries.Count > 0)
        {
            var target = GetPalette(isDark);
            if (!ReferenceEquals(app.Resources.MergedDictionaries[0], target))
                app.Resources.MergedDictionaries[0] = target;
        }

        if (app != null)
        {
            foreach (Window win in app.Windows)
            {
                try { MicaBackdropHelper.UpdateWindowTheme(win, isDark); } catch { }
            }
        }

        if (persist)
            EnqueueThemeSave(mode);

        ThemeChanged?.Invoke(mode);
    }

    private static void EnqueueThemeSave(AppThemeMode mode)
    {
        lock (SaveGate)
        {
            _pendingSaveMode = mode;
            if (_saveWorkerRunning) return;
            _saveWorkerRunning = true;
        }
        _ = Task.Run(() =>
        {
            while (true)
            {
                AppThemeMode toWrite;
                lock (SaveGate)
                {
                    if (!_pendingSaveMode.HasValue)
                    {
                        _saveWorkerRunning = false;
                        return;
                    }
                    toWrite = _pendingSaveMode.Value;
                    _pendingSaveMode = null;
                }
                SaveTheme(toWrite);
            }
        });
    }

    private static AppThemeMode LoadSavedTheme()
    {
        try
        {
            string path = PrefsFilePath;
            if (!File.Exists(path)) return AppThemeMode.Light;
            var prefs = JsonSerializer.Deserialize<UiPrefs>(File.ReadAllText(path));
            return string.Equals(prefs?.Theme, "Dark", StringComparison.OrdinalIgnoreCase)
                ? AppThemeMode.Dark
                : AppThemeMode.Light;
        }
        catch
        {
            return AppThemeMode.Light;
        }
    }

    private static void SaveTheme(AppThemeMode mode)
    {
        string? tmp = null;
        try
        {
            string path = PrefsFilePath;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(new UiPrefs { Theme = mode == AppThemeMode.Dark ? "Dark" : "Light" });
            tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, overwrite: true);
            tmp = null;
        }
        catch { }
        finally
        {
            if (tmp != null) { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }
    }
}
