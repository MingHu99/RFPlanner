using System.IO;
using System.Text.RegularExpressions;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.State;

public enum StatusSeverity { Info, Success, Warning, Error }

/// <summary>
/// Central application state coordinator: project lifecycle, undo/redo stacks, and cached engine evaluations.
/// Split across AppController.Stages.cs and AppController.States.cs for clean modularity.
/// </summary>
public sealed partial class AppController
{
    /// <summary>Single source of truth for P1dB backoff warning/danger thresholds across all views (WCAG AA *TextBrush).</summary>
    public static string MarginBrushKey(double? backoffDb, string normalKey = "SuccessTextBrush") =>
        !backoffDb.HasValue ? "TextMutedBrush"
        : backoffDb.Value <= 0.0 ? "DangerTextBrush"
        : backoffDb.Value <= CascadeEngine.NearCompressionMarginDb ? "WarningTextBrush"
        : normalKey;

    public event Action? StateChanged;
    public event Action? ShellMetaChanged;
    public event Action? ProjectSaved;
    private readonly List<(WeakReference<object> Owner, Action<object> Handler)> _weakProjectSaved = new();

    public void RegisterWeakProjectSavedHandler<TOwner>(TOwner owner, Action<TOwner> handler) where TOwner : class
    {
        _weakProjectSaved.RemoveAll(x => !x.Owner.TryGetTarget(out var t) || ReferenceEquals(t, owner));
        _weakProjectSaved.Add((new WeakReference<object>(owner), obj => handler((TOwner)obj)));
    }

    public void UnregisterWeakProjectSavedHandler(object owner) =>
        _weakProjectSaved.RemoveAll(x => !x.Owner.TryGetTarget(out var t) || ReferenceEquals(t, owner));

    internal void RaiseProjectSaved()
    {
        ProjectSaved?.Invoke();
        for (int i = _weakProjectSaved.Count - 1; i >= 0; i--)
        {
            if (_weakProjectSaved[i].Owner.TryGetTarget(out var target))
                _weakProjectSaved[i].Handler(target);
            else
                _weakProjectSaved.RemoveAt(i);
        }
    }

    public void NotifyShellMeta() => ShellMetaChanged?.Invoke();

    public void MarkCustomDiagramDirty(bool fullNotify = false) => MarkDocumentDirty(fullNotify);

    // Analysis windows are saved in the project but do not change the RF chain.
    public void MarkAnalysisSettingsChanged(bool fullNotify = false) => MarkDocumentDirty(fullNotify);

    private void MarkDocumentDirty(bool fullNotify)
    {
        _coalesceKey = null;
        _savedUndoOffset = null;
        IsDirty = true;
        if (fullNotify) Notify();
        else NotifyShellMeta();
    }

    public ChainProject Project { get; private set; }
    public Dictionary<string, Touchstone2Port> S2pMap { get; private set; } = new();
    public ComponentLibrary Library { get; }
    public int SelectedStageIndex { get; set; }
    public string? CurrentFilePath { get; set; }
    public bool IsDirty { get; set; }
    private string? _statusMessage;
    public string? StatusMessage
    {
        get => _statusMessage;
        set
        {
            _statusMessage = value;
            StatusMessageSeverity = StatusSeverity.Info;
        }
    }
    public StatusSeverity StatusMessageSeverity { get; set; } = StatusSeverity.Info;
    public double LastEvalMs { get; private set; }
    public bool GlobalLibraryDrawerOpen { get; set; }

    public void SetStatus(string message, StatusSeverity severity = StatusSeverity.Info)
    {
        _statusMessage = message;
        StatusMessageSeverity = severity;
    }

    public FreqDisplayUnit GlobalFreqUnit
    {
        get => SpurFreqUnit;
        set
        {
            if (SpurFreqUnit == value && PlotsFreqUnit == value && SParamFreqUnit == value) return;
            SpurFreqUnit = value;
            PlotsFreqUnit = value;
            SParamFreqUnit = value;
            Notify();
        }
    }

    public NavSection ActiveNav { get; set; } = NavSection.Cascade;
    public bool SidebarCollapsed { get; set; }
    public int? ActivePresetIndex { get; private set; } = 0;
    public TableViewMode TableMode { get; set; } = TableViewMode.SystemSummary;
    public NonlinearInputRef IpInputRef { get; set; } = NonlinearInputRef.OutputRef;
    public bool ShowStateCompare { get; set; }
    public bool ChainAutoWrap { get; set; } = true;
    public bool MapPerStageAutoScale { get; set; } = true;
    public bool EnableCascadedImages { get; set; }
    public UserPreferences Preferences { get; }

