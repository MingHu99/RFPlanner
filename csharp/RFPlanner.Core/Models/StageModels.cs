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

public sealed class FilterBankSpec
{
    [JsonPropertyName("channels")]
    public List<FilterBankChannel> Channels { get; set; } = new();

    [JsonPropertyName("active_channel")]
    public int ActiveChannel { get; set; } = 2;

    [JsonPropertyName("auto_select_by_freq")]
    public bool AutoSelectByFreq { get; set; }

    [JsonPropertyName("apply_out_of_band_rejection")]
    public bool ApplyOutOfBandRejection { get; set; }

    [JsonPropertyName("isolation_db")]
    public double IsolationDb { get; set; } = 60.0;

    /// <summary>Unified passive isolation gain (dB &lt;= 0) when all filter-bank channels are disabled, shared by CascadeEngine and SParamEngine.</summary>
    public double ComputeAllDisabledGainDb(double stateGainDelta = 0.0) =>
        -Math.Max(Math.Abs(IsolationDb), 0.0) + Math.Min(stateGainDelta, 0.0);

    public FilterBankSpec Clone() => new()
    {
        Channels = Channels?.Where(c => c != null).Select(c => c.Clone()).ToList() ?? new List<FilterBankChannel>(),
        ActiveChannel = ActiveChannel,
        AutoSelectByFreq = AutoSelectByFreq,
        ApplyOutOfBandRejection = ApplyOutOfBandRejection,
        IsolationDb = IsolationDb
    };

    public (int Index, FilterBankChannel? Channel, bool OutOfBand, bool AllDisabled) Resolve(double freqMhz, int? stateOverrideChannel = null)
    {
        if (Channels.Count == 0 || !Channels.Any(c => c.Enabled))
            return (-1, null, true, true);

        if (stateOverrideChannel is int ov && ov >= 0 && ov < Channels.Count && Channels[ov].Enabled)
        {
            var ovCh = Channels[ov];
            return (ov, ovCh, !ovCh.CoversFrequency(freqMhz), false);
        }

        if (AutoSelectByFreq)
        {
            for (int i = 0; i < Channels.Count; i++)
            {
                if (Channels[i].Enabled && !Channels[i].IsThru && Channels[i].CoversFrequency(freqMhz))
                    return (i, Channels[i], false, false);
            }
            for (int i = 0; i < Channels.Count; i++)
            {
                if (Channels[i].Enabled && Channels[i].IsThru)
                    return (i, Channels[i], false, false);
            }
            // Out-of-band AutoSelect fallback: stay on the nearest enabled band-edge channel instead of snapping to a distant ActiveChannel (prevents 50+ dB cliffs).
            int nearestIdx = -1;
            double nearestDist = double.PositiveInfinity;
            for (int i = 0; i < Channels.Count; i++)
            {
                var ch = Channels[i];
                if (!ch.Enabled || ch.IsThru) continue;
                double lo = Math.Min(ch.FreqStartMhz, ch.FreqStopMhz);
                double hi = Math.Max(ch.FreqStartMhz, ch.FreqStopMhz);
                double dist = ch.FilterType switch
                {
                    FilterType.LowPass => Math.Max(freqMhz - ch.FreqStopMhz, 0.0),
                    FilterType.HighPass => Math.Max(ch.FreqStartMhz - freqMhz, 0.0),
                    FilterType.BandStop => Math.Min(Math.Abs(freqMhz - lo), Math.Abs(freqMhz - hi)),
                    _ => freqMhz < lo ? lo - freqMhz : (freqMhz > hi ? freqMhz - hi : 0.0)
                };
                if (dist < nearestDist)
                {
                    nearestDist = dist;
                    nearestIdx = i;
                }
            }
            if (nearestIdx >= 0)
                return (nearestIdx, Channels[nearestIdx], true, false);
        }

        if (ActiveChannel >= 0 && ActiveChannel < Channels.Count && Channels[ActiveChannel].Enabled)
        {
            var cur = Channels[ActiveChannel];
            return (ActiveChannel, cur, !cur.CoversFrequency(freqMhz), false);
        }

        for (int i = 0; i < Channels.Count; i++)
        {
            if (Channels[i].Enabled)
                return (i, Channels[i], !Channels[i].CoversFrequency(freqMhz), false);
        }

        return (-1, null, true, true);
    }

    /// <summary>Maps an active channel index to a 0..4 visual branch slot for IEEE SFB symbols.</summary>
    public int GetVisualSlotIndex(int activeChannelIndex, int enabledCount)
    {
        if (activeChannelIndex < 0 || enabledCount <= 0) return -1;
        int enabledBefore = Channels.Take(activeChannelIndex).Count(c => c.Enabled);
        int maxSlots = Math.Clamp(enabledCount, 1, 5);
        return enabledCount <= 5
            ? enabledBefore
            : (int)Math.Round(enabledBefore * (maxSlots - 1) / (double)Math.Max(enabledCount - 1, 1));
    }

