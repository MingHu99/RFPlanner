using System.Text.Json.Serialization;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Models;

public sealed class FilterStopbandSpec
{
    [JsonPropertyName("freq_start_mhz")]
    public double FreqStartMhz { get; set; }

    [JsonPropertyName("freq_stop_mhz")]
    public double FreqStopMhz { get; set; }

    [JsonPropertyName("rejection_db")]
    public double RejectionDb { get; set; } = 50.0;

    public FilterStopbandSpec Clone() => new()
    {
        FreqStartMhz = FreqStartMhz,
        FreqStopMhz = FreqStopMhz,
        RejectionDb = RejectionDb
    };
}

public sealed class FilterBankChannel
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..6];

    [JsonPropertyName("name")]
    public string Name { get; set; } = "CH1";

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("is_thru")]
    public bool IsThru { get; set; }

    [JsonPropertyName("filter_type")]
    public FilterType FilterType { get; set; } = FilterType.BandPass;

    [JsonPropertyName("freq_start_mhz")]
    public double FreqStartMhz { get; set; } = 2000.0;

    [JsonPropertyName("freq_stop_mhz")]
    public double FreqStopMhz { get; set; } = 4000.0;

    [JsonPropertyName("insertion_loss_db")]
    public double InsertionLossDb { get; set; } = 4.0;

    [JsonPropertyName("rejection_db")]
    public double RejectionDb { get; set; } = 50.0;

    [JsonPropertyName("passband_ripple_db")]
    public double PassbandRippleDb { get; set; }

    [JsonPropertyName("band_edge_loss_db")]
    public double BandEdgeLossDb { get; set; }

    [JsonPropertyName("filter_order")]
    public int FilterOrder { get; set; } = 5;

    [JsonPropertyName("bsf_pass_low_mhz")]
    public double? BsfPassLowMhz { get; set; }

    [JsonPropertyName("bsf_pass_high_mhz")]
    public double? BsfPassHighMhz { get; set; }

    [JsonPropertyName("stopband_bands")]
    public List<FilterStopbandSpec> StopbandBands { get; set; } = new();

    [JsonPropertyName("vswr_in")]
    public double VswrIn { get; set; } = 1.6;

    [JsonPropertyName("vswr_out")]
    public double VswrOut { get; set; } = 1.6;

    public bool CoversFrequency(double freqMhz)
    {
        if (IsThru) return true;
        if (TryGetStopbandSpecRejectionAt(freqMhz) is > 0.0) return false;
        double f1 = Math.Min(FreqStartMhz, FreqStopMhz);
        double f2 = Math.Max(FreqStartMhz, FreqStopMhz);
        return FilterType switch
        {
            FilterType.LowPass => FreqStopMhz <= 0 || freqMhz <= FreqStopMhz,
            FilterType.HighPass => FreqStartMhz <= 0 || freqMhz >= FreqStartMhz,
            FilterType.BandStop => f2 <= f1 || freqMhz < f1 || freqMhz > f2,
            _ => f2 <= 0 || (freqMhz >= f1 && freqMhz <= f2)
        };
    }

    public double? TryGetStopbandSpecRejectionAt(double freqMhz)
    {
        if (StopbandBands == null || StopbandBands.Count == 0) return null;
        double? best = null;
        foreach (var b in StopbandBands)
        {
            double lo = Math.Min(b.FreqStartMhz, b.FreqStopMhz);
            double hi = Math.Max(b.FreqStartMhz, b.FreqStopMhz);
            if (hi <= lo) continue;
            if (freqMhz >= lo && freqMhz <= hi)
            {
                double rej = Math.Max(b.RejectionDb, 0.0);
                best = best.HasValue ? Math.Max(best.Value, rej) : rej;
            }
        }
        return best;
    }

    public string FreqRangeShort()
    {
        if (IsThru) return Pick("直通", "Thru");
        static string F(double mhz) => mhz >= 1000.0 ? $"{mhz / 1000.0:0.##}G" : $"{mhz:0.#}M";
        return FilterType switch
        {
            FilterType.LowPass => $"≤{F(FreqStopMhz)}",
            FilterType.HighPass => $"≥{F(FreqStartMhz)}",
            FilterType.BandStop => $"{Pick("陷", "Notch ")}{F(FreqStartMhz)}-{F(FreqStopMhz)}",
            _ => $"{F(FreqStartMhz)}-{F(FreqStopMhz)}"
        };
    }

    public string TypeShortLabel() => IsThru ? "THRU" : FilterType.ShortLabel();

    public FilterBankChannel Clone() => new()
    {
        Id = Id,
        Name = Name,
        Enabled = Enabled,
        IsThru = IsThru,
        FilterType = FilterType,
        FreqStartMhz = FreqStartMhz,
        FreqStopMhz = FreqStopMhz,
        InsertionLossDb = InsertionLossDb,
        RejectionDb = RejectionDb,
        PassbandRippleDb = PassbandRippleDb,
        BandEdgeLossDb = BandEdgeLossDb,
        FilterOrder = FilterOrder,
        BsfPassLowMhz = BsfPassLowMhz,
        BsfPassHighMhz = BsfPassHighMhz,
        StopbandBands = StopbandBands?.Where(b => b != null).Select(b => b.Clone()).ToList() ?? new List<FilterStopbandSpec>(),
        VswrIn = VswrIn,
        VswrOut = VswrOut
    };
}