    // Plots (AWR RF Planner-style multi-curve selection + per-row units)
    public ChartMetric ActiveChartMetric { get; set; } = ChartMetric.CascadeCurves;
    public bool PlotsShowPointValues { get; set; } = false;
    public double PinSweepStartDbm { get; set; } = -80.0;
    public double PinSweepStopDbm { get; set; } = 0.0;
    public PowerPlotUnit PlotsPinUnit { get; set; } = PowerPlotUnit.Dbm;
    public double FreqSweepStartMhz { get; set; } = 2000.0;
    public double FreqSweepStopMhz { get; set; } = 18000.0;
    public FreqDisplayUnit PlotsFreqUnit { get; set; } = FreqDisplayUnit.Mhz;
    public bool FreqSweepTxOutputBand { get; set; } = true;
    public bool FreqSweepAutoTrackFilterBanks { get; set; } = true;
    public double AgcMaxAttenDb { get; set; } = 30.0;
    // Resolve the index at use/save time so reordering or undo cannot redirect a sweep.
    private string? _agcStageId;
    public int? AgcStageIdx
    {
        get
        {
            if (_agcStageId == null) return null;
            int idx = Project.Stages.FindIndex(s => s.Id == _agcStageId && s.Kind == StageKind.Attenuator);
            return idx >= 0 ? idx : null;
        }
        set => _agcStageId = value is int idx && idx >= 0 && idx < Project.Stages.Count
            && Project.Stages[idx].Kind == StageKind.Attenuator ? Project.Stages[idx].Id : null;
    }
    public List<BlockerSource> Blockers { get; private set; } = new();
    public bool BlockersCustomized { get; set; }
    public ModulationEvmConfig EvmConfig { get; set; } = ModulationEvmConfig.FromPreset(ModulationPreset.Qam256Ofdm);
    public bool EvmUseDbUnit { get; set; }
    public bool EvmShowIdealPoints { get; set; } = true;
    public int EvmSubViewMode { get; set; } // 0 = Bathtub (Pin), 1 = Stage Progression, 2 = Breakdown, 3 = Constellation
    public List<PlotCurveOption> CascadeCurveOptions { get; } = PlotAxisResolver.CreateDefaultCascadeCurves();
    public List<PlotCurveOption> PinSweepCurveOptions { get; } = PlotAxisResolver.CreateDefaultPinSweepCurves();
    public List<PlotCurveOption> FreqSweepCurveOptions { get; } = PlotAxisResolver.CreateDefaultFreqSweepCurves();
    public List<PlotCurveOption> AgcSweepCurveOptions { get; } = PlotAxisResolver.CreateDefaultAgcSweepCurves();

    // Diagram
    public bool DiagramDetailed { get; set; }
    public DiagramViewMode DiagramMode { get; set; } = DiagramViewMode.Brief;

    /// <summary>Gets or initializes the project's editable custom block diagram.</summary>
    public CustomDiagramDocument EnsureCustomDiagram()
    {
        Project.CustomDiagram ??= CustomDiagramEngine.ImportFromChain(Project, GetCachedEval());
        return Project.CustomDiagram;
    }

    // Spur & Genesys WhatIF Frequency Planner
    public int SelectedMixerListIdx { get; set; }
    public int SpurMaxOrder { get; set; } = 7;
    public double SpurRfStartMhz { get; set; } = 9750.0;
    public double SpurRfStopMhz { get; set; } = 10250.0;
    public double SpurIfCenterMhz { get; set; } = 1200.0;
    public double SpurIfBwMhz { get; set; } = 500.0;
    public double SpurRfInputDbm { get; set; } = -30.0;
    public double SpurLoDriveDbm { get; set; } = 13.0;
    public double SpurPreRejDb { get; set; } = 35.0;
    public string? SelectedSpurFormula { get; set; }
    public bool SpurManualBandOverride { get; set; }
    public bool SpurManualBwOverride { get; set; }
    public bool SpurManualPreRejOverride { get; set; }
    public bool SpurManualRangeOverride
    {
        get => SpurManualBandOverride || SpurManualBwOverride || SpurManualPreRejOverride;
        set => SpurManualBandOverride = SpurManualBwOverride = SpurManualPreRejOverride = value;
    }
    public bool SpurManualPowerOverride { get; set; }
    public SpurChartMode SpurChartViewMode { get; set; } = SpurChartMode.Spectrum;
    private FreqWorkbenchRightTab _freqRightTab = FreqWorkbenchRightTab.SpurList;
    public FreqWorkbenchRightTab FreqRightTab
    {
        get => _freqRightTab;
        set => _freqRightTab = value;
    }
    public bool SpurRightShowMatrix
    {
        get => _freqRightTab == FreqWorkbenchRightTab.SpurMatrix;
        set
        {
            if (value) _freqRightTab = FreqWorkbenchRightTab.SpurMatrix;
            else if (_freqRightTab == FreqWorkbenchRightTab.SpurMatrix) _freqRightTab = FreqWorkbenchRightTab.SpurList;
        }
    }
    public bool SpurMatrixEditBaseline { get; set; } = true;
    public FreqDisplayUnit SpurFreqUnit { get; set; } = FreqDisplayUnit.Mhz;
    public double? SpurSpectrumMinMhz { get; set; }
    public double? SpurSpectrumMaxMhz { get; set; }
    public double? SpurChartRfMinMhz { get; set; }
    public double? SpurChartRfMaxMhz { get; set; }
    public double? SpurChartIfMinMhz { get; set; }
    public double? SpurChartIfMaxMhz { get; set; }
    public bool WhatIfManualZoom { get; set; }
    public double WhatIfScanStartMhz { get; set; } = 50.0;
    public double WhatIfScanStopMhz { get; set; } = 4500.0;
    public double WhatIfThresholdDbc { get; set; } = -65.0;

    public bool HasSpurViewportZoom =>
        SpurChartViewMode switch
        {
            SpurChartMode.Spectrum => SpurSpectrumMinMhz.HasValue && SpurSpectrumMaxMhz.HasValue,
            SpurChartMode.SpurLines => (SpurChartRfMinMhz.HasValue && SpurChartRfMaxMhz.HasValue)
                || (SpurChartIfMinMhz.HasValue && SpurChartIfMaxMhz.HasValue),
            SpurChartMode.WhatIf => WhatIfManualZoom,
            _ => false
        };

