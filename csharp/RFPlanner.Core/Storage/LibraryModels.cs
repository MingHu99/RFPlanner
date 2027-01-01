using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using RFPlanner.Core.Models;

namespace RFPlanner.Core.Storage;

public enum LibraryAssetKind
{
    S2p = 0,
    DatasheetPdf = 1,
    MatchingFile = 2
}

public static class LibraryAssetKindExtensions
{
    public static string SubFolder(this LibraryAssetKind kind) => kind switch
    {
        LibraryAssetKind.S2p => "s2p",
        LibraryAssetKind.DatasheetPdf => "datasheets",
        _ => "matching"
    };

    public static string DisplayName(this LibraryAssetKind kind) => kind switch
    {
        LibraryAssetKind.S2p => RFPlanner.Core.Localization.AppLanguage.Pick("S2P 模型", "S2P Model"),
        LibraryAssetKind.DatasheetPdf => RFPlanner.Core.Localization.AppLanguage.Pick("规格书 PDF", "Datasheet PDF"),
        _ => RFPlanner.Core.Localization.AppLanguage.Pick("阻抗匹配文件", "Matching File")
    };

    private static readonly HashSet<string> AllowedS2pExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".s2p", ".s1p", ".s3p", ".s4p", ".txt", ".csv"
    };

    private static readonly HashSet<string> AllowedPdfExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf"
    };

    private static readonly HashSet<string> AllowedMatchingExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".s2p", ".s1p", ".s3p", ".s4p", ".pdf",
        ".png", ".jpg", ".jpeg", ".bmp", ".webp",
        ".txt", ".csv", ".md", ".json"
    };

    /// <summary>
    /// Strict per-kind file extension allowlist enforced across vault attachment, .rflib import,
    /// SQLite persistence, and OS shell opening (prevents executable/script RCE via crafted .rflib).
    /// </summary>
    public static bool IsAllowedExtension(this LibraryAssetKind kind, string? pathOrFileName)
    {
        if (string.IsNullOrWhiteSpace(pathOrFileName)) return false;
        string trimmed = pathOrFileName.Trim();
        if (trimmed.EndsWith('.') || trimmed.EndsWith(' ')) return false;
        string ext = Path.GetExtension(trimmed);
        if (string.IsNullOrEmpty(ext)) return false;
        return kind switch
        {
            LibraryAssetKind.S2p => AllowedS2pExtensions.Contains(ext),
            LibraryAssetKind.DatasheetPdf => AllowedPdfExtensions.Contains(ext),
            LibraryAssetKind.MatchingFile => AllowedMatchingExtensions.Contains(ext),
            _ => false
        };
    }

    public static string AllowedExtensionsDisplay(this LibraryAssetKind kind) => kind switch
    {
        LibraryAssetKind.S2p => ".s2p/.s1p/.s3p/.s4p/.txt/.csv",
        LibraryAssetKind.DatasheetPdf => ".pdf",
        _ => ".s2p/.pdf/.png/.jpg/.txt/.csv/.md/.json"
    };
}

public sealed class LibraryAsset
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("component_id")]
    public string ComponentId { get; set; } = "";

    [JsonPropertyName("kind")]
    public LibraryAssetKind Kind { get; set; } = LibraryAssetKind.S2p;

    [JsonPropertyName("label")]
    public string Label { get; set; } = "";

    [JsonPropertyName("relative_path")]
    public string RelativePath { get; set; } = "";

    [JsonPropertyName("is_default")]
    public bool IsDefault { get; set; }

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = "";

    [JsonIgnore]
    public string FileName => string.IsNullOrWhiteSpace(RelativePath) ? "" : Path.GetFileName(RelativePath);
}

[Flags]
internal enum CsvProvidedFields
{
    None = 0,
    FreqRange = 1 << 0,
    Gain = 1 << 1,
    Nf = 1 << 2,
    Oip3 = 1 << 3,
    Oip2 = 1 << 4,
    Op1db = 1 << 5,
    VswrIn = 1 << 6,
    VswrOut = 1 << 7,
    Notes = 1 << 8,
    MatchingNotes = 1 << 9,
    MaxPin = 1 << 10,
    DcVoltage = 1 << 11,
    DcCurrent = 1 << 12,
    UnitCost = 1 << 13,
    All = ~0
}

