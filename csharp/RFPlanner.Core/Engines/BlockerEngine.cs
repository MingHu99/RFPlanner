using System.Text.Json.Serialization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public sealed class BlockerSource
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = $"blk-{Guid.NewGuid().ToString("N")[..6]}";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("freq_mhz")]
    public double FreqMhz { get; set; }

    [JsonPropertyName("power_dbm")]
    public double PowerDbm { get; set; } = -15.0;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    public BlockerSource Clone() => new()
    {
        Id = Id,
        Name = Name,
        FreqMhz = FreqMhz,
        PowerDbm = PowerDbm,
        Enabled = Enabled
    };
}

public sealed class BlockerStagePoint
{
    public int StageIndex { get; init; } // 1-based
    public string StageId { get; init; } = "";
    public string StageName { get; init; } = "";
    public double FreqInMhz { get; init; }
    public double FreqOutMhz { get; init; }
    public double PinDbm { get; init; }
    public double PoutDbm { get; init; }
    public double StageRejectionDb { get; init; }
    public double? MarginToOp1Db { get; init; }
    public double? MarginToB1Db { get; init; }
    public double SmallSignalCompressionDb { get; init; }
    public bool LimiterClamped { get; init; }
    public bool InSignalPassband { get; init; }
    public bool HitsImageBand { get; init; }
}

public sealed class BlockerTraceResult
{
    public BlockerSource Source { get; init; } = new();
    public double TotalPreselectorRejDb { get; init; }
    public double PeakOutputDbm { get; init; }
    public int WorstMarginStageIdx { get; init; } // 1-based, 0 if none
    public string WorstMarginStageName { get; init; } = "";
    public double? MinMarginToB1Db { get; init; }
    public double? MinMarginToOp1Db { get; init; }
    public double MaxSmallSignalCompressionDb { get; init; }
    public bool HitsInBandSomewhere { get; init; }
    public bool HitsImageSomewhere { get; init; }
    public List<BlockerStagePoint> Stages { get; init; } = new();
}

public sealed class BlockerIm3Product
{
    public string Formula { get; init; } = "";
    public string Tone2xName { get; init; } = "";
    public string Tone1xName { get; init; } = "";
    public double ProductFreqAtInputMhz { get; init; }
    public double ProductFreqAtOutputMhz { get; init; }
    public bool FallsInBand { get; init; }
    public double InputReferredIm3Dbm { get; init; }
    public double OutputIm3Dbm { get; init; }
    public double CarrierToIm3Db { get; init; }
    public int DominantStageIdx { get; init; } // 1-based
    public string DominantStageName { get; init; } = "";
}

public sealed class BlockerReciprocalItem
{
    public int MixerStageIdx { get; init; } // 1-based
    public string MixerStageName { get; init; } = "";
    public string BlockerName { get; init; } = "";
    public double OffsetMhz { get; init; }
    public double ResidualBlockerAtMixerInDbm { get; init; }
    public double UpstreamRejectionDb { get; init; }
    public double LoPhaseNoiseDbcHz { get; init; }
    public double ReciprocalNoiseInDbm { get; init; }
    public double DesenseDb { get; init; }
}

public sealed class BlockerStageSummary
{
    public int StageIndex { get; init; } // 1-based
    public string StageId { get; init; } = "";
    public string StageName { get; init; } = "";
    public double CompositeBlockerPoutDbm { get; init; }
    public double? Op1dbDbm { get; init; }
    public double? B1dbDbm { get; init; }
    public double? MarginToB1Db { get; init; }
    public double SmallSignalGainDropDb { get; init; }
    public bool IsCompressing { get; init; }
    public bool IsNearBlocking { get; init; }
}

public enum BlockerSeverity { Clean, Warning, Critical }

public sealed class BlockerAnalysisResult
{
    public double NominalNfDb { get; init; }
    public double BlockedNfDb { get; init; }
    public double NominalMdsDbm { get; init; }
    public double NominalSensitivityDbm { get; init; }
    public double EffectiveSensitivityDbm { get; init; }
    public double BlockingDesenseDb { get; init; }
    public double ReciprocalDesenseDb { get; init; }
    public double Im3DesenseDb { get; init; }
    public double DirectInBandDesenseDb { get; init; }
    public double TotalDesenseDb { get; init; }
    public double? TotalInBandIm3InDbm { get; init; }
    public double? TotalDirectInBandInDbm { get; init; }
    public bool HasDirectInBandBlocker { get; init; }
    public double? WorstMarginToB1Db { get; init; }
    public int WorstStageIdx { get; init; }
    public string WorstStageName { get; init; } = "";
    public string DominantMechanism { get; init; } = "";
    public BlockerSeverity Severity { get; init; }
    public List<BlockerTraceResult> Traces { get; init; } = new();
    public List<BlockerStageSummary> StageSummaries { get; init; } = new();
    public List<BlockerIm3Product> Im3Products { get; init; } = new();
    public List<BlockerReciprocalItem> ReciprocalItems { get; init; } = new();
}