    public void ResetSpurViewportZoom(bool includeWhatIf = false)
    {
        SpurSpectrumMinMhz = null;
        SpurSpectrumMaxMhz = null;
        SpurChartRfMinMhz = null;
        SpurChartRfMaxMhz = null;
        SpurChartIfMinMhz = null;
        SpurChartIfMaxMhz = null;
        if (includeWhatIf)
        {
            WhatIfManualZoom = false;
            var eval = GetCachedEval();
            var mixerIndices = Project.Stages
                .Select((s, i) => (s, i))
                .Where(x => x.s.Mixer != null && (x.i >= eval.Stages.Count || !eval.Stages[x.i].Bypassed))
                .Select(x => x.i)
                .ToList();
            if (mixerIndices.Count > 0)
            {
                int sel = Math.Clamp(SelectedMixerListIdx, 0, mixerIndices.Count - 1);
                var mode = Project.Stages[mixerIndices[sel]].Mixer!.Mode;
                CalibrateWhatIfScanRange(SpurRfStartMhz, SpurRfStopMhz, SpurIfCenterMhz, SpurIfBwMhz, mode);
            }
        }
    }

    // S-Param (unified multi-curve overlay + per-row units + MHz/GHz sweep)
    public int SParamSegmentIdx { get; set; }
    public double SweepStartMhz { get; set; } = 2000.0;
    public double SweepStopMhz { get; set; } = 18000.0;
    public FreqDisplayUnit SParamFreqUnit { get; set; } = FreqDisplayUnit.Mhz;
    public List<PlotCurveOption> SParamCurveOptions { get; } = PlotAxisResolver.CreateDefaultSParamCurves();

    // Phase Noise (independent per-LO profiles persisted in Project.PhaseNoiseProfiles)
    public PhaseNoiseLoMode PnLoMode { get; set; } = PhaseNoiseLoMode.Single;
    public int PnSelectedLoIdx { get; set; }

    public int ActiveMixerCount()
    {
        var ev = GetCachedEval();
        int count = 0;
        for (int i = 0; i < Project.Stages.Count; i++)
        {
            if (Project.Stages[i].Mixer != null && (i >= ev.Stages.Count || !ev.Stages[i].Bypassed))
                count++;
        }
        return count;
    }

    public PhaseNoiseConfig PnConfig
    {
        get
        {
            int cnt = ActiveMixerCount();
            int maxIdx = Math.Max(cnt - 1, 0);
            if (PnSelectedLoIdx > maxIdx) PnSelectedLoIdx = maxIdx;
            if (PnSelectedLoIdx < 0) PnSelectedLoIdx = 0;
            return GetPhaseNoiseProfile(PnLoMode == PhaseNoiseLoMode.CombinedDual && cnt >= 2 ? 0 : PnSelectedLoIdx);
        }
    }

    public PhaseNoiseConfig GetPhaseNoiseProfile(int loIndex)
    {
        int idx = Math.Max(loIndex, 0);
        var ev = GetCachedEval();
        var activeMixers = Project.Stages
            .Select((s, i) => (s, i))
            .Where(x => x.s.Mixer != null && (x.i >= ev.Stages.Count || !ev.Stages[x.i].Bypassed))
            .ToList();

        double? primaryLoFreq = activeMixers.Count > 0
            ? ((activeMixers[0].i < ev.Stages.Count ? ev.Stages[activeMixers[0].i].EffectiveLoFreqMhz : null)
                ?? activeMixers[0].s.Mixer!.LoFreqMhz)
            : null;

        if (idx < activeMixers.Count)
        {
            var (st, si) = activeMixers[idx];
            double loFreq = (si < ev.Stages.Count ? ev.Stages[si].EffectiveLoFreqMhz : null) ?? st.Mixer!.LoFreqMhz;
            return PhaseNoiseEngine.GetOrCreateMixerProfile(Project, ev, st.Id, loFreq, idx, primaryLoFreq);
        }

        double fallbackLo = primaryLoFreq ?? ev.Summary.EffectiveFreqMhz;
        return PhaseNoiseEngine.GetOrCreateMixerProfile(Project, ev, stageId: null, fallbackLo, idx, primaryLoFreq);
    }

    // Monte Carlo (backed by Project.MonteCarlo & Project.Config spec targets unless temporary override is active)
    public bool McUseTempTargets { get; set; }

    public MonteCarloConfig McConfig
    {
        get
        {
            Project.MonteCarlo ??= new MonteCarloConfig();
            if (!McUseTempTargets)
            {
                Project.MonteCarlo.TargetMinGainDb = Project.Config.TargetMinGainDb;
                Project.MonteCarlo.TargetMaxNfDb = Project.Config.TargetMaxNfDb;
                Project.MonteCarlo.TargetMinIip3Dbm = Project.Config.TargetMinIip3Dbm;
                Project.MonteCarlo.TargetMinOip3Dbm = Project.Config.TargetMinOip3Dbm;
                Project.MonteCarlo.TargetMinPoutDbm = Project.Config.TargetMinPoutDbm;
                Project.MonteCarlo.TargetMinOp1dbDbm = Project.Config.TargetMinOp1dbDbm;
            }
            return Project.MonteCarlo;
        }
    }

    public MonteCarloResult? McResult { get; private set; }
    public bool McDirty { get; set; }
    public McMetric ActiveMcMetric { get; set; } = McMetric.Gain;