    public static FilterBankSpec DefaultBroadband4Band() => new()
    {
        ActiveChannel = 2,
        AutoSelectByFreq = false,
        ApplyOutOfBandRejection = false,
        IsolationDb = 60.0,
        Channels = new List<FilterBankChannel>
        {
            new() { Id = "ch1", Name = "CH1", Enabled = true, FilterType = FilterType.BandPass, FreqStartMhz = 2000, FreqStopMhz = 4000, InsertionLossDb = 3.8, RejectionDb = 55, VswrIn = 1.55, VswrOut = 1.55 },
            new() { Id = "ch2", Name = "CH2", Enabled = true, FilterType = FilterType.BandPass, FreqStartMhz = 4000, FreqStopMhz = 8000, InsertionLossDb = 4.2, RejectionDb = 55, VswrIn = 1.60, VswrOut = 1.60 },
            new() { Id = "ch3", Name = "CH3", Enabled = true, FilterType = FilterType.BandPass, FreqStartMhz = 8000, FreqStopMhz = 12000, InsertionLossDb = 4.5, RejectionDb = 52, VswrIn = 1.60, VswrOut = 1.60 },
            new() { Id = "ch4", Name = "CH4", Enabled = true, FilterType = FilterType.BandPass, FreqStartMhz = 12000, FreqStopMhz = 18000, InsertionLossDb = 5.2, RejectionDb = 48, VswrIn = 1.70, VswrOut = 1.70 }
        }
    };

    public static FilterBankSpec DefaultBroadband6Band() => new()
    {
        ActiveChannel = 3,
        AutoSelectByFreq = false,
        ApplyOutOfBandRejection = false,
        IsolationDb = 60.0,
        Channels = new List<FilterBankChannel>
        {
            new() { Id = "ch1", Name = "CH1", Enabled = true, FilterType = FilterType.BandPass, FreqStartMhz = 2000, FreqStopMhz = 4000, InsertionLossDb = 3.6, RejectionDb = 58, VswrIn = 1.55, VswrOut = 1.55 },
            new() { Id = "ch2", Name = "CH2", Enabled = true, FilterType = FilterType.BandPass, FreqStartMhz = 4000, FreqStopMhz = 6000, InsertionLossDb = 4.0, RejectionDb = 56, VswrIn = 1.55, VswrOut = 1.55 },
            new() { Id = "ch3", Name = "CH3", Enabled = true, FilterType = FilterType.BandPass, FreqStartMhz = 6000, FreqStopMhz = 9000, InsertionLossDb = 4.3, RejectionDb = 55, VswrIn = 1.60, VswrOut = 1.60 },
            new() { Id = "ch4", Name = "CH4", Enabled = true, FilterType = FilterType.BandPass, FreqStartMhz = 9000, FreqStopMhz = 12000, InsertionLossDb = 4.6, RejectionDb = 52, VswrIn = 1.60, VswrOut = 1.60 },
            new() { Id = "ch5", Name = "CH5", Enabled = true, FilterType = FilterType.BandPass, FreqStartMhz = 12000, FreqStopMhz = 15000, InsertionLossDb = 5.0, RejectionDb = 50, VswrIn = 1.65, VswrOut = 1.65 },
            new() { Id = "ch6", Name = "CH6", Enabled = true, FilterType = FilterType.BandPass, FreqStartMhz = 15000, FreqStopMhz = 18000, InsertionLossDb = 5.5, RejectionDb = 46, VswrIn = 1.75, VswrOut = 1.75 }
        }
    };
}

public enum MixerSpurTablePreset
{
    Level13DoubleBalanced,
    Level7DoubleBalanced,
    Level17TripleBalanced,
    ActiveGilbertCell,
    Custom
}

public static class MixerSpurTablePresetExtensions
{
    public static string DisplayName(this MixerSpurTablePreset p) => p switch
    {
        MixerSpurTablePreset.Level13DoubleBalanced => Pick("标准双平衡 (+13dBm)", "Standard Double-Balanced (+13 dBm)"),
        MixerSpurTablePreset.Level7DoubleBalanced => Pick("低本振双平衡 (+7dBm)", "Low-LO Double-Balanced (+7 dBm)"),
        MixerSpurTablePreset.Level17TripleBalanced => Pick("高线性三平衡 (+17dBm)", "High-IP3 Triple-Balanced (+17 dBm)"),
        MixerSpurTablePreset.ActiveGilbertCell => Pick("有源双平衡 (0dBm)", "Active Gilbert Cell (0 dBm)"),
        MixerSpurTablePreset.Custom => Pick("自定义", "Custom"),
        _ => Pick("标准双平衡", "Standard Double-Balanced")
    };

    public static (double RefRfDbm, double RefLoDbm) DefaultReferencePowers(this MixerSpurTablePreset p) => p switch
    {
        MixerSpurTablePreset.Level7DoubleBalanced => (-10.0, 7.0),
        MixerSpurTablePreset.Level17TripleBalanced => (-10.0, 17.0),
        MixerSpurTablePreset.ActiveGilbertCell => (-10.0, 0.0),
        _ => (-10.0, 13.0)
    };
}

/// <summary>
/// Vendor-datasheet m×n mixer spur suppression matrix (dBc relative to 1×1 = 0 dBc desired output)
/// specified at reference (RefRfPinDbm, RefLoDriveDbm), with physical RF-input and LO-drive power scaling.
/// </summary>
public sealed class MixerSpurTable
{
    [JsonPropertyName("preset")]
    public MixerSpurTablePreset Preset { get; set; } = MixerSpurTablePreset.Level13DoubleBalanced;

