using System.Globalization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public enum ComplianceStatus { Pass, Tight, Fail, Infeasible }

public sealed class ComplianceCornerCell
{
    public int StateIndex { get; init; }
    public string StateName { get; init; } = "";
    public double TempC { get; init; }
    public double FreqMhz { get; init; }
    public double InputFreqMhz { get; init; }
    public string? BandRuleName { get; init; }
    public bool IsFeasible { get; init; } = true;
    public double GainDb { get; init; }
    public double NfDb { get; init; }
    public double? Iip3Dbm { get; init; }
    public double? Oip3Dbm { get; init; }
    public double? Op1dbDbm { get; init; }
    public double OutputPowerDbm { get; init; }
    public double? SfdrDb { get; init; }
    public double DcPowerW { get; init; }
    public double WorstMarginDb { get; init; }
    public string WorstMetricName { get; init; } = "";
    public SpecMetric? WorstMetric { get; init; }
    public ComplianceStatus Status { get; init; }
    public List<SpecCheckItem> Checks { get; init; } = new();
}

public sealed class ComplianceFlatnessRow
{
    public int StateIndex { get; init; }
    public string StateName { get; init; } = "";
    public double TempC { get; init; }
    public double MinGainDb { get; init; }
    public double MaxGainDb { get; init; }
    public double FlatnessDb => MaxGainDb - MinGainDb;
    public double? LimitDb { get; init; }
    public double? MarginDb => LimitDb.HasValue ? LimitDb.Value - FlatnessDb : null;
    public bool Passed => !LimitDb.HasValue || FlatnessDb <= LimitDb.Value + 1e-9;
    public double MinGainFreqMhz { get; init; }
    public double MaxGainFreqMhz { get; init; }
}

public sealed class ComplianceMetricWorstCase
{
    public SpecMetric Metric { get; init; }
    public string MetricName { get; init; } = "";
    public string RequirementText { get; init; } = "";
    public string ActualText { get; init; } = "";
    public double WorstMarginDb { get; init; }
    public bool Passed { get; init; }
    public int StateIndex { get; init; }
    public string StateName { get; init; } = "";
    public double TempC { get; init; }
    public double FreqMhz { get; init; }
    public double InputFreqMhz { get; init; }
}

public sealed class ComplianceMatrixConfig
{
    public int FreqSampleCount { get; set; } = 9;
    public List<double>? CustomTempsC { get; set; }
    public bool IncludeAllStates { get; set; } = true;
    public bool AutoTrackFilterBanks { get; set; } = true;
    public double TightMarginThresholdDb { get; set; } = 1.5;
}

public sealed class ComplianceMatrixResult
{
    public List<double> FreqPointsMhz { get; init; } = new();
    public List<double> TempCornersC { get; init; } = new();
    public List<(int Index, string Name)> States { get; init; } = new();
    public List<ComplianceCornerCell> Cells { get; init; } = new();
    public List<ComplianceFlatnessRow> FlatnessRows { get; init; } = new();
    public List<ComplianceMetricWorstCase> WorstByMetric { get; init; } = new();
    public ComplianceCornerCell? GlobalWorstCell { get; init; }
    public int TotalCorners => Cells.Count;
    public int PassCount { get; init; }
    public int TightCount { get; init; }
    public int FailCount { get; init; }
    public double PassRatePct => TotalCorners > 0 ? (PassCount + TightCount) * 100.0 / TotalCorners : 100.0;
    public bool OverallPassed => FailCount == 0 && FlatnessRows.All(r => r.Passed);
}

