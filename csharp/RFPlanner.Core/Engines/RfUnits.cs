using System.Globalization;

namespace RFPlanner.Core.Engines;

/// <summary>Selectable power / level display units (AWR RF Planner / VSS RF Budget style).</summary>
public enum PowerPlotUnit
{
    Dbm,
    Dbw,
    Dbuv,
    Mw,
    Vpp,
    Vrms
}

/// <summary>Selectable gain display units.</summary>
public enum GainPlotUnit
{
    Db,
    VoltageRatio,
    PowerRatio
}

/// <summary>Selectable noise figure / noise temperature display units.</summary>
public enum NfPlotUnit
{
    Db,
    Kelvin,
    Factor
}

/// <summary>Selectable S-parameter magnitude display units.</summary>
public enum SParamMagUnit
{
    Db,
    Linear
}

/// <summary>Selectable group delay display units.</summary>
public enum GroupDelayUnit
{
    Ns,
    Ps
}

/// <summary>
/// Centralized RF engineering unit conversions &amp; adaptive precision formatting for plots and readouts.
/// All power/voltage conversions honor the active system impedance Z0 (default 50 Ohm).
/// </summary>
public static class RfUnits
{
    public static readonly PowerPlotUnit[] AllPowerUnits =
        [PowerPlotUnit.Dbm, PowerPlotUnit.Dbw, PowerPlotUnit.Dbuv, PowerPlotUnit.Mw, PowerPlotUnit.Vpp, PowerPlotUnit.Vrms];

    public static readonly PowerPlotUnit[] LogPowerUnits =
        [PowerPlotUnit.Dbm, PowerPlotUnit.Dbw, PowerPlotUnit.Dbuv];

    public static readonly GainPlotUnit[] AllGainUnits =
        [GainPlotUnit.Db, GainPlotUnit.VoltageRatio, GainPlotUnit.PowerRatio];

    public static readonly NfPlotUnit[] AllNfUnits =
        [NfPlotUnit.Db, NfPlotUnit.Kelvin, NfPlotUnit.Factor];

    public static readonly SParamMagUnit[] AllSParamMagUnits =
        [SParamMagUnit.Db, SParamMagUnit.Linear];

    public static readonly GroupDelayUnit[] AllGroupDelayUnits =
        [GroupDelayUnit.Ns, GroupDelayUnit.Ps];

    public static string Label(this PowerPlotUnit u) => u switch
    {
        PowerPlotUnit.Dbm => "dBm",
        PowerPlotUnit.Dbw => "dBW",
        PowerPlotUnit.Dbuv => "dBμV",
        PowerPlotUnit.Mw => "mW",
        PowerPlotUnit.Vpp => "Vpp",
        PowerPlotUnit.Vrms => "Vrms",
        _ => "dBm"
    };

    public static bool IsLinear(this PowerPlotUnit u) =>
        u is PowerPlotUnit.Mw or PowerPlotUnit.Vpp or PowerPlotUnit.Vrms;

    public static double FromDbm(double dbm, PowerPlotUnit unit, double z0Ohm = 50.0)
    {
        double z0 = Math.Max(z0Ohm, 1e-6);
        return unit switch
        {
            PowerPlotUnit.Dbm => dbm,
            PowerPlotUnit.Dbw => dbm - 30.0,
            PowerPlotUnit.Dbuv => dbm + 90.0 + 10.0 * Math.Log10(z0),
            PowerPlotUnit.Mw => CascadeEngine.DbmToMw(dbm),
            PowerPlotUnit.Vpp => CascadeEngine.DbmToVpp(dbm, z0),
            PowerPlotUnit.Vrms => CascadeEngine.DbmToVrms(dbm, z0),
            _ => dbm
        };
    }

    public static double? FromDbm(double? dbm, PowerPlotUnit unit, double z0Ohm = 50.0) =>
        dbm.HasValue && double.IsFinite(dbm.Value) ? FromDbm(dbm.Value, unit, z0Ohm) : null;

    public static double ToDbm(double value, PowerPlotUnit unit, double z0Ohm = 50.0)
    {
        double z0 = Math.Max(z0Ohm, 1e-6);
        return unit switch
        {
            PowerPlotUnit.Dbm => value,
            PowerPlotUnit.Dbw => value + 30.0,
            PowerPlotUnit.Dbuv => value - 90.0 - 10.0 * Math.Log10(z0),
            PowerPlotUnit.Mw => CascadeEngine.MwToDbm(value),
            PowerPlotUnit.Vpp => CascadeEngine.VppToDbm(value, z0),
            PowerPlotUnit.Vrms => CascadeEngine.VrmsToDbm(value, z0),
            _ => value
        };
    }