public sealed class LibraryEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("vendor")]
    public string Vendor { get; set; } = "";

    [JsonPropertyName("freq_range")]
    public string FreqRange { get; set; } = "";

    [JsonPropertyName("freq_min_mhz")]
    public double? FreqMinMhz { get; set; }

    [JsonPropertyName("freq_max_mhz")]
    public double? FreqMaxMhz { get; set; }

    [JsonPropertyName("pack_name")]
    public string PackName { get; set; } = "内置标准库";

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = "";

    [JsonPropertyName("matching_notes")]
    public string MatchingNotes { get; set; } = "";

    [JsonPropertyName("stage")]
    public Stage Stage { get; set; } = new();

    [JsonPropertyName("assets")]
    public List<LibraryAsset> Assets { get; set; } = new();

    [JsonIgnore]
    internal CsvProvidedFields CsvFieldMask { get; set; } = CsvProvidedFields.All;

    private IEnumerable<LibraryAsset> ValidAssets =>
        Assets == null ? Enumerable.Empty<LibraryAsset>() : Assets.Where(a => a != null);

    [JsonIgnore]
    public LibraryAsset? DefaultS2pAsset =>
        ValidAssets.FirstOrDefault(a => a.Kind == LibraryAssetKind.S2p && a.IsDefault)
        ?? ValidAssets.FirstOrDefault(a => a.Kind == LibraryAssetKind.S2p);

    [JsonIgnore]
    public LibraryAsset? DatasheetAsset =>
        ValidAssets.FirstOrDefault(a => a.Kind == LibraryAssetKind.DatasheetPdf && a.IsDefault)
        ?? ValidAssets.FirstOrDefault(a => a.Kind == LibraryAssetKind.DatasheetPdf);

    [JsonIgnore]
    public LibraryAsset? MatchingFileAsset =>
        ValidAssets.FirstOrDefault(a => a.Kind == LibraryAssetKind.MatchingFile && a.IsDefault)
        ?? ValidAssets.FirstOrDefault(a => a.Kind == LibraryAssetKind.MatchingFile);

    [JsonIgnore]
    public int S2pCount => ValidAssets.Count(a => a.Kind == LibraryAssetKind.S2p);

    [JsonIgnore]
    public bool HasPdf => ValidAssets.Any(a => a.Kind == LibraryAssetKind.DatasheetPdf);

    [JsonIgnore]
    public bool HasMatching => !string.IsNullOrWhiteSpace(MatchingNotes) || ValidAssets.Any(a => a.Kind == LibraryAssetKind.MatchingFile);

    public void EnsureParsedFreqBounds()
    {
        var (lo, hi) = FreqRangeParser.ParseMhz(FreqRange);
        FreqMinMhz = lo;
        FreqMaxMhz = hi;
    }
}

public enum LibraryFreqFilter
{
    All = 0,
    LowAndIf,       // <= 3 GHz
    Broadband2To18, // covers >= 6 GHz and starts <= 6 GHz (or spans 2-18 GHz)
    MicrowaveHigh   // >= 6 GHz
}

public enum LibraryAssetFilter
{
    All = 0,
    HasS2p,
    HasPdf,
    HasMatching
}

public enum LibrarySortField
{
    Default = 0,
    PartNumber,
    Gain,
    Nf,
    Oip3
}

public sealed class LibraryQuery
{
    public string? Vendor { get; set; }
    public HashSet<StageKind>? Kinds { get; set; }
    public string? SearchText { get; set; }
    public LibraryFreqFilter FreqFilter { get; set; } = LibraryFreqFilter.All;
    public double? CoverFreqMhz { get; set; }
    public double? MinGainDb { get; set; }
    public double? MaxGainDb { get; set; }
    public double? MaxNfDb { get; set; }
    public double? MinOip3Dbm { get; set; }
    public LibraryAssetFilter AssetFilter { get; set; } = LibraryAssetFilter.All;
    public bool OnlyWithS2pScope { get; set; }
    public LibrarySortField SortField { get; set; } = LibrarySortField.Default;
    public bool SortDescending { get; set; }
    public int Limit { get; set; } = 1500;
}

public sealed class LibraryQueryResult
{
    public List<LibraryEntry> Items { get; init; } = new();
    public int TotalMatchingAllVendors { get; init; }
    public int TotalMatchingSelectedVendor { get; init; }
    public int TotalLibraryCount { get; init; }
    public List<(string Vendor, int Count)> VendorCounts { get; init; } = new();
}

