using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Export;

/// <summary>
/// Single-source engineering evaluation snapshot shared by HTML, Word (.docx), and Excel (.xlsx)
/// report exporters so every deliverable reports identical S-Parameter, Spec Compliance, Multi-State,
/// Mixer Spur, Phase Noise, Monte Carlo, and BOM metrics.
/// </summary>
public sealed class EngineeringReportSnapshot
{
    internal static string DefinitionSummary(SystemConfig cfg, ChainSummary sum)
    {
        static string Range(double? low, double? high, string unit) =>
            low.HasValue && high.HasValue
                ? Pick(FormattableString.Invariant($"{low} 至 {high} {unit}"), FormattableString.Invariant($"{low} to {high} {unit}"))
                : Pick("待补充", "TBD");
        var warning = cfg.OperatingPointWarning(sum.EffectiveFreqMhz, sum.EffectivePinDbm, sum.EffectiveTempK, sum.FinalFreqMhz);
        return Pick(
            $"工作频段 {cfg.WorkBandLabel()} · 标称带宽 {CascadeEngine.FormatFreq(cfg.BandwidthMhz)}"
                + $" · 输入功率 {Range(cfg.MinInputPowerDbm, cfg.MaxInputPowerDbm, "dBm")}"
                + (cfg.TypicalInputPowerDbm is double typicalZh ? FormattableString.Invariant($"（典型 {typicalZh} dBm）") : "")
                + $" · 温度 {Range(cfg.MinTemperatureC, cfg.MaxTemperatureC, "°C")}"
                + FormattableString.Invariant($" · 换算阻抗 {cfg.PlotImpedanceOhm()} Ω")
                + (cfg.ReferenceImpedanceOhm.HasValue ? "" : "（默认）")
                + " · 规格判定仅针对当前工作点",
            $"Operating Band {cfg.WorkBandLabel()} · Nominal BW {CascadeEngine.FormatFreq(cfg.BandwidthMhz)}"
                + $" · Input Power {Range(cfg.MinInputPowerDbm, cfg.MaxInputPowerDbm, "dBm")}"
                + (cfg.TypicalInputPowerDbm is double typicalEn ? FormattableString.Invariant($" (Typ. {typicalEn} dBm)") : "")
                + $" · Temp {Range(cfg.MinTemperatureC, cfg.MaxTemperatureC, "°C")}"
                + FormattableString.Invariant($" · Ref Z0 {cfg.PlotImpedanceOhm()} Ω")
                + (cfg.ReferenceImpedanceOhm.HasValue ? "" : " (default)")
                + " · Spec check applies to active operating point only")
            + (warning.Length == 0 ? "" : $" · {warning}");
    }

    public string? BandSweepSummary { get; init; }

