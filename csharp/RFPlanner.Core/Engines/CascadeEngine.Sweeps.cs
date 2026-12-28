using System.Globalization;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;

namespace RFPlanner.Core.Engines;

public static partial class CascadeEngine
{
    /// <summary>
    /// Returns true if the chain is non-empty and NO non-bypassed active/nonlinear stage
    /// (Amplifier, Mixer, Limiter) is missing OIP3 data — i.e., a null cascade IIP3 genuinely
    /// represents an ideal linear passive/thru network rather than incomplete datasheet linearity data.
    /// </summary>
    public static bool IsConfirmedLinearPassiveChain(EvaluationResult eval)
    {
        if (eval.Stages.Count == 0) return false;
        foreach (var st in eval.Stages)
        {
            if (st.Bypassed) continue;
            if ((!st.Kind.IsPassive() || st.Kind == StageKind.Limiter) && !st.StageOip3Dbm.HasValue)
                return false;
        }
        return true;
    }

    /// <summary>Computes the worst in-band spur level (dBc) across all active (non-bypassed) mixers in the chain.</summary>
    public static (bool HasActiveMixer, double? WorstInBandDbc) ComputeWorstChainSpurDbc(
        ChainProject project,
        EvaluationResult eval,
        int maxOrder = 7,
        double? targetMaxSpurDbc = null)
    {
        var result = LocateWorstChainSpur(project, eval, maxOrder, targetMaxSpurDbc);
        return (result.HasActiveMixer, result.WorstInBandDbc);
    }

    public static (bool HasActiveMixer, double? WorstInBandDbc, int StageIndex) LocateWorstChainSpur(
        ChainProject project, EvaluationResult eval, int maxOrder, double? targetMaxSpurDbc)
    {
        int stageIndex = -1;
        bool hasActiveMixer = false;
        double? worst = null;
        int ord = Math.Clamp(maxOrder, 3, 9);
        for (int i = 0; i < project.Stages.Count && i < eval.Stages.Count; i++)
        {
            if (project.Stages[i].Mixer == null || eval.Stages[i].Bypassed) continue;
            hasActiveMixer = true;
            var scfg = SpurAnalysisConfig.FromChainMixer(project, eval, i);
            if (scfg == null) continue;
            scfg.MaxM = ord;
            scfg.MaxN = ord;
            scfg.MinDbcThreshold = SpurEngine.ComputeEvaluationMinDbcFloor(scfg.MinDbcThreshold, targetMaxSpurDbc);
            var sres = SpurEngine.AnalyzeSpurs(scfg, includeCleanWindows: false);
            if (sres.WorstInBandDbc.HasValue && (!worst.HasValue || sres.WorstInBandDbc.Value > worst.Value))
            {
                worst = sres.WorstInBandDbc;
                stageIndex = i;
            }
        }

        // Also check multi-stage cascaded spurs (upstream mixer products surviving interstage filters
        // and translating into a downstream mixer's output passband).
        if (hasActiveMixer)
        {
            var cascadedHits = SpurEngine.AnalyzeCascadedChainSpurs(project, eval, ord, targetMaxSpurDbc);
            if (cascadedHits.Count > 0 && (!worst.HasValue || cascadedHits[0].LevelDbc > worst.Value))
            {
                worst = cascadedHits[0].LevelDbc;
                stageIndex = cascadedHits[0].TargetStageIndex;
            }
        }
        return (hasActiveMixer, worst, stageIndex);
    }

