using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.State;

/// <summary>
/// Local machine/user display preferences persisted to %AppData%\RFPlanner\user_settings.json.
/// Deliberately separated from .rfp.json so sharing project files never overwrites a colleague's
/// theme, display units, or window geometry.
/// </summary>
public sealed class UserPreferences
{
    [JsonPropertyName("sidebar_collapsed")]
    public bool SidebarCollapsed { get; set; }

    [JsonPropertyName("cascade_card_detailed")]
    public bool CascadeCardDetailed { get; set; } = true;

    [JsonPropertyName("cascade_top_height")]
    public double CascadeTopHeight { get; set; } = 368.0;

    [JsonPropertyName("ip_input_ref")]
    public NonlinearInputRef IpInputRef { get; set; } = NonlinearInputRef.OutputRef;

    [JsonPropertyName("plots_show_point_values")]
    public bool PlotsShowPointValues { get; set; } = false;

    [JsonPropertyName("plots_freq_unit")]
    public FreqDisplayUnit PlotsFreqUnit { get; set; } = FreqDisplayUnit.Mhz;

    [JsonPropertyName("plots_pin_unit")]
    public PowerPlotUnit PlotsPinUnit { get; set; } = PowerPlotUnit.Dbm;

    [JsonPropertyName("spur_freq_unit")]
    public FreqDisplayUnit SpurFreqUnit { get; set; } = FreqDisplayUnit.Mhz;

    [JsonPropertyName("sparam_freq_unit")]
    public FreqDisplayUnit SParamFreqUnit { get; set; } = FreqDisplayUnit.Mhz;

    [JsonPropertyName("freq_plan_per_stage_auto_scale")]
    public bool MapPerStageAutoScale { get; set; } = true;

    [JsonPropertyName("window_width")]
    public double WindowWidth { get; set; } = 1480.0;

    [JsonPropertyName("window_height")]
    public double WindowHeight { get; set; } = 920.0;

    [JsonPropertyName("window_maximized")]
    public bool WindowMaximized { get; set; }

    [JsonPropertyName("recent_files")]
    public List<string> RecentFiles { get; set; } = new();

    [JsonPropertyName("ui_language")]
    public string UiLanguage { get; set; } = "system";

    [JsonPropertyName("auto_check_updates")]
    public bool AutoCheckUpdates { get; set; } = true;

    [JsonPropertyName("skipped_update_version")]
    public string SkippedUpdateVersion { get; set; } = "";

    [JsonPropertyName("cascade_detail_columns")]
    public List<string>? CascadeDetailColumns { get; set; }

    public AppLanguagePreference GetLanguagePreference() => AppLanguage.ParsePreference(UiLanguage);

    public void SetLanguagePreference(AppLanguagePreference preference) =>
        UiLanguage = AppLanguage.ToCode(preference);

    public static string SettingsFilePath()
    {
        if (WorkspacePaths.IsPortableMode())
            return Path.Combine(WorkspacePaths.WorkspaceRootDir(), "config", "user_settings.json");
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "RFPlanner", "user_settings.json");
    }

    private string? _settingsPath;

    public static UserPreferences LoadOrDefault(string? path = null)
    {
        UserPreferences? prefs = null;
        try
        {
            path ??= SettingsFilePath();
            if (File.Exists(path))
                prefs = JsonSerializer.Deserialize<UserPreferences>(File.ReadAllText(path, Encoding.UTF8), ProjectStorage.JsonOptions);
        }
        catch
        {
            // A damaged or unreadable preferences file must not prevent startup or project access.
        }
        prefs ??= new UserPreferences();
        prefs.Sanitize();
        prefs._settingsPath = path;
        return prefs;
    }

    private void Sanitize()
    {
        CascadeTopHeight = double.IsFinite(CascadeTopHeight) ? Math.Clamp(CascadeTopHeight, 140.0, 580.0) : 368.0;
        WindowWidth = double.IsFinite(WindowWidth) ? Math.Clamp(WindowWidth, 800.0, 7680.0) : 1480.0;
        WindowHeight = double.IsFinite(WindowHeight) ? Math.Clamp(WindowHeight, 560.0, 4320.0) : 920.0;
        if (!Enum.IsDefined(IpInputRef)) IpInputRef = NonlinearInputRef.OutputRef;
        if (!Enum.IsDefined(PlotsFreqUnit)) PlotsFreqUnit = FreqDisplayUnit.Mhz;
        if (!Enum.IsDefined(PlotsPinUnit)) PlotsPinUnit = PowerPlotUnit.Dbm;
        if (!Enum.IsDefined(SpurFreqUnit)) SpurFreqUnit = FreqDisplayUnit.Mhz;
        if (!Enum.IsDefined(SParamFreqUnit)) SParamFreqUnit = FreqDisplayUnit.Mhz;
        RecentFiles ??= new();
        RecentFiles.RemoveAll(string.IsNullOrWhiteSpace);
        if (RecentFiles.Count > 8) RecentFiles.RemoveRange(8, RecentFiles.Count - 8);
        UiLanguage = AppLanguage.ToCode(AppLanguage.ParsePreference(UiLanguage));
        SkippedUpdateVersion = string.IsNullOrWhiteSpace(SkippedUpdateVersion)
            ? ""
            : SkippedUpdateVersion.Trim()[..Math.Min(SkippedUpdateVersion.Trim().Length, 64)];
        if (CascadeDetailColumns != null)
        {
            CascadeDetailColumns = CascadeDetailColumns
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Select(k => k.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(32)
                .ToList();
        }
    }

    public void Save()
    {
        string? tmp = null;
        try
        {
            string path = _settingsPath ?? SettingsFilePath();
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(this, ProjectStorage.JsonOptions);
            tmp = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
            tmp = null;
        }
        catch
        {
            if (tmp != null)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
            // Non-fatal: user preferences must never block app shutdown
        }
    }

    public void RecordRecentFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        RecentFiles.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, filePath);
        if (RecentFiles.Count > 8) RecentFiles.RemoveRange(8, RecentFiles.Count - 8);
    }
}