/// <summary>
/// Evaluates system specification compliance across the full 3D operating envelope:
/// Frequency band (including subband rules) x Temperature corners x Operating states.
/// </summary>
public static class ComplianceMatrixEngine
{
    public static ComplianceMatrixResult Evaluate(
        ChainProject project,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        ComplianceMatrixConfig? config = null)
    {
        var cfg = config ?? new ComplianceMatrixConfig();
        var sys = project.Config;
        bool isTx = sys.Direction == ChainDirection.Transmit;

        // 1. Resolve temperature corners
        var tempsC = ResolveTempCorners(sys, cfg.CustomTempsC);

        // 2. Resolve operating states
        var states = new List<(int Index, string Name)>();
        if (project.States.Count == 0)
        {
            states.Add((0, Pick("标称态", "Nominal")));
        }
        else if (cfg.IncludeAllStates)
        {
            for (int i = 0; i < project.States.Count; i++)
                states.Add((i, string.IsNullOrWhiteSpace(project.States[i].Name) ? $"S{i + 1}" : project.States[i].Name));
        }
        else
        {
            int idx = Math.Clamp(project.ActiveState, 0, project.States.Count - 1);
            states.Add((idx, project.States[idx].Name));
        }

        // 3. Resolve frequency grid (covering work band + subband rule boundaries)
        var baseEval = CascadeEngine.EvaluateChain(project, s2pMap);
        double nomRefFreq = isTx && double.IsFinite(baseEval.Summary.FinalFreqMhz) && baseEval.Summary.FinalFreqMhz > 0.0
            ? baseEval.Summary.FinalFreqMhz
            : sys.CenterFreqMhz;
        double fStart = sys.WorkFrequencyStartMhz is double ws && ws > 0.0 ? ws : Math.Max(nomRefFreq * 0.85, 1.0);
        double fStop = sys.WorkFrequencyStopMhz is double we && we > fStart ? we : Math.Max(nomRefFreq * 1.15, fStart + 10.0);
        var freqGrid = BuildFrequencyGrid(fStart, fStop, Math.Clamp(cfg.FreqSampleCount, 3, 25), sys.BandSpecRules);

        // Pre-clone a lightweight working project (omitting Variants/CustomDiagram/Baseline/MonteCarlo/PhaseNoise)
        // and reuse it across all corner evaluations so we never deep-clone the entire project inside the inner loop.
        var workProj = new ChainProject
        {
            Config = project.Config.Clone(),
            Stages = project.Stages.Select(s => s.Clone()).ToList(),
            States = project.States.Select(s => s.Clone()).ToList(),
            ActiveState = project.ActiveState
        };
        if (cfg.AutoTrackFilterBanks)
        {
            foreach (var st in workProj.Stages)
            {
                if (st.Kind == StageKind.SwitchFilterBank && st.FilterBank != null)
                    st.FilterBank.AutoSelectByFreq = true;
            }
            foreach (var stObj in workProj.States)
            {
                foreach (var st in workProj.Stages)
                {
                    if (st.Kind == StageKind.SwitchFilterBank)
                        stObj.StageChannelOverrides.Remove(st.Id);
                }
            }
        }

        // Snapshot nominal mixer settings & state fields so we can mutate workProj in-place per corner and restore cleanly
        var origCenterFreqMhz = workProj.Config.CenterFreqMhz;
        var origTempK = workProj.Config.TemperatureK;
        var origStateFreqs = workProj.States.Select(s => s.CenterFreqMhz).ToArray();
        var origStateTemps = workProj.States.Select(s => s.TemperatureK).ToArray();
        var origStateLoOverrides = workProj.States.Select(s => new Dictionary<string, double>(s.StageLoOverrides)).ToArray();
        var origMixerSpecs = workProj.Stages.Select(s => s.Mixer?.Clone()).ToArray();

        var allEvaluatedTemps = new SortedSet<double>(tempsC);
        var cells = new List<ComplianceCornerCell>(states.Count * tempsC.Count * freqGrid.Count);
        var flatnessRows = new List<ComplianceFlatnessRow>(states.Count * tempsC.Count);
        var worstMap = new Dictionary<SpecMetric, ComplianceMetricWorstCase>();
        int passCount = 0, tightCount = 0, failCount = 0;

        foreach (var (stateIdx, stateName) in states)
        {
            // Honor explicit temperature-pinned states (e.g. "Hot Corner (+85°C)") at their own temperature
            // instead of overriding them with conflicting cold/nominal temperatures.
            var stateTemps = (project.States.Count > 0 && stateIdx >= 0 && stateIdx < project.States.Count
                && project.States[stateIdx].TemperatureK is double pinnedTk && double.IsFinite(pinnedTk) && pinnedTk >= 1.0)
                ? new List<double> { Math.Round(pinnedTk - 273.15, 1) }
                : tempsC;
            foreach (double t in stateTemps) allEvaluatedTemps.Add(t);

            // In TX upconverting chains, locate the final active upconverter mixer for this state (aligned with CascadeEngine.SweepFrequency)
            int txTuneMixerIdx = -1;
            double txTuneMixerInMhz = 0.0;
            MixerMode txTuneMixerOrigMode = MixerMode.UpConvert;
            if (isTx)
            {
                workProj.Config.CenterFreqMhz = origCenterFreqMhz;
                workProj.Config.TemperatureK = origTempK;
                if (workProj.States.Count > 0)
                {
                    int sIdx0 = Math.Clamp(stateIdx, 0, workProj.States.Count - 1);
                    workProj.ActiveState = sIdx0;
                    workProj.States[sIdx0].CenterFreqMhz = origStateFreqs[sIdx0];
                    workProj.States[sIdx0].TemperatureK = origStateTemps[sIdx0];
                    workProj.States[sIdx0].StageLoOverrides = new Dictionary<string, double>(origStateLoOverrides[sIdx0]);
                }
                for (int mi = 0; mi < workProj.Stages.Count; mi++)
                {
                    if (origMixerSpecs[mi] != null) workProj.Stages[mi].Mixer = origMixerSpecs[mi]!.Clone();
                }
                var stateNomEval = CascadeEngine.EvaluateChain(workProj, s2pMap);
                for (int si = workProj.Stages.Count - 1; si >= 0; si--)
                {
                    if (si < stateNomEval.Stages.Count && !stateNomEval.Stages[si].Bypassed
                        && workProj.Stages[si].Mixer is { } mx && mx.Mode.IsUpConversion())
                    {
                        txTuneMixerIdx = si;
                        txTuneMixerInMhz = stateNomEval.Stages[si].FreqInMhz;
                        txTuneMixerOrigMode = mx.Mode;
                        break;
                    }
                }
            }

            foreach (double tempC in stateTemps)
            {
                double tempK = Math.Max(tempC + 273.15, 1.0);
                double minG = double.PositiveInfinity, maxG = double.NegativeInfinity;
                double minGFreq = freqGrid[0], maxGFreq = freqGrid[0];
                int feasibleGCount = 0;
                var cornerGainSamples = new List<(double FreqMhz, double GainDb)>(freqGrid.Count);

                foreach (double sweepFreqMhz in freqGrid)
                {
                    // Reset per-corner mutable mixer/state fields on the reused lightweight workspace
                    for (int mi = 0; mi < workProj.Stages.Count; mi++)
                    {
                        if (origMixerSpecs[mi] != null) workProj.Stages[mi].Mixer = origMixerSpecs[mi]!.Clone();
                    }
                    int sIdx = workProj.States.Count > 0 ? Math.Clamp(stateIdx, 0, workProj.States.Count - 1) : -1;
                    if (sIdx >= 0)
                    {
                        workProj.ActiveState = sIdx;
                        workProj.States[sIdx].StageLoOverrides = new Dictionary<string, double>(origStateLoOverrides[sIdx]);
                    }

                    double inputFreqMhz;
                    bool feasible = true;
                    if (isTx && txTuneMixerIdx >= 0)
                    {
                        // Hold IF input constant and retune the final active upconverter LO so RF_out = sweepFreqMhz
                        inputFreqMhz = (sIdx >= 0 && origStateFreqs[sIdx] is double sf && double.IsFinite(sf) && sf > 0.0)
                            ? sf
                            : origCenterFreqMhz;
                        var mx = workProj.Stages[txTuneMixerIdx].Mixer!;
                        if (sIdx >= 0) workProj.States[sIdx].StageLoOverrides.Remove(workProj.Stages[txTuneMixerIdx].Id);
                        double? solvedLo = SpurEngine.ComputeLoForTargetIf(txTuneMixerInMhz, sweepFreqMhz, txTuneMixerOrigMode);
                        if (solvedLo.HasValue)
                        {
                            mx.Mode = txTuneMixerOrigMode;
                            mx.AutoTrackLo = false;
                            mx.TargetIfMhz = sweepFreqMhz;
                            mx.LoFreqMhz = solvedLo.Value;
                        }
                        else
                        {
                            feasible = false;
                        }
                    }
                    else
                    {
                        inputFreqMhz = ResolveInputFreqForSweep(workProj, stateIdx, sweepFreqMhz, isTx, out feasible);
                    }

                    if (!feasible || !double.IsFinite(inputFreqMhz) || inputFreqMhz <= 0.0)
                    {
                        failCount++;
                        cells.Add(new ComplianceCornerCell
                        {
                            StateIndex = stateIdx,
                            StateName = stateName,
                            TempC = tempC,
                            FreqMhz = sweepFreqMhz,
                            InputFreqMhz = sweepFreqMhz,
                            IsFeasible = false,
                            WorstMarginDb = double.NegativeInfinity,
                            WorstMetricName = Pick("频率不可达", "Infeasible Freq"),
                            Status = ComplianceStatus.Infeasible
                        });
                        continue;
                    }

                    workProj.Config.CenterFreqMhz = inputFreqMhz;
                    workProj.Config.TemperatureK = tempK;
                    if (sIdx >= 0)
                    {
                        workProj.States[sIdx].CenterFreqMhz = inputFreqMhz;
                        workProj.States[sIdx].TemperatureK = tempK;
                    }

                    var eval = CascadeEngine.EvaluateChain(workProj, s2pMap);
                    var sum = eval.Summary;
                    double evalSpecFreq = isTx && double.IsFinite(sum.FinalFreqMhz) && sum.FinalFreqMhz > 0.0
                        ? sum.FinalFreqMhz
                        : sweepFreqMhz;
                    var targets = workProj.Config.ResolveTargetsAt(evalSpecFreq);

                    // Track in-band gain flatness (full band + per-subband)
                    if (double.IsFinite(sum.TotalGainDb))
                    {
                        feasibleGCount++;
                        cornerGainSamples.Add((evalSpecFreq, sum.TotalGainDb));
                        if (sum.TotalGainDb < minG) { minG = sum.TotalGainDb; minGFreq = evalSpecFreq; }
                        if (sum.TotalGainDb > maxG) { maxG = sum.TotalGainDb; maxGFreq = evalSpecFreq; }
                    }

                    // Evaluate fast spec checks (excluding slow spur/VSWR sweeps per cell)
                    var checks = EvaluateCornerSpecs(workProj, eval);
                    double worstMargin = double.PositiveInfinity;
                    string worstMetricName = Pick("全部达标", "All Pass");
                    SpecMetric? worstMetric = null;
                    bool anyFail = false;

                    foreach (var ck in checks)
                    {
                        double m = ParseSignedMargin(ck);
                        if (!ck.Passed) anyFail = true;
                        if (m < worstMargin)
                        {
                            worstMargin = m;
                            worstMetricName = ck.Name;
                            worstMetric = ck.Metric;
                        }
                        UpdateWorstMetric(worstMap, ck, m, stateIdx, stateName, tempC, sweepFreqMhz, inputFreqMhz);
                    }

                    if (!double.IsFinite(worstMargin)) worstMargin = 99.0;
                    var status = anyFail
                        ? ComplianceStatus.Fail
                        : (worstMargin < cfg.TightMarginThresholdDb ? ComplianceStatus.Tight : ComplianceStatus.Pass);
                    if (status == ComplianceStatus.Fail) failCount++;
                    else if (status == ComplianceStatus.Tight) tightCount++;
                    else passCount++;

                    cells.Add(new ComplianceCornerCell
                    {
                        StateIndex = stateIdx,
                        StateName = stateName,
                        TempC = tempC,
                        FreqMhz = sweepFreqMhz,
                        InputFreqMhz = inputFreqMhz,
                        BandRuleName = targets.MatchedBandName,
                        IsFeasible = true,
                        GainDb = sum.TotalGainDb,
                        NfDb = sum.TotalNfDb,
                        Iip3Dbm = sum.TotalIip3Dbm,
                        Oip3Dbm = sum.TotalOip3Dbm,
                        Op1dbDbm = sum.TotalOp1dbDbm,
                        OutputPowerDbm = sum.OutputPowerDbm,
                        SfdrDb = sum.SfdrDb,
                        DcPowerW = sum.TotalDcPowerW,
                        WorstMarginDb = worstMargin,
                        WorstMetricName = worstMetricName,
                        WorstMetric = worstMetric,
                        Status = status,
                        Checks = checks
                    });
                }

                if (feasibleGCount >= 2)
                {
                    var flatLimit = sys.TargetMaxGainFlatnessDb;
                    var flatRow = new ComplianceFlatnessRow
                    {
                        StateIndex = stateIdx,
                        StateName = stateName,
                        TempC = tempC,
                        MinGainDb = minG,
                        MaxGainDb = maxG,
                        LimitDb = flatLimit,
                        MinGainFreqMhz = minGFreq,
                        MaxGainFreqMhz = maxGFreq
                    };
                    flatnessRows.Add(flatRow);

                    if (flatLimit.HasValue)
                    {
                        double fm = flatLimit.Value - flatRow.FlatnessDb;
                        var inv = CultureInfo.InvariantCulture;
                        var flatItem = new SpecCheckItem
                        {
                            Metric = SpecMetric.GainFlatness,
                            Name = Pick("带内增益平坦度", "In-Band Gain Flatness"),
                            RequirementText = $"≤ {flatLimit.Value.ToString("0.00", inv)} dB",
                            ActualText = $"{flatRow.FlatnessDb.ToString("0.00", inv)} dB",
                            MarginText = $"{fm.ToString("+0.00;-0.00;0.00", inv)} dB",
                            Passed = flatRow.Passed
                        };
                        UpdateWorstMetric(worstMap, flatItem, fm, stateIdx, stateName, tempC, maxGFreq, maxGFreq);
                    }

                    // Also enforce per-subband MaxFlatnessDb rules when configured
                    if (sys.BandSpecRules != null)
                    {
                        foreach (var rule in sys.BandSpecRules)
                        {
                            if (rule == null || !rule.MaxFlatnessDb.HasValue || !double.IsFinite(rule.MaxFlatnessDb.Value)) continue;
                            double rMinG = double.PositiveInfinity, rMaxG = double.NegativeInfinity;
                            double rMinF = 0.0, rMaxF = 0.0;
                            int rCnt = 0;
                            foreach (var (fMhz, gDb) in cornerGainSamples)
                            {
                                if (!rule.Covers(fMhz)) continue;
                                rCnt++;
                                if (gDb < rMinG) { rMinG = gDb; rMinF = fMhz; }
                                if (gDb > rMaxG) { rMaxG = gDb; rMaxF = fMhz; }
                            }
                            if (rCnt < 2) continue;
                            string bLabel = string.IsNullOrWhiteSpace(rule.Name)
                                ? $"{rule.FreqStartMhz:0.#}-{rule.FreqStopMhz:0.#} MHz"
                                : rule.Name;
                            var subRow = new ComplianceFlatnessRow
                            {
                                StateIndex = stateIdx,
                                StateName = $"{stateName} [{bLabel}]",
                                TempC = tempC,
                                MinGainDb = rMinG,
                                MaxGainDb = rMaxG,
                                LimitDb = rule.MaxFlatnessDb.Value,
                                MinGainFreqMhz = rMinF,
                                MaxGainFreqMhz = rMaxF
                            };
                            flatnessRows.Add(subRow);

                            double sfm = rule.MaxFlatnessDb.Value - subRow.FlatnessDb;
                            var inv = CultureInfo.InvariantCulture;
                            var subItem = new SpecCheckItem
                            {
                                Metric = SpecMetric.GainFlatness,
                                Name = Pick($"带内增益平坦度 ({bLabel})", $"In-Band Gain Flatness ({bLabel})"),
                                RequirementText = $"≤ {rule.MaxFlatnessDb.Value.ToString("0.00", inv)} dB",
                                ActualText = $"{subRow.FlatnessDb.ToString("0.00", inv)} dB",
                                MarginText = $"{sfm.ToString("+0.00;-0.00;0.00", inv)} dB",
                                Passed = subRow.Passed
                            };
                            UpdateWorstMetric(worstMap, subItem, sfm, stateIdx, stateName, tempC, rMaxF, rMaxF);
                        }
                    }
                }
            }
        }

        var globalWorst = cells
            .OrderBy(c => c.IsFeasible ? 1 : 0)
            .ThenBy(c => c.WorstMarginDb)
            .FirstOrDefault();

        return new ComplianceMatrixResult
        {
            FreqPointsMhz = freqGrid,
            TempCornersC = allEvaluatedTemps.ToList(),
            States = states,
            Cells = cells,
            FlatnessRows = flatnessRows,
            WorstByMetric = worstMap.Values.OrderBy(w => w.Passed ? 1 : 0).ThenBy(w => w.WorstMarginDb).ToList(),
            GlobalWorstCell = globalWorst,
            PassCount = passCount,
            TightCount = tightCount,
            FailCount = failCount
        };
    }

