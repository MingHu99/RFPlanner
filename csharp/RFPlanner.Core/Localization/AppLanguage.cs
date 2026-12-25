using System.Globalization;

namespace RFPlanner.Core.Localization;

public enum AppLanguagePreference
{
    System,
    ZhHans,
    En
}

public enum UiLanguage
{
    ZhHans,
    En
}

/// <summary>
/// Central language state shared by RFPlanner.Core and RFPlanner.App.
/// Tracks UI language (Simplified Chinese vs English) independently from numeric
/// parsing/formatting (which stays CultureInfo.InvariantCulture for RF engineering reliability).
/// </summary>
public static class AppLanguage
{
    private static readonly object Sync = new();
    private static readonly CultureInfo StartupSystemUiCulture = CultureInfo.CurrentUICulture;
    private static readonly CultureInfo ZhCulture = CultureInfo.GetCultureInfo("zh-Hans");
    private static readonly CultureInfo EnCulture = CultureInfo.GetCultureInfo("en-US");

    public static AppLanguagePreference Preference { get; private set; } = AppLanguagePreference.System;
    public static UiLanguage Current { get; private set; } = Resolve(AppLanguagePreference.System, StartupSystemUiCulture);
    public static bool IsEnglish => Current == UiLanguage.En;
    public static bool IsChinese => Current == UiLanguage.ZhHans;
    public static CultureInfo UiCulture => IsEnglish ? EnCulture : ZhCulture;
    public static string CurrentTag => IsEnglish ? "en" : "zh-CN";

    public static event Action<UiLanguage>? LanguageChanged;

    public static UiLanguage Resolve(AppLanguagePreference preference, CultureInfo? systemCulture = null)
    {
        return preference switch
        {
            AppLanguagePreference.ZhHans => UiLanguage.ZhHans,
            AppLanguagePreference.En => UiLanguage.En,
            _ => IsChineseCulture(systemCulture ?? StartupSystemUiCulture) ? UiLanguage.ZhHans : UiLanguage.En
        };
    }

    public static bool IsChineseCulture(CultureInfo? culture)
    {
        if (culture == null) return false;
        return string.Equals(culture.TwoLetterISOLanguageName, "zh", StringComparison.OrdinalIgnoreCase);
    }

    public static string ToCode(AppLanguagePreference preference) => preference switch
    {
        AppLanguagePreference.ZhHans => "zh-CN",
        AppLanguagePreference.En => "en",
        _ => "system"
    };

    public static AppLanguagePreference ParsePreference(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return AppLanguagePreference.System;

        string normalized = raw.Trim().ToLowerInvariant().Replace('_', '-');
        if (normalized is "system" or "auto" or "default" or "0")
            return AppLanguagePreference.System;
        if (normalized is "zh" or "zh-cn" or "zh-hans" or "zh-sg" or "zh-tw" or "zh-hk" or "zhhans" or "chinese" or "1")
            return AppLanguagePreference.ZhHans;
        if (normalized is "en" or "en-us" or "en-gb" or "english" or "2")
            return AppLanguagePreference.En;
        if (normalized.StartsWith("zh-", StringComparison.Ordinal))
            return AppLanguagePreference.ZhHans;
        if (normalized.StartsWith("en-", StringComparison.Ordinal))
            return AppLanguagePreference.En;

        return AppLanguagePreference.System;
    }

    public static UiLanguage SetPreference(
        AppLanguagePreference preference,
        CultureInfo? systemCultureOverride = null,
        bool notify = true)
    {
        UiLanguage resolved;
        bool changed;
        lock (Sync)
        {
            resolved = Resolve(preference, systemCultureOverride);
            changed = Preference != preference || Current != resolved;
            Preference = preference;
            Current = resolved;
            var uiCulture = resolved == UiLanguage.En ? EnCulture : ZhCulture;
            CultureInfo.DefaultThreadCurrentUICulture = uiCulture;
            Thread.CurrentThread.CurrentUICulture = uiCulture;
        }

        if (notify && changed)
            LanguageChanged?.Invoke(resolved);

        return resolved;
    }

    public static string Pick(string zh, string en) => IsEnglish ? en : zh;

    public static string Pick(UiLanguage language, string zh, string en) =>
        language == UiLanguage.En ? en : zh;

    internal static (AppLanguagePreference Pref, UiLanguage Current) CaptureState()
    {
        lock (Sync) return (Preference, Current);
    }

    internal static void RestoreState(AppLanguagePreference pref, UiLanguage current)
    {
        lock (Sync)
        {
            Preference = pref;
            Current = current;
            var uiCulture = current == UiLanguage.En ? EnCulture : ZhCulture;
            CultureInfo.DefaultThreadCurrentUICulture = uiCulture;
            Thread.CurrentThread.CurrentUICulture = uiCulture;
        }
    }
}
