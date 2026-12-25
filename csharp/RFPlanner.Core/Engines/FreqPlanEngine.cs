using System.Globalization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public enum CascadedResponseKind
{
    PrimaryStageImage,
    CascadedPrimaryImage,
    CascadedDoubleImage,
    DirectIfFeedthrough,
    DirectImageFeedthrough,
    DirectFinalFeedthrough
}

public sealed class ActiveMixerNode
{
    public int StageIndex { get; init; }
    public int StageNumber { get; init; }
    public string StageName { get; init; } = "";
    public MixerMode Mode { get; init; }
    public double FreqInMhz { get; init; }
    public double LoFreqMhz { get; init; }
    public double FreqOutMhz { get; init; }
    public double LocalImageMhz { get; init; }
}

public sealed class CascadedImageResponse
{
    public CascadedResponseKind Kind { get; init; }
    public int SourceMixerOrdinal { get; init; }
    public int SourceStageNumber { get; init; }
    public double InputFreqMhz { get; init; }
    public double IntermediateFreqMhz { get; init; }
    public double FinalOutFreqMhz { get; init; }
    public double OffsetFromSystemInputMhz { get; init; }
    public bool OverlapsSystemInputBand { get; init; }
    public bool NearSystemInputBand { get; init; }
    public bool OverlapsIntermediateBand { get; init; }
    public string ShortTag { get; init; } = "";
    public string SymbolicFormula { get; init; } = "";
    public List<(int Sign, string Name, double ValueMhz)> FormulaTerms { get; init; } = new();
    public string PathFormula { get; init; } = "";
    public string RiskNote { get; init; } = "";

    public string FormatNumericSubstitution(bool useGhz)
    {
        if (FormulaTerms.Count == 0)
            return useGhz ? $"{InputFreqMhz * 0.001:0.######}" : $"{InputFreqMhz:0.####}";
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < FormulaTerms.Count; i++)
        {
            var (sign, _, valMhz) = FormulaTerms[i];
            string num = useGhz
                ? (valMhz * 0.001).ToString("0.######", CultureInfo.InvariantCulture)
                : valMhz.ToString("0.####", CultureInfo.InvariantCulture);
            if (i == 0) sb.Append(sign < 0 ? $"−{num}" : num);
            else sb.Append(sign < 0 ? $" − {num}" : $" + {num}");
        }
        return sb.ToString();
    }
}

public sealed class FreqPlanAnalysis
{
    public double SystemInputMhz { get; init; }
    public double FinalOutputMhz { get; init; }
    public double BandwidthMhz { get; init; }
    public List<ActiveMixerNode> ActiveMixers { get; init; } = new();
    public List<CascadedImageResponse> Responses { get; init; } = new();

    public IEnumerable<CascadedImageResponse> GetForMixer(int activeOrdinal) =>
        Responses.Where(r => r.SourceMixerOrdinal == activeOrdinal);

    public int InputOverlapCount => Responses.Count(r => r.OverlapsSystemInputBand);
}

/// <summary>
/// Multi-stage superheterodyne frequency-plan image &amp; feedthrough analyzer.
/// Computes per-stage local images, back-propagated cascaded intermediate-stage images
/// referred to the system input port (both same-sideband primary and opposite-sideband double-image paths),
/// and direct upstream-mixer feedthrough responses that mix directly with downstream mixers.
/// </summary>
public static class FreqPlanEngine
{
    /// <summary>
    /// Computes the output-side local image frequency: for downconversion |2·LO − fIn| (opposite side of LO);
    /// for upconversion |LO − fIn| (the unwanted lower sideband emitted at the mixer output port).
    /// </summary>
    public static double ComputeOutputImageMhz(double freqInMhz, double loFreqMhz, MixerMode mode) =>
        mode == MixerMode.UpConvert
            ? Math.Abs(loFreqMhz - freqInMhz)
            : Math.Abs(2.0 * loFreqMhz - freqInMhz);

    /// <summary>
    /// Computes the unwanted input-port image frequency that converts to the desired output frequency:
    /// for downconversion |2·LO − fIn|; for upconversion fIn + 2·LO (= fOut + LO, down-converting via fIn' − LO = fOut).
    /// </summary>
    public static double ComputeInputPortImageMhz(double freqInMhz, double loFreqMhz, MixerMode mode) =>
        mode == MixerMode.UpConvert
            ? freqInMhz + 2.0 * loFreqMhz
            : Math.Abs(2.0 * loFreqMhz - freqInMhz);

