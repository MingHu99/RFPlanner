using System.Text.Json.Serialization;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;

namespace RFPlanner.Core.Engines;

public sealed class PhaseNoisePoint
{
    [JsonPropertyName("offset_hz")]
    public double OffsetHz { get; set; }

    [JsonPropertyName("dbc_hz")]
    public double DbcHz { get; set; }

    public PhaseNoisePoint() { }
    public PhaseNoisePoint(double offsetHz, double dbcHz)
    {
        OffsetHz = offsetHz;
        DbcHz = dbcHz;
    }

    public PhaseNoisePoint Clone() => new(OffsetHz, DbcHz);
}

public sealed class PhaseNoiseConfig
{
    /// <summary>Stable Stage.Id of the mixer this LO phase-noise profile belongs to (null for legacy positional profiles).</summary>
    [JsonPropertyName("stage_id")]
    public string? StageId { get; set; }

    /// <summary>Final output LO carrier frequency at the mixer port (MHz), used for RMS jitter conversion.</summary>
    [JsonPropertyName("carrier_freq_mhz")]
    public double CarrierFreqMhz { get; set; } = 11200.0;

    /// <summary>Frequency multiplication factor N applied to the input phase-noise profile (+20·log10(N) dB).</summary>
    [JsonPropertyName("multiplier_n")]
    public double MultiplierN { get; set; } = 1.0;

    [JsonPropertyName("int_start_hz")]
    public double IntStartHz { get; set; } = 1_000.0;

    [JsonPropertyName("int_stop_hz")]
    public double IntStopHz { get; set; } = 10_000_000.0;

    [JsonPropertyName("blocker_power_dbm")]
    public double BlockerPowerDbm { get; set; } = -20.0;

    [JsonPropertyName("blocker_offset_khz")]
    public double BlockerOffsetKhz { get; set; } = 1000.0;

    [JsonPropertyName("blocker_rejection_db")]
    public double BlockerRejectionDb { get; set; }

    [JsonPropertyName("signal_bw_mhz")]
    public double SignalBwMhz { get; set; } = 500.0;

    [JsonPropertyName("thermal_mds_dbm")]
    public double ThermalMdsDbm { get; set; } = -82.0;

    [JsonPropertyName("profile")]
    public List<PhaseNoisePoint> Profile { get; set; } = new();

    public static PhaseNoiseConfig DefaultBroadbandLo(double carrierFreqMhz, double signalBwMhz, double thermalMdsDbm) => new()
    {
        CarrierFreqMhz = carrierFreqMhz,
        MultiplierN = 1.0,
        IntStartHz = 1_000.0,
        IntStopHz = 10_000_000.0,
        BlockerPowerDbm = -20.0,
        BlockerOffsetKhz = 1000.0,
        BlockerRejectionDb = 0.0,
        SignalBwMhz = signalBwMhz,
        ThermalMdsDbm = thermalMdsDbm,
        Profile = new List<PhaseNoisePoint>
        {
            new(100.0, -78.0),
            new(1_000.0, -94.0),
            new(10_000.0, -106.0),
            new(100_000.0, -112.0),
            new(1_000_000.0, -132.0),
            new(10_000_000.0, -148.0)
        }
    };

    /// <summary>Industry benchmark preset: Ultra-low-noise OCXO-referenced fractional-N PLL (e.g. LMX2820 / ADF4377 class @ 10 GHz).</summary>
    public static List<PhaseNoisePoint> PresetUltraLowNoiseOcxoPll() =>
    [
        new(100.0, -88.0),
        new(1_000.0, -106.0),
        new(10_000.0, -118.0),
        new(100_000.0, -124.0),
        new(1_000_000.0, -142.0),
        new(10_000_000.0, -158.0)
    ];

    /// <summary>Industry benchmark preset: Standard integrated wideband synthesizer (ADF4372 / LMX2594 class @ 10 GHz).</summary>
    public static List<PhaseNoisePoint> PresetBroadbandFracNPll() =>
    [
        new(100.0, -78.0),
        new(1_000.0, -94.0),
        new(10_000.0, -106.0),
        new(100_000.0, -112.0),
        new(1_000_000.0, -132.0),
        new(10_000_000.0, -148.0)
    ];

    /// <summary>Industry benchmark preset: Wideband 2-18 GHz YIG-tuned oscillator (excellent far-out noise floor).</summary>
    public static List<PhaseNoisePoint> PresetBroadbandYig() =>
    [
        new(100.0, -68.0),
        new(1_000.0, -92.0),
        new(10_000.0, -114.0),
        new(100_000.0, -130.0),
        new(1_000_000.0, -148.0),
        new(10_000_000.0, -162.0)
    ];

