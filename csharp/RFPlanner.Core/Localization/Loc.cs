using System.Globalization;
using System.Text.RegularExpressions;

namespace RFPlanner.Core.Localization;

/// <summary>
/// Modular bilingual (Simplified Chinese / English) string catalog with fallback,
/// InvariantCulture formatting, and automated completeness/placeholder integrity auditing.
/// Domain catalogs register entries in separate partial/static files to keep every file concise.
/// </summary>
public static partial class Loc
{
    private static readonly Dictionary<string, string> ZhMap = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> EnMap = new(StringComparer.Ordinal);
    private static readonly List<string> RegistrationIssues = new();
    private static readonly Regex PlaceholderRx = new(@"(?<!\{)(?:\{\{)*\{(\d+)(?:[,\:][^}]*)?\}", RegexOptions.Compiled);

    static Loc()
    {
        RegisterCommonCatalog();
        RegisterShellCatalog();
        RegisterDialogsCatalog();
        RegisterFreqCascadeCatalog();
        RegisterAnalysisCatalog();
        RegisterEditorsCatalog();
        RegisterRfToolsCatalog();
    }

    internal static void Register(string key, string zh, string en)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            RegistrationIssues.Add("Empty localization key registered.");
            return;
        }
        if (ZhMap.ContainsKey(key) || EnMap.ContainsKey(key))
            RegistrationIssues.Add($"Duplicate localization key: '{key}'");
        ZhMap[key] = zh;
        EnMap[key] = en;
    }

    public static int Count => ZhMap.Count;

    public static IReadOnlyCollection<string> AllKeys => ZhMap.Keys;

    public static bool HasKey(string key) =>
        !string.IsNullOrWhiteSpace(key) && ZhMap.ContainsKey(key) && EnMap.ContainsKey(key);

    public static string Get(string key) => Get(key, AppLanguage.Current);

    public static string Get(string key, UiLanguage language)
    {
        if (string.IsNullOrWhiteSpace(key)) return "";
        var primary = language == UiLanguage.En ? EnMap : ZhMap;
        if (primary.TryGetValue(key, out string? value) && !string.IsNullOrEmpty(value))
            return value;
        if (EnMap.TryGetValue(key, out string? enFallback) && !string.IsNullOrEmpty(enFallback))
            return enFallback;
        if (ZhMap.TryGetValue(key, out string? zhFallback) && !string.IsNullOrEmpty(zhFallback))
            return zhFallback;
        return key;
    }

    public static string Format(string key, params object?[] args) =>
        Format(AppLanguage.Current, key, args);

    public static string Format(UiLanguage language, string key, params object?[] args)
    {
        string template = Get(key, language);
        if (args == null || args.Length == 0)
            return template;
        try
        {
            return string.Format(CultureInfo.InvariantCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public static IReadOnlyList<string> ValidateCatalog()
    {
        var issues = new List<string>(RegistrationIssues);

        foreach (var (key, zhVal) in ZhMap)
        {
            if (!EnMap.TryGetValue(key, out string? enVal))
            {
                issues.Add($"Missing English translation for key '{key}'.");
                continue;
            }
            if (string.IsNullOrWhiteSpace(zhVal))
                issues.Add($"Empty Simplified Chinese translation for key '{key}'.");
            if (string.IsNullOrWhiteSpace(enVal))
                issues.Add($"Empty English translation for key '{key}'.");

            var zhPlaceholders = ExtractPlaceholderIndices(zhVal);
            var enPlaceholders = ExtractPlaceholderIndices(enVal);
            if (!zhPlaceholders.SetEquals(enPlaceholders))
            {
                issues.Add($"Placeholder mismatch for key '{key}': zh={{{string.Join(",", zhPlaceholders.OrderBy(i => i))}}} vs en={{{string.Join(",", enPlaceholders.OrderBy(i => i))}}}.");
            }
        }

        foreach (string key in EnMap.Keys)
        {
            if (!ZhMap.ContainsKey(key))
                issues.Add($"Missing Simplified Chinese translation for key '{key}'.");
        }

        return issues;
    }

    private static HashSet<int> ExtractPlaceholderIndices(string? text)
    {
        var result = new HashSet<int>();
        if (string.IsNullOrEmpty(text)) return result;
        foreach (Match m in PlaceholderRx.Matches(text))
        {
            if (int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx))
                result.Add(idx);
        }
        return result;
    }
}