    // Versioning & Caches
    public ulong ProjectRev { get; private set; } = 1;
    public ulong S2pRev { get; private set; }
    private (ulong PRev, ulong SRev, EvaluationResult Eval)? _evalCache;
    private (ulong PRev, ulong SRev, double? MaxVswr)? _vswrCache;
    private (ulong PRev, ulong SRev, int MaxOrd, double? TargetSpurDbc, bool HasActiveMixer, double? WorstSpurDbc, int StageIndex)? _worstSpurCache;
    internal int WorstSpurStageIndex => _worstSpurCache?.StageIndex ?? -1;
    private ((ulong PRev, ulong SRev, int Seg, double F1, double F2) Key, SParamSweepResult Res)? _sparamCache;
    private ((ulong PRev, ulong SRev, int MixIdx, int MaxM, int MaxN, double R1, double R2, double IfC, double Bw, double LoF, double LoD, double RfIn, double ConvG, double Rej, double MinThr, MixerMode Mode, bool AutoTrack, string TableSig, string ViewSig) Key, SpurAnalysisResult Res)? _spurCache;
    private ((ulong PRev, ulong SRev, int MixIdx, int MaxM, int MaxN, double R1, double R2, double Bw, double LoD, double RfIn, double ConvG, double Rej, double MinThr, MixerMode Mode, bool AutoTrack, string TableSig, double S1, double S2, double Thr) Key, WhatIfScanResult Res)? _whatIfCache;

    private readonly List<(ChainProject Proj, Dictionary<string, Touchstone2Port> S2p, double WhatIfThr)> _undoStack = new();
    private readonly List<(ChainProject Proj, Dictionary<string, Touchstone2Port> S2p, double WhatIfThr)> _redoStack = new();
    private readonly List<long> _undoSeqs = new();
    private readonly List<long> _redoSeqs = new();
    private long _undoTimelineSeq;
    internal long NextUndoTimelineSeq() => ++_undoTimelineSeq;
    internal long TopChainUndoSeq => _undoSeqs.Count > 0 ? _undoSeqs[^1] : 0;
    internal long TopChainRedoSeq => _redoSeqs.Count > 0 ? _redoSeqs[^1] : 0;
    private string? _coalesceKey;
    private int? _savedUndoOffset = 0;
    private long _nextId = 200;
    private readonly Dictionary<string, (Func<List<PinnedCalloutRecord>> Export, Action<IReadOnlyList<PinnedCalloutRecord>> Import)> _chartCalloutSync = new();

    public void RegisterChartCalloutSync(
        string chartKey,
        Func<List<PinnedCalloutRecord>> exportFn,
        Action<IReadOnlyList<PinnedCalloutRecord>> importFn)
    {
        _chartCalloutSync[chartKey] = (exportFn, importFn);
        if (Project.AnalysisSettings?.PinnedCallouts is { Count: > 0 } saved)
            importFn(saved.Where(c => string.Equals(c.ChartKey, chartKey, StringComparison.Ordinal)).ToList());
    }

    public void NotifyChartCalloutsMutated()
    {
        Project.AnalysisSettings ??= new ProjectAnalysisSettings();
        Project.AnalysisSettings.PinnedCallouts = CollectPinnedCallouts();
        // Chart callouts are view annotations, not RF chain parameters: mark dirty without wiping RF caches or McDirty.
        MarkAnalysisSettingsChanged();
    }

    private List<PinnedCalloutRecord> CollectPinnedCallouts()
    {
        var all = new List<PinnedCalloutRecord>();
        if (Project.AnalysisSettings?.PinnedCallouts is { Count: > 0 } existing)
        {
            foreach (var c in existing)
            {
                if (c != null && !_chartCalloutSync.ContainsKey(c.ChartKey ?? ""))
                    all.Add(c.Clone());
            }
        }
        foreach (var (_, sync) in _chartCalloutSync)
            all.AddRange(sync.Export());
        return all;
    }

    private void PushCalloutsToCharts()
    {
        var saved = Project.AnalysisSettings?.PinnedCallouts ?? new List<PinnedCalloutRecord>();
        foreach (var (key, sync) in _chartCalloutSync)
            sync.Import(saved.Where(c => string.Equals(c.ChartKey, key, StringComparison.Ordinal)).ToList());
    }

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public AppController() : this(LoadWorkspaceLibrary(), UserPreferences.LoadOrDefault()) { }

    private static ComponentLibrary LoadWorkspaceLibrary()
    {
        WorkspacePaths.EnsureSampleS2pFiles();
        return ComponentLibrary.LoadOrInit();
    }

    internal AppController(ComponentLibrary library, UserPreferences preferences)
    {
        Library = library;
        Preferences = preferences;
        ApplyPreferences(Preferences);
        Project = Presets.DualConversion20StageRx();
        CalibrateNextId();
        SelectedStageIndex = Math.Min(6, Math.Max(Project.Stages.Count - 1, 0));
        WhatIfThresholdDbc = Project.Config.TargetMaxSpurDbc ?? -65.0;

        _ = GetPhaseNoiseProfile(0);
        SyncSpurFromActiveMixer();
        SyncSParamSegmentDefaults(0);
        var initEval = GetCachedEval();
        double fc = (Project.Config.Direction == ChainDirection.Transmit && FreqSweepTxOutputBand && initEval.Summary.FinalFreqMhz > 0.0)
            ? initEval.Summary.FinalFreqMhz
            : initEval.Summary.EffectiveFreqMhz;
        if (fc >= 2000.0 && fc <= 18000.0)
        {
            FreqSweepStartMhz = 2000.0;
            FreqSweepStopMhz = 18000.0;
        }
        else
        {
            FreqSweepStartMhz = Math.Max(Math.Round(fc * 0.5), 10.0);
            FreqSweepStopMhz = Math.Max(Math.Round(fc * 1.5), FreqSweepStartMhz + 100.0);
        }
        AgcMaxAttenDb = 30.0;
        AgcStageIdx = null;
        McResult = null;
        McDirty = true;
    }

