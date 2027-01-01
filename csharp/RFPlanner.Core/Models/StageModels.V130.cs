using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Models;

/// <summary>
/// Data maturity / provenance tier for a single RF stage so engineering reviews can immediately
/// audit how much of a cascade is backed by measured S2P, vendor datasheets, estimates, or placeholders.
/// </summary>
public enum StageDataProvenance
{
    MeasuredS2p = 0,
    Datasheet = 1,
    Estimated = 2,
    Placeholder = 3
}

public static class StageDataProvenanceExtensions
{
    public static string DisplayName(this StageDataProvenance p) => p switch
    {
        StageDataProvenance.MeasuredS2p => Pick("实测 S2P", "Measured S2P"),
        StageDataProvenance.Datasheet => Pick("器件手册", "Datasheet"),
        StageDataProvenance.Estimated => Pick("工程估算", "Estimated"),
        StageDataProvenance.Placeholder => Pick("占位假设", "Placeholder"),
        _ => Pick("工程估算", "Estimated")
    };

    public static string ShortBadge(this StageDataProvenance p) => p switch
    {
        StageDataProvenance.MeasuredS2p => "S2P",
        StageDataProvenance.Datasheet => Pick("手册", "DS"),
        StageDataProvenance.Estimated => Pick("估算", "EST"),
        StageDataProvenance.Placeholder => Pick("占位", "TBD"),
        _ => Pick("估算", "EST")
    };
}

/// <summary>
/// Optional first-order temperature drift coefficients relative to <see cref="RefTempC"/> (default 25 °C).
/// Automatically applied by <see cref="Engines.CascadeEngine"/> across high/low temperature states and
/// multi-corner verification sweeps without overriding explicit per-state deltas.
/// </summary>
public sealed class StageTempDriftSpec
{
    [JsonPropertyName("ref_temp_c")]
    public double RefTempC { get; set; } = 25.0;

    [JsonPropertyName("gain_db_per_c")]
    public double GainDbPerC { get; set; }

    [JsonPropertyName("nf_db_per_c")]
    public double NfDbPerC { get; set; }

    [JsonPropertyName("oip3_db_per_c")]
    public double Oip3DbPerC { get; set; }

    [JsonPropertyName("op1db_db_per_c")]
    public double Op1dbDbPerC { get; set; }

    public bool HasAnyDrift =>
        Math.Abs(GainDbPerC) > 1e-9 || Math.Abs(NfDbPerC) > 1e-9
        || Math.Abs(Oip3DbPerC) > 1e-9 || Math.Abs(Op1dbDbPerC) > 1e-9;

    public (double dGain, double dNf, double dOip3, double dOp1db) EvaluateDelta(double tempK)
    {
        if (!HasAnyDrift || !double.IsFinite(tempK)) return (0.0, 0.0, 0.0, 0.0);
        double refC = double.IsFinite(RefTempC) ? Math.Clamp(RefTempC, -100.0, 150.0) : 25.0;
        double dT = (tempK - 273.15) - refC;
        return (
            Math.Clamp(GainDbPerC * dT, -20.0, 20.0),
            Math.Clamp(NfDbPerC * dT, -10.0, 15.0),
            Math.Clamp(Oip3DbPerC * dT, -15.0, 15.0),
            Math.Clamp(Op1dbDbPerC * dT, -15.0, 15.0));
    }

    public StageTempDriftSpec Clone() => new()
    {
        RefTempC = double.IsFinite(RefTempC) ? RefTempC : 25.0,
        GainDbPerC = double.IsFinite(GainDbPerC) ? GainDbPerC : 0.0,
        NfDbPerC = double.IsFinite(NfDbPerC) ? NfDbPerC : 0.0,
        Oip3DbPerC = double.IsFinite(Oip3DbPerC) ? Oip3DbPerC : 0.0,
        Op1dbDbPerC = double.IsFinite(Op1dbDbPerC) ? Op1dbDbPerC : 0.0
    };

    public static StageTempDriftSpec LnaTypical() => new()
    {
        RefTempC = 25.0, GainDbPerC = -0.015, NfDbPerC = 0.008, Oip3DbPerC = -0.010, Op1dbDbPerC = -0.008
    };

    public static StageTempDriftSpec PaTypical() => new()
    {
        RefTempC = 25.0, GainDbPerC = -0.025, NfDbPerC = 0.012, Oip3DbPerC = -0.018, Op1dbDbPerC = -0.015
    };