    private static List<double> ResolveTempCorners(SystemConfig sys, List<double>? customTemps)
    {
        if (customTemps != null && customTemps.Count > 0)
            return customTemps.Where(double.IsFinite).Select(t => Math.Clamp(t, -100.0, 150.0)).Distinct().OrderBy(t => t).ToList();

        var list = new SortedSet<double>();
        double nomC = Math.Round(sys.TemperatureK - 273.15, 1);
        list.Add(nomC);
        if (sys.MinTemperatureC is double tMin && double.IsFinite(tMin)) list.Add(Math.Round(tMin, 1));
        if (sys.MaxTemperatureC is double tMax && double.IsFinite(tMax)) list.Add(Math.Round(tMax, 1));
        if (list.Count == 1)
        {
            // Default standard MIL/Industrial 3-corner envelope if user hasn't configured min/max temp yet
            list.Add(-40.0);
            list.Add(25.0);
            list.Add(85.0);
        }
        return list.ToList();
    }

    private static List<double> BuildFrequencyGrid(double fStart, double fStop, int count, List<BandSpecRule>? rules)
    {
        var pts = new SortedSet<double>();
        int n = Math.Max(count, 2);
        for (int i = 0; i < n; i++)
        {
            double f = fStart + (fStop - fStart) * i / (n - 1);
            pts.Add(Math.Round(f, 3));
        }
        if (rules != null)
        {
            foreach (var r in rules)
            {
                if (r == null) continue;
                double lo = Math.Min(r.FreqStartMhz, r.FreqStopMhz);
                double hi = Math.Max(r.FreqStartMhz, r.FreqStopMhz);
                if (lo >= fStart && lo <= fStop) pts.Add(Math.Round(lo, 3));
                if (hi >= fStart && hi <= fStop) pts.Add(Math.Round(hi, 3));
            }
        }
        return pts.ToList();
    }