    [JsonPropertyName("base_preset")]
    public MixerSpurTablePreset BasePreset { get; set; } = MixerSpurTablePreset.Level13DoubleBalanced;

    [JsonPropertyName("ref_rf_pin_dbm")]
    public double RefRfPinDbm { get; set; } = -10.0;

    [JsonPropertyName("ref_lo_drive_dbm")]
    public double RefLoDriveDbm { get; set; } = 13.0;

    /// <summary>Optional user datasheet cell overrides keyed by "m,n" (e.g. "2,2" -> -72.0 dBc at reference powers).</summary>
    [JsonPropertyName("custom_overrides")]
    public Dictionary<string, double> CustomOverrides { get; set; } = new();

    public static MixerSpurTable FromPreset(MixerSpurTablePreset preset)
    {
        var baseP = preset == MixerSpurTablePreset.Custom ? MixerSpurTablePreset.Level13DoubleBalanced : preset;
        var (refRf, refLo) = baseP.DefaultReferencePowers();
        return new MixerSpurTable
        {
            Preset = preset,
            BasePreset = baseP,
            RefRfPinDbm = refRf,
            RefLoDriveDbm = refLo
        };
    }

    public static string CellKey(int mAbs, int nAbs) => $"{mAbs},{nAbs}";

    public MixerSpurTable Clone() => new()
    {
        Preset = Preset,
        BasePreset = BasePreset,
        RefRfPinDbm = RefRfPinDbm,
        RefLoDriveDbm = RefLoDriveDbm,
        CustomOverrides = CustomOverrides != null
            ? new Dictionary<string, double>(CustomOverrides)
            : new Dictionary<string, double>()
    };

    /// <summary>Returns the datasheet baseline suppression (dBc) at (RefRfPinDbm, RefLoDriveDbm).</summary>
    public double GetBaseDbc(int mAbs, int nAbs)
    {
        if (mAbs == 1 && nAbs == 1) return 0.0;
        if (Preset == MixerSpurTablePreset.Custom
            && CustomOverrides != null
            && CustomOverrides.TryGetValue(CellKey(mAbs, nAbs), out double customVal)
            && double.IsFinite(customVal))
            return Math.Clamp(customVal, -150.0, mAbs == 0 ? 80.0 : 0.0);
        var effectiveBase = Preset == MixerSpurTablePreset.Custom
            ? (BasePreset == MixerSpurTablePreset.Custom ? MixerSpurTablePreset.Level13DoubleBalanced : BasePreset)
            : Preset;
        return GetPresetBaseDbc(effectiveBase, mAbs, nAbs);
    }

    public void SetCustomCellDbc(int mAbs, int nAbs, double dbc)
    {
        if (mAbs == 1 && nAbs == 1 || !double.IsFinite(dbc)) return;
        if (Preset != MixerSpurTablePreset.Custom)
            BasePreset = Preset;
        // Accept both signed dBc (-68) and datasheet positive suppression magnitude (68 -> -68 dBc) for m >= 1.
        // For m == 0 (LO leakage), allow explicit positive dBc when caller supplies > 0? Keep legacy negative entry convention
        // while allowing values up to +80 dBc if written directly via CustomOverrides or negative-free APIs.
        double signed = (mAbs > 0 && dbc > 0.0) ? -dbc : dbc;
        double clamped = Math.Clamp(signed, -150.0, mAbs == 0 ? 80.0 : 0.0);
        CustomOverrides ??= new Dictionary<string, double>();
        CustomOverrides[CellKey(mAbs, nAbs)] = Math.Round(clamped, 1);
        Preset = MixerSpurTablePreset.Custom;
    }

