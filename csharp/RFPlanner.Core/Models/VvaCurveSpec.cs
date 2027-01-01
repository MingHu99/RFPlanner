using System.Globalization;
using System.Text.Json.Serialization;

namespace RFPlanner.Core.Models;

/// <summary>Single measured or datasheet control point on a VVA voltage-vs-attenuation curve.</summary>
public sealed class VvaCurvePoint
{
    [JsonPropertyName("voltage_v")]
    public double VoltageV { get; set; }

    [JsonPropertyName("atten_db")]
    public double AttenDb { get; set; }

    public VvaCurvePoint Clone() => new() { VoltageV = VoltageV, AttenDb = AttenDb };
}

/// <summary>
/// Continuous analog Voltage-Variable Attenuator (VVA) control characteristic (Vctrl -> Attenuation in dB).
/// Supports positive or negative control rails and either monotonic increasing or decreasing attenuation curves.
/// </summary>
public sealed class VvaCurveSpec
{
    [JsonPropertyName("points")]
    public List<VvaCurvePoint> Points { get; set; } = [];

    [JsonPropertyName("control_voltage_v")]
    public double ControlVoltageV { get; set; }

    public VvaCurveSpec Clone() => new()
    {
        ControlVoltageV = double.IsFinite(ControlVoltageV) ? ControlVoltageV : 0.0,
        Points = (Points ?? []).Where(p => p != null).Select(p => p.Clone()).ToList()
    };

    /// <summary>Returns finite points sorted by ascending control voltage with duplicate voltages collapsed.</summary>
    public List<VvaCurvePoint> NormalizedPoints()
    {
        var valid = new List<VvaCurvePoint>();
        if (Points != null)
        {
            foreach (var p in Points)
            {
                if (p == null || !double.IsFinite(p.VoltageV) || !double.IsFinite(p.AttenDb)) continue;
                valid.Add(new VvaCurvePoint
                {
                    VoltageV = Math.Clamp(p.VoltageV, -50.0, 50.0),
                    AttenDb = Math.Clamp(p.AttenDb, 0.0, 120.0)
                });
            }
        }
        if (valid.Count < 2)
            return DefaultPositive5V().Points;

        valid.Sort((a, b) => a.VoltageV.CompareTo(b.VoltageV));
        var dedup = new List<VvaCurvePoint>(valid.Count);
        foreach (var p in valid)
        {
            if (dedup.Count > 0 && Math.Abs(dedup[^1].VoltageV - p.VoltageV) < 1e-6)
                dedup[^1] = p;
            else
                dedup.Add(p);
        }
        return dedup.Count >= 2 ? dedup : DefaultPositive5V().Points;
    }

    /// <summary>Zero-allocation read-only view when Points are already clean, clamped &amp; strictly ascending.</summary>
    private IReadOnlyList<VvaCurvePoint> GetPointsFast()
    {
        if (Points != null && Points.Count >= 2)
        {
            bool clean = true;
            double prevV = double.NegativeInfinity;
            for (int i = 0; i < Points.Count; i++)
            {
                var p = Points[i];
                if (p == null || !double.IsFinite(p.VoltageV) || !double.IsFinite(p.AttenDb)
                    || p.VoltageV < -50.0 || p.VoltageV > 50.0
                    || p.AttenDb < 0.0 || p.AttenDb > 120.0
                    || p.VoltageV <= prevV + 1e-6)
                {
                    clean = false;
                    break;
                }
                prevV = p.VoltageV;
            }
            if (clean) return Points;
        }
        return NormalizedPoints();
    }

    public (double MinV, double MaxV, double MinAttenDb, double MaxAttenDb) Bounds()
    {
        var pts = GetPointsFast();
        double minV = pts[0].VoltageV;
        double maxV = pts[^1].VoltageV;
        double minA = pts[0].AttenDb, maxA = pts[0].AttenDb;
        for (int i = 1; i < pts.Count; i++)
        {
            double a = pts[i].AttenDb;
            if (a < minA) minA = a;
            if (a > maxA) maxA = a;
        }
        return (minV, maxV, minA, maxA);
    }

    /// <summary>Returns true if attenuation is monotonically non-decreasing or non-increasing with voltage.</summary>
    public bool IsMonotonic()
    {
        var pts = GetPointsFast();
        bool nonDec = true, nonInc = true;
        for (int i = 1; i < pts.Count; i++)
        {
            double da = pts[i].AttenDb - pts[i - 1].AttenDb;
            if (da < -1e-6) nonDec = false;
            if (da > 1e-6) nonInc = false;
        }
        return nonDec || nonInc;
    }

