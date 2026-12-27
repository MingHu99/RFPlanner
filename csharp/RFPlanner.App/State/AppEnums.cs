namespace RFPlanner.App.State;

public enum NavSection
{
    Cascade,
    Plots,
    Diagram,
    FreqPlan,
    FreqSpur,
    SParam,
    PhaseNoise,
    MonteCarlo,
    VerifyCenter,
    RfTools,
    LibraryAndTools
}

public enum TableViewMode
{
    SystemSummary,
    Panoramic,
    CoreCascade,
    MarginAndFreq,
    Bottleneck
}

public enum NonlinearInputRef
{
    OutputRef,
    InputRef
}

public enum PhaseNoiseLoMode
{
    Single,
    CombinedDual
}

public enum ChartMetric
{
    CascadeCurves,
    BottleneckRank,
    PinSweep,
    FreqSweep,
    AgcSweep,
    BlockerDesense,
    ModulationEvm
}

public enum McMetric
{
    Gain,
    Nf,
    Iip3
}

public enum SpurChartMode
{
    Spectrum,
    SpurLines,
    WhatIf,
    FreqMap
}

public enum FreqWorkbenchRightTab
{
    SpurList,
    SpurMatrix,
    CascadedImages
}

public enum FreqDisplayUnit
{
    Mhz,
    Ghz
}

public enum DiagramViewMode
{
    Brief,
    Detailed,
    CustomEditor
}