    public PhaseNoiseConfig Clone() => new()
    {
        StageId = StageId,
        CarrierFreqMhz = CarrierFreqMhz,
        MultiplierN = MultiplierN,
        IntStartHz = IntStartHz,
        IntStopHz = IntStopHz,
        BlockerPowerDbm = BlockerPowerDbm,
        BlockerOffsetKhz = BlockerOffsetKhz,
        BlockerRejectionDb = BlockerRejectionDb,
        SignalBwMhz = SignalBwMhz,
        ThermalMdsDbm = ThermalMdsDbm,
        Profile = Profile?.Where(p => p != null).Select(p => p.Clone()).ToList() ?? new List<PhaseNoisePoint>()
    };

    /// <summary>Returns a sanitized, strictly increasing (OffsetHz > 0) view of Profile for safe binary search and integration.</summary>
    internal List<PhaseNoisePoint> GetSanitizedSortedProfile()
    {
        if (Profile == null || Profile.Count == 0)
            return new List<PhaseNoisePoint>();

        bool alreadyClean = true;
        double prev = 0.0;
        for (int i = 0; i < Profile.Count; i++)
        {
            var p = Profile[i];
            if (p == null || !double.IsFinite(p.OffsetHz) || !double.IsFinite(p.DbcHz) || p.OffsetHz <= 0.0 || p.OffsetHz <= prev)
            {
                alreadyClean = false;
                break;
            }
            prev = p.OffsetHz;
        }
        if (alreadyClean) return Profile;

        var valid = Profile
            .Where(p => p != null && double.IsFinite(p.OffsetHz) && double.IsFinite(p.DbcHz) && p.OffsetHz > 0.0)
            .OrderBy(p => p.OffsetHz)
            .ToList();
        if (valid.Count <= 1) return valid;

        // Deduplicate identical offset frequencies (keep latest value)
        var dedup = new List<PhaseNoisePoint>(valid.Count) { valid[0] };
        for (int i = 1; i < valid.Count; i++)
        {
            if (Math.Abs(valid[i].OffsetHz - dedup[^1].OffsetHz) <= 1e-9)
                dedup[^1] = valid[i];
            else
                dedup.Add(valid[i]);
        }
        return dedup;
    }

    internal static double SampleProfileDbcHz(IReadOnlyList<PhaseNoisePoint> sortedProfile, double multiplierN, double offsetHz)
    {
        double mult = (double.IsFinite(multiplierN) && multiplierN > 0.0) ? Math.Clamp(multiplierN, 1e-6, 1e6) : 1.0;
        double multDeg = 20.0 * Math.Log10(mult);
        if (sortedProfile.Count == 0) return -140.0 + multDeg;
        double f = double.IsFinite(offsetHz) ? Math.Max(offsetHz, 1e-3) : 1.0;
        if (f <= sortedProfile[0].OffsetHz) return sortedProfile[0].DbcHz + multDeg;
        var last = sortedProfile[^1];
        if (f >= last.OffsetHz) return last.DbcHz + multDeg;

        int lo = 0, hi = sortedProfile.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (sortedProfile[mid].OffsetHz < f) lo = mid + 1;
            else hi = mid;
        }
        int idx = Math.Clamp(lo, 1, sortedProfile.Count - 1);
        var a = sortedProfile[idx - 1];
        var b = sortedProfile[idx];
        double logT = Math.Clamp(
            Math.Log10(f / a.OffsetHz) / Math.Max(Math.Log10(b.OffsetHz / a.OffsetHz), 1e-9),
            0.0, 1.0);
        return a.DbcHz + (b.DbcHz - a.DbcHz) * logT + multDeg;
    }

    public double SampleBaseDbcHz(double offsetHz) =>
        SampleProfileDbcHz(GetSanitizedSortedProfile(), 1.0, offsetHz);

    public double SampleDbcHz(double offsetHz) =>
        SampleProfileDbcHz(GetSanitizedSortedProfile(), MultiplierN, offsetHz);
}