    /// <summary>Piecewise-linear attenuation (dB) at the given control voltage, clamped at curve endpoints.</summary>
    public double EvaluateAttenDb(double voltageV)
    {
        var pts = GetPointsFast();
        if (!double.IsFinite(voltageV)) return pts[0].AttenDb;
        if (voltageV <= pts[0].VoltageV) return pts[0].AttenDb;
        if (voltageV >= pts[^1].VoltageV) return pts[^1].AttenDb;

        for (int i = 0; i < pts.Count - 1; i++)
        {
            var a = pts[i];
            var b = pts[i + 1];
            if (voltageV >= a.VoltageV && voltageV <= b.VoltageV)
            {
                double dv = b.VoltageV - a.VoltageV;
                double t = dv > 1e-12 ? (voltageV - a.VoltageV) / dv : 0.0;
                return a.AttenDb + t * (b.AttenDb - a.AttenDb);
            }
        }
        return pts[^1].AttenDb;
    }

    /// <summary>
    /// Solves the control voltage corresponding to the requested attenuation (dB).
    /// Also reports whether the attenuation lies within the curve's achievable [MinAttenDb, MaxAttenDb] range.
    /// </summary>
    public (double VoltageV, bool InRange) SolveVoltageWithRangeCheck(double attenDb)
    {
        var pts = GetPointsFast();
        if (!double.IsFinite(attenDb)) return (pts[0].VoltageV, false);
        double target = Math.Max(attenDb, 0.0);

        for (int i = 0; i < pts.Count - 1; i++)
        {
            var a = pts[i];
            var b = pts[i + 1];
            double lo = Math.Min(a.AttenDb, b.AttenDb);
            double hi = Math.Max(a.AttenDb, b.AttenDb);
            if (target >= lo - 1e-6 && target <= hi + 1e-6)
            {
                double da = b.AttenDb - a.AttenDb;
                if (Math.Abs(da) < 1e-9)
                    return (0.5 * (a.VoltageV + b.VoltageV), true);
                double t = Math.Clamp((target - a.AttenDb) / da, 0.0, 1.0);
                return (a.VoltageV + t * (b.VoltageV - a.VoltageV), true);
            }
        }

        // Outside curve bounds: snap to the nearest attenuation endpoint and flag InRange = false
        var best = pts[0];
        double bestDist = Math.Abs(best.AttenDb - target);
        for (int i = 1; i < pts.Count; i++)
        {
            double d = Math.Abs(pts[i].AttenDb - target);
            if (d < bestDist)
            {
                bestDist = d;
                best = pts[i];
            }
        }
        return (best.VoltageV, bestDist <= 1e-4);
    }

    public double SolveVoltageForAttenDb(double attenDb) => SolveVoltageWithRangeCheck(attenDb).VoltageV;