    public MonteCarloResult EnsureMonteCarloResult()
    {
        if (McResult == null || McDirty)
        {
            McResult = MonteCarloEngine.Run(Project, McConfig, S2pMap);
            McDirty = false;
        }
        return McResult;
    }

    public void ApplyPreferences(UserPreferences p)
    {
        SidebarCollapsed = p.SidebarCollapsed;
        IpInputRef = p.IpInputRef;
        PlotsShowPointValues = p.PlotsShowPointValues;
        PlotsFreqUnit = p.PlotsFreqUnit;
        PlotsPinUnit = p.PlotsPinUnit;
        SpurFreqUnit = p.SpurFreqUnit;
        SParamFreqUnit = p.SParamFreqUnit;
        MapPerStageAutoScale = p.MapPerStageAutoScale;
    }

    public void CapturePreferencesTo(UserPreferences p)
    {
        p.SidebarCollapsed = SidebarCollapsed;
        p.IpInputRef = IpInputRef;
        p.PlotsShowPointValues = PlotsShowPointValues;
        p.PlotsFreqUnit = PlotsFreqUnit;
        p.PlotsPinUnit = PlotsPinUnit;
        p.SpurFreqUnit = SpurFreqUnit;
        p.SParamFreqUnit = SParamFreqUnit;
        p.MapPerStageAutoScale = MapPerStageAutoScale;
        p.SetLanguagePreference(AppLanguage.Preference);
    }

    public void Notify() => StateChanged?.Invoke();

    /// <summary>
    /// Refreshes active project's built-in template text and clears language-bearing engine caches
    /// on live ZH &lt;-&gt; EN switching without marking the document dirty.
    /// </summary>
    public void RefreshForLanguageChange(UiLanguage target)
    {
        PresetTextLocalizer.LocalizeProjectInPlace(Project, target);
        _evalCache = null;
        _sparamCache = null;
        _vswrCache = null;
        _worstSpurCache = null;
        _spurCache = null;
        _whatIfCache = null;
        _complianceCache = null;
        _tradeStudyCache = null;
    }

    private void TouchProjectRevision()
    {
        ProjectRev++;
        McDirty = true;
    }

    public void MarkChanged()
    {
        TouchProjectRevision();
        _savedUndoOffset = null;
        IsDirty = true;
    }

    public EvaluationResult GetCachedEval()
    {
        if (_evalCache is { } c && c.PRev == ProjectRev && c.SRev == S2pRev) return c.Eval;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ev = CascadeEngine.EvaluateChain(Project, S2pMap);
        sw.Stop();
        LastEvalMs = sw.Elapsed.TotalMilliseconds;
        _evalCache = (ProjectRev, S2pRev, ev);
        return ev;
    }

    public SParamSweepResult GetCachedSParam(SParamSegment? activeSeg)
    {
        var key = (ProjectRev, S2pRev, SParamSegmentIdx, SweepStartMhz, SweepStopMhz);
        if (_sparamCache is { } c && c.Key == key) return c.Res;
        var res = SParamEngine.SweepSParameters(Project, GetCachedEval(), S2pMap, activeSeg, SweepStartMhz, SweepStopMhz, 121, mergeMeasuredExtrema: true);
        _sparamCache = (key, res);
        return res;
    }

    public double? GetCachedMaxVswr()
    {
        if (_vswrCache is { } c && c.PRev == ProjectRev && c.SRev == S2pRev)
            return c.MaxVswr;
        var eval = GetCachedEval();
        var (_, worst) = SParamEngine.EvaluateAllSegments(Project, eval, S2pMap);
        _vswrCache = (ProjectRev, S2pRev, worst);
        return worst;
    }

    public (bool HasActiveMixer, double? WorstSpurDbc) GetCachedWorstChainSpurDbc(EvaluationResult? eval = null)
    {
        int ord = Math.Clamp(SpurMaxOrder, 3, 9);
        double? targetSpur = Project.Config.TargetMaxSpurDbc;
        if (_worstSpurCache is { } c && c.PRev == ProjectRev && c.SRev == S2pRev && c.MaxOrd == ord && c.TargetSpurDbc == targetSpur)
            return (c.HasActiveMixer, c.WorstSpurDbc);
        var ev = eval ?? GetCachedEval();
        var (hasMixer, worst, index) = CascadeEngine.LocateWorstChainSpur(Project, ev, ord, targetSpur);
        _worstSpurCache = (ProjectRev, S2pRev, ord, targetSpur, hasMixer, worst, index);
        return (hasMixer, worst);
    }

    /// <summary>Single-source-of-truth spec compliance evaluation including cached VSWR &amp; worst in-band mixer spur.</summary>
    public List<SpecCheckItem> EvaluateCurrentSpecs(EvaluationResult? eval = null)
    {
        var ev = eval ?? GetCachedEval();
        if (ev.Stages.Count == 0) return [];
        double? vswr = Project.Config.TargetMaxVswr.HasValue ? GetCachedMaxVswr() : null;
        double? worstSpur = null;
        bool spurEvaluated = false;
        if (Project.Config.TargetMaxSpurDbc.HasValue)
        {
            var (hasMixer, w) = GetCachedWorstChainSpurDbc(ev);
            if (hasMixer)
            {
                worstSpur = w;
                spurEvaluated = true;
            }
        }
        return CascadeEngine.EvaluateSpecCompliance(Project, ev, vswr, worstSpur, spurEvaluated);
    }

