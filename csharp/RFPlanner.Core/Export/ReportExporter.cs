using System.Globalization;
using System.Text;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Export;

public static class ReportExporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string HtmlEsc(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length + 8);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    sb.Append(c).Append(s[++i]);
                }
                continue;
            }
            if (char.IsLowSurrogate(c)) continue;
            if (c < 0x20 && c is not ('\t' or '\r' or '\n')) continue;
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\'': sb.Append("&#39;"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    private static string FmtOpt(double? v, string fmt = "+0.00;-0.00;0.00") =>
        v.HasValue && double.IsFinite(v.Value) ? v.Value.ToString(fmt, Inv) : "—";

    private static string FmtOptUnit(double? v, string unit, string fmt = "+0.00;-0.00;0.00") =>
        v.HasValue && double.IsFinite(v.Value) ? $"{v.Value.ToString(fmt, Inv)} {unit}" : "—";

    private static string FmtFreq(double mhz) =>
        mhz >= 1000.0 ? string.Format(Inv, "{0:0.####} GHz", mhz / 1000.0)
        : mhz < 1.0 ? string.Format(Inv, "{0:0.######} MHz", mhz)
        : string.Format(Inv, "{0:0.####} MHz", mhz);

    /// <summary>Shared BOM aggregation used by HTML, Word (.docx), and Excel (.xlsx) exporters.</summary>
    public sealed record BomGroupRow(
        string Vendor,
        string PartNumber,
        StageKind Kind,
        string RepresentativeName,
        string StageRefs,
        int Qty,
        string SpecSummary,
        double UnitDcPowerW,
        double TotalDcPowerW,
        double UnitCost,
        double TotalCost);

    public static List<BomGroupRow> BuildBomGroups(ChainProject project, EvaluationResult eval)
    {
        var map = new Dictionary<(string VendorNorm, string PartNorm, StageKind Kind, double DcKey, double CostKey), (string DisplayVendor, string DisplayPart, List<(int Idx, Stage Stage, StageResult Res)> Items)>();
        for (int i = 0; i < project.Stages.Count; i++)
        {
            var st = project.Stages[i];
            var res = i < eval.Stages.Count ? eval.Stages[i] : null;
            if (res == null) continue;
            string vendor = string.IsNullOrWhiteSpace(st.Vendor) ? Pick("未标注", "Unspecified") : st.Vendor.Trim();
            string part = string.IsNullOrWhiteSpace(st.PartNumber) ? st.Name.Trim() : st.PartNumber.Trim();
            static double SanPos(double v) => double.IsFinite(v) ? Math.Max(v, 0.0) : 0.0;
            double dcKey = Math.Round(SanPos(st.DcVoltageV) * SanPos(st.DcCurrentMa) * 1e-3, 6);
            double costKey = Math.Round(SanPos(st.UnitCost), 6);
            var key = (vendor.ToUpperInvariant(), part.ToUpperInvariant(), st.Kind, dcKey, costKey);
            if (!map.TryGetValue(key, out var entry))
            {
                entry = (vendor, part, new List<(int Idx, Stage Stage, StageResult Res)>());
                map[key] = entry;
            }
            entry.Items.Add((i + 1, st, res));
        }

        var rows = new List<BomGroupRow>();
        foreach (var (key, entry) in map.OrderBy(k => k.Value.DisplayVendor, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(k => k.Value.DisplayPart, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(k => k.Key.DcKey)
                     .ThenBy(k => k.Key.CostKey))
        {
            var items = entry.Items;
            var first = items[0].Stage;
            string refs = string.Join(", ", items.Select(x => $"S{x.Idx}"));
            double totalRatedDc = items.Sum(x => (double.IsFinite(x.Stage.DcVoltageV) ? Math.Max(x.Stage.DcVoltageV, 0.0) : 0.0) * (double.IsFinite(x.Stage.DcCurrentMa) ? Math.Max(x.Stage.DcCurrentMa, 0.0) : 0.0) * 1e-3);
            double unitDc = totalRatedDc / items.Count;
            double totalDc = items.Sum(x => x.Res.DcPowerW);
            double totalCost = items.Sum(x => x.Res.UnitCost);
            double unitCost = totalCost / items.Count;
            double bomGain = first.Kind == StageKind.Coupler
                ? first.EffectiveCouplerBaseGainDb()
                : (first.Kind.IsPassive() ? Math.Min(first.GainDb, 0.0) : first.GainDb);
            double bomNf = first.Kind.IsPassive()
                ? Math.Max(-bomGain, 0.0)
                : Math.Max(first.NfDb, 0.0) + (first.Mixer?.NfMode == MixerNfMode.DsbToSsb ? 10.0 * Math.Log10(2.0) : 0.0);
            string spec = FormattableString.Invariant($"G {bomGain:+0.0;-0.0;0.0} dB / NF {bomNf:F1} dB") +
                          (first.Oip3Dbm.HasValue ? FormattableString.Invariant($" / OIP3 {first.Oip3Dbm.Value:F0} dBm") : "") +
                          (first.Op1dbDbm.HasValue ? FormattableString.Invariant($" / OP1dB {first.Op1dbDbm.Value:F0} dBm") : "");
            rows.Add(new BomGroupRow(
                entry.DisplayVendor, entry.DisplayPart, key.Kind, first.Name, refs,
                items.Count, spec, unitDc, totalDc, unitCost, totalCost));
        }
        return rows;
    }

    public static (List<(SParamSegment Seg, SParamSweepResult Res)> Segments, double WorstVswr) EvaluateAllSParamSegments(
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap)
    {
        var (segments, worst) = SParamEngine.EvaluateAllSegments(project, eval, s2pMap);
        return (segments, worst ?? 1.0);
    }

    public static void ExportReviewReportHtml(
        string path,
        ChainProject project,
        EvaluationResult eval,
        IReadOnlyDictionary<string, Touchstone2Port>? s2pMap = null,
        MonteCarloConfig? mcConfig = null,
        IReadOnlyList<PhaseNoiseConfig>? pnProfiles = null,
        int? spurMaxOrderOverride = null,
        MonteCarloResult? precomputedMc = null,
        string? projectDir = null)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;

        string briefSvg = DiagramExporter.RenderBriefDiagramSvg(project, eval, idPrefix: "brief-");
        string detailedSvg = DiagramExporter.RenderDetailedDiagramSvg(project, eval, idPrefix: "det-");

        // Unified single-source snapshot shared with Word/Excel exporters
        var snap = EngineeringReportSnapshot.Build(project, eval, s2pMap, mcConfig, pnProfiles, spurMaxOrderOverride, includeHeavyAnalytics: true, precomputedMc: precomputedMc, projectDir: projectDir);
        var spSegments = snap.SParamSegments;
        double worstVswr = snap.WorstVswr;
        var specChecks = snap.SpecChecks;

        var specRows = new StringBuilder();
        foreach (var ck in specChecks)
        {
            string badge = ck.Passed
                ? "<span class=\"badge ok\">PASS</span>"
                : "<span class=\"badge fail\">FAIL</span>";
            specRows.AppendFormat(Inv,
                "<tr><td>{0}</td><td>{1}</td><td><b>{2}</b></td><td>{3}</td><td style=\"text-align:center\">{4}</td></tr>\n",
                HtmlEsc(ck.Name), HtmlEsc(ck.RequirementText), HtmlEsc(ck.ActualText), HtmlEsc(ck.MarginText), badge);
        }

        // 2. Cascade Stage Table
        var stageRows = new StringBuilder();
        for (int i = 0; i < eval.Stages.Count; i++)
        {
            var s = eval.Stages[i];
            bool hasArchitectureWarn = !string.IsNullOrWhiteSpace(s.ArchitectureWarning);
            bool hasWarn = hasArchitectureWarn || (s.Status != LevelStatus.Normal && !string.IsNullOrEmpty(s.StatusReason));
            string statusBadge = s.Bypassed
                ? $"<span class=\"badge na\">{Pick("旁路", "Bypass")}</span>"
                : hasArchitectureWarn
                    ? $"<span class=\"badge fail\" title=\"{HtmlEsc(s.ArchitectureWarning)}\">{Pick("架构不可行", "Infeasible")}</span><br><span class=\"sub\">{HtmlEsc(s.ArchitectureWarning)}</span>"
                : (s.LimiterClamped && s.Status != LevelStatus.Overloaded)
                    ? $"<span class=\"badge warn\">{Pick("限幅钳位", "Clamped")}</span>"
                    : hasWarn
                        ? $"<span class=\"badge fail\" title=\"{HtmlEsc(s.StatusReason)}\">{Pick("告警", "Warn")}</span><br><span class=\"sub\">{HtmlEsc(s.StatusReason)}</span>"
                        : $"<span class=\"badge ok\">{Pick("正常", "OK")}</span>";

            string rowClass = s.Bypassed ? " class=\"muted-row\"" : (hasWarn ? " class=\"warn-row\"" : "");
            string subLine = string.IsNullOrWhiteSpace(s.Vendor)
                ? HtmlEsc(s.PartNumber)
                : $"{HtmlEsc(s.Vendor)} · {HtmlEsc(s.PartNumber)}";
            if (s.EffectiveAttenuatorType == AttenuatorType.Vva && s.VvaControlVoltageV.HasValue)
            {
                string vTag = s.VvaOutOfCurveRange
                    ? Pick($"Vctrl ≈ {s.VvaControlVoltageV.Value.ToString("0.##", Inv)} V (超曲线)", $"Vctrl ≈ {s.VvaControlVoltageV.Value.ToString("0.##", Inv)} V (clamped)")
                    : $"Vctrl = {s.VvaControlVoltageV.Value.ToString("0.##", Inv)} V";
                subLine += $" · {HtmlEsc(vTag)}";
            }

            stageRows.AppendFormat(Inv,
                "<tr{0}><td>S{1}</td><td>{2}</td><td><b>{3}</b><br><span class=\"sub\">{4}</span></td><td>{5:+0.0;-0.0;0.0}</td><td>{6:F2}</td><td>{7}</td><td><b>{8:+0.0;-0.0;0.0}</b></td><td><b>{9:F2}</b></td><td>{10:F1}%</td><td>{11:F1}%</td><td><b>{12:+0.0;-0.0;0.0}</b></td><td>{13}</td><td>{14}</td><td style=\"text-align:center\">{15}</td></tr>\n",
                rowClass, s.Index, HtmlEsc(s.Group), HtmlEsc(s.Name), subLine,
                s.StageGainDb, s.StageNfDb, FmtOpt(s.StageOip3Dbm, "+0.0;-0.0;0.0"),
                s.CumGainDb, s.CumNfDb, s.NfContributionPct, s.Iip3ContributionPct,
                s.PoutDbm, FmtFreq(s.FreqOutMhz),
                s.DcPowerW > 0 ? string.Format(Inv, "{0:F2} W", s.DcPowerW) : "—",
                statusBadge);
        }

        // 3. Multi-State Comparison
        var stateRows = new StringBuilder();
        foreach (var r in snap.AllStates)
        {
            var s = r.Summary;
            string col11 = isTx
                ? (s.PaePct.HasValue ? string.Format(Inv, "{0:F1}%", s.PaePct.Value) : "—")
                : string.Format(Inv, "{0:F1}", s.SensitivityDbm);
            double? stateIp3Val = isTx ? s.TotalOip3Dbm : s.TotalIip3Dbm;
            string stateIp3 = s.HasIncompleteOip3Data
                ? (stateIp3Val.HasValue ? Pick($"{FmtOpt(stateIp3Val)} (缺 OIP3)", $"{FmtOpt(stateIp3Val)} (no OIP3)") : Pick("未知 (缺 OIP3)", "N/A (no OIP3)"))
                : FmtOpt(stateIp3Val);
            string stateOp1 = s.HasIncompleteOp1dbData
                ? (s.TotalOp1dbDbm.HasValue ? Pick($"{FmtOpt(s.TotalOp1dbDbm)} (缺 OP1dB)", $"{FmtOpt(s.TotalOp1dbDbm)} (no OP1dB)") : Pick("未知 (缺 OP1dB)", "N/A (no OP1dB)"))
                : FmtOpt(s.TotalOp1dbDbm);
            stateRows.AppendFormat(Inv,
                "<tr><td>{0}</td><td>{1:+0.0;-0.0;0.0}</td><td>{2}</td><td>{3:0.######} MHz</td><td>{4:F0}°C</td><td><b>{5:+0.00;-0.00;0.00}</b></td><td><b>{6:F2}</b></td><td>{7}</td><td>{8}</td><td>{9:+0.0;-0.0;0.0}</td><td>{10}</td><td>{11:F2} W</td><td>{12}</td></tr>\n",
                HtmlEsc(s.ActiveStateName), s.EffectivePinDbm, FmtFreq(isTx ? s.FinalFreqMhz : s.EffectiveFreqMhz), s.EffectiveBandwidthMhz,
                s.EffectiveTempK - 273.15, s.TotalGainDb, s.TotalNfDb, HtmlEsc(stateIp3), HtmlEsc(stateOp1),
                s.OutputPowerDbm, col11, s.TotalDcPowerW, s.WarningCount > 0 ? Pick($"{s.WarningCount} 项", $"{s.WarningCount}") : Pick("正常", "OK"));
        }

        // 4. S-Param Summary Table (unified WorstPortVswr matching Word/Excel/SpecCompliance)
        var spSegRows = new StringBuilder();
        foreach (var (seg, sweep) in spSegments)
        {
            spSegRows.AppendFormat(Inv,
                "<tr><td>{0}</td><td>{1}</td><td>{2:+0.00;-0.00;0.00} ~ {3:+0.00;-0.00;0.00} dB</td><td><b>{4:F2} dB</b></td><td>{5:F1} dB</td><td><b>{6:F2}:1</b></td><td><b>{7:F2}</b></td><td>{8:F2} ns</td><td>±{9:F2} dB ({10})</td></tr>\n",
                HtmlEsc(seg.Label), FmtFreq(seg.CenterFreqMhz), sweep.GainMinDb, sweep.GainMaxDb,
                sweep.GainFlatnessDb, sweep.WorstS11Db, sweep.WorstPortVswr,
                sweep.MinStabilityMu, sweep.GroupDelayRippleNs,
                sweep.Mismatch.RipplePlusMinusDb, HtmlEsc(sweep.Mismatch.WorstInterfaceLabel));
        }
        string spWarnHtml = snap.SParamWarnings.Count > 0
            ? $"<p class=\"warn-note\">{Pick("⚠ S2P 频段外推提示：", "⚠ S2P Out-of-Range Notice: ")}{HtmlEsc(string.Join(Pick("；", "; "), snap.SParamWarnings))}</p>"
            : "";

        // 5. All Active Mixers Spur Analysis
        var spurSb = new StringBuilder();
        foreach (var secItem in snap.SpurSections)
        {
            int mxIdx = secItem.StageIndex;
            var spCfg = secItem.Config;
            var sp = secItem.Result;
            var st = secItem.Stage;
            bool isUp = spCfg.Mode.IsUpConversion();
            var spRows = new StringBuilder();
            foreach (var item in sp.InBandSpurs.Take(10))
            {
                spRows.AppendFormat(Inv,
                    "<tr><td>{0}</td><td>{1}</td><td>{2:0.######} ~ {3:0.######} MHz</td><td><b>{4:F1} dBc</b></td><td>{5:F1} dBm</td></tr>\n",
                    HtmlEsc(item.Formula), HtmlEsc(item.Category), item.SpurMinMhz, item.SpurMaxMhz, item.LevelDbc, item.LevelDbm);
            }
            if (spRows.Length == 0)
                spRows.Append($"<tr><td colspan=\"5\" style=\"text-align:center\">{(isUp ? Pick("当前输出射频通带内未检出超过门限的交调杂散", "No in-band intermodulation spurs detected in RF output passband") : Pick("当前中频通带内未检出超过门限的交调杂散", "No in-band intermodulation spurs detected above threshold"))}</td></tr>");

            var cleanWins = sp.CleanWindows.Take(3).ToList();
            string winHint = cleanWins.Count > 0
                ? (isUp ? Pick("推荐干净输出 RF 窗口：", "Recommended clean RF output windows: ") : Pick("推荐干净中频窗口：", "Recommended clean IF windows: ")) + string.Join(" | ", cleanWins.Select(w =>
                    Pick(string.Format(Inv, "{0:F0}~{1:F0} MHz（无低阶杂散）", w.IfStartMhz, w.IfStopMhz),
                         string.Format(Inv, "{0:F0}~{1:F0} MHz (spur-free)", w.IfStartMhz, w.IfStopMhz))))
                : Pick("当前搜索范围内无完全无杂散窗口", "No completely spur-free window in search span");

            string bandLbl = isUp ? Pick("输出射频通带：", "RF Output Passband: ") : Pick("中频通带：", "IF Passband: ");
            spurSb.AppendFormat(Inv,
                Pick("""
                <h3>S{0} · {1} ({2}) — 本振 {3} · {4}</h3>
                <p class="meta">{11}{5:0.######} ~ {6:0.######} MHz ｜ 镜像频段：{7:0.######} ~ {8:0.######} MHz ｜ {9}</p>
                <table>
                  <thead><tr><th>杂散阶数</th><th>类型</th><th>落入频段</th><th>抑制比</th><th>估算电平</th></tr></thead>
                  <tbody>{10}</tbody>
                </table>
                """,
                """
                <h3>S{0} · {1} ({2}) — LO {3} · {4}</h3>
                <p class="meta">{11}{5:0.######} ~ {6:0.######} MHz | Image Band: {7:0.######} ~ {8:0.######} MHz | {9}</p>
                <table>
                  <thead><tr><th>Spur Formula</th><th>Category</th><th>Band</th><th>Level (dBc)</th><th>Est. Power</th></tr></thead>
                  <tbody>{10}</tbody>
                </table>
                """),
                mxIdx + 1, HtmlEsc(st.Name), HtmlEsc(st.PartNumber), FmtFreq(spCfg.LoFreqMhz),
                st.Mixer!.Mode.Label(), sp.IfLowMhz, sp.IfHighMhz, sp.ImageLowMhz, sp.ImageHighMhz,
                HtmlEsc(winHint), spRows, bandLbl);
        }

        // 6. Phase Noise & Reciprocal Mixing / TX OOB Emission Summary
        var pnSb = new StringBuilder();
        if (snap.PhaseNoiseRows.Count > 0)
        {
            bool isTxPn = sum.Direction == ChainDirection.Transmit;
            var pnRows = new StringBuilder();
            foreach (var x in snap.PhaseNoiseRows)
            {
                var pr = x.Result;
                pnRows.AppendFormat(Inv,
                    isTxPn
                        ? "<tr><td>{0}</td><td>{1}</td><td><b>{2:F3}°</b></td><td>{3:F1} fs</td><td>{4:F2} dBc</td><td>{5:F1} dBm/Hz</td><td><b>{6:F1} dBm/Hz</b></td></tr>\n"
                        : "<tr><td>{0}</td><td>{1}</td><td><b>{2:F3}°</b></td><td>{3:F1} fs</td><td>{4:F2} dBc</td><td>{5:F1} dBm</td><td><b>{6:F2} dB</b></td></tr>\n",
                    HtmlEsc(x.Label), FmtFreq(x.Config.CarrierFreqMhz), pr.RmsPhaseDeg, pr.RmsJitterFs,
                    pr.IntegratedDbc,
                    isTxPn ? pr.TxOutOfBandPhaseNoiseDbmHz : pr.ReciprocalNoiseDbm,
                    isTxPn ? pr.TxTotalOutOfBandNoiseDbmHz : pr.DesensitizationDb);
            }
            if (snap.CombinedPhaseNoise is { } comb)
            {
                string combLabel = snap.PhaseNoiseRows.Count == 2
                    ? Pick("双本振合成 (LO1 + LO2 RSS)", "Dual-LO Combined (LO1 + LO2 RSS)")
                    : Pick($"多本振合成 ({snap.PhaseNoiseRows.Count} 路 LO RSS)", $"Multi-LO Combined ({snap.PhaseNoiseRows.Count}-LO RSS)");
                pnRows.AppendFormat(Inv,
                    isTxPn
                        ? "<tr class=\"total-row\"><td>{0}</td><td>—</td><td><b>{1:F3}°</b></td><td>{2:F1} fs</td><td>{3:F2} dBc</td><td>{4:F1} dBm/Hz</td><td><b>{5:F1} dBm/Hz</b></td></tr>\n"
                        : "<tr class=\"total-row\"><td>{0}</td><td>—</td><td><b>{1:F3}°</b></td><td>{2:F1} fs</td><td>{3:F2} dBc</td><td>{4:F1} dBm</td><td><b>{5:F2} dB</b></td></tr>\n",
                    HtmlEsc(combLabel), comb.RmsPhaseDeg, comb.RmsJitterFs, comb.IntegratedDbc,
                    isTxPn ? comb.TxOutOfBandPhaseNoiseDbmHz : comb.ReciprocalNoiseDbm,
                    isTxPn ? comb.TxTotalOutOfBandNoiseDbmHz : comb.DesensitizationDb);
            }
            string col6 = isTxPn ? Pick("带外相噪辐射", "OOB PN Emission") : Pick("倒易混频噪底", "Recip. Noise");
            string col7 = isTxPn ? Pick("合成带外噪密", "Total OOB Noise") : Pick("灵敏度恶化", "Desense");
            pnSb.Append(Pick($"""
                <table>
                  <thead><tr><th>本振源</th><th>本振频率</th><th>RMS 相位抖动</th><th>时间抖动</th><th>积分相噪</th><th>{col6}</th><th>{col7}</th></tr></thead>
                  <tbody>{pnRows}</tbody>
                </table>
                """,
                $"""
                <table>
                  <thead><tr><th>LO Source</th><th>LO Freq</th><th>RMS Phase</th><th>RMS Jitter</th><th>Int. PN</th><th>{col6}</th><th>{col7}</th></tr></thead>
                  <tbody>{pnRows}</tbody>
                </table>
                """));
        }

        // 7. Monte Carlo using actual project/user config
        var mc = snap.MonteCarlo!;
        bool mcTx = sum.Direction == ChainDirection.Transmit;
        string mcIp3Name = mcTx ? "OIP3" : "IIP3";
        var mcIp3Stats = mcTx ? mc.Oip3 : mc.Iip3;

        var tornadoRows = new StringBuilder();
        foreach (var sens in mc.Sensitivities.OrderByDescending(x => x.NfSharePct + (mcTx ? x.Oip3SharePct : x.Iip3SharePct) + x.GainSharePct).Take(8))
        {
            double ip3Share = mcTx ? sens.Oip3SharePct : sens.Iip3SharePct;
            double ip3HalfSpan = (mcTx ? sens.Oip3SpanDb : sens.Iip3SpanDb) * 0.5;
            tornadoRows.AppendFormat(Inv,
                "<tr><td>S{0}</td><td>{1}</td><td>{2}</td><td>{3:F1}% (±{4:F2} dB)</td><td><b>{5:F1}%</b> (±{6:F2} dB)</td><td><b>{7:F1}%</b> (±{8:F2} dB)</td></tr>\n",
                sens.StageIndex, HtmlEsc(sens.StageName), HtmlEsc(sens.PartNumber),
                sens.GainSharePct, sens.GainSpanDb * 0.5,
                sens.NfSharePct, sens.NfSpanDb * 0.5,
                ip3Share, ip3HalfSpan);
        }

        string iip3McLabel = mc.HasIncompleteOip3
            ? Pick($"系统 {mcIp3Name} (dBm，缺 OIP3 局部参考)", $"System {mcIp3Name} (dBm, partial - missing OIP3)")
            : Pick($"系统 {mcIp3Name} (dBm)", $"System {mcIp3Name} (dBm)");
        string iip3McRow = mc.Iip3Available
            ? string.Format(Inv,
                "<tr><td>" + iip3McLabel + "</td><td>{0:+0.00;-0.00;0.00}</td><td>{1:+0.00;-0.00;0.00}</td><td>{2:F2}</td><td>{3:+0.00;-0.00;0.00} ~ {4:+0.00;-0.00;0.00}</td><td>{5:+0.00;-0.00;0.00} ~ {6:+0.00;-0.00;0.00}</td></tr>",
                mcIp3Stats.Nominal, mcIp3Stats.Mean, mcIp3Stats.StdDev, mcIp3Stats.P5, mcIp3Stats.P95, mcIp3Stats.WorstCaseLow, mcIp3Stats.WorstCaseHigh)
            : (eval.Stages.Count == 0
                ? $"<tr><td>{Pick($"系统 {mcIp3Name} (dBm)", $"System {mcIp3Name} (dBm)")}</td><td colspan=\"5\" style=\"text-align:center\">{Pick($"空链路（无器件，不适用 {mcIp3Name} 统计）", $"Empty chain ({mcIp3Name} statistics N/A)")}</td></tr>"
                : snap.IsConfirmedLinearPassive
                    ? $"<tr><td>{Pick($"系统 {mcIp3Name} (dBm)", $"System {mcIp3Name} (dBm)")}</td><td colspan=\"5\" style=\"text-align:center\">{Pick($"当前为纯无源/直通理想线性链路（不适用 {mcIp3Name} 统计）", $"Linear passive/thru chain ({mcIp3Name} statistics N/A)")}</td></tr>"
                    : $"<tr><td>{Pick($"系统 {mcIp3Name} (dBm)", $"System {mcIp3Name} (dBm)")}</td><td colspan=\"5\" style=\"text-align:center\">{Pick($"链路含未填 OIP3 的有源/非线性器件（无法统计 {mcIp3Name} 分布）", $"Active/nonlinear stage missing OIP3 ({mcIp3Name} distribution unavailable)")}</td></tr>");
        string poutMcRow = mcTx || project.Config.TargetMinPoutDbm.HasValue
            ? string.Format(Inv,
                "<tr><td>" + Pick("输出功率 Pout (dBm)", "Output Power Pout (dBm)") + "</td><td>{0:+0.00;-0.00;0.00}</td><td>{1:+0.00;-0.00;0.00}</td><td>{2:F2}</td><td>{3:+0.00;-0.00;0.00} ~ {4:+0.00;-0.00;0.00}</td><td>{5:+0.00;-0.00;0.00} ~ {6:+0.00;-0.00;0.00}</td></tr>",
                mc.Pout.Nominal, mc.Pout.Mean, mc.Pout.StdDev, mc.Pout.P5, mc.Pout.P95, mc.Pout.WorstCaseLow, mc.Pout.WorstCaseHigh)
            : "";

        // 8. BOM & SWaP-C Rollup
        var bomRows = snap.BomGroups;
        var bomTb = new StringBuilder();
        int bomIdx = 0;
        foreach (var b in bomRows)
        {
            bomIdx++;
            bomTb.AppendFormat(Inv,
                "<tr><td>{0}</td><td>{1}</td><td><b>{2}</b><br><span class=\"sub\">{3}</span></td><td>{4}</td><td>{5}</td><td>{6}</td><td>{7}</td><td>{8:F2} W</td><td>{9:F2}</td></tr>\n",
                bomIdx, HtmlEsc(b.Vendor), HtmlEsc(b.PartNumber), HtmlEsc(b.RepresentativeName),
                HtmlEsc(b.Kind.DisplayName()), HtmlEsc(b.StageRefs), b.Qty, HtmlEsc(b.SpecSummary),
                b.TotalDcPowerW, b.TotalCost);
        }
        int totalBomQty = bomRows.Sum(x => x.Qty);
        bomTb.AppendFormat(Inv,
            $"<tr class=\"total-row\"><td colspan=\"5\"><b>{Pick("整机汇总", "System Total")}</b></td><td><b>{Pick("{0} 级", "{0} stg")}</b></td><td>{{1}}</td><td><b>{{2:F2}} W</b></td><td><b>{{3:F2}}</b></td></tr>\n",
            totalBomQty,
            sum.PaePct.HasValue ? Pick(string.Format(Inv, "发射机 PAE {0:F1}%", sum.PaePct.Value), string.Format(Inv, "TX PAE {0:F1}%", sum.PaePct.Value)) : "",
            sum.TotalDcPowerW, sum.TotalBomCost);

        // Dynamic section numbering
        int secNo = 1;
        string NextSec(string title) => Pick($"<h2>{secNo++}、{title}</h2>", $"<h2>{secNo++}. {title}</h2>");

        string docMetaLine = string.Join(" · ", new[]
        {
            string.IsNullOrWhiteSpace(project.Config.DocNumber) ? null : Pick($"编号：{project.Config.DocNumber}", $"Doc No.: {project.Config.DocNumber}"),
            string.IsNullOrWhiteSpace(project.Config.DocRevision) ? null : Pick($"版本：{project.Config.DocRevision}", $"Rev: {project.Config.DocRevision}"),
            string.IsNullOrWhiteSpace(project.Config.Author) ? null : Pick($"设计人：{project.Config.Author}", $"Author: {project.Config.Author}"),
            Pick($"链路类型：{project.Config.Direction.Label()}", $"Direction: {project.Config.Direction.Label()}"),
            Pick($"生成日期：{DateTime.Now:yyyy-MM-dd HH:mm}", $"Generated: {DateTime.Now:yyyy-MM-dd HH:mm}")
        }.Where(x => !string.IsNullOrEmpty(x)));

        string designNotesHtml = string.IsNullOrWhiteSpace(project.Config.DesignNotes)
            ? ""
            : $"<div class=\"note-box\"><b>{Pick("架构说明与设计备注：", "Architecture & Design Notes: ")}</b>{HtmlEsc(project.Config.DesignNotes).Replace("\n", "<br>")}</div>";

        string iip3Kpi = sum.HasIncompleteOip3Data
            ? (sum.TotalIip3Dbm.HasValue ? Pick($"{FmtOptUnit(sum.TotalIip3Dbm, "dBm")} (缺 OIP3)", $"{FmtOptUnit(sum.TotalIip3Dbm, "dBm")} (no OIP3)") : Pick("未知 (缺 OIP3)", "N/A (no OIP3)"))
            : FmtOptUnit(sum.TotalIip3Dbm, "dBm");
        string oip3Kpi = sum.HasIncompleteOip3Data
            ? (sum.TotalOip3Dbm.HasValue ? Pick($"{FmtOptUnit(sum.TotalOip3Dbm, "dBm")} (缺 OIP3)", $"{FmtOptUnit(sum.TotalOip3Dbm, "dBm")} (no OIP3)") : Pick("未知 (缺 OIP3)", "N/A (no OIP3)"))
            : FmtOptUnit(sum.TotalOip3Dbm, "dBm");
        string sfdrKpi = sum.HasIncompleteOip3Data
            ? (sum.SfdrDb.HasValue ? Pick($"{FmtOptUnit(sum.SfdrDb, "dB", "F1")} (缺 OIP3)", $"{FmtOptUnit(sum.SfdrDb, "dB", "F1")} (no OIP3)") : Pick("未知 (缺 OIP3)", "N/A (no OIP3)"))
            : FmtOptUnit(sum.SfdrDb, "dB", "F1");
        string op1Kpi = sum.HasIncompleteOp1dbData
            ? (sum.TotalOp1dbDbm.HasValue ? Pick($"{FmtOptUnit(sum.TotalOp1dbDbm, "dBm")} (缺 OP1dB)", $"{FmtOptUnit(sum.TotalOp1dbDbm, "dBm")} (no OP1dB)") : Pick("未知 (缺 OP1dB)", "N/A (no OP1dB)"))
            : FmtOptUnit(sum.TotalOp1dbDbm, "dBm");
        string ip1Kpi = sum.HasIncompleteOp1dbData
            ? (sum.TotalIp1dbDbm.HasValue ? Pick($"{FmtOptUnit(sum.TotalIp1dbDbm, "dBm")} (缺 OP1dB)", $"{FmtOptUnit(sum.TotalIp1dbDbm, "dBm")} (no OP1dB)") : Pick("未知 (缺 OP1dB)", "N/A (no OP1dB)"))
            : FmtOptUnit(sum.TotalIp1dbDbm, "dBm");
        string customDiagHtml = (project.CustomDiagram?.Nodes.Count ?? 0) > 0
            ? $"<h3>{HtmlEsc(string.IsNullOrWhiteSpace(project.CustomDiagram!.Title) ? Pick("自定义系统架构原理框图", "Custom System Block Diagram") : project.CustomDiagram.Title)}</h3><div class=\"diagram-box\">{CustomDiagramExporter.RenderSvg(project.CustomDiagram)}</div>"
            : "";

        var body = new StringBuilder();
        body.Append($"<!DOCTYPE html>\n<html lang=\"{Pick("zh-CN", "en")}\">\n<head>\n<meta charset=\"UTF-8\">\n<title>");
        body.Append(HtmlEsc(project.Config.Name));
        body.Append(Pick(" — 射频链路工程方案报告</title>\n<style>\n", " — RF Link Engineering Proposal Report</title>\n<style>\n"));
        body.Append("""
              body { font-family: "Microsoft YaHei", "Segoe UI", sans-serif; color: #0f172a; background: #f8fafc; margin: 0; padding: 28px; line-height: 1.55; }
              .page { max-width: 1220px; margin: 0 auto; background: #ffffff; border: 1px solid #e2e8f0; border-radius: 14px; padding: 34px 40px; box-shadow: 0 8px 30px rgba(15,23,42,0.06); }
              h1 { margin: 0 0 6px 0; font-size: 23px; color: #0f172a; }
              h2 { margin: 26px 0 11px 0; font-size: 15.5px; border-left: 4px solid #0284c7; padding-left: 10px; color: #0f172a; page-break-after: avoid; }
              h3 { margin: 14px 0 6px 0; font-size: 13.5px; color: #0369a1; }
              .meta { color: #64748b; font-size: 12.5px; margin: 0 0 10px 0; }
              .note-box { background: #f0f9ff; border: 1px solid #bae6fd; border-radius: 8px; padding: 10px 14px; font-size: 12.5px; color: #0c4a6e; margin: 10px 0 16px 0; }
              .warn-note { background: #fffbeb; border: 1px solid #fde68a; border-radius: 8px; padding: 8px 12px; font-size: 12px; color: #92400e; margin: 8px 0 14px 0; }
              .kpi-grid { display: grid; grid-template-columns: repeat(4, 1fr); gap: 10px; margin: 14px 0 22px 0; }
              .kpi { background: #f8fafc; border: 1px solid #e2e8f0; border-radius: 10px; padding: 11px 13px; }
              .kpi .k { font-size: 11px; color: #64748b; }
              .kpi .v { font-size: 16.5px; font-weight: 700; margin-top: 3px; color: #0f172a; }
              .kpi .s { font-size: 11px; color: #475569; margin-top: 2px; }
              table { width: 100%; border-collapse: collapse; font-size: 12px; margin-bottom: 16px; }
              th, td { border-bottom: 1px solid #e2e8f0; padding: 7px 8px; text-align: right; }
              th:nth-child(1), td:nth-child(1), th:nth-child(2), td:nth-child(2), th:nth-child(3), td:nth-child(3) { text-align: left; }
              thead th { background: #f1f5f9; color: #334155; font-weight: 600; }
              .sub { font-size: 10.5px; color: #64748b; font-weight: 400; }
              .muted-row { color: #94a3b8; background: #f8fafc; }
              .warn-row { background: #fff7ed; }
              .total-row td { background: #f1f5f9; font-weight: 600; border-top: 1.5px solid #cbd5e1; }
              .badge { display: inline-block; padding: 1px 7px; border-radius: 99px; font-size: 10.5px; font-weight: 600; }
              .badge.ok { background: #dcfce7; color: #166534; }
              .badge.fail { background: #fee2e2; color: #991b1b; }
              .badge.warn { background: #fef3c7; color: #92400e; }
              .badge.na { background: #e2e8f0; color: #475569; }
              .diagram-box { overflow-x: auto; border: 1px solid #e2e8f0; border-radius: 10px; padding: 8px; background: #f8fafc; margin-bottom: 14px; }
              .diagram-box svg { max-width: 100%; height: auto; display: block; }
              @media print { body { background: #fff; padding: 0; } .page { border: none; box-shadow: none; padding: 0; } }
            """);
        body.Append($"""
            </style>
            </head>
            <body>
            <div class="page">
              <h1>{HtmlEsc(project.Config.Name)} — {Pick("射频链路工程方案报告", "RF Link Engineering Proposal Report")}</h1>
              <p class="meta">{HtmlEsc(docMetaLine)}</p>
              <p class="meta">{HtmlEsc(EngineeringReportSnapshot.DefinitionSummary(project.Config, sum))}</p>
              <p class="meta">{Pick("当前工作状态：", "Active State: ")}{HtmlEsc(sum.ActiveStateName)} · {Pick("输入", "In")} {FmtFreq(sum.EffectiveFreqMhz)} → {Pick("输出", "Out")} {FmtFreq(sum.FinalFreqMhz)} · BW {sum.EffectiveBandwidthMhz.ToString("0.######", Inv)} MHz · Pin {sum.EffectivePinDbm.ToString("+0.0;-0.0;0.0", Inv)} dBm · {Pick("温度", "Temp")} {(sum.EffectiveTempK - 273.15).ToString("0.0", Inv)}°C · {Pick("口径：", "Model: ")}{HtmlEsc(project.Config.Iip3Method.Label())}</p>
              {designNotesHtml}
              <div class="kpi-grid">
                <div class="kpi"><div class="k">{Pick("总增益 Gain / 输出功率", "Total Gain / Output Power")}</div><div class="v">{sum.TotalGainDb.ToString("+0.00;-0.00;0.00", Inv)} dB</div><div class="s">Pout {sum.OutputPowerDbm.ToString("+0.00;-0.00;0.00", Inv)} dBm</div></div>
                <div class="kpi"><div class="k">{Pick("级联噪声系数 NF", "Cascaded Noise Figure")}</div><div class="v">{sum.TotalNfDb.ToString("F2", Inv)} dB</div><div class="s">{(isTx ? Pick($"输出噪密 {sum.OutputNoiseDensityDbmHz.ToString("F1", Inv)} dBm/Hz", $"Out Noise {sum.OutputNoiseDensityDbmHz.ToString("F1", Inv)} dBm/Hz") : $"MDS {sum.MdsDbm.ToString("F1", Inv)} dBm")}</div></div>
                <div class="kpi"><div class="k">{(isTx ? Pick("输出 OIP3 / IIP3", "Output OIP3 / IIP3") : Pick("系统 IIP3 / OIP3", "System IIP3 / OIP3"))}</div><div class="v">{HtmlEsc(isTx ? oip3Kpi : iip3Kpi)}</div><div class="s">{(isTx ? $"IIP3 {HtmlEsc(iip3Kpi)}" : $"OIP3 {HtmlEsc(oip3Kpi)}")}</div></div>
                <div class="kpi"><div class="k">{Pick("压缩点 OP1dB / IP1dB", "Compression OP1dB / IP1dB")}</div><div class="v">{HtmlEsc(op1Kpi)}</div><div class="s">IP1dB {HtmlEsc(ip1Kpi)}</div></div>
                <div class="kpi"><div class="k">{Pick("无杂散动态范围 SFDR", "Spurious-Free Dynamic Range")}</div><div class="v">{HtmlEsc(sfdrKpi)}</div><div class="s">{(isTx ? Pick($"最小 P1 裕量 {FmtOptUnit(eval.Stages.Where(st => !st.Bypassed && st.BackoffToP1db.HasValue).Min(st => st.BackoffToP1db), "dB")}", $"Min P1 Margin {FmtOptUnit(eval.Stages.Where(st => !st.Bypassed && st.BackoffToP1db.HasValue).Min(st => st.BackoffToP1db), "dB")}") : $"{Pick("系统 IIP2", "System IIP2")} {FmtOptUnit(sum.TotalIip2Dbm, "dBm")}")}</div></div>
                <div class="kpi"><div class="k">{(isTx ? Pick("发射效率 PAE", "Power-Added Efficiency (PAE)") : Pick("接收灵敏度", "Receiver Sensitivity"))}</div><div class="v">{(isTx ? (sum.PaePct.HasValue ? $"{sum.PaePct.Value.ToString("F1", Inv)}%" : "—") : $"{sum.SensitivityDbm.ToString("F1", Inv)} dBm")}</div><div class="s">{(isTx ? Pick($"输出噪底 {sum.OutputNoiseFloorDbm.ToString("F1", Inv)} dBm", $"Out Noise Floor {sum.OutputNoiseFloorDbm.ToString("F1", Inv)} dBm") : Pick($"输出 SNR {sum.SnrOutDb.ToString("F1", Inv)} dB", $"Output SNR {sum.SnrOutDb.ToString("F1", Inv)} dB"))}</div></div>
                <div class="kpi"><div class="k">{Pick("整机 DC 功耗 / SWaP-C", "Total DC Power / SWaP-C")}</div><div class="v">{sum.TotalDcPowerW.ToString("F2", Inv)} W</div><div class="s">{Pick("估算 BOM 成本", "Est. BOM Cost")} {sum.TotalBomCost.ToString("F1", Inv)}</div></div>
                <div class="kpi"><div class="k">{Pick("最差端口驻波 / 核验状态", "Worst Port VSWR / Status")}</div><div class="v">{(spSegments.Count > 0 ? $"{worstVswr.ToString("F2", Inv)}:1" : "—")}</div><div class="s">{FormatChainHealth(sum.WarningCount, specChecks.Count(x => !x.Passed), sum.ArchitectureWarningCount)}</div></div>
              </div>
            """);

        if (snap.BandSweepSummary != null)
            body.Append($"<p><b>{Pick("工作频段抽样", "Operating Band Sweep")}</b> {HtmlEsc(snap.BandSweepSummary)}</p>");

        if (sum.ArchitectureWarningCount > 0)
        {
            string architectureWarnings = string.Join("<br>", eval.Stages
                .Where(s => !string.IsNullOrWhiteSpace(s.ArchitectureWarning))
                .Select(s => HtmlEsc(s.ArchitectureWarning)));
            body.Append($"<div style='border:1px solid #fecaca;background:#fef2f2;color:#991b1b;padding:10px;border-radius:8px;margin-bottom:14px'><b>{Pick($"架构不可行，共 {sum.ArchitectureWarningCount} 级", $"Architecture Infeasible ({sum.ArchitectureWarningCount} stage(s))")}</b><br>")
                .Append(architectureWarnings)
                .Append("</div>");
        }

        if (specChecks.Count > 0)
        {
            body.Append(NextSec(Pick("系统指标合规核查矩阵", "System Specification Compliance Matrix")));
            body.Append(Pick(
                $"<table><thead><tr><th>核心指标</th><th>设计门限</th><th>链路预计值</th><th>设计裕量</th><th style=\"text-align:center\">核查结论</th></tr></thead><tbody>{specRows}</tbody></table>",
                $"<table><thead><tr><th>Metric</th><th>Target</th><th>Projected</th><th>Margin</th><th style=\"text-align:center\">Verdict</th></tr></thead><tbody>{specRows}</tbody></table>"));
        }

        body.Append(NextSec(Pick("简要与详细射频原理框图", "High-Level & Detailed RF Block Diagrams")));
        body.Append($"<h3>{Pick("简要架构框图", "High-Level Architecture Diagram")}</h3><div class=\"diagram-box\">{briefSvg}</div>");
        body.Append($"<h3>{Pick("详细工程参数框图", "Detailed Engineering Parameter Diagram")}</h3><div class=\"diagram-box\">{detailedSvg}</div>");
        if (!string.IsNullOrEmpty(customDiagHtml)) body.Append(customDiagHtml);

        body.Append(NextSec(Pick("Cascade 逐级链路预算、主导贡献与功耗表", "Stage-by-Stage Cascade Budget, Contributors & DC Power")));
        body.Append(Pick(
            $"<table><thead><tr><th>#</th><th>分组</th><th>器件 / 厂商与型号</th><th>G(dB)</th><th>NF(dB)</th><th>OIP3</th><th>∑Gain</th><th>∑NF</th><th>NF占比</th><th>IP3占比</th><th>Pout</th><th>输出频率</th><th>DC功耗</th><th style=\"text-align:center\">状态</th></tr></thead><tbody>{stageRows}</tbody></table>",
            $"<table><thead><tr><th>#</th><th>Group</th><th>Stage / Vendor &amp; Part</th><th>G(dB)</th><th>NF(dB)</th><th>OIP3</th><th>∑Gain</th><th>∑NF</th><th>NF %</th><th>IP3 %</th><th>Pout</th><th>Out Freq</th><th>DC</th><th style=\"text-align:center\">Status</th></tr></thead><tbody>{stageRows}</tbody></table>"));

        body.Append(NextSec(Pick("多工作状态指标对比", "Multi-State Performance Comparison")));
        body.Append(Pick(
            $"<table><thead><tr><th>工作状态</th><th>Pin(dBm)</th><th>{(isTx ? "输出频率" : "输入频率")}</th><th>带宽</th><th>温度</th><th>总增益(dB)</th><th>总NF(dB)</th><th>{(isTx ? "OIP3(dBm)" : "IIP3(dBm)")}</th><th>OP1dB(dBm)</th><th>Pout(dBm)</th><th>{(isTx ? "PAE(%)" : "灵敏度(dBm)")}</th><th>DC功耗</th><th>告警</th></tr></thead><tbody>{stateRows}</tbody></table>",
            $"<table><thead><tr><th>State</th><th>Pin(dBm)</th><th>{(isTx ? "Freq Out" : "Freq In")}</th><th>BW</th><th>Temp</th><th>Gain(dB)</th><th>NF(dB)</th><th>{(isTx ? "OIP3(dBm)" : "IIP3(dBm)")}</th><th>OP1dB(dBm)</th><th>Pout(dBm)</th><th>{(isTx ? "PAE(%)" : "Sens.(dBm)")}</th><th>DC</th><th>Warn</th></tr></thead><tbody>{stateRows}</tbody></table>"));

        if (spSegments.Count > 0)
        {
            body.Append(NextSec(Pick("S 参数带内平坦度、稳定性、群时延与级间失配分析", "S-Parameter Flatness, Stability, Group Delay & Mismatch")));
            body.Append(Pick(
                $"<table><thead><tr><th>频域分段</th><th>中心频率</th><th>带内 S21 范围</th><th>增益平坦度</th><th>最差 S11</th><th>最大 VSWR</th><th>稳定因子 μ_min</th><th>群时延纹波</th><th>级间失配不确定度</th></tr></thead><tbody>{spSegRows}</tbody></table>{spWarnHtml}",
                $"<table><thead><tr><th>Segment</th><th>Center Freq</th><th>In-Band S21</th><th>Flatness</th><th>Worst S11</th><th>Max VSWR</th><th>Stability μ_min</th><th>GD Ripple</th><th>Mismatch Ripple</th></tr></thead><tbody>{spSegRows}</tbody></table>{spWarnHtml}"));
        }

        if (spurSb.Length > 0)
        {
            body.Append(NextSec(Pick("频率规划与带内杂散分析（全部激活混频级）", "Frequency Plan & In-Band Spur Analysis (Active Mixers)")));
            body.Append(spurSb);
        }

        if (pnSb.Length > 0)
        {
            body.Append(NextSec(isTx
                ? Pick("本振相位噪声与发射带外辐射评估", "LO Phase Noise & TX OOB Emission")
                : Pick("本振相位噪声与倒易混频评估", "LO Phase Noise & Reciprocal Mixing")));
            body.Append(pnSb);
        }

        body.Append(ReportAnalyticsSectionBuilder.BuildHtmlEvmAndBlockerSections(snap, NextSec));

        var mcParts = new List<string>(5);
        if (project.Config.TargetMinGainDb.HasValue)
            mcParts.Add($"Gain {mc.GainYieldPct.ToString("F1", Inv)}%");
        if (project.Config.TargetMaxNfDb.HasValue)
            mcParts.Add($"NF {mc.NfYieldPct.ToString("F1", Inv)}%");
        double? activeIp3Tgt = isTx ? project.Config.TargetMinOip3Dbm : project.Config.TargetMinIip3Dbm;
        double activeIp3Yield = isTx ? mc.Oip3YieldPct : mc.Iip3YieldPct;
        if (activeIp3Tgt.HasValue)
        {
            if (mc.HasIncompleteOip3)
                mcParts.Add(Pick($"{mcIp3Name} {activeIp3Yield.ToString("F1", Inv)}% (缺 OIP3)", $"{mcIp3Name} {activeIp3Yield.ToString("F1", Inv)}% (no OIP3)"));
            else if (mc.Iip3Available)
                mcParts.Add($"{mcIp3Name} {activeIp3Yield.ToString("F1", Inv)}%");
            else if (snap.IsConfirmedLinearPassive)
                mcParts.Add(Pick($"{mcIp3Name} {activeIp3Yield.ToString("F1", Inv)}% (无源线性)", $"{mcIp3Name} {activeIp3Yield.ToString("F1", Inv)}% (passive linear)"));
            else
                mcParts.Add(Pick($"{mcIp3Name} 不适用 (空链路)", $"{mcIp3Name} N/A (empty)"));
        }
        if (isTx && project.Config.TargetMinPoutDbm.HasValue)
            mcParts.Add($"Pout {mc.PoutYieldPct.ToString("F1", Inv)}%");
        if (project.Config.TargetMinOp1dbDbm.HasValue)
            mcParts.Add($"OP1dB {mc.Op1dbYieldPct.ToString("F1", Inv)}%");
        string mcBreakdown = mcParts.Count > 0 ? string.Join(" · ", mcParts) : Pick("未配置单项门限", "No individual targets set");
        body.Append(NextSec(Pick(
            $"统计容差、蒙特卡洛良率与敏感度分析（{mc.Iterations} 次仿真 · 综合良率 {mc.YieldPct.ToString("F1", Inv)}% ｜ 单项：{mcBreakdown}）",
            $"Tolerance, Monte Carlo Yield & Sensitivity ({mc.Iterations} trials · Joint Yield {mc.YieldPct.ToString("F1", Inv)}% | {mcBreakdown})")));
        body.Append(Pick($"""
            <table>
              <thead><tr><th>指标</th><th>标称值</th><th>均值</th><th>标准差 σ</th><th>P5 ~ P95 区间</th><th>最坏情况边界 (Worst-Case)</th></tr></thead>
              <tbody>
                <tr><td>总增益 (dB)</td><td>{mc.Gain.Nominal.ToString("+0.00;-0.00;0.00", Inv)}</td><td>{mc.Gain.Mean.ToString("+0.00;-0.00;0.00", Inv)}</td><td>{mc.Gain.StdDev.ToString("F2", Inv)}</td><td>{mc.Gain.P5.ToString("+0.00;-0.00;0.00", Inv)} ~ {mc.Gain.P95.ToString("+0.00;-0.00;0.00", Inv)}</td><td>{mc.Gain.WorstCaseLow.ToString("+0.00;-0.00;0.00", Inv)} ~ {mc.Gain.WorstCaseHigh.ToString("+0.00;-0.00;0.00", Inv)}</td></tr>
                <tr><td>级联 NF (dB)</td><td>{mc.Nf.Nominal.ToString("F2", Inv)}</td><td>{mc.Nf.Mean.ToString("F2", Inv)}</td><td>{mc.Nf.StdDev.ToString("F2", Inv)}</td><td>{mc.Nf.P5.ToString("F2", Inv)} ~ {mc.Nf.P95.ToString("F2", Inv)}</td><td>{mc.Nf.WorstCaseLow.ToString("F2", Inv)} ~ {mc.Nf.WorstCaseHigh.ToString("F2", Inv)}</td></tr>
                {iip3McRow}
                {poutMcRow}
              </tbody>
            </table>
            <table>
              <thead><tr><th>#</th><th>关键敏感器件</th><th>型号</th><th>Gain 方差占比</th><th>NF 方差占比</th><th>{mcIp3Name} 方差占比</th></tr></thead>
              <tbody>{tornadoRows}</tbody>
            </table>
            """,
            $"""
            <table>
              <thead><tr><th>Metric</th><th>Nominal</th><th>Mean</th><th>Std Dev σ</th><th>P5 ~ P95</th><th>Worst-Case Bounds</th></tr></thead>
              <tbody>
                <tr><td>Total Gain (dB)</td><td>{mc.Gain.Nominal.ToString("+0.00;-0.00;0.00", Inv)}</td><td>{mc.Gain.Mean.ToString("+0.00;-0.00;0.00", Inv)}</td><td>{mc.Gain.StdDev.ToString("F2", Inv)}</td><td>{mc.Gain.P5.ToString("+0.00;-0.00;0.00", Inv)} ~ {mc.Gain.P95.ToString("+0.00;-0.00;0.00", Inv)}</td><td>{mc.Gain.WorstCaseLow.ToString("+0.00;-0.00;0.00", Inv)} ~ {mc.Gain.WorstCaseHigh.ToString("+0.00;-0.00;0.00", Inv)}</td></tr>
                <tr><td>Cascaded NF (dB)</td><td>{mc.Nf.Nominal.ToString("F2", Inv)}</td><td>{mc.Nf.Mean.ToString("F2", Inv)}</td><td>{mc.Nf.StdDev.ToString("F2", Inv)}</td><td>{mc.Nf.P5.ToString("F2", Inv)} ~ {mc.Nf.P95.ToString("F2", Inv)}</td><td>{mc.Nf.WorstCaseLow.ToString("F2", Inv)} ~ {mc.Nf.WorstCaseHigh.ToString("F2", Inv)}</td></tr>
                {iip3McRow}
                {poutMcRow}
              </tbody>
            </table>
            <table>
              <thead><tr><th>#</th><th>Sensitive Stage</th><th>Part</th><th>Gain Var. %</th><th>NF Var. %</th><th>{mcIp3Name} Var. %</th></tr></thead>
              <tbody>{tornadoRows}</tbody>
            </table>
            """));

        body.Append(NextSec(Pick("聚合 BOM 物料与 SWaP-C 功耗 / 成本清单", "Aggregated BOM & SWaP-C Summary")));
        body.Append(Pick(
            $"<table><thead><tr><th>#</th><th>厂商</th><th>型号 / 名称</th><th>类型</th><th>位号</th><th>数量</th><th>典型射频参数</th><th>小计功耗</th><th>小计成本</th></tr></thead><tbody>{bomTb}</tbody></table>",
            $"<table><thead><tr><th>#</th><th>Vendor</th><th>Part / Name</th><th>Kind</th><th>Refs</th><th>Qty</th><th>Key RF Specs</th><th>DC Power</th><th>Cost</th></tr></thead><tbody>{bomTb}</tbody></table>"));

        body.Append("</div></body></html>");

        string tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmpPath, body.ToString(), new UTF8Encoding(false));
            File.Move(tmpPath, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            throw;
        }
    }

    private static string FormatChainHealth(int stageWarnings, int specFails, int architectureWarnings) => architectureWarnings > 0
        ? Pick($"架构不可行：{architectureWarnings} 级 · {stageWarnings} 处告警 · {specFails} 项未达标", $"Infeasible: {architectureWarnings} stage(s) · {stageWarnings} warn(s) · {specFails} failed")
        : (stageWarnings, specFails) switch
    {
        (> 0, > 0) => Pick($"{stageWarnings} 处告警 · {specFails} 项未达标", $"{stageWarnings} warn(s) · {specFails} failed"),
        (> 0, 0) => Pick($"{stageWarnings} 处告警", $"{stageWarnings} warning(s)"),
        (0, > 0) => Pick($"{specFails} 项指标未达标", $"{specFails} spec(s) failed"),
        _ => Pick("链路与指标正常", "Chain & specs OK")
    };
}