    /// <summary>Evaluates all configured system requirement targets against the evaluated chain summary.</summary>
    public static List<SpecCheckItem> EvaluateSpecCompliance(
        ChainProject project,
        EvaluationResult eval,
        double? measuredMaxVswr = null,
        double? measuredWorstSpurDbc = null,
        bool spurEvaluated = false)
    {
        var cfg = project.Config;
        var sum = eval.Summary;
        var list = new List<SpecCheckItem>();

        bool hasActiveStages = eval.Stages.Any(s => !s.Bypassed);
        bool isConfirmedLinearPassive = IsConfirmedLinearPassiveChain(eval);
        bool hasIncompleteOip3 = sum.HasIncompleteOip3Data || (hasActiveStages && !isConfirmedLinearPassive);
        bool hasIncompleteOp1db = sum.HasIncompleteOp1dbData || eval.Stages.Any(s => !s.Bypassed && (!s.Kind.IsPassive() || s.Kind == StageKind.Limiter) && !s.StageOp1dbDbm.HasValue);
        bool isConfirmedNoCompLimit = eval.Stages.Count > 0 && !hasIncompleteOp1db;

        void AddCheck(
            SpecMetric metric,
            string name,
            double? target,
            double? actual,
            bool ge,
            string unit,
            string fmt = "0.00",
            bool nullMeansInfiniteLinear = false,
            bool requireCompleteOip3 = false,
            bool requireCompleteOp1db = false)
        {
            if (!target.HasValue) return;
            var inv = CultureInfo.InvariantCulture;
            string unitSuffix = string.IsNullOrEmpty(unit) ? "" : $" {unit}";
            string req = ge ? $"≥ {target.Value.ToString(fmt, inv)}{unitSuffix}" : $"≤ {target.Value.ToString(fmt, inv)}{unitSuffix}";
            if (requireCompleteOip3 && hasIncompleteOip3)
            {
                string missingOip3 = Loc.Get("Spec.MissingOip3");
                string actualTxt = actual.HasValue && double.IsFinite(actual.Value)
                    ? $"{actual.Value.ToString(fmt, inv)}{unitSuffix} ({missingOip3})"
                    : Loc.Format("Spec.UnknownMissing", missingOip3);
                list.Add(new SpecCheckItem { Metric = metric, MissingData = true, Name = name, RequirementText = req, ActualText = actualTxt, MarginText = Loc.Get("Spec.Incomplete"), Passed = false });
                return;
            }
            if (requireCompleteOp1db && hasIncompleteOp1db)
            {
                string missingOp1db = Loc.Get("Spec.MissingOp1db");
                string actualTxt = actual.HasValue && double.IsFinite(actual.Value)
                    ? $"{actual.Value.ToString(fmt, inv)}{unitSuffix} ({missingOp1db})"
                    : Loc.Format("Spec.UnknownMissing", missingOp1db);
                list.Add(new SpecCheckItem { Metric = metric, MissingData = true, Name = name, RequirementText = req, ActualText = actualTxt, MarginText = Loc.Get("Spec.Incomplete"), Passed = false });
                return;
            }
            if (!actual.HasValue || !double.IsFinite(actual.Value))
            {
                bool confirmedLinear = requireCompleteOp1db ? isConfirmedNoCompLimit : isConfirmedLinearPassive;
                if (nullMeansInfiniteLinear && confirmedLinear)
                {
                    list.Add(new SpecCheckItem { Metric = metric, Name = name, RequirementText = req, ActualText = Loc.Get("Spec.InfiniteLinear"), MarginText = "+∞", Passed = true });
                    return;
                }
                list.Add(new SpecCheckItem { Metric = metric, MissingData = true, Name = name, RequirementText = req, ActualText = "—", MarginText = "—", Passed = false });
                return;
            }
            double margin = ge ? actual.Value - target.Value : target.Value - actual.Value;
            bool pass = margin >= -1e-9;
            // Engineering rigor: difference between two dBm or dBc values is in dB; VSWR margin is dimensionless.
            string marginUnit = unit is "dBm" or "dBc" ? "dB" : (unit == ":1" ? "" : unit);
            string marginTxt = string.IsNullOrEmpty(marginUnit)
                ? margin.ToString("+0.00;-0.00;0.00", inv)
                : $"{margin.ToString("+0.00;-0.00;0.00", inv)} {marginUnit}";
            list.Add(new SpecCheckItem
            {
                Metric = metric,
                Name = name,
                RequirementText = req,
                ActualText = $"{actual.Value.ToString(fmt, inv)}{unitSuffix}",
                MarginText = marginTxt,
                Passed = pass
            });
        }

        // Engineering spec order: Gain(Min/Max) -> NF -> OP1dB -> Pout(TX) -> IIP3(RX) / OIP3(TX) -> VSWR -> Spur -> SFDR -> DC Power
        bool isTxDir = cfg.Direction == ChainDirection.Transmit;
        double specFreqMhz = isTxDir && double.IsFinite(sum.FinalFreqMhz) && sum.FinalFreqMhz > 0.0
            ? sum.FinalFreqMhz
            : sum.EffectiveFreqMhz;
        var effTargets = cfg.ResolveTargetsAt(specFreqMhz);
        AddCheck(SpecMetric.Gain, Loc.Get("Spec.Name.Gain"), effTargets.MinGainDb, sum.TotalGainDb, ge: true, "dB");
        AddCheck(SpecMetric.GainMax, AppLanguage.Pick("链路增益上限", "Max Cascade Gain"), effTargets.MaxGainDb, sum.TotalGainDb, ge: false, "dB");
        AddCheck(SpecMetric.NoiseFigure, Loc.Get("Spec.Name.Nf"), effTargets.MaxNfDb, sum.TotalNfDb, ge: false, "dB");
        AddCheck(SpecMetric.Compression, Loc.Get("Spec.Name.Op1db"), effTargets.MinOp1dbDbm, sum.TotalOp1dbDbm, ge: true, "dBm", nullMeansInfiniteLinear: true, requireCompleteOp1db: true);
        if (isTxDir)
            AddCheck(SpecMetric.Pout, Loc.Get("Spec.Name.Pout"), effTargets.MinPoutDbm, sum.OutputPowerDbm, ge: true, "dBm");
        if (isTxDir)
            AddCheck(SpecMetric.Oip3, Loc.Get("Spec.Name.Oip3"), effTargets.MinOip3Dbm, sum.TotalOip3Dbm, ge: true, "dBm", nullMeansInfiniteLinear: true, requireCompleteOip3: true);
        else
            AddCheck(SpecMetric.Iip3, Loc.Get("Spec.Name.Iip3"), effTargets.MinIip3Dbm, sum.TotalIip3Dbm, ge: true, "dBm", nullMeansInfiniteLinear: true, requireCompleteOip3: true);
        AddCheck(SpecMetric.Vswr, Loc.Get("Spec.Name.Vswr"), effTargets.MaxVswr, measuredMaxVswr, ge: false, "");

        if (cfg.TargetMaxSpurDbc.HasValue)
        {
            bool hasActiveMixer = false;
            for (int i = 0; i < project.Stages.Count && i < eval.Stages.Count; i++)
            {
                if (project.Stages[i].Mixer != null && !eval.Stages[i].Bypassed)
                {
                    hasActiveMixer = true;
                    break;
                }
            }
            if (hasActiveMixer)
            {
                double? worstSpur = spurEvaluated
                    ? measuredWorstSpurDbc
                    : ComputeWorstChainSpurDbc(
                        project,
                        eval,
                        Math.Clamp(project.AnalysisSettings?.SpurMaxOrder ?? 7, 3, 9),
                        cfg.TargetMaxSpurDbc).WorstInBandDbc;
                var inv = CultureInfo.InvariantCulture;
                string req = $"≤ {cfg.TargetMaxSpurDbc.Value.ToString("0.0", inv)} dBc";
                if (!worstSpur.HasValue)
                {
                    list.Add(new SpecCheckItem
                    {
                        Metric = SpecMetric.Spur,
                        Name = Loc.Get("Spec.Name.Spur"),
                        RequirementText = req,
                        ActualText = Loc.Get("Spec.NoInBandSpur"),
                        MarginText = Loc.Get("Spec.Clean"),
                        Passed = true
                    });
                }
                else
                {
                    double margin = cfg.TargetMaxSpurDbc.Value - worstSpur.Value;
                    bool pass = SpurEngine.IsSpurPassing(worstSpur.Value, cfg.TargetMaxSpurDbc.Value);
                    list.Add(new SpecCheckItem
                    {
                        Metric = SpecMetric.Spur,
                        Name = Loc.Get("Spec.Name.Spur"),
                        RequirementText = req,
                        ActualText = $"{worstSpur.Value.ToString("0.0", inv)} dBc",
                        MarginText = $"{margin.ToString("+0.0;-0.0;0.0", inv)} dB",
                        Passed = pass
                    });
                }
            }
        }

        AddCheck(SpecMetric.Sfdr, Loc.Get("Spec.Name.Sfdr"), effTargets.MinSfdrDb, sum.SfdrDb, ge: true, "dB", nullMeansInfiniteLinear: true, requireCompleteOip3: true);
        AddCheck(SpecMetric.DcPower, Loc.Get("Spec.Name.Dc"), effTargets.MaxDcPowerW, sum.TotalDcPowerW, ge: false, "W");
        return list;
    }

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