    public SpurAnalysisResult GetCachedSpur(int stageIdx, SpurAnalysisConfig cfg)
    {
        string tblSig = cfg.SpurTable?.ComputeSignature() ?? "";
        string viewSig = $"{cfg.SpectrumMinOverrideMhz:G10}|{cfg.SpectrumMaxOverrideMhz:G10}|{cfg.ChartRfMinOverrideMhz:G10}|{cfg.ChartRfMaxOverrideMhz:G10}|{cfg.ChartIfMinOverrideMhz:G10}|{cfg.ChartIfMaxOverrideMhz:G10}";
        var key = (ProjectRev, S2pRev, stageIdx, cfg.MaxM, cfg.MaxN, cfg.RfStartMhz, cfg.RfStopMhz,
            cfg.IfCenterMhz, cfg.IfBwMhz, cfg.LoFreqMhz, cfg.LoDriveDbm, cfg.RfInputDbm,
            cfg.ConversionGainDb, cfg.RfFilterRejectionDb, cfg.MinDbcThreshold, cfg.Mode, cfg.AutoTrackLo, tblSig, viewSig);
        if (_spurCache is { } c && c.Key == key) return c.Res;
        var res = SpurEngine.AnalyzeSpurs(cfg);
        _spurCache = (key, res);
        return res;
    }

    public WhatIfScanResult GetCachedWhatIf(int stageIdx, SpurAnalysisConfig cfg)
    {
        string tblSig = cfg.SpurTable?.ComputeSignature() ?? "";
        var key = (ProjectRev, S2pRev, stageIdx, cfg.MaxM, cfg.MaxN, cfg.RfStartMhz, cfg.RfStopMhz,
            cfg.IfBwMhz, cfg.LoDriveDbm, cfg.RfInputDbm, cfg.ConversionGainDb, cfg.RfFilterRejectionDb,
            cfg.MinDbcThreshold, cfg.Mode, cfg.AutoTrackLo, tblSig, WhatIfScanStartMhz, WhatIfScanStopMhz, WhatIfThresholdDbc);
        if (_whatIfCache is { } c && c.Key == key) return c.Res;
        var res = SpurEngine.RunWhatIfScan(cfg, WhatIfScanStartMhz, WhatIfScanStopMhz, WhatIfThresholdDbc, numBins: 200, compareSidebands: true);
        _whatIfCache = (key, res);
        return res;
    }

    public void EnsureBlockersInitialized()
    {
        if (Blockers.Count == 0)
            Blockers = BlockerEngine.CreateDefaultBlockers(Project, GetCachedEval());
    }

    public void ResetBlockersToDefault()
    {
        Blockers = BlockerEngine.CreateDefaultBlockers(Project, GetCachedEval());
        BlockersCustomized = false;
        MarkAnalysisSettingsChanged();
    }

    private ((ulong PRev, ulong SRev, UiLanguage Lang, string Sig) Key, BlockerAnalysisResult Res)? _blockerCache;
    private ((ulong PRev, ulong SRev, int SpurOrd, UiLanguage Lang, string Sig) Key, LinkEvmResult Res)? _evmCache;
    private ((ulong PRev, ulong SRev, int SpurOrd, double StartPin, double StopPin, UiLanguage Lang, string Sig) Key, EvmBathtubResult Res)? _evmBathtubCache;
    private ((ulong PRev, ulong SRev, int SpurOrd, UiLanguage Lang, string Sig) Key, ConstellationResult Res)? _constellationCache;

    private string BuildPhaseNoiseSignature()
    {
        var list = Project.PhaseNoiseProfiles;
        return list == null || list.Count == 0
            ? ""
            : System.Text.Json.JsonSerializer.Serialize(list, ProjectStorage.JsonOptions);
    }

    private string BuildBlockerSignature() =>
        System.Text.Json.JsonSerializer.Serialize(Blockers, ProjectStorage.JsonOptions) + "|" + BuildPhaseNoiseSignature();

    private string BuildEvmSignature() =>
        System.Text.Json.JsonSerializer.Serialize(EvmConfig, ProjectStorage.JsonOptions)
        + "|" + BuildPhaseNoiseSignature()
        + (EvmConfig.IncludeBlockerDesense ? "|" + System.Text.Json.JsonSerializer.Serialize(Blockers, ProjectStorage.JsonOptions) : "");

    public BlockerAnalysisResult AnalyzeBlockers(EvaluationResult? eval = null)
    {
        EnsureBlockersInitialized();
        var cachedEval = GetCachedEval();
        bool useCache = eval == null || ReferenceEquals(eval, cachedEval);
        var ev = eval ?? cachedEval;
        if (useCache)
        {
            var key = (ProjectRev, S2pRev, AppLanguage.Current, BuildBlockerSignature());
            if (_blockerCache is { } c && c.Key == key) return c.Res;
            var res = BlockerEngine.Analyze(Project, Blockers, S2pMap, Project.PhaseNoiseProfiles, ev);
            _blockerCache = (key, res);
            return res;
        }
        return BlockerEngine.Analyze(Project, Blockers, S2pMap, Project.PhaseNoiseProfiles, ev);
    }