    private static double ResolveInputFreqForSweep(ChainProject proj, int stateIdx, double targetFreqMhz, bool isTx, out bool feasible)
    {
        feasible = true;
        if (!isTx) return targetFreqMhz;
        // For TX chains with mixers, invert mixer frequency translations from RF output back to IF input
        double f = targetFreqMhz;
        var st = proj.States.Count > 0 ? proj.States[Math.Clamp(stateIdx, 0, proj.States.Count - 1)] : null;
        for (int i = proj.Stages.Count - 1; i >= 0; i--)
        {
            var stage = proj.Stages[i];
            bool bypassed = st != null && st.StageBypassOverrides.TryGetValue(stage.Id, out bool byp) ? byp : stage.Bypassed;
            if (bypassed || stage.Mixer == null) continue;
            if (stage.Mixer.AutoTrackLo)
                return proj.Config.CenterFreqMhz; // Tracked LO keeps IF constant while LO tracks RF output
            double lo = st != null && st.StageLoOverrides.TryGetValue(stage.Id, out double loOv) && loOv > 0.0
                ? loOv
                : stage.Mixer.LoFreqMhz;
            f = stage.Mixer.Mode switch
            {
                MixerMode.UpConvert => f - lo,
                MixerMode.UpConvertDiff => lo - f,
                MixerMode.HighSideDown => lo - f,
                MixerMode.LowSideDown => f + lo,
                _ => f
            };
            if (!double.IsFinite(f) || f <= 0.0)
            {
                feasible = false;
                return double.NaN;
            }
        }
        return f;
    }

