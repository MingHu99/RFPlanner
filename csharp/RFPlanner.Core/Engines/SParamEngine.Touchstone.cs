using System.Globalization;
using System.Numerics;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public readonly record struct S2pPoint(double FreqMhz, Complex S11, Complex S21, Complex S12, Complex S22)
{
    public static double ComplexDb(Complex c) => 20.0 * Math.Log10(Math.Max(c.Magnitude, 1e-12));
}

public readonly record struct S2pNoisePoint(
    double FreqMhz,
    double NfMinDb,
    double GammaOptMag,
    double GammaOptDeg,
    double RnNormalized);

public sealed class Touchstone2Port
{
    public string Name { get; init; } = "file.s2p";
    public double Z0Ohm { get; init; } = 50.0;
    /// <summary>Reference impedance for Touchstone noise parameters (Option Line # ... R per Touchstone 2.0 spec).</summary>
    public double NoiseZ0Ohm { get; init; } = 50.0;
    public List<S2pPoint> Points { get; init; } = new();
    public List<S2pNoisePoint> NoisePoints { get; init; } = new();
    public string? RawText { get; init; }

    public static Touchstone2Port Parse(string name, string text)
    {
        double freqScaleToMhz = 1000.0; // Default GHz per Touchstone spec
        string fmt = "MA";
        double optionLineR = 50.0;
        double z0Port1 = 50.0;
        double z0Port2 = 50.0;
        bool hasExplicitReference = false;
        var referenceVals = new List<double>(2);
        bool expectingReferenceLine = false;
        string? pendingV2Keyword = null;
        bool inInfoBlock = false;
        int numPorts = 2;
        string matrixFormat = "FULL"; // FULL | UPPER | LOWER
        var tokens = new List<double>();
        var noiseTokens = new List<double>();
        bool inNoiseSection = false;
        bool isV2 = false;
        bool twoPortOrder1221 = false;
        int? declaredNumFreqs = null;
        int? declaredNumNoiseFreqs = null;
        double lastCompleteFreq = double.NegativeInfinity;
        List<double>? pendingV1FiveCol = null;

        using var reader = new StringReader(text);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) != null)
        {
            int bang = rawLine.IndexOf('!');
            string line = (bang >= 0 ? rawLine[..bang] : rawLine).Trim();
            if (string.IsNullOrEmpty(line)) continue;

            if (inInfoBlock)
            {
                if (line.StartsWith("[End Information]", StringComparison.OrdinalIgnoreCase))
                    inInfoBlock = false;
                continue;
            }

            // Touchstone 2.0 bracketed metadata / section headers
            if (line.StartsWith('['))
            {
                expectingReferenceLine = false;
                pendingV2Keyword = null;
                if (line.StartsWith("[End]", StringComparison.OrdinalIgnoreCase))
                    break;
                if (line.StartsWith("[Begin Information]", StringComparison.OrdinalIgnoreCase))
                {
                    isV2 = true;
                    inInfoBlock = true;
                    continue;
                }
                if (line.StartsWith("[Version]", StringComparison.OrdinalIgnoreCase))
                {
                    string ver = line["[Version]".Length..].Trim();
                    if (string.IsNullOrEmpty(ver)) pendingV2Keyword = "VERSION";
                    else if (ver.StartsWith("2", StringComparison.Ordinal)) isV2 = true;
                    continue;
                }
                if (line.StartsWith("[Number of Ports]", StringComparison.OrdinalIgnoreCase))
                {
                    isV2 = true;
                    string npStr = line["[Number of Ports]".Length..].Trim();
                    if (string.IsNullOrEmpty(npStr))
                        pendingV2Keyword = "NUM_PORTS";
                    else if (!int.TryParse(npStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out numPorts) || numPorts != 2)
                        throw new FormatException(Pick($"仅支持 2 端口 Touchstone (.s2p) 文件（检测到 [Number of Ports] {npStr}）", $"Only 2-port Touchstone (.s2p) files are supported (found [Number of Ports] {npStr})"));
                    continue;
                }
                if (line.StartsWith("[Matrix Format]", StringComparison.OrdinalIgnoreCase))
                {
                    isV2 = true;
                    string mf = line["[Matrix Format]".Length..].Trim().ToUpperInvariant();
                    if (string.IsNullOrEmpty(mf))
                        pendingV2Keyword = "MATRIX_FORMAT";
                    else if (mf is "FULL" or "UPPER" or "LOWER")
                        matrixFormat = mf;
                    else
                        throw new FormatException(Pick($"不支持的 Touchstone [Matrix Format]：「{mf}」", $"Unsupported Touchstone [Matrix Format]: \"{mf}\""));
                    continue;
                }
                if (line.StartsWith("[Noise Data]", StringComparison.OrdinalIgnoreCase))
                {
                    isV2 = true;
                    inNoiseSection = true;
                    continue;
                }
                if (line.StartsWith("[Network Data]", StringComparison.OrdinalIgnoreCase))
                {
                    inNoiseSection = false;
                    continue;
                }
                if (line.StartsWith("[Two-Port Data Order]", StringComparison.OrdinalIgnoreCase))
                {
                    isV2 = true;
                    string ord = line["[Two-Port Data Order]".Length..].Trim();
                    if (string.IsNullOrEmpty(ord))
                        pendingV2Keyword = "DATA_ORDER";
                    else if (ord.Equals("12_21", StringComparison.OrdinalIgnoreCase))
                        twoPortOrder1221 = true;
                    else if (ord.Equals("21_12", StringComparison.OrdinalIgnoreCase))
                        twoPortOrder1221 = false;
                    else
                        throw new FormatException(Pick($"不支持的 Touchstone [Two-Port Data Order]：「{ord}」", $"Unsupported Touchstone [Two-Port Data Order]: \"{ord}\""));
                    continue;
                }
                if (line.StartsWith("[Number of Frequencies]", StringComparison.OrdinalIgnoreCase))
                {
                    isV2 = true;
                    string nfStr = line["[Number of Frequencies]".Length..].Trim();
                    if (string.IsNullOrEmpty(nfStr))
                        pendingV2Keyword = "NUM_FREQS";
                    else if (!int.TryParse(nfStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int nfVal) || nfVal <= 0)
                        throw new FormatException(Pick($"Touchstone [Number of Frequencies] 无效：「{nfStr}」", $"Invalid Touchstone [Number of Frequencies]: \"{nfStr}\""));
                    else
                        declaredNumFreqs = nfVal;
                    continue;
                }
                if (line.StartsWith("[Number of Noise Frequencies]", StringComparison.OrdinalIgnoreCase))
                {
                    isV2 = true;
                    string nnStr = line["[Number of Noise Frequencies]".Length..].Trim();
                    if (string.IsNullOrEmpty(nnStr))
                        pendingV2Keyword = "NUM_NOISE_FREQS";
                    else if (!int.TryParse(nnStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int nnVal) || nnVal < 0)
                        throw new FormatException(Pick($"Touchstone [Number of Noise Frequencies] 无效：「{nnStr}」", $"Invalid Touchstone [Number of Noise Frequencies]: \"{nnStr}\""));
                    else
                        declaredNumNoiseFreqs = nnVal;
                    continue;
                }
                if (line.StartsWith("[Mixed-Mode Order]", StringComparison.OrdinalIgnoreCase))
                {
                    throw new FormatException(Pick("暂不支持混合模式 Touchstone ([Mixed-Mode Order]) 文件，请提供单端 2 端口 .s2p 文件", "Mixed-mode Touchstone ([Mixed-Mode Order]) files are not supported; provide a single-ended 2-port .s2p file"));
                }
                if (line.StartsWith("[Reference]", StringComparison.OrdinalIgnoreCase))
                {
                    isV2 = true;
                    referenceVals.Clear();
                    var refParts = line["[Reference]".Length..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    ParseReferenceImpedances(refParts, referenceVals, ref z0Port1, ref z0Port2, ref hasExplicitReference);
                    expectingReferenceLine = referenceVals.Count < numPorts;
                    continue;
                }
                continue;
            }

            if (pendingV2Keyword != null && !line.StartsWith('#'))
            {
                string kw = pendingV2Keyword;
                pendingV2Keyword = null;
                switch (kw)
                {
                    case "VERSION":
                        if (line.StartsWith("2", StringComparison.Ordinal)) isV2 = true;
                        break;
                    case "NUM_PORTS":
                        if (!int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out numPorts) || numPorts != 2)
                            throw new FormatException(Pick($"仅支持 2 端口 Touchstone (.s2p) 文件（检测到 [Number of Ports] {line}）", $"Only 2-port Touchstone (.s2p) files are supported (found [Number of Ports] {line})"));
                        break;
                    case "MATRIX_FORMAT":
                        string mfLine = line.ToUpperInvariant();
                        if (mfLine is "FULL" or "UPPER" or "LOWER") matrixFormat = mfLine;
                        else throw new FormatException(Pick($"不支持的 Touchstone [Matrix Format]：「{mfLine}」", $"Unsupported Touchstone [Matrix Format]: \"{mfLine}\""));
                        break;
                    case "DATA_ORDER":
                        if (line.Equals("12_21", StringComparison.OrdinalIgnoreCase)) twoPortOrder1221 = true;
                        else if (line.Equals("21_12", StringComparison.OrdinalIgnoreCase)) twoPortOrder1221 = false;
                        else throw new FormatException(Pick($"不支持的 Touchstone [Two-Port Data Order]：「{line}」", $"Unsupported Touchstone [Two-Port Data Order]: \"{line}\""));
                        break;
                    case "NUM_FREQS":
                        if (!int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out int nfLineVal) || nfLineVal <= 0)
                            throw new FormatException(Pick($"Touchstone [Number of Frequencies] 无效：「{line}」", $"Invalid Touchstone [Number of Frequencies]: \"{line}\""));
                        declaredNumFreqs = nfLineVal;
                        break;
                    case "NUM_NOISE_FREQS":
                        if (!int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out int nnLineVal) || nnLineVal < 0)
                            throw new FormatException(Pick($"Touchstone [Number of Noise Frequencies] 无效：「{line}」", $"Invalid Touchstone [Number of Noise Frequencies]: \"{line}\""));
                        declaredNumNoiseFreqs = nnLineVal;
                        break;
                }
                continue;
            }

            if (expectingReferenceLine && !line.StartsWith('#'))
            {
                var refParts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                ParseReferenceImpedances(refParts, referenceVals, ref z0Port1, ref z0Port2, ref hasExplicitReference);
                expectingReferenceLine = referenceVals.Count < numPorts;
                continue;
            }

            if (line.StartsWith('#'))
            {
                expectingReferenceLine = false;
                pendingV2Keyword = null;
                string[] parts = line[1..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    switch (parts[i].ToUpperInvariant())
                    {
                        case "HZ": freqScaleToMhz = 1e-6; break;
                        case "KHZ": freqScaleToMhz = 1e-3; break;
                        case "MHZ": freqScaleToMhz = 1.0; break;
                        case "GHZ": freqScaleToMhz = 1000.0; break;
                        case "S": break;
                        case "Y":
                        case "Z":
                        case "G":
                        case "H":
                            throw new FormatException(Pick($"暂不支持非 S 参数 Touchstone 格式（检测到 {parts[i].ToUpperInvariant()} 参数），请提供 S 参数 .s2p 文件", $"Non-S-parameter Touchstone format ({parts[i].ToUpperInvariant()}) is not supported; provide an S-parameter .s2p file"));
                        case "RI": fmt = "RI"; break;
                        case "MA": fmt = "MA"; break;
                        case "DB": fmt = "DB"; break;
                        case "R":
                            if (i + 1 < parts.Length && double.TryParse(parts[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double rVal) && double.IsFinite(rVal) && rVal > 0.0)
                            {
                                optionLineR = rVal;
                                if (!hasExplicitReference)
                                {
                                    z0Port1 = rVal;
                                    z0Port2 = rVal;
                                }
                                i++;
                            }
                            break;
                    }
                }
                continue;
            }

            var lineVals = new List<double>(9);
            foreach (string tok in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v))
                    throw new FormatException(Pick($"Touchstone .s2p 数据行包含无效数值：「{tok}」", $"Touchstone .s2p data line contains invalid number: \"{tok}\""));
                lineVals.Add(v);
            }
            if (lineVals.Count == 0) continue;

            int colsPerPoint = matrixFormat == "FULL" ? 9 : 7;

            // Resolve a buffered 5-column Touchstone 1.0 candidate row once the next data line arrives:
            // if followed by a 4-column continuation line, treat the 5+4 pair as a wrapped S2P row (even on descending sweeps);
            // otherwise treat it as the start of the Touchstone 1.0 5-column noise block.
            if (pendingV1FiveCol != null)
            {
                if (lineVals.Count == 4)
                {
                    tokens.AddRange(pendingV1FiveCol);
                    tokens.AddRange(lineVals);
                    lastCompleteFreq = tokens[^colsPerPoint];
                    pendingV1FiveCol = null;
                    continue;
                }
                inNoiseSection = true;
                noiseTokens.AddRange(pendingV1FiveCol);
                pendingV1FiveCol = null;
            }

            if (!isV2 && !inNoiseSection && colsPerPoint == 9
                && tokens.Count >= 9 && tokens.Count % 9 == 0
                && lineVals.Count == 5 && lineVals[0] <= lastCompleteFreq)
            {
                pendingV1FiveCol = lineVals;
                continue;
            }

            if (inNoiseSection)
            {
                noiseTokens.AddRange(lineVals);
            }
            else
            {
                tokens.AddRange(lineVals);
                if (tokens.Count >= colsPerPoint && tokens.Count % colsPerPoint == 0)
                    lastCompleteFreq = tokens[^colsPerPoint];
            }
        }

        if (pendingV1FiveCol != null)
        {
            noiseTokens.AddRange(pendingV1FiveCol);
            pendingV1FiveCol = null;
        }

        int stride = matrixFormat == "FULL" ? 9 : 7;
        if (tokens.Count < stride || tokens.Count % stride != 0)
            throw new FormatException(Pick($"Touchstone .s2p 数据列数异常（期望 {stride} 的倍数，实际 {tokens.Count} 个数值）", $"Unexpected Touchstone .s2p column count (expected multiple of {stride}, found {tokens.Count})"));
        int actualNetworkFreqs = tokens.Count / stride;
        if (declaredNumFreqs.HasValue && actualNetworkFreqs != declaredNumFreqs.Value)
            throw new FormatException(Pick($"Touchstone 2.0 [Network Data] 频点数与声明不符（声明 {declaredNumFreqs.Value} 点，实际解析 {actualNetworkFreqs} 点）", $"Touchstone 2.0 [Network Data] frequency count mismatch (declared {declaredNumFreqs.Value}, parsed {actualNetworkFreqs})"));
        if (noiseTokens.Count > 0 && noiseTokens.Count % 5 != 0)
            throw new FormatException(Pick($"Touchstone .s2p [Noise Data] 噪声数据列数异常（期望 5 的倍数，实际 {noiseTokens.Count} 个数值）", $"Unexpected Touchstone .s2p [Noise Data] column count (expected multiple of 5, found {noiseTokens.Count})"));
        int actualNoiseFreqs = noiseTokens.Count / 5;
        if (declaredNumNoiseFreqs.HasValue && actualNoiseFreqs != declaredNumNoiseFreqs.Value)
            throw new FormatException(Pick($"Touchstone 2.0 [Noise Data] 噪声频点数与声明不符（声明 {declaredNumNoiseFreqs.Value} 点，实际解析 {actualNoiseFreqs} 点）", $"Touchstone 2.0 [Noise Data] frequency count mismatch (declared {declaredNumNoiseFreqs.Value}, parsed {actualNoiseFreqs})"));

        Complex ParsePair(double a, double b)
        {
            Complex c;
            switch (fmt)
            {
                case "RI":
                    c = new Complex(a, b);
                    break;
                case "DB":
                    if (Math.Abs(a) > 1000.0)
                        throw new FormatException(Pick($"Touchstone .s2p 的 dB 幅值超出有效物理范围（{a} dB）", $"Touchstone .s2p dB magnitude out of valid range ({a} dB)"));
                    double magDb = Math.Pow(10.0, a / 20.0);
                    if (!double.IsFinite(magDb))
                        throw new FormatException(Pick($"Touchstone .s2p 的 dB 幅值溢出（{a} dB）", $"Touchstone .s2p dB magnitude overflow ({a} dB)"));
                    c = Complex.FromPolarCoordinates(magDb, b * Math.PI / 180.0);
                    break;
                default:
                    if (a < 0.0)
                        throw new FormatException(Pick($"Touchstone .s2p 的 MA 模值不可为负数（{a}）", $"Touchstone .s2p MA magnitude cannot be negative ({a})"));
                    c = Complex.FromPolarCoordinates(a, b * Math.PI / 180.0);
                    break;
            }
            if (!double.IsFinite(c.Real) || !double.IsFinite(c.Imaginary))
                throw new FormatException(Pick("Touchstone .s2p 复数 S 参数包含非有限值", "Touchstone .s2p complex S-parameter contains non-finite value"));
            return c;
        }

        static bool IsFinitePoint(S2pPoint p) =>
            double.IsFinite(p.FreqMhz)
            && double.IsFinite(p.S11.Real) && double.IsFinite(p.S11.Imaginary)
            && double.IsFinite(p.S21.Real) && double.IsFinite(p.S21.Imaginary)
            && double.IsFinite(p.S12.Real) && double.IsFinite(p.S12.Imaginary)
            && double.IsFinite(p.S22.Real) && double.IsFinite(p.S22.Imaginary);

        bool needsRenorm = Math.Abs(z0Port1 - 50.0) > 1e-3 || Math.Abs(z0Port2 - 50.0) > 1e-3;
        var points = new List<S2pPoint>(tokens.Count / stride);
        for (int i = 0; i < tokens.Count; i += stride)
        {
            double rawFreq = tokens[i];
            if (rawFreq < 0.0)
                throw new FormatException(Pick($"Touchstone .s2p 频点不可为负数（{rawFreq}）", $"Touchstone .s2p frequency cannot be negative ({rawFreq})"));
            double freqMhz = rawFreq * freqScaleToMhz;
            if (!double.IsFinite(freqMhz))
                throw new FormatException(Pick($"Touchstone .s2p 频点换算后溢出（{rawFreq}）", $"Touchstone .s2p frequency overflow ({rawFreq})"));

            S2pPoint pt;
            if (stride == 9)
            {
                Complex s11 = ParsePair(tokens[i + 1], tokens[i + 2]);
                Complex pair2 = ParsePair(tokens[i + 3], tokens[i + 4]);
                Complex pair3 = ParsePair(tokens[i + 5], tokens[i + 6]);
                Complex s22 = ParsePair(tokens[i + 7], tokens[i + 8]);
                // Touchstone 2.0 [Two-Port Data Order] 12_21 stores S11 S12 S21 S22; default 21_12 stores S11 S21 S12 S22.
                pt = twoPortOrder1221
                    ? new S2pPoint(freqMhz, s11, pair3, pair2, s22)
                    : new S2pPoint(freqMhz, s11, pair2, pair3, s22);
            }
            else
            {
                // Symmetric 2-port [Matrix Format] Upper (S11 S12 S22) or Lower (S11 S21 S22): S21 == S12
                Complex s11 = ParsePair(tokens[i + 1], tokens[i + 2]);
                Complex sOff = ParsePair(tokens[i + 3], tokens[i + 4]);
                Complex s22 = ParsePair(tokens[i + 5], tokens[i + 6]);
                pt = new S2pPoint(freqMhz, s11, sOff, sOff, s22);
            }
            if (needsRenorm)
                pt = RenormalizeS2p(pt, z0Port1, z0Port2, 50.0);
            if (!IsFinitePoint(pt))
                throw new FormatException(Pick($"Touchstone .s2p 阻抗重归一化后产生非有限 S 参数（频点 {freqMhz:G} MHz）", $"Non-finite S-parameter after impedance renormalization at {freqMhz:G} MHz"));
            points.Add(pt);
        }

        double z0 = z0Port1;
        double noiseZ0 = isV2 ? optionLineR : z0Port1;
        var noisePoints = new List<S2pNoisePoint>();
        if (noiseTokens.Count >= 5 && noiseTokens.Count % 5 == 0)
        {
            // IBIS Touchstone 2.0 spec: [Noise Data] Rn is in Ohms referenced to Option Line # ... R (NOT [Reference]); v1.0 is normalized Rn/Z0.
            double rnDivisor = isV2 ? Math.Max(optionLineR, 1e-6) : 1.0;
            for (int i = 0; i < noiseTokens.Count; i += 5)
            {
                double rawNfFreq = noiseTokens[i];
                double nfFreqMhz = rawNfFreq * freqScaleToMhz;
                if (rawNfFreq < 0.0 || !double.IsFinite(nfFreqMhz))
                    throw new FormatException(Pick($"Touchstone .s2p 噪声频点无效（{rawNfFreq}）", $"Invalid Touchstone .s2p noise frequency ({rawNfFreq})"));
                double rawNf = noiseTokens[i + 1];
                double rawGamma = noiseTokens[i + 2];
                double rawRn = noiseTokens[i + 4];
                if (rawNf < -100.0 || rawNf > 300.0)
                    throw new FormatException(Pick($"Touchstone .s2p 噪声系数 Fmin 超出有效范围（{rawNf} dB）", $"Touchstone .s2p Fmin out of valid range ({rawNf} dB)"));
                if (rawGamma < 0.0)
                    throw new FormatException(Pick($"Touchstone .s2p 最佳源反射系数模值 |Γopt| 不可为负数（{rawGamma}）", $"Touchstone .s2p |Γopt| cannot be negative ({rawGamma})"));
                if (rawRn < 0.0)
                    throw new FormatException(Pick($"Touchstone .s2p 等效噪声电阻 Rn 不可为负数（{rawRn}）", $"Touchstone .s2p noise resistance Rn cannot be negative ({rawRn})"));
                noisePoints.Add(new S2pNoisePoint(
                    nfFreqMhz,
                    Math.Max(rawNf, 0.0),
                    Math.Clamp(rawGamma, 0.0, 0.999),
                    noiseTokens[i + 3],
                    Math.Max(rawRn / rnDivisor, 0.0)));
            }
            // Stable sort + deduplicate overlapping frequency points (keep latest measurement row)
            var sortedNoise = noisePoints.OrderBy(p => p.FreqMhz).ToList();
            noisePoints = new List<S2pNoisePoint>(sortedNoise.Count);
            foreach (var np in sortedNoise)
            {
                if (noisePoints.Count > 0 && Math.Abs(np.FreqMhz - noisePoints[^1].FreqMhz) <= 1e-9)
                    noisePoints[^1] = np;
                else
                    noisePoints.Add(np);
            }
        }

        var sortedPoints = points.OrderBy(p => p.FreqMhz).ToList();
        var dedupPoints = new List<S2pPoint>(sortedPoints.Count);
        foreach (var pt in sortedPoints)
        {
            if (dedupPoints.Count > 0 && Math.Abs(pt.FreqMhz - dedupPoints[^1].FreqMhz) <= 1e-9)
                dedupPoints[^1] = pt;
            else
                dedupPoints.Add(pt);
        }
        return new Touchstone2Port { Name = name, Z0Ohm = z0, NoiseZ0Ohm = noiseZ0, Points = dedupPoints, NoisePoints = noisePoints, RawText = text };
    }

    private static void ParseReferenceImpedances(string[] refParts, List<double> acc, ref double z1, ref double z2, ref bool hasExplicit)
    {
        foreach (string tok in refParts)
        {
            if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out double rv) && double.IsFinite(rv) && rv > 0.0)
                acc.Add(rv);
        }
        if (acc.Count > 0)
        {
            z1 = acc[0];
            z2 = acc.Count > 1 ? acc[1] : acc[0];
            hasExplicit = true;
        }
    }

    /// <summary>Exact 2-port real-impedance S-parameter renormalization from equal Z0 to Zref (e.g. 75 Ω -> 50 Ω).</summary>
    public static S2pPoint RenormalizeS2p(S2pPoint s, double fromZ0, double toZref = 50.0) =>
        RenormalizeS2p(s, fromZ0, fromZ0, toZref);

    /// <summary>Exact 2-port unequal real-impedance S-parameter renormalization from (Z1, Z2) to Zref.</summary>
    public static S2pPoint RenormalizeS2p(S2pPoint s, double fromZ1, double fromZ2, double toZref = 50.0)
    {
        if (fromZ1 <= 0.0 || fromZ2 <= 0.0 || toZref <= 0.0
            || (Math.Abs(fromZ1 - toZref) < 1e-6 && Math.Abs(fromZ2 - toZref) < 1e-6))
            return s;
        double r1 = (toZref - fromZ1) / (toZref + fromZ1);
        double r2 = (toZref - fromZ2) / (toZref + fromZ2);
        double a1 = Math.Sqrt(Math.Max(1.0 - r1 * r1, 1e-12));
        double a2 = Math.Sqrt(Math.Max(1.0 - r2 * r2, 1e-12));

        // Exact power-wave renormalization: S' = A^-1 * (S - Gamma) * (I - Gamma*S)^-1 * A, Gamma = diag(r1, r2)
        Complex m11 = Complex.One - r1 * s.S11;
        Complex m12 = -r1 * s.S12;
        Complex m21 = -r2 * s.S21;
        Complex m22 = Complex.One - r2 * s.S22;
        Complex det = m11 * m22 - m12 * m21;
        double scale = Math.Max(1.0, m11.Magnitude * m22.Magnitude + m12.Magnitude * m21.Magnitude);
        if (!double.IsFinite(det.Magnitude) || det.Magnitude < 1e-12 * scale)
        {
            // Singular active pole: return explicit NaN rather than silently leaking un-renormalized Z0 S-parameters
            var nan = new Complex(double.NaN, double.NaN);
            return new S2pPoint(s.FreqMhz, nan, nan, nan, nan);
        }

        Complex inv11 = m22 / det;
        Complex inv12 = -m12 / det;
        Complex inv21 = -m21 / det;
        Complex inv22 = m11 / det;

        Complex n11 = s.S11 - r1;
        Complex n12 = s.S12;
        Complex n21 = s.S21;
        Complex n22 = s.S22 - r2;

        Complex p11 = n11 * inv11 + n12 * inv21;
        Complex p12 = n11 * inv12 + n12 * inv22;
        Complex p21 = n21 * inv11 + n22 * inv21;
        Complex p22 = n21 * inv12 + n22 * inv22;

        return new S2pPoint(
            s.FreqMhz,
            p11,
            p21 * (a1 / a2),
            p12 * (a2 / a1),
            p22);
    }

    /// <summary>
    /// Enforces exact 2-port Schur passivity (I - S^H S >= 0) on a passive S-parameter matrix so interpolated
    /// or state-scaled passive networks stay strictly passive (K >= 1, mu_1 >= 1) across CascadeEngine and SParamEngine.
    /// </summary>
    public static S2pPoint EnforcePassiveSchur(S2pPoint pt)
    {
        Complex s11 = pt.S11;
        Complex s22 = pt.S22;
        Complex s21 = pt.S21;
        Complex s12 = pt.S12;

        if (s11.Magnitude > 1.0 && s11.Magnitude > 1e-15) s11 /= s11.Magnitude;
        if (s22.Magnitude > 1.0 && s22.Magnitude > 1e-15) s22 /= s22.Magnitude;

        double s11Sq = s11.Magnitude * s11.Magnitude;
        double s22Sq = s22.Magnitude * s22.Magnitude;
        double maxS21 = Math.Sqrt(Math.Max(1.0 - s11Sq, 0.0));
        double maxS12 = Math.Sqrt(Math.Max(1.0 - s22Sq, 0.0));
        if (s21.Magnitude > maxS21 && s21.Magnitude > 1e-15) s21 *= maxS21 / s21.Magnitude;
        if (s12.Magnitude > maxS12 && s12.Magnitude > 1e-15) s12 *= maxS12 / s12.Magnitude;

        double a = Math.Max(1.0 - s11Sq, 0.0);
        double b = Math.Max(1.0 - s22Sq, 0.0);
        double p = s21.Magnitude * s21.Magnitude;
        double q = s12.Magnitude * s12.Magnitude;
        Complex cross = Complex.Conjugate(s11) * s12 + Complex.Conjugate(s21) * s22;
        double c = cross.Magnitude * cross.Magnitude;
        double det = (a - p) * (b - q) - c;
        if (det < 0.0)
        {
            double linB = a * q + b * p + c;
            double pq = p * q;
            double xStar;
            if (pq <= 1e-18)
            {
                xStar = linB > 1e-18 ? (a * b) / linB : 0.0;
            }
            else
            {
                double disc = Math.Max(linB * linB - 4.0 * pq * a * b, 0.0);
                xStar = (2.0 * a * b) / Math.Max(linB + Math.Sqrt(disc), 1e-18);
            }
            double alpha = Math.Sqrt(Math.Clamp(xStar, 0.0, 1.0));
            s21 *= alpha;
            s12 *= alpha;
        }

        return (s11 == pt.S11 && s21 == pt.S21 && s12 == pt.S12 && s22 == pt.S22)
            ? pt
            : new S2pPoint(pt.FreqMhz, s11, s21, s12, s22);
    }

    public S2pPoint SampleAt(double freqMhz, bool enforcePassivity = false)
    {
        if (Points.Count == 0)
            return new S2pPoint(freqMhz, Complex.Zero, Complex.One, Complex.One, Complex.Zero);
        if (freqMhz <= Points[0].FreqMhz)
        {
            var pt0 = Points[0] with { FreqMhz = freqMhz };
            return enforcePassivity ? EnforcePassiveSchur(pt0) : pt0;
        }
        var last = Points[^1];
        if (freqMhz >= last.FreqMhz)
        {
            var ptN = last with { FreqMhz = freqMhz };
            return enforcePassivity ? EnforcePassiveSchur(ptN) : ptN;
        }

        int lo = 0, hi = Points.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (Points[mid].FreqMhz < freqMhz) lo = mid + 1;
            else hi = mid;
        }
        int idx = Math.Clamp(lo, 1, Points.Count - 1);
        var a = Points[idx - 1];
        var b = Points[idx];
        double t = Math.Clamp((freqMhz - a.FreqMhz) / Math.Max(b.FreqMhz - a.FreqMhz, 1e-9), 0.0, 1.0);

        static Complex LerpCart(Complex x, Complex y, double f) =>
            new(x.Real + (y.Real - x.Real) * f, x.Imaginary + (y.Imaginary - x.Imaginary) * f);

        static Complex LerpPolar(Complex x, Complex y, double f)
        {
            double mx = x.Magnitude, my = y.Magnitude;
            if (mx < 1e-5 || my < 1e-5) return LerpCart(x, y, f);
            double px = x.Phase, py = y.Phase;
            double dp = Math.IEEERemainder(py - px, 2.0 * Math.PI);
            double mag = mx + (my - mx) * f;
            double phase = px + dp * f;
            return Complex.FromPolarCoordinates(mag, phase);
        }

        // Interpolate all 4 S-parameters in polar form (with near-zero Cartesian fallback);
        // when enforcePassivity is requested, project through exact 2-port Schur passivity so
        // CascadeEngine and SParamEngine produce identical passive S21 / return loss.
        var interp = new S2pPoint(
            freqMhz,
            LerpPolar(a.S11, b.S11, t),
            LerpPolar(a.S21, b.S21, t),
            LerpPolar(a.S12, b.S12, t),
            LerpPolar(a.S22, b.S22, t));
        return enforcePassivity ? EnforcePassiveSchur(interp) : interp;
    }

    /// <summary>
    /// Computes the IEEE 50-ohm noise figure NF_50(f) in dB from Touchstone noise parameters (NFmin, GammaOpt, Rn):
    /// F(Gamma_s) = Fmin + 4 * rn * |Gamma_s - Gamma_opt|^2 / ((1 - |Gamma_s|^2) * |1 + Gamma_opt|^2),
    /// where Gamma_s = (50 - Z0) / (50 + Z0) (0 for 50-ohm files).
    /// </summary>
    public double? SampleNoiseFigure50OhmDb(double freqMhz)
    {
        if (NoisePoints.Count == 0) return null;

        S2pNoisePoint np;
        if (freqMhz <= NoisePoints[0].FreqMhz)
            np = NoisePoints[0];
        else if (freqMhz >= NoisePoints[^1].FreqMhz)
            np = NoisePoints[^1];
        else
        {
            int lo = 0, hi = NoisePoints.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (NoisePoints[mid].FreqMhz < freqMhz) lo = mid + 1;
                else hi = mid;
            }
            int idx = Math.Clamp(lo, 1, NoisePoints.Count - 1);
            var a = NoisePoints[idx - 1];
            var b = NoisePoints[idx];
            double t = Math.Clamp((freqMhz - a.FreqMhz) / Math.Max(b.FreqMhz - a.FreqMhz, 1e-9), 0.0, 1.0);
            double gMag, gDeg;
            if (Math.Min(a.GammaOptMag, b.GammaOptMag) < 0.05)
            {
                // Near |Gamma_opt| = 0, phase is ill-conditioned; interpolate in Cartesian complex plane.
                Complex ga = Complex.FromPolarCoordinates(a.GammaOptMag, a.GammaOptDeg * Math.PI / 180.0);
                Complex gb = Complex.FromPolarCoordinates(b.GammaOptMag, b.GammaOptDeg * Math.PI / 180.0);
                Complex gi = new(ga.Real + (gb.Real - ga.Real) * t, ga.Imaginary + (gb.Imaginary - ga.Imaginary) * t);
                gMag = Math.Clamp(gi.Magnitude, 0.0, 0.999);
                gDeg = gi.Phase * (180.0 / Math.PI);
            }
            else
            {
                double dAng = Math.IEEERemainder(b.GammaOptDeg - a.GammaOptDeg, 360.0);
                gMag = Math.Clamp(a.GammaOptMag + (b.GammaOptMag - a.GammaOptMag) * t, 0.0, 0.999);
                gDeg = a.GammaOptDeg + dAng * t;
            }
            np = new S2pNoisePoint(
                freqMhz,
                a.NfMinDb + (b.NfMinDb - a.NfMinDb) * t,
                gMag,
                gDeg,
                Math.Max(a.RnNormalized + (b.RnNormalized - a.RnNormalized) * t, 0.0));
        }

        double fMinLin = CascadeEngine.DbToLin(np.NfMinDb);
        Complex gammaOpt = Complex.FromPolarCoordinates(np.GammaOptMag, np.GammaOptDeg * Math.PI / 180.0);
        double noiseRef = NoiseZ0Ohm > 0.0 ? NoiseZ0Ohm : Z0Ohm;
        double gammaSReal = noiseRef > 0.0 ? (50.0 - noiseRef) / (50.0 + noiseRef) : 0.0;
        Complex gammaS = new(gammaSReal, 0.0);
        double denom = Math.Max((1.0 - gammaSReal * gammaSReal) * Math.Pow((Complex.One + gammaOpt).Magnitude, 2.0), 1e-9);
        double diffSq = Math.Pow((gammaS - gammaOpt).Magnitude, 2.0);
        double f50Lin = fMinLin + 4.0 * np.RnNormalized * diffSq / denom;
        return CascadeEngine.LinToDb(Math.Max(f50Lin, 1.0));
    }
}