/// <summary>
/// Out-of-band strong blocker &amp; desensitization analyzer:
/// 1) Per-stage cascaded blocker power propagation through continuous filter roll-off / S2P / mixers / limiters;
/// 2) Small-signal blocking compression (B1dB = OP1dB - 3.01 dB) &amp; compressed Friis NF degradation;
/// 3) Two-tone in-band IM3 (2f1 - f2, 2f2 - f1) using actual filtered per-stage blocker levels;
/// 4) Reciprocal mixing desensitization combining upstream preselection with per-mixer LO SSB phase noise.
/// </summary>
public static class BlockerEngine
{
    private const double B1OffsetBelowOp1Db = 3.010299956639812; // 10*log10(2): small-signal tone compresses 3 dB earlier than self-P1dB
    private const double CompConst1Db = 0.2589254117941672;       // 10^0.1 - 1

    public static List<BlockerSource> CreateDefaultBlockers(ChainProject project, EvaluationResult? eval = null)
    {
        var ev = eval ?? CascadeEngine.EvaluateChain(project);
        double f0 = Math.Max(ev.Summary.EffectiveFreqMhz, 10.0);
        double bw = Math.Max(ev.Summary.EffectiveBandwidthMhz, 1.0);
        // Place two blockers at f0 + delta and f0 + 2*delta so 2*f1 - f2 = f0 naturally demonstrates two-tone IM3 + blocking + reciprocal mixing
        double delta = Math.Max(bw * 1.2, f0 >= 1000.0 ? 250.0 : Math.Max(f0 * 0.1, 10.0));
        return
        [
            new BlockerSource
            {
                Id = "blk-1",
                Name = Pick("近端强干扰 B1", "Near Blocker B1"),
                FreqMhz = Math.Round(f0 + delta, 3),
                PowerDbm = -15.0,
                Enabled = true
            },
            new BlockerSource
            {
                Id = "blk-2",
                Name = Pick("远端强干扰 B2", "Far Blocker B2"),
                FreqMhz = Math.Round(f0 + 2.0 * delta, 3),
                PowerDbm = -5.0,
                Enabled = true
            }
        ];
    }