    /// <summary>
    /// Standard RF mixer datasheet m×n reference table (dBc @ RF = -10 dBm, nominal LO drive).
    /// Calibrated against typical Marki Microwave MM1/T3, Mini-Circuits Level-7/13, and ADI active mixer datasheets.
    /// </summary>
    public static double GetPresetBaseDbc(MixerSpurTablePreset preset, int mAbs, int nAbs)
    {
        if (mAbs == 1 && nAbs == 1) return 0.0;

        // Baseline Level-13 Double-Balanced Diode Mixer (RF = -10 dBm, LO = +13 dBm, typical CG = -8 dB -> IF = -18 dBm).
        // For m=0 (LO leakage): 35 dB LO-IF isolation => +13 - 35 = -22 dBm => -4 dBc relative to -18 dBm desired IF
        // (physically consistent with HendersonSpurDbc).
        double l13;
        if (mAbs == 0)
        {
            l13 = nAbs switch
            {
                1 => -4.0,
                2 => -14.0,
                3 => -24.0,
                4 => -34.0,
                5 => -42.0,
                _ => -42.0 - 8.0 * (nAbs - 5)
            };
        }
        else if (nAbs == 0)
        {
            l13 = mAbs switch
            {
                1 => -28.0,
                2 => -56.0,
                3 => -66.0,
                4 => -76.0,
                5 => -82.0,
                _ => -86.0 - 6.0 * (mAbs - 5)
            };
        }
        else
        {
            l13 = (mAbs, nAbs) switch
            {
                (1, 2) => -40.0,
                (1, 3) => -18.0,
                (1, 4) => -50.0,
                (1, 5) => -32.0,
                (1, 6) => -58.0,
                (1, 7) => -42.0,
                (1, _) => -46.0 - 6.0 * (nAbs - 7),

                (2, 1) => -54.0,
                (2, 2) => -66.0,
                (2, 3) => -60.0,
                (2, 4) => -74.0,
                (2, 5) => -66.0,
                (2, 6) => -80.0,
                (2, 7) => -72.0,
                (2, _) => -76.0 - 5.5 * (nAbs - 7),

                (3, 1) => -60.0,
                (3, 2) => -72.0,
                (3, 3) => -64.0,
                (3, 4) => -78.0,
                (3, 5) => -70.0,
                (3, 6) => -84.0,
                (3, 7) => -76.0,
                (3, _) => -80.0 - 5.5 * (nAbs - 7),

                (4, 1) => -76.0,
                (4, 2) => -82.0,
                (4, 3) => -78.0,
                (4, 4) => -88.0,
                (4, 5) => -82.0,
                (4, _) => -86.0 - 5.0 * (nAbs - 5),

                (5, 1) => -74.0,
                (5, 2) => -86.0,
                (5, 3) => -78.0,
                (5, 4) => -90.0,
                (5, 5) => -84.0,
                (5, _) => -88.0 - 5.0 * (nAbs - 5),

                _ => -56.0 - 6.5 * mAbs - 4.0 * nAbs + ((mAbs % 2 == 0 || nAbs % 2 == 0) ? -7.0 : 0.0)
            };
        }

        double delta = preset switch
        {
            MixerSpurTablePreset.Level7DoubleBalanced =>
                // Level-7 (+7 dBm LO) has 6 dB less LO drive than Level-13 (+13 dBm) at similar isolation => -6 dB lower LO leakage
                mAbs == 0 ? -6.0 : (mAbs >= 2 ? Math.Min(6.0 * (mAbs - 1), 16.0) : 2.0),
            MixerSpurTablePreset.Level17TripleBalanced =>
                // Level-17 (+17 dBm LO) triple-balanced topology adds ~8 dB LO-IF isolation (+4 dB drive - 8 dB iso = -4 dB net)
                mAbs == 0 ? -4.0
                : (mAbs >= 2 ? -5.0 - ((mAbs % 2 == 0 || nAbs % 2 == 0) ? 7.0 : 2.0) : (nAbs % 2 == 0 ? -6.0 : -1.0)),
            MixerSpurTablePreset.ActiveGilbertCell =>
                // Active Gilbert cell (0 dBm LO, ~40 dB LO-IF iso, ~0 dB CG) => ~-30 dBc LO leakage (-26 dB vs Level-13)
                mAbs == 0 ? -26.0
                : (nAbs == 0 ? -4.0 : ((mAbs % 2 == 0 || nAbs % 2 == 0) ? -4.0 : (mAbs >= 3 ? 4.0 : 0.0))),
            _ => 0.0
        };

        return mAbs == 0
            ? Math.Clamp(l13 + delta, -145.0, 40.0)
            : Math.Clamp(l13 + delta, -145.0, -5.0);
    }

    /// <summary>Reference conversion gain (dB) assumed by the baseline preset table for m=0 LO-leakage decoupling.</summary>
    public double ReferenceConversionGainDb()
    {
        var effectivePreset = Preset == MixerSpurTablePreset.Custom ? BasePreset : Preset;
        return effectivePreset == MixerSpurTablePreset.ActiveGilbertCell ? 0.0 : -8.0;
    }

    /// <summary>
    /// Computes operating spur suppression (dBc relative to 1×1 desired output) at actual (rfInputDbm, loDriveDbm)
    /// using the Marki / Mini-Circuits / Henderson harmonic power scaling laws.
    /// For m=0 (LO leakage), supplying actual <paramref name="conversionGainDb"/> decouples physical LO-IF isolation
    /// from desired-signal conversion gain so changing mixer conversion gain does not distort absolute LO leakage power.
    /// </summary>
    public double EvaluateOperatingDbc(int mAbs, int nAbs, double rfInputDbm, double loDriveDbm, double? conversionGainDb = null)
    {
        if (mAbs == 1 && nAbs == 1) return 0.0;
        double baseDbc = GetBaseDbc(mAbs, nAbs);
        double dLoUnclamped = loDriveDbm - RefLoDriveDbm;

        if (mAbs == 0)
        {
            // Fixed LO-to-IF leakage scales 1:1 with LO drive and inversely with desired output level (RF + CG)
            double dRfUnclamped = rfInputDbm - RefRfPinDbm;
            double dCg = conversionGainDb is double cg && double.IsFinite(cg)
                ? cg - ReferenceConversionGainDb()
                : 0.0;
            return Math.Clamp(baseDbc + dLoUnclamped - dRfUnclamped - dCg, -140.0, 80.0);
        }

        double dLo = Math.Clamp(dLoUnclamped, -12.0, 10.0);
        double dRf = Math.Clamp(rfInputDbm - RefRfPinDbm, -60.0, 20.0);
        // Underdriving LO degrades diode linearity proportionally (1 dB/dB per m-1);
        // moderate LO overdrive improves linearity at ~0.6 dB/dB (capped by diode saturation).
        double effectiveLoShift = dLo < 0.0 ? dLo : Math.Min(dLo * 0.6, 5.0);

        bool isCustomCell = Preset == MixerSpurTablePreset.Custom
            && CustomOverrides != null
            && CustomOverrides.ContainsKey(CellKey(mAbs, nAbs));
        double minDbc = isCustomCell ? -150.0 : -145.0;
        double maxDbc = isCustomCell ? 0.0 : -5.0;

        if (nAbs == 0)
        {
            // 1*fRF feedthrough is constant in dBc; higher RF harmonics in the LO-pumped bridge scale by (m - 1) * (dRf - effectiveLoShift)
            double val = mAbs == 1 ? baseDbc : baseDbc + (mAbs - 1) * (dRf - effectiveLoShift);
            return Math.Clamp(val, minDbc, maxDbc);
        }

        // Standard m×n intermodulation scaling:
        //  - Every 1 dB drop in RF input improves an m-th RF-order spur by (m - 1) dB in dBc.
        double op = baseDbc + (mAbs - 1) * (dRf - effectiveLoShift);
        return Math.Clamp(op, minDbc, maxDbc);
    }