public sealed class PhaseNoiseResult
{
    public double IntegratedDbc { get; init; }
    public double IntegratedSsbDbc => IntegratedDbc - 3.010299956639812;
    public double RmsPhaseDeg { get; init; }
    public double RmsPhaseRad { get; init; }
    public double RmsJitterFs { get; init; }
    public double JitterReferenceFrequencyMhz { get; init; }
    public double EvmFloorPct { get; init; }
    public double LoPnAtBlockerDbcHz { get; init; }
    public double ReciprocalNoiseDbm { get; init; }
    public double EffectiveMdsDbm { get; init; }
    public double DesensitizationDb { get; init; }
    public bool BlockerInsidePassband { get; init; }
    public string? BlockerWarning { get; init; }
    public bool IsTransmit { get; init; }
    public double TxOutputPowerDbm { get; init; }
    public double TxThermalNoiseDensityDbmHz { get; init; }
    public double TxPostFilterRejDb { get; init; }
    public double TxOutOfBandPhaseNoiseDbmHz { get; init; }
    public double TxTotalOutOfBandNoiseDbmHz { get; init; }
}

public static class PhaseNoiseEngine
{
    /// <summary>Exact analytical SSB integral of a piecewise log-linear (power-law) phase noise curve over [fLo, fHi].</summary>
    internal static double IntegrateSingleLoSsbAnalytical(PhaseNoiseConfig cfg, double fLo, double fHi)
    {
        var pts = cfg.GetSanitizedSortedProfile();
        if (pts.Count == 0)
        {
            double mult = (double.IsFinite(cfg.MultiplierN) && cfg.MultiplierN > 0.0) ? Math.Clamp(cfg.MultiplierN, 1e-6, 1e6) : 1.0;
            return Math.Pow(10.0, -14.0) * (mult * mult) * Math.Max(fHi - fLo, 0.0);
        }

        var knots = new List<double>(pts.Count + 2) { fLo };
        for (int i = 0; i < pts.Count; i++)
        {
            double fk = pts[i].OffsetHz;
            if (fk > fLo * (1.0 + 1e-12) && fk < fHi * (1.0 - 1e-12))
                knots.Add(fk);
        }
        knots.Add(fHi);

        double integral = 0.0;
        for (int i = 0; i + 1 < knots.Count; i++)
        {
            double a = knots[i];
            double b = knots[i + 1];
            if (b <= a) continue;

            double laDb = PhaseNoiseConfig.SampleProfileDbcHz(pts, cfg.MultiplierN, a);
            double lbDb = PhaseNoiseConfig.SampleProfileDbcHz(pts, cfg.MultiplierN, b);
            double la = Math.Pow(10.0, laDb / 10.0);
            double lb = Math.Pow(10.0, lbDb / 10.0);
            double logRatio = Math.Log10(b / a);
            double slope = logRatio > 1e-12 ? (lbDb - laDb) / (10.0 * logRatio) : 0.0;

            double segInt = Math.Abs(slope + 1.0) < 1e-5
                ? 0.5 * (la * a + lb * b) * Math.Log(b / a)
                : (lb * b - la * a) / (slope + 1.0);
            if (double.IsFinite(segInt) && segInt > 0.0)
                integral += segInt;
        }
        return integral;
    }

    public static double SampleCombinedDbcHz(IReadOnlyList<PhaseNoiseConfig> configs, double offsetHz)
    {
        double sumLin = 0.0;
        for (int i = 0; i < configs.Count; i++)
            sumLin += Math.Pow(10.0, configs[i].SampleDbcHz(offsetHz) / 10.0);
        return 10.0 * Math.Log10(Math.Max(sumLin, 1e-20));
    }

    public static double SampleCombinedDbcHz(PhaseNoiseConfig primary, PhaseNoiseConfig? secondary, double offsetHz)
    {
        double l1 = Math.Pow(10.0, primary.SampleDbcHz(offsetHz) / 10.0);
        double l2 = secondary != null ? Math.Pow(10.0, secondary.SampleDbcHz(offsetHz) / 10.0) : 0.0;
        return 10.0 * Math.Log10(Math.Max(l1 + l2, 1e-20));
    }