    public static List<EvaluationResult> EvaluateAllStates(ChainProject project, IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null)
    {
        if (project.States.Count == 0)
            return new List<EvaluationResult> { EvaluateState(project, null, null, s2pMap) };

        var list = new List<EvaluationResult>(project.States.Count);
        for (int i = 0; i < project.States.Count; i++)
            list.Add(EvaluateState(project, i, null, s2pMap));
        return list;
    }

    public static List<BriefBlock> BuildBriefBlocks(EvaluationResult eval)
    {
        var blocks = new List<BriefBlock>();
        int i = 0;
        while (i < eval.Stages.Count)
        {
            string groupName = string.IsNullOrWhiteSpace(eval.Stages[i].Group)
                ? AppLanguage.Pick("未分组模块", "Ungrouped")
                : eval.Stages[i].Group;
            int start = i;
            while (i < eval.Stages.Count)
            {
                string cur = string.IsNullOrWhiteSpace(eval.Stages[i].Group)
                    ? AppLanguage.Pick("未分组模块", "Ungrouped")
                    : eval.Stages[i].Group;
                if (cur != groupName) break;
                i++;
            }

            double gainDbAcc = 0.0;
            double gainLin = 1.0;
            double nfLin = 1.0;
            var names = new List<string>(i - start);
            bool hasMixer = false;
            bool hasWarning = false;

            for (int k = start; k < i; k++)
            {
                var s = eval.Stages[k];
                names.Add(s.Name);
                double f = DbToLin(s.StageNfDb);
                if (k == start) nfLin = f;
                else nfLin += (f - 1.0) / Math.Max(gainLin, 1e-300);
                gainDbAcc += s.StageGainDb;
                gainLin = DbToLin(gainDbAcc);
                if (s.Kind == StageKind.Mixer && !s.Bypassed) hasMixer = true;
                if (s.Status != LevelStatus.Normal || !string.IsNullOrEmpty(s.ArchitectureWarning)) hasWarning = true;
            }

            blocks.Add(new BriefBlock
            {
                GroupName = groupName,
                StageCount = i - start,
                StageNames = names,
                BlockGainDb = gainDbAcc,
                BlockNfDb = LinToDb(nfLin),
                FreqInMhz = eval.Stages[start].FreqInMhz,
                FreqOutMhz = eval.Stages[i - 1].FreqOutMhz,
                PoutDbm = eval.Stages[i - 1].PoutDbm,
                HasMixer = hasMixer,
                HasWarning = hasWarning
            });
        }
        return blocks;
    }