    public string ComputeSignature()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string head = string.Format(inv, "{0}:{1}:{2:F1}:{3:F1}", (int)Preset, (int)BasePreset, RefRfPinDbm, RefLoDriveDbm);
        if (Preset != MixerSpurTablePreset.Custom || CustomOverrides == null || CustomOverrides.Count == 0)
            return head;
        var parts = CustomOverrides.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => string.Format(inv, "{0}={1:F1}", kv.Key, kv.Value));
        return $"{head}|{string.Join(";", parts)}";
    }
}

public sealed class MixerSpec
{
    [JsonPropertyName("lo_freq_mhz")]
    public double LoFreqMhz { get; set; } = 11200.0;

    [JsonPropertyName("mode")]
    public MixerMode Mode { get; set; } = MixerMode.HighSideDown;

    [JsonPropertyName("nf_mode")]
    public MixerNfMode NfMode { get; set; } = MixerNfMode.Ssb;

    [JsonPropertyName("auto_track_lo")]
    public bool AutoTrackLo { get; set; }

    [JsonPropertyName("target_if_mhz")]
    public double TargetIfMhz { get; set; } = 1200.0;

    [JsonPropertyName("lo_drive_dbm")]
    public double LoDriveDbm { get; set; } = 13.0;

    [JsonPropertyName("spur_table")]
    public MixerSpurTable? SpurTable { get; set; }

    public MixerSpurTable EnsureSpurTable() => SpurTable ??= MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);

    public MixerSpec Clone() => new()
    {
        LoFreqMhz = LoFreqMhz,
        Mode = Mode,
        NfMode = NfMode,
        AutoTrackLo = AutoTrackLo,
        TargetIfMhz = TargetIfMhz,
        LoDriveDbm = LoDriveDbm,
        SpurTable = SpurTable?.Clone()
    };
}