    /// <summary>
    /// Migrates legacy positional <see cref="ChainProject.PhaseNoiseProfiles"/> entries (with null StageId)
    /// to bind stably to each mixer stage's <see cref="Stage.Id"/>.
    /// </summary>
    public static void MigrateProfilesToStageIds(ChainProject project, EvaluationResult? eval = null)
    {
        if (project.PhaseNoiseProfiles == null || project.PhaseNoiseProfiles.Count == 0) return;
        project.PhaseNoiseProfiles.RemoveAll(p => p == null);
        if (project.PhaseNoiseProfiles.Count == 0) return;

        var legacy = project.PhaseNoiseProfiles.Where(p => string.IsNullOrWhiteSpace(p.StageId)).ToList();
        if (legacy.Count == 0) return;

        var boundIds = new HashSet<string>(
            project.PhaseNoiseProfiles.Where(p => !string.IsNullOrWhiteSpace(p.StageId)).Select(p => p.StageId!),
            StringComparer.Ordinal);
        var allMixers = project.Stages.Where(s => s.Mixer != null && !boundIds.Contains(s.Id)).ToList();
        if (allMixers.Count == 0) return;

        // If legacy profile count matches only active mixers (fewer than total mixers), bind active mixers first;
        // otherwise bind in full mixer-stage order so bypassing an earlier mixer never shifts downstream profiles.
        List<Stage> targets = allMixers;
        if (eval != null && legacy.Count < allMixers.Count)
        {
            var activeMixers = project.Stages
                .Select((s, i) => (Stage: s, Idx: i))
                .Where(x => x.Stage.Mixer != null && !boundIds.Contains(x.Stage.Id)
                    && (x.Idx >= eval.Stages.Count || !eval.Stages[x.Idx].Bypassed))
                .Select(x => x.Stage)
                .ToList();
            if (activeMixers.Count == legacy.Count)
                targets = activeMixers;
        }

        int count = Math.Min(legacy.Count, targets.Count);
        for (int i = 0; i < count; i++)
            legacy[i].StageId = targets[i].Id;
    }

    /// <summary>
    /// Resolves (or lazily creates) the persistent <see cref="PhaseNoiseConfig"/> bound to a specific mixer stage ID,
    /// migrating legacy positional profiles so bypassing or reordering mixers never shifts LO profiles.
    /// </summary>
    public static PhaseNoiseConfig GetOrCreateMixerProfile(
        ChainProject project,
        EvaluationResult eval,
        string? stageId,
        double loFreqMhz,
        int activeOrdinal = 0,
        double? primaryLoFreqMhz = null)
    {
        project.PhaseNoiseProfiles ??= new List<PhaseNoiseConfig>();
        MigrateProfilesToStageIds(project, eval);

        if (!string.IsNullOrWhiteSpace(stageId))
        {
            var matched = project.PhaseNoiseProfiles.FirstOrDefault(p => string.Equals(p.StageId, stageId, StringComparison.Ordinal));
            if (matched != null)
            {
                matched.Profile ??= PhaseNoiseConfig.PresetBroadbandFracNPll();
                return matched;
            }
        }
        else
        {
            // All mixers bypassed / no stageId: ONLY reuse an unbound reference profile (StageId == null/empty),
            // never steal or overwrite an existing mixer's StageId-bound profile.
            var unbound = project.PhaseNoiseProfiles.FirstOrDefault(p => string.IsNullOrWhiteSpace(p.StageId));
            if (unbound != null)
            {
                unbound.Profile ??= PhaseNoiseConfig.PresetBroadbandFracNPll();
                return unbound;
            }
        }

        var profile = PhaseNoiseConfig.DefaultBroadbandLo(loFreqMhz, eval.Summary.EffectiveBandwidthMhz, eval.Summary.MdsDbm);
        profile.StageId = string.IsNullOrWhiteSpace(stageId) ? null : stageId;
        if (activeOrdinal > 0 && primaryLoFreqMhz is double lo0 && lo0 > 0.0)
        {
            double ratioDb = 20.0 * Math.Log10(Math.Max(loFreqMhz / Math.Max(lo0, 1.0), 0.05));
            foreach (var pt in profile.Profile) pt.DbcHz = Math.Round(pt.DbcHz + ratioDb, 1);
        }
        project.PhaseNoiseProfiles.Add(profile);
        return profile;
    }

