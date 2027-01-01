using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using RFPlanner.App.Controls;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class VerificationCenterView
{
    private void RefreshInverseBudget()
    {
        var eval = _app.GetCachedEval();
        _syncing = true;
        int targetIdx = InvStageCombo.SelectedIndex;
        InvStageCombo.Items.Clear();
        for (int i = 0; i < eval.Stages.Count; i++)
        {
            var s = eval.Stages[i];
            InvStageCombo.Items.Add($"S{s.Index} · {s.Name} ({s.PartNumber})");
        }
        if (eval.Stages.Count > 0)
        {
            if (targetIdx < 0 || targetIdx >= eval.Stages.Count)
                targetIdx = Math.Clamp(_app.SelectedStageIndex, 0, eval.Stages.Count - 1);
            InvStageCombo.SelectedIndex = targetIdx;
        }
        _syncing = false;

        RenderInverseStageAndSegments(eval);
    }

    private void InvStage_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || !IsLoaded) return;
        RenderInverseStageAndSegments(_app.GetCachedEval());
    }

    private StageInverseBudgetResult? _lastInverseResult;
    private List<SegmentBudgetRow>? _lastSegmentBudget;

    private void RenderInverseStageAndSegments(RFPlanner.Core.Models.EvaluationResult eval)
    {
        int idx = Math.Clamp(InvStageCombo.SelectedIndex, 0, Math.Max(eval.Stages.Count - 1, 0));
        var invRes = InverseBudgetEngine.SolveStageLimits(_app.Project, eval, idx, _app.S2pMap);
        var segRows = InverseBudgetEngine.AllocateSegmentBudget(_app.Project, eval);
        _lastInverseResult = invRes;
        _lastSegmentBudget = segRows;

        InvDiagnosisText.Text = invRes.Diagnosis;
        InvVerdictBadge.SetResourceReference(Border.BackgroundProperty, invRes.CurrentPointFeasible ? "SuccessSoftBrush" : "DangerSoftBrush");
        InvVerdictBadge.SetResourceReference(Border.BorderBrushProperty, invRes.CurrentPointFeasible ? "SuccessBorderBrush" : "DangerBorderBrush");
        InvVerdictText.SetResourceReference(TextBlock.ForegroundProperty, invRes.CurrentPointFeasible ? "SuccessTextBrush" : "DangerTextBrush");
        InvVerdictText.Text = invRes.CurrentPointFeasible ? Pick("可行域内 ✓", "Feasible ✓") : Pick("超出可行域 ✗", "Out of Bounds ✗");

        BuildInverseLimitsCards(invRes);
        RenderFeasibleRegionChart(invRes);
        BuildSegmentBudgetList(segRows);
    }

    private void InvEditStage_Click(object sender, RoutedEventArgs e)
    {
        int idx = InvStageCombo.SelectedIndex;
        if (idx < 0 || idx >= _app.Project.Stages.Count) return;
        StageEditorDialog.ShowSteppable(_app, idx, Window.GetWindow(this));
    }

    private void InvExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_lastInverseResult == null) return;
        string safeName = WorkspacePaths.SanitizeFileName(_app.Project.Config.Name);
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"{safeName}_InverseBudget_S{_lastInverseResult.StageIndex + 1}.csv"
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        var r = _lastInverseResult;
        var inv = CultureInfo.InvariantCulture;
        static string Fmt(double? v) => v.HasValue && double.IsFinite(v.Value) ? v.Value.ToString("0.###", CultureInfo.InvariantCulture) : "";
        var sb = new StringBuilder();
        sb.AppendLine($"Stage,S{r.StageIndex + 1} {r.StageName.Replace(",", " ")}");
        sb.AppendLine($"CurrentGain_dB,{r.CurrentGainDb.ToString("0.###", inv)},MinAllowedGain_dB,{Fmt(r.MinAllowedGainDb)},MaxAllowedGain_dB,{Fmt(r.MaxAllowedGainDb)}");
        sb.AppendLine($"CurrentNF_dB,{r.CurrentNfDb.ToString("0.###", inv)},MaxAllowedNF_dB,{Fmt(r.MaxAllowedNfDb)}");
        sb.AppendLine($"CurrentOIP3_dBm,{Fmt(r.CurrentOip3Dbm)},MinAllowedOIP3_dBm,{Fmt(r.MinAllowedOip3Dbm)}");
        sb.AppendLine($"CurrentOP1dB_dBm,{Fmt(r.CurrentOp1dbDbm)},MinAllowedOP1dB_dBm,{Fmt(r.MinAllowedOp1dbDbm)}");
        sb.AppendLine();
        sb.AppendLine("StageGain_dB,MaxAllowedNF_dB,MinAllowedOIP3_dBm");
        foreach (var pt in r.FeasibleCurve)
            sb.AppendLine($"{pt.StageGainDb.ToString("0.###", inv)},{Fmt(pt.MaxAllowedNfDb)},{Fmt(pt.MinAllowedOip3Dbm)}");
        if (_lastSegmentBudget is { Count: > 0 } segs)
        {
            sb.AppendLine();
            sb.AppendLine("Segment,Stages,Gain_dB,NFShare_pct,RecNFMax_pct,IP3Share_pct,RecIP3Max_pct,OverBudget");
            foreach (var seg in segs)
                sb.AppendLine($"{seg.SegmentName.Replace(",", " ")},{seg.StageCount},{seg.ActualGainDb.ToString("0.##", inv)},{seg.NfSharePct.ToString("0.#", inv)},{seg.RecommendedNfShareMaxPct.ToString("0.#", inv)},{seg.Iip3SharePct.ToString("0.#", inv)},{seg.RecommendedIip3ShareMaxPct.ToString("0.#", inv)},{(seg.OverBudget ? "YES" : "NO")}");
        }
        File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
        _app.SetStatus(Pick($"已导出反向可行域数据：{Path.GetFileName(dlg.FileName)}", $"Exported inverse budget CSV: {Path.GetFileName(dlg.FileName)}"), State.StatusSeverity.Success);
        _app.NotifyShellMeta();
    }

    private void BuildInverseLimitsCards(StageInverseBudgetResult r)
    {
        InvLimitsHost.Children.Clear();
        var inv = CultureInfo.InvariantCulture;

        void AddRow(string label, string currentStr, string limitStr, bool? pass)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var limTxt = new TextBlock
            {
                Text = limitStr,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            limTxt.SetResourceReference(TextBlock.ForegroundProperty,
                pass == null ? "TextMutedBrush" : (pass.Value ? "SuccessTextBrush" : "DangerTextBrush"));
            DockPanel.SetDock(limTxt, Dock.Right);
            dp.Children.Add(limTxt);

            var lbl = new TextBlock { Text = $"{label}（{Pick("当前", "Now")} {currentStr}）", FontSize = 12 };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            dp.Children.Add(lbl);
            InvLimitsHost.Children.Add(dp);
        }

        string gainLim = (r.MinAllowedGainDb, r.MaxAllowedGainDb) switch
        {
            (double lo, double hi) => string.Format(inv, "{0:+0.00;-0.00;0.00} ~ {1:+0.00;-0.00;0.00} dB", lo, hi),
            (double lo, null) => string.Format(inv, "≥ {0:+0.00;-0.00;0.00} dB", lo),
            (null, double hi) => string.Format(inv, "≤ {0:+0.00;-0.00;0.00} dB", hi),
            _ => Pick("无增益门限", "Unconstrained")
        };
        bool? gainPass = (r.MinAllowedGainDb.HasValue || r.MaxAllowedGainDb.HasValue)
            ? ((!r.MinAllowedGainDb.HasValue || r.CurrentGainDb >= r.MinAllowedGainDb.Value - 1e-6)
                && (!r.MaxAllowedGainDb.HasValue || r.CurrentGainDb <= r.MaxAllowedGainDb.Value + 1e-6))
            : null;
        AddRow(Pick("允许增益范围", "Allowed Gain"), string.Format(inv, "{0:+0.00;-0.00;0.00} dB", r.CurrentGainDb), gainLim, gainPass);

        string nfLim = r.UpstreamNfAlreadyExceedsTarget
            ? Pick("不可行（前级已超标）", "Infeasible (Pre-NF)")
            : (r.MaxAllowedNfDb.HasValue ? string.Format(inv, "≤ {0:F2} dB", r.MaxAllowedNfDb.Value) : Pick("无 NF 门限", "Unconstrained"));
        bool? nfPass = r.UpstreamNfAlreadyExceedsTarget
            ? false
            : (r.MaxAllowedNfDb.HasValue ? r.CurrentNfDb <= r.MaxAllowedNfDb.Value + 1e-6 : null);
        AddRow(Pick("最大允许 NF", "Max Allowed NF"), string.Format(inv, "{0:F2} dB", r.CurrentNfDb), nfLim, nfPass);

        string oip3Cur = r.CurrentOip3Dbm.HasValue ? string.Format(inv, "{0:+0.0;-0.0;0.0} dBm", r.CurrentOip3Dbm.Value) : Pick("理想", "Ideal");
        string oip3Lim = r.UpstreamIip3AlreadyFailsTarget
            ? Pick("不可行（他级已耗尽）", "Infeasible (Others)")
            : (r.MinAllowedOip3Dbm.HasValue ? string.Format(inv, "≥ {0:+0.0;-0.0;0.0} dBm", r.MinAllowedOip3Dbm.Value) : Pick("无 IIP3 门限", "Unconstrained"));
        bool? oip3Pass = r.UpstreamIip3AlreadyFailsTarget
            ? false
            : (r.MinAllowedOip3Dbm.HasValue ? (!r.CurrentOip3Dbm.HasValue || r.CurrentOip3Dbm.Value >= r.MinAllowedOip3Dbm.Value - 1e-6) : null);
        AddRow(Pick("最低要求 OIP3", "Min Allowed OIP3"), oip3Cur, oip3Lim, oip3Pass);

        string op1Cur = r.CurrentOp1dbDbm.HasValue ? string.Format(inv, "{0:+0.0;-0.0;0.0} dBm", r.CurrentOp1dbDbm.Value) : Pick("理想", "Ideal");
        string op1Lim = r.MinAllowedOp1dbDbm.HasValue
            ? string.Format(inv, "≥ {0:+0.0;-0.0;0.0} dBm", r.MinAllowedOp1dbDbm.Value)
            : Pick("无 OP1dB 门限", "Unconstrained");
        bool? op1Pass = r.MinAllowedOp1dbDbm.HasValue
            ? (!r.CurrentOp1dbDbm.HasValue || r.CurrentOp1dbDbm.Value >= r.MinAllowedOp1dbDbm.Value - 1e-6)
            : null;
        AddRow(Pick("最低要求 OP1dB", "Min Allowed OP1dB"), op1Cur, op1Lim, op1Pass);
    }

    private void RenderFeasibleRegionChart(StageInverseBudgetResult r)
    {
        var inv = CultureInfo.InvariantCulture;
        var curve = r.FeasibleCurve;
        var xLabels = curve.Select(p => string.Format(inv, "{0:+0.#;-0.#;0}", p.StageGainDb)).ToList();
        var xTips = curve.Select(p => string.Format(inv, "Gain {0:+0.00;-0.00;0.00} dB", p.StageGainDb)).ToList();

        var series = new List<ChartSeries>();
        var nfVals = curve.Select(p => p.MaxAllowedNfDb is double v && double.IsFinite(v) ? (double?)Math.Clamp(v, 0.0, 40.0) : null).ToList();
        if (nfVals.Any(v => v.HasValue))
        {
            series.Add(new ChartSeries
            {
                Name = Pick("最大允许 NF 边界（绿色阴影内可行）", "Max Allowed NF Boundary (Feasible Below)"),
                Unit = "dB",
                Color = Color.FromRgb(16, 185, 129),
                FillArea = true,
                Marker = ChartMarkerShape.None,
                ShowValues = false,
                Values = nfVals
            });
        }

        var oip3Vals = curve.Select(p => p.MinAllowedOip3Dbm is double v && double.IsFinite(v) ? (double?)Math.Clamp(v, -20.0, 70.0) : null).ToList();
        bool hasOip3 = oip3Vals.Any(v => v.HasValue);
        if (hasOip3)
        {
            series.Add(new ChartSeries
            {
                Name = Pick("最低要求 OIP3 (右轴 dBm)", "Min Allowed OIP3 (Right dBm)"),
                Unit = "dBm",
                Color = Color.FromRgb(245, 158, 11),
                Dashed = true,
                Marker = ChartMarkerShape.None,
                ShowValues = false,
                UseRightAxis = true,
                Values = oip3Vals
            });
        }

        // Locate nearest X index to CurrentGainDb for the current operating point annotation
        int nearestIdx = 0;
        double bestDist = double.PositiveInfinity;
        for (int i = 0; i < curve.Count; i++)
        {
            double d = Math.Abs(curve[i].StageGainDb - r.CurrentGainDb);
            if (d < bestDist) { bestDist = d; nearestIdx = i; }
        }

        var annotations = new List<ChartPointAnnotation>
        {
            new()
            {
                XIndex = nearestIdx,
                YValue = r.CurrentNfDb,
                Badge = Pick($"当前 S{r.StageIndex + 1}", $"Now S{r.StageIndex + 1}"),
                TooltipDetail = string.Format(inv, "Gain {0:+0.00;-0.00;0.00} dB · NF {1:F2} dB", r.CurrentGainDb, r.CurrentNfDb),
                Color = r.CurrentPointFeasible ? Color.FromRgb(2, 132, 199) : Color.FromRgb(220, 38, 38),
                Icon = r.CurrentPointFeasible ? ChartAnnotationIcon.Circle : ChartAnnotationIcon.WarningTriangle,
                ShadeColumn = true
            }
        };

        var refLines = new List<ChartReferenceLine>
        {
            new()
            {
                Value = r.CurrentNfDb,
                Label = Pick($"当前 NF {r.CurrentNfDb:F2} dB", $"Current NF {r.CurrentNfDb:F2} dB"),
                Color = Color.FromRgb(2, 132, 199)
            }
        };

        InverseRegionChart.SetLineChart(
            title: Pick($"S{r.StageIndex + 1} {r.StageName} — 增益 / 噪声系数可行域", $"S{r.StageIndex + 1} {r.StageName} — Gain vs NF Feasible Region"),
            yUnit: "dB",
            xLabels: xLabels,
            series: series,
            referenceLines: refLines,
            pointAnnotations: annotations,
            showPointValues: false,
            rightYUnit: hasOip3 ? "dBm" : null,
            xAxisTitle: Pick("单级增益 Gain (dB)", "Stage Gain (dB)"),
            xTooltipLabels: xTips,
            yMinOverride: 0.0);
    }

    private void BuildSegmentBudgetList(List<SegmentBudgetRow> rows)
    {
        SegmentBudgetHost.Children.Clear();
        var inv = CultureInfo.InvariantCulture;
        foreach (var seg in rows)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };
            card.SetResourceReference(Border.BackgroundProperty, seg.OverBudget ? "WarningSoftBrush" : "GlassSubtleBrush");
            card.SetResourceReference(Border.BorderBrushProperty, seg.OverBudget ? "WarningBorderBrush" : "HairlineBrush");

            var sp = new StackPanel();
            var top = new DockPanel();
            var stat = new TextBlock
            {
                Text = string.Format(inv, "G {0:+0.0;-0.0;0.0} dB · NF {1:F0}% · IIP3 {2:F0}%", seg.ActualGainDb, seg.NfSharePct, seg.Iip3SharePct),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold
            };
            stat.SetResourceReference(TextBlock.ForegroundProperty, seg.OverBudget ? "WarningTextBrush" : "AccentTextBrush");
            DockPanel.SetDock(stat, Dock.Right);
            top.Children.Add(stat);

            var name = new TextBlock
            {
                Text = $"{seg.SegmentName} ({seg.StageCount})",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold
            };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            top.Children.Add(name);
            sp.Children.Add(top);

            var guide = new TextBlock
            {
                Text = seg.Guidance,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            };
            guide.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            sp.Children.Add(guide);

            card.Child = sp;
            SegmentBudgetHost.Children.Add(card);
        }
    }
}