    public static BlockerAnalysisResult Analyze(
        ChainProject project,
        IReadOnlyList<BlockerSource> blockers,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        IReadOnlyList<PhaseNoiseConfig>? pnProfiles = null,
        EvaluationResult? precomputedEval = null)
    {
        var eval = precomputedEval ?? CascadeEngine.EvaluateChain(project, s2pMap);
        var sum = eval.Summary;
        double bwMhz = Math.Max(sum.EffectiveBandwidthMhz, 1e-6);
        double bwHz = bwMhz * 1e6;
        double mdsDbm = sum.MdsDbm;
        double nomSensDbm = sum.SensitivityDbm;
        double mdsMw = CascadeEngine.DbmToMw(mdsDbm);
        var activeState = (project.States.Count > 0 && project.ActiveState >= 0 && project.ActiveState < project.States.Count)
            ? project.States[project.ActiveState]
            : null;

        var activeBlockers = blockers
            .Where(b => b != null && b.Enabled && double.IsFinite(b.FreqMhz) && b.FreqMhz > 0.0 && double.IsFinite(b.PowerDbm))
            .ToList();

        int nStages = Math.Min(project.Stages.Count, eval.Stages.Count);
        if (activeBlockers.Count == 0 || nStages == 0)
        {
            return new BlockerAnalysisResult
            {
                NominalNfDb = sum.TotalNfDb,
                BlockedNfDb = sum.TotalNfDb,
                NominalMdsDbm = mdsDbm,
                NominalSensitivityDbm = nomSensDbm,
                EffectiveSensitivityDbm = nomSensDbm,
                DominantMechanism = Pick("无启用干扰源", "No active blockers"),
                Severity = BlockerSeverity.Clean
            };
        }

        // 1. Propagate all enabled blockers stage-by-stage simultaneously so multi-tone compression shares one physical Psat
        int nBlk = activeBlockers.Count;
        var curFreqs = new double[nBlk];
        var curPowers = new double[nBlk];
        var totalRejs = new double[nBlk];
        var peakOuts = new double[nBlk];
        var minB1s = new double?[nBlk];
        var minOp1s = new double?[nBlk];
        var worstIdxs = new int[nBlk];
        var worstNames = new string[nBlk];
        var maxCompDbs = new double[nBlk];
        var hitsInBandArr = new bool[nBlk];
        var hitsImageArr = new bool[nBlk];
        var ptsPerBlocker = new List<BlockerStagePoint>[nBlk];
        for (int b = 0; b < nBlk; b++)
        {
            curFreqs[b] = activeBlockers[b].FreqMhz;
            curPowers[b] = activeBlockers[b].PowerDbm;
            peakOuts[b] = double.NegativeInfinity;
            worstNames[b] = "";
            ptsPerBlocker[b] = new List<BlockerStagePoint>(nStages);
        }

        var stageCompositePoutMw = new double[nStages];
        var pLinStage = new double[nBlk];
        var stageRejArr = new double[nBlk];
        var fOutArr = new double[nBlk];
        var imgHitArr = new bool[nBlk];

        for (int i = 0; i < nStages; i++)
        {
            var st = project.Stages[i];
            var sr = eval.Stages[i];
            double? stageEffOp1 = sr.StageOp1dbDbm;
            bool isNonlinearStage = !sr.Bypassed && (!st.Kind.IsPassive() || st.Kind == StageKind.Mixer);

            double totalLinMw = 0.0;
            for (int b = 0; b < nBlk; b++)
            {
                double fIn = curFreqs[b];
                double pIn = curPowers[b];
                stageRejArr[b] = 0.0;
                fOutArr[b] = fIn;
                imgHitArr[b] = false;

                if (sr.Bypassed)
                {
                    pLinStage[b] = pIn;
                }
                else
                {
                    double effGain = ResolveBlockerStageGainDb(project, st, sr, fIn, activeState, s2pMap, out double stRej);
                    stageRejArr[b] = stRej;
                    totalRejs[b] += stRej;
                    pLinStage[b] = pIn + effGain;

                    if (st.Mixer != null && sr.EffectiveLoFreqMhz is double loMhz && loMhz > 0.0)
                    {
                        double imgF = FreqPlanEngine.ComputeInputPortImageMhz(sr.FreqInMhz, loMhz, st.Mixer.Mode);
                        if (imgF > 0.0 && Math.Abs(fIn - imgF) <= bwMhz * 0.5)
                        {
                            imgHitArr[b] = true;
                            hitsImageArr[b] = true;
                        }
                        // For UpConvert input image fSig + 2*LO, the image conversion branch |fIn - LO| lands in target RF
                        fOutArr[b] = (imgHitArr[b] && st.Mixer.Mode == MixerMode.UpConvert)
                            ? Math.Abs(fIn - loMhz)
                            : SpurEngine.ComputeOutputFreq(fIn, loMhz, st.Mixer.Mode);
                    }
                }
                totalLinMw += CascadeEngine.DbmToMw(pLinStage[b]);
            }

            // Shared composite-power Rapp saturation / limiter clamping matching CascadeEngine calibration
            double compositeLinDbm = CascadeEngine.MwToDbm(Math.Max(totalLinMw, 1e-24));
            double selfCompDropDb = 0.0;
            bool stageClamped = false;
            if (!sr.Bypassed && stageEffOp1.HasValue)
            {
                double compOutDbm = CascadeEngine.ComputeStageCompressedOutputDbm(
                    st.Kind, compositeLinDbm, stageEffOp1,
                    project.Config.EnableLimiterClamping, enableCompression: true, out _);
                if (compOutDbm < compositeLinDbm)
                {
                    selfCompDropDb = compositeLinDbm - compOutDbm;
                    stageClamped = st.Kind == StageKind.Limiter && project.Config.EnableLimiterClamping;
                }
            }

            for (int b = 0; b < nBlk; b++)
            {
                double fIn = curFreqs[b];
                double pIn = curPowers[b];
                double pOut = pLinStage[b] - selfCompDropDb;
                double fOut = fOutArr[b];
                bool inBand = Math.Abs(fOut - sr.FreqOutMhz) <= bwMhz * 0.5;
                if (inBand) hitsInBandArr[b] = true;

                double? mOp1 = null, mB1 = null;
                double ssCompDb = 0.0;
                if (isNonlinearStage && stageEffOp1 is double op1)
                {
                    double b1 = op1 - B1OffsetBelowOp1Db;
                    mOp1 = op1 - pOut;
                    mB1 = b1 - pOut;
                    ssCompDb = ComputeSmallSignalBlockingDropDb(pOut, op1);
                    if (!minB1s[b].HasValue || mB1.Value < minB1s[b]!.Value)
                    {
                        minB1s[b] = mB1.Value;
                        minOp1s[b] = mOp1.Value;
                        worstIdxs[b] = i + 1;
                        worstNames[b] = st.Name;
                    }
                    if (ssCompDb > maxCompDbs[b]) maxCompDbs[b] = ssCompDb;
                }

                if (pOut > peakOuts[b]) peakOuts[b] = pOut;
                stageCompositePoutMw[i] += CascadeEngine.DbmToMw(pOut);

                ptsPerBlocker[b].Add(new BlockerStagePoint
                {
                    StageIndex = i + 1,
                    StageId = st.Id,
                    StageName = st.Name,
                    FreqInMhz = fIn,
                    FreqOutMhz = fOut,
                    PinDbm = pIn,
                    PoutDbm = pOut,
                    StageRejectionDb = stageRejArr[b],
                    MarginToOp1Db = mOp1,
                    MarginToB1Db = mB1,
                    SmallSignalCompressionDb = ssCompDb,
                    LimiterClamped = stageClamped,
                    InSignalPassband = inBand,
                    HitsImageBand = imgHitArr[b]
                });

                curFreqs[b] = fOut;
                curPowers[b] = pOut;
            }
        }

        var traces = new List<BlockerTraceResult>(nBlk);
        for (int b = 0; b < nBlk; b++)
        {
            traces.Add(new BlockerTraceResult
            {
                Source = activeBlockers[b].Clone(),
                TotalPreselectorRejDb = totalRejs[b],
                PeakOutputDbm = double.IsFinite(peakOuts[b]) ? peakOuts[b] : activeBlockers[b].PowerDbm,
                WorstMarginStageIdx = worstIdxs[b],
                WorstMarginStageName = worstNames[b],
                MinMarginToB1Db = minB1s[b],
                MinMarginToOp1Db = minOp1s[b],
                MaxSmallSignalCompressionDb = maxCompDbs[b],
                HitsInBandSomewhere = hitsInBandArr[b],
                HitsImageSomewhere = hitsImageArr[b],
                Stages = ptsPerBlocker[b]
            });
        }

        // 2. Per-stage composite blocker compression & Friis compressed NF degradation (using effective StageOp1dbDbm)
        var stageSummaries = new List<BlockerStageSummary>(nStages);
        double? worstB1Margin = null;
        int worstStageIdx = 0;
        string worstStageName = "";

        double cumGainLin = 1.0;
        double fTotalBlocked = 1.0;
        for (int i = 0; i < nStages; i++)
        {
            var st = project.Stages[i];
            var sr = eval.Stages[i];
            double compPoutDbm = CascadeEngine.MwToDbm(Math.Max(stageCompositePoutMw[i], 1e-20));
            double? op1 = (!sr.Bypassed && (!st.Kind.IsPassive() || st.Kind == StageKind.Mixer)) ? sr.StageOp1dbDbm : null;
            double? b1 = op1.HasValue ? op1.Value - B1OffsetBelowOp1Db : null;
            double? marginB1 = b1.HasValue ? b1.Value - compPoutDbm : null;
            double gainDropDb = op1.HasValue ? ComputeSmallSignalBlockingDropDb(compPoutDbm, op1.Value) : 0.0;

            if (marginB1.HasValue && (!worstB1Margin.HasValue || marginB1.Value < worstB1Margin.Value))
            {
                worstB1Margin = marginB1.Value;
                worstStageIdx = i + 1;
                worstStageName = st.Name;
            }

            stageSummaries.Add(new BlockerStageSummary
            {
                StageIndex = i + 1,
                StageId = st.Id,
                StageName = st.Name,
                CompositeBlockerPoutDbm = compPoutDbm,
                Op1dbDbm = op1,
                B1dbDbm = b1,
                MarginToB1Db = marginB1,
                SmallSignalGainDropDb = gainDropDb,
                IsCompressing = gainDropDb >= 1.0 || (marginB1.HasValue && marginB1.Value <= 0.0),
                IsNearBlocking = gainDropDb >= 0.25 || (marginB1.HasValue && marginB1.Value <= 6.0)
            });

            if (!sr.Bypassed)
            {
                // Under strong blocker saturation, stage small-signal gain drops by gainDropDb and its effective NF degrades by ~gainDropDb
                double gEffDb = sr.StageGainDb - gainDropDb;
                double nfEffDb = sr.StageNfDb + gainDropDb;
                double fStage = CascadeEngine.DbToLin(nfEffDb);
                fTotalBlocked += (fStage - 1.0) / Math.Max(cumGainLin, 1e-18);
                cumGainLin *= CascadeEngine.DbToLin(gEffDb);
            }
        }

        double fNomLin = CascadeEngine.DbToLin(sum.TotalNfDb);
        double fBlkLin = Math.Max(fTotalBlocked, fNomLin);
        double blockedNfDb = CascadeEngine.LinToDb(fBlkLin);
        // Exact system noise-temperature desense ratio (equals blockedNfDb - sum.TotalNfDb at 290 K)
        double tSysNom = sum.EffectiveTempK + Math.Max(fNomLin - 1.0, 0.0) * CascadeEngine.T0Kelvin;
        double tSysBlk = sum.EffectiveTempK + Math.Max(fBlkLin - 1.0, 0.0) * CascadeEngine.T0Kelvin;
        double blockingDesenseDb = tSysNom > 1e-12
            ? Math.Max(0.0, 10.0 * Math.Log10(Math.Max(tSysBlk / tSysNom, 1.0)))
            : Math.Max(0.0, blockedNfDb - sum.TotalNfDb);

        // 3. Two-tone IM3 (2f_a - f_b): generate at each nonlinear stage and propagate downstream to final output band
        var im3Products = new List<BlockerIm3Product>();
        double totalInBandIm3Mw = 0.0;
        double finalTargetFreqMhz = eval.Stages[nStages - 1].FreqOutMhz;
        for (int a = 0; a < traces.Count; a++)
        {
            for (int b = 0; b < traces.Count; b++)
            {
                if (a == b) continue;
                var tA = traces[a];
                var tB = traces[b];
                if (Math.Abs(tA.Source.FreqMhz - tB.Source.FreqMhz) < 1e-6) continue;

                double fImInput = Math.Abs(2.0 * tA.Source.FreqMhz - tB.Source.FreqMhz);
                double sumVolt = 0.0;
                double sumPowerMw = 0.0;
                bool anyInBand = false;
                double fImAtOut = fImInput;
                int domStageIdx = 0;
                string domStageName = "";
                double bestStageIm3In = double.NegativeInfinity;

                for (int i = 0; i < nStages; i++)
                {
                    var st = project.Stages[i];
                    var sr = eval.Stages[i];
                    if (sr.Bypassed) continue;
                    if (sr.StageOip3Dbm is not double oip3 || !double.IsFinite(oip3)) continue;

                    double fA = tA.Stages[i].FreqOutMhz;
                    double fB = tB.Stages[i].FreqOutMhz;
                    double fImCur = Math.Abs(2.0 * fA - fB);
                    double pA = tA.Stages[i].PoutDbm;
                    double pB = tB.Stages[i].PoutDbm;
                    double pImCur = 2.0 * pA + pB - 2.0 * oip3;

                    // Propagate stage-i IM3 tone through every downstream stage j > i
                    for (int j = i + 1; j < nStages; j++)
                    {
                        var stJ = project.Stages[j];
                        var srJ = eval.Stages[j];
                        if (srJ.Bypassed) continue;

                        double gainJ = ResolveBlockerStageGainDb(project, stJ, srJ, fImCur, activeState, s2pMap, out _);
                        pImCur += gainJ;
                        if (stJ.Mixer != null && srJ.EffectiveLoFreqMhz is double loJ && loJ > 0.0)
                        {
                            double imgJ = FreqPlanEngine.ComputeInputPortImageMhz(srJ.FreqInMhz, loJ, stJ.Mixer.Mode);
                            bool imHitsImg = imgJ > 0.0 && Math.Abs(fImCur - imgJ) <= bwMhz * 0.5;
                            fImCur = (imHitsImg && stJ.Mixer.Mode == MixerMode.UpConvert)
                                ? Math.Abs(fImCur - loJ)
                                : SpurEngine.ComputeOutputFreq(fImCur, loJ, stJ.Mixer.Mode);
                        }
                    }

                    bool fallsInFinal = Math.Abs(fImCur - finalTargetFreqMhz) <= bwMhz * 0.5;
                    if (!fallsInFinal) continue;
                    anyInBand = true;

                    double pIm3In = pImCur - sum.TotalGainDb;
                    double pMw = CascadeEngine.DbmToMw(pIm3In);
                    sumPowerMw += pMw;
                    sumVolt += Math.Sqrt(Math.Max(pMw, 0.0));

                    if (pIm3In > bestStageIm3In)
                    {
                        bestStageIm3In = pIm3In;
                        fImAtOut = fImCur;
                        domStageIdx = i + 1;
                        domStageName = st.Name;
                    }
                }

                if (!anyInBand || sumPowerMw <= 0.0) continue;

                double combMw = project.Config.Iip3Method == Iip3Method.CoherentVoltage
                    ? sumVolt * sumVolt
                    : sumPowerMw;
                double combInDbm = CascadeEngine.MwToDbm(Math.Max(combMw, 1e-24));
                double combOutDbm = combInDbm + sum.TotalGainDb;
                totalInBandIm3Mw += combMw;

                im3Products.Add(new BlockerIm3Product
                {
                    Formula = $"2·{tA.Source.Name} − {tB.Source.Name}",
                    Tone2xName = tA.Source.Name,
                    Tone1xName = tB.Source.Name,
                    ProductFreqAtInputMhz = fImInput,
                    ProductFreqAtOutputMhz = fImAtOut,
                    FallsInBand = true,
                    InputReferredIm3Dbm = combInDbm,
                    OutputIm3Dbm = combOutDbm,
                    CarrierToIm3Db = sum.EffectivePinDbm - combInDbm,
                    DominantStageIdx = domStageIdx,
                    DominantStageName = domStageName
                });
            }
        }
        im3Products.Sort((x, y) => y.InputReferredIm3Dbm.CompareTo(x.InputReferredIm3Dbm));
        double? totalIm3InDbm = totalInBandIm3Mw > 0.0 ? CascadeEngine.MwToDbm(totalInBandIm3Mw) : null;
        double im3DesenseDb = totalInBandIm3Mw > 0.0
            ? 10.0 * Math.Log10(1.0 + totalInBandIm3Mw / Math.Max(mdsMw, 1e-24))
            : 0.0;

        // 4. Reciprocal mixing across every active mixer stage & every enabled offset blocker
        var recItems = new List<BlockerReciprocalItem>();
        double totalRecMw = 0.0;
        var profileList = pnProfiles ?? project.PhaseNoiseProfiles ?? [];

        int mixerOrdinal = 0;
        for (int i = 0; i < nStages; i++)
        {
            var st = project.Stages[i];
            var sr = eval.Stages[i];
            if (st.Mixer == null || sr.Bypassed) continue;

            var pnCfg = ResolveMixerPhaseNoise(profileList, st, sr, mixerOrdinal, bwMhz, mdsDbm);
            mixerOrdinal++;

            double preGainDb = sr.CumGainDb - sr.StageGainDb;
            foreach (var tr in traces)
            {
                var sp = tr.Stages[i];
                double offsetMhz = Math.Abs(sp.FreqInMhz - sr.FreqInMhz);
                if (offsetMhz <= bwMhz * 0.5) continue; // Co-channel / in-band blocker is direct interference, not reciprocal mixing

                double offsetHz = offsetMhz * 1e6;
                double halfBwHz = bwHz * 0.5;
                // Analytical passband integration matches PhaseNoiseEngine and eliminates near-band-edge spot error
                double rmSsbInt = PhaseNoiseEngine.IntegrateSingleLoSsbAnalytical(pnCfg, offsetHz - halfBwHz, offsetHz + halfBwHz);
                double loPnEffDbcHz = 10.0 * Math.Log10(Math.Max(rmSsbInt / bwHz, 1e-30));
                double blockerRefInDbm = sp.PinDbm - preGainDb;
                double upstreamRej = Math.Max(0.0, tr.Source.PowerDbm - blockerRefInDbm);
                double recMw = CascadeEngine.DbmToMw(blockerRefInDbm) * Math.Max(rmSsbInt, 0.0);
                double recNoiseInDbm = CascadeEngine.MwToDbm(Math.Max(recMw, 1e-30));
                totalRecMw += recMw;
                double singleDesense = 10.0 * Math.Log10(1.0 + recMw / Math.Max(mdsMw, 1e-24));

                recItems.Add(new BlockerReciprocalItem
                {
                    MixerStageIdx = i + 1,
                    MixerStageName = st.Name,
                    BlockerName = tr.Source.Name,
                    OffsetMhz = offsetMhz,
                    ResidualBlockerAtMixerInDbm = sp.PinDbm,
                    UpstreamRejectionDb = upstreamRej,
                    LoPhaseNoiseDbcHz = loPnEffDbcHz,
                    ReciprocalNoiseInDbm = recNoiseInDbm,
                    DesenseDb = singleDesense
                });
            }
        }
        recItems.Sort((x, y) => y.ReciprocalNoiseInDbm.CompareTo(x.ReciprocalNoiseInDbm));
        double recDesenseDb = totalRecMw > 0.0
            ? 10.0 * Math.Log10(1.0 + totalRecMw / Math.Max(mdsMw, 1e-24))
            : 0.0;

        // 4b. B-P0-01: Direct co-channel / image-translated interference landing inside the final output passband
        double totalDirectInBandMw = 0.0;
        var directBlockerNames = new List<string>();
        foreach (var tr in traces)
        {
            if (tr.Stages.Count == 0) continue;
            var lastPt = tr.Stages[^1];
            if (!lastPt.InSignalPassband) continue;
            double directInDbm = lastPt.PoutDbm - sum.TotalGainDb;
            double directMw = CascadeEngine.DbmToMw(directInDbm);
            if (double.IsFinite(directMw) && directMw > 0.0)
            {
                totalDirectInBandMw += directMw;
                directBlockerNames.Add(tr.Source.Name);
            }
        }
        double directInBandDesenseDb = totalDirectInBandMw > 0.0
            ? 10.0 * Math.Log10(1.0 + totalDirectInBandMw / Math.Max(mdsMw, 1e-24))
            : 0.0;
        double? totalDirectInBandInDbm = totalDirectInBandMw > 0.0
            ? CascadeEngine.MwToDbm(totalDirectInBandMw)
            : null;
        bool hasDirectInBand = directBlockerNames.Count > 0;

        // 5. Combined sensitivity degradation (thermal elevated by blocking + reciprocal mixing + in-band IM3 + direct in-band interference)
        double blockedThermalMw = mdsMw * CascadeEngine.DbToLin(blockingDesenseDb);
        double totalNoiseMw = blockedThermalMw + totalRecMw + totalInBandIm3Mw + totalDirectInBandMw;
        double totalDesenseDb = Math.Max(0.0, 10.0 * Math.Log10(Math.Max(totalNoiseMw / Math.Max(mdsMw, 1e-24), 1.0)));

        string dominant;
        if (hasDirectInBand && directInBandDesenseDb >= 0.2
            && directInBandDesenseDb >= blockingDesenseDb
            && directInBandDesenseDb >= im3DesenseDb
            && directInBandDesenseDb >= recDesenseDb)
            dominant = Pick($"带内直接/镜像干扰主导 ({directBlockerNames[0]})", $"Direct in-band / image interference ({directBlockerNames[0]})");
        else if (totalDesenseDb < 0.1 && !hasDirectInBand && (!worstB1Margin.HasValue || worstB1Margin.Value > 6.0))
            dominant = Pick("抗阻塞裕量充足", "Sufficient blocking margin");
        else if (blockingDesenseDb >= recDesenseDb && blockingDesenseDb >= im3DesenseDb && blockingDesenseDb >= 0.2)
            dominant = Pick($"前端压敏主导 (S{worstStageIdx} {worstStageName})", $"Compression-dominated (S{worstStageIdx} {worstStageName})");
        else if (im3DesenseDb >= recDesenseDb && im3DesenseDb >= 0.2)
            dominant = Pick($"三阶互调主导 ({im3Products[0].Formula})", $"IM3-dominated ({im3Products[0].Formula})");
        else if (recDesenseDb >= 0.2)
            dominant = Pick($"倒易混频主导 (S{recItems[0].MixerStageIdx} {recItems[0].MixerStageName})", $"Reciprocal-mixing dominated (S{recItems[0].MixerStageIdx} {recItems[0].MixerStageName})");
        else if (hasDirectInBand)
            dominant = Pick($"带内直接/镜像干扰 ({directBlockerNames[0]})", $"Direct in-band / image interference ({directBlockerNames[0]})");
        else
            dominant = Pick($"临近 B1dB 阻塞点 (S{worstStageIdx} {worstStageName})", $"Near B1dB blocking (S{worstStageIdx} {worstStageName})");

        BlockerSeverity sev = (totalDesenseDb >= 3.0 || (worstB1Margin.HasValue && worstB1Margin.Value <= 0.0))
            ? BlockerSeverity.Critical
            : (totalDesenseDb >= 1.0 || hasDirectInBand || (worstB1Margin.HasValue && worstB1Margin.Value <= 6.0))
                ? BlockerSeverity.Warning
                : BlockerSeverity.Clean;

        return new BlockerAnalysisResult
        {
            NominalNfDb = sum.TotalNfDb,
            BlockedNfDb = blockedNfDb,
            NominalMdsDbm = mdsDbm,
            NominalSensitivityDbm = nomSensDbm,
            EffectiveSensitivityDbm = nomSensDbm + totalDesenseDb,
            BlockingDesenseDb = blockingDesenseDb,
            ReciprocalDesenseDb = recDesenseDb,
            Im3DesenseDb = im3DesenseDb,
            DirectInBandDesenseDb = directInBandDesenseDb,
            TotalDesenseDb = totalDesenseDb,
            TotalInBandIm3InDbm = totalIm3InDbm,
            TotalDirectInBandInDbm = totalDirectInBandInDbm,
            HasDirectInBandBlocker = hasDirectInBand,
            WorstMarginToB1Db = worstB1Margin,
            WorstStageIdx = worstStageIdx,
            WorstStageName = worstStageName,
            DominantMechanism = dominant,
            Severity = sev,
            Traces = traces,
            StageSummaries = stageSummaries,
            Im3Products = im3Products,
            ReciprocalItems = recItems
        };
    }