    /// <summary>
    /// Read-only cloned lookup of the <see cref="PhaseNoiseConfig"/> for a mixer stage (used by exporters &amp; read-only callers),
    /// matching by stable <see cref="Stage.Id"/> first and falling back to legacy positional index cleanly.
    /// </summary>
    public static PhaseNoiseConfig ResolveClonedMixerProfile(
        ChainProject project,
        EvaluationResult eval,
        int mixerStageIdx,
        int activeOrdinal,
        double loFreqMhz,
        IReadOnlyList<PhaseNoiseConfig>? explicitOverrides = null,
        double? primaryLoFreqMhz = null)
    {
        string? stageId = (mixerStageIdx >= 0 && mixerStageIdx < project.Stages.Count)
            ? project.Stages[mixerStageIdx].Id
            : null;

        PhaseNoiseConfig? MatchProfileList(IReadOnlyList<PhaseNoiseConfig>? list)
        {
            if (list == null || list.Count == 0) return null;
            if (!string.IsNullOrWhiteSpace(stageId))
            {
                var byId = list.FirstOrDefault(p => p != null && string.Equals(p.StageId, stageId, StringComparison.Ordinal));
                if (byId != null) return byId;
            }
            // Legacy positional fallback: match by unbound mixer ordinal so StageId-bound profiles
            // never steal from or shift indices for legacy unbound entries.
            var boundIds = new HashSet<string>(
                list.Where(p => p != null && !string.IsNullOrWhiteSpace(p.StageId)).Select(p => p.StageId!),
                StringComparer.Ordinal);
            int unboundOrdinal = -1;
            int unboundCount = 0;
            for (int i = 0; i < project.Stages.Count; i++)
            {
                if (project.Stages[i].Mixer == null) continue;
                if (boundIds.Contains(project.Stages[i].Id)) continue;
                if (i == mixerStageIdx) unboundOrdinal = unboundCount;
                unboundCount++;
            }
            var legacy = list.Where(p => p != null && string.IsNullOrWhiteSpace(p.StageId)).ToList();
            int idx = unboundOrdinal >= 0 ? unboundOrdinal : activeOrdinal;
            return (idx >= 0 && idx < legacy.Count) ? legacy[idx] : null;
        }

        PhaseNoiseConfig? src = MatchProfileList(explicitOverrides) ?? MatchProfileList(project.PhaseNoiseProfiles);

        PhaseNoiseConfig cfg;
        if (src != null)
        {
            cfg = src.Clone();
        }
        else
        {
            cfg = PhaseNoiseConfig.DefaultBroadbandLo(loFreqMhz, eval.Summary.EffectiveBandwidthMhz, eval.Summary.MdsDbm);
            if (activeOrdinal > 0)
            {
                double? lo0 = primaryLoFreqMhz;
                if (!lo0.HasValue)
                {
                    for (int i = 0; i < project.Stages.Count && i < eval.Stages.Count; i++)
                    {
                        if (project.Stages[i].Mixer != null && !eval.Stages[i].Bypassed)
                        {
                            lo0 = eval.Stages[i].EffectiveLoFreqMhz ?? project.Stages[i].Mixer!.LoFreqMhz;
                            break;
                        }
                    }
                }
                if (lo0 is double pLo && pLo > 0.0)
                {
                    double ratioDb = 20.0 * Math.Log10(Math.Max(loFreqMhz / Math.Max(pLo, 1.0), 0.05));
                    foreach (var pt in cfg.Profile) pt.DbcHz = Math.Round(pt.DbcHz + ratioDb, 1);
                }
            }
        }
        cfg.StageId = stageId;
        cfg.CarrierFreqMhz = loFreqMhz;
        cfg.SignalBwMhz = eval.Summary.EffectiveBandwidthMhz;
        cfg.ThermalMdsDbm = eval.Summary.MdsDbm;
        return cfg;
    }

