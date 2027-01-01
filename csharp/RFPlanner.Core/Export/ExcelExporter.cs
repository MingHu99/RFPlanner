using System.Globalization;
using System.IO.Compression;
using System.Text;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Export;

/// <summary>
/// Zero-dependency native OpenXML Excel (.xlsx) multi-sheet engineering workbook generator.
/// Includes 4 styled sheets with LIVE dynamic Excel formulas (CumGain, Friis CumNF, Pout, Backoff,
/// DC Power, and BOM rollup sums) plus cached values for instant viewing.
/// </summary>
public static class ExcelExporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Style indexes matching xl/styles.xml cellXfs below:
    private const int SNormal = 0;
    private const int STitle = 1;
    private const int SHeader = 2;
    private const int SNum2 = 3;      // 0.00
    private const int SSign2 = 4;     // +0.00;-0.00;0.00
    private const int SNum1 = 5;      // 0.0
    private const int SInt = 6;       // 0
    private const int STotal = 7;     // Bold gray background text
    private const int STotalNum2 = 8; // Bold gray background 0.00
    private const int STotalSign2 = 9;// Bold gray background +0.00
    private const int SPass = 10;     // Green badge
    private const int SFail = 11;     // Red badge
    private const int SLabel = 12;    // Light blue key label
    private const int SFormula2 = 13; // Blue-tinted bold formula cell 0.00
    private const int SFormulaSign2 = 14; // Blue-tinted bold formula cell +0.00

    public static void ExportWorkbookXlsx(
        string path,
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        int? spurMaxOrderOverride = null,
        string? projectDir = null)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var snap = EngineeringReportSnapshot.Build(project, eval, s2pMap, includeHeavyAnalytics: false, spurMaxOrderOverride: spurMaxOrderOverride, projectDir: projectDir);

        string sheet1 = BuildOverviewSheet(project, eval, snap.SParamSegments, snap.WorstVswr, snap.SpecChecks, snap.BandSweepSummary);
        string sheet2 = BuildCascadeFormulaSheet(project, eval, snap.SpecChecks);
        string sheet3 = BuildMultiStateSheet(project, snap.AllStates);
        string sheet4 = BuildBomSheet(project, snap.BomGroups);
        string sheet5 = ReportAnalyticsSectionBuilder.BuildExcelAnalyticsSheet(
            project, snap, StrCell, NumCell, STitle, SHeader, SNum2, SSign2, SPass, SFail, SLabel);

        string tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                WriteEntry(zip, "[Content_Types].xml", ContentTypesXml);
                WriteEntry(zip, "_rels/.rels", RootRelsXml);
                WriteEntry(zip, "xl/_rels/workbook.xml.rels", WorkbookRelsXml);
                WriteEntry(zip, "xl/workbook.xml", BuildWorkbookXml());
                WriteEntry(zip, "xl/styles.xml", StylesXml);
                WriteEntry(zip, "xl/worksheets/sheet1.xml", sheet1);
                WriteEntry(zip, "xl/worksheets/sheet2.xml", sheet2);
                WriteEntry(zip, "xl/worksheets/sheet3.xml", sheet3);
                WriteEntry(zip, "xl/worksheets/sheet4.xml", sheet4);
                WriteEntry(zip, "xl/worksheets/sheet5.xml", sheet5);
            }

            File.Move(tmpPath, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            throw;
        }
    }

    private static void WriteEntry(ZipArchive zip, string entryName, string xml)
    {
        var e = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var sw = new StreamWriter(e.Open(), new UTF8Encoding(false));
        sw.Write(xml);
    }

    private static string XmlEsc(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (char.IsHighSurrogate(ch))
            {
                if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    sb.Append(ch);
                    sb.Append(s[++i]);
                }
                continue;
            }
            if (char.IsLowSurrogate(ch) || ch == '\uFFFE' || ch == '\uFFFF') continue;
            if (ch < 0x20 && ch != '\t' && ch != '\r' && ch != '\n') continue;
            sb.Append(ch switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&apos;",
                _ => ch.ToString()
            });
        }
        return sb.ToString();
    }

    private static string ColRef(int col1Based, int row1Based)
    {
        int n = col1Based;
        var sb = new StringBuilder();
        while (n > 0)
        {
            n--;
            sb.Insert(0, (char)('A' + (n % 26)));
            n /= 26;
        }
        sb.Append(row1Based.ToString(Inv));
        return sb.ToString();
    }

    private static string StrCell(int col, int row, string text, int style = SNormal) =>
        $"<c r=\"{ColRef(col, row)}\" t=\"inlineStr\" s=\"{style}\"><is><t xml:space=\"preserve\">{XmlEsc(text)}</t></is></c>";

    private static string NumCell(int col, int row, double? value, int style = SNum2)
    {
        if (!value.HasValue || !double.IsFinite(value.Value))
        {
            int fallbackStyle = style is STotalNum2 or STotalSign2 ? STotal : SNormal;
            return StrCell(col, row, "—", fallbackStyle);
        }
        return $"<c r=\"{ColRef(col, row)}\" s=\"{style}\"><v>{value.Value.ToString("G15", Inv)}</v></c>";
    }

    private static string FormulaCell(int col, int row, string formula, double cachedValue, int style = SFormula2)
    {
        string valXml = double.IsFinite(cachedValue) ? $"<v>{cachedValue.ToString("G15", Inv)}</v>" : "";
        return $"<c r=\"{ColRef(col, row)}\" s=\"{style}\"><f>{XmlEsc(formula)}</f>{valXml}</c>";
    }

    private static string StrFormulaCell(int col, int row, string formula, string cachedValue, int style = SNormal) =>
        $"<c r=\"{ColRef(col, row)}\" t=\"str\" s=\"{style}\"><f>{XmlEsc(formula)}</f><v>{XmlEsc(cachedValue)}</v></c>";

    private static string WrapWorksheet(string colsXml, string rowsXml) =>
        $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <sheetViews><sheetView workbookViewId="0"/></sheetViews>
          <sheetFormatPr defaultRowHeight="20"/>
          <cols>{colsXml}</cols>
          <sheetData>{rowsXml}</sheetData>
        </worksheet>
        """;

    private static string ColWidths(params double[] widths)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < widths.Length; i++)
            sb.AppendFormat(Inv, "<col min=\"{0}\" max=\"{0}\" width=\"{1:0.#}\" customWidth=\"1\"/>", i + 1, widths[i]);
        return sb.ToString();
    }

    private static string BuildOverviewSheet(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyList<(SParamSegment Seg, SParamSweepResult Res)> spSegments,
        double worstVswr,
        IReadOnlyList<SpecCheckItem> checks,
        string? bandSweep)
    {
        var sum = eval.Summary;

        var sb = new StringBuilder();
        int r = 1;
        sb.Append($"<row r=\"{r}\" ht=\"28\" customHeight=\"1\">{StrCell(1, r, Pick($"{project.Config.Name} — 射频链路工程方案总览", $"{project.Config.Name} — RF Link Proposal Overview"), STitle)}</row>");
        r += 2;

        void AddKvRow(string k1, string v1, string k2, string v2)
        {
            sb.Append($"<row r=\"{r}\">{StrCell(1, r, k1, SLabel)}{StrCell(2, r, v1, SNormal)}{StrCell(3, r, k2, SLabel)}{StrCell(4, r, v2, SNormal)}</row>");
            r++;
        }

        AddKvRow(Pick("链路方向", "Direction"), project.Config.Direction.Label(), Pick("当前工作状态", "Active State"), sum.ActiveStateName);
        AddKvRow(Pick("文档编号 / 版本", "Doc No. / Rev"), $"{project.Config.DocNumber} ({project.Config.DocRevision})", Pick("设计人", "Author"), project.Config.Author);
        AddKvRow(Pick("输入频率 (MHz)", "Input Freq (MHz)"), sum.EffectiveFreqMhz.ToString("0.######", Inv), Pick("输出频率 (MHz)", "Output Freq (MHz)"), sum.FinalFreqMhz.ToString("0.######", Inv));
        AddKvRow(Pick("输入功率 Pin (dBm)", "Input Pin (dBm)"), sum.EffectivePinDbm.ToString("+0.0;-0.0;0.0", Inv), Pick("等效带宽 BW (MHz)", "Bandwidth BW (MHz)"), sum.EffectiveBandwidthMhz.ToString("0.######", Inv));
        AddKvRow(Pick("物理温度 (°C)", "Temp (°C)"), (sum.EffectiveTempK - 273.15).ToString("0.0", Inv), Pick("交调合成口径", "IM3 Model"), project.Config.Iip3Method.Label());
        AddKvRow(Pick("工程定义", "Project Definition"), EngineeringReportSnapshot.DefinitionSummary(project.Config, sum), "", "");
        if (bandSweep != null) AddKvRow(Pick("工作频段抽样", "Band Sweep"), bandSweep, "", "");
        r++;

        // KPI Summary
        sb.Append($"<row r=\"{r}\">{StrCell(1, r, Pick("核心级联指标汇总", "Key Cascade Metrics"), SHeader)}{StrCell(2, r, Pick("当前数值", "Projected"), SHeader)}{StrCell(3, r, Pick("核心级联指标汇总", "Key Cascade Metrics"), SHeader)}{StrCell(4, r, Pick("当前数值", "Projected"), SHeader)}</row>");
        r++;
        bool isTx = sum.Direction == ChainDirection.Transmit;
        string OptIpCell(int col, int row, double? val, int style, string fmt) =>
            sum.HasIncompleteOip3Data
                ? StrCell(col, row, val.HasValue && double.IsFinite(val.Value) ? Pick($"{val.Value.ToString(fmt, Inv)} (缺 OIP3)", $"{val.Value.ToString(fmt, Inv)} (no OIP3)") : Pick("未知 (缺 OIP3)", "N/A (no OIP3)"))
                : NumCell(col, row, val, style);
        string OptOp1Cell(int col, int row, double? val, int style, string fmt) =>
            sum.HasIncompleteOp1dbData
                ? StrCell(col, row, val.HasValue && double.IsFinite(val.Value) ? Pick($"{val.Value.ToString(fmt, Inv)} (缺 OP1dB)", $"{val.Value.ToString(fmt, Inv)} (no OP1dB)") : Pick("未知 (缺 OP1dB)", "N/A (no OP1dB)"))
                : NumCell(col, row, val, style);
        sb.Append($"<row r=\"{r}\">{StrCell(1, r, Pick("总增益 Gain (dB)", "Total Gain (dB)"), SLabel)}{NumCell(2, r, sum.TotalGainDb, SSign2)}{StrCell(3, r, Pick("级联噪声 NF (dB)", "Cascaded NF (dB)"), SLabel)}{NumCell(4, r, sum.TotalNfDb, SNum2)}</row>"); r++;
        sb.Append($"<row r=\"{r}\">{StrCell(1, r, Pick("系统 IIP3 (dBm)", "System IIP3 (dBm)"), SLabel)}{OptIpCell(2, r, sum.TotalIip3Dbm, SSign2, "+0.00;-0.00;0.00")}{StrCell(3, r, Pick("系统 OIP3 (dBm)", "System OIP3 (dBm)"), SLabel)}{OptIpCell(4, r, sum.TotalOip3Dbm, SSign2, "+0.00;-0.00;0.00")}</row>"); r++;
        sb.Append($"<row r=\"{r}\">{StrCell(1, r, Pick("压缩点 OP1dB (dBm)", "OP1dB (dBm)"), SLabel)}{OptOp1Cell(2, r, sum.TotalOp1dbDbm, SSign2, "+0.00;-0.00;0.00")}{StrCell(3, r, Pick("输出功率 Pout (dBm)", "Output Pout (dBm)"), SLabel)}{NumCell(4, r, sum.OutputPowerDbm, SSign2)}</row>"); r++;
        sb.Append($"<row r=\"{r}\">{StrCell(1, r, "SFDR (dB)", SLabel)}{OptIpCell(2, r, sum.SfdrDb, SNum2, "0.00")}{StrCell(3, r, isTx ? Pick("输出噪密 (dBm/Hz)", "Out Noise (dBm/Hz)") : Pick("接收灵敏度 (dBm)", "Sensitivity (dBm)"), SLabel)}{NumCell(4, r, isTx ? sum.OutputNoiseDensityDbmHz : sum.SensitivityDbm, SNum1)}</row>"); r++;
        sb.Append($"<row r=\"{r}\">{StrCell(1, r, Pick("整机 DC 功耗 (W)", "Total DC Power (W)"), SLabel)}{NumCell(2, r, sum.TotalDcPowerW, SNum2)}{StrCell(3, r, Pick("估算 BOM 总成本", "Est. BOM Cost"), SLabel)}{NumCell(4, r, sum.TotalBomCost, SNum2)}</row>"); r++;
        double? minMu = spSegments.Count > 0 ? spSegments.Min(x => x.Res.MinStabilityMu) : null;
        double? maxGdRipple = spSegments.Count > 0 ? spSegments.Max(x => x.Res.GroupDelayRippleNs) : null;
        sb.Append($"<row r=\"{r}\">{StrCell(1, r, Pick("最差端口 VSWR", "Worst Port VSWR"), SLabel)}{NumCell(2, r, spSegments.Count > 0 ? worstVswr : null, SNum2)}{StrCell(3, r, isTx ? Pick("发射效率 PAE (%)", "TX PAE (%)") : Pick("最小可检测信号 MDS (dBm)", "MDS (dBm)"), SLabel)}{NumCell(4, r, isTx ? sum.PaePct : sum.MdsDbm, SNum1)}</row>"); r++;
        sb.Append($"<row r=\"{r}\">{StrCell(1, r, Pick("最低稳定因子 μ_min", "Min Stability μ_min"), SLabel)}{NumCell(2, r, minMu, SNum2)}{StrCell(3, r, Pick("最大群时延纹波 (ns)", "Max GD Ripple (ns)"), SLabel)}{NumCell(4, r, maxGdRipple, SNum2)}</row>"); r++;
        r++;

        // Spec Compliance Matrix
        sb.Append($"<row r=\"{r}\">{StrCell(1, r, Pick("核查指标", "Metric"), SHeader)}{StrCell(2, r, Pick("设计门限", "Target"), SHeader)}{StrCell(3, r, Pick("链路预计值", "Projected"), SHeader)}{StrCell(4, r, Pick("设计裕量", "Margin"), SHeader)}{StrCell(5, r, Pick("结论", "Verdict"), SHeader)}</row>");
        r++;
        foreach (var ck in checks)
        {
            int stStyle = ck.Passed ? SPass : SFail;
            string verdict = ck.Passed ? "PASS" : "FAIL";
            sb.Append($"<row r=\"{r}\">{StrCell(1, r, ck.Name)}{StrCell(2, r, ck.RequirementText)}{StrCell(3, r, ck.ActualText)}{StrCell(4, r, ck.MarginText)}{StrCell(5, r, verdict, stStyle)}</row>");
            r++;
        }

        return WrapWorksheet(ColWidths(22, 22, 22, 22, 14), sb.ToString());
    }

    private static string BuildCascadeFormulaSheet(ChainProject project, EvaluationResult eval, IReadOnlyList<SpecCheckItem> checks)
    {
        var sum = eval.Summary;
        var sb = new StringBuilder();

        // Row 1: Title
        sb.Append($"<row r=\"1\" ht=\"26\" customHeight=\"1\">{StrCell(1, 1, Pick($"{project.Config.Name} — 逐级链路预算表（含实时动态公式：改单级 G/NF/Vdc/Idc 自动重算）", $"{project.Config.Name} — Cascade Budget (Live Formulas: Edit G/NF/Vdc/Idc to Recalculate)"), STitle)}</row>");

        // Row 2: Live Stimulus Inputs referenced by formulas ($B$2); use General format (SNormal) on Freq/BW so narrowband kHz channels never round to 0.0
        sb.Append($"<row r=\"2\">{StrCell(1, 2, Pick("输入 Pin (dBm)", "Input Pin (dBm)"), SLabel)}{NumCell(2, 2, sum.EffectivePinDbm, SSign2)}" +
                  $"{StrCell(3, 2, Pick("输入频率 (MHz)", "Input Freq (MHz)"), SLabel)}{NumCell(4, 2, sum.EffectiveFreqMhz, SNormal)}" +
                  $"{StrCell(5, 2, Pick("带宽 BW (MHz)", "BW (MHz)"), SLabel)}{NumCell(6, 2, sum.EffectiveBandwidthMhz, SNormal)}" +
                  $"{StrCell(7, 2, Pick("温度 T (K)", "Temp T (K)"), SLabel)}{NumCell(8, 2, sum.EffectiveTempK, SNum2)}</row>");

        // Row 4: Column Headers
        string[] hdrs = IsEnglish
            ? new[]
            {
                "#", "Group", "Stage Name", "Part Number", "Vendor", "Status",
                "Stage G (dB)", "Stage NF (dB)", "OIP3 (dBm)", "OP1dB (dBm)",
                "Cum Gain (dB)", "Cum NF (dB)", "Pin (dBm)", "Pout (dBm)",
                "Backoff (dB)", "Out Freq (MHz)", "Vdc (V)", "Idc (mA)", "DC Power (W)", "Unit Cost"
            }
            : new[]
            {
                "#", "分组", "器件名称", "型号", "厂商", "状态",
                "单级 G (dB)", "单级 NF (dB)", "OIP3 (dBm)", "OP1dB (dBm)",
                "级联增益 ∑G (dB)", "级联 NF ∑NF (dB)", "输入 Pin (dBm)", "输出 Pout (dBm)",
                "回退 Backoff (dB)", "输出频率 (MHz)", "Vdc (V)", "Idc (mA)", "DC 功耗 (W)", "单价"
            };
        sb.Append("<row r=\"4\" ht=\"24\" customHeight=\"1\">");
        for (int c = 0; c < hdrs.Length; c++) sb.Append(StrCell(c + 1, 4, hdrs[c], SHeader));
        sb.Append("</row>");

        const int firstRow = 5;
        int count = Math.Min(project.Stages.Count, eval.Stages.Count);
        for (int i = 0; i < count; i++)
        {
            int r = firstRow + i;
            var st = project.Stages[i];
            var res = eval.Stages[i];

            bool hasArchitectureWarn = !string.IsNullOrWhiteSpace(res.ArchitectureWarning);
            bool hasWarn = hasArchitectureWarn || (res.Status != LevelStatus.Normal && !string.IsNullOrEmpty(res.StatusReason));
            string status = res.Bypassed ? Pick("旁路", "Bypass") : hasArchitectureWarn ? Pick($"架构不可行: {res.ArchitectureWarning}", $"Infeasible: {res.ArchitectureWarning}") : (res.LimiterClamped && res.Status != LevelStatus.Overloaded) ? Pick("限幅钳位", "Clamped") : hasWarn ? Pick($"告警: {res.StatusReason}", $"Warn: {res.StatusReason}") : Pick("正常", "OK");
            bool isActivePassive = !res.Bypassed && st.Kind.IsPassive();
            string gExpr = isActivePassive
                ? (st.Kind == StageKind.Coupler
                    ? $"MIN(G{r},{st.CouplerMaxGainDb().ToString("0.####", Inv)})"
                    : $"MIN(G{r},0)")
                : $"G{r}";
            string cumGainFormula = i == 0 ? gExpr : $"K{r - 1}+{gExpr}";
            string cumNfFormula = i == 0
                ? $"H{r}"
                : $"10*LOG10(10^(L{r - 1}/10)+(10^(H{r}/10)-1)/10^(K{r - 1}/10))";
            string pinFormula = i == 0 ? "$B$2" : $"N{r - 1}";
            bool hasFiniteOp1 = res.StageOp1dbDbm.HasValue && double.IsFinite(res.StageOp1dbDbm.Value);
            bool isClampingLimiter = !res.Bypassed && st.Kind == StageKind.Limiter
                && project.Config.EnableLimiterClamping && hasFiniteOp1;
            bool isRappCompressed = !res.Bypassed && !isClampingLimiter
                && project.Config.EnableCompressionPropagation && hasFiniteOp1;
            string poutFormula = isClampingLimiter
                ? $"MIN(M{r}+{gExpr},J{r})"
                : isRappCompressed
                    ? $"M{r}+{gExpr}-5*LOG10(1+(10^0.2-1)*10^(MIN(M{r}+{gExpr}-J{r}-1,1500)/5))"
                    : $"M{r}+{gExpr}";
            string poutCell = FormulaCell(14, r, poutFormula, res.PoutDbm, SFormulaSign2);
            string backoffFormula = st.Kind == StageKind.Limiter
                ? $"J{r}-(M{r}+{gExpr})"
                : $"J{r}+1-(M{r}+{gExpr})";
            string backoffCell = hasFiniteOp1 && !res.Bypassed
                ? FormulaCell(15, r, backoffFormula,
                    res.BackoffToP1db ?? ((st.Kind == StageKind.Limiter ? res.StageOp1dbDbm!.Value : res.StageOp1dbDbm!.Value + 1.0) - (res.PinDbm + res.StageGainDb)),
                    SNum2)
                : StrCell(15, r, "—");

            bool sfbDisabled = st.Kind == StageKind.SwitchFilterBank && string.Equals(res.ActiveSfbChannelName, "ALL OFF", StringComparison.OrdinalIgnoreCase);
            string? statusFormula = null;
            if (!res.Bypassed && !hasArchitectureWarn && !sfbDisabled)
            {
                string okLbl = Pick("正常", "OK");
                string ovLbl = Pick("过载", "Overload");
                string maxPinLbl = Pick("超最大输入 Pin", "Exceeds Max Pin");
                string clampLbl = Pick("限幅钳位", "Clamped");
                string nearLbl = Pick("临近压缩", "Near Comp");
                string nearThr = CascadeEngine.NearCompressionMarginDb.ToString("0.####", Inv);
                string innerExpr = isClampingLimiter
                    ? $"IF(O{r}<=0,\"{clampLbl}\",\"{okLbl}\")"
                    : hasFiniteOp1
                        ? $"IF(O{r}<=0,\"{ovLbl}\",IF(O{r}<={nearThr},\"{nearLbl}\",\"{okLbl}\"))"
                        : $"\"{okLbl}\"";
                if (st.MaxPinDbm is double mp && double.IsFinite(mp))
                    statusFormula = $"IF(M{r}>{mp.ToString("0.####", Inv)},\"{maxPinLbl}\",{innerExpr})";
                else if (hasFiniteOp1)
                    statusFormula = innerExpr;
            }
            string statusCell = statusFormula != null
                ? StrFormulaCell(6, r, statusFormula, status, hasWarn ? SFail : SNormal)
                : StrCell(6, r, status, hasWarn ? SFail : SNormal);

            static double SanPos(double v) => double.IsFinite(v) ? Math.Max(v, 0.0) : 0.0;
            double vdc = res.Bypassed ? 0.0 : SanPos(st.DcVoltageV);
            double idc = res.Bypassed ? 0.0 : SanPos(st.DcCurrentMa);
            double cost = SanPos(st.UnitCost);

            bool passiveUsesS2pThermalSep = isActivePassive
                && Math.Abs(res.StageNfDb - CascadeEngine.ComputePassiveEffectiveNfDb(-res.StageGainDb, sum.EffectiveTempK)) > 1e-4;
            string nfCell;
            if (isActivePassive && !passiveUsesS2pThermalSep)
            {
                nfCell = FormulaCell(8, r, $"10*LOG10(1+(10^(MAX(-({gExpr}),0)/10)-1)*(MAX($H$2,1)/290))", res.StageNfDb, SNum2);
            }
            else if (isActivePassive && passiveUsesS2pThermalSep)
            {
                // Preserve exact live temperature linkage for S2P dissipative thermal noise: F(T) = 1 + (Ld - 1) * (T / 290)
                double fNow = Math.Pow(10.0, res.StageNfDb / 10.0);
                double ldMinus1 = Math.Max((fNow - 1.0) / Math.Max(sum.EffectiveTempK / CascadeEngine.T0Kelvin, 1e-6), 0.0);
                nfCell = FormulaCell(8, r, $"10*LOG10(1+({ldMinus1.ToString("G10", Inv)})*(MAX($H$2,1)/290))", res.StageNfDb, SNum2);
            }
            else
            {
                nfCell = NumCell(8, r, res.StageNfDb, SNum2);
            }

            // Anchor input-referred OIP3/OP1dB formulas to the exact evaluated operating point (honoring FreqParamTable
            // and TempDrift) so Excel fullCalcOnLoad recalculates identically without reverting to scalar stage fields.
            bool liveInputRef = !res.Bypassed && st.IsInputReferredNonlinear() && double.IsFinite(res.StageGainDb);
            string oip3Cell = liveInputRef && res.StageOip3Dbm.HasValue && double.IsFinite(res.StageOip3Dbm.Value)
                ? FormulaCell(9, r, $"{(res.StageOip3Dbm.Value - res.StageGainDb).ToString("0.####", Inv)}+{gExpr}", res.StageOip3Dbm.Value, SFormulaSign2)
                : NumCell(9, r, res.StageOip3Dbm, SSign2);
            string op1Cell = liveInputRef && st.Kind != StageKind.Limiter && hasFiniteOp1
                ? FormulaCell(10, r, $"{(res.StageOp1dbDbm!.Value - res.StageGainDb).ToString("0.####", Inv)}+{gExpr}", res.StageOp1dbDbm!.Value, SFormulaSign2)
                : NumCell(10, r, res.StageOp1dbDbm, SSign2);

            // Wire live TempDrift gain linkage to $H$2 when a non-bypassed stage specifies non-zero GainDbPerC
            string gainCell;
            if (!res.Bypassed && st.TempDrift is { } td && Math.Abs(td.GainDbPerC) > 1e-9)
            {
                double baseGAtEvalT = res.StageGainDb - td.GainDbPerC * (sum.EffectiveTempK - 273.15 - td.RefTempC);
                string gFormula = $"{baseGAtEvalT.ToString("0.####", Inv)}+({td.GainDbPerC.ToString("0.######", Inv)})*($H$2-273.15-({td.RefTempC.ToString("0.##", Inv)}))";
                if (st.Kind.IsPassive()) gFormula = $"MIN({gFormula},0)";
                gainCell = FormulaCell(7, r, gFormula, res.StageGainDb, SFormulaSign2);
            }
            else
            {
                gainCell = NumCell(7, r, res.StageGainDb, SSign2);
            }

            sb.Append($"<row r=\"{r}\">");
            sb.Append(StrCell(1, r, $"S{res.Index}"));
            sb.Append(StrCell(2, r, res.Group));
            sb.Append(StrCell(3, r, res.Name));
            sb.Append(StrCell(4, r, res.PartNumber));
            sb.Append(StrCell(5, r, res.Vendor));
            sb.Append(statusCell);
            sb.Append(gainCell);
            sb.Append(nfCell);
            sb.Append(oip3Cell);
            sb.Append(op1Cell);
            sb.Append(FormulaCell(11, r, cumGainFormula, res.CumGainDb, SFormulaSign2));
            sb.Append(FormulaCell(12, r, cumNfFormula, res.CumNfDb, SFormula2));
            sb.Append(FormulaCell(13, r, pinFormula, res.PinDbm, SNum2));
            sb.Append(poutCell);
            sb.Append(backoffCell);
            sb.Append(NumCell(16, r, res.FreqOutMhz, SNormal));
            sb.Append(NumCell(17, r, vdc, SNum2));
            sb.Append(NumCell(18, r, idc, SNum1));
            sb.Append(FormulaCell(19, r, $"Q{r}*R{r}/1000", res.DcPowerW, SNum2));
            sb.Append(NumCell(20, r, cost, SNum2));
            sb.Append("</row>");
        }

        if (count > 0)
        {
            int lastRow = firstRow + count - 1;
            int totRow = lastRow + 1;

            var oip3Rows = new List<int>();
            var smoothOp1Rows = new List<int>();
            var limiterOp1Rows = new List<int>();
            for (int i = 0; i < count; i++)
            {
                var st = project.Stages[i];
                var res = eval.Stages[i];
                if (res.Bypassed) continue;
                if (res.StageOip3Dbm.HasValue && double.IsFinite(res.StageOip3Dbm.Value)) oip3Rows.Add(firstRow + i);
                if (res.StageOp1dbDbm.HasValue && double.IsFinite(res.StageOp1dbDbm.Value))
                {
                    if (st.Kind == StageKind.Limiter && project.Config.EnableLimiterClamping)
                        limiterOp1Rows.Add(firstRow + i);
                    else
                        smoothOp1Rows.Add(firstRow + i);
                }
            }

            string totOip3Cell;
            if (oip3Rows.Count > 0 && sum.TotalOip3Dbm.HasValue && double.IsFinite(sum.TotalOip3Dbm.Value))
            {
                string oip3Formula = project.Config.Iip3Method == Iip3Method.NonCoherentPower
                    ? $"K{lastRow}-5*LOG10({string.Join("+", oip3Rows.Select(r => $"10^(2*(K{r}-I{r})/10)"))})"
                    : $"K{lastRow}-10*LOG10({string.Join("+", oip3Rows.Select(r => $"10^((K{r}-I{r})/10)"))})";
                totOip3Cell = FormulaCell(9, totRow, oip3Formula, sum.TotalOip3Dbm.Value, STotalSign2);
            }
            else
            {
                totOip3Cell = NumCell(9, totRow, sum.TotalOip3Dbm, STotalSign2);
            }

            string totOp1Cell;
            bool mixedRappAndLimiter = project.Config.EnableCompressionPropagation
                && smoothOp1Rows.Count >= 1 && limiterOp1Rows.Count >= 1;
            if (!mixedRappAndLimiter && (smoothOp1Rows.Count > 0 || limiterOp1Rows.Count > 0) && sum.TotalOp1dbDbm.HasValue && double.IsFinite(sum.TotalOp1dbDbm.Value))
            {
                var terms = new List<string>();
                if (smoothOp1Rows.Count > 0)
                {
                    // Pure p=2 Rapp compression propagation has exact closed-form live formula: G_tot - 5*log10(sum 10^((G_i - OP1_i)/5))
                    terms.Add(project.Config.EnableCompressionPropagation
                        ? $"K{lastRow}-5*LOG10({string.Join("+", smoothOp1Rows.Select(r => $"10^((K{r}-J{r})/5)"))})"
                        : $"K{lastRow}-10*LOG10({string.Join("+", smoothOp1Rows.Select(r => $"10^((K{r}-J{r})/10)"))})");
                }
                foreach (int lr in limiterOp1Rows)
                    terms.Add($"J{lr}+K{lastRow}-K{lr}");
                string op1Formula = terms.Count == 1 ? terms[0] : $"MIN({string.Join(",", terms)})";
                totOp1Cell = FormulaCell(10, totRow, op1Formula, sum.TotalOp1dbDbm.Value, STotalSign2);
            }
            else
            {
                totOp1Cell = NumCell(10, totRow, sum.TotalOp1dbDbm, STotalSign2);
            }

            sb.Append($"<row r=\"{totRow}\" ht=\"23\" customHeight=\"1\">");
            sb.Append(StrCell(1, totRow, Pick("总计", "Total"), STotal));
            sb.Append(StrCell(2, totRow, Pick($"{count} 级", $"{count} stg"), STotal));
            sb.Append(StrCell(3, totRow, Pick("整机级联汇总", "System Cascade Total"), STotal));
            sb.Append(StrCell(4, totRow, "", STotal));
            sb.Append(StrCell(5, totRow, "", STotal));
            int specFailCnt = checks.Count(x => !x.Passed);
            string totStatus = sum.ArchitectureWarningCount > 0
                ? Pick($"架构不可行：{sum.ArchitectureWarningCount} 级", $"Infeasible: {sum.ArchitectureWarningCount}")
                : (sum.WarningCount, specFailCnt) switch
            {
                (> 0, > 0) => Pick($"{sum.WarningCount}告警/{specFailCnt}未达标", $"{sum.WarningCount} warn/{specFailCnt} fail"),
                (> 0, 0) => Pick($"{sum.WarningCount} 项告警", $"{sum.WarningCount} warn"),
                (0, > 0) => Pick($"{specFailCnt} 项未达标", $"{specFailCnt} fail"),
                _ => Pick("全部正常", "All OK")
            };
            string okLblTot = Pick("正常", "OK");
            string bypassLblTot = Pick("旁路", "Bypass");
            string warnCountExpr = $"COUNTIFS(F{firstRow}:F{lastRow},\"<>\"&\"{okLblTot}\",F{firstRow}:F{lastRow},\"<>\"&\"{bypassLblTot}\")";
            string totStatusFormula = sum.ArchitectureWarningCount > 0
                ? $"\"{totStatus}\""
                : specFailCnt > 0
                    ? $"IF({warnCountExpr}>0,{warnCountExpr}&\"{Pick($"告警/{specFailCnt}未达标", $" warn/{specFailCnt} fail")}\",\"{Pick($"{specFailCnt} 项未达标", $"{specFailCnt} fail")}\")"
                    : $"IF({warnCountExpr}>0,{warnCountExpr}&\"{Pick(" 项告警", " warn")}\",\"{Pick("全部正常", "All OK")}\")";
            sb.Append(StrFormulaCell(6, totRow, totStatusFormula, totStatus, (sum.ArchitectureWarningCount > 0 || sum.WarningCount > 0 || specFailCnt > 0) ? SFail : SPass));
            sb.Append(FormulaCell(7, totRow, $"K{lastRow}", sum.TotalGainDb, STotalSign2));
            sb.Append(StrCell(8, totRow, "—", STotal));
            sb.Append(totOip3Cell);
            sb.Append(totOp1Cell);
            sb.Append(FormulaCell(11, totRow, $"K{lastRow}", sum.TotalGainDb, STotalSign2));
            sb.Append(FormulaCell(12, totRow, $"L{lastRow}", sum.TotalNfDb, STotalNum2));
            sb.Append(FormulaCell(13, totRow, "$B$2", sum.EffectivePinDbm, STotalSign2));
            sb.Append(FormulaCell(14, totRow, $"N{lastRow}", sum.OutputPowerDbm, STotalSign2));
            sb.Append(StrCell(15, totRow, "—", STotal));
            sb.Append(NumCell(16, totRow, sum.FinalFreqMhz, STotal));
            sb.Append(StrCell(17, totRow, "—", STotal));
            sb.Append(StrCell(18, totRow, "—", STotal));
            sb.Append(FormulaCell(19, totRow, $"SUM(S{firstRow}:S{lastRow})", sum.TotalDcPowerW, STotalNum2));
            sb.Append(FormulaCell(20, totRow, $"SUM(T{firstRow}:T{lastRow})", sum.TotalBomCost, STotalNum2));
            sb.Append("</row>");
            if (sum.HasIncompleteOip3Data || sum.HasIncompleteOp1dbData)
            {
                var missingTags = new List<string>(2);
                if (sum.HasIncompleteOip3Data) missingTags.Add("OIP3");
                if (sum.HasIncompleteOp1dbData) missingTags.Add("OP1dB");
                int noteRow = totRow + 1;
                sb.Append($"<row r=\"{noteRow}\">{StrCell(1, noteRow, Pick("注", "Note"), SLabel)}{StrCell(2, noteRow, Pick($"链路中存在未填写 {string.Join("/", missingTags)} 的有源/限幅级，汇总线性度/压缩点仅供局部参考", $"Active/limiter stage(s) missing {string.Join("/", missingTags)}; summary linearity/compression is partial"), SLabel)}</row>");
            }
        }

        return WrapWorksheet(ColWidths(6, 12, 18, 16, 13, 14, 12, 12, 12, 12, 14, 14, 13, 13, 14, 14, 9, 10, 12, 10), sb.ToString());
    }

    private static string BuildMultiStateSheet(ChainProject project, IReadOnlyList<EvaluationResult> allStates)
    {
        bool isTx = project.Config.Direction == ChainDirection.Transmit;
        var sb = new StringBuilder();
        sb.Append($"<row r=\"1\" ht=\"26\" customHeight=\"1\">{StrCell(1, 1, Pick($"{project.Config.Name} — 多工作状态对比矩阵", $"{project.Config.Name} — Multi-State Comparison Matrix"), STitle)}</row>");

        string[] hdrs = IsEnglish
            ? new[]
            {
                "State", "Pin (dBm)", "Freq In (MHz)", "Freq Out (MHz)", "BW (MHz)", "Temp (°C)",
                "Gain (dB)", "NF (dB)", "IIP3 (dBm)", "OIP3 (dBm)",
                "OP1dB (dBm)", "Pout (dBm)", "SFDR (dB)", isTx ? "PAE (%)" : "Sens. (dBm)", "DC Power (W)", "Warnings"
            }
            : new[]
            {
                "工作状态", "输入 Pin (dBm)", "输入频率 (MHz)", "输出频率 (MHz)", "带宽 (MHz)", "温度 (°C)",
                "总增益 (dB)", "级联 NF (dB)", "系统 IIP3 (dBm)", "系统 OIP3 (dBm)",
                "压缩点 OP1dB (dBm)", "输出 Pout (dBm)", "SFDR (dB)", isTx ? "发射效率 PAE (%)" : "灵敏度 (dBm)", "DC 功耗 (W)", "告警数"
            };
        sb.Append("<row r=\"3\" ht=\"24\" customHeight=\"1\">");
        for (int c = 0; c < hdrs.Length; c++) sb.Append(StrCell(c + 1, 3, hdrs[c], SHeader));
        sb.Append("</row>");

        int r = 4;
        foreach (var ev in allStates)
        {
            var s = ev.Summary;
            sb.Append($"<row r=\"{r}\">");
            sb.Append(StrCell(1, r, s.ActiveStateName));
            sb.Append(NumCell(2, r, s.EffectivePinDbm, SSign2));
            sb.Append(NumCell(3, r, s.EffectiveFreqMhz, SNormal));
            sb.Append(NumCell(4, r, s.FinalFreqMhz, SNormal));
            sb.Append(NumCell(5, r, s.EffectiveBandwidthMhz, SNormal));
            sb.Append(NumCell(6, r, s.EffectiveTempK - 273.15, SNum1));
            sb.Append(NumCell(7, r, s.TotalGainDb, SSign2));
            sb.Append(NumCell(8, r, s.TotalNfDb, SNum2));
            sb.Append(s.HasIncompleteOip3Data
                ? StrCell(9, r, s.TotalIip3Dbm.HasValue ? Pick($"{s.TotalIip3Dbm.Value.ToString("+0.00;-0.00;0.00", Inv)} (缺 OIP3)", $"{s.TotalIip3Dbm.Value.ToString("+0.00;-0.00;0.00", Inv)} (no OIP3)") : Pick("未知 (缺 OIP3)", "N/A (no OIP3)"))
                : NumCell(9, r, s.TotalIip3Dbm, SSign2));
            sb.Append(s.HasIncompleteOip3Data
                ? StrCell(10, r, s.TotalOip3Dbm.HasValue ? Pick($"{s.TotalOip3Dbm.Value.ToString("+0.00;-0.00;0.00", Inv)} (缺 OIP3)", $"{s.TotalOip3Dbm.Value.ToString("+0.00;-0.00;0.00", Inv)} (no OIP3)") : Pick("未知 (缺 OIP3)", "N/A (no OIP3)"))
                : NumCell(10, r, s.TotalOip3Dbm, SSign2));
            sb.Append(s.HasIncompleteOp1dbData
                ? StrCell(11, r, s.TotalOp1dbDbm.HasValue ? Pick($"{s.TotalOp1dbDbm.Value.ToString("+0.00;-0.00;0.00", Inv)} (缺 OP1dB)", $"{s.TotalOp1dbDbm.Value.ToString("+0.00;-0.00;0.00", Inv)} (no OP1dB)") : Pick("未知 (缺 OP1dB)", "N/A (no OP1dB)"))
                : NumCell(11, r, s.TotalOp1dbDbm, SSign2));
            sb.Append(NumCell(12, r, s.OutputPowerDbm, SSign2));
            sb.Append(s.HasIncompleteOip3Data
                ? StrCell(13, r, s.SfdrDb.HasValue ? Pick($"{s.SfdrDb.Value.ToString("0.00", Inv)} (缺 OIP3)", $"{s.SfdrDb.Value.ToString("0.00", Inv)} (no OIP3)") : Pick("未知 (缺 OIP3)", "N/A (no OIP3)"))
                : NumCell(13, r, s.SfdrDb, SNum2));
            sb.Append(NumCell(14, r, isTx ? s.PaePct : s.SensitivityDbm, SNum1));
            sb.Append(NumCell(15, r, s.TotalDcPowerW, SNum2));
            sb.Append(NumCell(16, r, s.WarningCount, SInt));
            sb.Append("</row>");
            r++;
        }

        return WrapWorksheet(ColWidths(18, 13, 14, 14, 11, 10, 12, 12, 14, 14, 15, 14, 11, 15, 12, 9), sb.ToString());
    }

    private static string BuildBomSheet(ChainProject project, IReadOnlyList<ReportExporter.BomGroupRow> bom)
    {
        var sb = new StringBuilder();
        sb.Append($"<row r=\"1\" ht=\"26\" customHeight=\"1\">{StrCell(1, 1, Pick($"{project.Config.Name} — 聚合 BOM 物料与 SWaP-C 清单（同时列出装机额定功耗与当前状态预计激活功耗）", $"{project.Config.Name} — Aggregated BOM & SWaP-C (Installed Rated vs Active State Power)"), STitle)}</row>");

        string[] hdrs = IsEnglish
            ? new[] { "#", "Vendor", "Part Number", "Kind", "Name", "Stage Refs", "Qty", "Key RF Specs", "Unit DC (W)", "Installed DC (W)", "Active DC (W)", "Unit Cost", "Subtotal Cost" }
            : new[] { "序号", "厂商", "型号", "器件类型", "代表名称", "链路位号", "数量 Qty", "典型射频参数", "单件额定功耗(W)", "装机额定功耗(W)", "当前激活功耗(W)", "单价", "小计成本" };
        sb.Append("<row r=\"3\" ht=\"24\" customHeight=\"1\">");
        for (int c = 0; c < hdrs.Length; c++) sb.Append(StrCell(c + 1, 3, hdrs[c], SHeader));
        sb.Append("</row>");

        const int firstRow = 4;
        for (int i = 0; i < bom.Count; i++)
        {
            int r = firstRow + i;
            var b = bom[i];
            sb.Append($"<row r=\"{r}\">");
            sb.Append(NumCell(1, r, i + 1, SInt));
            sb.Append(StrCell(2, r, b.Vendor));
            sb.Append(StrCell(3, r, b.PartNumber));
            sb.Append(StrCell(4, r, b.Kind.DisplayName()));
            sb.Append(StrCell(5, r, b.RepresentativeName));
            sb.Append(StrCell(6, r, b.StageRefs));
            sb.Append(NumCell(7, r, b.Qty, SInt));
            sb.Append(StrCell(8, r, b.SpecSummary));
            sb.Append(NumCell(9, r, b.UnitDcPowerW, SNum2));
            sb.Append(FormulaCell(10, r, $"G{r}*I{r}", b.Qty * b.UnitDcPowerW, SNum2));
            sb.Append(NumCell(11, r, b.TotalDcPowerW, SNum2));
            sb.Append(NumCell(12, r, b.UnitCost, SNum2));
            sb.Append(FormulaCell(13, r, $"G{r}*L{r}", b.Qty * b.UnitCost, SNum2));
            sb.Append("</row>");
        }

        if (bom.Count > 0)
        {
            int last = firstRow + bom.Count - 1;
            int tot = last + 1;
            double nomTotalDc = bom.Sum(x => x.Qty * x.UnitDcPowerW);
            double activeTotalDc = bom.Sum(x => x.TotalDcPowerW);
            double nomTotalCost = bom.Sum(x => x.Qty * x.UnitCost);
            sb.Append($"<row r=\"{tot}\" ht=\"23\" customHeight=\"1\">");
            sb.Append(StrCell(1, tot, Pick("合计", "Total"), STotal));
            sb.Append(StrCell(2, tot, "", STotal));
            sb.Append(StrCell(3, tot, Pick($"{bom.Count} 种器件", $"{bom.Count} parts"), STotal));
            sb.Append(StrCell(4, tot, "", STotal));
            sb.Append(StrCell(5, tot, "", STotal));
            sb.Append(StrCell(6, tot, "", STotal));
            int totalBomQty = bom.Sum(x => x.Qty);
            sb.Append(FormulaCell(7, tot, $"SUM(G{firstRow}:G{last})", totalBomQty, STotal));
            sb.Append(StrCell(8, tot, "", STotal));
            sb.Append(StrCell(9, tot, "", STotal));
            sb.Append(FormulaCell(10, tot, $"SUM(J{firstRow}:J{last})", nomTotalDc, STotalNum2));
            sb.Append(FormulaCell(11, tot, $"SUM(K{firstRow}:K{last})", activeTotalDc, STotalNum2));
            sb.Append(StrCell(12, tot, "", STotal));
            sb.Append(FormulaCell(13, tot, $"SUM(M{firstRow}:M{last})", nomTotalCost, STotalNum2));
            sb.Append("</row>");
        }

        return WrapWorksheet(ColWidths(7, 14, 18, 13, 18, 14, 10, 32, 13, 13, 13, 10, 12), sb.ToString());
    }

    private const string ContentTypesXml = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
          <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
          <Default Extension="xml" ContentType="application/xml"/>
          <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
          <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
          <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
          <Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
          <Override PartName="/xl/worksheets/sheet3.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
          <Override PartName="/xl/worksheets/sheet4.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
          <Override PartName="/xl/worksheets/sheet5.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
        </Types>
        """;

    private const string RootRelsXml = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
        </Relationships>
        """;

    private const string WorkbookRelsXml = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
          <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>
          <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet3.xml"/>
          <Relationship Id="rId4" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet4.xml"/>
          <Relationship Id="rId5" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet5.xml"/>
          <Relationship Id="rId6" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
        </Relationships>
        """;

    private static string BuildWorkbookXml() => $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                  xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
          <sheets>
            <sheet name="{Pick("总览与指标核查", "Overview &amp; Specs")}" sheetId="1" r:id="rId1"/>
            <sheet name="{Pick("级联链路预算", "Cascade Budget")}" sheetId="2" r:id="rId2"/>
            <sheet name="{Pick("多状态对比", "Operating States")}" sheetId="3" r:id="rId3"/>
            <sheet name="{Pick("BOM与功耗清单", "BOM &amp; SWaP-C")}" sheetId="4" r:id="rId4"/>
            <sheet name="{Pick("分析与验证决策", "Analytics &amp; Verify")}" sheetId="5" r:id="rId5"/>
          </sheets>
          <calcPr calcId="191029" fullCalcOnLoad="1"/>
        </workbook>
        """;

    private const string StylesXml = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <numFmts count="3">
            <numFmt numFmtId="164" formatCode="+0.00;-0.00;0.00"/>
            <numFmt numFmtId="165" formatCode="0.00"/>
            <numFmt numFmtId="166" formatCode="0.0"/>
          </numFmts>
          <fonts count="6">
            <font><sz val="10"/><name val="Microsoft YaHei"/><color rgb="FF0F172A"/></font>
            <font><b/><sz val="14"/><name val="Microsoft YaHei"/><color rgb="FF0F172A"/></font>
            <font><b/><sz val="10"/><name val="Microsoft YaHei"/><color rgb="FFFFFFFF"/></font>
            <font><b/><sz val="10"/><name val="Microsoft YaHei"/><color rgb="FF0F172A"/></font>
            <font><b/><sz val="10"/><name val="Microsoft YaHei"/><color rgb="FF166534"/></font>
            <font><b/><sz val="10"/><name val="Microsoft YaHei"/><color rgb="FF991B1B"/></font>
          </fonts>
          <fills count="8">
            <fill><patternFill patternType="none"/></fill>
            <fill><patternFill patternType="gray125"/></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FF0F4C81"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFF1F5F9"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFDCFCE7"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFFEE2E2"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFE0F2FE"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFF0F9FF"/></patternFill></fill>
          </fills>
          <borders count="2">
            <border><left/><right/><top/><bottom/><diagonal/></border>
            <border>
              <left style="thin"><color rgb="FFE2E8F0"/></left>
              <right style="thin"><color rgb="FFE2E8F0"/></right>
              <top style="thin"><color rgb="FFE2E8F0"/></top>
              <bottom style="thin"><color rgb="FFE2E8F0"/></bottom>
            </border>
          </borders>
          <cellStyleXfs count="1">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0"/>
          </cellStyleXfs>
          <cellXfs count="15">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1"/>
            <xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/>
            <xf numFmtId="0" fontId="2" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>
            <xf numFmtId="165" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1"/>
            <xf numFmtId="164" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1"/>
            <xf numFmtId="166" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1"/>
            <xf numFmtId="1" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1"/>
            <xf numFmtId="0" fontId="3" fillId="3" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>
            <xf numFmtId="165" fontId="3" fillId="3" borderId="1" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1"/>
            <xf numFmtId="164" fontId="3" fillId="3" borderId="1" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1"/>
            <xf numFmtId="0" fontId="4" fillId="4" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>
            <xf numFmtId="0" fontId="5" fillId="5" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>
            <xf numFmtId="0" fontId="3" fillId="6" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>
            <xf numFmtId="165" fontId="3" fillId="7" borderId="1" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1"/>
            <xf numFmtId="164" fontId="3" fillId="7" borderId="1" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1"/>
          </cellXfs>
        </styleSheet>
        """;
}
