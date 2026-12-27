using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RFPlanner.Core.Engines;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class VerificationCenterView
{
    private TradeStudyResult? _lastTradeStudy;

    private TradeStudyWeights ResolveSelectedWeights() => TradeWeightCombo.SelectedIndex switch
    {
        1 => new TradeStudyWeights { RfPerfWeight = 0.70, ComplianceWeight = 0.20, SwapcWeight = 0.10 },
        2 => new TradeStudyWeights { RfPerfWeight = 0.25, ComplianceWeight = 0.60, SwapcWeight = 0.15 },
        3 => new TradeStudyWeights { RfPerfWeight = 0.25, ComplianceWeight = 0.25, SwapcWeight = 0.50 },
        _ => new TradeStudyWeights { RfPerfWeight = 0.45, ComplianceWeight = 0.35, SwapcWeight = 0.20 }
    };

    private void RefreshTradeStudy()
    {
        // 1. Baseline diff card
        var delta = _app.GetBaselineDelta();
        VarClearBaselineBtn.IsEnabled = delta != null;
        if (delta == null)
        {
            BaselineDiffTitle.Text = Pick("设计基线未钉选", "No Design Baseline Pinned");
            BaselineDiffDetail.Text = Pick(
                "点击“钉选当前为设计基线”后，修改任意器件/衰减/拓扑都会在此处及级联 KPI 卡片实时显示 ΔGain / ΔNF / ΔIIP3 / ΔOP1dB / ΔBOM / ΔDC。",
                "Click 'Pin Current as Baseline' to track live ΔGain / ΔNF / ΔIIP3 / ΔOP1dB / ΔBOM / ΔDC here and on Cascade KPI cards.");
        }
        else
        {
            var inv = CultureInfo.InvariantCulture;
            BaselineDiffTitle.Text = Pick($"对比基线：{delta.BaselineName}", $"Comparing vs Baseline: {delta.BaselineName}");
            string ipPart = delta.DeltaIip3Db.HasValue
                ? string.Format(inv, "ΔIIP3 {0:+0.00;-0.00;0.00} dB", delta.DeltaIip3Db.Value)
                : (delta.DeltaOip3Db.HasValue ? string.Format(inv, "ΔOIP3 {0:+0.00;-0.00;0.00} dB", delta.DeltaOip3Db.Value) : "ΔIP3 —");
            string op1Part = delta.DeltaOp1dbDb.HasValue
                ? string.Format(inv, "ΔOP1dB {0:+0.00;-0.00;0.00} dB", delta.DeltaOp1dbDb.Value)
                : "ΔOP1dB —";
            string evmPart = delta.DeltaEvmPct.HasValue
                ? string.Format(inv, " · ΔEVM {0:+0.00;-0.00;0.00}%", delta.DeltaEvmPct.Value)
                : "";
            BaselineDiffDetail.Text = string.Format(inv,
                "ΔGain {0:+0.00;-0.00;0.00} dB · ΔNF {1:+0.00;-0.00;0.00} dB · {2} · {3}{4} · ΔDC {5:+0.00;-0.00;0.00} W · ΔBOM {6:+0.0;-0.0;0.0}",
                delta.DeltaGainDb, delta.DeltaNfDb, ipPart, op1Part, evmPart, delta.DeltaDcPowerW, delta.DeltaBomCost);
        }

        // 2. Multi-architecture trade study comparison table
        var res = _app.EvaluateTradeStudy(ResolveSelectedWeights());
        _lastTradeStudy = res;
        TradeSummaryText.Text = res.SummaryNote;
        BuildTradeStudyTable(res);
    }

    private void BuildTradeStudyTable(TradeStudyResult res)
    {
        TradeTableHost.Children.Clear();
        var inv = CultureInfo.InvariantCulture;

        string[] headers =
        [
            Pick("方案名称", "Variant"),
            Pick("级数/混频", "Stg/Mix"),
            Pick("总增益", "Gain"),
            "NF",
            "IIP3 / OIP3",
            "OP1dB",
            Pick("角点通过", "Corners"),
            Pick("最差裕量", "Worst"),
            Pick("功耗", "DC"),
            "BOM",
            Pick("成熟度", "Maturity"),
            Pick("评分", "Score"),
            Pick("操作", "Actions")
        ];
        double[] widths = [170, 68, 72, 66, 84, 72, 70, 76, 66, 66, 64, 60, 150];

        var grid = new Grid();
        for (int c = 0; c < widths.Length; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[c]) });

        // Header row
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
        var hdrBg = new Border { BorderThickness = new Thickness(0, 0, 0, 1) };
        hdrBg.SetResourceReference(Border.BackgroundProperty, "TableHeaderBrush");
        hdrBg.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
        Grid.SetRow(hdrBg, 0);
        Grid.SetColumnSpan(hdrBg, headers.Length);
        grid.Children.Add(hdrBg);

        for (int c = 0; c < headers.Length; c++)
        {
            var tb = new TextBlock
            {
                Text = headers[c],
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = c == 0 || c == headers.Length - 1 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                Margin = new Thickness(6, 0, 6, 0)
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            Grid.SetRow(tb, 0);
            Grid.SetColumn(tb, c);
            grid.Children.Add(tb);
        }

        for (int r = 0; r < res.Rows.Count; r++)
        {
            var row = res.Rows[r];
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });

            var rowBg = new Border { BorderThickness = new Thickness(0, 0, 0, 1) };
            rowBg.SetResourceReference(Border.BackgroundProperty, row.IsActive ? "AccentSoftBrush" : "TransparentBrush");
            rowBg.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
            Grid.SetRow(rowBg, r + 1);
            Grid.SetColumnSpan(rowBg, headers.Length);
            grid.Children.Add(rowBg);

            string ipText = row.Direction == RFPlanner.Core.Models.ChainDirection.Transmit
                ? (row.TotalOip3Dbm.HasValue ? string.Format(inv, "{0:+0.0;-0.0;0.0}", row.TotalOip3Dbm.Value) : "—")
                : (row.TotalIip3Dbm.HasValue ? string.Format(inv, "{0:+0.0;-0.0;0.0}", row.TotalIip3Dbm.Value) : "—");
            string op1Text = row.TotalOp1dbDbm.HasValue ? string.Format(inv, "{0:+0.0;-0.0;0.0}", row.TotalOp1dbDbm.Value) : "—";
            string worstText = double.IsFinite(row.WorstCornerMarginDb)
                ? string.Format(inv, "{0:+0.0;-0.0;0.0} dB", row.WorstCornerMarginDb)
                : "—";
            string nameBadge = (row.IsActive ? "● " : "") + row.Name + (row.VariantId == res.RecommendedVariantId ? " ★" : "");

            string[] cells =
            [
                nameBadge,
                $"{row.StageCount} / {row.MixerCount}",
                string.Format(inv, "{0:+0.0;-0.0;0.0} dB", row.TotalGainDb),
                string.Format(inv, "{0:F2} dB", row.TotalNfDb),
                ipText,
                op1Text,
                string.Format(inv, "{0:F0}%", row.CompliancePassRatePct),
                worstText,
                string.Format(inv, "{0:F2} W", row.TotalDcPowerW),
                string.Format(inv, "{0:F0}", row.TotalBomCost),
                string.Format(inv, "{0:F0}%", row.MaturityPct),
                string.Format(inv, "{0:F1}", row.CompositeScore)
            ];

            for (int c = 0; c < cells.Length; c++)
            {
                var tb = new TextBlock
                {
                    Text = cells[c],
                    FontSize = 12,
                    FontWeight = (c == 0 || c == cells.Length - 1) ? FontWeights.Bold : FontWeights.Normal,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = c == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(6, 0, 6, 0)
                };
                string fgKey = c == 7
                    ? (row.CompliancePassed ? "SuccessTextBrush" : "DangerTextBrush")
                    : (c == cells.Length - 1 && row.VariantId == res.RecommendedVariantId ? "AccentTextBrush" : "TextPrimaryBrush");
                tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
                Grid.SetRow(tb, r + 1);
                Grid.SetColumn(tb, c);
                grid.Children.Add(tb);
            }

            // Action buttons (Activate / Delete)
            var actPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
            var captured = row;
            if (!row.IsActive && _app.Project.Variants is { Count: > 1 })
            {
                var swBtn = new Button
                {
                    Content = Pick("切换", "Activate"),
                    Style = (Style)FindResource("MiniPillButton"),
                    Padding = new Thickness(8, 2, 8, 2),
                    Margin = new Thickness(0, 0, 4, 0)
                };
                swBtn.Click += (_, _) => _app.SwitchVariant(captured.VariantId);
                actPanel.Children.Add(swBtn);
            }
            if (_app.Project.Variants is { Count: > 1 })
            {
                var delBtn = new Button
                {
                    Content = Pick("删除", "Delete"),
                    Style = (Style)FindResource("MiniPillButton"),
                    Padding = new Thickness(8, 2, 8, 2)
                };
                delBtn.Click += (_, _) => _app.DeleteVariant(captured.VariantId);
                actPanel.Children.Add(delBtn);
            }
            Grid.SetRow(actPanel, r + 1);
            Grid.SetColumn(actPanel, headers.Length - 1);
            grid.Children.Add(actPanel);
        }

        TradeTableHost.Children.Add(grid);
    }

    private void VarClone_Click(object sender, RoutedEventArgs e) => _app.CloneCurrentAsVariant();

    private void VarPinBaseline_Click(object sender, RoutedEventArgs e) => _app.PinBaseline();

    private void VarClearBaseline_Click(object sender, RoutedEventArgs e) => _app.ClearBaseline();

    private void TradeWeight_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && IsLoaded && _app.VerifyCenterSubTab == 1) RefreshTradeStudy();
    }

    private void TradeExportHtml_Click(object sender, RoutedEventArgs e)
    {
        if (_lastTradeStudy == null) return;
        var dlg = new SaveFileDialog
        {
            Filter = "HTML (*.html)|*.html",
            FileName = $"{_app.Project.Config.Name}_TradeStudy.html"
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        string html = $"<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>RFPlanner Trade Study</title><style>body{{font-family:'Segoe UI','Microsoft YaHei',sans-serif;padding:24px;color:#0f172a;}}table{{border-collapse:collapse;width:100%;font-size:13px;}}th,td{{border:1px solid #cbd5e1;padding:6px 10px;text-align:right;}}th:first-child,td:first-child{{text-align:left;}}th{{background:#0f4c81;color:#fff;}}</style></head><body><h2>{_app.Project.Config.Name} — Trade Study</h2><p>{_lastTradeStudy.SummaryNote}</p>{TradeStudyEngine.BuildTradeStudyHtmlTable(_lastTradeStudy)}</body></html>";
        File.WriteAllText(dlg.FileName, html, new UTF8Encoding(false));
        _app.SetStatus(Pick($"已导出方案比选表：{Path.GetFileName(dlg.FileName)}", $"Exported trade study: {Path.GetFileName(dlg.FileName)}"), State.StatusSeverity.Success);
        _app.NotifyShellMeta();
    }
}