    public LinkEvmResult AnalyzeModulationEvm(EvaluationResult? eval = null)
    {
        var cachedEval = GetCachedEval();
        bool useCache = eval == null || ReferenceEquals(eval, cachedEval);
        var ev = eval ?? cachedEval;
        if (useCache)
        {
            if (EvmConfig.IncludeBlockerDesense) EnsureBlockersInitialized();
            var key = (ProjectRev, S2pRev, SpurMaxOrder, AppLanguage.Current, BuildEvmSignature());
            if (_evmCache is { } c && c.Key == key) return c.Res;
            BlockerAnalysisResult? blk = EvmConfig.IncludeBlockerDesense ? AnalyzeBlockers(ev) : null;
            var res = EvmEngine.EvaluateLink(Project, ev, EvmConfig, S2pMap, Project.PhaseNoiseProfiles, blk, SpurMaxOrder);
            _evmCache = (key, res);
            return res;
        }
        BlockerAnalysisResult? blkUncached = EvmConfig.IncludeBlockerDesense ? AnalyzeBlockers(ev) : null;
        return EvmEngine.EvaluateLink(Project, ev, EvmConfig, S2pMap, Project.PhaseNoiseProfiles, blkUncached, SpurMaxOrder);
    }

    public ConstellationResult AnalyzeModulationConstellation(EvaluationResult? eval = null, LinkEvmResult? evmResult = null)
    {
        var cachedEval = GetCachedEval();
        bool useDefaultEval = eval == null || ReferenceEquals(eval, cachedEval);
        var ev = eval ?? cachedEval;
        var res = evmResult ?? AnalyzeModulationEvm(ev);
        if (useDefaultEval && (evmResult == null || ReferenceEquals(evmResult, _evmCache?.Res)))
        {
            if (EvmConfig.IncludeBlockerDesense) EnsureBlockersInitialized();
            var key = (ProjectRev, S2pRev, SpurMaxOrder, AppLanguage.Current, BuildEvmSignature());
            if (_constellationCache is { } c && c.Key == key) return c.Res;
            var cons = EvmEngine.SynthesizeConstellation(Project, ev, res);
            _constellationCache = (key, cons);
            return cons;
        }
        return EvmEngine.SynthesizeConstellation(Project, ev, res);
    }

    public EvmBathtubResult SweepModulationEvmBathtub(EvaluationResult? eval = null, double? startPin = null, double? stopPin = null)
    {
        var cachedEval = GetCachedEval();
        bool useCache = eval == null || ReferenceEquals(eval, cachedEval);
        var ev = eval ?? cachedEval;
        var sum = ev.Summary;
        double nomPin = sum.EffectivePinDbm;
        // A-P1-03: Span down to thermal-noise pass threshold (MDS + targetSNR - margin) without truncating real dynamic range
        double targetSnrDb = Math.Max(-EvmEngine.PctToDb(EvmConfig.TargetEvmPct), 6.0);
        double thermalPassLow = sum.MdsDbm + targetSnrDb - 8.0;
        double autoLow = Math.Min(nomPin - 24.0, Math.Max(sum.MdsDbm + 4.0, thermalPassLow));
        autoLow = Math.Max(autoLow, nomPin - 72.0);
        double autoHigh = sum.TotalIp1dbDbm is double ip1 && double.IsFinite(ip1)
            ? Math.Max(nomPin + 12.0, ip1 + 4.0)
            : nomPin + 20.0;
        autoLow = Math.Min(autoLow, nomPin - 10.0);
        if (autoHigh - autoLow < 20.0) { autoLow = nomPin - 15.0; autoHigh = nomPin + 15.0; }
        double sPin = startPin ?? Math.Round(autoLow);
        double ePin = stopPin ?? Math.Round(autoHigh);
        if (useCache)
        {
            if (EvmConfig.IncludeBlockerDesense) EnsureBlockersInitialized();
            var key = (ProjectRev, S2pRev, SpurMaxOrder, sPin, ePin, AppLanguage.Current, BuildEvmSignature());
            if (_evmBathtubCache is { } c && c.Key == key) return c.Res;
            BlockerAnalysisResult? blk = EvmConfig.IncludeBlockerDesense ? AnalyzeBlockers(ev) : null;
            var res = EvmEngine.SweepEvmVsPin(Project, ev, EvmConfig, sPin, ePin, 41, S2pMap, Project.PhaseNoiseProfiles, blk, SpurMaxOrder, includeNominalPin: true);
            _evmBathtubCache = (key, res);
            return res;
        }
        BlockerAnalysisResult? blkUncached = EvmConfig.IncludeBlockerDesense ? AnalyzeBlockers(ev) : null;
        return EvmEngine.SweepEvmVsPin(Project, ev, EvmConfig, sPin, ePin, 41, S2pMap, Project.PhaseNoiseProfiles, blkUncached, SpurMaxOrder, includeNominalPin: true);
    }

    public void PushUndo(bool affectsRfChain = true)
    {
        _coalesceKey = null;
        _redoStack.Clear();
        _redoSeqs.Clear();
        _undoStack.Add((Project.Clone(), new Dictionary<string, Touchstone2Port>(S2pMap), WhatIfThresholdDbc));
        _undoSeqs.Add(NextUndoTimelineSeq());
        if (_undoStack.Count > 50) { _undoStack.RemoveAt(0); _undoSeqs.RemoveAt(0); }
        if (_savedUndoOffset.HasValue)
        {
            if (_savedUndoOffset.Value < 0) _savedUndoOffset = null;
            else
            {
                _savedUndoOffset = _savedUndoOffset.Value + 1;
                if (_savedUndoOffset.Value > _undoStack.Count) _savedUndoOffset = null;
            }
        }
        if (affectsRfChain) TouchProjectRevision();
        IsDirty = true;
    }

