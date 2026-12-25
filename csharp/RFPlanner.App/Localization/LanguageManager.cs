using System.Globalization;
using RFPlanner.App.State;
using RFPlanner.Core.Localization;

namespace RFPlanner.App.Localization;

/// <summary>
/// Coordinates persistent UI language preferences (System / Simplified Chinese / English)
/// stored in UserPreferences (portable config/user_settings.json or %AppData%\RFPlanner\user_settings.json).
/// </summary>
public static class LanguageManager
{
    public static AppLanguagePreference Preference => AppLanguage.Preference;
    public static UiLanguage Current => AppLanguage.Current;

    public static event Action<UiLanguage>? LanguageChanged
    {
        add => AppLanguage.LanguageChanged += value;
        remove => AppLanguage.LanguageChanged -= value;
    }

    public static UiLanguage Initialize(string? settingsPath = null, CultureInfo? systemCultureOverride = null)
    {
        var prefs = UserPreferences.LoadOrDefault(settingsPath);
        var pref = prefs.GetLanguagePreference();
        return AppLanguage.SetPreference(pref, systemCultureOverride, notify: false);
    }

    public static UiLanguage Apply(
        AppLanguagePreference preference,
        UserPreferences? activePreferences = null,
        bool persist = true,
        string? settingsPath = null,
        CultureInfo? systemCultureOverride = null)
    {
        var resolved = AppLanguage.SetPreference(preference, systemCultureOverride, notify: true);

        if (activePreferences != null)
        {
            activePreferences.SetLanguagePreference(preference);
            if (persist)
                activePreferences.Save();
        }
        else if (persist)
        {
            var prefs = UserPreferences.LoadOrDefault(settingsPath);
            prefs.SetLanguagePreference(preference);
            prefs.Save();
        }

        return resolved;
    }

    public static string FormatLanguageSwitchStatus(AppLanguagePreference preference, UiLanguage resolved)
    {
        string activeName = Loc.Get(resolved == UiLanguage.En ? "Lang.DisplayName.En" : "Lang.DisplayName.ZhHans");
        return preference == AppLanguagePreference.System
            ? Loc.Format("Status.LanguageChanged.System", activeName)
            : Loc.Format("Status.LanguageChanged.Manual", activeName);
    }
}