public sealed class SweepPoint
{
    public double FreqMhz { get; init; }
    public double S21Db { get; init; }
    public double S12Db { get; init; }
    public double S11Db { get; init; }
    public double S22Db { get; init; }
    public double S11Re { get; init; }
    public double S11Im { get; init; }
    public double S22Re { get; init; }
    public double S22Im { get; init; }
    public double S11PhaseDeg { get; init; }
    public double VswrIn { get; init; }
    public double VswrOut { get; init; }
    public double GroupDelayNs { get; init; }
    public bool GroupDelayDefined { get; init; } = true;
    public double PhaseDeg { get; init; }
    public double StabilityMu { get; init; }
}

public sealed class MismatchSummary
{
    public double NominalGainDb { get; init; }
    public double MinGainDb { get; init; }
    public double MaxGainDb { get; init; }
    public double RipplePlusMinusDb { get; init; }
    public string WorstInterfaceLabel { get; init; } = Pick("无明显失配", "No significant mismatch");
    public double WorstInterfaceRippleDb { get; init; }
}

public sealed class SParamSweepResult
{
    public List<SweepPoint> Points { get; init; } = new();
    public double GainMinDb { get; init; }
    public double GainMaxDb { get; init; }
    public double GainFlatnessDb { get; init; }
    public double WorstS11Db { get; init; }
    public double WorstS22Db { get; init; }
    public double MaxVswrIn { get; init; }
    public double MaxVswrOut { get; init; }
    public double WorstPortVswr => Math.Max(MaxVswrIn, MaxVswrOut);
    public double MinStabilityMu { get; init; } = 1.0;
    public double MinRollettK { get; init; } = 1.0;
    public double GroupDelayRippleNs { get; init; }
    public MismatchSummary Mismatch { get; init; } = new();
    public List<string> OutOfRangeWarnings { get; init; } = new();
}

public sealed class SParamSegment
{
    public int Index { get; init; }
    public string Label { get; set; } = "";
    public List<int> StageIndices { get; init; } = new();
    public double CenterFreqMhz { get; init; }
    public double DefaultFStartMhz { get; init; }
    public double DefaultFStopMhz { get; init; }
}
