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
        BaselineDiffAccentBar.SetResourceReference(Border.BackgroundProperty, delta != null ? "NavIndicatorBrush" : "DividerBrush");
        if (delta == null)
        {
            BaselineDiffTitle.Text = Pick("设计基线未钉选", "No Design Baseline Pinned");
            BaselineDiffDetail.Text = Pick(
                "点击「钉选当前为设计基线」后，修改任意器件或拓扑将实时显示 ΔGain / ΔNF / ΔIIP3 / ΔOP1dB / ΔDC / ΔBOM。",
                "Click 'Pin Current as Baseline' to track live ΔGain / ΔNF / ΔIIP3 / ΔOP1dB / ΔDC / ΔBOM.");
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

        // 2. Multi-architecture trade study comparison table (cached; async when multi-variant recompute runs in live UI)
        var weights = ResolveSelectedWeights();
        if (IsLoaded && (_app.Project.Variants?.Count ?? 0) >= 2)
        {
            int gen = ++_tradeLoadGen;
            var task = _app.EvaluateTradeStudyAsync(weights);
            if (task.IsCompletedSuccessfully)
            {
                ApplyTradeStudyResult(task.Result);
            }
            else
            {
                TradeSummaryText.Text = Pick("正在计算多架构比选…", "Computing multi-architecture trade study…");
                _ = task.ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully)
                        Dispatcher.BeginInvoke(() => { if (gen == _tradeLoadGen) ApplyTradeStudyResult(t.Result); });
                });
            }
        }
        else
        {
            ApplyTradeStudyResult(_app.EvaluateTradeStudy(weights));
        }
    }

    private int _tradeLoadGen;

    private void ApplyTradeStudyResult(TradeStudyResult res)
    {
        _lastTradeStudy = res;
        TradeSummaryText.Text = res.SummaryNote;
        BuildTradeStudyTable(res);
        RenderTradeCompareChart(res);
    }

    private void RenderTradeCompareChart(TradeStudyResult res)
    {
        var items = new List<Controls.BarCategoryItem>();
        foreach (var row in res.Rows)
        {
            items.Add(new Controls.BarCategoryItem
            {
                Label = row.IsActive ? $"● {row.Name}" : row.Name,
                ValueA = Math.Round(row.CompositeScore, 1),
                ValueB = Math.Round(row.CompliancePassRatePct, 1),
                SubLabel = $"G {row.TotalGainDb:+0.0;-0.0;0.0} dB · NF {row.TotalNfDb:F2} dB · DC {row.TotalDcPowerW:F2} W"
            });
        }
        TradeCompareChart.SetGroupedBarChart(
            title: Pick("架构方案综合评分 vs 角点通过率对比", "Variant Composite Score vs Corner Pass Rate"),
            yUnit: "%",
            items: items,
            labelA: Pick("综合评分 (0-100)", "Composite Score"),
            colorA: System.Windows.Media.Color.FromRgb(0x02, 0x84, 0xC7),
            labelB: Pick("角点通过率 (%)", "Corner Pass Rate (%)"),
            colorB: System.Windows.Media.Color.FromRgb(0x10, 0xB9, 0x81),
            showPointValues: true);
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
        (double Val, bool IsStar, double MinW)[] cols =
        [
            (1.65, true, 152), (0.72, true, 64), (0.82, true, 72), (0.74, true, 66),
            (0.92, true, 82), (0.80, true, 70), (0.76, true, 68), (0.88, true, 78),
            (0.74, true, 66), (0.68, true, 58), (0.72, true, 62), (0.66, true, 58),
            (1.45, true, 158)
        ];

        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
        for (int c = 0; c < cols.Length; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = cols[c].IsStar ? new GridLength(cols[c].Val, GridUnitType.Star) : new GridLength(cols[c].Val),
                MinWidth = cols[c].MinW
            });

        // Header row
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
        var hdrBg = new Border { BorderThickness = new Thickness(0, 0, 0, 1) };
        hdrBg.SetResourceReference(Border.BackgroundProperty, "TableHeaderBrush");
        hdrBg.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
        Grid.SetRow(hdrBg, 0);
        Grid.SetColumnSpan(hdrBg, headers.Length);
        grid.Children.Add(hdrBg);

        for (int c = 0; c < headers.Length; c++)
        {
            var tb = new TextBlock
            {
                Text = headers[c],
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = c == 0 || c == headers.Length - 1 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                Margin = new Thickness(6, 0, 6, 0)
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            Grid.SetRow(tb, 0);
            Grid.SetColumn(tb, c);
            grid.Children.Add(tb);
        }

        // Compute best-in-column values when comparing >= 2 variants
        bool highlightBest = res.Rows.Count >= 2;
        double bestGain = highlightBest ? res.Rows.Max(x => x.TotalGainDb) : double.NaN;
        double bestNf = highlightBest ? res.Rows.Min(x => x.TotalNfDb) : double.NaN;
        double bestIp3 = highlightBest ? res.Rows.Select(x => x.Direction == RFPlanner.Core.Models.ChainDirection.Transmit ? x.TotalOip3Dbm : x.TotalIip3Dbm).Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(double.NaN).Max() : double.NaN;
        double bestOp1 = highlightBest ? res.Rows.Where(x => x.TotalOp1dbDbm.HasValue).Select(x => x.TotalOp1dbDbm!.Value).DefaultIfEmpty(double.NaN).Max() : double.NaN;
        double bestPass = highlightBest ? res.Rows.Max(x => x.CompliancePassRatePct) : double.NaN;
        double bestWorst = highlightBest ? res.Rows.Where(x => double.IsFinite(x.WorstCornerMarginDb)).Select(x => x.WorstCornerMarginDb).DefaultIfEmpty(double.NaN).Max() : double.NaN;
        double bestDc = highlightBest ? res.Rows.Min(x => x.TotalDcPowerW) : double.NaN;
        double bestBom = highlightBest ? res.Rows.Min(x => x.TotalBomCost) : double.NaN;
        double bestScore = highlightBest ? res.Rows.Max(x => x.CompositeScore) : double.NaN;

        for (int r = 0; r < res.Rows.Count; r++)
        {
            var row = res.Rows[r];
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });

            var rowBg = new Border { BorderThickness = new Thickness(0, 0, 0, 1) };
            rowBg.Background = System.Windows.Media.Brushes.Transparent;
            rowBg.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
            Grid.SetRow(rowBg, r + 1);
            Grid.SetColumnSpan(rowBg, headers.Length);
            grid.Children.Add(rowBg);

            if (row.IsActive)
            {
                var actBar = new Border { Width = 3, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4), CornerRadius = new CornerRadius(1.5) };
                actBar.SetResourceReference(Border.BackgroundProperty, "NavIndicatorBrush");
                Grid.SetRow(actBar, r + 1);
                Grid.SetColumn(actBar, 0);
                grid.Children.Add(actBar);
            }

            double? ipVal = row.Direction == RFPlanner.Core.Models.ChainDirection.Transmit ? row.TotalOip3Dbm : row.TotalIip3Dbm;
            string ipText = ipVal.HasValue ? string.Format(inv, "{0:+0.0;-0.0;0.0}", ipVal.Value) : "—";
            string op1Text = row.TotalOp1dbDbm.HasValue ? string.Format(inv, "{0:+0.0;-0.0;0.0}", row.TotalOp1dbDbm.Value) : "—";
            string worstText = double.IsFinite(row.WorstCornerMarginDb)
                ? string.Format(inv, "{0:+0.0;-0.0;0.0} dB", row.WorstCornerMarginDb)
                : "—";
            string nameBadge = row.Name + (row.VariantId == res.RecommendedVariantId ? " ★" : "") + (row.IsActive ? Pick(" · 当前", " · Active") : "");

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

            bool IsColBest(int col) => highlightBest && col switch
            {
                2 => Math.Abs(row.TotalGainDb - bestGain) < 0.05,
                3 => Math.Abs(row.TotalNfDb - bestNf) < 0.01,
                4 => ipVal.HasValue && double.IsFinite(bestIp3) && Math.Abs(ipVal.Value - bestIp3) < 0.05,
                5 => row.TotalOp1dbDbm.HasValue && double.IsFinite(bestOp1) && Math.Abs(row.TotalOp1dbDbm.Value - bestOp1) < 0.05,
                6 => Math.Abs(row.CompliancePassRatePct - bestPass) < 0.5,
                7 => double.IsFinite(row.WorstCornerMarginDb) && double.IsFinite(bestWorst) && Math.Abs(row.WorstCornerMarginDb - bestWorst) < 0.05,
                8 => Math.Abs(row.TotalDcPowerW - bestDc) < 0.01,
                9 => Math.Abs(row.TotalBomCost - bestBom) < 0.5,
                11 => Math.Abs(row.CompositeScore - bestScore) < 0.05,
                _ => false
            };

            for (int c = 0; c < cells.Length; c++)
            {
                bool isBest = IsColBest(c);
                var tb = new TextBlock
                {
                    Text = cells[c],
                    FontSize = 12,
                    FontWeight = (c == 0 || c == cells.Length - 1 || isBest) ? FontWeights.Bold : FontWeights.Normal,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = c == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                System.Windows.Documents.Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
                string fgKey = c == 7
                    ? (row.CompliancePassed ? "SuccessTextBrush" : "DangerTextBrush")
                    : (c == cells.Length - 1 && row.VariantId == res.RecommendedVariantId ? "AccentTextBrush" : "TextPrimaryBrush");
                tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);

                var cellWrap = new Border
                {
                    Padding = new Thickness(c == 0 && row.IsActive ? 10 : 6, 0, 6, 2),
                    BorderThickness = isBest ? new Thickness(0, 0, 0, 2) : new Thickness(0),
                    HorizontalAlignment = c == 0 ? HorizontalAlignment.Stretch : HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = tb
                };
                if (isBest) cellWrap.SetResourceReference(Border.BorderBrushProperty, "SuccessBrush");
                Grid.SetRow(cellWrap, r + 1);
                Grid.SetColumn(cellWrap, c);
                grid.Children.Add(cellWrap);
            }

            // Action buttons (clean GhostButton row actions)
            var actPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
            var captured = row;
            if (!row.IsActive && _app.Project.Variants is { Count: > 1 })
            {
                var swBtn = new Button
                {
                    Content = Pick("切换", "Activate"),
                    Style = (Style)FindResource("GhostButton"),
                    Height = 24,
                    Padding = new Thickness(7, 0, 7, 0),
                    Margin = new Thickness(0, 0, 2, 0)
                };
                swBtn.Click += (_, _) => _app.SwitchVariant(captured.VariantId);
                actPanel.Children.Add(swBtn);
            }
            if (_app.Project.Variants is { Count: > 0 })
            {
                var renBtn = new Button
                {
                    Content = Pick("重命名", "Rename"),
                    Style = (Style)FindResource("GhostButton"),
                    Height = 24,
                    Padding = new Thickness(7, 0, 7, 0),
                    Margin = new Thickness(0, 0, 2, 0)
                };
                renBtn.Click += (_, _) => PromptRenameVariant(captured.VariantId, captured.Name);
                actPanel.Children.Add(renBtn);
            }
            if (_app.Project.Variants is { Count: > 1 })
            {
                var delBtn = new Button
                {
                    Content = Pick("删除", "Delete"),
                    Style = (Style)FindResource("GhostButton"),
                    Height = 24,
                    Padding = new Thickness(7, 0, 7, 0)
                };
                delBtn.SetResourceReference(Button.ForegroundProperty, "DangerTextBrush");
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

    private void PromptRenameVariant(string variantId, string currentName)
    {
        var owner = Window.GetWindow(this);
        var dlg = new Window
        {
            Title = Pick("重命名架构方案", "Rename Architecture Variant"),
            Width = 360,
            Height = 148,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Owner = owner
        };
        dlg.SetResourceReference(Window.BackgroundProperty, "BgCanvasBrush");
        var root = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
        var tb = new TextBox { Text = currentName, Margin = new Thickness(0, 0, 0, 12) };
        var btnBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var okBtn = new Button { Content = Pick("确定", "OK"), Style = (Style)FindResource("AccentButton"), Padding = new Thickness(14, 4, 14, 4), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancelBtn = new Button { Content = Pick("取消", "Cancel"), Style = (Style)FindResource("MiniPillButton"), Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
        okBtn.Click += (_, _) => { dlg.DialogResult = true; dlg.Close(); };
        btnBar.Children.Add(okBtn);
        btnBar.Children.Add(cancelBtn);
        root.Children.Add(tb);
        root.Children.Add(btnBar);
        dlg.Content = root;
        dlg.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(tb.Text))
            _app.RenameVariant(variantId, tb.Text);
    }

    private void TradeExportHtml_Click(object sender, RoutedEventArgs e)
    {
        if (_lastTradeStudy == null) return;
        string safeName = RFPlanner.Core.Storage.WorkspacePaths.SanitizeFileName(_app.Project.Config.Name);
        var dlg = new SaveFileDialog
        {
            InitialDirectory = RFPlanner.Core.Storage.WorkspacePaths.ExportsDir(),
            Filter = "HTML (*.html)|*.html",
            FileName = $"{safeName}_TradeStudy.html"
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        string escTitle = System.Net.WebUtility.HtmlEncode(_app.Project.Config.Name);
        string escNote = System.Net.WebUtility.HtmlEncode(_lastTradeStudy.SummaryNote);
        string html = $"<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>RFPlanner Trade Study</title><style>body{{font-family:'Segoe UI','Microsoft YaHei',sans-serif;padding:24px;color:#0f172a;}}table{{border-collapse:collapse;width:100%;font-size:13px;}}th,td{{border:1px solid #cbd5e1;padding:6px 10px;text-align:right;}}th:first-child,td:first-child{{text-align:left;}}th{{background:#0f4c81;color:#fff;}}</style></head><body><h2>{escTitle} — Trade Study</h2><p>{escNote}</p>{TradeStudyEngine.BuildTradeStudyHtmlTable(_lastTradeStudy)}</body></html>";
        File.WriteAllText(dlg.FileName, html, new UTF8Encoding(false));
        _app.SetStatus(Pick($"已导出方案比选表：{Path.GetFileName(dlg.FileName)}", $"Exported trade study: {Path.GetFileName(dlg.FileName)}"), State.StatusSeverity.Success);
        _app.NotifyShellMeta();
    }
}