public static partial class FreqRangeParser
{
    [GeneratedRegex(@"(?<![A-Za-z0-9.\-])(DC|\d+(?:\.\d+)?)\s*(Hz|kHz|MHz|GHz|k|M|G)?(?![A-Za-z])\s*[–—\-~～－]\s*(\d+(?:\.\d+)?)\s*(Hz|kHz|MHz|GHz|k|M|G)(?![A-Za-z])", RegexOptions.IgnoreCase)]
    private static partial Regex RangeRegex();

    [GeneratedRegex(@"^(?:<=|≤|<)\s*(\d+(?:\.\d+)?)\s*(Hz|kHz|MHz|GHz|k|M|G)(?![A-Za-z])", RegexOptions.IgnoreCase)]
    private static partial Regex UpperOnlyRegex();

    [GeneratedRegex(@"^(?:>=|≥|>)\s*(\d+(?:\.\d+)?)\s*(Hz|kHz|MHz|GHz|k|M|G)(?![A-Za-z])", RegexOptions.IgnoreCase)]
    private static partial Regex LowerOnlyRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)\s*(Hz|kHz|MHz|GHz|k|M|G)$", RegexOptions.IgnoreCase)]
    private static partial Regex SingleFreqRegex();

    public static (double? MinMhz, double? MaxMhz) ParseMhz(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, null);
        string s = text.Trim();

        var m = RangeRegex().Match(s);
        if (m.Success)
        {
            string endUnit = m.Groups[4].Value;
            string startUnit = string.IsNullOrEmpty(m.Groups[2].Value) ? endUnit : m.Groups[2].Value;
            double startMult = UnitToMhz(startUnit);
            double endMult = UnitToMhz(endUnit);

            double? lo = m.Groups[1].Value.Equals("DC", StringComparison.OrdinalIgnoreCase)
                ? 0.0
                : double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v1) && double.IsFinite(v1 * startMult)
                    ? v1 * startMult
                    : null;
            double? hi = double.TryParse(m.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v2) && double.IsFinite(v2 * endMult)
                ? v2 * endMult
                : null;
            if (lo.HasValue && hi.HasValue && lo.Value > hi.Value)
                return (hi, lo);
            return (lo, hi);
        }

        var mu = UpperOnlyRegex().Match(s);
        if (mu.Success && double.TryParse(mu.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double vMax))
        {
            double hi = vMax * UnitToMhz(mu.Groups[2].Value);
            if (double.IsFinite(hi)) return (0.0, hi);
        }

        var ml = LowerOnlyRegex().Match(s);
        if (ml.Success && double.TryParse(ml.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double vMin))
        {
            double lo = vMin * UnitToMhz(ml.Groups[2].Value);
            if (double.IsFinite(lo)) return (lo, null);
        }

        var ms = SingleFreqRegex().Match(s);
        if (ms.Success && double.TryParse(ms.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double vSingle))
        {
            double fMhz = vSingle * UnitToMhz(ms.Groups[2].Value);
            if (double.IsFinite(fMhz)) return (fMhz, fMhz);
        }

        return (null, null);
    }

    /// <summary>Parses a single engineering frequency input like "10G", "11.2 GHz", "400M", "700k", "500 Hz", "DC" (when allowZero), or plain number in defaultUnitIsGhz.</summary>
    public static bool TryParseSingleFreqMhz(string? text, out double mhz, bool defaultUnitIsGhz = false, bool allowZero = false)
    {
        mhz = 0.0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string s = text.Trim();
        if (allowZero && string.Equals(s, "DC", StringComparison.OrdinalIgnoreCase))
        {
            mhz = 0.0;
            return true;
        }
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double plain) && double.IsFinite(plain))
        {
            double scaled = defaultUnitIsGhz ? plain * 1000.0 : plain;
            if (double.IsFinite(scaled) && (allowZero ? scaled >= 0.0 : scaled > 0.0))
            {
                mhz = scaled;
                return true;
            }
            return false;
        }
        var m = SingleFreqRegex().Match(s);
        if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) && double.IsFinite(val))
        {
            double scaled = val * UnitToMhz(m.Groups[2].Value);
            if (double.IsFinite(scaled) && (allowZero ? scaled >= 0.0 : scaled > 0.0))
            {
                mhz = scaled;
                return true;
            }
        }
        return false;
    }

    private static double UnitToMhz(string unit) => unit.ToLowerInvariant() switch
    {
        "hz" => 1e-6,
        "khz" or "k" => 0.001,
        "ghz" or "g" => 1000.0,
        _ => 1.0
    };
}