    public void PushCoalescedUndo(string key, bool affectsRfChain = true)
    {
        _redoStack.Clear();
        _redoSeqs.Clear();
        if (_coalesceKey != key)
        {
            _undoStack.Add((Project.Clone(), new Dictionary<string, Touchstone2Port>(S2pMap), WhatIfThresholdDbc));
            _undoSeqs.Add(NextUndoTimelineSeq());
            if (_undoStack.Count > 50) { _undoStack.RemoveAt(0); _undoSeqs.RemoveAt(0); }
            _coalesceKey = key;
            if (_savedUndoOffset.HasValue)
            {
                if (_savedUndoOffset.Value < 0) _savedUndoOffset = null;
                else
                {
                    _savedUndoOffset = _savedUndoOffset.Value + 1;
                    if (_savedUndoOffset.Value > _undoStack.Count) _savedUndoOffset = null;
                }
            }
        }
        else
        {
            if (_undoSeqs.Count > 0) _undoSeqs[^1] = NextUndoTimelineSeq();
            if (_savedUndoOffset == 0) _savedUndoOffset = null;
        }
        if (affectsRfChain) TouchProjectRevision();
        IsDirty = true;
    }

    public bool Undo()
    {
        if (_undoStack.Count == 0) return false;
        var liveCustomDiagram = Project.CustomDiagram;
        var liveMonteCarlo = Project.MonteCarlo?.Clone();
        var liveCallouts = _chartCalloutSync.Count > 0
            ? CollectPinnedCallouts()
            : Project.AnalysisSettings?.PinnedCallouts?.Select(c => c.Clone()).ToList();
        _redoStack.Add((Project.Clone(), new Dictionary<string, Touchstone2Port>(S2pMap), WhatIfThresholdDbc));
        _redoSeqs.Add(NextUndoTimelineSeq());
        if (_redoStack.Count > 50) { _redoStack.RemoveAt(0); _redoSeqs.RemoveAt(0); }

        var (prevProj, prevS2p, prevWhatIfThr) = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        if (_undoSeqs.Count > 0) _undoSeqs.RemoveAt(_undoSeqs.Count - 1);
        // CustomDiagram, MonteCarlo config, and PinnedCallouts are analysis settings independent of chain edits; preserve across chain Undo.
        prevProj.CustomDiagram = liveCustomDiagram;
        prevProj.MonteCarlo = liveMonteCarlo;
        if (liveCallouts != null)
        {
            prevProj.AnalysisSettings ??= new ProjectAnalysisSettings();
            prevProj.AnalysisSettings.PinnedCallouts = liveCallouts;
        }
        Project = prevProj;
        S2pMap = prevS2p;
        S2pRev++;
        WhatIfThresholdDbc = prevProj.Config.TargetMaxSpurDbc.HasValue
            ? Math.Clamp(prevProj.Config.TargetMaxSpurDbc.Value, -140.0, 0.0)
            : Math.Clamp(prevWhatIfThr, -140.0, 0.0);
        _coalesceKey = null;
        if (_savedUndoOffset.HasValue) _savedUndoOffset--;
        TouchProjectRevision();
        IsDirty = _savedUndoOffset != 0;
        SelectedStageIndex = Math.Clamp(SelectedStageIndex, 0, Math.Max(Project.Stages.Count - 1, 0));
        SyncSpurAfterUndoRedo();
        PushCalloutsToCharts();
        StatusMessage = Loc.Get("Ctrl.UndoOk");
        Notify();
        return true;
    }

    public bool Redo()
    {
        if (_redoStack.Count == 0) return false;
        var liveCustomDiagram = Project.CustomDiagram;
        var liveMonteCarlo = Project.MonteCarlo?.Clone();
        var liveCallouts = _chartCalloutSync.Count > 0
            ? CollectPinnedCallouts()
            : Project.AnalysisSettings?.PinnedCallouts?.Select(c => c.Clone()).ToList();
        _undoStack.Add((Project.Clone(), new Dictionary<string, Touchstone2Port>(S2pMap), WhatIfThresholdDbc));
        _undoSeqs.Add(NextUndoTimelineSeq());
        if (_undoStack.Count > 50) { _undoStack.RemoveAt(0); _undoSeqs.RemoveAt(0); }

        var (nextProj, nextS2p, nextWhatIfThr) = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        if (_redoSeqs.Count > 0) _redoSeqs.RemoveAt(_redoSeqs.Count - 1);
        nextProj.CustomDiagram = liveCustomDiagram;
        nextProj.MonteCarlo = liveMonteCarlo;
        if (liveCallouts != null)
        {
            nextProj.AnalysisSettings ??= new ProjectAnalysisSettings();
            nextProj.AnalysisSettings.PinnedCallouts = liveCallouts;
        }
        Project = nextProj;
        S2pMap = nextS2p;
        S2pRev++;
        WhatIfThresholdDbc = nextProj.Config.TargetMaxSpurDbc.HasValue
            ? Math.Clamp(nextProj.Config.TargetMaxSpurDbc.Value, -140.0, 0.0)
            : Math.Clamp(nextWhatIfThr, -140.0, 0.0);
        _coalesceKey = null;
        if (_savedUndoOffset.HasValue) _savedUndoOffset++;
        TouchProjectRevision();
        IsDirty = _savedUndoOffset != 0;
        SelectedStageIndex = Math.Clamp(SelectedStageIndex, 0, Math.Max(Project.Stages.Count - 1, 0));
        SyncSpurAfterUndoRedo();
        PushCalloutsToCharts();
        StatusMessage = Loc.Get("Ctrl.RedoOk");
        Notify();
        return true;
    }
}