    public string FormatPointsText()
    {
        var pts = NormalizedPoints();
        return string.Join(Environment.NewLine, pts.Select(p =>
            $"{p.VoltageV.ToString("0.###", CultureInfo.InvariantCulture)}, {p.AttenDb.ToString("0.##", CultureInfo.InvariantCulture)}"));
    }

    /// <summary>
    /// Parses user-edited VVA curve points from multiline ("V, dB" / "V\tdB" / "V dB") or compact ("0:2, 1:4.5") text.
    /// </summary>
    public static bool TryParsePointsText(string? text, out List<VvaCurvePoint> points, out string errorZh, out string errorEn)
    {
        points = [];
        errorZh = "";
        errorEn = "";
        if (string.IsNullOrWhiteSpace(text))
        {
            errorZh = "压控曲线至少需要 2 个 (电压, 衰减) 数据点";
            errorEn = "VVA curve requires at least 2 (Voltage, Atten) points";
            return false;
        }

        // Support either newline-separated rows ("0, 1.8") or semicolon/colon compact syntax ("0:1.8; 1:4.2")
        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        string[] records = normalized.Contains('\n') || normalized.Contains(';')
            ? normalized.Split(['\n', ';'], StringSplitOptions.RemoveEmptyEntries)
            : normalized.Contains(':')
                ? normalized.Split([','], StringSplitOptions.RemoveEmptyEntries)
                : [normalized];

        foreach (string rawRec in records)
        {
            string line = rawRec.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#') || line.StartsWith("//")) continue;
            // Strip optional units like "0 V, 2.0 dB" before tokenizing so spaces before units parse cleanly
            string cleaned = System.Text.RegularExpressions.Regex.Replace(line, @"(?<=\d)\s*(?:dB|V)\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string[] parts = cleaned.Split([',', ':', '\t', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2
                || !double.TryParse(parts[0].Trim().TrimEnd('V', 'v'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                || !double.TryParse(parts[1].Trim().Replace("dB", "", StringComparison.OrdinalIgnoreCase), NumberStyles.Float, CultureInfo.InvariantCulture, out double a)
                || !double.IsFinite(v) || !double.IsFinite(a))
            {
                errorZh = $"曲线点格式无效：「{line}」（请用 电压, 衰减 例如 1.5, 8.2）";
                errorEn = $"Invalid curve point \"{line}\" (use Voltage, Atten e.g. 1.5, 8.2)";
                return false;
            }
            if (v < -50.0 || v > 50.0)
            {
                errorZh = $"控制电压 {v:0.##} V 超出允许范围 (-50 ~ +50 V)";
                errorEn = $"Control voltage {v:0.##} V out of range (-50 to +50 V)";
                return false;
            }
            if (a < 0.0 || a > 120.0)
            {
                errorZh = $"衰减量 {a:0.##} dB 须在 0 ~ 120 dB 之间";
                errorEn = $"Attenuation {a:0.##} dB must be within 0–120 dB";
                return false;
            }
            points.Add(new VvaCurvePoint { VoltageV = v, AttenDb = a });
        }

        points.Sort((x, y) => x.VoltageV.CompareTo(y.VoltageV));
        var dedup = new List<VvaCurvePoint>(points.Count);
        foreach (var p in points)
        {
            if (dedup.Count > 0 && Math.Abs(dedup[^1].VoltageV - p.VoltageV) < 1e-6)
            {
                errorZh = $"存在重复的控制电压点：{p.VoltageV:0.###} V";
                errorEn = $"Duplicate control voltage point: {p.VoltageV:0.###} V";
                return false;
            }
            dedup.Add(p);
        }
        points = dedup;
        if (points.Count < 2)
        {
            errorZh = "压控曲线至少需要 2 个不同控制电压点";
            errorEn = "VVA curve requires at least 2 distinct control voltages";
            return false;
        }
        return true;
    }

    public static VvaCurveSpec DefaultPositive5V() => new()
    {
        ControlVoltageV = 1.5,
        Points =
        [
            new() { VoltageV = 0.0, AttenDb = 2.0 },
            new() { VoltageV = 1.0, AttenDb = 4.0 },
            new() { VoltageV = 2.0, AttenDb = 8.5 },
            new() { VoltageV = 3.0, AttenDb = 16.5 },
            new() { VoltageV = 4.0, AttenDb = 25.5 },
            new() { VoltageV = 5.0, AttenDb = 32.0 }
        ]
    };

    public static VvaCurveSpec Hmc346Negative3V() => new()
    {
        ControlVoltageV = -1.125,
        Points =
        [
            new() { VoltageV = -3.0, AttenDb = 31.0 },
            new() { VoltageV = -2.5, AttenDb = 27.0 },
            new() { VoltageV = -2.0, AttenDb = 19.5 },
            new() { VoltageV = -1.5, AttenDb = 10.5 },
            new() { VoltageV = -1.0, AttenDb = 4.5 },
            new() { VoltageV = -0.5, AttenDb = 2.4 },
            new() { VoltageV = 0.0, AttenDb = 1.8 }
        ]
    };

    public static VvaCurveSpec Hmc712Negative5V() => new()
    {
        ControlVoltageV = -1.48,
        Points =
        [
            new() { VoltageV = -5.0, AttenDb = 30.0 },
            new() { VoltageV = -4.0, AttenDb = 25.5 },
            new() { VoltageV = -3.0, AttenDb = 18.5 },
            new() { VoltageV = -2.0, AttenDb = 11.0 },
            new() { VoltageV = -1.0, AttenDb = 5.2 },
            new() { VoltageV = 0.0, AttenDb = 2.8 }
        ]
    };

    public static VvaCurveSpec LinearDbPerVolt() => new()
    {
        ControlVoltageV = 1.0,
        Points =
        [
            new() { VoltageV = 0.0, AttenDb = 2.0 },
            new() { VoltageV = 1.0, AttenDb = 8.0 },
            new() { VoltageV = 2.0, AttenDb = 14.0 },
            new() { VoltageV = 3.0, AttenDb = 20.0 },
            new() { VoltageV = 4.0, AttenDb = 26.0 },
            new() { VoltageV = 5.0, AttenDb = 32.0 }
        ]
    };
}