    /// <summary>Evaluates N independent LOs combined in RSS power with exact analytical integration &amp; reciprocal mixing.</summary>
    public static PhaseNoiseResult EvaluateAll(IReadOnlyList<PhaseNoiseConfig> configs)
    {
        if (configs == null || configs.Count == 0)
            throw new ArgumentException("At least one PhaseNoiseConfig is required.", nameof(configs));

        var primary = configs[0];
        double rawStart = double.IsFinite(primary.IntStartHz) && primary.IntStartHz > 0.0 ? primary.IntStartHz : 1_000.0;
        double rawStop = double.IsFinite(primary.IntStopHz) && primary.IntStopHz > 0.0 ? primary.IntStopHz : 10_000_000.0;
        double fLo = Math.Max(Math.Min(rawStart, rawStop), 1e-3);
        double rawMax = Math.Max(rawStart, rawStop);
        double fHi = rawMax > fLo ? rawMax : fLo * 1.01;

        double ssbIntegral = 0.0;
        for (int i = 0; i < configs.Count; i++)
            ssbIntegral += IntegrateSingleLoSsbAnalytical(configs[i], fLo, fHi);

        double dsbPower = Math.Max(2.0 * ssbIntegral, 1e-18);
        double integratedDbc = 10.0 * Math.Log10(dsbPower);
        double rmsPhaseRad = Math.Sqrt(dsbPower);
        double rmsPhaseDeg = rmsPhaseRad * (180.0 / Math.PI);
        double rawCarrierMhz = double.IsFinite(primary.CarrierFreqMhz) && primary.CarrierFreqMhz > 0.0 ? primary.CarrierFreqMhz : 1000.0;
        double fCarrierHz = Math.Max(rawCarrierMhz * 1e6, 1.0);
        double rmsJitterFs = (rmsPhaseRad / (2.0 * Math.PI * fCarrierHz)) * 1e15;
        // Exact Gaussian-phase EVM floor: sqrt(2*(1 - exp(-sigma_phi^2 / 2))) * 100% (equals sigma_phi*100% for small angles, bounded <= 141.42%)
        double evmFloorPct = Math.Sqrt(Math.Max(2.0 * (1.0 - Math.Exp(-0.5 * dsbPower)), 0.0)) * 100.0;

        double rawBwMhz = double.IsFinite(primary.SignalBwMhz) && primary.SignalBwMhz > 0.0 ? primary.SignalBwMhz : 1.0;
        double bwHz = Math.Max(rawBwMhz * 1e6, 1.0);
        double halfBwHz = 0.5 * bwHz;
        double rmMw = 0.0;
        double loPnAtBlockerWeightedLin = 0.0;
        // Common external blocker stimulus comes from the primary LO (system input port) and experiences
        // cumulative filtering rejection down the multi-stage receiver cascade (never amplifying downstream blockers!).
        double primaryBlkPwr = double.IsFinite(primary.BlockerPowerDbm) ? primary.BlockerPowerDbm : -20.0;
        double primaryOffKhz = double.IsFinite(primary.BlockerOffsetKhz) && primary.BlockerOffsetKhz > 0.0 ? primary.BlockerOffsetKhz : 1000.0;
        double blockerOffHz = Math.Max(primaryOffKhz * 1000.0, 1e-3);
        double primaryBlkRej = double.IsFinite(primary.BlockerRejectionDb) ? Math.Max(primary.BlockerRejectionDb, 0.0) : 0.0;
        double cumBlkRejDb = 0.0;
        bool blockerInBand = false;
        for (int i = 0; i < configs.Count; i++)
        {
            var loCfg = configs[i];
            double stageBlkRej = double.IsFinite(loCfg.BlockerRejectionDb) ? Math.Max(loCfg.BlockerRejectionDb, 0.0) : 0.0;
            cumBlkRejDb += stageBlkRej;
            double effBlockerDbm = primaryBlkPwr - cumBlkRejDb;
            double effBlockerMw = Math.Pow(10.0, effBlockerDbm / 10.0);

            double rmSsbInt;
            double loPnEffLin;
            if (blockerOffHz > halfBwHz)
            {
                // Exact analytical integral of L(f) across the signal passband [f_off - BW/2, f_off + BW/2]
                // (reduces identically to L(f_off) * BW for narrowband/flat curves, and fixes wideband adjacent-channel error).
                rmSsbInt = IntegrateSingleLoSsbAnalytical(loCfg, blockerOffHz - halfBwHz, blockerOffHz + halfBwHz);
                loPnEffLin = rmSsbInt / bwHz;
            }
            else
            {
                blockerInBand = true;
                double loPn = loCfg.SampleDbcHz(blockerOffHz);
                loPnEffLin = Math.Pow(10.0, loPn / 10.0);
                rmSsbInt = loPnEffLin * bwHz;
            }

            double weight = Math.Pow(10.0, -(cumBlkRejDb - primaryBlkRej) / 10.0);
            loPnAtBlockerWeightedLin += loPnEffLin * weight;
            rmMw += effBlockerMw * rmSsbInt;
        }

        double loPnAtBlocker = 10.0 * Math.Log10(Math.Max(loPnAtBlockerWeightedLin, 1e-20));
        double reciprocalNoiseDbm = 10.0 * Math.Log10(Math.Max(rmMw, 1e-30));

        double thermalMdsDbm = double.IsFinite(primary.ThermalMdsDbm) ? primary.ThermalMdsDbm : -82.0;
        double effMdsDbm = AddDbmPowers(thermalMdsDbm, reciprocalNoiseDbm);
        double desenseDb = Math.Max(effMdsDbm - thermalMdsDbm, 0.0);

        return new PhaseNoiseResult
        {
            IntegratedDbc = integratedDbc,
            RmsPhaseDeg = rmsPhaseDeg,
            RmsPhaseRad = rmsPhaseRad,
            RmsJitterFs = rmsJitterFs,
            JitterReferenceFrequencyMhz = rawCarrierMhz,
            EvmFloorPct = evmFloorPct,
            LoPnAtBlockerDbcHz = loPnAtBlocker,
            ReciprocalNoiseDbm = reciprocalNoiseDbm,
            EffectiveMdsDbm = effMdsDbm,
            DesensitizationDb = desenseDb,
            BlockerInsidePassband = blockerInBand,
            BlockerWarning = blockerInBand
                ? AppLanguage.Pick(
                    "阻塞频偏 ≤ 信号半带宽 (BW/2)，阻塞信号已落入通带内，窄带点倒易混频近似仅供参考",
                    "Blocker offset ≤ half bandwidth (BW/2); blocker falls inside passband, so spot reciprocal-mixing approximation is for reference only")
                : null
        };
    }

