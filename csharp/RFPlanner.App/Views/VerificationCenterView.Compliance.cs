using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RFPlanner.Core.Engines;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class VerificationCenterView
{
    private ComplianceMatrixConfig BuildComplianceConfig()
    {
        int n = 9;
        if (CompFreqCountCombo.SelectedItem is ComboBoxItem cbi && int.TryParse(cbi.Tag?.ToString(), out int parsed))
            n = parsed;
        return new ComplianceMatrixConfig
        {
            FreqSampleCount = n,
            IncludeAllStates = CompAllStatesChk.IsChecked == true,
            AutoTrackFilterBanks = CompAutoSfbChk.IsChecked == true
        };
    }

    private void RefreshComplianceMatrix()
    {
        var res = _app.GetCachedComplianceMatrix(BuildComplianceConfig());
        _lastCompliance = res;

        bool ok = res.OverallPassed;
        CompPassBadge.SetResourceReference(Border.BackgroundProperty, ok ? "SuccessSoftBrush" : "DangerSoftBrush");
        CompPassBadge.SetResourceReference(Border.BorderBrushProperty, ok ? "SuccessBorderBrush" : "DangerBorderBrush");
        CompPassBadgeText.SetResourceReference(TextBlock.ForegroundProperty, ok ? "SuccessTextBrush" : "DangerTextBrush");
        CompPassBadgeText.Text = Pick(
            $"通过率 {res.PassRatePct:F0}% · 通过 {res.PassCount} / 紧 {res.TightCount} / 败 {res.FailCount}",
            $"Pass {res.PassRatePct:F0}% · {res.PassCount} Pass / {res.TightCount} Tight / {res.FailCount} Fail");
        CompJumpWorstBtn.IsEnabled = res.GlobalWorstCell != null && res.GlobalWorstCell.IsFeasible;
        CompRestorePointBtn.Visibility = _app.HasPreJumpCorner ? Visibility.Visible : Visibility.Collapsed;

        BuildHeatmapGrid(res);
        BuildWorstMetricsList(res);
        BuildFlatnessList(res);
    }

    private void BuildHeatmapGrid(ComplianceMatrixResult res)
    {
        HeatmapHost.Children.Clear();
        if (res.Cells.Count == 0 || res.FreqPointsMhz.Count == 0) return;

        var inv = CultureInfo.InvariantCulture;
        int fCount = res.FreqPointsMhz.Count;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });
        for (int c = 0; c < fCount; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });

        // Header row: frequencies
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var cornerHdr = new TextBlock
        {
            Text = Pick("工况 · 温度 \\ 频点", "State · Temp \\ Freq"),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(4, 2, 6, 6),
            VerticalAlignment = VerticalAlignment.Center
        };
        cornerHdr.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        Grid.SetRow(cornerHdr, 0);
        Grid.SetColumn(cornerHdr, 0);
        grid.Children.Add(cornerHdr);

        for (int c = 0; c < fCount; c++)
        {
            double f = res.FreqPointsMhz[c];
            var fTxt = new TextBlock
            {
                Text = f >= 1000.0 ? string.Format(inv, "{0:0.##}G", f / 1000.0) : string.Format(inv, "{0:0.#}M", f),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(2, 2, 2, 6)
            };
            fTxt.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            Grid.SetRow(fTxt, 0);
            Grid.SetColumn(fTxt, c + 1);
            grid.Children.Add(fTxt);
        }

        // Data rows: actual (State x Temp) pairs present in res.Cells
        var lookup = res.Cells.ToDictionary(x => (x.StateIndex, x.TempC, x.FreqMhz));
        var rowKeys = res.Cells
            .Select(x => (x.StateIndex, x.StateName, x.TempC))
            .Distinct()
            .ToList();
        int rowIdx = 1;
        foreach (var (sIdx, sName, tempC) in rowKeys)
        {
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
                var rowLbl = new TextBlock
                {
                    Text = $"{sName} · {tempC:0}°C",
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(4, 0, 6, 0),
                    ToolTip = $"{sName} @ {tempC:0}°C"
                };
                rowLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                Grid.SetRow(rowLbl, rowIdx);
                Grid.SetColumn(rowLbl, 0);
                grid.Children.Add(rowLbl);

                for (int c = 0; c < fCount; c++)
                {
                    double f = res.FreqPointsMhz[c];
                    if (!lookup.TryGetValue((sIdx, tempC, f), out var cell)) continue;

                    string bgKey = cell.Status switch
                    {
                        ComplianceStatus.Pass => "SuccessSoftBrush",
                        ComplianceStatus.Tight => "WarningSoftBrush",
                        _ => "DangerSoftBrush"
                    };
                    string bdKey = cell.Status switch
                    {
                        ComplianceStatus.Pass => "SuccessBorderBrush",
                        ComplianceStatus.Tight => "WarningBorderBrush",
                        _ => "DangerBorderBrush"
                    };
                    string fgKey = cell.Status switch
                    {
                        ComplianceStatus.Pass => "SuccessTextBrush",
                        ComplianceStatus.Tight => "WarningTextBrush",
                        _ => "DangerTextBrush"
                    };

                    var border = new Border
                    {
                        CornerRadius = new CornerRadius(5),
                        BorderThickness = new Thickness(1),
                        Margin = new Thickness(2),
                        Cursor = cell.IsFeasible ? Cursors.Hand : Cursors.Arrow,
                        ToolTip = BuildCellTooltip(cell)
                    };
                    border.SetResourceReference(Border.BackgroundProperty, bgKey);
                    border.SetResourceReference(Border.BorderBrushProperty, bdKey);

                    string label = !cell.IsFeasible
                        ? "N/A"
                        : (cell.WorstMarginDb >= 90.0 ? "OK" : string.Format(inv, "{0:+0.0;-0.0;0.0}", cell.WorstMarginDb));
                    var tb = new TextBlock
                    {
                        Text = label,
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
                    border.Child = tb;

                    if (cell.IsFeasible)
                    {
                        var captured = cell;
                        border.MouseLeftButtonUp += (_, _) =>
                            _app.JumpToComplianceCorner(captured.StateIndex, captured.TempC, captured.InputFreqMhz, CompAutoSfbChk.IsChecked == true);
                    }

                    Grid.SetRow(border, rowIdx);
                    Grid.SetColumn(border, c + 1);
                    grid.Children.Add(border);
                }
                rowIdx++;
        }
        HeatmapHost.Children.Add(grid);
    }

    private static string BuildCellTooltip(ComplianceCornerCell c)
    {
        if (!c.IsFeasible) return $"{c.StateName} · {c.TempC:0}°C · {CascadeEngine.FormatFreq(c.FreqMhz)}\n{c.WorstMetricName}";
        var inv = CultureInfo.InvariantCulture;
        string bandTag = string.IsNullOrEmpty(c.BandRuleName) ? "" : $" [{c.BandRuleName}]";
        string header = $"{c.StateName} · {c.TempC:0}°C · {CascadeEngine.FormatFreq(c.FreqMhz)}{bandTag}";
        string vals = string.Format(inv, "G {0:+0.00;-0.00;0.00} dB · NF {1:F2} dB · Pout {2:+0.0;-0.0;0.0} dBm",
            c.GainDb, c.NfDb, c.OutputPowerDbm);
        string worst = Pick($"瓶颈指标：{c.WorstMetricName}（裕量 {c.WorstMarginDb:+0.00;-0.00;0.00} dB）\n点击跳转至该角点",
            $"Bottleneck: {c.WorstMetricName} (Margin {c.WorstMarginDb:+0.00;-0.00;0.00} dB)\nClick to jump to this corner");
        return $"{header}\n{vals}\n{worst}";
    }

    private void BuildWorstMetricsList(ComplianceMatrixResult res)
    {
        WorstMetricsHost.Children.Clear();
        if (res.WorstByMetric.Count == 0)
        {
            var empty = new TextBlock { Text = Pick("尚未配置系统规格门限（可在“系统设置”配置）", "No system spec targets configured (open System Settings)"), FontSize = 12 };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            WorstMetricsHost.Children.Add(empty);
            return;
        }

        var inv = CultureInfo.InvariantCulture;
        foreach (var w in res.WorstByMetric)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 6),
                Cursor = Cursors.Hand
            };
            card.SetResourceReference(Border.BackgroundProperty, w.Passed ? "GlassSubtleBrush" : "DangerSoftBrush");
            card.SetResourceReference(Border.BorderBrushProperty, w.Passed ? "HairlineBrush" : "DangerBorderBrush");

            var dp = new DockPanel();
            var rightStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightStack, Dock.Right);
            var marginTxt = new TextBlock
            {
                Text = string.Format(inv, "{0:+0.00;-0.00;0.00} dB", w.WorstMarginDb),
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            marginTxt.SetResourceReference(TextBlock.ForegroundProperty, w.Passed ? "SuccessTextBrush" : "DangerTextBrush");
            var valTxt = new TextBlock
            {
                Text = w.ActualText,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            valTxt.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            rightStack.Children.Add(marginTxt);
            rightStack.Children.Add(valTxt);
            dp.Children.Add(rightStack);

            var leftStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = new TextBlock { Text = $"{w.MetricName} ({w.RequirementText})", FontSize = 12, FontWeight = FontWeights.SemiBold };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            var loc = new TextBlock
            {
                Text = $"{w.StateName} · {w.TempC:0}°C · {CascadeEngine.FormatFreq(w.FreqMhz)}",
                FontSize = 11,
                Margin = new Thickness(0, 2, 0, 0)
            };
            loc.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            leftStack.Children.Add(title);
            leftStack.Children.Add(loc);
            dp.Children.Add(leftStack);

            card.Child = dp;
            var captured = w;
            card.MouseLeftButtonUp += (_, _) =>
                _app.JumpToComplianceCorner(captured.StateIndex, captured.TempC, captured.InputFreqMhz, CompAutoSfbChk.IsChecked == true);
            WorstMetricsHost.Children.Add(card);
        }
    }

    private void BuildFlatnessList(ComplianceMatrixResult res)
    {
        FlatnessHost.Children.Clear();
        var inv = CultureInfo.InvariantCulture;
        foreach (var r in res.FlatnessRows)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            var right = new TextBlock
            {
                Text = r.LimitDb.HasValue
                    ? string.Format(inv, "{0:F2} dB / ≤ {1:F2}", r.FlatnessDb, r.LimitDb.Value)
                    : string.Format(inv, "{0:F2} dB (P-P)", r.FlatnessDb),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold
            };
            right.SetResourceReference(TextBlock.ForegroundProperty, r.Passed ? "SuccessTextBrush" : "DangerTextBrush");
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);

            var left = new TextBlock
            {
                Text = $"{r.StateName} · {r.TempC:0}°C ({r.MinGainDb:+0.0;-0.0;0.0} ~ {r.MaxGainDb:+0.0;-0.0;0.0} dB)",
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            left.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            row.Children.Add(left);
            FlatnessHost.Children.Add(row);
        }
    }

    private void CompOption_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && IsLoaded) RefreshComplianceMatrix();
    }

    private void CompOption_Click(object sender, RoutedEventArgs e)
    {
        if (!_syncing) RefreshComplianceMatrix();
    }

    private void CompRun_Click(object sender, RoutedEventArgs e) => RefreshComplianceMatrix();

    private void CompJumpWorst_Click(object sender, RoutedEventArgs e)
    {
        if (_lastCompliance?.GlobalWorstCell is { IsFeasible: true } wc)
            _app.JumpToComplianceCorner(wc.StateIndex, wc.TempC, wc.InputFreqMhz, CompAutoSfbChk.IsChecked == true);
    }

    private void CompRestorePoint_Click(object sender, RoutedEventArgs e)
    {
        _app.RestorePreJumpCorner();
    }
}