    public static List<PinSweepPoint> SweepInputPower(
        ChainProject project,
        double pinStartDbm,
        double pinStopDbm,
        int steps,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        bool includeExactIp1db = false)
    {
        var eval = EvaluateChain(project, s2pMap);
        var s = eval.Summary;
        int n = Math.Max(steps, 1);
        double pLo = Math.Min(pinStartDbm, pinStopDbm);
        double pHi = Math.Max(pinStartDbm, pinStopDbm);
        double dp = (n <= 1 || Math.Abs(pHi - pLo) < 1e-12) ? 0.0 : (pHi - pLo) / (n - 1);

        // When EnableCompressionPropagation is enabled, propagate strictly stage-by-stage with the exact same
        // per-stage Rapp & hard-limiter law as CascadeEngine.EvaluateState (0.000 dB parity with Cascade & Excel).
        // When EnableCompressionPropagation is disabled (small-signal cascade mode), partition into limiter-delimited
        // segments so PinSweep passes cleanly through 1.0 dB compression at system IP1dB while honoring mid-chain limiters.
        bool clampLimiters = project.Config.EnableLimiterClamping;
        bool stageByStage = project.Config.EnableCompressionPropagation;
        var stepsList = new List<(bool IsLimiter, StageKind Kind, double GainDb, double? Op1dbDbm, double? Oip3Dbm)>();
        if (stageByStage)
        {
            foreach (var st in eval.Stages)
            {
                if (st.Bypassed) continue;
                bool isLim = clampLimiters && st.Kind == StageKind.Limiter && st.StageOp1dbDbm.HasValue;
                stepsList.Add((isLim, st.Kind, st.StageGainDb, st.StageOp1dbDbm, st.StageOip3Dbm));
            }
        }
        else
        {
            double segGainLin = 1.0, segInvIp1Acc = 0.0, segIip3CohAcc = 0.0, segIip3RssAcc = 0.0;
            bool segHasStages = false;

            void FlushSegment()
            {
                if (!segHasStages) return;
                double segGainDb = LinToDb(segGainLin);
                double? segOp1 = segInvIp1Acc > 0.0 ? LinToDb(1.0 / segInvIp1Acc) + segGainDb - 1.0 : null;
                double? segIip3 = project.Config.Iip3Method switch
                {
                    Iip3Method.CoherentVoltage when segIip3CohAcc > 0.0 => LinToDb(1.0 / segIip3CohAcc),
                    Iip3Method.NonCoherentPower when segIip3RssAcc > 0.0 => LinToDb(1.0 / Math.Sqrt(segIip3RssAcc)),
                    _ => null
                };
                double? segOip3 = segIip3.HasValue ? segIip3.Value + segGainDb : null;
                stepsList.Add((false, StageKind.Amplifier, segGainDb, segOp1, segOip3));
                segGainLin = 1.0;
                segInvIp1Acc = 0.0;
                segIip3CohAcc = 0.0;
                segIip3RssAcc = 0.0;
                segHasStages = false;
            }

            foreach (var st in eval.Stages)
            {
                if (st.Bypassed) continue;
                if (clampLimiters && st.Kind == StageKind.Limiter && st.StageOp1dbDbm.HasValue)
                {
                    FlushSegment();
                    stepsList.Add((true, StageKind.Limiter, st.StageGainDb, st.StageOp1dbDbm, st.StageOip3Dbm));
                    continue;
                }
                double gLin = DbToLin(st.StageGainDb);
                if (st.StageOp1dbDbm.HasValue)
                {
                    double ip1Mw = DbToLin(st.StageOp1dbDbm.Value + 1.0) / Math.Max(gLin, 1e-30);
                    segInvIp1Acc += segGainLin / Math.Max(ip1Mw, 1e-30);
                }
                if (st.StageOip3Dbm.HasValue)
                {
                    double iip3Mw = DbToLin(st.StageOip3Dbm.Value) / Math.Max(gLin, 1e-30);
                    double term = segGainLin / Math.Max(iip3Mw, 1e-30);
                    segIip3CohAcc += term;
                    segIip3RssAcc += term * term;
                }
                segGainLin *= gLin;
                segHasStages = true;
            }
            FlushSegment();
        }

        bool coherentIm3 = project.Config.Iip3Method == Iip3Method.CoherentVoltage;
        var pinGrid = new List<double>(n + 1);
        for (int i = 0; i < n; i++) pinGrid.Add(pLo + i * dp);
        // B-P1-04: Optionally inject exact system IP1dB into the sweep grid so the P1dB marker sits at exact 1 dB compression
        if (includeExactIp1db && s.TotalIp1dbDbm is double exactIp1 && double.IsFinite(exactIp1)
            && exactIp1 > pLo + 1e-6 && exactIp1 < pHi - 1e-6
            && !pinGrid.Any(p => Math.Abs(p - exactIp1) < 1e-4))
        {
            pinGrid.Add(exactIp1);
            pinGrid.Sort();
        }

        var pts = new List<PinSweepPoint>(pinGrid.Count);
        for (int i = 0; i < pinGrid.Count; i++)
        {
            double pin = pinGrid[i];
            double poutLin = pin + s.TotalGainDb;
            double curP = pin;
            double curIm3PowMw = 0.0;
            double curIm3Volt = 0.0;
            bool hasIm3 = false;

            for (int k = 0; k < stepsList.Count; k++)
            {
                var step = stepsList[k];
                double prevP = curP;
                double stageLinOut = prevP + step.GainDb;
                double stageCompOut = ComputeStageCompressedOutputDbm(
                    step.Kind, stageLinOut, step.Op1dbDbm, clampLimiters, enableCompression: true, out bool limClamped);

                // Propagate upstream IM3 with actual compressed stage/segment gain so saturated downstream stages never amplify IM3 linearly.
                double effGainLin = DbToLin(stageCompOut - prevP);
                curIm3PowMw *= effGainLin;
                curIm3Volt *= Math.Sqrt(Math.Max(effGainLin, 0.0));

                if (step.IsLimiter && step.Op1dbDbm.HasValue)
                {
                    double overdriveDb = stageLinOut - step.Op1dbDbm.Value;
                    double clampMaxMw = DbToLin(stageCompOut);
                    double localMw = step.Oip3Dbm.HasValue
                        ? Math.Min(DbToLin(3.0 * stageCompOut - 2.0 * step.Oip3Dbm.Value), clampMaxMw)
                        : 0.0;
                    bool hasLocal = step.Oip3Dbm.HasValue;
                    if (overdriveDb > 0.0)
                    {
                        double odExcess = DbToLin(Math.Min(overdriveDb, 100.0)) - 1.0;
                        double wClip = double.IsFinite(odExcess)
                            ? (odExcess * odExcess) / (1.0 + odExcess * odExcess)
                            : 1.0;
                        localMw += DbToLin(stageCompOut - 9.5) * wClip;
                        hasLocal = true;
                    }
                    if (hasLocal && localMw > 0.0)
                    {
                        curIm3PowMw += localMw;
                        curIm3Volt += Math.Sqrt(Math.Max(localMw, 0.0));
                        hasIm3 = true;
                    }
                    if (hasIm3 && (limClamped || overdriveDb > 0.0))
                    {
                        double clampMaxV = Math.Sqrt(clampMaxMw);
                        curIm3PowMw = Math.Min(curIm3PowMw, clampMaxMw);
                        curIm3Volt = Math.Min(curIm3Volt, clampMaxV);
                    }
                }
                else
                {
                    if (step.Oip3Dbm.HasValue)
                    {
                        double localIm3Dbm = Math.Min(3.0 * stageLinOut - 2.0 * step.Oip3Dbm.Value, stageCompOut);
                        double localMw = DbToLin(localIm3Dbm);
                        curIm3PowMw += localMw;
                        curIm3Volt += Math.Sqrt(Math.Max(localMw, 0.0));
                        hasIm3 = true;
                    }
                    if (hasIm3 && step.Op1dbDbm.HasValue)
                    {
                        double maxMw = DbToLin(stageCompOut);
                        double maxV = Math.Sqrt(maxMw);
                        curIm3PowMw = Math.Min(curIm3PowMw, maxMw);
                        curIm3Volt = Math.Min(curIm3Volt, maxV);
                    }
                }
                curP = stageCompOut;
            }

            double poutComp = stepsList.Count > 0 ? curP : poutLin;
            double totalIm3Mw = coherentIm3 ? curIm3Volt * curIm3Volt : curIm3PowMw;
            double? im3Out = hasIm3
                ? Math.Min(10.0 * Math.Log10(Math.Max(totalIm3Mw, 1e-200)), poutComp + 2.0)
                : null;
            double snrOut = poutComp - s.OutputNoiseFloorDbm;
            double? im3Supp = im3Out.HasValue ? poutComp - im3Out.Value : null;

            pts.Add(new PinSweepPoint
            {
                PinDbm = pin,
                PoutLinearDbm = poutLin,
                PoutCompressedDbm = poutComp,
                Im3OutDbm = im3Out,
                NoiseOutDbm = s.OutputNoiseFloorDbm,
                SnrOutDb = snrOut,
                Im3SuppressionDbc = im3Supp
            });
        }
        return pts;
    }

