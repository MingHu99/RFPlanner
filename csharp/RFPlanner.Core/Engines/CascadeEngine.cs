using System.Globalization;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public static partial class CascadeEngine
{
    /// <summary>Boltzmann constant in J/K.</summary>
    public const double KBoltzmann = 1.380649e-23;

    /// <summary>IEEE standard reference noise temperature in Kelvin (290 K).</summary>
    public const double T0Kelvin = 290.0;

    /// <summary>Default domestic ambient operating temperature in Kelvin (25.0 °C).</summary>
    public const double DefaultAmbientTempK = 298.15;

    /// <summary>Effective IEEE noise figure (dB, T0 = 290 K) of a passive lossy network at physical temperature tempK.</summary>
    public static double ComputePassiveEffectiveNfDb(double lossDb, double tempK)
    {
        double loss = Math.Max(lossDb, 0.0);
        if (loss <= 0.0) return 0.0;
        double lossLin = DbToLin(loss);
        double t = Math.Max(tempK, 1.0);
        return LinToDb(1.0 + (lossLin - 1.0) * (t / T0Kelvin));
    }

    /// <summary>Rapp soft-compression calibration factor for exact 1.0 dB compression at Pin = IP1dB.</summary>
    private const double RappXAt1Db = 0.7647833;

    /// <summary>Unified P1dB backoff warning threshold (dB) shared by cascade status &amp; UI margin badges.</summary>
    public const double NearCompressionMarginDb = 4.0;

    public static double DbToLin(double db) => Math.Pow(10.0, db / 10.0);

    public static double LinToDb(double lin) => 10.0 * Math.Log10(Math.Max(lin, 1e-300));

    public static double ThermalNoiseDensityDbmHz(double tempK) =>
        10.0 * Math.Log10(KBoltzmann * Math.Max(tempK, 1.0) * 1000.0);

    public static double DbmToMw(double dbm) => Math.Pow(10.0, dbm / 10.0);

    public static double DbmToWatts(double dbm) => DbmToMw(dbm) / 1000.0;

    public static double MwToDbm(double mw) => 10.0 * Math.Log10(Math.Max(mw, 1e-30));

    public static double WattsToDbm(double watts) => MwToDbm(Math.Max(watts, 1e-33) * 1000.0);

    public static double DbmToVrms(double dbm, double impedanceOhm)
    {
        double pWatts = DbmToWatts(dbm);
        return Math.Sqrt(pWatts * Math.Max(impedanceOhm, 1e-6));
    }

    public static double DbmToVpp(double dbm, double impedanceOhm) =>
        DbmToVrms(dbm, impedanceOhm) * 2.0 * Math.Sqrt(2.0);

    public static double VrmsToDbm(double vrms, double impedanceOhm)
    {
        double v = Math.Max(vrms, 1e-18);
        double pWatts = (v * v) / Math.Max(impedanceOhm, 1e-6);
        return WattsToDbm(pWatts);
    }

    public static double VppToDbm(double vpp, double impedanceOhm) =>
        VrmsToDbm(vpp / (2.0 * Math.Sqrt(2.0)), impedanceOhm);

    public static double VswrToGamma(double vswr)
    {
        if (double.IsPositiveInfinity(vswr)) return 1.0;
        if (!double.IsFinite(vswr)) return 0.0;
        double v = Math.Max(vswr, 1.0);
        return (v - 1.0) / (v + 1.0);
    }

    public static double GammaToVswr(double gamma)
    {
        double g = Math.Clamp(gamma, 0.0, 0.9999);
        return (1.0 + g) / (1.0 - g);
    }

    public static double ReturnLossDbToGamma(double rlDb) =>
        Math.Clamp(Math.Pow(10.0, -Math.Max(rlDb, 0.0) / 20.0), 0.0, 0.9999);

    public static double ReturnLossDbToVswr(double rlDb) =>
        GammaToVswr(ReturnLossDbToGamma(rlDb));

    public static double MismatchLossDbToGamma(double mlDb)
    {
        double ml = Math.Max(mlDb, 0.0);
        double gSq = Math.Clamp(1.0 - Math.Pow(10.0, -ml / 10.0), 0.0, 0.9998);
        return Math.Sqrt(gSq);
    }

    public static double VswrToReturnLossDb(double vswr)
    {
        double g = VswrToGamma(vswr);
        return g <= 1e-12 ? 120.0 : -20.0 * Math.Log10(g);
    }

    public static double VswrToMismatchLossDb(double vswr)
    {
        double g = VswrToGamma(vswr);
        return -10.0 * Math.Log10(Math.Max(1.0 - g * g, 1e-12));
    }

    public static double FsplDb(double freqGhz, double distanceKm)
    {
        double f = Math.Max(freqGhz, 1e-12);
        double d = Math.Max(distanceKm, 1e-12);
        return 92.44778322 + 20.0 * Math.Log10(f) + 20.0 * Math.Log10(d);
    }

    public static double FsplToDistanceKm(double fsplDb, double freqGhz)
    {
        double f = Math.Max(freqGhz, 1e-12);
        return Math.Pow(10.0, (fsplDb - 92.44778322 - 20.0 * Math.Log10(f)) / 20.0);
    }

    public static (double RShunt, double RSeries) CalcPiAttenuator(double attDb, double z0 = 50.0)
    {
        double k = Math.Pow(10.0, Math.Max(attDb, 0.05) / 20.0);
        double rShunt = z0 * (k + 1.0) / (k - 1.0);
        double rSeries = z0 * (k * k - 1.0) / (2.0 * k);
        return (rShunt, rSeries);
    }

    public static (double RSeries, double RShunt) CalcTeeAttenuator(double attDb, double z0 = 50.0)
    {
        double k = Math.Pow(10.0, Math.Max(attDb, 0.05) / 20.0);
        double rSeries = z0 * (k - 1.0) / (k + 1.0);
        double rShunt = z0 * (2.0 * k) / (k * k - 1.0);
        return (rSeries, rShunt);
    }

    public static string FormatFreq(double mhz)
    {
        if (!double.IsFinite(mhz)) return "—";
        double abs = Math.Abs(mhz);
        if (abs >= 1000.0)
            return string.Format(CultureInfo.InvariantCulture, "{0:0.00####} GHz", mhz / 1000.0);
        if (abs >= 1.0)
            return Math.Abs(mhz - Math.Round(mhz)) < 1e-4
                ? string.Format(CultureInfo.InvariantCulture, "{0:F0} MHz", mhz)
                : string.Format(CultureInfo.InvariantCulture, "{0:0.####} MHz", mhz);
        if (abs >= 1e-3)
            return string.Format(CultureInfo.InvariantCulture, "{0:0.###} kHz", mhz * 1000.0);
        if (abs > 0.0)
            return string.Format(CultureInfo.InvariantCulture, "{0:0.##} Hz", mhz * 1e6);
        return "0 MHz";
    }

    private static double SanitizeFinite(double value, double fallback) =>
        double.IsFinite(value) ? value : fallback;

    private static double? SanitizeNullable(double? value) =>
        value is double v && double.IsFinite(v) ? v : null;

    public static string FormatOpt(double? val, string fmt = "+0.0;-0.0;0.0") =>
        val.HasValue && double.IsFinite(val.Value) ? val.Value.ToString(fmt, CultureInfo.InvariantCulture) : "—";

    /// <summary>Evaluate the currently active operating state of the chain.</summary>
    public static EvaluationResult EvaluateChain(ChainProject project, IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null)
    {
        int? stateIdx = project.States.Count == 0
            ? null
            : Math.Clamp(project.ActiveState, 0, project.States.Count - 1);
        return EvaluateState(project, stateIdx, compressionOverride: null, s2pMap: s2pMap);
    }

    /// <summary>Evaluate a specific operating state (or null for base nominal config).</summary>
    public static EvaluationResult EvaluateState(
        ChainProject project,
        int? stateIdx,
        bool? compressionOverride = null,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        bool forceApplyS2p = false,
        SystemConfig? preResolvedConfig = null)
    {
        OperatingState? activeState = (stateIdx is int idx && idx >= 0 && idx < project.States.Count)
            ? project.States[idx]
            : null;
        int? resolvedStateIndex = activeState != null ? stateIdx : null;
        var cfg = preResolvedConfig ?? project.EffectiveConfig(stateIdx);
        bool enableCompression = compressionOverride ?? cfg.EnableCompressionPropagation;
        bool useS2p = (forceApplyS2p || cfg.FollowS2pInCascade) && s2pMap != null && s2pMap.Count > 0;
        string activeStateName = activeState?.Name ?? Pick("默认状态", "Default");

        double inputPinDbm = SanitizeFinite(cfg.InputPowerDbm, -55.0);
        double startFreqMhz = Math.Max(SanitizeFinite(cfg.CenterFreqMhz, 1000.0), 0.0);
        double effBwMhz = Math.Max(SanitizeFinite(cfg.BandwidthMhz, 1.0), 1e-6);
        double effTempK = Math.Max(SanitizeFinite(cfg.TemperatureK, T0Kelvin), 1.0);
        double reqSnrDb = SanitizeFinite(cfg.RequiredSnrDb, 10.0);

        double bwHz = Math.Max(effBwMhz * 1e6, 1.0);
        double n0DbmHz = ThermalNoiseDensityDbmHz(effTempK);
        double inputNoiseFloorDbm = n0DbmHz + 10.0 * Math.Log10(bwHz);

        double cumGainDbAcc = 0.0;
        double cumGainLin = 1.0;
        double cumNfLin = 1.0;

        double iip3CoherentAcc = 0.0;
        double iip3RssSqAcc = 0.0;
        double iip2CoherentSqrtAcc = 0.0;
        double iip2NonCoherentAcc = 0.0;
        double invIp1dbAcc = 0.0;
        double invIp1dbSqAcc = 0.0;
        double? minLimiterIp1dbDbm = null;
        int smoothOp1Count = 0;
        var compChain = enableCompression
            ? new List<(StageKind Kind, double GainDb, double? Op1Dbm)>(project.Stages.Count)
            : null;

        double currentFreqMhz = startFreqMhz;
        double currentPowerDbm = inputPinDbm;
        double totalDcPowerW = 0.0;
        double totalBomCost = 0.0;
        int warningCount = 0;
        int architectureWarningCount = 0;

        var stageResults = new List<StageResult>(project.Stages.Count);
        var stageDeltaF = new double[project.Stages.Count];
        var stageIip3Terms = new double[project.Stages.Count];
        var missingOip3StageIds = new List<string>();
        var missingOip2StageIds = new List<string>();
        var missingOp1dbStageIds = new List<string>();

        for (int i = 0; i < project.Stages.Count; i++)
        {
            var stage = project.Stages[i];
            double freqInMhz = currentFreqMhz;
            double pinDbm = currentPowerDbm;

            bool bypassed = activeState != null && activeState.StageBypassOverrides.TryGetValue(stage.Id, out bool bypOv)
                ? bypOv
                : stage.Bypassed;

            double gainDelta = activeState != null && activeState.StageGainDeltas.TryGetValue(stage.Id, out double gd) && double.IsFinite(gd)
                ? gd
                : 0.0;

            double nfDelta = activeState != null && activeState.StageNfDeltas.TryGetValue(stage.Id, out double nd) && double.IsFinite(nd)
                ? nd
                : 0.0;

            double stageGainDb = SanitizeFinite(stage.GainDb, 0.0);
            double stageNfDb = SanitizeFinite(stage.NfDb, 0.0);
            double? stageOip3 = SanitizeNullable(stage.Oip3Dbm);
            double? stageOip2 = SanitizeNullable(stage.Oip2Dbm);
            double? stageOp1db = SanitizeNullable(stage.Op1dbDbm);
            double? stageMaxPin = SanitizeNullable(stage.MaxPinDbm);

            double effGainDb, effNfDb, freqOutMhz;
            double? effOip3, effOip2, effOp1db, effLoMhz = null;
            string? architectureWarning = null;
            bool filterOutOfBand = false;
            string? filterBandRange = null;

            int activeSfbIdx = -1;
            string? activeSfbName = null;
            string? activeSfbRange = null;
            int sfbTotal = 0;
            int sfbEnabled = 0;
            bool sfbOutOfBand = false;
            bool sfbAllDisabled = false;
            double? activeSfbRej = null;
            double activeSfbActualLossDb = 0.0;
            FilterType effFilterType = stage.EffectiveFilterType();
            FilterBankSpec? fbSpec = null;
            FilterBankChannel? activeSfbCh = null;

            if (stage.Kind == StageKind.SwitchFilterBank)
            {
                fbSpec = stage.FilterBank ?? FilterBankSpec.DefaultBroadband4Band();
                sfbTotal = fbSpec.Channels.Count;
                sfbEnabled = fbSpec.Channels.Count(c => c.Enabled);
                int? stateChOv = activeState != null && activeState.StageChannelOverrides.TryGetValue(stage.Id, out int chOv)
                    ? chOv
                    : null;
                var resolved = fbSpec.Resolve(freqInMhz, stateChOv);
                activeSfbIdx = resolved.Index;
                activeSfbCh = resolved.Channel;
                sfbOutOfBand = resolved.OutOfBand;
                sfbAllDisabled = resolved.AllDisabled;
                if (activeSfbCh != null)
                {
                    activeSfbName = activeSfbCh.Name;
                    activeSfbRange = activeSfbCh.FreqRangeShort();
                    activeSfbRej = activeSfbCh.IsThru ? 0.0 : Math.Max(SanitizeFinite(activeSfbCh.RejectionDb, 0.0), 0.0);
                    effFilterType = activeSfbCh.FilterType;
                }
            }

            if (bypassed)
            {
                effGainDb = 0.0;
                effNfDb = 0.0;
                effOip3 = null;
                effOip2 = null;
                effOp1db = null;
                freqOutMhz = freqInMhz;
            }
            else
            {
                double gDb;
                Touchstone2Port? stageS2p = null;
                if (useS2p && stage.Kind != StageKind.SwitchFilterBank
                    && s2pMap!.TryGetValue(stage.Id, out var tsFound) && tsFound.Points.Count > 0)
                {
                    stageS2p = tsFound;
                }

                double? passiveS2pDissipativeLossDb = null;
                if (stage.Kind == StageKind.SwitchFilterBank && fbSpec != null)
                {
                    if (sfbAllDisabled || activeSfbCh == null)
                    {
                        gDb = SanitizeFinite(fbSpec.ComputeAllDisabledGainDb(gainDelta), -60.0);
                    }
                    else
                    {
                        double chLoss = Math.Max(SanitizeFinite(activeSfbCh.InsertionLossDb, 0.0), 0.0);
                        double rawSlope = (fbSpec.ApplyOutOfBandRejection && !activeSfbCh.IsThru)
                            ? SParamEngine.ComputeChannelFilterSlope(freqInMhz, activeSfbCh)
                            : 0.0;
                        double slopeDeltaDb = double.IsFinite(rawSlope) ? Math.Min(rawSlope, 0.0) : 0.0;
                        activeSfbActualLossDb = -slopeDeltaDb;
                        gDb = Math.Min(-chLoss + slopeDeltaDb + gainDelta, 0.0);
                    }
                }
                else if (stageS2p != null)
                {
                    var sampled = stageS2p.SampleAt(freqInMhz, enforcePassivity: false);
                    if (stage.Kind.IsPassive())
                    {
                        if (Math.Abs(gainDelta) > 1e-12)
                        {
                            double scale = DbToLin(gainDelta * 0.5);
                            sampled = sampled with { S21 = sampled.S21 * scale, S12 = sampled.S12 * scale };
                        }
                        sampled = Touchstone2Port.EnforcePassiveSchur(sampled);
                        gDb = S2pPoint.ComplexDb(sampled.S21);
                        // IEEE/Bosma passive 2-port thermal noise: separates reflection loss (1 - |S22|^2) from
                        // dissipative ohmic loss L_diss = (1 - |S22|^2) / |S21|^2 >= 1 so lossless reflective networks have 0 dB NF.
                        double s21Sq = sampled.S21.Magnitude * sampled.S21.Magnitude;
                        double s22Sq = sampled.S22.Magnitude * sampled.S22.Magnitude;
                        if (s21Sq > 1e-15)
                        {
                            double availGain = Math.Clamp(s21Sq / Math.Max(1.0 - s22Sq, 1e-12), 1e-15, 1.0);
                            passiveS2pDissipativeLossDb = -10.0 * Math.Log10(availGain);
                        }
                    }
                    else
                    {
                        gDb = S2pPoint.ComplexDb(sampled.S21) + gainDelta;
                    }
                    if (stage.Kind == StageKind.Coupler)
                        gDb = stage.ClampCouplerGainDb(gDb);
                    else if (stage.Kind.IsPassive())
                        gDb = Math.Min(gDb, 0.0);
                }
                else
                {
                    double nominalBaseGain = stage.Kind == StageKind.Coupler
                        ? SanitizeFinite(stage.EffectiveCouplerBaseGainDb(), stageGainDb)
                        : stageGainDb;
                    gDb = nominalBaseGain + gainDelta;
                    // Passive networks can never produce net gain > 0 dB (and Couplers cannot exceed port coupling/thru floor)
                    if (stage.Kind == StageKind.Coupler)
                        gDb = stage.ClampCouplerGainDb(gDb);
                    else if (stage.Kind.IsPassive())
                        gDb = Math.Min(gDb, 0.0);
                }

                // Standalone Filter passband / BSF notch check + optional live frequency-response loss
                double? fltStart = SanitizeNullable(stage.FilterPassbandStartMhz);
                double? fltStop = SanitizeNullable(stage.FilterPassbandStopMhz);
                if (stage.Kind == StageKind.Filter
                    && (fltStart.HasValue || fltStop.HasValue || stage.FilterStopbandBands.Count > 0))
                {
                    bool hasStart = fltStart.HasValue;
                    bool hasStop = fltStop.HasValue;
                    double f1 = fltStart ?? 0.0;
                    double f2 = fltStop ?? double.PositiveInfinity;
                    bool customStopHit = stage.TryGetStopbandSpecRejectionAt(freqInMhz) is > 0.0;
                    filterOutOfBand = customStopHit || effFilterType switch
                    {
                        FilterType.LowPass => hasStop && freqInMhz > f2,
                        FilterType.HighPass => hasStart && freqInMhz < f1,
                        FilterType.BandStop => hasStart && hasStop && freqInMhz >= Math.Min(f1, f2) && freqInMhz <= Math.Max(f1, f2),
                        _ => (hasStart || hasStop) && (freqInMhz < Math.Min(f1, f2) || freqInMhz > Math.Max(f1, f2))
                    };
                    filterBandRange = (hasStart || hasStop)
                        ? effFilterType switch
                        {
                            FilterType.LowPass => hasStop ? $"≤{FormatFreq(f2)}" : null,
                            FilterType.HighPass => hasStart ? $"≥{FormatFreq(f1)}" : null,
                            FilterType.BandStop => (hasStart && hasStop) ? $"{Pick("阻带", "Stop")} {FormatFreq(Math.Min(f1, f2))}~{FormatFreq(Math.Max(f1, f2))}" : null,
                            _ => (hasStart && hasStop)
                                ? $"{FormatFreq(Math.Min(f1, f2))}~{FormatFreq(Math.Max(f1, f2))}"
                                : (hasStart ? $"≥{FormatFreq(f1)}" : $"≤{FormatFreq(f2)}")
                        }
                        : Pick($"自定义阻带 ({stage.FilterStopbandBands.Count}段)", $"Custom Stopband ({stage.FilterStopbandBands.Count})");

                    if (stageS2p == null && stage.FilterApplyOutOfBandRejection)
                    {
                        double deltaDb = SParamEngine.ComputeStageFilterDeltaDb(freqInMhz, stage, freqInMhz, effBwMhz);
                        if (double.IsFinite(deltaDb) && deltaDb < 0.0)
                            gDb = Math.Min(stageGainDb + gainDelta + deltaDb, 0.0);
                    }
                }

                double baseNfDb;
                if (stage.Kind.IsPassive() && gDb <= 0.0)
                {
                    // Passive lossy network at physical temperature T_phys: F_eff = 1 + (L_diss - 1) * (T_phys / T0)
                    double thermalLossDb = passiveS2pDissipativeLossDb ?? -gDb;
                    baseNfDb = ComputePassiveEffectiveNfDb(thermalLossDb, effTempK);
                }
                else if (stage.Mixer != null)
                {
                    double nominalNf = stageS2p?.SampleNoiseFigure50OhmDb(freqInMhz) ?? stageNfDb;
                    double imgPenalty = stage.Mixer.NfMode == MixerNfMode.DsbToSsb ? 10.0 * Math.Log10(2.0) : 0.0;
                    // Clamp DSB noise figure at >= 0 dB before adding +3.0103 dB image-band penalty
                    baseNfDb = Math.Max(nominalNf + nfDelta, 0.0) + imgPenalty;
                }
                else
                {
                    double nominalNf = stageS2p?.SampleNoiseFigure50OhmDb(freqInMhz) ?? stageNfDb;
                    baseNfDb = Math.Max(nominalNf + nfDelta, 0.0);
                }

                if (stage.Mixer != null)
                {
                    double baseLoMhz = Math.Max(SanitizeFinite(stage.Mixer.LoFreqMhz, 0.0), 0.0);
                    double loMhz = baseLoMhz;
                    if (activeState != null && activeState.StageLoOverrides.TryGetValue(stage.Id, out double loOv) && double.IsFinite(loOv) && loOv > 0.0)
                    {
                        loMhz = loOv;
                    }
                    else if (stage.Mixer.AutoTrackLo)
                    {
                        double targetIf = SanitizeFinite(stage.Mixer.TargetIfMhz, 0.0);
                        double? trackedLo = SpurEngine.ComputeLoForTargetIf(freqInMhz, targetIf, stage.Mixer.Mode);
                        if (!trackedLo.HasValue || !double.IsFinite(trackedLo.Value))
                            architectureWarning = Pick(
                                $"S{i + 1} 跟踪本振无法达到目标 {targetIf:0.######} MHz，请调整变频关系或目标，使 LO 至少为 10 MHz",
                                $"S{i + 1} tracked LO cannot reach {targetIf:0.######} MHz; adjust mixing mode or target so LO ≥ 10 MHz");
                        loMhz = Math.Max(trackedLo is double tl && double.IsFinite(tl) ? tl : baseLoMhz, 0.0);
                    }
                    effLoMhz = loMhz;
                    architectureWarning ??= SpurEngine.CheckMixerPassband(i + 1, freqInMhz, loMhz, stage.Mixer.Mode, effBwMhz);
                    freqOutMhz = stage.Mixer.Mode switch
                    {
                        MixerMode.HighSideDown => Math.Abs(loMhz - freqInMhz),
                        MixerMode.LowSideDown => Math.Abs(freqInMhz - loMhz),
                        MixerMode.UpConvert => freqInMhz + loMhz,
                        MixerMode.UpConvertDiff => Math.Abs(loMhz - freqInMhz),
                        _ => freqInMhz
                    };
                }
                else
                {
                    freqOutMhz = freqInMhz;
                }

                double nomGainDb = stage.Kind == StageKind.Coupler
                    ? SanitizeFinite(stage.EffectiveCouplerBaseGainDb(), stageGainDb)
                    : (stage.Kind.IsPassive() ? Math.Min(stageGainDb, 0.0) : stageGainDb);
                double gainShiftDb = gDb - nomGainDb;
                bool inputRefNl = stage.IsInputReferredNonlinear() && Math.Abs(gainShiftDb) > 1e-9;

                effGainDb = gDb;
                effNfDb = baseNfDb;
                effOip3 = inputRefNl && stageOip3.HasValue ? stageOip3.Value + gainShiftDb : stageOip3;
                effOip2 = inputRefNl && stageOip2.HasValue ? stageOip2.Value + gainShiftDb : stageOip2;
                effOp1db = inputRefNl && stage.Kind != StageKind.Limiter && stageOp1db.HasValue
                    ? stageOp1db.Value + gainShiftDb
                    : stageOp1db;
            }

            double gLin = DbToLin(effGainDb);
            double nfLin = DbToLin(effNfDb);

            double prevGainLin = cumGainLin;
            double deltaFi;
            if (i == 0)
            {
                cumNfLin = nfLin;
                deltaFi = Math.Max(nfLin - 1.0, 0.0);
            }
            else
            {
                double df = (nfLin - 1.0) / Math.Max(prevGainLin, 1e-300);
                cumNfLin += df;
                deltaFi = Math.Max(df, 0.0);
            }
            stageDeltaF[i] = deltaFi;
            cumGainDbAcc += effGainDb;
            cumGainLin = DbToLin(cumGainDbAcc);

            double iip3Term = 0.0;
            if (effOip3.HasValue)
            {
                double oip3Mw = DbToLin(effOip3.Value);
                double iip3Mw = oip3Mw / Math.Max(gLin, 1e-300);
                double term = prevGainLin / Math.Max(iip3Mw, 1e-300);
                iip3Term = term;
                iip3CoherentAcc += term;
                iip3RssSqAcc += term * term;
            }
            else if (!bypassed && (!stage.Kind.IsPassive() || stage.Kind == StageKind.Limiter))
            {
                missingOip3StageIds.Add(stage.Id);
            }
            stageIip3Terms[i] = iip3Term;

            if (effOip2.HasValue)
            {
                double oip2Mw = DbToLin(effOip2.Value);
                double iip2Mw = oip2Mw / Math.Max(gLin, 1e-300);
                double term = prevGainLin / Math.Max(iip2Mw, 1e-300);
                iip2NonCoherentAcc += term;
                iip2CoherentSqrtAcc += Math.Sqrt(term);
            }
            else if (!bypassed && (!stage.Kind.IsPassive() || stage.Kind == StageKind.Limiter))
            {
                missingOip2StageIds.Add(stage.Id);
            }

            if (effOp1db.HasValue)
            {
                // IEEE standard 1 dB compression definition: IP1dB = OP1dB - G + 1.0 dB.
                // Hard-clamping limiters clamp sharply at Pout = OP1dB without soft reciprocal-power pre-compression,
                // so cascaded hard limiters govern the chain by minimum input-referred clamp threshold rather than -3 dB power sum.
                if (stage.Kind == StageKind.Limiter && cfg.EnableLimiterClamping)
                {
                    double limIp1dbDbm = effOp1db.Value + 1.0 - cumGainDbAcc;
                    minLimiterIp1dbDbm = minLimiterIp1dbDbm.HasValue
                        ? Math.Min(minLimiterIp1dbDbm.Value, limIp1dbDbm)
                        : limIp1dbDbm;
                }
                else
                {
                    double op1dbLinRefMw = DbToLin(effOp1db.Value + 1.0);
                    double ip1dbMw = op1dbLinRefMw / Math.Max(gLin, 1e-300);
                    double ip1InvTerm = prevGainLin / Math.Max(ip1dbMw, 1e-300);
                    invIp1dbAcc += ip1InvTerm;
                    invIp1dbSqAcc += ip1InvTerm * ip1InvTerm;
                    smoothOp1Count++;
                }
            }
            else if (!bypassed && (!stage.Kind.IsPassive() || stage.Kind == StageKind.Limiter))
            {
                missingOp1dbStageIds.Add(stage.Id);
            }

            if (compChain != null && !bypassed)
                compChain.Add((stage.Kind, effGainDb, effOp1db));

            double poutLinearDbm = pinDbm + effGainDb;
            double poutDbm = bypassed
                ? poutLinearDbm
                : ComputeStageCompressedOutputDbm(stage.Kind, poutLinearDbm, effOp1db, cfg.EnableLimiterClamping, enableCompression, out _);
            bool limiterClamped = !bypassed && stage.Kind == StageKind.Limiter && cfg.EnableLimiterClamping && effOp1db.HasValue && poutLinearDbm > effOp1db.Value;

            double stageDcPowerW = !bypassed && double.IsFinite(stage.DcVoltageV) && double.IsFinite(stage.DcCurrentMa)
                && stage.DcVoltageV > 0.0 && stage.DcCurrentMa > 0.0
                ? (stage.DcVoltageV * stage.DcCurrentMa) / 1000.0
                : 0.0;
            double stageCost = double.IsFinite(stage.UnitCost) ? Math.Max(stage.UnitCost, 0.0) : 0.0;
            totalDcPowerW += stageDcPowerW;
            totalBomCost += stageCost;

            double cumGainDb = cumGainDbAcc;
            double cumNfDb = LinToDb(cumNfLin);

            double? cumIip3Dbm = cfg.Iip3Method switch
            {
                Iip3Method.CoherentVoltage when iip3CoherentAcc > 0.0 => LinToDb(1.0 / iip3CoherentAcc),
                Iip3Method.NonCoherentPower when iip3RssSqAcc > 0.0 => LinToDb(1.0 / Math.Sqrt(iip3RssSqAcc)),
                _ => null
            };
            double? cumOip3Dbm = cumIip3Dbm.HasValue ? cumIip3Dbm.Value + cumGainDb : null;

            double? cumIip2Dbm = cfg.Iip3Method switch
            {
                Iip3Method.CoherentVoltage when iip2CoherentSqrtAcc > 0.0 =>
                    LinToDb(1.0 / (iip2CoherentSqrtAcc * iip2CoherentSqrtAcc)),
                Iip3Method.NonCoherentPower when iip2NonCoherentAcc > 0.0 =>
                    LinToDb(1.0 / iip2NonCoherentAcc),
                _ => null
            };
            double? cumOip2Dbm = cumIip2Dbm.HasValue ? cumIip2Dbm.Value + cumGainDb : null;

            // For smooth p=2 Rapp chains under compression propagation, 1/Pout^2 is strictly linear in 1/Pin^2,
            // giving the exact closed-form cascade IP1dB = (sum (G_<i / IP1_i)^2)^(-1/2) at EVERY prefix stage.
            double? smoothIp1dbDbm = enableCompression
                ? (invIp1dbSqAcc > 0.0 ? LinToDb(1.0 / Math.Sqrt(invIp1dbSqAcc)) : null)
                : (invIp1dbAcc > 0.0 ? LinToDb(1.0 / invIp1dbAcc) : null);
            double? cumIp1dbDbm = (smoothIp1dbDbm, minLimiterIp1dbDbm) switch
            {
                (double s1, double l1) => Math.Min(s1, l1),
                (double s1, null) => s1,
                (null, double l1) => l1,
                _ => null
            };
            if (compChain != null && cumIp1dbDbm.HasValue && smoothOp1Count >= 1 && minLimiterIp1dbDbm.HasValue)
            {
                cumIp1dbDbm = SolveExactCascadeIp1dbDbm(compChain, cumGainDb, cumIp1dbDbm.Value, cfg.EnableLimiterClamping);
            }
            double? cumOp1dbDbm = cumIp1dbDbm.HasValue ? cumIp1dbDbm.Value + cumGainDb - 1.0 : null;
            double p1LinThreshold = effOp1db.HasValue
                ? (stage.Kind == StageKind.Limiter ? effOp1db.Value : effOp1db.Value + 1.0)
                : 0.0;
            double? backoffToP1db = effOp1db.HasValue ? p1LinThreshold - poutLinearDbm : null;

            LevelStatus status = LevelStatus.Normal;
            string? statusReason = null;
            if (!bypassed)
            {
                if (stageMaxPin.HasValue && pinDbm > stageMaxPin.Value)
                {
                    warningCount++;
                    status = LevelStatus.Overloaded;
                    statusReason = Pick($"超最大输入 Pin (+{pinDbm - stageMaxPin.Value:F1} dB)", $"Exceeds Max Pin (+{pinDbm - stageMaxPin.Value:F1} dB)");
                }
                else if (stage.Kind == StageKind.SwitchFilterBank && sfbAllDisabled)
                {
                    warningCount++;
                    status = LevelStatus.Overloaded;
                    statusReason = Pick($"无启用通道（开关隔离 -{Math.Abs(fbSpec?.IsolationDb ?? 60.0):F0} dB）", $"No enabled channel (isolation -{Math.Abs(fbSpec?.IsolationDb ?? 60.0):F0} dB)");
                }
                else if (limiterClamped)
                {
                    warningCount++;
                    status = LevelStatus.NearCompression;
                    statusReason = Pick($"限幅保护生效（输出钳位于 {poutDbm:+0.0;-0.0;0.0} dBm）", $"Limiter active (output clamped at {poutDbm:+0.0;-0.0;0.0} dBm)");
                }
                else if (backoffToP1db.HasValue && backoffToP1db.Value <= 0.0)
                {
                    warningCount++;
                    status = LevelStatus.Overloaded;
                    statusReason = Pick($"超过 OP1dB (+{-backoffToP1db.Value:F1} dB)", $"Exceeds OP1dB (+{-backoffToP1db.Value:F1} dB)");
                }
                else if (backoffToP1db.HasValue && backoffToP1db.Value <= NearCompressionMarginDb)
                {
                    warningCount++;
                    status = LevelStatus.NearCompression;
                    statusReason = Pick($"临近压缩 (P1dB 裕量 {backoffToP1db.Value:F1} dB)", $"Near compression (P1dB margin {backoffToP1db.Value:F1} dB)");
                }
                else if (filterOutOfBand)
                {
                    warningCount++;
                    status = LevelStatus.NearCompression;
                    statusReason = effFilterType == FilterType.BandStop
                        ? Pick($"频点 {FormatFreq(freqInMhz)} 落入带阻陷波区 ({filterBandRange})", $"{FormatFreq(freqInMhz)} falls inside notch stopband ({filterBandRange})")
                        : Pick($"频点 {FormatFreq(freqInMhz)} 超出滤波器通带 ({filterBandRange})", $"{FormatFreq(freqInMhz)} outside filter passband ({filterBandRange})");
                }
                else if (stage.Kind == StageKind.SwitchFilterBank && sfbOutOfBand && activeSfbCh != null)
                {
                    warningCount++;
                    status = LevelStatus.NearCompression;
                    double shownRej = activeSfbActualLossDb > 0.05 ? activeSfbActualLossDb : (activeSfbRej ?? 0.0);
                    statusReason = fbSpec?.ApplyOutOfBandRejection == true
                        ? Pick($"通带外 ({activeSfbName} {activeSfbRange}) 已计入 -{shownRej:F1} dB 抑制", $"Out-of-band ({activeSfbName} {activeSfbRange}): -{shownRej:F1} dB rejection applied")
                        : Pick($"频点 {FormatFreq(freqInMhz)} 超出 {activeSfbName} 通带 ({activeSfbRange})", $"{FormatFreq(freqInMhz)} outside {activeSfbName} passband ({activeSfbRange})");
                }
            }

            double? vvaCtrlV = null;
            bool vvaOutOfRange = false;
            if (!bypassed && stage.Kind == StageKind.Attenuator && stage.EffectiveAttenuatorType() == AttenuatorType.Vva)
            {
                var curve = stage.EffectiveVvaCurve();
                var (solvedV, inRange) = curve.SolveVoltageWithRangeCheck(Math.Max(-effGainDb, 0.0));
                vvaCtrlV = Math.Round(solvedV, 3);
                vvaOutOfRange = !inRange;
                if (vvaOutOfRange)
                {
                    var (_, _, minA, maxA) = curve.Bounds();
                    string vvaMsg = Pick(
                        $"压控衰减 {Math.Max(-effGainDb, 0.0):0.#} dB 超出 VVA 曲线范围 ({minA:0.#}~{maxA:0.#} dB)",
                        $"VVA attenuation {Math.Max(-effGainDb, 0.0):0.#} dB outside curve span ({minA:0.#}..{maxA:0.#} dB)");
                    if (status == LevelStatus.Normal)
                    {
                        warningCount++;
                        status = LevelStatus.NearCompression;
                    }
                    statusReason = statusReason == null ? vvaMsg : $"{statusReason} · {vvaMsg}";
                }
            }

            currentFreqMhz = freqOutMhz;
            currentPowerDbm = poutDbm;

            if (architectureWarning != null)
            {
                architectureWarningCount++;
                if (status == LevelStatus.Normal) warningCount++;
                statusReason = statusReason == null ? architectureWarning : $"{architectureWarning} · {statusReason}";
            }

            stageResults.Add(new StageResult
            {
                Index = i + 1,
                Id = stage.Id,
                Group = stage.Group,
                Name = stage.Name,
                PartNumber = stage.PartNumber,
                Vendor = stage.Vendor,
                Kind = stage.Kind,
                EffectiveFilterType = effFilterType,
                EffectiveSplitterType = stage.EffectiveSplitterType(),
                EffectiveSwitchType = stage.EffectiveSwitchType(),
                EffectiveAttenuatorType = stage.EffectiveAttenuatorType(),
                AttenStepDb = stage.EffectiveAttenStepDb(),
                VvaControlVoltageV = vvaCtrlV,
                VvaOutOfCurveRange = vvaOutOfRange,
                ActiveSfbChannelIndex = activeSfbIdx,
                ActiveSfbChannelName = activeSfbName,
                ActiveSfbChannelRange = activeSfbRange,
                SfbTotalChannels = sfbTotal,
                SfbEnabledChannels = sfbEnabled,
                SfbOutOfBand = sfbOutOfBand,
                SfbAllDisabled = sfbAllDisabled,
                ActiveSfbRejectionDb = activeSfbRej,
                Bypassed = bypassed,
                StageGainDb = effGainDb,
                StageNfDb = effNfDb,
                StageOip3Dbm = effOip3,
                StageOip2Dbm = effOip2,
                StageOp1dbDbm = effOp1db,
                FreqInMhz = freqInMhz,
                FreqOutMhz = freqOutMhz,
                EffectiveLoFreqMhz = effLoMhz,
                ArchitectureWarning = architectureWarning,
                PinDbm = pinDbm,
                PoutDbm = poutDbm,
                PoutLinearDbm = poutLinearDbm,
                LimiterClamped = limiterClamped,
                DcPowerW = stageDcPowerW,
                UnitCost = stageCost,
                BackoffToP1db = backoffToP1db,
                CumGainDb = cumGainDb,
                CumNfDb = cumNfDb,
                CumIip3Dbm = cumIip3Dbm,
                CumOip3Dbm = cumOip3Dbm,
                CumIip2Dbm = cumIip2Dbm,
                CumOip2Dbm = cumOip2Dbm,
                CumIp1dbDbm = cumIp1dbDbm,
                CumOp1dbDbm = cumOp1dbDbm,
                Status = status,
                StatusReason = statusReason
            });
        }

        double totalGainDb = cumGainDbAcc;
        double totalNfDb = LinToDb(cumNfLin);
        double totalExcessF = Math.Max(cumNfLin - 1.0, 0.0);

        for (int i = 0; i < stageResults.Count; i++)
        {
            var sr = stageResults[i];
            double dfi = stageDeltaF[i];
            if (totalExcessF > 1e-12 && dfi > 0.0)
            {
                sr.NfContributionPct = (dfi / totalExcessF) * 100.0;
                double withoutI = Math.Max(cumNfLin - dfi, 1.0);
                sr.NfContributionDb = Math.Max(totalNfDb - LinToDb(withoutI), 0.0);
            }

            double ti = stageIip3Terms[i];
            sr.Iip3ContributionPct = cfg.Iip3Method switch
            {
                Iip3Method.CoherentVoltage when iip3CoherentAcc > 0.0 && ti > 0.0 =>
                    (ti / iip3CoherentAcc) * 100.0,
                Iip3Method.NonCoherentPower when iip3RssSqAcc > 0.0 && ti > 0.0 =>
                    ((ti * ti) / iip3RssSqAcc) * 100.0,
                _ => 0.0
            };
        }

        var last = stageResults.Count > 0 ? stageResults[^1] : null;
        double? totalIip3Dbm = last?.CumIip3Dbm;
        double? totalOip3Dbm = last?.CumOip3Dbm;
        double? totalIip2Dbm = last?.CumIip2Dbm;
        double? totalOip2Dbm = last?.CumOip2Dbm;
        double? totalIp1dbDbm = last?.CumIp1dbDbm;
        double? totalOp1dbDbm = last?.CumOp1dbDbm;

        // IEEE consistent system noise temperature: T_sys = T_source + (F - 1) * T_0
        // Reduces exactly to k*T0*B*F when T_source == 290 K, and stays physically consistent at arbitrary temperatures.
        double tSourceK = effTempK;
        double effSysTempK = tSourceK + Math.Max(cumNfLin - 1.0, 0.0) * T0Kelvin;
        double inputRefNoiseDensityDbmHz = 10.0 * Math.Log10(KBoltzmann * effSysTempK * 1000.0);
        double mdsDbm = inputRefNoiseDensityDbmHz + 10.0 * Math.Log10(bwHz);
        double sensitivityDbm = mdsDbm + reqSnrDb;
        double outputNoiseDensityDbmHz = inputRefNoiseDensityDbmHz + totalGainDb;
        double outputNoiseFloorDbm = mdsDbm + totalGainDb;
        double snrOutDb = currentPowerDbm - outputNoiseFloorDbm;
        double? sfdrDb = totalIip3Dbm.HasValue ? (2.0 / 3.0) * (totalIip3Dbm.Value - mdsDbm) : null;
        double? sfdr2Db = totalIip2Dbm.HasValue ? 0.5 * (totalIip2Dbm.Value - mdsDbm) : null;
        double? paePct = null;
        if (cfg.Direction == ChainDirection.Transmit && totalDcPowerW > 1e-6)
        {
            double rawPae = (DbmToWatts(currentPowerDbm) - DbmToWatts(inputPinDbm)) / totalDcPowerW * 100.0;
            if (double.IsFinite(rawPae)) paePct = rawPae;
        }

        return new EvaluationResult
        {
            Stages = stageResults,
            Summary = new ChainSummary
            {
                ActiveStateId = activeState?.Id,
                ActiveStateIndex = resolvedStateIndex,
                ActiveStateName = activeStateName,
                Direction = cfg.Direction,
                EffectivePinDbm = inputPinDbm,
                EffectiveFreqMhz = startFreqMhz,
                EffectiveBandwidthMhz = bwHz / 1e6,
                EffectiveTempK = tSourceK,
                TotalGainDb = totalGainDb,
                TotalNfDb = totalNfDb,
                TotalIip3Dbm = totalIip3Dbm,
                TotalOip3Dbm = totalOip3Dbm,
                TotalIip2Dbm = totalIip2Dbm,
                TotalOip2Dbm = totalOip2Dbm,
                TotalIp1dbDbm = totalIp1dbDbm,
                TotalOp1dbDbm = totalOp1dbDbm,
                OutputPowerDbm = currentPowerDbm,
                InputNoiseFloorDbm = inputNoiseFloorDbm,
                OutputNoiseFloorDbm = outputNoiseFloorDbm,
                OutputNoiseDensityDbmHz = outputNoiseDensityDbmHz,
                MdsDbm = mdsDbm,
                SensitivityDbm = sensitivityDbm,
                SnrOutDb = snrOutDb,
                SfdrDb = sfdrDb,
                Sfdr2Db = sfdr2Db,
                FinalFreqMhz = currentFreqMhz,
                TotalDcPowerW = totalDcPowerW,
                TotalBomCost = totalBomCost,
                PaePct = paePct,
                WarningCount = warningCount,
                ArchitectureWarningCount = architectureWarningCount,
                HasIncompleteOip3Data = missingOip3StageIds.Count > 0,
                MissingOip3StageIds = missingOip3StageIds,
                HasIncompleteOip2Data = missingOip2StageIds.Count > 0,
                MissingOip2StageIds = missingOip2StageIds,
                HasIncompleteOp1dbData = missingOp1dbStageIds.Count > 0,
                MissingOp1dbStageIds = missingOp1dbStageIds
            }
        };
    }

    /// <summary>
    /// Resolves the <see cref="OperatingState"/> corresponding to an <see cref="EvaluationResult"/>
    /// by stable <see cref="ChainSummary.ActiveStateId"/> first, then index, then name, avoiding duplicate-name collisions.
    /// </summary>
    /// <summary>
    /// Single-source-of-truth per-stage nonlinear compression / hard-limiter clamping law shared by
    /// CascadeEngine.EvaluateState and CascadeEngine.SweepInputPower (guarantees exact 0.000 dB parity).
    /// </summary>
    internal static double ComputeStageCompressedOutputDbm(
        StageKind kind,
        double poutLinearDbm,
        double? effOp1dbDbm,
        bool enableLimiterClamping,
        bool enableCompression,
        out bool limiterClamped)
    {
        limiterClamped = false;
        if (kind == StageKind.Limiter && enableLimiterClamping && effOp1dbDbm.HasValue)
        {
            // Hard-clamping limiter stays linear below knee and flat-clamps above knee (zero Rapp discontinuity at knee).
            if (poutLinearDbm > effOp1dbDbm.Value)
            {
                limiterClamped = true;
                return effOp1dbDbm.Value;
            }
            return poutLinearDbm;
        }
        if (enableCompression && effOp1dbDbm.HasValue)
        {
            // At Pin = IP1dB, PoutLinear = OP1dB + 1.0 dB => Rapp compresses by exact 1.0 dB to Pout = OP1dB.
            // Overflow-safe log-domain formulation prevents ratio*ratio -> Infinity under extreme overdrive.
            double pRefDbm = effOp1dbDbm.Value + 1.0 - 10.0 * Math.Log10(RappXAt1Db);
            double deltaDb = poutLinearDbm - pRefDbm;
            return deltaDb > 100.0
                ? pRefDbm
                : poutLinearDbm - 5.0 * Math.Log10(1.0 + Math.Pow(10.0, 0.2 * deltaDb));
        }
        return poutLinearDbm;
    }

    /// <summary>
    /// Solves the exact system IP1dB (dBm) where the actual stage-by-stage Rapp/hard-limiter transfer chain
    /// compresses by exactly 1.0 dB relative to small-signal linear gain, matching SweepInputPower to &lt; 1e-6 dB.
    /// </summary>
    private static double SolveExactCascadeIp1dbDbm(
        List<(StageKind Kind, double GainDb, double? Op1Dbm)> chain,
        double totalSmallSignalGainDb,
        double initialEstimateIp1dbDbm,
        bool enableLimiterClamping)
    {
        double EvalCompressionDb(double pinDbm)
        {
            double p = pinDbm;
            for (int k = 0; k < chain.Count; k++)
            {
                var st = chain[k];
                p = ComputeStageCompressedOutputDbm(st.Kind, p + st.GainDb, st.Op1Dbm, enableLimiterClamping, enableCompression: true, out _);
            }
            return (pinDbm + totalSmallSignalGainDb) - p;
        }

        double lo = initialEstimateIp1dbDbm - 6.0;
        double hi = initialEstimateIp1dbDbm + 6.0;
        for (int expand = 0; expand < 12 && EvalCompressionDb(lo) >= 1.0; expand++)
            lo -= 12.0;
        for (int expand = 0; expand < 12 && EvalCompressionDb(hi) < 1.0; expand++)
            hi += 12.0;

        if (EvalCompressionDb(lo) >= 1.0 || EvalCompressionDb(hi) < 1.0)
            return initialEstimateIp1dbDbm;

        for (int iter = 0; iter < 38; iter++)
        {
            double mid = 0.5 * (lo + hi);
            if (EvalCompressionDb(mid) < 1.0) lo = mid;
            else hi = mid;
        }
        return 0.5 * (lo + hi);
    }

    public static OperatingState? ResolveEvalOperatingState(ChainProject project, EvaluationResult? eval)
    {
        if (project.States.Count == 0) return null;
        var sum = eval?.Summary;
        if (!string.IsNullOrEmpty(sum?.ActiveStateId))
        {
            var byId = project.States.FirstOrDefault(s => string.Equals(s.Id, sum.ActiveStateId, StringComparison.Ordinal));
            if (byId != null) return byId;
        }
        if (sum?.ActiveStateIndex is int ei && ei >= 0 && ei < project.States.Count)
        {
            var atIdx = project.States[ei];
            if (string.IsNullOrEmpty(sum.ActiveStateName)
                || string.Equals(atIdx.Name, sum.ActiveStateName, StringComparison.Ordinal))
                return atIdx;
        }
        int curIdx = Math.Clamp(project.ActiveState, 0, project.States.Count - 1);
        if (!string.IsNullOrWhiteSpace(sum?.ActiveStateName))
        {
            if (string.Equals(project.States[curIdx].Name, sum.ActiveStateName, StringComparison.Ordinal))
                return project.States[curIdx];
            var byName = project.States.FirstOrDefault(s => string.Equals(s.Name, sum.ActiveStateName, StringComparison.Ordinal));
            if (byName != null) return byName;
        }
        return project.States[curIdx];
    }
}