    private static string? SummarizeBand(ChainProject project, EvaluationResult eval,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap)
    {
        if (project.Config.WorkFrequencyStartMhz is not double low ||
            project.Config.WorkFrequencyStopMhz is not double high || !eval.Stages.Any(s => !s.Bypassed))
            return null;
        if (low < 0.001 || high < low + 0.001)
            return Pick("工作频率下限或跨度小于 1 kHz，未扫描", "Operating band start or span < 1 kHz; sweep skipped");

        var points = CascadeEngine.SweepFrequency(
            project, low, high, 41, s2pMap,
            autoTrackFilterBanks: false,
            includeBehavioralTilt: true,
            txSweepOutputBand: project.Config.Direction == ChainDirection.Transmit ? true : null);
        var valid = points.Where(p => p.ArchitectureWarningCount == 0).ToList();
        string scope = Pick(
            FormattableString.Invariant($"{eval.Summary.ActiveStateName} · {project.Config.WorkBandLabel()} · 步长 {(high - low) / (points.Count - 1):G8} MHz · 架构可行采样点 {valid.Count}/{points.Count}"),
            FormattableString.Invariant($"{eval.Summary.ActiveStateName} · {project.Config.WorkBandLabel()} · Step {(high - low) / (points.Count - 1):G8} MHz · Feasible pts {valid.Count}/{points.Count}"));
        if (valid.Count == 0) return scope;
        var minGain = valid.MinBy(p => p.TotalGainDb)!;
        string worst = Pick(
            FormattableString.Invariant($" · 可行点最低增益 {minGain.TotalGainDb:F2} dB @ {minGain.FreqMhz:G9} MHz"),
            FormattableString.Invariant($" · Min Gain {minGain.TotalGainDb:F2} dB @ {minGain.FreqMhz:G9} MHz"));
        if (project.Config.Direction == ChainDirection.Receive)
        {
            var maxNf = valid.MaxBy(p => p.TotalNfDb)!;
            worst += Pick(
                FormattableString.Invariant($" · 最高 NF {maxNf.TotalNfDb:F2} dB @ {maxNf.FreqMhz:G9} MHz"),
                FormattableString.Invariant($" · Max NF {maxNf.TotalNfDb:F2} dB @ {maxNf.FreqMhz:G9} MHz"));
        }
        else
        {
            var minPower = valid.MinBy(p => p.OutputPowerDbm)!;
            worst += Pick(
                FormattableString.Invariant($" · 最低 Pout {minPower.OutputPowerDbm:F2} dBm @ {minPower.FreqMhz:G9} MHz"),
                FormattableString.Invariant($" · Min Pout {minPower.OutputPowerDbm:F2} dBm @ {minPower.FreqMhz:G9} MHz"));
        }
        return scope + worst;
    }

    public sealed record MixerSpurSection(
        int StageIndex,
        Stage Stage,
        SpurAnalysisConfig Config,
        SpurAnalysisResult Result);

    public sealed record PhaseNoiseSectionRow(
        string Label,
        PhaseNoiseConfig Config,
        PhaseNoiseResult Result);

    public required List<(SParamSegment Seg, SParamSweepResult Res)> SParamSegments { get; init; }
    public required double WorstVswr { get; init; }
    public required List<string> SParamWarnings { get; init; }
    public required List<SpecCheckItem> SpecChecks { get; init; }
    public required List<EvaluationResult> AllStates { get; init; }
    public required List<int> ActiveMixerIndices { get; init; }
    public required List<MixerSpurSection> SpurSections { get; init; }
    public required List<PhaseNoiseSectionRow> PhaseNoiseRows { get; init; }
    public PhaseNoiseResult? CombinedPhaseNoise { get; init; }
    public MonteCarloResult? MonteCarlo { get; init; }
    public LinkEvmResult? EvmResult { get; init; }
    public ConstellationResult? Constellation { get; init; }
    public BlockerAnalysisResult? BlockerResult { get; init; }
    public ComplianceMatrixResult? ComplianceMatrix { get; init; }
    public TradeStudyResult? TradeStudy { get; init; }
    public BaselineDeltaResult? BaselineDelta { get; init; }
    public double MaturityPct { get; init; }
    public ChainDirection Direction { get; init; }
    public required List<ReportExporter.BomGroupRow> BomGroups { get; init; }
    public required bool IsConfirmedLinearPassive { get; init; }