    /// <summary>Backward-compatible alias for <see cref="ComputeOutputImageMhz"/>.</summary>
    public static double ComputeLocalImageMhz(double freqInMhz, double loFreqMhz, MixerMode mode) =>
        ComputeOutputImageMhz(freqInMhz, loFreqMhz, mode);

    public static FreqPlanAnalysis Analyze(
        IReadOnlyList<ActiveMixerNode> activeMixers,
        double systemInputMhz,
        double bandwidthMhz,
        bool includeCascaded = true)
    {
        double bw = Math.Max(bandwidthMhz, 1e-5);
        double finalOut = activeMixers.Count > 0 ? activeMixers[^1].FreqOutMhz : systemInputMhz;
        var result = new FreqPlanAnalysis
        {
            SystemInputMhz = systemInputMhz,
            FinalOutputMhz = finalOut,
            BandwidthMhz = bw,
            ActiveMixers = activeMixers.ToList()
        };

        if (activeMixers.Count == 0)
            return result;

        var raw = new List<CascadedImageResponse>();

        // Local-only mode: report each active mixer's own single-stage local image without multi-stage back-propagation
        if (!includeCascaded)
        {
            for (int k = 0; k < activeMixers.Count; k++)
            {
                var mk = activeMixers[k];
                bool isUp = mk.Mode == MixerMode.UpConvert;
                double imgMhz = isUp
                    ? ComputeOutputImageMhz(mk.FreqInMhz, mk.LoFreqMhz, mk.Mode)
                    : ComputeInputPortImageMhz(mk.FreqInMhz, mk.LoFreqMhz, mk.Mode);
                if (imgMhz <= 1e-4) continue;
                int ord1 = k + 1;
                var terms = isUp
                    ? NormalizeLeadingSign(mk.LoFreqMhz >= mk.FreqInMhz
                        ? [(+1, $"LO{ord1}", mk.LoFreqMhz), (-1, $"IF{ord1}", mk.FreqInMhz)]
                        : [(+1, $"IF{ord1}", mk.FreqInMhz), (-1, $"LO{ord1}", mk.LoFreqMhz)])
                    : NormalizeLeadingSign(BuildLocalImageTerms(mk, ord1));
                string stageTag = isUp
                    ? (k == 0 ? Pick("一混下边带", "M1 LSB") : (k == 1 ? Pick("二混下边带", "M2 LSB") : Pick($"{ord1}混下边带", $"M{ord1} LSB")))
                    : (k == 0 ? Pick("一混镜像", "M1 Image") : (k == 1 ? Pick("二混镜像", "M2 Image") : Pick($"{ord1}混镜像", $"M{ord1} Image")));
                string path = isUp
                    ? Pick($"{FmtMhz(mk.FreqInMhz)} →[S{mk.StageNumber}输出下边带] {FmtMhz(imgMhz)} (主频 {FmtMhz(mk.FreqOutMhz)})",
                           $"{FmtMhz(mk.FreqInMhz)} →[S{mk.StageNumber} Output LSB] {FmtMhz(imgMhz)} (Main {FmtMhz(mk.FreqOutMhz)})")
                    : Pick($"{FmtMhz(imgMhz)} →[S{mk.StageNumber}本级镜像] {FmtMhz(mk.FreqOutMhz)}",
                           $"{FmtMhz(imgMhz)} →[S{mk.StageNumber} Local Image] {FmtMhz(mk.FreqOutMhz)}");
                raw.Add(MakeResponse(
                    CascadedResponseKind.PrimaryStageImage,
                    sourceOrd: k,
                    sourceStageNum: mk.StageNumber,
                    inputFreqMhz: imgMhz,
                    intermFreqMhz: imgMhz,
                    finalOutMhz: mk.FreqOutMhz,
                    sysInMhz: isUp ? mk.FreqOutMhz : (k == 0 ? systemInputMhz : mk.FreqInMhz),
                    sourceDesiredInMhz: isUp ? mk.FreqOutMhz : mk.FreqInMhz,
                    bwMhz: bw,
                    shortTag: stageTag,
                    symbolicFormula: FormatSignedTerms(terms),
                    formulaTerms: terms,
                    pathFormula: path,
                    checkSystemInputOverlap: !isUp && k == 0));
            }
            result.Responses.AddRange(raw);
            return result;
        }

        // 1. Stage-0 primary input-port image at system input port (retain even 0 MHz co-channel / zero-IF self-image collisions!)
        var m0 = activeMixers[0];
        double m0InputImg = ComputeInputPortImageMhz(m0.FreqInMhz, m0.LoFreqMhz, m0.Mode);
        if (m0InputImg > 1e-4)
        {
            string downstreamChain = BuildDownstreamDesiredSuffix(activeMixers, 1);
            string path = $"{FmtMhz(m0InputImg)} →[S{m0.StageNumber}{Pick("镜像", " Image")}] {FmtMhz(m0.FreqOutMhz)}{downstreamChain}";
            var terms0 = NormalizeLeadingSign(BuildLocalImageTerms(m0, 1));
            raw.Add(MakeResponse(
                CascadedResponseKind.PrimaryStageImage,
                sourceOrd: 0,
                sourceStageNum: m0.StageNumber,
                inputFreqMhz: m0InputImg,
                intermFreqMhz: m0InputImg,
                finalOutMhz: finalOut,
                sysInMhz: systemInputMhz,
                sourceDesiredInMhz: m0.FreqInMhz,
                bwMhz: bw,
                shortTag: m0.Mode == MixerMode.UpConvert ? Pick("一混输入镜像", "M1 In Image") : Pick("一混镜像", "M1 Image"),
                symbolicFormula: FormatSignedTerms(terms0),
                formulaTerms: terms0,
                pathFormula: path));
        }

        // 2. For every downstream mixer k >= 1:
        //    (a) Back-propagate mixer k's input-port image through upstream mixers M_{k-1}..M_0 to system input RF
        //        (yields same-sideband cascaded 2nd/Nth image + opposite-sideband double-image)
        //    (b) Identify direct RF->IF feedthrough paths where an external input leaks through upstream mixers
        //        without conversion and mixes directly with mixer k (both at fIn_k and at fImg_k)
        for (int k = 1; k < activeMixers.Count; k++)
        {
            var mk = activeMixers[k];
            string downstreamChain = BuildDownstreamDesiredSuffix(activeMixers, k + 1);
            string stageOrdCn = k == 1 ? "二次" : $"{k + 1}级";
            string stageOrdEn = $"M{k + 1}";
            int mkOrd1 = k + 1;

            // Input-port image frequency of mixer k that converts to mk.FreqOutMhz:
            // - Downconvert: |2*LO - fIn| (opposite side of LO)
            // - Upconvert:   fOut + LO (unwanted upper input that down-converts via fIn' - LO = fOut)
            double inputPortImgK = ComputeInputPortImageMhz(mk.FreqInMhz, mk.LoFreqMhz, mk.Mode);

            if (inputPortImgK > 1e-4)
            {
                string tailImgPath = $" →[S{mk.StageNumber}{Pick("镜像", " Image")}] {FmtMhz(mk.FreqOutMhz)}{downstreamChain}";
                var initialTerms = BuildLocalImageTerms(mk, mkOrd1);
                var branches = new List<(double FreqMhz, int ImageFlips, string ChainText, List<(int Sign, string Name, double ValueMhz)> Terms)>
                {
                    (inputPortImgK, 0, FmtMhz(inputPortImgK) + tailImgPath, initialTerms)
                };

                // Back-propagate through upstream mixers j = k-1 .. 0
                int maxFlips = Math.Min(activeMixers.Count, 4);
                for (int j = k - 1; j >= 0; j--)
                {
                    var mj = activeMixers[j];
                    string loTok = $"LO{j + 1}";
                    var nextBranches = new List<(double FreqMhz, int ImageFlips, string ChainText, List<(int Sign, string Name, double ValueMhz)> Terms)>();

                    foreach (var br in branches)
                    {
                        foreach (var (prevFreq, isImageSide, op) in BackPropagateOneMixer(br.FreqMhz, mj))
                        {
                            int flips = br.ImageFlips + (isImageSide ? 1 : 0);
                            // Keep all genuine 1x1 multi-stage image flip paths (up to 4 mixers) while bounding combinatorial blowup on 5+ mixers
                            if (flips > maxFlips) continue;
                            string hopTag = isImageSide ? $"S{mj.StageNumber}{Pick("镜像", " Image")}" : $"S{mj.StageNumber}{Pick("主路", " Main")}";
                            var nextTerms = CombineTerms(loTok, mj.LoFreqMhz, br.Terms, op);
                            nextBranches.Add((prevFreq, flips, $"{FmtMhz(prevFreq)} →[{hopTag}] {br.ChainText}", nextTerms));
                        }
                    }

                    if (nextBranches.Count > 64)
                        nextBranches = nextBranches.OrderBy(b => b.ImageFlips).Take(64).ToList();
                    branches = nextBranches;
                    if (branches.Count == 0) break;
                }

                foreach (var br in branches)
                {
                    if (br.FreqMhz <= 1e-4) continue;
                    bool isDouble = br.ImageFlips > 0;
                    string tag = br.ImageFlips switch
                    {
                        0 => Pick($"{stageOrdCn}镜像", $"{stageOrdEn} Image"),
                        1 => Pick($"{stageOrdCn}双镜像", $"{stageOrdEn} Double Img"),
                        _ => Pick($"{stageOrdCn}{br.ImageFlips + 1}重镜像", $"{stageOrdEn} {br.ImageFlips + 1}x Image")
                    };
                    var normTerms = NormalizeLeadingSign(br.Terms);
                    raw.Add(MakeResponse(
                        isDouble ? CascadedResponseKind.CascadedDoubleImage : CascadedResponseKind.CascadedPrimaryImage,
                        sourceOrd: k,
                        sourceStageNum: mk.StageNumber,
                        inputFreqMhz: br.FreqMhz,
                        intermFreqMhz: inputPortImgK,
                        finalOutMhz: finalOut,
                        sysInMhz: systemInputMhz,
                        sourceDesiredInMhz: mk.FreqInMhz,
                        bwMhz: bw,
                        shortTag: tag,
                        symbolicFormula: FormatSignedTerms(normTerms),
                        formulaTerms: normTerms,
                        pathFormula: br.ChainText));
                }
            }

            // Direct feedthrough through upstream mixers (M_0..M_{k-1} RF->IF leakage) directly into mixer k
            string bypassStages = string.Join("·", activeMixers.Take(k).Select(m => $"S{m.StageNumber}"));

            // (b1) External signal at IF_k (= mk.FreqInMhz) leaks straight through upstream mixers and mixes with mk desired sideband
            if (mk.FreqInMhz > 1e-4)
            {
                string path = $"{FmtMhz(mk.FreqInMhz)} →[{bypassStages}{Pick("直通", " Thru")}] →[S{mk.StageNumber}{Pick("主路", " Main")}] {FmtMhz(mk.FreqOutMhz)}{downstreamChain}";
                raw.Add(MakeResponse(
                    CascadedResponseKind.DirectIfFeedthrough,
                    sourceOrd: k,
                    sourceStageNum: mk.StageNumber,
                    inputFreqMhz: mk.FreqInMhz,
                    intermFreqMhz: mk.FreqInMhz,
                    finalOutMhz: finalOut,
                    sysInMhz: systemInputMhz,
                    sourceDesiredInMhz: mk.FreqInMhz,
                    bwMhz: bw,
                    shortTag: k == 1 ? Pick("一中频直通", "IF1 Feedthru") : Pick($"{k}中频直通", $"IF{k} Feedthru"),
                    symbolicFormula: Pick($"IF{k} 直通", $"IF{k} Feedthrough"),
                    formulaTerms: [(+1, $"IF{k}", mk.FreqInMhz)],
                    pathFormula: path,
                    checkIntermOverlap: false));
            }

            // (b2) External signal at mk's image frequency leaks straight through upstream mixers and hits mk's image sideband
            if (inputPortImgK > 1e-4 && Math.Abs(inputPortImgK - mk.FreqInMhz) > 1e-4)
            {
                string path = $"{FmtMhz(inputPortImgK)} →[{bypassStages}{Pick("直通", " Thru")}] →[S{mk.StageNumber}{Pick("镜像", " Image")}] {FmtMhz(mk.FreqOutMhz)}{downstreamChain}";
                var localTerms = NormalizeLeadingSign(BuildLocalImageTerms(mk, mkOrd1));
                raw.Add(MakeResponse(
                    CascadedResponseKind.DirectImageFeedthrough,
                    sourceOrd: k,
                    sourceStageNum: mk.StageNumber,
                    inputFreqMhz: inputPortImgK,
                    intermFreqMhz: inputPortImgK,
                    finalOutMhz: finalOut,
                    sysInMhz: systemInputMhz,
                    sourceDesiredInMhz: mk.FreqInMhz,
                    bwMhz: bw,
                    shortTag: k == 1 ? Pick("二镜直通", "M2 Img Thru") : Pick($"{k + 1}镜直通", $"M{k + 1} Img Thru"),
                    symbolicFormula: FormatSignedTerms(localTerms),
                    formulaTerms: localTerms,
                    pathFormula: path));
            }
        }

        // 3. Final IF direct feedthrough across entire mixer chain (including co-channel translators where finalOut == systemInputMhz)
        if (finalOut > 1e-4)
        {
            string allBypass = string.Join("·", activeMixers.Select(m => $"S{m.StageNumber}"));
            raw.Add(MakeResponse(
                CascadedResponseKind.DirectFinalFeedthrough,
                sourceOrd: activeMixers.Count - 1,
                sourceStageNum: activeMixers[^1].StageNumber,
                inputFreqMhz: finalOut,
                intermFreqMhz: finalOut,
                finalOutMhz: finalOut,
                sysInMhz: systemInputMhz,
                sourceDesiredInMhz: finalOut,
                bwMhz: bw,
                shortTag: Pick("终频直通", "Final IF Thru"),
                symbolicFormula: Pick($"IF{activeMixers.Count} 直通", $"IF{activeMixers.Count} Feedthrough"),
                formulaTerms: [(+1, $"IF{activeMixers.Count}", finalOut)],
                pathFormula: $"{FmtMhz(finalOut)} →[{allBypass}{Pick("全直通", " All-Thru")}] {FmtMhz(finalOut)}",
                checkIntermOverlap: false));
        }

        // Deduplicate numerically coincident (Kind, SourceMixerOrdinal, InputFreqMhz) entries without merging distinct narrowband responses
        foreach (var item in raw)
        {
            bool dup = result.Responses.Any(r =>
                r.Kind == item.Kind
                && r.SourceMixerOrdinal == item.SourceMixerOrdinal
                && Math.Abs(r.InputFreqMhz - item.InputFreqMhz) < 1e-4);
            if (!dup)
                result.Responses.Add(item);
        }

        return result;
    }