    /// <summary>
    /// Sweeps a tunable attenuator (DSA/VVA) from 0 to maxAttenDb to evaluate the classic RF AGC trade-off
    /// between Cascade NF, System IIP3, SFDR, and Gain (ADIsimRF / Keysight SystemVue style).
    /// Only a null stageIdx requests auto-selection. An unavailable explicit target returns no points.
    /// </summary>
    public static (int StageIndex, string StageLabel, List<AgcSweepPoint> Points) SweepAttenuation(
        ChainProject project,
        int? stageIdx = null,
        double maxAttenDb = 30.0,
        int steps = 31,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        bool useDiscreteDsaSteps = false)
    {
        var baseEval = EvaluateChain(project, s2pMap);
        bool IsCandidate(int idx) => idx >= 0 && idx < project.Stages.Count
            && project.Stages[idx].Kind == StageKind.Attenuator && !baseEval.Stages[idx].Bypassed;
        int targetIdx = stageIdx ?? -1;
        if (!stageIdx.HasValue)
        {
            // Prefer the first active DSA/VVA, falling back to the first active fixed attenuator.
            for (int i = 0; i < project.Stages.Count; i++)
            {
                if (!IsCandidate(i)) continue;
                if (targetIdx < 0) targetIdx = i;
                if (!project.Stages[i].IsTunableAttenuator()) continue;
                targetIdx = i;
                break;
            }
        }

        if (!IsCandidate(targetIdx))
            return (-1, "", new List<AgcSweepPoint>());

        var origStage = project.Stages[targetIdx];
        string label = $"S{targetIdx + 1} {origStage.Name} ({origStage.PartNumber})";
        int n = Math.Max(steps, 2);
        double hi = Math.Clamp(maxAttenDb, 1.0, 90.0);
        var attenGrid = new List<double>();
        if (useDiscreteDsaSteps && origStage.EffectiveAttenuatorType() == AttenuatorType.Dsa)
        {
            double dsaStep = origStage.EffectiveAttenStepDb();
            if (double.IsFinite(dsaStep) && dsaStep >= 0.05)
            {
                int count = (int)Math.Floor(hi / dsaStep + 1e-9) + 1;
                if (count >= 2)
                {
                    // B-P1-05: Never fall back to illegal fractional DSA steps when count > 256;
                    // subsample strictly on integer hardware step indices and always include the top legal step.
                    int stride = count <= 256 ? 1 : (int)Math.Ceiling((count - 1) / 120.0);
                    for (int i = 0; i < count; i += stride)
                        attenGrid.Add(Math.Round(i * dsaStep, 4));
                    double lastLegal = Math.Round((count - 1) * dsaStep, 4);
                    if (attenGrid.Count == 0 || Math.Abs(attenGrid[^1] - lastLegal) > 1e-6)
                        attenGrid.Add(lastLegal);
                }
            }
        }
        bool isVva = origStage.EffectiveAttenuatorType() == AttenuatorType.Vva;
        VvaCurveSpec? vvaCurve = isVva ? origStage.EffectiveVvaCurve() : null;
        if (attenGrid.Count < 2)
        {
            double loAtt = 0.0;
            double hiAtt = hi;
            if (vvaCurve != null)
            {
                var (_, _, minA, maxA) = vvaCurve.Bounds();
                if (maxA > minA + 0.25)
                {
                    loAtt = minA;
                    hiAtt = Math.Min(hi, maxA);
                    if (hiAtt <= loAtt + 0.25) hiAtt = maxA;
                }
            }
            double step = (hiAtt - loAtt) / (n - 1);
            for (int i = 0; i < n; i++)
                attenGrid.Add(Math.Round(loAtt + i * step, 4));
        }

        var work = project.Clone();
        var workStage = work.Stages[targetIdx];
        // Prevent any attached multi-frequency table from overwriting the swept attenuation value.
        workStage.FreqParamTable = null;
        OperatingState? workState = work.States.Count > 0
            ? work.States[Math.Clamp(work.ActiveState, 0, work.States.Count - 1)]
            : null;
        if (workState != null)
        {
            workState.StageGainDeltas.Remove(workStage.Id);
            workState.StageNfDeltas.Remove(workStage.Id);
        }

        IReadOnlyDictionary<string, Touchstone2Port>? sweepS2p = s2pMap;
        if (s2pMap != null && s2pMap.ContainsKey(workStage.Id))
        {
            var filtered = new Dictionary<string, Touchstone2Port>(s2pMap);
            filtered.Remove(workStage.Id);
            sweepS2p = filtered;
        }

        double origGainDb = Math.Min(workStage.GainDb, 0.0);
        double? origOip3 = workStage.Oip3Dbm;
        double? origOip2 = workStage.Oip2Dbm;
        double? origOp1 = workStage.Op1dbDbm;

        var pts = new List<AgcSweepPoint>(attenGrid.Count);
        for (int i = 0; i < attenGrid.Count; i++)
        {
            double att = attenGrid[i];
            double deltaG = (-att) - origGainDb;
            workStage.GainDb = -att;
            workStage.NfDb = att;
            if (workStage.IsInputReferredNonlinear())
            {
                workStage.Oip3Dbm = origOip3.HasValue ? origOip3.Value + deltaG : null;
                workStage.Oip2Dbm = origOip2.HasValue ? origOip2.Value + deltaG : null;
                if (workStage.Kind != StageKind.Limiter)
                    workStage.Op1dbDbm = origOp1.HasValue ? origOp1.Value + deltaG : null;
            }
            var sum = EvaluateChain(work, sweepS2p).Summary;
            pts.Add(new AgcSweepPoint
            {
                AttenuationDb = att,
                ControlVoltageV = vvaCurve != null ? Math.Round(vvaCurve.SolveVoltageForAttenDb(att), 3) : null,
                TotalGainDb = sum.TotalGainDb,
                TotalNfDb = sum.TotalNfDb,
                TotalIip3Dbm = sum.TotalIip3Dbm,
                TotalOip3Dbm = sum.TotalOip3Dbm,
                SfdrDb = sum.SfdrDb,
                OutputPowerDbm = sum.OutputPowerDbm,
                SensitivityDbm = sum.SensitivityDbm,
                PaePct = sum.PaePct
            });
        }
        return (targetIdx, label, pts);
    }