    public static StageTempDriftSpec MixerTypical() => new()
    {
        RefTempC = 25.0, GainDbPerC = -0.006, NfDbPerC = 0.006, Oip3DbPerC = -0.008, Op1dbDbPerC = -0.006
    };

    public static StageTempDriftSpec PassiveTypical() => new()
    {
        RefTempC = 25.0, GainDbPerC = -0.002, NfDbPerC = 0.0, Oip3DbPerC = 0.0, Op1dbDbPerC = 0.0
    };
}

/// <summary>
/// Datasheet frequency-indexed parametric row (used when measured Touchstone .s2p is unavailable).
/// </summary>
public sealed class StageFreqParamPoint
{
    [JsonPropertyName("freq_mhz")]
    public double FreqMhz { get; set; }

    [JsonPropertyName("gain_db")]
    public double GainDb { get; set; }

    [JsonPropertyName("nf_db")]
    public double NfDb { get; set; }

    [JsonPropertyName("oip3_dbm")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Oip3Dbm { get; set; }

    [JsonPropertyName("op1db_dbm")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Op1dbDbm { get; set; }

    public StageFreqParamPoint Clone() => new()
    {
        FreqMhz = double.IsFinite(FreqMhz) ? FreqMhz : 0.0,
        GainDb = double.IsFinite(GainDb) ? GainDb : 0.0,
        NfDb = double.IsFinite(NfDb) ? NfDb : 0.0,
        Oip3Dbm = Oip3Dbm is double o3 && double.IsFinite(o3) ? o3 : null,
        Op1dbDbm = Op1dbDbm is double p1 && double.IsFinite(p1) ? p1 : null
    };
}

public sealed partial class Stage
{
    private static readonly Regex DbUnitStripRx = new(@"\s*(?:dBm|dB)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FreqColRx = new(@"^\s*([+-]?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)\s*(GHz|MHz|kHz|Hz)?\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Explicit user-selected data provenance tier; null auto-infers from S2P / part metadata.</summary>
    [JsonPropertyName("data_provenance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StageDataProvenance? DataProvenance { get; set; }

    /// <summary>Optional linear temperature drift coefficients (dB / °C) relative to RefTempC.</summary>
    [JsonPropertyName("temp_drift")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StageTempDriftSpec? TempDrift { get; set; }

    /// <summary>Optional datasheet multi-frequency table (Freq MHz -> Gain, NF, OIP3, OP1dB) when S2P is absent.</summary>
    [JsonPropertyName("freq_param_table")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<StageFreqParamPoint>? FreqParamTable { get; set; }

    public StageDataProvenance EffectiveProvenance(bool hasLoadedS2p)
    {
        if (DataProvenance.HasValue && Enum.IsDefined(DataProvenance.Value))
            return DataProvenance.Value;
        if (hasLoadedS2p) return StageDataProvenance.MeasuredS2p;
        bool hasRealPart = !string.IsNullOrWhiteSpace(PartNumber)
            && !PartNumber.StartsWith("RF-PART", StringComparison.OrdinalIgnoreCase)
            && !PartNumber.Contains("CUSTOM", StringComparison.OrdinalIgnoreCase)
            && !PartNumber.StartsWith("AMP-2-18G", StringComparison.OrdinalIgnoreCase)
            && !PartNumber.StartsWith("MIX-2-18G", StringComparison.OrdinalIgnoreCase)
            && !PartNumber.StartsWith("DSA-6BIT", StringComparison.OrdinalIgnoreCase);
        return hasRealPart ? StageDataProvenance.Datasheet : StageDataProvenance.Estimated;
    }

    public bool TrySampleFreqParamTable(
        double freqMhz,
        out double gainDb,
        out double nfDb,
        out double? oip3Dbm,
        out double? op1dbDbm)
    {
        gainDb = GainDb;
        nfDb = NfDb;
        oip3Dbm = Oip3Dbm;
        op1dbDbm = Op1dbDbm;
        if (FreqParamTable == null || FreqParamTable.Count == 0 || !double.IsFinite(freqMhz) || freqMhz <= 0.0)
            return false;

        // Zero-allocation fast path when FreqParamTable is already clean & ascending (the common case after load/edit)
        IReadOnlyList<StageFreqParamPoint> sorted = FreqParamTable;
        bool alreadySorted = true;
        double prevFreq = double.NegativeInfinity;
        for (int i = 0; i < FreqParamTable.Count; i++)
        {
            var pt = FreqParamTable[i];
            if (pt == null || !double.IsFinite(pt.FreqMhz) || pt.FreqMhz <= 0.0
                || !double.IsFinite(pt.GainDb) || !double.IsFinite(pt.NfDb)
                || pt.FreqMhz < prevFreq)
            {
                alreadySorted = false;
                break;
            }
            prevFreq = pt.FreqMhz;
        }
        if (!alreadySorted)
        {
            var tmp = new List<StageFreqParamPoint>(FreqParamTable.Count);
            for (int i = 0; i < FreqParamTable.Count; i++)
            {
                var pt = FreqParamTable[i];
                if (pt != null && double.IsFinite(pt.FreqMhz) && pt.FreqMhz > 0.0 && double.IsFinite(pt.GainDb) && double.IsFinite(pt.NfDb))
                    tmp.Add(pt);
            }
            if (tmp.Count == 0) return false;
            tmp.Sort((a, b) => a.FreqMhz.CompareTo(b.FreqMhz));
            sorted = tmp;
        }

        if (sorted.Count == 1 || freqMhz <= sorted[0].FreqMhz)
        {
            var p = sorted[0];
            gainDb = p.GainDb;
            nfDb = p.NfDb;
            oip3Dbm = p.Oip3Dbm ?? Oip3Dbm;
            op1dbDbm = p.Op1dbDbm ?? Op1dbDbm;
            return true;
        }
        var last = sorted[^1];
        if (freqMhz >= last.FreqMhz)
        {
            gainDb = last.GainDb;
            nfDb = last.NfDb;
            oip3Dbm = last.Oip3Dbm ?? Oip3Dbm;
            op1dbDbm = last.Op1dbDbm ?? Op1dbDbm;
            return true;
        }

        // Binary search bracketing interval [lo, lo + 1]
        int lo = 0, hi = sorted.Count - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (sorted[mid].FreqMhz <= freqMhz) lo = mid;
            else hi = mid;
        }
        {
            var a = sorted[lo];
            var b = sorted[lo + 1];
            double span = b.FreqMhz - a.FreqMhz;
            double t = span > 1e-12 ? (freqMhz - a.FreqMhz) / span : 0.0;
            gainDb = a.GainDb + (b.GainDb - a.GainDb) * t;
            nfDb = a.NfDb + (b.NfDb - a.NfDb) * t;
            oip3Dbm = (a.Oip3Dbm.HasValue && b.Oip3Dbm.HasValue)
                ? a.Oip3Dbm.Value + (b.Oip3Dbm.Value - a.Oip3Dbm.Value) * t
                : (a.Oip3Dbm ?? b.Oip3Dbm ?? Oip3Dbm);
            op1dbDbm = (a.Op1dbDbm.HasValue && b.Op1dbDbm.HasValue)
                ? a.Op1dbDbm.Value + (b.Op1dbDbm.Value - a.Op1dbDbm.Value) * t
                : (a.Op1dbDbm ?? b.Op1dbDbm ?? Op1dbDbm);
            return true;
        }
    }

    public static string FormatFreqParamTable(IEnumerable<StageFreqParamPoint>? points)
    {
        if (points == null) return "";
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        foreach (var p in points.Where(x => x != null && double.IsFinite(x.FreqMhz)).OrderBy(x => x.FreqMhz))
        {
            sb.AppendFormat(inv, "{0:0.###}, {1:0.##}, {2:0.##}", p.FreqMhz, p.GainDb, p.NfDb);
            if (p.Oip3Dbm.HasValue || p.Op1dbDbm.HasValue)
            {
                sb.Append(", ");
                if (p.Oip3Dbm.HasValue) sb.Append(p.Oip3Dbm.Value.ToString("0.##", inv));
                if (p.Op1dbDbm.HasValue)
                    sb.Append(", ").Append(p.Op1dbDbm.Value.ToString("0.##", inv));
            }
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    public static bool TryParseFreqParamTable(string? text, out List<StageFreqParamPoint> points, out string? error)
    {
        points = new List<StageFreqParamPoint>();
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return true;

        var inv = CultureInfo.InvariantCulture;
        string[] lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        int lineNum = 0;
        foreach (string rawLine in lines)
        {
            lineNum++;
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#') || line.StartsWith("//")) continue;
            string[] cols = line.Split([',', ';', '\t'], StringSplitOptions.None)
                .Select(c => c.Trim()).ToArray();
            if (cols.Length < 3)
            {
                // Support whitespace-delimited paste while preserving attached/space-separated units (e.g. "2 GHz 18 dB 1.5 dB")
                var tokens = line.Split([' '], StringSplitOptions.RemoveEmptyEntries);
                var merged = new List<string>(5);
                for (int t = 0; t < tokens.Length; t++)
                {
                    string tok = tokens[t];
                    if (merged.Count > 0 && (tok.Equals("GHz", StringComparison.OrdinalIgnoreCase)
                        || tok.Equals("MHz", StringComparison.OrdinalIgnoreCase)
                        || tok.Equals("kHz", StringComparison.OrdinalIgnoreCase)
                        || tok.Equals("Hz", StringComparison.OrdinalIgnoreCase)
                        || tok.Equals("dBm", StringComparison.OrdinalIgnoreCase)
                        || tok.Equals("dB", StringComparison.OrdinalIgnoreCase)))
                    {
                        merged[^1] = $"{merged[^1]} {tok}";
                    }
                    else
                    {
                        merged.Add(tok);
                    }
                }
                cols = merged.ToArray();
            }
            if (cols.Length < 3)
            {
                error = Pick(
                    $"第 {lineNum} 行格式错误：至少需要「频率(MHz/GHz), 增益(dB), NF(dB)」三列",
                    $"Line {lineNum}: at least 3 columns required (Freq MHz/GHz, Gain dB, NF dB)");
                return false;
            }
            var fm = FreqColRx.Match(cols[0]);
            if (!fm.Success || !double.TryParse(fm.Groups[1].Value, NumberStyles.Float, inv, out double rawFreq) || !double.IsFinite(rawFreq) || rawFreq <= 0.0)
            {
                error = Pick($"第 {lineNum} 行频率无效（支持 MHz / GHz / kHz / Hz，须 > 0）", $"Line {lineNum}: invalid frequency (supports MHz / GHz / kHz / Hz, must be > 0)");
                return false;
            }
            double freqScale = fm.Groups[2].Value.ToLowerInvariant() switch
            {
                "ghz" => 1000.0,
                "khz" => 0.001,
                "hz" => 1e-6,
                _ => 1.0
            };
            double f = rawFreq * freqScale;

            string gStr = DbUnitStripRx.Replace(cols[1], "").Trim();
            string nfStr = DbUnitStripRx.Replace(cols[2], "").Trim();
            if (!double.TryParse(gStr, NumberStyles.Float, inv, out double g) || !double.IsFinite(g)
                || !double.TryParse(nfStr, NumberStyles.Float, inv, out double nf) || !double.IsFinite(nf) || nf < 0.0)
            {
                error = Pick($"第 {lineNum} 行包含无效数值（频率须 > 0，NF 须 ≥ 0）", $"Line {lineNum} has invalid numbers (Freq > 0, NF >= 0)");
                return false;
            }
            double? oip3 = null, op1db = null;
            if (cols.Length >= 4 && !string.IsNullOrWhiteSpace(cols[3]))
            {
                string o3Str = DbUnitStripRx.Replace(cols[3], "").Trim();
                if (!double.TryParse(o3Str, NumberStyles.Float, inv, out double o3) || !double.IsFinite(o3))
                {
                    error = Pick($"第 {lineNum} 行 OIP3 数值无效", $"Line {lineNum}: invalid OIP3 value");
                    return false;
                }
                oip3 = o3;
            }
            if (cols.Length >= 5 && !string.IsNullOrWhiteSpace(cols[4]))
            {
                string p1Str = DbUnitStripRx.Replace(cols[4], "").Trim();
                if (!double.TryParse(p1Str, NumberStyles.Float, inv, out double p1) || !double.IsFinite(p1))
                {
                    error = Pick($"第 {lineNum} 行 OP1dB 数值无效", $"Line {lineNum}: invalid OP1dB value");
                    return false;
                }
                op1db = p1;
            }
            points.Add(new StageFreqParamPoint
            {
                FreqMhz = f,
                GainDb = g,
                NfDb = nf,
                Oip3Dbm = oip3,
                Op1dbDbm = op1db
            });
        }
        points = points.OrderBy(p => p.FreqMhz).ToList();
        return true;
    }

    private void CopyV130FieldsTo(Stage target)
    {
        target.DataProvenance = DataProvenance;
        target.TempDrift = TempDrift?.Clone();
        target.FreqParamTable = FreqParamTable?.Where(p => p != null).Select(p => p.Clone()).ToList();
    }
}