    public static EngineeringReportSnapshot Build(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        MonteCarloConfig? mcConfig = null,
        IReadOnlyList<PhaseNoiseConfig>? pnProfiles = null,
        int? spurMaxOrderOverride = null,
        bool includeHeavyAnalytics = true,
        MonteCarloResult? precomputedMc = null,
        string? projectDir = null)
    {
        var analysisProject = ForEvaluationState(project, eval);
        var (spSegments, worstVswr) = ReportExporter.EvaluateAllSParamSegments(project, eval, s2pMap);
        var spWarnings = spSegments
            .SelectMany(x => x.Res.OutOfRangeWarnings)
            .Distinct()
            .ToList();
        var allStates = CascadeEngine.EvaluateAllStates(project, s2pMap);
        var bomGroups = ReportExporter.BuildBomGroups(project, eval);
        bool isLinearPassive = CascadeEngine.IsConfirmedLinearPassiveChain(eval);

        var activeMixers = new List<int>();
        for (int i = 0; i < project.Stages.Count; i++)
        {
            if (project.Stages[i].Mixer != null && (i >= eval.Stages.Count || !eval.Stages[i].Bypassed))
                activeMixers.Add(i);
        }

        var spurSections = new List<MixerSpurSection>();
        var pnRows = new List<PhaseNoiseSectionRow>();
        PhaseNoiseResult? combinedPn = null;
        MonteCarloResult? mc = null;
        int spurOrd = Math.Clamp(spurMaxOrderOverride ?? project.AnalysisSettings?.SpurMaxOrder ?? 7, 3, 9);
        double? targetSpurDbc = project.Config.TargetMaxSpurDbc;
        double? worstInBandSpur = null;
        bool spurEvaluated = false;

        if (includeHeavyAnalytics)
        {
            foreach (int mxIdx in activeMixers)
            {
                var spCfg = SpurAnalysisConfig.FromChainMixer(project, eval, mxIdx);
                if (spCfg == null) continue;
                spCfg.MaxM = spurOrd;
                spCfg.MaxN = spurOrd;
                if (targetSpurDbc.HasValue && double.IsFinite(targetSpurDbc.Value))
                    spCfg.MinDbcThreshold = Math.Min(spCfg.MinDbcThreshold, targetSpurDbc.Value - 5.0);
                var sp = SpurEngine.AnalyzeSpurs(spCfg, includeCleanWindows: true, cleanWindowThresholdDbc: targetSpurDbc ?? -65.0);
                spurSections.Add(new MixerSpurSection(mxIdx, project.Stages[mxIdx], spCfg, sp));
                if (sp.WorstInBandDbc.HasValue)
                    worstInBandSpur = worstInBandSpur.HasValue
                        ? Math.Max(worstInBandSpur.Value, sp.WorstInBandDbc.Value)
                        : sp.WorstInBandDbc.Value;
            }
            if (activeMixers.Count >= 2)
            {
                var cascadedHits = SpurEngine.AnalyzeCascadedChainSpurs(project, eval, spurOrd, targetSpurDbc);
                if (cascadedHits.Count > 0)
                    worstInBandSpur = worstInBandSpur.HasValue
                        ? Math.Max(worstInBandSpur.Value, cascadedHits[0].LevelDbc)
                        : cascadedHits[0].LevelDbc;
            }
            spurEvaluated = true;

            if (activeMixers.Count > 0)
            {
                var cfgList = new List<PhaseNoiseConfig>(activeMixers.Count);
                double cumBlockerRej = 0.0;
                for (int k = 0; k < activeMixers.Count; k++)
                {
                    int mxIdx = activeMixers[k];
                    double loFreq = (mxIdx < eval.Stages.Count ? eval.Stages[mxIdx].EffectiveLoFreqMhz : null)
                        ?? project.Stages[mxIdx].Mixer!.LoFreqMhz;
                    double? primaryLo = cfgList.Count > 0 ? cfgList[0].CarrierFreqMhz : null;
                    var cfg = PhaseNoiseEngine.ResolveClonedMixerProfile(project, eval, mxIdx, k, loFreq, pnProfiles, primaryLo);
                    if (cfgList.Count > 0)
                    {
                        // Sync external blocker power/offset from primary LO to match PhaseNoiseView combined evaluation
                        cfg.BlockerPowerDbm = cfgList[0].BlockerPowerDbm;
                        cfg.BlockerOffsetKhz = cfgList[0].BlockerOffsetKhz;
                    }
                    cfgList.Add(cfg);
                    cumBlockerRej += double.IsFinite(cfg.BlockerRejectionDb) ? Math.Max(cfg.BlockerRejectionDb, 0.0) : 0.0;
                    var singleEvalCfg = cfg.Clone();
                    singleEvalCfg.BlockerRejectionDb = cumBlockerRej;
                    string label = $"LO{k + 1} (S{mxIdx + 1} {project.Stages[mxIdx].Name})";
                    pnRows.Add(new PhaseNoiseSectionRow(label, cfg, PhaseNoiseEngine.EvaluateForChain(project, eval, [singleEvalCfg])));
                }
                if (cfgList.Count >= 2)
                    combinedPn = PhaseNoiseEngine.EvaluateForChain(project, eval, cfgList);
            }

            var effMcCfg = (mcConfig ?? project.MonteCarlo ?? new MonteCarloConfig()).Clone();
            effMcCfg.TargetMinGainDb = project.Config.TargetMinGainDb;
            effMcCfg.TargetMaxNfDb = project.Config.TargetMaxNfDb;
            effMcCfg.TargetMinIip3Dbm = project.Config.TargetMinIip3Dbm;
            effMcCfg.TargetMinOip3Dbm = project.Config.TargetMinOip3Dbm;
            effMcCfg.TargetMinPoutDbm = project.Config.TargetMinPoutDbm;
            effMcCfg.TargetMinOp1dbDbm = project.Config.TargetMinOp1dbDbm;
            mc = precomputedMc ?? MonteCarloEngine.Run(analysisProject, effMcCfg, s2pMap);
        }
        else if (targetSpurDbc.HasValue && activeMixers.Count > 0)
        {
            var (_, w) = CascadeEngine.ComputeWorstChainSpurDbc(project, eval, spurOrd, targetSpurDbc);
            worstInBandSpur = w;
            spurEvaluated = true;
        }

        var specChecks = CascadeEngine.EvaluateSpecCompliance(
            project, eval, spSegments.Count > 0 ? worstVswr : null, worstInBandSpur, spurEvaluated);

        BlockerAnalysisResult? blockerResult = null;
        if (project.AnalysisSettings?.Blockers is { Count: > 0 } configuredBlockers
            && configuredBlockers.Any(b => b != null && b.Enabled))
        {
            blockerResult = BlockerEngine.Analyze(analysisProject, configuredBlockers, s2pMap, pnProfiles, precomputedEval: eval);
        }

        LinkEvmResult? evmResult = null;
        ConstellationResult? constellation = null;
        if (eval.Stages.Count > 0)
        {
            var evmCfg = (project.AnalysisSettings?.ModulationEvm
                ?? ModulationEvmConfig.FromPreset(ModulationPreset.Qam256Ofdm, eval.Summary.Direction == ChainDirection.Transmit)).Clone();
            var effBlocker = evmCfg.IncludeBlockerDesense ? blockerResult : null;
            evmResult = EvmEngine.EvaluateLink(analysisProject, eval, evmCfg, s2pMap, pnProfiles, effBlocker, spurOrd);
            if (includeHeavyAnalytics && evmResult.ValidityStatus != EvmValidityStatus.NoSignalPath)
                constellation = EvmEngine.SynthesizeConstellation(analysisProject, eval, evmResult);
        }

        ComplianceMatrixResult? complianceMatrix = null;
        TradeStudyResult? tradeStudy = null;
        BaselineDeltaResult? baselineDelta = null;
        if (eval.Stages.Count > 0)
        {
            // Match Verification Center default (9 frequency samples) so report pass-rate & worst-corner match UI exactly.
            complianceMatrix = ComplianceMatrixEngine.Evaluate(project, s2pMap, new ComplianceMatrixConfig { FreqSampleCount = 9, IncludeAllStates = true });
            if (project.Variants != null && project.Variants.Count >= 2)
                tradeStudy = TradeStudyEngine.CompareVariants(project, subProj => ResolveVariantS2pForReport(project, subProj, s2pMap, projectDir));
            if (project.Baseline != null)
            {
                double? curEvmPct = evmResult != null && double.IsFinite(evmResult.TotalEvmPct) ? evmResult.TotalEvmPct : null;
                baselineDelta = TradeStudyEngine.ComputeBaselineDelta(project.Baseline, eval, curEvmPct);
            }
        }

        return new EngineeringReportSnapshot
        {
            BandSweepSummary = SummarizeBand(analysisProject, eval, s2pMap),
            SParamSegments = spSegments,
            WorstVswr = worstVswr,
            SParamWarnings = spWarnings,
            SpecChecks = specChecks,
            AllStates = allStates,
            ActiveMixerIndices = activeMixers,
            SpurSections = spurSections,
            PhaseNoiseRows = pnRows,
            CombinedPhaseNoise = combinedPn,
            MonteCarlo = mc,
            EvmResult = evmResult,
            Constellation = constellation,
            BlockerResult = blockerResult,
            ComplianceMatrix = complianceMatrix,
            TradeStudy = tradeStudy,
            BaselineDelta = baselineDelta,
            MaturityPct = eval.Summary.MaturityPct,
            Direction = eval.Summary.Direction,
            BomGroups = bomGroups,
            IsConfirmedLinearPassive = isLinearPassive
        };
    }