    private enum BackPropOp { LoMinusTarget, LoPlusTarget, TargetMinusLo }

    private enum PhysicalMixerBranch { HighSideDown, LowSideDown, UpConvert }

    /// <summary>
    /// Determines the actual physical sideband from (Mode, LoFreqMhz, FreqInMhz) so manual LO tuning
    /// across FreqInMhz never emits a contradictory algebraic formula or swaps desired/image branches.
    /// </summary>
    private static PhysicalMixerBranch ResolvePhysicalBranch(ActiveMixerNode m)
    {
        if (m.Mode == MixerMode.UpConvert)
            return PhysicalMixerBranch.UpConvert;
        return m.LoFreqMhz >= m.FreqInMhz
            ? PhysicalMixerBranch.HighSideDown
            : PhysicalMixerBranch.LowSideDown;
    }

    private static List<(int Sign, string Name, double ValueMhz)> BuildLocalImageTerms(ActiveMixerNode m, int ord1)
    {
        string lo = $"LO{ord1}";
        string outTok = m.Mode == MixerMode.UpConvert ? $"RF{ord1}" : $"IF{ord1}";
        return ResolvePhysicalBranch(m) switch
        {
            PhysicalMixerBranch.HighSideDown => [(+1, lo, m.LoFreqMhz), (+1, outTok, m.FreqOutMhz)],
            PhysicalMixerBranch.LowSideDown => m.LoFreqMhz >= m.FreqOutMhz
                ? [(+1, lo, m.LoFreqMhz), (-1, outTok, m.FreqOutMhz)]
                : [(+1, outTok, m.FreqOutMhz), (-1, lo, m.LoFreqMhz)],
            _ => [(+1, lo, m.LoFreqMhz), (+1, outTok, m.FreqOutMhz)]
        };
    }