    public static PhaseNoiseResult EvaluateCombined(PhaseNoiseConfig cfg, PhaseNoiseConfig? secondary = null) =>
        secondary != null ? EvaluateAll([cfg, secondary]) : EvaluateAll([cfg]);

    public static PhaseNoiseResult Evaluate(PhaseNoiseConfig cfg) => EvaluateAll([cfg]);

    /// <summary>
    /// Direction-aware evaluation: for RX chains returns standard reciprocal mixing &amp; desense;
    /// for TX chains additionally computes out-of-band LO phase noise emission density (dBm/Hz),
    /// post-mixer RF filter rejection at carrier ± offset, and combined thermal + phase noise density.
    /// </summary>
    public static PhaseNoiseResult EvaluateForChain(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyList<PhaseNoiseConfig> configs)
    {
        var baseRes = EvaluateAll(configs);
        if (project.Config.Direction != ChainDirection.Transmit || configs.Count == 0)
            return baseRes;

        var primary = configs[0];
        double offsetMhz = Math.Max((double.IsFinite(primary.BlockerOffsetKhz) && primary.BlockerOffsetKhz > 0.0 ? primary.BlockerOffsetKhz : 1000.0) * 0.001, 1e-6);
        double carrierMhz = Math.Max(eval.Summary.FinalFreqMhz, 0.001);
        double offsetHz = offsetMhz * 1e6;

        // Locate active mixer stages so each LO's OOB noise is filtered by all downstream IF/RF filters
        var activeMixerIndices = new List<int>();
        for (int i = 0; i < project.Stages.Count && i < eval.Stages.Count; i++)
        {
            if (!eval.Stages[i].Bypassed && project.Stages[i].Mixer != null)
                activeMixerIndices.Add(i);
        }
        int lastMixerIdx = activeMixerIndices.Count > 0 ? activeMixerIndices[^1] : -1;
        OperatingState? activeState = CascadeEngine.ResolveEvalOperatingState(project, eval);

        double EvalTxRejAfterStage(int startStageIdx, double sideSign)
        {
            double sum = 0.0;
            double curSign = sideSign;
            for (int i = startStageIdx + 1; i < project.Stages.Count && i < eval.Stages.Count; i++)
            {
                if (eval.Stages[i].Bypassed) continue;
                var st = project.Stages[i];
                if (st.Mixer != null)
                {
                    // Difference mixing with f_LO > f_in (f_out = f_LO - f_in) inverts upper/lower sidebands.
                    double loMhz = eval.Stages[i].EffectiveLoFreqMhz ?? st.Mixer.LoFreqMhz;
                    if (st.Mixer.Mode != MixerMode.UpConvert && loMhz > eval.Stages[i].FreqInMhz)
                        curSign = -curSign;
                }
                else if (st.Kind is StageKind.Filter or StageKind.SwitchFilterBank)
                {
                    double stageCenter = eval.Stages[i].FreqInMhz;
                    double probeMhz = stageCenter + curSign * offsetMhz;
                    if (probeMhz <= 1e-4) continue;
                    int? chOv = activeState != null && activeState.StageChannelOverrides.TryGetValue(st.Id, out int ov) ? ov : null;
                    sum = Math.Min(sum + SParamEngine.EvaluatePreselectorRejectionAt(st, stageCenter, probeMhz, chOv), 120.0);
                }
            }
            return sum;
        }

        double WorstSideRejAfter(int startStageIdx)
        {
            double upper = EvalTxRejAfterStage(startStageIdx, +1.0);
            bool hasLower = carrierMhz - offsetMhz > 1e-4;
            return hasLower ? Math.Min(upper, EvalTxRejAfterStage(startStageIdx, -1.0)) : upper;
        }

        int ResolveMixerIdxForLo(PhaseNoiseConfig loCfg, int loOrdinal)
        {
            if (activeMixerIndices.Count == 0) return -1;
            if (!string.IsNullOrWhiteSpace(loCfg.StageId))
            {
                foreach (int mi in activeMixerIndices)
                {
                    if (string.Equals(project.Stages[mi].Id, loCfg.StageId, StringComparison.Ordinal))
                        return mi;
                }
            }
            if (configs.Count == activeMixerIndices.Count) return activeMixerIndices[loOrdinal];
            // Legacy fallback when StageId is absent: match by nearest LO frequency
            int bestIdx = lastMixerIdx;
            double bestDiff = double.MaxValue;
            foreach (int mi in activeMixerIndices)
            {
                double loMhz = eval.Stages[mi].EffectiveLoFreqMhz ?? project.Stages[mi].Mixer!.LoFreqMhz;
                double diff = Math.Abs(loMhz - loCfg.CarrierFreqMhz);
                if (diff < bestDiff) { bestDiff = diff; bestIdx = mi; }
            }
            return bestDiff <= 1.0 ? bestIdx : lastMixerIdx;
        }

        // Combined RSS LO phase noise density (raw & post-filter) at the TX offset frequency
        double loPnLin = 0.0;
        double filteredLoPnLin = 0.0;
        double singleRejDb = 0.0;
        for (int i = 0; i < configs.Count; i++)
        {
            double pnDbcHz = configs[i].SampleDbcHz(offsetHz);
            double rejDb = WorstSideRejAfter(ResolveMixerIdxForLo(configs[i], i));
            if (i == 0) singleRejDb = rejDb;
            loPnLin += Math.Pow(10.0, pnDbcHz / 10.0);
            filteredLoPnLin += Math.Pow(10.0, (pnDbcHz - rejDb) / 10.0);
        }
        double loPnDbcHz = 10.0 * Math.Log10(Math.Max(loPnLin, 1e-20));
        double filteredLoPnDbcHz = 10.0 * Math.Log10(Math.Max(filteredLoPnLin, 1e-30));
        double postRejDb = configs.Count == 1 ? singleRejDb : Math.Max(loPnDbcHz - filteredLoPnDbcHz, 0.0);

        double txPoutDbm = eval.Summary.OutputPowerDbm;
        double txThermalDbmHz = eval.Summary.OutputNoiseDensityDbmHz;
        double txPnOobDbmHz = txPoutDbm + filteredLoPnDbcHz;
        double txTotOobDbmHz = AddDbmPowers(txThermalDbmHz, txPnOobDbmHz);
        // Combined multi-LO TX timing jitter is referred to the transmitted RF output carrier frequency (not LO1).
        double txJitterRefMhz = configs.Count > 1 ? carrierMhz : baseRes.JitterReferenceFrequencyMhz;
        double txJitterFs = configs.Count > 1
            ? (baseRes.RmsPhaseRad / (2.0 * Math.PI * (carrierMhz * 1e6))) * 1e15
            : baseRes.RmsJitterFs;

        return new PhaseNoiseResult
        {
            IntegratedDbc = baseRes.IntegratedDbc,
            RmsPhaseDeg = baseRes.RmsPhaseDeg,
            RmsPhaseRad = baseRes.RmsPhaseRad,
            RmsJitterFs = txJitterFs,
            JitterReferenceFrequencyMhz = txJitterRefMhz,
            EvmFloorPct = baseRes.EvmFloorPct,
            LoPnAtBlockerDbcHz = loPnDbcHz,
            ReciprocalNoiseDbm = baseRes.ReciprocalNoiseDbm,
            EffectiveMdsDbm = baseRes.EffectiveMdsDbm,
            DesensitizationDb = baseRes.DesensitizationDb,
            BlockerInsidePassband = false,
            BlockerWarning = null,
            IsTransmit = true,
            TxOutputPowerDbm = txPoutDbm,
            TxThermalNoiseDensityDbmHz = txThermalDbmHz,
            TxPostFilterRejDb = postRejDb,
            TxOutOfBandPhaseNoiseDbmHz = txPnOobDbmHz,
            TxTotalOutOfBandNoiseDbmHz = txTotOobDbmHz
        };
    }

    private static double AddDbmPowers(double aDbm, double bDbm)
    {
        if (!double.IsFinite(aDbm)) return double.IsFinite(bDbm) ? bDbm : -300.0;
        if (!double.IsFinite(bDbm)) return aDbm;
        double hi = Math.Max(aDbm, bDbm);
        double lo = Math.Min(aDbm, bDbm);
        double diff = lo - hi;
        if (diff < -100.0) return hi;
        return hi + 10.0 * Math.Log10(1.0 + Math.Pow(10.0, diff / 10.0));
    }
}