    private static IReadOnlyDictionary<string, Touchstone2Port> ResolveVariantS2pForReport(
        ChainProject activeProject,
        ChainProject variantProject,
        IReadOnlyDictionary<string, Touchstone2Port>? activeS2pMap,
        string? projectDir)
    {
        var (resolved, _, _) = ProjectStorage.ResolveProjectS2pMap(variantProject, projectDir);
        if (activeS2pMap == null || activeS2pMap.Count == 0)
            return resolved;
        // Fallback to activeS2pMap ONLY when a stage matches the active project's exact S2P identity (path & embedded text)
        // so two variants sharing a Stage.Id with different S2Ps never cross-contaminate.
        var activeById = activeProject.Stages.ToDictionary(s => s.Id, StringComparer.Ordinal);
        foreach (var st in variantProject.Stages)
        {
            if (resolved.ContainsKey(st.Id)) continue;
            if (activeS2pMap.TryGetValue(st.Id, out var ts)
                && activeById.TryGetValue(st.Id, out var actSt)
                && string.Equals(st.S2pPath, actSt.S2pPath, StringComparison.Ordinal)
                && string.Equals(st.S2pEmbeddedText, actSt.S2pEmbeddedText, StringComparison.Ordinal))
            {
                resolved[st.Id] = ts;
            }
        }
        return resolved;
    }

    private static ChainProject ForEvaluationState(ChainProject project, EvaluationResult eval)
    {
        var state = CascadeEngine.ResolveEvalOperatingState(project, eval);
        int index = state == null ? -1 : project.States.IndexOf(state);
        bool nominal = string.IsNullOrEmpty(eval.Summary.ActiveStateId)
            && !eval.Summary.ActiveStateIndex.HasValue && eval.Summary.ActiveStateName is "默认状态" or "Default" or "Default State";
        if (project.States.Count == 0 || (!nominal && (index < 0 || index == project.ActiveState)))
            return project;
        return new ChainProject
        {
            Config = project.Config,
            Stages = project.Stages,
            States = nominal ? [] : project.States,
            ActiveState = nominal ? 0 : index,
            PhaseNoiseProfiles = project.PhaseNoiseProfiles,
            AnalysisSettings = project.AnalysisSettings,
            MonteCarlo = project.MonteCarlo,
            Baseline = project.Baseline,
            Variants = project.Variants,
            ActiveVariantId = project.ActiveVariantId,
            CustomDiagram = project.CustomDiagram
        };
    }
}
