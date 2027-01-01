using System.Globalization;
using System.Text;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Export;

/// <summary>
/// Shared Print-White HTML, inline SVG Constellation, and Excel worksheet builders for
/// Modulation EVM &amp; Out-of-Band Blocker/Desense sections (single source of truth from EngineeringReportSnapshot).
/// </summary>
internal static class ReportAnalyticsSectionBuilder
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string HtmlEsc(string? s) =>
        (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string XmlEsc(string? s) =>
        (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");

    internal static string FormatModulationName(ModulationPreset preset) => preset switch
    {
        ModulationPreset.QpskSc => "QPSK (SC)",
        ModulationPreset.Qam16Sc => "16-QAM (SC)",
        ModulationPreset.Qam64Ofdm => "64-QAM (OFDM)",
        ModulationPreset.Qam256Ofdm => "256-QAM (OFDM)",
        ModulationPreset.Qam1024Ofdm => "1024-QAM (OFDM)",
        ModulationPreset.Qam4096Ofdm => "4096-QAM (OFDM)",
        _ => Pick("自定义波形", "Custom Waveform")
    };

    internal static string FormatPowerSharePct(double sharePct, double evmPct = double.PositiveInfinity)
    {
        if (!double.IsFinite(sharePct) || sharePct <= 1e-4 || (double.IsFinite(evmPct) && evmPct < 0.005)) return "0%";
        if (sharePct < 0.1) return "<0.1%";
        if (sharePct >= 99.95 && sharePct < 99.9999) return ">99.9%";
        if (sharePct >= 99.9999) return "100%";
        return string.Format(Inv, "{0:F1}%", sharePct);
    }

    internal static string BuildConstellationSvg(ConstellationResult con)
    {
        const double size = 280.0;
        const double pad = 26.0;
        double plot = size - pad * 2.0;
        double ext = Math.Max(con.PlotExtent, 1.2);
        double MapX(double v) => pad + (v + ext) / (2.0 * ext) * plot;
        double MapY(double v) => pad + (ext - v) / (2.0 * ext) * plot;

        var sb = new StringBuilder(16384);
        sb.AppendFormat(Inv,
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{0:0}\" height=\"{1:0}\" viewBox=\"0 0 {0:0} {1:0}\" style=\"background:#ffffff;border:1px solid #e2e8f0;border-radius:8px;\">\n",
            size, size + 24);

        // Plot frame & zero axes
        sb.AppendFormat(Inv, "<rect x=\"{0:0.#}\" y=\"{0:0.#}\" width=\"{1:0.#}\" height=\"{1:0.#}\" fill=\"#f8fafc\" stroke=\"#cbd5e1\" stroke-width=\"1\"/>\n", pad, plot);
        double mid = pad + plot * 0.5;
        sb.AppendFormat(Inv, "<line x1=\"{0:0.#}\" y1=\"{1:0.#}\" x2=\"{2:0.#}\" y2=\"{1:0.#}\" stroke=\"#94a3b8\" stroke-width=\"1\"/>\n", pad, mid, pad + plot);
        sb.AppendFormat(Inv, "<line x1=\"{0:0.#}\" y1=\"{1:0.#}\" x2=\"{0:0.#}\" y2=\"{2:0.#}\" stroke=\"#94a3b8\" stroke-width=\"1\"/>\n", mid, pad, pad + plot);
        sb.AppendFormat(Inv, "<text x=\"{0:0.#}\" y=\"{1:0.#}\" font-size=\"10\" fill=\"#475569\" text-anchor=\"end\">I</text>\n", pad + plot - 4, mid - 4);
        sb.AppendFormat(Inv, "<text x=\"{0:0.#}\" y=\"{1:0.#}\" font-size=\"10\" fill=\"#475569\">Q</text>\n", mid + 5, pad + 11);

        // Decision grid for QPSK / 16-QAM / 64-QAM
        if (con.GridSide is >= 2 and <= 8)
        {
            double step = con.SymbolStep;
            double half = (con.GridSide - 1) * 0.5;
            for (int k = 0; k < con.GridSide - 1; k++)
            {
                double bnd = (-half + k + 0.5) * step;
                if (Math.Abs(bnd) < 1e-6) continue;
                double gx = MapX(bnd), gy = MapY(bnd);
                sb.AppendFormat(Inv, "<line x1=\"{0:0.#}\" y1=\"{1:0.#}\" x2=\"{0:0.#}\" y2=\"{2:0.#}\" stroke=\"#cbd5e1\" stroke-width=\"0.6\" stroke-dasharray=\"2,2\"/>\n", gx, pad, pad + plot);
                sb.AppendFormat(Inv, "<line x1=\"{0:0.#}\" y1=\"{1:0.#}\" x2=\"{2:0.#}\" y2=\"{1:0.#}\" stroke=\"#cbd5e1\" stroke-width=\"0.6\" stroke-dasharray=\"2,2\"/>\n", pad, gy, pad + plot);
            }
        }

        // Received samples (cap to 1200 points in SVG so report stays lightweight and snappy)
        int totalPts = con.Samples.Count;
        int stride = Math.Max(1, totalPts / 1200);
        double dotR = con.Order >= 1024 ? 1.05 : con.Order >= 256 ? 1.35 : 1.75;
        for (int i = 0; i < totalPts; i += stride)
        {
            var pt = con.Samples[i];
            if (Math.Abs(pt.RxI) > ext || Math.Abs(pt.RxQ) > ext) continue;
            string col = pt.SymbolError ? "#dc2626" : "#0284c7";
            string op = pt.SymbolError ? "0.85" : "0.52";
            sb.AppendFormat(Inv, "<circle cx=\"{0:0.#}\" cy=\"{1:0.#}\" r=\"{2:0.##}\" fill=\"{3}\" fill-opacity=\"{4}\"/>\n",
                MapX(pt.RxI), MapY(pt.RxQ), dotR, col, op);
        }

        // Ideal crosses for <= 256-QAM
        if (con.Order <= 256)
        {
            double arm = con.Order <= 16 ? 3.2 : con.Order <= 64 ? 2.4 : 1.6;
            foreach (var (ii, iq) in con.IdealSymbols)
            {
                double x = MapX(ii), y = MapY(iq);
                sb.AppendFormat(Inv, "<path d=\"M{0:0.#} {1:0.#}H{2:0.#}M{3:0.#} {4:0.#}V{5:0.#}\" stroke=\"#d97706\" stroke-width=\"0.9\"/>\n",
                    x - arm, y, x + arm, x, y - arm, y + arm);
            }
        }

        string footer = string.Format(Inv, "{0} · EVM {1:F2}% ({2:F1} dB) · MER {3:F1} dB",
            con.OrderLabel, con.AnalyticalEvmPct, con.AnalyticalEvmDb, con.MerDb);
        sb.AppendFormat(Inv, "<text x=\"{0:0.#}\" y=\"{1:0.#}\" font-size=\"10\" font-weight=\"600\" fill=\"#334155\" text-anchor=\"middle\">{2}</text>\n",
            size * 0.5, size + 13, XmlEsc(footer));
        sb.Append("</svg>");
        return sb.ToString();
    }

    internal static string BuildHtmlEvmAndBlockerSections(EngineeringReportSnapshot snap, Func<string, string> nextSec)
    {
        var sb = new StringBuilder();
        if (snap.EvmResult != null)
        {
            var evm = snap.EvmResult;
            string statusTxt = evm.ValidityStatus != EvmValidityStatus.Valid
                ? Pick("需核查", "Check Required")
                : evm.Passed ? Pick("达标", "PASS") : Pick("超标", "FAIL");
            string statusCls = evm.ValidityStatus != EvmValidityStatus.Valid ? "warn" : evm.Passed ? "ok" : "fail";
            string modName = FormatModulationName(evm.Config.Preset);

            sb.Append(nextSec(Pick(
                $"调制链路 EVM 恶化预算与矢量星座图（{modName} · {statusTxt}）",
                $"Modulation Link EVM Budget & Vector Constellation ({modName} · {statusTxt})")));

            var rows = new StringBuilder();
            foreach (var b in evm.Breakdown.OrderByDescending(x => x.PowerSharePct))
            {
                rows.AppendFormat(Inv,
                    "<tr><td><b>{0}</b></td><td>{1:F2}%</td><td>{2:F1} dB</td><td>{3}</td><td>{4}</td></tr>\n",
                    HtmlEsc(b.Label), b.EvmPct, b.EvmDb, FormatPowerSharePct(b.PowerSharePct, b.EvmPct), HtmlEsc(b.Detail));
            }

            string conHtml = snap.Constellation != null
                ? $"<div style=\"flex:0 0 286px;text-align:center;\">{BuildConstellationSvg(snap.Constellation)}</div>"
                : "";
            string serText = snap.Constellation != null
                ? (snap.Constellation.ErrorCount > 0
                    ? string.Format(Inv, "{0:F2}% ({1}/{2})", snap.Constellation.EstimatedSer * 100.0, snap.Constellation.ErrorCount, snap.Constellation.Samples.Count)
                    : string.Format(Inv, "{0} ({1:0.##e+0})", Pick("0 错判 · 解析 SER", "0 err · Analyt. SER"), snap.Constellation.AnalyticalSer))
                : "—";

            sb.Append("<div style=\"display:flex;gap:16px;align-items:flex-start;flex-wrap:wrap;\">");
            sb.Append("<div style=\"flex:1;min-width:420px;\">");
            sb.Append(Pick(
                $"<p class=\"note\">调制方式：<b>{HtmlEsc(modName)}</b>（PAPR {evm.Config.PaprDb.ToString("F1", Inv)} dB · 门限 ≤ {evm.Config.TargetEvmPct.ToString("F2", Inv)}%）｜ 链路总 EVM：<b>{evm.TotalEvmPct.ToString("F2", Inv)}%</b>（{evm.TotalEvmDb.ToString("F1", Inv)} dB）｜ 链路净恶化 ΔEVM：<b>{evm.LinkNetAddedEvmPct.ToString("F2", Inv)}%</b> ｜ 最高可支持：<b>{HtmlEsc(evm.HighestModulation)}</b> ｜ 主导源：<b>{HtmlEsc(evm.DominantSourceLabel)}</b> ｜ 估算 SER：{HtmlEsc(serText)} <span class=\"badge {statusCls}\">{statusTxt}</span></p>",
                $"<p class=\"note\">Modulation: <b>{HtmlEsc(modName)}</b> (PAPR {evm.Config.PaprDb.ToString("F1", Inv)} dB · Target ≤ {evm.Config.TargetEvmPct.ToString("F2", Inv)}%) | Total EVM: <b>{evm.TotalEvmPct.ToString("F2", Inv)}%</b> ({evm.TotalEvmDb.ToString("F1", Inv)} dB) | Net Link ΔEVM: <b>{evm.LinkNetAddedEvmPct.ToString("F2", Inv)}%</b> | Max Mod: <b>{HtmlEsc(evm.HighestModulation)}</b> | Dominant: <b>{HtmlEsc(evm.DominantSourceLabel)}</b> | Est. SER: {HtmlEsc(serText)} <span class=\"badge {statusCls}\">{statusTxt}</span></p>"));
            sb.Append(Pick(
                $"<table><thead><tr><th>误差来源</th><th>EVM (%)</th><th>EVM (dB)</th><th>功率占比</th><th>物理解析说明</th></tr></thead><tbody>{rows}</tbody></table>",
                $"<table><thead><tr><th>Error Source</th><th>EVM (%)</th><th>EVM (dB)</th><th>Power %</th><th>Physical Breakdown</th></tr></thead><tbody>{rows}</tbody></table>"));
            sb.Append("</div>");
            sb.Append(conHtml);
            sb.Append("</div>");
        }

        if (snap.BlockerResult != null && snap.BlockerResult.Traces.Count > 0)
        {
            var blk = snap.BlockerResult;
            sb.Append(nextSec(Pick(
                $"带外强干扰阻塞与压敏分析（总压敏 +{blk.TotalDesenseDb.ToString("F2", Inv)} dB · 主导机制：{blk.DominantMechanism}）",
                $"Out-of-Band Blocker & Desense Analysis (Total Desense +{blk.TotalDesenseDb.ToString("F2", Inv)} dB · Dominant: {blk.DominantMechanism})")));

            var trRows = new StringBuilder();
            foreach (var tr in blk.Traces)
            {
                string b1Str = tr.MinMarginToB1Db.HasValue ? string.Format(Inv, "{0:+0.0;-0.0;0.0} dB (S{1})", tr.MinMarginToB1Db.Value, tr.WorstMarginStageIdx) : "—";
                trRows.AppendFormat(Inv,
                    "<tr><td><b>{0}</b></td><td>{1:0.###} MHz</td><td>{2:+0.0;-0.0;0.0} dBm</td><td>{3:F1} dB</td><td>{4:+0.0;-0.0;0.0} dBm</td><td>{5}</td><td>{6:F2} dB</td></tr>\n",
                    HtmlEsc(tr.Source.Name), tr.Source.FreqMhz, tr.Source.PowerDbm, tr.TotalPreselectorRejDb,
                    tr.PeakOutputDbm, HtmlEsc(b1Str), tr.MaxSmallSignalCompressionDb);
            }
            sb.Append(Pick(
                $"<p class=\"note\">标称灵敏度 {blk.NominalSensitivityDbm.ToString("F1", Inv)} dBm → 阻塞后等效灵敏度 <b>{blk.EffectiveSensitivityDbm.ToString("F1", Inv)} dBm</b>（压缩压敏 +{blk.BlockingDesenseDb.ToString("F2", Inv)} dB · 倒易混频 +{blk.ReciprocalDesenseDb.ToString("F2", Inv)} dB · 双音 IM3 +{blk.Im3DesenseDb.ToString("F2", Inv)} dB · 带内直通 +{blk.DirectInBandDesenseDb.ToString("F2", Inv)} dB）</p>",
                $"<p class=\"note\">Nominal Sensitivity {blk.NominalSensitivityDbm.ToString("F1", Inv)} dBm → Effective Sensitivity <b>{blk.EffectiveSensitivityDbm.ToString("F1", Inv)} dBm</b> (Blocking +{blk.BlockingDesenseDb.ToString("F2", Inv)} dB · Reciprocal +{blk.ReciprocalDesenseDb.ToString("F2", Inv)} dB · IM3 +{blk.Im3DesenseDb.ToString("F2", Inv)} dB · Direct In-Band +{blk.DirectInBandDesenseDb.ToString("F2", Inv)} dB)</p>"));
            sb.Append(Pick(
                $"<table><thead><tr><th>干扰源</th><th>干扰频率</th><th>输入功率</th><th>预选总抑制</th><th>链内峰值输出</th><th>最小 B1dB 裕量</th><th>最大压缩量</th></tr></thead><tbody>{trRows}</tbody></table>",
                $"<table><thead><tr><th>Blocker</th><th>Frequency</th><th>Input Power</th><th>Preselector Rej.</th><th>Peak Level</th><th>Min B1dB Margin</th><th>Max Comp.</th></tr></thead><tbody>{trRows}</tbody></table>"));
        }

        if (snap.ComplianceMatrix != null && (snap.ComplianceMatrix.WorstByMetric.Count > 0 || snap.ComplianceMatrix.FailCount > 0))
        {
            var cm = snap.ComplianceMatrix;
            string cmBadge = cm.OverallPassed ? "ok" : "fail";
            string cmStatus = cm.OverallPassed ? Pick("全角点通过", "ALL PASS") : Pick("存在未达标角点", "FAILURES");
            sb.Append(nextSec(Pick(
                $"全频段 × 全温度 × 全工况 自动指标验证矩阵（通过率 {cm.PassRatePct:F0}% · {cm.TotalCorners} 角点）",
                $"Multi-Corner Automated Compliance Matrix ({cm.PassRatePct:F0}% Pass · {cm.TotalCorners} Corners)")));
            sb.Append(Pick(
                $"<p class=\"note\">扫描范围：{cm.FreqPointsMhz.Count} 频点 × {cm.TempCornersC.Count} 温度角（{string.Join("/", cm.TempCornersC.Select(t => $"{t:0}°C"))}）× {cm.States.Count} 工况 ｜ 通过 {cm.PassCount} · 紧裕量 {cm.TightCount} · 未达标 {cm.FailCount} ｜ 数据成熟度 {snap.MaturityPct:F0}% <span class=\"badge {cmBadge}\">{cmStatus}</span></p>",
                $"<p class=\"note\">Envelope: {cm.FreqPointsMhz.Count} freqs × {cm.TempCornersC.Count} temps ({string.Join("/", cm.TempCornersC.Select(t => $"{t:0}°C"))}) × {cm.States.Count} states | Pass {cm.PassCount} · Tight {cm.TightCount} · Fail {cm.FailCount} | Data Maturity {snap.MaturityPct:F0}% <span class=\"badge {cmBadge}\">{cmStatus}</span></p>"));
            if (cm.WorstByMetric.Count > 0)
            {
                var cmRows = new StringBuilder();
                foreach (var w in cm.WorstByMetric)
                {
                    string bCls = w.Passed ? "ok" : "fail";
                    string bTxt = w.Passed ? Pick("通过", "PASS") : Pick("未达标", "FAIL");
                    cmRows.AppendFormat(Inv,
                        "<tr><td><b>{0}</b></td><td>{1}</td><td>{2}</td><td>{3:+0.00;-0.00;0.00} dB</td><td>{4} · {5:0}°C · {6:0.###} MHz</td><td><span class=\"badge {7}\">{8}</span></td></tr>\n",
                        HtmlEsc(w.MetricName), HtmlEsc(w.RequirementText), HtmlEsc(w.ActualText), w.WorstMarginDb,
                        HtmlEsc(w.StateName), w.TempC, w.FreqMhz, bCls, bTxt);
                }
                sb.Append(Pick(
                    $"<table><thead><tr><th>指标</th><th>规格要求</th><th>最差实测</th><th>最差裕量</th><th>最差角点定位</th><th>判定</th></tr></thead><tbody>{cmRows}</tbody></table>",
                    $"<table><thead><tr><th>Metric</th><th>Spec</th><th>Worst Value</th><th>Worst Margin</th><th>Worst Corner</th><th>Status</th></tr></thead><tbody>{cmRows}</tbody></table>"));
            }
        }

        if (snap.BaselineDelta != null)
        {
            var bd = snap.BaselineDelta;
            string ipDelta = snap.Direction == ChainDirection.Transmit
                ? (bd.DeltaOip3Db.HasValue ? $" · ΔOIP3 {bd.DeltaOip3Db.Value:+0.00;-0.00;0.00} dB" : "")
                : (bd.DeltaIip3Db.HasValue ? $" · ΔIIP3 {bd.DeltaIip3Db.Value:+0.00;-0.00;0.00} dB" : "");
            string evmDelta = bd.DeltaEvmPct.HasValue ? $" · ΔEVM {bd.DeltaEvmPct.Value:+0.00;-0.00;0.00}%" : "";
            sb.Append(Pick(
                $"<p class=\"note\"><b>基线对比（{HtmlEsc(bd.BaselineName)}）</b>：ΔGain {bd.DeltaGainDb:+0.00;-0.00;0.00} dB · ΔNF {bd.DeltaNfDb:+0.00;-0.00;0.00} dB{ipDelta}{evmDelta} · ΔDC {bd.DeltaDcPowerW:+0.00;-0.00;0.00} W</p>",
                $"<p class=\"note\"><b>Baseline Diff ({HtmlEsc(bd.BaselineName)})</b>: ΔGain {bd.DeltaGainDb:+0.00;-0.00;0.00} dB · ΔNF {bd.DeltaNfDb:+0.00;-0.00;0.00} dB{ipDelta}{evmDelta} · ΔDC {bd.DeltaDcPowerW:+0.00;-0.00;0.00} W</p>"));
        }

        if (snap.TradeStudy != null && snap.TradeStudy.Rows.Count >= 2)
        {
            sb.Append(nextSec(Pick("多架构方案横向对比（Trade Study）", "Multi-Architecture Variant Trade Study")));
            sb.Append($"<p class=\"note\">{HtmlEsc(snap.TradeStudy.SummaryNote)}</p>");
            sb.Append(TradeStudyEngine.BuildTradeStudyHtmlTable(snap.TradeStudy));
        }

        return sb.ToString();
    }

    internal static string BuildExcelAnalyticsSheet(
        ChainProject project,
        EngineeringReportSnapshot snap,
        Func<int, int, string, int, string> strCell,
        Func<int, int, double?, int, string> numCell,
        int sTitle, int sHeader, int sNum2, int sNumSign2, int sPass, int sFail, int sLabel)
    {
        var sb = new StringBuilder(4096);
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><cols><col min="1" max="1" width="24" customWidth="1"/><col min="2" max="2" width="16" customWidth="1"/><col min="3" max="3" width="16" customWidth="1"/><col min="4" max="4" width="16" customWidth="1"/><col min="5" max="5" width="42" customWidth="1"/></cols><sheetData>""");
        int row = 1;
        sb.Append($"<row r=\"{row}\" ht=\"26\" customHeight=\"1\">{strCell(1, row, Pick($"{project.Config.Name} — 调制 EVM 与带外阻塞分析", $"{project.Config.Name} — Modulation EVM & Blocker Analysis"), sTitle)}</row>");
        row += 2;

        if (snap.EvmResult != null)
        {
            var evm = snap.EvmResult;
            sb.Append($"<row r=\"{row}\">{strCell(1, row, Pick("调制方式", "Modulation"), sLabel)}{strCell(2, row, FormatModulationName(evm.Config.Preset), 0)}{strCell(3, row, Pick("链路总 EVM (%)", "Total EVM (%)"), sLabel)}{numCell(4, row, evm.TotalEvmPct, sNum2)}{strCell(5, row, evm.Passed && evm.ValidityStatus == EvmValidityStatus.Valid ? Pick("达标", "PASS") : Pick("未达标 / 需核查", "FAIL / CHECK"), evm.Passed && evm.ValidityStatus == EvmValidityStatus.Valid ? sPass : sFail)}</row>");
            row++;
            sb.Append($"<row r=\"{row}\">{strCell(1, row, Pick("链路总 EVM (dB)", "Total EVM (dB)"), sLabel)}{numCell(2, row, evm.TotalEvmDb, sNum2)}{strCell(3, row, Pick("最高可支持调制", "Max Supported"), sLabel)}{strCell(4, row, evm.HighestModulation, 0)}{strCell(5, row, Pick($"主导源：{evm.DominantSourceLabel}", $"Dominant: {evm.DominantSourceLabel}"), 0)}</row>");
            row += 2;

            sb.Append($"<row r=\"{row}\" ht=\"22\" customHeight=\"1\">{strCell(1, row, Pick("误差来源", "Error Source"), sHeader)}{strCell(2, row, "EVM (%)", sHeader)}{strCell(3, row, "EVM (dB)", sHeader)}{strCell(4, row, Pick("功率占比", "Power Share"), sHeader)}{strCell(5, row, Pick("说明", "Details"), sHeader)}</row>");
            row++;
            foreach (var b in evm.Breakdown.OrderByDescending(x => x.PowerSharePct))
            {
                sb.Append($"<row r=\"{row}\">{strCell(1, row, b.Label, 0)}{numCell(2, row, b.EvmPct, sNum2)}{numCell(3, row, b.EvmDb, sNum2)}{strCell(4, row, FormatPowerSharePct(b.PowerSharePct, b.EvmPct), 0)}{strCell(5, row, b.Detail, 0)}</row>");
                row++;
            }
            row++;
        }

        if (snap.BlockerResult != null && snap.BlockerResult.Traces.Count > 0)
        {
            var blk = snap.BlockerResult;
            sb.Append($"<row r=\"{row}\">{strCell(1, row, Pick("阻塞总压敏 (dB)", "Total Desense (dB)"), sLabel)}{numCell(2, row, blk.TotalDesenseDb, sNum2)}{strCell(3, row, Pick("等效灵敏度 (dBm)", "Eff. Sens. (dBm)"), sLabel)}{numCell(4, row, blk.EffectiveSensitivityDbm, sNumSign2)}{strCell(5, row, Pick($"主导机制：{blk.DominantMechanism}", $"Dominant: {blk.DominantMechanism}"), 0)}</row>");
            row += 2;

            sb.Append($"<row r=\"{row}\" ht=\"22\" customHeight=\"1\">{strCell(1, row, Pick("干扰源", "Blocker"), sHeader)}{strCell(2, row, Pick("频率 (MHz)", "Freq (MHz)"), sHeader)}{strCell(3, row, Pick("输入功率 (dBm)", "Pin (dBm)"), sHeader)}{strCell(4, row, Pick("预选抑制 (dB)", "Rej. (dB)"), sHeader)}{strCell(5, row, Pick("最小 B1dB 裕量 / 压缩", "Min B1dB Margin / Comp."), sHeader)}</row>");
            row++;
            foreach (var tr in blk.Traces)
            {
                string marginNote = tr.MinMarginToB1Db.HasValue
                    ? string.Format(Inv, "{0:+0.0;-0.0;0.0} dB @ S{1} (Comp {2:F2} dB)", tr.MinMarginToB1Db.Value, tr.WorstMarginStageIdx, tr.MaxSmallSignalCompressionDb)
                    : string.Format(Inv, "Comp {0:F2} dB", tr.MaxSmallSignalCompressionDb);
                sb.Append($"<row r=\"{row}\">{strCell(1, row, tr.Source.Name, 0)}{numCell(2, row, tr.Source.FreqMhz, sNum2)}{numCell(3, row, tr.Source.PowerDbm, sNumSign2)}{numCell(4, row, tr.TotalPreselectorRejDb, sNum2)}{strCell(5, row, marginNote, 0)}</row>");
                row++;
            }
        }

        if (snap.ComplianceMatrix != null && (snap.ComplianceMatrix.WorstByMetric.Count > 0 || snap.ComplianceMatrix.FailCount > 0))
        {
            row++;
            var cm = snap.ComplianceMatrix;
            sb.Append($"<row r=\"{row}\">{strCell(1, row, Pick("全角点验证通过率 (%)", "Multi-Corner Pass (%)"), sLabel)}{numCell(2, row, cm.PassRatePct, sNum2)}{strCell(3, row, Pick("总角点数", "Total Corners"), sLabel)}{numCell(4, row, cm.TotalCorners, sNum2)}{strCell(5, row, cm.OverallPassed ? Pick("全部通过", "ALL PASS") : Pick($"未达标 {cm.FailCount} 角点", $"{cm.FailCount} FAIL"), cm.OverallPassed ? sPass : sFail)}</row>");
            row += 2;
            if (cm.WorstByMetric.Count > 0)
            {
                sb.Append($"<row r=\"{row}\" ht=\"22\" customHeight=\"1\">{strCell(1, row, Pick("指标", "Metric"), sHeader)}{strCell(2, row, Pick("规格要求", "Spec"), sHeader)}{strCell(3, row, Pick("最差实测", "Worst Value"), sHeader)}{strCell(4, row, Pick("最差裕量 (dB)", "Margin (dB)"), sHeader)}{strCell(5, row, Pick("最差角点", "Worst Corner"), sHeader)}</row>");
                row++;
                foreach (var w in cm.WorstByMetric)
                {
                    string corner = string.Format(Inv, "{0} @ {1:0}C / {2:0.###} MHz", w.StateName, w.TempC, w.FreqMhz);
                    sb.Append($"<row r=\"{row}\">{strCell(1, row, w.MetricName, 0)}{strCell(2, row, w.RequirementText, 0)}{strCell(3, row, w.ActualText, 0)}{numCell(4, row, w.WorstMarginDb, sNumSign2)}{strCell(5, row, corner, w.Passed ? sPass : sFail)}</row>");
                    row++;
                }
            }
        }

        if (snap.BaselineDelta != null)
        {
            row++;
            var bd = snap.BaselineDelta;
            sb.Append($"<row r=\"{row}\">{strCell(1, row, Pick($"基线对比 ({bd.BaselineName})", $"Baseline Diff ({bd.BaselineName})"), sLabel)}{strCell(2, row, Pick("ΔGain (dB)", "Delta Gain (dB)"), sLabel)}{numCell(3, row, bd.DeltaGainDb, sNumSign2)}{strCell(4, row, Pick("ΔNF (dB)", "Delta NF (dB)"), sLabel)}{numCell(5, row, bd.DeltaNfDb, sNumSign2)}</row>");
            row++;
        }

        if (snap.TradeStudy != null && snap.TradeStudy.Rows.Count >= 2)
        {
            row++;
            var ts = snap.TradeStudy;
            sb.Append($"<row r=\"{row}\">{strCell(1, row, Pick("多架构方案横向比选", "Multi-Architecture Trade Study"), sLabel)}{strCell(2, row, ts.SummaryNote, 0)}</row>");
            row += 2;
            sb.Append($"<row r=\"{row}\" ht=\"22\" customHeight=\"1\">{strCell(1, row, Pick("方案名称", "Variant"), sHeader)}{strCell(2, row, Pick("增益 / NF (dB)", "Gain / NF (dB)"), sHeader)}{strCell(3, row, Pick("IP3 / OP1dB (dBm)", "IP3 / OP1dB (dBm)"), sHeader)}{strCell(4, row, Pick("通过率 / 评分", "Pass % / Score"), sHeader)}{strCell(5, row, Pick("直流功耗 / BOM / 成熟度", "DC / BOM / Maturity"), sHeader)}</row>");
            row++;
            foreach (var r in ts.Rows)
            {
                string star = r.VariantId == ts.RecommendedVariantId ? " *" : "";
                string ipStr = r.Direction == ChainDirection.Transmit
                    ? (r.TotalOip3Dbm.HasValue ? r.TotalOip3Dbm.Value.ToString("+0.0;-0.0;0.0", Inv) : "-")
                    : (r.TotalIip3Dbm.HasValue ? r.TotalIip3Dbm.Value.ToString("+0.0;-0.0;0.0", Inv) : "-");
                string op1Str = r.TotalOp1dbDbm.HasValue ? r.TotalOp1dbDbm.Value.ToString("+0.0;-0.0;0.0", Inv) : "-";
                string gNf = string.Format(Inv, "{0:+0.00;-0.00;0.00} / {1:F2}", r.TotalGainDb, r.TotalNfDb);
                string passScore = string.Format(Inv, "{0:F0}% / {1:F1}", r.CompliancePassRatePct, r.CompositeScore);
                string swapStr = string.Format(Inv, "{0:F2} W / {1:F1} / {2:F0}%", r.TotalDcPowerW, r.TotalBomCost, r.MaturityPct);
                sb.Append($"<row r=\"{row}\">{strCell(1, row, r.Name + star, r.VariantId == ts.RecommendedVariantId ? sPass : 0)}{strCell(2, row, gNf, 0)}{strCell(3, row, $"{ipStr} / {op1Str}", 0)}{strCell(4, row, passScore, 0)}{strCell(5, row, swapStr, 0)}</row>");
                row++;
            }
        }

        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }
}
