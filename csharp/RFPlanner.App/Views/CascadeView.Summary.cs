using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class CascadeView
{
    private ulong _lastSummaryRev;
    private ulong _lastSelectedColRev;
    private int _lastSelectedColIdx = -1;

    private static string FmtSigned(double? v, string unit, string fmt = "+0.00;-0.00;0.00") =>
        v.HasValue && double.IsFinite(v.Value)
            ? string.Format(CultureInfo.InvariantCulture, "{0:" + fmt + "} {1}", v.Value, unit)
            : "—";

    private static string FmtUnsigned(double? v, string unit, string fmt = "F2") =>
        v.HasValue && double.IsFinite(v.Value)
            ? string.Format(CultureInfo.InvariantCulture, "{0:" + fmt + "} {1}", v.Value, unit)
            : "—";

    private void RefreshSystemSummary(EvaluationResult eval, ulong combinedRev)
    {
        if (_lastSummaryRev == combinedRev && SummaryCol0.Children.Count > 0) return;
        _lastSummaryRev = combinedRev;

        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;

        SummaryCol0.Children.Clear();
        SummaryCol1.Children.Clear();
        SummaryCol2.Children.Clear();

        double nfLinear = Math.Pow(10.0, sum.TotalNfDb / 10.0);
        double eqNoiseTempK = Math.Max(0.0, 290.0 * (nfLinear - 1.0));
        double sysNoiseTempK = Math.Max(sum.EffectiveTempK, 1.0) + eqNoiseTempK;
        double maxGainCompDb = eval.Stages
            .Where(s => !s.Bypassed && s.PoutLinearDbm - s.PoutDbm > 0.05)
            .Select(s => s.PoutLinearDbm - s.PoutDbm)
            .DefaultIfEmpty(0.0)
            .Max();
        double? ldrDb = sum.TotalIp1dbDbm.HasValue
            ? sum.TotalIp1dbDbm.Value - sum.MdsDbm
            : null;
        double installedDcW = _app.Project.Stages
            .Where(s => s.DcVoltageV > 0.0 && s.DcCurrentMa > 0.0)
            .Sum(s => s.DcVoltageV * s.DcCurrentMa / 1000.0);
        int activeStageCount = eval.Stages.Count(s => !s.Bypassed);

        var topNfStage = eval.Stages
            .Where(s => !s.Bypassed && s.NfContributionPct > 0.5)
            .OrderByDescending(s => s.NfContributionPct)
            .FirstOrDefault();
        var topIip3Stage = eval.Stages
            .Where(s => !s.Bypassed && s.Iip3ContributionPct > 0.5)
            .OrderByDescending(s => s.Iip3ContributionPct)
            .FirstOrDefault();

        // ── Column 0: Noise & Sensitivity (zero duplication with Top 5-Card KPI Ribbon!) ──
        AddSectionHeader(SummaryCol0, isTx ? Pick("发射噪声与效率", "TX Noise & Efficiency") : Pick("噪声与灵敏度", "Noise & Sensitivity"), "TextSecondaryBrush");
        if (isTx)
        {
            AddMetricRow(SummaryCol0, Pick("输出噪密", "Out Noise Density"), $"{sum.OutputNoiseDensityDbmHz:F1} dBm/Hz", bold: true);
            AddMetricRow(SummaryCol0, Pick("输出热噪底", "Out Noise Floor"), $"{sum.OutputNoiseFloorDbm:F1} dBm");
            AddMetricRow(SummaryCol0, Pick("输入热噪底", "In Noise Floor"), $"{sum.InputNoiseFloorDbm:F1} dBm");
        }
        else
        {
            AddMetricRow(SummaryCol0, "MDS", $"{sum.MdsDbm:F1} dBm", bold: true);
            AddMetricRow(SummaryCol0, Pick("接收灵敏度", "RX Sensitivity"), $"{sum.SensitivityDbm:F1} dBm", valueBrushKey: "AccentTextBrush", bold: true);
            AddMetricRow(SummaryCol0, Pick("输出热噪底", "Out Noise Floor"), $"{sum.OutputNoiseFloorDbm:F1} dBm");
        }
        AddMetricRow(SummaryCol0, Pick("输出 SNR", "Output SNR"), $"{sum.SnrOutDb:F1} dB");
        AddMetricRow(SummaryCol0, Pick("等效噪温 Te", "Eq. Noise Temp Te"),
            $"{eqNoiseTempK:F0} K (Tsys {sysNoiseTempK:F0} K)",
            tooltip: Pick(
                $"等效输入噪声温度 Te = T₀·(F − 1) = 290 × ({nfLinear:F2} − 1) ≈ {eqNoiseTempK:F0} K（由级联 NF = {sum.TotalNfDb:F2} dB 折算）\n系统总噪声温度 Tsys = T_amb + Te = {sum.EffectiveTempK:0.#} + {eqNoiseTempK:F0} ≈ {sysNoiseTempK:F0} K\n注：Te 为链路内部噪声折算至输入端的等效电阻温度，并非器件物理工作温度；当前环境温度 T_amb = {sum.EffectiveTempK - 273.15:0.#}°C ({sum.EffectiveTempK:0.#} K)",
                $"Equivalent input noise temp Te = T₀·(F − 1) = 290 × ({nfLinear:F2} − 1) ≈ {eqNoiseTempK:F0} K (from cascade NF = {sum.TotalNfDb:F2} dB)\nSystem noise temp Tsys = T_amb + Te = {sum.EffectiveTempK:0.#} + {eqNoiseTempK:F0} ≈ {sysNoiseTempK:F0} K\nNote: Te is equivalent input noise temperature, not physical temperature; ambient T_amb = {sum.EffectiveTempK - 273.15:0.#}°C ({sum.EffectiveTempK:0.#} K)"));
        AddMetricRow(SummaryCol0, Pick("主导噪声贡献级", "Dominant NF Stage"),
            topNfStage != null ? $"S{topNfStage.Index} {topNfStage.Name} ({topNfStage.NfContributionPct:F0}%)" : "—",
            clickAction: topNfStage != null ? () => JumpToBottleneckStage(topNfStage.Index - 1) : null,
            isLast: true);

        // ── Column 1: Linearity & Dynamic Range (R2-P1-06) ──
        AddSectionHeader(SummaryCol1, Pick("线性度与动态范围", "Linearity & Dynamic Range"), "TextSecondaryBrush");
        double? sumIp3Alt = isTx ? sum.TotalIip3Dbm : sum.TotalOip3Dbm;
        AddMetricRow(SummaryCol1, isTx ? Pick("系统 IIP3", "System IIP3") : Pick("系统 OIP3", "System OIP3"),
            sum.HasIncompleteOip3Data
                ? (sumIp3Alt.HasValue ? $"{FmtSigned(sumIp3Alt, "dBm")}*" : Pick("未知 (缺 OIP3)", "Unknown (No OIP3)"))
                : FmtSigned(sumIp3Alt, "dBm"),
            valueBrushKey: sum.HasIncompleteOip3Data ? "WarningTextBrush" : "TextPrimaryBrush",
            bold: true,
            tooltip: sum.HasIncompleteOip3Data ? Pick("链路存在未填写 OIP3 的有源/限幅级，当前截点仅供局部参考", "Some active/limiter stages lack OIP3; value is partial reference only") : null);
        string oip2Tip = Pick("链路存在未填写 OIP2 的有源/限幅级，二阶线性度仅供局部参考", "Some active/limiter stages lack OIP2; 2nd-order linearity is partial reference only");
        AddMetricRow(SummaryCol1, Pick("系统 IIP2", "System IIP2"),
            sum.HasIncompleteOip2Data
                ? (sum.TotalIip2Dbm.HasValue ? $"{FmtSigned(sum.TotalIip2Dbm, "dBm")}*" : Pick("未知 (缺 OIP2)", "Unknown (No OIP2)"))
                : FmtSigned(sum.TotalIip2Dbm, "dBm"),
            valueBrushKey: sum.HasIncompleteOip2Data ? "WarningTextBrush" : "TextPrimaryBrush",
            tooltip: sum.HasIncompleteOip2Data ? oip2Tip : null);
        AddMetricRow(SummaryCol1, Pick("系统 OIP2", "System OIP2"),
            sum.HasIncompleteOip2Data
                ? (sum.TotalOip2Dbm.HasValue ? $"{FmtSigned(sum.TotalOip2Dbm, "dBm")}*" : Pick("未知 (缺 OIP2)", "Unknown (No OIP2)"))
                : FmtSigned(sum.TotalOip2Dbm, "dBm"),
            valueBrushKey: sum.HasIncompleteOip2Data ? "WarningTextBrush" : "TextPrimaryBrush",
            tooltip: sum.HasIncompleteOip2Data ? oip2Tip : null);
        string sfdr3Part = sum.SfdrDb.HasValue ? $"{sum.SfdrDb.Value:F1}{(sum.HasIncompleteOip3Data ? "*" : "")}" : (sum.HasIncompleteOip3Data ? Pick("缺OIP3", "No OIP3") : "—");
        string sfdr2Part = sum.Sfdr2Db.HasValue ? $"{sum.Sfdr2Db.Value:F1}{(sum.HasIncompleteOip2Data ? "*" : "")}" : (sum.HasIncompleteOip2Data ? Pick("缺OIP2", "No OIP2") : "—");
        string sfdrDisp = (sum.SfdrDb.HasValue || sum.Sfdr2Db.HasValue)
            ? (sum.Sfdr2Db.HasValue ? $"{sfdr3Part} / {sfdr2Part} dB" : $"{sfdr3Part} dB")
            : (sum.HasIncompleteOip3Data ? Pick("未知 (缺 OIP3)", "Unknown (No OIP3)") : "—");
        AddMetricRow(SummaryCol1, "SFDR3 / 2", sfdrDisp,
            valueBrushKey: (sum.HasIncompleteOip3Data || (sum.Sfdr2Db.HasValue && sum.HasIncompleteOip2Data)) ? "WarningTextBrush" : "TextPrimaryBrush",
            bold: true,
            tooltip: sum.HasIncompleteOip2Data ? oip2Tip : null);
        string ldrDisp = sum.HasIncompleteOp1dbData
            ? (ldrDb.HasValue ? $"{FmtUnsigned(ldrDb, "dB", "F1")}*" : Pick("未知 (缺 OP1dB)", "Unknown (No OP1dB)"))
            : FmtUnsigned(ldrDb, "dB", "F1");
        AddMetricRow(SummaryCol1, Pick("动态范围 LDR", "Linear DR (LDR)"), ldrDisp,
            valueBrushKey: sum.HasIncompleteOp1dbData ? "WarningTextBrush" : "TextPrimaryBrush");
        AddMetricRow(SummaryCol1, Pick("主导三阶交调级", "Dominant IMD3 Stage"),
            topIip3Stage != null
                ? $"S{topIip3Stage.Index} {topIip3Stage.Name} ({topIip3Stage.Iip3ContributionPct:F0}%)"
                : (sum.HasIncompleteOip3Data ? Pick("缺 OIP3", "No OIP3") : Pick("线性", "Linear")),
            valueBrushKey: topIip3Stage == null && sum.HasIncompleteOip3Data ? "WarningTextBrush" : "TextPrimaryBrush",
            clickAction: topIip3Stage != null ? () => JumpToBottleneckStage(topIip3Stage.Index - 1) : null,
            isLast: true);

        // ── Column 2: Frequency, Power & Architecture ──
        AddSectionHeader(SummaryCol2, Pick("频率、功耗与架构", "Freq, Power & Arch"), "TextSecondaryBrush");
        AddMetricRow(SummaryCol2, Pick("频率变换", "Freq Conversion"),
            $"{CascadeEngine.FormatFreq(sum.EffectiveFreqMhz)} → {CascadeEngine.FormatFreq(sum.FinalFreqMhz)}", bold: true);
        AddMetricRow(SummaryCol2, "Pin → Pout",
            $"{sum.EffectivePinDbm:+0.0;-0.0;0.0} → {sum.OutputPowerDbm:+0.0;-0.0;0.0} dBm");
        AddMetricRow(SummaryCol2, Pick("增益压缩", "Gain Compression"),
            maxGainCompDb > 0.05 ? $"-{maxGainCompDb:F2} dB" : "0.00 dB",
            valueBrushKey: maxGainCompDb >= 1.0 ? "DangerTextBrush" : maxGainCompDb > 0.1 ? "WarningTextBrush" : "SuccessTextBrush",
            bold: maxGainCompDb > 0.1);
        string dcVal = installedDcW > sum.TotalDcPowerW + 0.01
            ? Pick($"{sum.TotalDcPowerW:F2} W (额定 {installedDcW:F2} W)", $"{sum.TotalDcPowerW:F2} W (Rated {installedDcW:F2} W)")
            : $"{sum.TotalDcPowerW:F2} W";
        bool paeOver100 = isTx && sum.PaePct.HasValue && sum.PaePct.Value > 100.0;
        if (isTx && sum.PaePct.HasValue)
            dcVal += paeOver100 ? $" · PAE {sum.PaePct.Value:F1}% (!)" : $" · PAE {sum.PaePct.Value:F1}%";
        AddMetricRow(SummaryCol2, Pick("直流功耗", "DC Power"), dcVal,
            valueBrushKey: paeOver100 ? "WarningTextBrush" : "TextPrimaryBrush",
            tooltip: paeOver100 ? Pick("PAE 超过 100%，请核对各级直流功耗与输入/输出功率设置", "PAE exceeds 100%; verify stage DC power and RF Pin/Pout settings") : null);
        AddMetricRow(SummaryCol2, Pick("带宽 / 架构", "BW / Arch"),
            Pick(
                $"{CascadeEngine.FormatFreq(sum.EffectiveBandwidthMhz)} · {(isTx ? "TX" : "RX")} ({activeStageCount}/{eval.Stages.Count}级) · {sum.EffectiveTempK - 273.15:0.#}°C",
                $"{CascadeEngine.FormatFreq(sum.EffectiveBandwidthMhz)} · {(isTx ? "TX" : "RX")} ({activeStageCount}/{eval.Stages.Count}) · {sum.EffectiveTempK - 273.15:0.#}°C"),
            tooltip: Pick(
                $"信号带宽 {CascadeEngine.FormatFreq(sum.EffectiveBandwidthMhz)} · 链路方向 {(isTx ? "发射 TX" : "接收 RX")} · 激活 {activeStageCount}/{eval.Stages.Count} 级 · 环境温度 T_amb = {sum.EffectiveTempK - 273.15:0.#}°C ({sum.EffectiveTempK:0.#} K)",
                $"Bandwidth {CascadeEngine.FormatFreq(sum.EffectiveBandwidthMhz)} · Direction {(isTx ? "Transmit (TX)" : "Receive (RX)")} · Active {activeStageCount}/{eval.Stages.Count} stages · Ambient T_amb = {sum.EffectiveTempK - 273.15:0.#}°C ({sum.EffectiveTempK:0.#} K)"));
        int s2pCount = _app.Project.Stages.Count(s => _app.S2pMap.ContainsKey(s.Id));
        AddMetricRow(SummaryCol2, Pick("实测 S2P", "Measured S2P"),
            s2pCount > 0 ? Pick($"{s2pCount} / {_app.Project.Stages.Count} 级", $"{s2pCount} / {_app.Project.Stages.Count} stages") : Pick("参数模型", "Parametric"),
            valueBrushKey: s2pCount > 0 ? "SuccessTextBrush" : "TextMutedBrush",
            isLast: true);
    }

    /// <summary>
    /// Column 3 (Right Vertical Inspector): Displays essential parameters of the currently selected stage
    /// (Gain, NF, OIP3, OP1dB, VSWR, DC Power + stage feature &amp; quick actions) vertically without compressing Row 1.
    /// </summary>
    private void RefreshSelectedStageColumn(EvaluationResult eval, ulong combinedRev)
    {
        int selIdx = eval.Stages.Count == 0 ? -1 : Math.Clamp(_app.SelectedStageIndex, 0, eval.Stages.Count - 1);
        if (_lastSelectedColRev == combinedRev && _lastSelectedColIdx == selIdx && SummaryCol3.Children.Count > 0)
            return;
        ulong startProjRev = _app.ProjectRev;
        _lastSelectedColRev = combinedRev;
        _lastSelectedColIdx = selIdx;

        SummaryCol3.Children.Clear();
        // Removing a focused inline TextBox can synchronously trigger LostKeyboardFocus -> TryCommit() -> Notify() -> Refresh().
        // When that happens, the inner Refresh() has already rebuilt SummaryCol3 for the newest state; abort this stale outer call.
        if (_lastSelectedColRev != combinedRev || _lastSelectedColIdx != selIdx || _app.ProjectRev != startProjRev || SummaryCol3.Children.Count > 0)
            return;
        if (selIdx < 0)
        {
            AddSectionHeader(SummaryCol3, Pick("当前选中级", "Selected Stage"), "TextSecondaryBrush");
            var emptyTb = new TextBlock
            {
                Text = Pick("当前链路暂无器件", "No stages in chain"),
                FontSize = 12.0,
                Margin = new Thickness(0, 6, 0, 0)
            };
            emptyTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            SummaryCol3.Children.Add(emptyTb);
            return;
        }

        var sr = eval.Stages[selIdx];
        var st = selIdx < _app.Project.Stages.Count ? _app.Project.Stages[selIdx] : null;

        // Compact single-row header: "S3 · 一级低噪放" + status pill (no redundant Hero Gain duplicate!)
        var headerDock = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        string statusText = ResolveStageStatusLabel(sr, shortForm: true);
        bool isDanger = sr.ArchitectureWarning != null || sr.Status == LevelStatus.Overloaded || sr.SfbAllDisabled;
        bool isWarn = !isDanger && (sr.Status == LevelStatus.NearCompression || sr.LimiterClamped || sr.SfbOutOfBand);
        bool isMuted = sr.Bypassed;

        var statusPill = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 1),
            VerticalAlignment = VerticalAlignment.Center
        };
        statusPill.SetResourceReference(Border.BackgroundProperty, isDanger ? "DangerSoftBrush" : isWarn ? "WarningSoftBrush" : isMuted ? "BypassSurfaceBrush" : "SuccessSoftBrush");
        statusPill.SetResourceReference(Border.BorderBrushProperty, isDanger ? "DangerBorderBrush" : isWarn ? "WarningBorderBrush" : isMuted ? "HairlineStrongBrush" : "SuccessBorderBrush");
        var statusTb = new TextBlock
        {
            Text = statusText,
            FontSize = 10,
            FontWeight = FontWeights.Bold
        };
        statusTb.SetResourceReference(TextBlock.ForegroundProperty, isDanger ? "DangerTextBrush" : isWarn ? "WarningTextBrush" : isMuted ? "TextMutedBrush" : "SuccessTextBrush");
        statusPill.Child = statusTb;
        DockPanel.SetDock(statusPill, Dock.Right);
        headerDock.Children.Add(statusPill);
        var selHdrTb = new TextBlock
        {
            Text = $"S{sr.Index} · {sr.Name}",
            FontSize = 13.0,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        selHdrTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        headerDock.Children.Add(selHdrTb);
        SummaryCol3.Children.Add(headerDock);

        string subLine = string.IsNullOrWhiteSpace(sr.Vendor)
            ? sr.PartNumber
            : string.IsNullOrWhiteSpace(sr.PartNumber) ? sr.Vendor : $"{sr.PartNumber} · {sr.Vendor}";
        string feat = BuildStageFeatureSummary(sr, st);
        if (!string.IsNullOrWhiteSpace(feat))
            subLine = string.IsNullOrWhiteSpace(subLine) ? feat : $"{subLine} · {feat}";
        var subBorder = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 0, 0, 6),
            Margin = new Thickness(0, 0, 0, 2)
        };
        subBorder.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
        var subTb = new TextBlock
        {
            Text = $"{sr.Kind.ShortLabel()} · {(string.IsNullOrWhiteSpace(subLine) ? sr.Kind.DisplayName() : subLine)}",
            FontSize = 12.0,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        subTb.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        subBorder.Child = subTb;
        SummaryCol3.Children.Add(subBorder);

        // Model Source indicator (P0-03: S2P visibility right inside Inspector, backed by loaded S2pMap!)
        bool hasS2p = st != null && _app.S2pMap.ContainsKey(st.Id);
        bool hasBrokenS2pRef = st != null && !hasS2p && !string.IsNullOrWhiteSpace(st.S2pPath);
        string s2pModelLabel = hasS2p
            ? (string.IsNullOrWhiteSpace(st!.S2pPath) ? Pick("S2P · 已内嵌", "S2P · Embedded") : $"S2P · {System.IO.Path.GetFileName(st.S2pPath)}")
            : hasBrokenS2pRef
                ? Pick("参数模型 (S2P 缺失)", "Parametric (Missing S2P)")
                : Pick("参数模型", "Parametric");
        AddMetricRow(SummaryCol3, Pick("仿真模型", "Model"),
            s2pModelLabel,
            valueBrushKey: hasS2p ? "SuccessTextBrush" : hasBrokenS2pRef ? "WarningTextBrush" : "TextSecondaryBrush",
            bold: hasS2p || hasBrokenS2pRef);

        // Inline-editable core RF parameters (1-step editing without opening modal!)
        // Resolve stage by stable Stage.Id inside commit callbacks so insertions/reorders never write to the wrong stage.
        string stageId = sr.Id;
        int ResolveStageIdx() => _app.Project.Stages.FindIndex(x => x.Id == stageId);
        bool canEditGain = !sr.Bypassed && sr.Kind != StageKind.SwitchFilterBank;
        bool canEditNf = !sr.Bypassed && !sr.Kind.IsPassive();
        bool canEditLin = !sr.Bypassed;

        AddInlineEditRow(SummaryCol3, sr.Kind.IsPassive() ? Pick("增益 / IL (dB)", "Gain / IL (dB)") : Pick("增益 G (dB)", "Gain (dB)"),
            sr.Bypassed ? "BYP" : sr.StageGainDb.ToString("0.####", CultureInfo.InvariantCulture),
            canEditGain,
            raw =>
            {
                int liveIdx = ResolveStageIdx();
                return liveIdx >= 0 && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double g) && double.IsFinite(g) && _app.SetStageGainInline(liveIdx, g);
            });

        double effTempC = eval.Summary.EffectiveTempK - 273.15;
        AddInlineEditRow(SummaryCol3, Pick("噪声系数 NF (dB)", "Noise Fig (dB)"),
            canEditNf
                ? sr.StageNfDb.ToString("0.####", CultureInfo.InvariantCulture)
                : sr.StageNfDb.ToString("F2", CultureInfo.InvariantCulture),
            canEditNf,
            raw =>
            {
                int liveIdx = ResolveStageIdx();
                return liveIdx >= 0 && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double nf) && double.IsFinite(nf) && _app.SetStageNfInline(liveIdx, nf);
            },
            readOnlyTooltip: sr.Kind.IsPassive() && !sr.Bypassed
                ? Pick($"无源损耗按物理温度 {effTempC:0.#}°C 折算 IEEE 噪声系数：F = 1 + (L−1)·(T/290K)", $"Passive loss scaled at {effTempC:0.#}°C per IEEE NF: F = 1 + (L−1)·(T/290K)")
                : null);

        AddInlineEditRow(SummaryCol3, Pick("输出截点 OIP3 (dBm)", "OIP3 (dBm)"),
            sr.StageOip3Dbm.HasValue ? sr.StageOip3Dbm.Value.ToString("0.####", CultureInfo.InvariantCulture) : "",
            canEditLin,
            raw =>
            {
                int liveIdx = ResolveStageIdx();
                if (liveIdx < 0) return false;
                if (string.IsNullOrWhiteSpace(raw) || raw == "—") return _app.SetStageOip3Inline(liveIdx, null);
                return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) && _app.SetStageOip3Inline(liveIdx, v);
            }, placeholder: Pick("理想", "Ideal"));

        AddInlineEditRow(SummaryCol3, Pick("输出压缩 OP1dB (dBm)", "OP1dB (dBm)"),
            sr.StageOp1dbDbm.HasValue ? sr.StageOp1dbDbm.Value.ToString("0.####", CultureInfo.InvariantCulture) : "",
            canEditLin,
            raw =>
            {
                int liveIdx = ResolveStageIdx();
                if (liveIdx < 0) return false;
                if (string.IsNullOrWhiteSpace(raw) || raw == "—") return _app.SetStageOp1dbInline(liveIdx, null);
                return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) && _app.SetStageOp1dbInline(liveIdx, v);
            }, placeholder: Pick("理想", "Ideal"));

        // Live Operating Telemetry + True Bypass Delta Impact + Tolerances
        AddMetricRow(SummaryCol3, "Pin → Pout",
            $"{sr.PinDbm:+0.0;-0.0;0.0} → {sr.PoutDbm:+0.0;-0.0;0.0} dBm");
        AddMetricRow(SummaryCol3, Pick("P1dB 裕量", "P1dB Margin"),
            sr.BackoffToP1db.HasValue ? $"{sr.BackoffToP1db.Value:+0.0;-0.0;0.0} dB" : "—",
            valueBrushKey: AppController.MarginBrushKey(sr.BackoffToP1db),
            bold: sr.BackoffToP1db.HasValue && sr.BackoffToP1db.Value <= CascadeEngine.NearCompressionMarginDb);
        string impactText = ComputeBypassDeltaSummary(eval, selIdx);
        AddMetricRow(SummaryCol3, Pick("旁路预览 Δ∑", "Bypass Δ∑"),
            impactText,
            valueBrushKey: sr.NfContributionPct >= 25 || sr.Iip3ContributionPct >= 25 ? "WarningTextBrush" : "TextSecondaryBrush",
            bold: sr.NfContributionPct >= 25 || sr.Iip3ContributionPct >= 25);
        AddMetricRow(SummaryCol3, Pick("容差 ±G/NF/IP3", "Tol ±G/NF/IP3"),
            st != null ? $"±{st.GainTolDb:0.##} / ±{st.NfTolDb:0.##} / ±{st.Oip3TolDb:0.#}" : "—",
            valueBrushKey: "TextSecondaryBrush");
        AddMetricRow(SummaryCol3, Pick("驻波 VSWR (入/出)", "VSWR (In/Out)"), st != null ? $"{st.VswrIn:F2} / {st.VswrOut:F2}" : "—");
        string dcText = sr.DcPowerW > 0.001
            ? (st != null && st.DcVoltageV > 0 && st.DcCurrentMa > 0
                ? $"{sr.DcPowerW:F2} W ({st.DcVoltageV:0.#}V·{st.DcCurrentMa:0.#}mA)"
                : $"{sr.DcPowerW:F2} W")
            : (sr.Kind.IsPassive() ? Pick("无源 (0 W)", "Passive (0 W)") : "0 W");

        bool tunableAtt = sr.Kind == StageKind.Attenuator && sr.EffectiveAttenuatorType.IsTunable();
        AddMetricRow(SummaryCol3, Pick("直流功耗 DC", "DC Power"), dcText, isLast: !tunableAtt);

        // Quick DSA / VVA +/- control right in the vertical column when an attenuator is selected
        if (tunableAtt)
        {
            double attDb = sr.Bypassed ? 0.0 : Math.Max(-sr.StageGainDb, 0.0);
            var attRow = new DockPanel { Margin = new Thickness(0, 5, 0, 2), IsEnabled = !sr.Bypassed };
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var minusBtn = new Button { Content = "−", Style = (Style)FindResource("CompactPillButton"), Width = 24, Padding = new Thickness(0), FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 4, 0) };
            minusBtn.Click += SelectedAttenMinus_Click;
            var valLbl = new TextBlock { Text = $"{attDb:0.##} dB", FontSize = 12.0, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 3, 0) };
            valLbl.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            Typography.SetNumeralAlignment(valLbl, FontNumeralAlignment.Tabular);
            var plusBtn = new Button { Content = "+", Style = (Style)FindResource("CompactPillButton"), Width = 24, Padding = new Thickness(0), FontWeight = FontWeights.Bold, Margin = new Thickness(4, 0, 0, 0) };
            plusBtn.Click += SelectedAttenPlus_Click;
            btns.Children.Add(minusBtn);
            btns.Children.Add(valLbl);
            btns.Children.Add(plusBtn);
            DockPanel.SetDock(btns, Dock.Right);
            attRow.Children.Add(btns);
            var attLbl = new TextBlock
            {
                Text = sr.EffectiveAttenuatorType == AttenuatorType.Vva ? Pick("压控衰减", "VVA Atten") : Pick("衰减调节", "Atten Step"),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            attLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            attRow.Children.Add(attLbl);
            SummaryCol3.Children.Add(attRow);

            if (sr.EffectiveAttenuatorType == AttenuatorType.Vva && sr.VvaControlVoltageV.HasValue)
            {
                var vRow = new DockPanel { Margin = new Thickness(0, 1, 0, 2) };
                var vVal = new TextBlock
                {
                    Text = sr.VvaOutOfCurveRange
                        ? Pick($"{sr.VvaControlVoltageV.Value:0.##} V (超曲线)", $"{sr.VvaControlVoltageV.Value:0.##} V (clamped)")
                        : $"{sr.VvaControlVoltageV.Value:0.##} V",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Typography.SetNumeralAlignment(vVal, FontNumeralAlignment.Tabular);
                vVal.SetResourceReference(TextBlock.ForegroundProperty, sr.VvaOutOfCurveRange ? "WarningTextBrush" : "AccentTextBrush");
                DockPanel.SetDock(vVal, Dock.Right);
                vRow.Children.Add(vVal);
                var vLbl = new TextBlock { Text = Pick("控制电压 Vctrl", "Control Vctrl"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                vLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                vRow.Children.Add(vLbl);
                SummaryCol3.Children.Add(vRow);
            }
        }

        // Compact quick actions at bottom of vertical column (fixed 2-char toggle prevents wrap/jitter)
        var actRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var bypBtn = new Button
        {
            Content = sr.Bypassed ? Pick("恢复", "Restore") : Pick("旁路", "Bypass"),
            Style = (Style)FindResource("CompactPillButton"),
            MinWidth = IsEnglish ? 54 : 44,
            Padding = new Thickness(7, 0, 7, 0),
            Margin = new Thickness(0, 0, 4, 0),
            ToolTip = sr.Bypassed ? Pick("恢复该级接入链路 (Space)", "Restore this stage into the chain (Space)") : Pick("临时旁路该级直通 (Space)", "Temporarily bypass this stage (Space)")
        };
        bypBtn.Click += SelectedBypass_Click;
        var repBtn = new Button
        {
            Content = Pick("库替换", "Replace"),
            Style = (Style)FindResource("CompactPillButton"),
            Padding = new Thickness(7, 0, 7, 0),
            Margin = new Thickness(0, 0, 4, 0)
        };
        repBtn.Click += ReplaceSelectedFromLib_Click;
        var editBtn = new Button
        {
            Content = Pick("完整编辑…", "Edit…"),
            Style = (Style)FindResource("CompactActivePillButton"),
            Padding = new Thickness(7, 0, 7, 0)
        };
        editBtn.Click += EditSelectedRow_Click;
        actRow.Children.Add(bypBtn);
        actRow.Children.Add(repBtn);
        actRow.Children.Add(editBtn);
        SummaryCol3.Children.Add(actRow);
    }

    private void AddInlineEditRow(
        Panel host,
        string label,
        string initialText,
        bool editable,
        Func<string, bool> commitFunc,
        string? placeholder = null,
        string? readOnlyTooltip = null)
    {
        var border = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 3.5, 0, 3.5)
        };
        border.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
        var dp = new DockPanel();

        if (!editable)
        {
            // R2-P2-05: Render read-only inspector values as clean tabular text instead of read-only TextBoxes
            var roTb = new TextBlock
            {
                Text = string.IsNullOrEmpty(initialText) && placeholder != null ? placeholder : initialText,
                FontSize = 12.0,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(8, 0, 2, 0),
                ToolTip = string.IsNullOrEmpty(readOnlyTooltip) ? Pick("自动计算（只读）", "Auto-calculated (read-only)") : readOnlyTooltip
            };
            Typography.SetNumeralAlignment(roTb, FontNumeralAlignment.Tabular);
            roTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            DockPanel.SetDock(roTb, Dock.Right);
            dp.Children.Add(roTb);
        }
        else
        {
            var tb = new TextBox
            {
                Text = initialText,
                Style = (Style)FindResource("CompactField"),
                Width = 72,
                Height = 22,
                TextAlignment = TextAlignment.Right,
                ToolTip = Pick("回车提交 · Esc 取消", "Enter to commit · Esc to cancel")
            };
            string committed = tb.Text;
            bool committing = false;
            void TryCommit()
            {
                if (committing) return;
                string raw = (tb.Text ?? "").Trim();
                if (raw == committed) { tb.Tag = null; return; }
                string prev = committed;
                committing = true;
                try
                {
                    committed = raw;
                    if (commitFunc(raw))
                    {
                        tb.Tag = null;
                    }
                    else
                    {
                        committed = prev;
                        if (!string.IsNullOrWhiteSpace(raw) && (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedChk) || !double.IsFinite(parsedChk)))
                        {
                            tb.Tag = "Invalid";
                            _app.StatusMessage = Pick($"无效数值「{raw}」，请输入有效数字", $"Invalid value \"{raw}\"; enter a finite number.");
                            _app.Notify();
                        }
                        else
                        {
                            tb.Text = committed;
                            tb.Tag = null;
                        }
                    }
                }
                finally
                {
                    committing = false;
                }
            }
            tb.GotKeyboardFocus += (_, _) => tb.SelectAll();
            tb.LostKeyboardFocus += (_, _) => TryCommit();
            tb.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { TryCommit(); tb.SelectAll(); e.Handled = true; }
                else if (e.Key == Key.Escape) { tb.Text = committed; tb.Tag = null; Keyboard.ClearFocus(); e.Handled = true; }
            };

            if (!string.IsNullOrEmpty(placeholder))
            {
                var boxHost = new Grid { Width = 72, Height = 22, VerticalAlignment = VerticalAlignment.Center };
                tb.Width = double.NaN;
                tb.Height = double.NaN;
                var ph = new TextBlock
                {
                    Text = placeholder,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                    IsHitTestVisible = false,
                    Visibility = string.IsNullOrWhiteSpace(tb.Text) ? Visibility.Visible : Visibility.Collapsed
                };
                ph.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                tb.TextChanged += (_, _) => ph.Visibility = string.IsNullOrWhiteSpace(tb.Text) ? Visibility.Visible : Visibility.Collapsed;
                boxHost.Children.Add(tb);
                boxHost.Children.Add(ph);
                DockPanel.SetDock(boxHost, Dock.Right);
                dp.Children.Add(boxHost);
            }
            else
            {
                DockPanel.SetDock(tb, Dock.Right);
                dp.Children.Add(tb);
            }
        }

        var lblTb = new TextBlock
        {
            Text = label,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        lblTb.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        dp.Children.Add(lblTb);

        border.Child = dp;
        host.Children.Add(border);
    }

    private (ulong PRev, ulong SRev, int StageIdx, string Text)? _bypassDeltaCache;

    private string ComputeBypassDeltaSummary(EvaluationResult eval, int stageIdx)
    {
        if (stageIdx < 0 || stageIdx >= _app.Project.Stages.Count || stageIdx >= eval.Stages.Count)
            return "—";
        var sr = eval.Stages[stageIdx];
        if (sr.Bypassed) return Pick("已旁路", "Bypassed");
        if (_bypassDeltaCache is { } cached && cached.PRev == _app.ProjectRev && cached.SRev == _app.S2pRev && cached.StageIdx == stageIdx)
            return cached.Text;
        try
        {
            // Lightweight probe avoids cloning CustomDiagram, PhaseNoiseProfiles, and unused states on every click
            var src = _app.Project;
            var probe = new ChainProject
            {
                Config = src.Config,
                Stages = src.Stages,
                ActiveState = 0
            };
            OperatingState activeCopy = (src.ActiveState >= 0 && src.ActiveState < src.States.Count)
                ? src.States[src.ActiveState].Clone()
                : OperatingState.Nominal("probe", "Probe");
            activeCopy.StageBypassOverrides[src.Stages[stageIdx].Id] = true;
            probe.States = new List<OperatingState>(1) { activeCopy };
            var alt = CascadeEngine.EvaluateChain(probe, _app.S2pMap);
            double dNf = alt.Summary.TotalNfDb - eval.Summary.TotalNfDb;
            string nfPart = $"NF {dNf:+0.00;-0.00;0.00}";
            bool isTx = eval.Summary.Direction == ChainDirection.Transmit;
            double? curIp3 = isTx ? eval.Summary.TotalOip3Dbm : eval.Summary.TotalIip3Dbm;
            double? altIp3 = isTx ? alt.Summary.TotalOip3Dbm : alt.Summary.TotalIip3Dbm;
            string result = (curIp3.HasValue && altIp3.HasValue)
                ? $"{nfPart} · {(isTx ? "OIP3" : "IIP3")} {altIp3.Value - curIp3.Value:+0.0;-0.0;0.0}"
                : nfPart;
            _bypassDeltaCache = (_app.ProjectRev, _app.S2pRev, stageIdx, result);
            return result;
        }
        catch
        {
            bool isTx = eval.Summary.Direction == ChainDirection.Transmit;
            return $"NF {sr.NfContributionPct:F0}% · {(isTx ? "OIP3" : "IIP3")} {sr.Iip3ContributionPct:F0}%";
        }
    }

    internal static string ResolveStageStatusLabel(StageResult s, bool shortForm = false)
    {
        if (s.Bypassed) return Pick("旁路", "Byp");
        if (s.ArchitectureWarning != null) return shortForm ? Pick("架构", "Arch") : Pick("架构不可行", "Invalid Arch");
        if (s.SfbAllDisabled) return Pick("断路", "Open");
        if (s.LimiterClamped && s.Status != LevelStatus.Overloaded) return shortForm ? Pick("限幅", "Clamp") : Pick("限幅钳位", "Clamped");
        if (s.Status == LevelStatus.Overloaded) return Pick("过载", "Overload");
        if (s.Status == LevelStatus.NearCompression)
        {
            bool isCompression = s.BackoffToP1db.HasValue && s.BackoffToP1db.Value <= CascadeEngine.NearCompressionMarginDb;
            if (!isCompression)
            {
                if (s.SfbOutOfBand) return Pick("带外", "OOB");
                if (s.Kind == StageKind.Filter)
                    return s.EffectiveFilterType == FilterType.BandStop ? Pick("阻带", "Stop") : Pick("带外", "OOB");
            }
            return shortForm ? Pick("临近压缩", "Near P1") : Pick("临近压缩", "Near Comp.");
        }
        return Pick("正常", "OK");
    }

    private void JumpToBottleneckStage(int stageIdx)
    {
        _app.ShowStateCompare = false;
        _app.TableMode = TableViewMode.Bottleneck;
        RefreshTableModeButtons();
        if (stageIdx >= 0 && stageIdx < _app.Project.Stages.Count)
            _app.SelectStage(stageIdx);
    }

    private void OpenSystemSettingsFromSummary()
    {
        var dlg = new SystemSettingsDialog(_app) { Owner = Window.GetWindow(this) };
        dlg.ShowDialog();
    }

    private void AddSectionHeader(Panel host, string title, string brushKey)
    {
        var tb = new TextBlock
        {
            Text = title,
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 6)
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        host.Children.Add(tb);
    }

    private void AddMetricRow(
        Panel host,
        string label,
        string value,
        string valueBrushKey = "TextPrimaryBrush",
        bool bold = false,
        Action? clickAction = null,
        bool isLast = false,
        string? tooltip = null)
    {
        var border = new Border
        {
            BorderThickness = isLast ? new Thickness(0) : new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 5, 0, 5),
            Cursor = clickAction != null ? Cursors.Hand : Cursors.Arrow,
            Background = Brushes.Transparent,
            ToolTip = string.IsNullOrEmpty(tooltip) ? null : tooltip
        };
        if (!isLast) border.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
        if (clickAction != null)
            border.MouseLeftButtonUp += (_, _) => { UiHelpers.CommitFocusedUiEdits(Window.GetWindow(this)); clickAction(); };

        var dp = new DockPanel();
        var valTb = new TextBlock
        {
            Text = value,
            FontSize = 12.0,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        valTb.SetResourceReference(TextBlock.ForegroundProperty, clickAction != null && valueBrushKey == "TextPrimaryBrush" ? "AccentTextBrush" : valueBrushKey);
        Typography.SetNumeralAlignment(valTb, FontNumeralAlignment.Tabular);
        DockPanel.SetDock(valTb, Dock.Right);
        dp.Children.Add(valTb);

        var lblTb = new TextBlock
        {
            Text = label,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        lblTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        dp.Children.Add(lblTb);

        border.Child = dp;
        host.Children.Add(border);
    }

    private static string BuildStageFeatureSummary(StageResult sr, Stage? st)
    {
        if (st == null) return "";
        switch (sr.Kind)
        {
            case StageKind.Mixer when st.Mixer != null:
                string modeShort = st.Mixer.Mode switch
                {
                    MixerMode.HighSideDown => Pick("高本振", "High LO"),
                    MixerMode.LowSideDown => Pick("低本振", "Low LO"),
                    _ => Pick("上变频", "Up-Conv")
                };
                double lo = sr.EffectiveLoFreqMhz ?? st.Mixer.LoFreqMhz;
                return $"{modeShort} · LO {CascadeEngine.FormatFreq(lo)}";
            case StageKind.SwitchFilterBank:
                return sr.SfbAllDisabled ? Pick("无启用通道", "No Active Ch") : $"{sr.ActiveSfbChannelName} {sr.ActiveSfbChannelRange}";
            case StageKind.Filter:
                string fRange = sr.EffectiveFilterType switch
                {
                    FilterType.LowPass => st.FilterPassbandStopMhz.HasValue ? $"fc {CascadeEngine.FormatFreq(st.FilterPassbandStopMhz.Value)}" : "",
                    FilterType.HighPass => st.FilterPassbandStartMhz.HasValue ? $"fc {CascadeEngine.FormatFreq(st.FilterPassbandStartMhz.Value)}" : "",
                    _ => (st.FilterPassbandStartMhz.HasValue && st.FilterPassbandStopMhz.HasValue)
                        ? $"{CascadeEngine.FormatFreq(st.FilterPassbandStartMhz.Value)}~{CascadeEngine.FormatFreq(st.FilterPassbandStopMhz.Value)}"
                        : ""
                };
                return string.IsNullOrEmpty(fRange) ? Pick($"{sr.EffectiveFilterType.ShortLabel()} {st.FilterOrder}阶", $"{sr.EffectiveFilterType.ShortLabel()} {st.FilterOrder}-Ord") : $"{sr.EffectiveFilterType.ShortLabel()} {fRange}";
            case StageKind.Equalizer:
                return Pick($"斜率 {st.EqualizerSlopeDb:+0.#;-0.#;0} dB", $"Slope {st.EqualizerSlopeDb:+0.#;-0.#;0} dB");
            case StageKind.Coupler:
                return st.CouplerIsCoupledPort ? Pick($"耦合端 -{st.CouplerCouplingDb:0.#} dB", $"Coupled -{st.CouplerCouplingDb:0.#} dB") : Pick($"直通端 ({st.CouplerCouplingDb:0.#} dB)", $"Thru ({st.CouplerCouplingDb:0.#} dB)");
            case StageKind.Limiter:
                return st.Op1dbDbm.HasValue ? Pick($"钳位 {st.Op1dbDbm.Value:+0.#;-0.#;0} dBm", $"Clamp {st.Op1dbDbm.Value:+0.#;-0.#;0} dBm") : "";
            default:
                return "";
        }
    }

    private void SelectedStageBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var dep = e.OriginalSource as DependencyObject;
        if (e.ClickCount == 2 && FindVisualAncestor<Button>(dep) == null && FindVisualAncestor<TextBox>(dep) == null)
        {
            OpenStageEditor(_app.SelectedStageIndex);
            e.Handled = true;
        }
    }

    private void SelectedBypass_Click(object sender, RoutedEventArgs e)
    {
        if (_app.SelectedStageIndex >= 0 && _app.SelectedStageIndex < _app.Project.Stages.Count)
            _app.ToggleBypassAt(_app.SelectedStageIndex);
    }

    private void SelectedAttenMinus_Click(object sender, RoutedEventArgs e)
    {
        int idx = _app.SelectedStageIndex;
        if (idx >= 0 && idx < _app.Project.Stages.Count)
            _app.StepAttenuationAt(idx, -_app.Project.Stages[idx].EffectiveAttenStepDb());
    }

    private ulong _lastRibbonRev;

    private void RefreshTopKpiRibbon(EvaluationResult eval, List<SpecCheckItem> specs, ulong combinedRev)
    {
        if (_lastRibbonRev == combinedRev && TopKpiRibbon.Children.Count > 0) return;
        _lastRibbonRev = combinedRev;
        TopKpiRibbon.Children.Clear();

        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;

        var spGain = specs.FirstOrDefault(s => s.Metric == SpecMetric.Gain);
        var spNf = specs.FirstOrDefault(s => s.Metric == SpecMetric.NoiseFigure);
        var spIp3 = isTx ? specs.FirstOrDefault(s => s.Metric == SpecMetric.Oip3) : specs.FirstOrDefault(s => s.Metric == SpecMetric.Iip3);
        var spOp1 = specs.FirstOrDefault(s => s.Metric == SpecMetric.Compression);

        var worstP1 = eval.Stages
            .Where(s => !s.Bypassed && s.BackoffToP1db.HasValue)
            .OrderBy(s => s.BackoffToP1db!.Value)
            .FirstOrDefault();

        bool compact = _compactKpiRibbon;
        TopKpiRibbonHost.Padding = compact ? new Thickness(10, 3, 10, 3) : new Thickness(10, 5, 10, 5);

        void AddCard(string label, string value, string sub, string? badgeText, string badgeBg, string badgeBorder, string badgeFg, Action? onClick, bool isLast = false, string? tooltip = null, string? compactLabel = null)
        {
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(compact ? 6 : 8),
                Padding = compact ? new Thickness(7, 3, 7, 3) : new Thickness(9, 5, 9, 5),
                Margin = isLast ? new Thickness(0) : new Thickness(0, 0, compact ? 5 : 7, 0),
                Cursor = onClick != null ? Cursors.Hand : Cursors.Arrow,
                ToolTip = string.IsNullOrEmpty(tooltip) ? Pick($"{label}：{value}（{sub}）", $"{label}: {value} ({sub})") : tooltip
            };
            card.SetResourceReference(Border.BackgroundProperty, "GlassCardBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
            if (onClick != null) card.MouseLeftButtonUp += (_, _) => { UiHelpers.CommitFocusedUiEdits(Window.GetWindow(this)); onClick(); };

            if (compact)
            {
                // D8: Single-line compact KPI strip on short windows (< 640px)
                var dp = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
                if (!string.IsNullOrEmpty(badgeText))
                {
                    var dot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
                    dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, badgeFg);
                    DockPanel.SetDock(dot, Dock.Right);
                    dp.Children.Add(dot);
                }
                var vtbC = new TextBlock { Text = value, FontSize = 12.0, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
                Typography.SetNumeralAlignment(vtbC, FontNumeralAlignment.Tabular);
                vtbC.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                DockPanel.SetDock(vtbC, Dock.Right);
                dp.Children.Add(vtbC);

                string shortLbl = compactLabel ?? label.Split(' ')[0];
                var ltbC = new TextBlock { Text = shortLbl, FontSize = 12.0, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                ltbC.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                dp.Children.Add(ltbC);
                card.Child = dp;
                TopKpiRibbon.Children.Add(card);
                return;
            }

            var sp = new StackPanel();
            var top = new DockPanel();
            if (!string.IsNullOrEmpty(badgeText))
            {
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 0.5, 5, 0.5),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center
                };
                pill.SetResourceReference(Border.BackgroundProperty, badgeBg);
                pill.SetResourceReference(Border.BorderBrushProperty, badgeBorder);
                var ptb = new TextBlock { Text = badgeText, FontSize = 11, FontWeight = FontWeights.Bold };
                ptb.SetResourceReference(TextBlock.ForegroundProperty, badgeFg);
                pill.Child = ptb;
                DockPanel.SetDock(pill, Dock.Right);
                top.Children.Add(pill);
            }
            var ltb = new TextBlock { Text = label, FontSize = 12.0, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            ltb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            top.Children.Add(ltb);
            sp.Children.Add(top);

            var vtb = new TextBlock
            {
                Text = value, FontSize = 15, FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis
            };
            Typography.SetNumeralAlignment(vtb, FontNumeralAlignment.Tabular);
            vtb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            sp.Children.Add(vtb);

            var stb = new TextBlock
            {
                Text = sub, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis
            };
            stb.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            sp.Children.Add(stb);

            card.Child = sp;
            TopKpiRibbon.Children.Add(card);
        }

        void AddSpecCard(string label, string val, SpecCheckItem? sp, bool isLast = false, string? tooltip = null, string? unspecSub = null)
        {
            if (sp != null)
            {
                string pillTxt = sp.MissingData ? $"? {sp.MarginText}" : (sp.Passed ? $"✓ {sp.MarginText}" : $"✗ {sp.MarginText}");
                string bgKey = sp.MissingData ? "WarningSoftBrush" : (sp.Passed ? "SuccessSoftBrush" : "DangerSoftBrush");
                string bdKey = sp.MissingData ? "WarningBorderBrush" : (sp.Passed ? "SuccessBorderBrush" : "DangerBorderBrush");
                string fgKey = sp.MissingData ? "WarningTextBrush" : (sp.Passed ? "SuccessTextBrush" : "DangerTextBrush");
                AddCard(label, val, Pick($"门限 {sp.RequirementText}", $"Goal {sp.RequirementText}"),
                    pillTxt, bgKey, bdKey, fgKey,
                    OpenSystemSettingsFromSummary, isLast, tooltip);
            }
            else
            {
                // R2-P1-06: Eliminate KPI vs Summary sub-line duplication when no spec limit is configured
                AddCard(label, val, unspecSub ?? "—", null, "GlassCardBrush", "HairlineBrush", "TextMutedBrush", OpenSystemSettingsFromSummary, isLast, tooltip ?? Pick("点击配置系统规格目标", "Click to configure spec targets"));
            }
        }

        double? ribIp3 = isTx ? sum.TotalOip3Dbm : sum.TotalIip3Dbm;
        string ribIp3Str = sum.HasIncompleteOip3Data
            ? (ribIp3.HasValue ? $"{FmtSigned(ribIp3, "dBm")}*" : Pick("未知", "Unknown"))
            : FmtSigned(ribIp3, "dBm");
        string ribOp1Str = sum.HasIncompleteOp1dbData
            ? (sum.TotalOp1dbDbm.HasValue ? $"{FmtSigned(sum.TotalOp1dbDbm, "dBm")}*" : Pick("未知", "Unknown"))
            : FmtSigned(sum.TotalOp1dbDbm, "dBm");

        AddSpecCard(Pick("∑Gain 级联增益", "∑Gain Cascade"), $"{sum.TotalGainDb:+0.00;-0.00;0.00} dB", spGain);
        AddSpecCard(Pick("∑NF 噪声系数", "∑NF Noise Fig"), $"{sum.TotalNfDb:F2} dB", spNf, tooltip: BuildNfBreakdownTooltip(eval));
        AddSpecCard(isTx ? Pick("∑OIP3 线性度", "∑OIP3 Linearity") : Pick("∑IIP3 线性度", "∑IIP3 Linearity"), ribIp3Str, spIp3,
            tooltip: sum.HasIncompleteOip3Data
                ? Pick("链路存在未填写 OIP3 的有源/限幅级，当前线性度仅供局部参考", "Some active/limiter stages lack OIP3; value is partial reference only")
                : (isTx ? Pick("发射链路输出三阶截点 OIP3（可在系统设置中配置 TX OIP3 规格门限）", "TX cascade Output IP3 (configure TX OIP3 spec goal in System Settings)") : null));
        AddSpecCard(Pick("∑OP1dB 压缩点", "∑OP1dB Comp."), ribOp1Str, spOp1,
            tooltip: sum.HasIncompleteOp1dbData ? Pick("链路存在未填写 OP1dB 的有源/限幅级，当前压缩点仅供局部参考", "Some active/limiter stages lack OP1dB; value is partial reference only") : null);

        if (worstP1 != null && worstP1.BackoffToP1db.HasValue)
        {
            double bo = worstP1.BackoffToP1db.Value;
            bool isDanger = bo <= 0.0;
            bool isWarn = !isDanger && bo <= CascadeEngine.NearCompressionMarginDb;
            string bg = isDanger ? "DangerSoftBrush" : isWarn ? "WarningSoftBrush" : "SuccessSoftBrush";
            string bd = isDanger ? "DangerBorderBrush" : isWarn ? "WarningBorderBrush" : "SuccessBorderBrush";
            string fg = isDanger ? "DangerTextBrush" : isWarn ? "WarningTextBrush" : "SuccessTextBrush";
            string tag = isDanger ? Pick("过载", "Over") : isWarn ? Pick("临近", "Near") : Pick("充足", "OK");
            AddCard(Pick("最小 P1 裕量", "Min P1 Margin"), $"{bo:+0.0;-0.0;0.0} dB", Pick($"压缩主导级 S{worstP1.Index} {worstP1.Name}", $"Limiting S{worstP1.Index} {worstP1.Name}"),
                tag, bg, bd, fg, () => JumpToBottleneckStage(worstP1.Index - 1), isLast: true, compactLabel: Pick("P1裕量", "P1 Marg"));
        }
        else if (sum.HasIncompleteOp1dbData)
        {
            AddCard(Pick("最小 P1 裕量", "Min P1 Margin"), Pick("未知", "Unknown"), Pick("部分有源级缺 OP1dB", "Missing OP1dB data"), Pick("缺数据", "No Data"),
                "WarningSoftBrush", "WarningBorderBrush", "WarningTextBrush", null, isLast: true, compactLabel: Pick("P1裕量", "P1 Marg"));
        }
        else
        {
            AddCard(Pick("最小 P1 裕量", "Min P1 Margin"), "—", Pick("全级线性无压缩", "All stages linear"), null, "GlassCardBrush", "HairlineBrush", "TextMutedBrush", null, isLast: true, compactLabel: Pick("P1裕量", "P1 Marg"));
        }
    }

    private void SelectedAttenPlus_Click(object sender, RoutedEventArgs e)
    {
        int idx = _app.SelectedStageIndex;
        if (idx >= 0 && idx < _app.Project.Stages.Count)
            _app.StepAttenuationAt(idx, _app.Project.Stages[idx].EffectiveAttenStepDb());
    }
}