    public static double ComputeSmallSignalBlockingDropDb(double blockerOutDbm, double stageOp1dbDbm)
    {
        if (!double.IsFinite(blockerOutDbm) || !double.IsFinite(stageOp1dbDbm)) return 0.0;
        double b1Dbm = stageOp1dbDbm - B1OffsetBelowOp1Db;
        double ratio = Math.Pow(10.0, Math.Clamp((blockerOutDbm - b1Dbm) / 10.0, -12.0, 6.0));
        return Math.Max(0.0, 10.0 * Math.Log10(1.0 + CompConst1Db * ratio));
    }

    private static double ResolveBlockerStageGainDb(
        ChainProject project,
        Stage st,
        StageResult sr,
        double blockerFreqMhz,
        OperatingState? state,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap,
        out double stageRejDb)
    {
        stageRejDb = 0.0;
        double stateGainDelta = (state != null && state.StageGainDeltas.TryGetValue(st.Id, out double gd)) ? gd : 0.0;
        double totalGainOffset = stateGainDelta + sr.TempDriftAppliedGainDb;

        if (project.Config.FollowS2pInCascade && s2pMap != null && s2pMap.TryGetValue(st.Id, out var ts) && ts.Points.Count > 0)
        {
            double s21AtSig = S2pPoint.ComplexDb(ts.SampleAt(sr.FreqInMhz).S21);
            double s21AtBlk = S2pPoint.ComplexDb(ts.SampleAt(blockerFreqMhz).S21);
            if (double.IsFinite(s21AtBlk) && double.IsFinite(s21AtSig))
            {
                double sigEff = st.Kind == StageKind.Coupler
                    ? st.ClampCouplerGainDb(s21AtSig + totalGainOffset)
                    : (st.Kind.IsPassive() ? Math.Min(s21AtSig + totalGainOffset, 0.0) : s21AtSig + totalGainOffset);
                double blkEff = st.Kind == StageKind.Coupler
                    ? st.ClampCouplerGainDb(s21AtBlk + totalGainOffset)
                    : (st.Kind.IsPassive() ? Math.Min(s21AtBlk + totalGainOffset, 0.0) : s21AtBlk + totalGainOffset);
                stageRejDb = Math.Max(0.0, sigEff - blkEff);
                return blkEff;
            }
        }

        if (st.Kind is StageKind.Filter or StageKind.SwitchFilterBank)
        {
            int? chOverride = (state != null && state.StageChannelOverrides.TryGetValue(st.Id, out int ch)) ? ch : null;
            double relGainDb = SParamEngine.EvaluateRelativeFilterGainDb(st, sr.FreqInMhz, blockerFreqMhz, chOverride);
            stageRejDb = Math.Max(0.0, -relGainDb);
            return sr.StageGainDb + relGainDb;
        }

        if (st.TrySampleFreqParamTable(blockerFreqMhz, out double ftBlkG, out _, out _, out _)
            && st.TrySampleFreqParamTable(sr.FreqInMhz, out double ftSigG, out _, out _, out _))
        {
            double blkEff = sr.StageGainDb + (ftBlkG - ftSigG);
            if (st.Kind == StageKind.Coupler) blkEff = st.ClampCouplerGainDb(blkEff);
            else if (st.Kind.IsPassive()) blkEff = Math.Min(blkEff, 0.0);
            stageRejDb = Math.Max(0.0, sr.StageGainDb - blkEff);
            return blkEff;
        }

        if (st.Kind == StageKind.Cable && sr.FreqInMhz > 0.0 && blockerFreqMhz > 0.0)
        {
            // Coaxial cable attenuation scales with sqrt(f)
            double scale = Math.Clamp(Math.Sqrt(blockerFreqMhz / sr.FreqInMhz), 0.25, 4.0);
            double lossAtBlk = -Math.Abs(sr.StageGainDb) * scale;
            stageRejDb = Math.Max(0.0, sr.StageGainDb - lossAtBlk);
            return lossAtBlk;
        }

        return sr.StageGainDb;
    }

    private static PhaseNoiseConfig ResolveMixerPhaseNoise(
        IReadOnlyList<PhaseNoiseConfig> profiles,
        Stage mixerStage,
        StageResult sr,
        int mixerOrdinal,
        double bwMhz,
        double mdsDbm)
    {
        if (profiles.Count > 0)
        {
            var byId = profiles.FirstOrDefault(p => p != null && string.Equals(p.StageId, mixerStage.Id, StringComparison.Ordinal));
            if (byId != null) return byId;
            if (mixerOrdinal < profiles.Count && profiles[mixerOrdinal] != null) return profiles[mixerOrdinal];
        }
        double loMhz = sr.EffectiveLoFreqMhz ?? mixerStage.Mixer?.LoFreqMhz ?? 10000.0;
        return PhaseNoiseConfig.DefaultBroadbandLo(loMhz, bwMhz, mdsDbm);
    }
}