    /// <summary>
    /// Sweeps RF center frequency across [startMhz, stopMhz] to plot broadband Gain(f), NF(f), and IIP3(f).
    /// Automatically switches SwitchFilterBank channels (when AutoSelectByFreq is enabled), tracks AutoTrackLo mixers,
    /// and incorporates frequency-dependent S21(f) deltas from any attached measured Touchstone .s2p files.
    /// </summary>
    public static List<FreqSweepPoint> SweepFrequency(
        ChainProject project,
        double startMhz,
        double stopMhz,
        int steps = 41,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        bool autoTrackFilterBanks = true,
        bool includeBehavioralTilt = false,
        bool? txSweepOutputBand = null)
    {
        int n = Math.Max(steps, 2);
        double fLo = Math.Max(Math.Min(startMhz, stopMhz), 1e-3);
        double fHi = Math.Max(Math.Max(startMhz, stopMhz), fLo + 1e-3);
        double df = (fHi - fLo) / (n - 1);

        var nomEval = EvaluateChain(project, s2pMap);
        var nomStageCenters = nomEval.Stages.Select(st => st.FreqInMhz).ToArray();
        double nomBwMhz = Math.Max(nomEval.Summary.EffectiveBandwidthMhz, 1.0);

        var work = project.Clone();
        if (work.States.Count == 0)
        {
            work.States.Add(OperatingState.Nominal("st-sweep", AppLanguage.Pick("标称态", "Nominal")));
            work.ActiveState = 0;
        }
        int activeIdx = Math.Clamp(work.ActiveState, 0, work.States.Count - 1);
        bool useS2p = work.Config.FollowS2pInCascade && s2pMap != null && s2pMap.Count > 0;
        if (autoTrackFilterBanks)
        {
            foreach (var st in work.Stages)
            {
                if (st.Kind == StageKind.SwitchFilterBank)
                {
                    st.EnsureFilterBank().AutoSelectByFreq = true;
                    work.States[activeIdx].StageChannelOverrides.Remove(st.Id);
                }
            }
        }
        else
        {
            // B-P1-03: In locked-state sweep mode, pin every active SwitchFilterBank to its nominal operating channel
            // so AutoSelectByFreq does not silently hop bands during broadband frequency sweeps.
            for (int si = 0; si < work.Stages.Count && si < nomEval.Stages.Count; si++)
            {
                var st = work.Stages[si];
                if (st.Kind != StageKind.SwitchFilterBank || nomEval.Stages[si].Bypassed) continue;
                var fb = st.EnsureFilterBank();
                fb.AutoSelectByFreq = false;
                if (!nomEval.Stages[si].SfbAllDisabled && nomEval.Stages[si].ActiveSfbChannelIndex >= 0)
                    work.States[activeIdx].StageChannelOverrides[st.Id] = nomEval.Stages[si].ActiveSfbChannelIndex;
            }
        }
        var baseGains = work.Stages.Select(s => s.GainDb).ToArray();
        var baseNfs = work.Stages.Select(s => s.NfDb).ToArray();
        var baseStateGainDeltas = new Dictionary<string, double>(work.States[activeIdx].StageGainDeltas);

        // In TX upconverting chains, sweeping the RF output band holds IF input constant
        // and retunes the final active upconverter LO so post-mixer RF filters/SFBs/PAs evaluate at RF_out = f.
        int txTuneMixerIdx = -1;
        double txTuneMixerInMhz = 0.0;
        MixerMode txTuneMixerOrigMode = MixerMode.UpConvert;
        bool useTxOutputSweep = txSweepOutputBand ?? (work.Config.Direction == ChainDirection.Transmit
            && nomEval.Summary.FinalFreqMhz > nomEval.Summary.EffectiveFreqMhz + 1.0
            && (fHi > nomEval.Summary.EffectiveFreqMhz + Math.Max(nomBwMhz * 1.5, 50.0)
                || (fLo <= nomEval.Summary.FinalFreqMhz && fHi >= nomEval.Summary.FinalFreqMhz && Math.Abs(0.5 * (fLo + fHi) - nomEval.Summary.FinalFreqMhz) < Math.Abs(0.5 * (fLo + fHi) - nomEval.Summary.EffectiveFreqMhz))));
        if (work.Config.Direction == ChainDirection.Transmit && useTxOutputSweep)
        {
            for (int si = work.Stages.Count - 1; si >= 0; si--)
            {
                if (si < nomEval.Stages.Count && !nomEval.Stages[si].Bypassed
                    && work.Stages[si].Mixer is { } mx && mx.Mode.IsUpConversion())
                {
                    txTuneMixerIdx = si;
                    txTuneMixerInMhz = nomEval.Stages[si].FreqInMhz;
                    txTuneMixerOrigMode = mx.Mode;
                    break;
                }
            }
        }

        var pts = new List<FreqSweepPoint>(n);
        for (int i = 0; i < n; i++)
        {
            double f = fLo + i * df;
            bool txPointInfeasible = false;
            if (txTuneMixerIdx >= 0)
            {
                var mx = work.Stages[txTuneMixerIdx].Mixer!;
                work.States[activeIdx].StageLoOverrides.Remove(work.Stages[txTuneMixerIdx].Id);
                double? solvedLo = SpurEngine.ComputeLoForTargetIf(txTuneMixerInMhz, f, txTuneMixerOrigMode);
                mx.Mode = txTuneMixerOrigMode;
                mx.AutoTrackLo = false;
                mx.TargetIfMhz = f;
                if (solvedLo.HasValue)
                {
                    mx.LoFreqMhz = solvedLo.Value;
                }
                else
                {
                    // Never silently switch architecture (e.g. Low-LO -> High-LO UpConvertDiff);
                    // keep the configured MixerMode and flag this sweep point as architecturally infeasible.
                    txPointInfeasible = true;
                }
            }
            else if (activeIdx > 0) work.States[activeIdx].CenterFreqMhz = f;
            else
            {
                work.Config.CenterFreqMhz = f;
                work.States[0].CenterFreqMhz = null;
            }

            // Restore base stage gains/NFs & state deltas before applying per-frequency behavioral responses
            for (int si = 0; si < work.Stages.Count; si++)
            {
                work.Stages[si].GainDb = baseGains[si];
                work.Stages[si].NfDb = baseNfs[si];
            }
            work.States[activeIdx].StageGainDeltas.Clear();
            foreach (var kv in baseStateGainDeltas)
                work.States[activeIdx].StageGainDeltas[kv.Key] = kv.Value;

            bool needsBehavioralPass = work.Stages.Any(st =>
                (st.Kind == StageKind.SwitchFilterBank || !useS2p || !s2pMap!.TryGetValue(st.Id, out var tsF) || tsF.Points.Count == 0)
                && (st.Kind == StageKind.Filter
                    && (st.FilterPassbandStartMhz.HasValue || st.FilterPassbandStopMhz.HasValue || st.FilterStopbandBands.Count > 0)
                    || (includeBehavioralTilt && st.Kind is StageKind.Equalizer or StageKind.Cable or StageKind.SwitchFilterBank)));

            if (needsBehavioralPass)
            {
                // Establish local stage input frequencies first so post-mixer IF stages evaluate at IF(f)
                var freqFlow = EvaluateState(work, activeIdx, null, s2pMap, forceApplyS2p: false);
                for (int si = 0; si < work.Stages.Count && si < freqFlow.Stages.Count; si++)
                {
                    var st = work.Stages[si];
                    if (st.Kind != StageKind.SwitchFilterBank && useS2p && s2pMap!.TryGetValue(st.Id, out var tsF) && tsF.Points.Count > 0) continue;

                    double localFreqMhz = freqFlow.Stages[si].FreqInMhz;
                    double prevDelta = work.States[activeIdx].StageGainDeltas.TryGetValue(st.Id, out double pd) ? pd : 0.0;
                    if (st.Kind == StageKind.Filter
                        && (st.FilterPassbandStartMhz.HasValue || st.FilterPassbandStopMhz.HasValue || st.FilterStopbandBands.Count > 0)
                        && !st.FilterApplyOutOfBandRejection)
                    {
                        double rollOffDb = SParamEngine.ComputeStageFilterDeltaDb(localFreqMhz, st, localFreqMhz, nomBwMhz);
                        if (rollOffDb < 0.0)
                            work.States[activeIdx].StageGainDeltas[st.Id] = prevDelta + rollOffDb;
                    }
                    else if (includeBehavioralTilt && st.Kind == StageKind.Equalizer)
                    {
                        double refCenter = si < nomStageCenters.Length ? nomStageCenters[si] : localFreqMhz;
                        double refSpan = Math.Max(Math.Max(refCenter * 1.4, nomBwMhz * 4.0), 1000.0);
                        double norm = Math.Clamp((localFreqMhz - refCenter) / refSpan, -1.0, 1.0);
                        work.States[activeIdx].StageGainDeltas[st.Id] = prevDelta + st.EqualizerSlopeDb * norm;
                    }
                    else if (includeBehavioralTilt && st.Kind == StageKind.Cable)
                    {
                        double refCenter = si < nomStageCenters.Length ? nomStageCenters[si] : localFreqMhz;
                        double effBaseGain = Math.Min(baseGains[si] + prevDelta, 0.0);
                        double deltaDb = -Math.Max(-effBaseGain, 0.0) * Math.Clamp(Math.Sqrt(localFreqMhz / Math.Max(refCenter, 1e-4)) - 1.0, -0.8, 1.5);
                        work.States[activeIdx].StageGainDeltas[st.Id] = prevDelta + deltaDb;
                    }
                    else if (includeBehavioralTilt && st.Kind == StageKind.SwitchFilterBank)
                    {
                        var fb = st.EnsureFilterBank();
                        int? chOv = work.States[activeIdx].StageChannelOverrides.TryGetValue(st.Id, out int ov) ? ov : null;
                        var (_, ch, _, allDis) = fb.Resolve(localFreqMhz, chOv);
                        if (!allDis && ch != null && !ch.IsThru && !fb.ApplyOutOfBandRejection)
                        {
                            double slopeDb = SParamEngine.ComputeChannelFilterSlope(localFreqMhz, ch);
                            if (slopeDb < -1e-6)
                                work.States[activeIdx].StageGainDeltas[st.Id] = prevDelta + slopeDb;
                        }
                    }
                }
            }

            var ev = EvaluateState(work, activeIdx, null, s2pMap, forceApplyS2p: false);
            var sum = ev.Summary;
            string? bandSummary = null;
            var sfb = ev.Stages.FirstOrDefault(x => !x.Bypassed && x.Kind == StageKind.SwitchFilterBank && !string.IsNullOrEmpty(x.ActiveSfbChannelName));
            if (sfb != null) bandSummary = $"{sfb.ActiveSfbChannelName} ({sfb.ActiveSfbChannelRange})";

            pts.Add(new FreqSweepPoint
            {
                ArchitectureWarningCount = txPointInfeasible ? Math.Max(sum.ArchitectureWarningCount, 1) : sum.ArchitectureWarningCount,
                IsFeasible = !txPointInfeasible,
                FreqMhz = f,
                ActualFreqMhz = txPointInfeasible ? sum.FinalFreqMhz : f,
                InfeasibleReason = txPointInfeasible
                    ? AppLanguage.Pick("当前混频架构无法实现该输出频点（无有效 LO 解）", "Target output frequency infeasible for configured mixer mode (no valid LO)")
                    : null,
                TotalGainDb = sum.TotalGainDb,
                TotalNfDb = sum.TotalNfDb,
                TotalIip3Dbm = sum.TotalIip3Dbm,
                TotalOip3Dbm = sum.TotalOip3Dbm,
                SfdrDb = sum.SfdrDb,
                OutputPowerDbm = sum.OutputPowerDbm,
                PaePct = sum.PaePct,
                ActiveBandSummary = bandSummary
            });
        }
        return pts;
    }

    /// <summary>Half-card drag-reorder target index without off-by-one shifts or oscillation.</summary>
    public static int NormalizeDragReorderTarget(int fromIdx, int hoveredIdx, bool before, int len)
    {
        if (len <= 0) return 0;
        int rawSlot = before ? hoveredIdx : hoveredIdx + 1;
        int adjusted = fromIdx < rawSlot ? Math.Max(rawSlot - 1, 0) : rawSlot;
        return Math.Clamp(adjusted, 0, len - 1);
    }
}