    private static List<SpecCheckItem> EvaluateCornerSpecs(ChainProject proj, EvaluationResult eval)
    {
        // Fast corner evaluation reusing CascadeEngine.EvaluateSpecCompliance with spurEvaluated=true (skip slow per-cell spur sweep)
        var saved = proj.Config.TargetMaxSpurDbc;
        var savedVswr = proj.Config.TargetMaxVswr;
        proj.Config.TargetMaxSpurDbc = null;
        proj.Config.TargetMaxVswr = null;
        try
        {
            return CascadeEngine.EvaluateSpecCompliance(proj, eval, measuredMaxVswr: null, measuredWorstSpurDbc: null, spurEvaluated: true);
        }
        finally
        {
            proj.Config.TargetMaxSpurDbc = saved;
            proj.Config.TargetMaxVswr = savedVswr;
        }
    }

    private static double ParseSignedMargin(SpecCheckItem item)
    {
        if (item.MissingData) return item.Passed ? 99.0 : -99.0;
        if (item.MarginText.Contains('∞')) return 99.0;
        string cleaned = item.MarginText.Replace("dB", "").Replace("W", "").Trim();
        return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
            ? v
            : (item.Passed ? 10.0 : -10.0);
    }

    private static void UpdateWorstMetric(
        Dictionary<SpecMetric, ComplianceMetricWorstCase> map,
        SpecCheckItem ck,
        double margin,
        int stateIdx,
        string stateName,
        double tempC,
        double freqMhz,
        double inputFreqMhz)
    {
        if (!map.TryGetValue(ck.Metric, out var existing) || margin < existing.WorstMarginDb)
        {
            map[ck.Metric] = new ComplianceMetricWorstCase
            {
                Metric = ck.Metric,
                MetricName = ck.Name,
                RequirementText = ck.RequirementText,
                ActualText = ck.ActualText,
                WorstMarginDb = margin,
                Passed = ck.Passed,
                StateIndex = stateIdx,
                StateName = stateName,
                TempC = tempC,
                FreqMhz = freqMhz,
                InputFreqMhz = inputFreqMhz
            };
        }
    }
}