    public static string Label(this GainPlotUnit u) => u switch
    {
        GainPlotUnit.Db => "dB",
        GainPlotUnit.VoltageRatio => "V/V",
        GainPlotUnit.PowerRatio => "W/W",
        _ => "dB"
    };

    public static bool IsLinear(this GainPlotUnit u) => u != GainPlotUnit.Db;

    public static double FromGainDb(double gainDb, GainPlotUnit unit) => unit switch
    {
        GainPlotUnit.Db => gainDb,
        GainPlotUnit.VoltageRatio => Math.Pow(10.0, gainDb / 20.0),
        GainPlotUnit.PowerRatio => CascadeEngine.DbToLin(gainDb),
        _ => gainDb
    };

    public static string Label(this NfPlotUnit u) => u switch
    {
        NfPlotUnit.Db => "dB",
        NfPlotUnit.Kelvin => "K",
        NfPlotUnit.Factor => "F",
        _ => "dB"
    };

    public static bool IsLinear(this NfPlotUnit u) => u != NfPlotUnit.Db;

    public static double FromNfDb(double nfDb, NfPlotUnit unit) => unit switch
    {
        NfPlotUnit.Db => nfDb,
        NfPlotUnit.Kelvin => CascadeEngine.T0Kelvin * Math.Max(CascadeEngine.DbToLin(nfDb) - 1.0, 0.0),
        NfPlotUnit.Factor => CascadeEngine.DbToLin(nfDb),
        _ => nfDb
    };

    public static string Label(this SParamMagUnit u) => u switch
    {
        SParamMagUnit.Db => "dB",
        SParamMagUnit.Linear => "|S|",
        _ => "dB"
    };

    public static bool IsLinear(this SParamMagUnit u) => u == SParamMagUnit.Linear;

    public static double FromSParamDb(double sDb, SParamMagUnit unit) => unit switch
    {
        SParamMagUnit.Db => sDb,
        SParamMagUnit.Linear => Math.Pow(10.0, sDb / 20.0),
        _ => sDb
    };

    public static string Label(this GroupDelayUnit u) => u switch
    {
        GroupDelayUnit.Ns => "ns",
        GroupDelayUnit.Ps => "ps",
        _ => "ns"
    };

    public static double FromGroupDelayNs(double gdNs, GroupDelayUnit unit) => unit switch
    {
        GroupDelayUnit.Ns => gdNs,
        GroupDelayUnit.Ps => gdNs * 1000.0,
        _ => gdNs
    };

    /// <summary>Compact point-label formatter preserving precision for both dB/dBm and micro-scale linear units (mW/Vpp/K).</summary>
    public static string FormatPointValue(double val, bool adaptive)
    {
        if (!double.IsFinite(val)) return "—";
        if (!adaptive) return val.ToString("0.0", CultureInfo.InvariantCulture);
        double a = Math.Abs(val);
        // B-P2-06: Preserve true scientific notation down to 1e-30 (e.g. -130 dBm = 1e-13 mW must never round to "0")
        if (a < 1e-30) return "0";
        if (a >= 1e4 || a < 1e-3) return val.ToString("0.##e+0", CultureInfo.InvariantCulture);
        if (a >= 100.0) return val.ToString("0.#", CultureInfo.InvariantCulture);
        if (a >= 10.0) return val.ToString("0.#", CultureInfo.InvariantCulture);
        if (a >= 1.0) return val.ToString("0.##", CultureInfo.InvariantCulture);
        if (a >= 0.01) return val.ToString("0.###", CultureInfo.InvariantCulture);
        return val.ToString("0.####", CultureInfo.InvariantCulture);
    }

    /// <summary>Higher-precision tooltip value formatter.</summary>
    public static string FormatTooltipValue(double val, bool adaptive)
    {
        if (!double.IsFinite(val)) return "—";
        if (!adaptive) return val.ToString("F2", CultureInfo.InvariantCulture);
        double a = Math.Abs(val);
        if (a < 1e-30) return "0";
        if (a >= 1e5 || a < 1e-3) return val.ToString("0.###e+0", CultureInfo.InvariantCulture);
        if (a >= 100.0) return val.ToString("0.##", CultureInfo.InvariantCulture);
        if (a >= 1.0) return val.ToString("0.###", CultureInfo.InvariantCulture);
        if (a >= 0.01) return val.ToString("0.####", CultureInfo.InvariantCulture);
        return val.ToString("0.#####", CultureInfo.InvariantCulture);
    }
}