    private static List<(int Sign, string Name, double ValueMhz)> CombineTerms(
        string loTok, double loValMhz, List<(int Sign, string Name, double ValueMhz)> targetTerms, BackPropOp op)
    {
        var res = new List<(int Sign, string Name, double ValueMhz)>(targetTerms.Count + 1);
        switch (op)
        {
            case BackPropOp.LoMinusTarget:
                res.Add((+1, loTok, loValMhz));
                foreach (var (s, n, v) in targetTerms) res.Add((-s, n, v));
                break;
            case BackPropOp.LoPlusTarget:
                res.Add((+1, loTok, loValMhz));
                res.AddRange(targetTerms);
                break;
            case BackPropOp.TargetMinusLo:
                res.AddRange(targetTerms);
                res.Add((-1, loTok, loValMhz));
                break;
        }
        return res;
    }

    private static List<(int Sign, string Name, double ValueMhz)> NormalizeLeadingSign(List<(int Sign, string Name, double ValueMhz)> terms)
    {
        var ordered = terms.ToList();
        if (ordered.Count > 0 && ordered[0].Sign < 0)
        {
            int posIdx = ordered.FindIndex(t => t.Sign > 0);
            if (posIdx > 0)
            {
                var pos = ordered[posIdx];
                ordered.RemoveAt(posIdx);
                ordered.Insert(0, pos);
            }
        }
        return ordered;
    }