public sealed partial class Stage
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    [JsonPropertyName("group")]
    public string Group { get; set; } = Pick("射频前端", "RF Front-End");

    [JsonPropertyName("name")]
    public string Name { get; set; } = Pick("射频器件", "RF Stage");

    [JsonPropertyName("part_number")]
    public string PartNumber { get; set; } = "RF-PART";

    [JsonPropertyName("vendor")]
    public string Vendor { get; set; } = "";

    [JsonPropertyName("kind")]
    public StageKind Kind { get; set; } = StageKind.Amplifier;

    [JsonPropertyName("filter_type")]
    public FilterType? FilterType { get; set; }

    [JsonPropertyName("splitter_type")]
    public SplitterType? SplitterType { get; set; }

    [JsonPropertyName("switch_type")]
    public SwitchType? SwitchType { get; set; }

    [JsonPropertyName("attenuator_type")]
    public AttenuatorType? AttenuatorType { get; set; }

    [JsonPropertyName("atten_step_db")]
    public double AttenStepDb { get; set; } = 1.0;

    [JsonPropertyName("vva_curve")]
    public VvaCurveSpec? VvaCurve { get; set; }

    public VvaCurveSpec EffectiveVvaCurve() => VvaCurve ?? VvaCurveSpec.DefaultPositive5V();

    public FilterType EffectiveFilterType() =>
        FilterType ?? FilterTypeExtensions.InferFromText(Name, PartNumber) ?? Models.FilterType.BandPass;

    public SplitterType EffectiveSplitterType() =>
        SplitterType ?? SplitterTypeExtensions.InferFromText(Name, PartNumber) ?? Models.SplitterType.Way2;

    public SwitchType EffectiveSwitchType() =>
        SwitchType ?? SwitchTypeExtensions.InferFromText(Name, PartNumber) ?? Models.SwitchType.Spdt;

    public AttenuatorType EffectiveAttenuatorType() =>
        AttenuatorType ?? AttenuatorTypeExtensions.InferFromText(Name, PartNumber) ?? Models.AttenuatorType.Dsa;

    public bool IsTunableAttenuator() =>
        Kind == StageKind.Attenuator && EffectiveAttenuatorType().IsTunable();

    /// <summary>
    /// Passive nonlinear stages (DSAs/VVAs, switches, limiters, SFBs) have input-referred linearity
    /// (constant IIP3/IIP2/IP1dB when attenuation varies), rather than constant OIP3.
    /// </summary>
    public bool IsInputReferredNonlinear() =>
        Kind is StageKind.Attenuator or StageKind.Switch or StageKind.Limiter or StageKind.SwitchFilterBank;

    public double EffectiveAttenStepDb() =>
        Math.Clamp(AttenStepDb > 0.0 ? AttenStepDb : 1.0, 0.05, 20.0);

    [JsonPropertyName("gain_db")]
    public double GainDb { get; set; }

    [JsonPropertyName("nf_db")]
    public double NfDb { get; set; }

    [JsonPropertyName("oip3_dbm")]
    public double? Oip3Dbm { get; set; }

    [JsonPropertyName("oip2_dbm")]
    public double? Oip2Dbm { get; set; }

    [JsonPropertyName("op1db_dbm")]
    public double? Op1dbDbm { get; set; }

    [JsonPropertyName("max_pin_dbm")]
    public double? MaxPinDbm { get; set; }

    [JsonPropertyName("vswr_in")]
    public double VswrIn { get; set; } = 1.5;

    [JsonPropertyName("vswr_out")]
    public double VswrOut { get; set; } = 1.5;

    [JsonPropertyName("gain_tol_db")]
    public double GainTolDb { get; set; } = 0.5;

    [JsonPropertyName("nf_tol_db")]
    public double NfTolDb { get; set; } = 0.3;

    [JsonPropertyName("oip3_tol_db")]
    public double Oip3TolDb { get; set; } = 1.5;

    [JsonPropertyName("filter_passband_start_mhz")]
    public double? FilterPassbandStartMhz { get; set; }

    [JsonPropertyName("filter_passband_stop_mhz")]
    public double? FilterPassbandStopMhz { get; set; }

    [JsonPropertyName("filter_rejection_db")]
    public double? FilterRejectionDb { get; set; }

    [JsonPropertyName("filter_passband_ripple_db")]
    public double FilterPassbandRippleDb { get; set; }

    [JsonPropertyName("filter_band_edge_loss_db")]
    public double FilterBandEdgeLossDb { get; set; }

    [JsonPropertyName("filter_order")]
    public int FilterOrder { get; set; } = 5;

    [JsonPropertyName("filter_bsf_pass_low_mhz")]
    public double? FilterBsfPassLowMhz { get; set; }

    [JsonPropertyName("filter_bsf_pass_high_mhz")]
    public double? FilterBsfPassHighMhz { get; set; }

    [JsonPropertyName("filter_apply_oob_rejection")]
    public bool FilterApplyOutOfBandRejection { get; set; }

    [JsonPropertyName("filter_stopband_bands")]
    public List<FilterStopbandSpec> FilterStopbandBands { get; set; } = new();

    /// <summary>Positive-slope tilt (dB) across the operating band for Equalizer stages (default 1.8 dB).</summary>
    [JsonPropertyName("equalizer_slope_db")]
    public double EqualizerSlopeDb { get; set; } = 1.8;

    /// <summary>Coupling factor (dB, e.g. 10 / 20 dB) for directional Coupler stages.</summary>
    [JsonPropertyName("coupler_coupling_db")]
    public double CouplerCouplingDb { get; set; } = 10.0;

    /// <summary>Whether the Coupler stage is evaluated along its Coupled port (true) or Thru port (false).</summary>
    [JsonPropertyName("coupler_is_coupled_port")]
    public bool CouplerIsCoupledPort { get; set; }

    /// <summary>
    /// Returns the physical maximum gain (minimum loss) for a directional Coupler port:
    /// Coupled port &lt;= -CouplerCouplingDb; Thru port &lt;= 10*log10(1 - 10^(-C/10)).
    /// </summary>
    public double CouplerMaxGainDb()
    {
        if (Kind != StageKind.Coupler) return 0.0;
        double cDb = double.IsFinite(CouplerCouplingDb) ? Math.Clamp(CouplerCouplingDb, 0.5, 60.0) : 10.0;
        if (CouplerIsCoupledPort)
            return -cDb;
        double coupledLin = Math.Pow(10.0, -cDb / 10.0);
        return 10.0 * Math.Log10(Math.Max(1.0 - coupledLin, 1e-6));
    }

    /// <summary>Clamps any candidate gain (including state deltas) against passive coupler port physics.</summary>
    public double ClampCouplerGainDb(double candidateGainDb) =>
        Kind == StageKind.Coupler ? Math.Min(candidateGainDb, CouplerMaxGainDb()) : candidateGainDb;

    /// <summary>
    /// Enforces passive coupler port insertion-loss physics:
    /// Coupled port loss &gt;= CouplerCouplingDb; Thru port loss &gt;= -10*log10(1 - 10^(-C/10)) (energy conservation).
    /// </summary>
    public double EffectiveCouplerBaseGainDb() =>
        ClampCouplerGainDb(Math.Min(GainDb, 0.0));

    /// <summary>Returns the worst-case in-band insertion loss (center IL + ripple + edge roll-off) in dB.</summary>
    public double FilterWorstInBandLossDb() =>
        Math.Max(-GainDb, 0.0) + Math.Max(FilterPassbandRippleDb, 0.0) + Math.Max(FilterBandEdgeLossDb, 0.0);

    /// <summary>
    /// Evaluates the configured stopband rejection (dB) at a specific RF/IF frequency,
    /// honoring explicit multi-band stopband specs first and falling back to FilterRejectionDb.
    /// </summary>
    public double? TryGetStopbandSpecRejectionAt(double freqMhz)
    {
        if (FilterStopbandBands == null || FilterStopbandBands.Count == 0) return null;
        double? best = null;
        foreach (var b in FilterStopbandBands)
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

    [JsonPropertyName("dc_voltage_v")]
    public double DcVoltageV { get; set; }

    [JsonPropertyName("dc_current_ma")]
    public double DcCurrentMa { get; set; }

    [JsonPropertyName("unit_cost")]
    public double UnitCost { get; set; }

    [JsonPropertyName("s2p_path")]
    public string? S2pPath { get; set; }

    [JsonPropertyName("s2p_embedded")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? S2pEmbeddedText { get; set; }

    [JsonPropertyName("mixer")]
    public MixerSpec? Mixer { get; set; }

    [JsonPropertyName("filter_bank")]
    public FilterBankSpec? FilterBank { get; set; }

    [JsonPropertyName("bypassed")]
    public bool Bypassed { get; set; }

    public FilterBankSpec EnsureFilterBank()
    {
        if (FilterBank == null || FilterBank.Channels.Count == 0)
            FilterBank = FilterBankSpec.DefaultBroadband4Band();
        return FilterBank;
    }

    public void SyncFromActiveFilterBankChannel(double? freqMhz = null)
    {
        if (Kind != StageKind.SwitchFilterBank) return;
        var fb = EnsureFilterBank();
        var (idx, ch, _, _) = fb.Resolve(freqMhz ?? 10000.0);
        if (ch != null)
        {
            double prevGainDb = Math.Min(GainDb, 0.0);
            double newGainDb = -Math.Max(ch.InsertionLossDb, 0.0);
            double gainShiftDb = newGainDb - prevGainDb;
            fb.ActiveChannel = idx;
            GainDb = newGainDb;
            NfDb = Math.Max(ch.InsertionLossDb, 0.0);
            // SwitchFilterBank is input-referred nonlinear (constant IIP3/IIP2/IP1dB across channels):
            // keep output-referred OIP3/OIP2/OP1dB synchronized when switching active channel insertion loss.
            if (Math.Abs(gainShiftDb) > 1e-9)
            {
                if (Oip3Dbm.HasValue) Oip3Dbm = Math.Round(Oip3Dbm.Value + gainShiftDb, 4);
                if (Oip2Dbm.HasValue) Oip2Dbm = Math.Round(Oip2Dbm.Value + gainShiftDb, 4);
                if (Op1dbDbm.HasValue) Op1dbDbm = Math.Round(Op1dbDbm.Value + gainShiftDb, 4);
            }
            VswrIn = ch.VswrIn;
            VswrOut = ch.VswrOut;
            if (FilterType.HasValue || ch.FilterType != EffectiveFilterType())
                FilterType = ch.FilterType;
        }
    }

    public Stage Clone()
    {
        var copy = new Stage
        {
            Id = Id,
        Group = Group,
        Name = Name,
        PartNumber = PartNumber,
        Vendor = Vendor,
        Kind = Kind,
        FilterType = FilterType,
        SplitterType = SplitterType,
        SwitchType = SwitchType,
        AttenuatorType = AttenuatorType,
        AttenStepDb = AttenStepDb,
        VvaCurve = VvaCurve?.Clone(),
        GainDb = GainDb,
        NfDb = NfDb,
        Oip3Dbm = Oip3Dbm,
        Oip2Dbm = Oip2Dbm,
        Op1dbDbm = Op1dbDbm,
        MaxPinDbm = MaxPinDbm,
        VswrIn = VswrIn,
        VswrOut = VswrOut,
        GainTolDb = GainTolDb,
        NfTolDb = NfTolDb,
        Oip3TolDb = Oip3TolDb,
        FilterPassbandStartMhz = FilterPassbandStartMhz,
        FilterPassbandStopMhz = FilterPassbandStopMhz,
        FilterRejectionDb = FilterRejectionDb,
        FilterPassbandRippleDb = FilterPassbandRippleDb,
        FilterBandEdgeLossDb = FilterBandEdgeLossDb,
        FilterOrder = FilterOrder,
        FilterBsfPassLowMhz = FilterBsfPassLowMhz,
        FilterBsfPassHighMhz = FilterBsfPassHighMhz,
        FilterApplyOutOfBandRejection = FilterApplyOutOfBandRejection,
        FilterStopbandBands = FilterStopbandBands?.Where(b => b != null).Select(b => b.Clone()).ToList() ?? new List<FilterStopbandSpec>(),
        EqualizerSlopeDb = EqualizerSlopeDb,
        CouplerCouplingDb = CouplerCouplingDb,
        CouplerIsCoupledPort = CouplerIsCoupledPort,
        DcVoltageV = DcVoltageV,
        DcCurrentMa = DcCurrentMa,
        UnitCost = UnitCost,
        S2pPath = S2pPath,
        S2pEmbeddedText = S2pEmbeddedText,
        Mixer = Mixer?.Clone(),
        FilterBank = FilterBank?.Clone(),
        Bypassed = Bypassed
        };
        CopyV130FieldsTo(copy);
        return copy;
    }

    public static Stage DefaultForKind(StageKind kind, string id) => kind switch
    {
        StageKind.Amplifier => new Stage
        {
            Id = id, Group = Pick("射频放大", "RF Gain"), Name = Pick("宽带放大器", "Wideband Amplifier"), PartNumber = "AMP-2-18G", Kind = kind,
            GainDb = 18.0, NfDb = 2.2, Oip3Dbm = 30.0, Oip2Dbm = 48.0, Op1dbDbm = 18.0, MaxPinDbm = 12.0,
            VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5,
            DcVoltageV = 5.0, DcCurrentMa = 120.0
        },
        StageKind.Filter => new Stage
        {
            Id = id, Group = Pick("滤波预选", "Filtering"), Name = Pick("带通滤波器", "Band-Pass Filter"), PartNumber = "BPF-CUSTOM", Kind = kind,
            FilterType = Models.FilterType.BandPass,
            GainDb = -2.0, NfDb = 2.0, MaxPinDbm = 30.0,
            FilterRejectionDb = 50.0,
            VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5
        },
        StageKind.SwitchFilterBank => new Stage
        {
            Id = id, Group = Pick("预选滤波", "Preselector"), Name = Pick("开关滤波组", "Switch Filter Bank"), PartNumber = "SFB-4CH-18G", Kind = kind,
            FilterType = Models.FilterType.BandPass,
            GainDb = -4.5, NfDb = 4.5, Oip3Dbm = 45.0, Oip2Dbm = 70.0, Op1dbDbm = 24.5, MaxPinDbm = 30.0,
            VswrIn = 1.6, VswrOut = 1.6, GainTolDb = 0.6, NfTolDb = 0.4, Oip3TolDb = 1.5,
            FilterBank = FilterBankSpec.DefaultBroadband4Band()
        },
        StageKind.Mixer => new Stage
        {
            Id = id, Group = Pick("变频通道", "Conversion"), Name = Pick("宽带混频器", "Wideband Mixer"), PartNumber = "MIX-2-18G", Kind = kind,
            GainDb = -8.0, NfDb = 8.5, Oip3Dbm = 16.0, Oip2Dbm = 42.0, Op1dbDbm = 2.0, MaxPinDbm = 13.0,
            VswrIn = 1.8, VswrOut = 1.8, GainTolDb = 0.8, NfTolDb = 0.6, Oip3TolDb = 2.0,
            Mixer = new MixerSpec { LoFreqMhz = 11200.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb }
        },
        StageKind.Attenuator => new Stage
        {
            Id = id, Group = Pick("增益控制", "Gain Control"), Name = Pick("数控衰减器", "Digital Attenuator"), PartNumber = "DSA-6BIT", Kind = kind,
            AttenuatorType = Models.AttenuatorType.Dsa, AttenStepDb = 1.0,
            GainDb = -3.0, NfDb = 3.0, Oip3Dbm = 45.0, Oip2Dbm = 70.0, Op1dbDbm = 23.0, MaxPinDbm = 27.0,
            VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5
        },
        StageKind.Equalizer => new Stage
        {
            Id = id, Group = Pick("幅频校正", "Equalization"), Name = Pick("斜率均衡器", "Slope Equalizer"), PartNumber = "EQ-2-18G", Kind = kind,
            GainDb = -2.5, NfDb = 2.5, MaxPinDbm = 27.0,
            VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5
        },
        StageKind.Switch => new Stage
        {
            Id = id, Group = Pick("开关矩阵", "Switch Matrix"), Name = Pick("射频开关", "RF Switch"), PartNumber = "SW-SPDT", Kind = kind,
            GainDb = -1.8, NfDb = 1.8, Oip3Dbm = 48.0, Oip2Dbm = 72.0, Op1dbDbm = 26.0, MaxPinDbm = 28.0,
            VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5
        },
        StageKind.Splitter => new Stage
        {
            Id = id, Group = Pick("功分网络", "Power Divider"), Name = Pick("宽带功分器", "Wideband Divider"), PartNumber = "DIV-1X2", Kind = kind,
            GainDb = -3.8, NfDb = 3.8, MaxPinDbm = 30.0,
            VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5
        },
        StageKind.Coupler => new Stage
        {
            Id = id, Group = Pick("射频前端", "RF Front-End"), Name = Pick("定向耦合器", "Directional Coupler"), PartNumber = "CPL-20dB", Kind = kind,
            GainDb = -0.7, NfDb = 0.7, CouplerCouplingDb = 20.0, MaxPinDbm = 33.0,
            VswrIn = 1.3, VswrOut = 1.3, GainTolDb = 0.3, NfTolDb = 0.2, Oip3TolDb = 1.0
        },
        StageKind.Limiter => new Stage
        {
            Id = id, Group = Pick("射频前端", "RF Front-End"), Name = Pick("输入限幅器", "Input Limiter"), PartNumber = "LIM-18G", Kind = kind,
            GainDb = -0.8, NfDb = 0.8, Oip3Dbm = 38.0, Oip2Dbm = 65.0, Op1dbDbm = 15.0, MaxPinDbm = 30.0,
            VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5
        },
        StageKind.Cable => new Stage
        {
            Id = id, Group = Pick("互连损耗", "Interconnect"), Name = Pick("同轴/微带线", "Coax / Microstrip"), PartNumber = "COAX-50", Kind = kind,
            GainDb = -1.0, NfDb = 1.0,
            VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5
        },
        _ => new Stage { Id = id, Kind = kind }
    };
}