    private static string FormatSignedTerms(List<(int Sign, string Name, double ValueMhz)> terms)
    {
        if (terms.Count == 0) return "";
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < terms.Count; i++)
        {
            var (sign, name, _) = terms[i];
            if (i == 0)
                sb.Append(sign < 0 ? $"−{name}" : name);
            else
                sb.Append(sign < 0 ? $" − {name}" : $" + {name}");
        }
        return sb.ToString();
    }

    private static IEnumerable<(double PrevFreqMhz, bool IsImageSide, BackPropOp Op)> BackPropagateOneMixer(double targetOutMhz, ActiveMixerNode m)
    {
        if (targetOutMhz <= 1e-4) yield break;

        switch (ResolvePhysicalBranch(m))
        {
            case PhysicalMixerBranch.HighSideDown:
                // Desired sideband: LO - fIn = targetOut => fIn = LO - targetOut
                if (m.LoFreqMhz > targetOutMhz + 1e-4)
                    yield return (m.LoFreqMhz - targetOutMhz, false, BackPropOp.LoMinusTarget);
                else if (targetOutMhz > m.LoFreqMhz + 1e-4)
                    // Folded sum-frequency input: fIn + LO = targetOut => fIn = targetOut - LO
                    yield return (targetOutMhz - m.LoFreqMhz, true, BackPropOp.TargetMinusLo);
                // Image sideband: fIn - LO = targetOut => fIn = LO + targetOut
                yield return (m.LoFreqMhz + targetOutMhz, true, BackPropOp.LoPlusTarget);
                break;

            case PhysicalMixerBranch.LowSideDown:
                // Desired sideband: fIn - LO = targetOut => fIn = LO + targetOut
                yield return (m.LoFreqMhz + targetOutMhz, false, BackPropOp.LoPlusTarget);
                // Image sideband: LO - fIn = targetOut (or folded fIn = targetOut - LO if targetOut > LO)
                if (m.LoFreqMhz > targetOutMhz + 1e-4)
                    yield return (m.LoFreqMhz - targetOutMhz, true, BackPropOp.LoMinusTarget);
                else if (targetOutMhz > m.LoFreqMhz + 1e-4)
                    yield return (targetOutMhz - m.LoFreqMhz, true, BackPropOp.TargetMinusLo);
                break;

            case PhysicalMixerBranch.UpConvert:
                // Desired sideband: fIn + LO = targetOut => fIn = targetOut - LO
                if (targetOutMhz > m.LoFreqMhz + 1e-4)
                    yield return (targetOutMhz - m.LoFreqMhz, false, BackPropOp.TargetMinusLo);
                // Opposite sideband: fIn - LO = targetOut => fIn = targetOut + LO
                yield return (targetOutMhz + m.LoFreqMhz, true, BackPropOp.LoPlusTarget);
                if (m.LoFreqMhz > targetOutMhz + 1e-4)
                    yield return (m.LoFreqMhz - targetOutMhz, true, BackPropOp.LoMinusTarget);
                break;
        }
    }

    private static string BuildDownstreamDesiredSuffix(IReadOnlyList<ActiveMixerNode> mixers, int startIdx)
    {
        if (startIdx >= mixers.Count) return "";
        var sb = new System.Text.StringBuilder();
        for (int i = startIdx; i < mixers.Count; i++)
            sb.Append($" →[S{mixers[i].StageNumber}] {FmtMhz(mixers[i].FreqOutMhz)}");
        return sb.ToString();
    }

    private static CascadedImageResponse MakeResponse(
        CascadedResponseKind kind,
        int sourceOrd,
        int sourceStageNum,
        double inputFreqMhz,
        double intermFreqMhz,
        double finalOutMhz,
        double sysInMhz,
        double sourceDesiredInMhz,
        double bwMhz,
        string shortTag,
        string symbolicFormula,
        List<(int Sign, string Name, double ValueMhz)> formulaTerms,
        string pathFormula,
        bool checkIntermOverlap = true,
        bool checkSystemInputOverlap = true)
    {
        double offset = inputFreqMhz - sysInMhz;
        double absOff = Math.Abs(offset);
        bool overlapsIn = checkSystemInputOverlap && absOff < bwMhz;
        bool nearIn = checkSystemInputOverlap && !overlapsIn && absOff < bwMhz * 1.5;
        bool overlapsInterm = checkIntermOverlap && Math.Abs(intermFreqMhz - sourceDesiredInMhz) < bwMhz;

        string risk;
        string offFmt = absOff < 1.0 ? offset.ToString("+0.####;-0.####;0", CultureInfo.InvariantCulture) : offset.ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture);
        if (overlapsIn)
            risk = Pick($"⚠ 落入系统输入通带（偏移 {offFmt} MHz，前置射频滤波无法抑制）",
                        $"⚠ Falls inside system input passband (offset {offFmt} MHz; RF preselector cannot reject)");
        else if (overlapsInterm && (kind is CascadedResponseKind.CascadedPrimaryImage or CascadedResponseKind.CascadedDoubleImage || !checkSystemInputOverlap))
            risk = Pick("⚠ 落入中间中频通带（中频滤波难以完全抑制，建议提高后级中频或加镜像抑制混频）",
                        "⚠ Falls inside intermediate IF passband (consider raising IF or using an image-reject mixer)");
        else if (nearIn)
            risk = Pick($"⚠ 紧邻系统输入通带（偏移 {offFmt} MHz，需高矩形系数预选滤波）",
                        $"⚠ Adjacent to system input passband (offset {offFmt} MHz; requires steep preselector skirt)");
        else if (kind is CascadedResponseKind.DirectIfFeedthrough or CascadedResponseKind.DirectImageFeedthrough or CascadedResponseKind.DirectFinalFeedthrough)
            risk = Pick("直通泄漏路径：依赖前级混频 RF→IF 隔离度与射频预选带通滤波抑制",
                        "Direct feedthrough path: depends on upstream RF→IF mixer isolation and RF preselector BPF");
        else
            risk = Pick("依赖射频预选滤波与中频带通滤波联合抑制",
                        "Suppressed jointly by RF preselector and IF bandpass filtering");

        return new CascadedImageResponse
        {
            Kind = kind,
            SourceMixerOrdinal = sourceOrd,
            SourceStageNumber = sourceStageNum,
            InputFreqMhz = inputFreqMhz,
            IntermediateFreqMhz = intermFreqMhz,
            FinalOutFreqMhz = finalOutMhz,
            OffsetFromSystemInputMhz = offset,
            OverlapsSystemInputBand = overlapsIn,
            NearSystemInputBand = nearIn,
            OverlapsIntermediateBand = overlapsInterm,
            ShortTag = shortTag,
            SymbolicFormula = symbolicFormula,
            FormulaTerms = formulaTerms,
            PathFormula = pathFormula,
            RiskNote = risk
        };
    }

    private static string FmtMhz(double mhz) => mhz >= 1000.0
        ? $"{mhz * 0.001:0.###}G"
        : mhz < 1.0 ? $"{mhz * 1000.0:0.##}k" : $"{mhz:0.#}M";
}
