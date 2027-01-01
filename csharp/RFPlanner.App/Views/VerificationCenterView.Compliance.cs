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
        int total = Math.Max(res.PassCount + res.TightCount + res.FailCount, 1);
        CompPassBarCol.Width = new GridLength(res.PassCount, GridUnitType.Star);
        CompTightBarCol.Width = new GridLength(res.TightCount, GridUnitType.Star);
        CompFailBarCol.Width = new GridLength(res.FailCount, GridUnitType.Star);
        CompPassBadgeText.SetResourceReference(TextBlock.ForegroundProperty, ok ? "TextPrimaryBrush" : "DangerTextBrush");
        CompPassBadgeText.Text = Pick(
            $"通过 {res.PassRatePct:F0}%（{res.PassCount} 通过 / {res.TightCount} 紧 / {res.FailCount} 败）",
            $"Pass {res.PassRatePct:F0}% ({res.PassCount} OK / {res.TightCount} Tight / {res.FailCount} Fail)");
        _ = total;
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
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 104 }); // State group header
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });              // Temp sub-header
        for (int c = 0; c < fCount; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 54 });

        // Header row: frequencies
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        var hdrLine = new Border { BorderThickness = new Thickness(0, 0, 0, 1) };
        hdrLine.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
        Grid.SetRow(hdrLine, 0);
        Grid.SetColumnSpan(hdrLine, fCount + 2);
        grid.Children.Add(hdrLine);

        var stateHdr = new TextBlock
        {
            Text = Pick("工况", "State"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(6, 0, 8, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        stateHdr.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        Grid.SetRow(stateHdr, 0); Grid.SetColumn(stateHdr, 0);
        grid.Children.Add(stateHdr);

        var tempHdr = new TextBlock
        {
            Text = Pick("温度", "Temp"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(2, 0, 8, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        tempHdr.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        Grid.SetRow(tempHdr, 0); Grid.SetColumn(tempHdr, 1);
        grid.Children.Add(tempHdr);

        var colHdrBorders = new Border[fCount];
        var colHdrTexts = new TextBlock[fCount];
        for (int c = 0; c < fCount; c++)
        {
            double f = res.FreqPointsMhz[c];
            var fTxt = new TextBlock
            {
                Text = f >= 1000.0 ? string.Format(inv, "{0:0.##}G", f / 1000.0) : string.Format(inv, "{0:0.#}M", f),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(fTxt, FontNumeralAlignment.Tabular);
            fTxt.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            var fHdr = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(2, 2, 2, 2), Child = fTxt };
            colHdrBorders[c] = fHdr;
            colHdrTexts[c] = fTxt;
            Grid.SetRow(fHdr, 0); Grid.SetColumn(fHdr, c + 2);
            grid.Children.Add(fHdr);
        }

        // Group rows by StateIndex so State name spans its temperature rows without truncation
        var lookup = res.Cells.ToDictionary(x => (x.StateIndex, x.TempC, x.FreqMhz));
        var stateGroups = res.Cells
            .Select(x => (x.StateIndex, x.StateName, x.TempC))
            .Distinct()
            .GroupBy(x => (x.StateIndex, x.StateName))
            .ToList();

        int rowIdx = 1;
        foreach (var group in stateGroups)
        {
            var temps = group.Select(x => x.TempC).ToList();
            int groupStartRow = rowIdx;
            int groupSpan = temps.Count;

            var stateCell = new Border
            {
                BorderThickness = new Thickness(0, 0, 1, 1),
                Padding = new Thickness(6, 2, 10, 2)
            };
            stateCell.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
            var stateLbl = new TextBlock
            {
                Text = group.Key.StateName,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = group.Key.StateName
            };
            stateLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            stateCell.Child = stateLbl;
            Grid.SetRow(stateCell, groupStartRow);
            Grid.SetRowSpan(stateCell, groupSpan);
            Grid.SetColumn(stateCell, 0);
            grid.Children.Add(stateCell);

            for (int ti = 0; ti < temps.Count; ti++)
            {
                double tempC = temps[ti];
                bool isLastInGroup = ti == temps.Count - 1;
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });

                var tempLbl = new TextBlock
                {
                    Text = $"{tempC:0}°C",
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 8, 0)
                };
                System.Windows.Documents.Typography.SetNumeralAlignment(tempLbl, FontNumeralAlignment.Tabular);
                tempLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
                var tempCell = new Border
                {
                    BorderThickness = new Thickness(0, 0, 1, isLastInGroup ? 1 : 0.5),
                    Child = tempLbl
                };
                tempCell.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
                Grid.SetRow(tempCell, rowIdx);
                Grid.SetColumn(tempCell, 1);
                grid.Children.Add(tempCell);

                for (int c = 0; c < fCount; c++)
                {
                    double f = res.FreqPointsMhz[c];
                    if (!lookup.TryGetValue((group.Key.StateIndex, tempC, f), out var cell)) continue;

                    // Quiet Heatmap: passing cells stay neutral/calm; only Tight (Amber) and Fail (Red) carry color
                    bool isFail = cell.Status == ComplianceStatus.Fail;
                    bool isTight = cell.Status == ComplianceStatus.Tight;
                    string fgKey = isFail ? "DangerTextBrush" : isTight ? "WarningTextBrush" : "TextMutedBrush";

                    var border = new Border
                    {
                        BorderThickness = new Thickness(0, 0, 0.5, isLastInGroup ? 1 : 0.5),
                        Cursor = cell.IsFeasible ? Cursors.Hand : Cursors.Arrow,
                        ToolTip = BuildCellTooltip(cell)
                    };
                    if (isFail) border.SetResourceReference(Border.BackgroundProperty, "DangerSoftBrush");
                    else if (isTight) border.SetResourceReference(Border.BackgroundProperty, "WarningSoftBrush");
                    else border.Background = System.Windows.Media.Brushes.Transparent;
                    border.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");

                    string label = !cell.IsFeasible
                        ? "N/A"
                        : (cell.WorstMarginDb >= 90.0 ? "OK" : string.Format(inv, "{0:+0.0;-0.0;0.0}", cell.WorstMarginDb));
                    var tb = new TextBlock
                    {
                        Text = label,
                        FontSize = 12,
                        FontWeight = isFail ? FontWeights.Bold : isTight ? FontWeights.SemiBold : FontWeights.Normal,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    System.Windows.Documents.Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
                    tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
                    border.Child = tb;

                    int colCap = c;
                    border.MouseEnter += (_, _) =>
                    {
                        colHdrBorders[colCap].SetResourceReference(Border.BackgroundProperty, "HoverSurfaceBrush");
                        colHdrTexts[colCap].SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
                        tempCell.SetResourceReference(Border.BackgroundProperty, "HoverSurfaceBrush");
                        tempLbl.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
                        if (!isFail && !isTight) border.SetResourceReference(Border.BackgroundProperty, "HoverSurfaceBrush");
                    };
                    border.MouseLeave += (_, _) =>
                    {
                        colHdrBorders[colCap].Background = System.Windows.Media.Brushes.Transparent;
                        colHdrTexts[colCap].SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
                        tempCell.Background = System.Windows.Media.Brushes.Transparent;
                        tempLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
                        if (!isFail && !isTight) border.Background = System.Windows.Media.Brushes.Transparent;
                    };

                    if (cell.IsFeasible)
                    {
                        var captured = cell;
                        border.MouseLeftButtonUp += (_, _) =>
                            _app.JumpToComplianceCorner(captured.StateIndex, captured.TempC, captured.InputFreqMhz, CompAutoSfbChk.IsChecked == true);
                    }

                    Grid.SetRow(border, rowIdx);
                    Grid.SetColumn(border, c + 2);
                    grid.Children.Add(border);
                }
                rowIdx++;
            }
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
        for (int i = 0; i < res.WorstByMetric.Count; i++)
        {
            var w = res.WorstByMetric[i];
            bool isLast = i == res.WorstByMetric.Count - 1;
            var rowHost = new Border
            {
                BorderThickness = isLast ? new Thickness(0) : new Thickness(0, 0, 0, 1),
                Background = System.Windows.Media.Brushes.Transparent,
                Padding = new Thickness(0, 6, 4, 6),
                Cursor = Cursors.Hand
            };
            if (!isLast) rowHost.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");

            var outer = new DockPanel();
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 2, 10, 2) };
            bar.SetResourceReference(Border.BackgroundProperty, w.Passed ? "SuccessBrush" : "DangerBrush");
            DockPanel.SetDock(bar, Dock.Left);
            outer.Children.Add(bar);

            var dp = new DockPanel();
            var rightStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightStack, Dock.Right);
            var marginTxt = new TextBlock
            {
                Text = string.Format(inv, "{0:+0.00;-0.00;0.00} dB ›", w.WorstMarginDb),
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(marginTxt, FontNumeralAlignment.Tabular);
            marginTxt.SetResourceReference(TextBlock.ForegroundProperty, w.Passed ? "SuccessTextBrush" : "DangerTextBrush");
            var valTxt = new TextBlock
            {
                Text = w.ActualText,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(valTxt, FontNumeralAlignment.Tabular);
            valTxt.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            rightStack.Children.Add(marginTxt);
            rightStack.Children.Add(valTxt);
            dp.Children.Add(rightStack);

            var leftStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = new TextBlock { Text = $"{w.MetricName} ({w.RequirementText})", FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            var loc = new TextBlock
            {
                Text = $"{w.StateName} · {w.TempC:0}°C · {CascadeEngine.FormatFreq(w.FreqMhz)}",
                FontSize = 12,
                Margin = new Thickness(0, 1, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            loc.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            leftStack.Children.Add(title);
            leftStack.Children.Add(loc);
            dp.Children.Add(leftStack);

            outer.Children.Add(dp);
            rowHost.Child = outer;
            rowHost.MouseEnter += (_, _) => rowHost.SetResourceReference(Border.BackgroundProperty, "HoverSurfaceBrush");
            rowHost.MouseLeave += (_, _) => rowHost.Background = System.Windows.Media.Brushes.Transparent;
            var captured = w;
            rowHost.MouseLeftButtonUp += (_, _) =>
                _app.JumpToComplianceCorner(captured.StateIndex, captured.TempC, captured.InputFreqMhz, CompAutoSfbChk.IsChecked == true);
            WorstMetricsHost.Children.Add(rowHost);
        }
    }

    private void BuildFlatnessList(ComplianceMatrixResult res)
    {
        FlatnessHost.Children.Clear();
        var inv = CultureInfo.InvariantCulture;
        for (int i = 0; i < res.FlatnessRows.Count; i++)
        {
            var r = res.FlatnessRows[i];
            bool isLast = i == res.FlatnessRows.Count - 1;
            var rowBd = new Border
            {
                BorderThickness = isLast ? new Thickness(0) : new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 4, 0, 4)
            };
            if (!isLast) rowBd.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");

            var row = new DockPanel();
            var rightPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (r.LimitDb.HasValue && r.LimitDb.Value > 1e-6)
            {
                double ratio = Math.Clamp(r.FlatnessDb / r.LimitDb.Value, 0.05, 1.0);
                var track = new Border { Width = 44, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                track.SetResourceReference(Border.BackgroundProperty, "TrackBgBrush");
                var fill = new Border { Width = Math.Round(44 * ratio), Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
                fill.SetResourceReference(Border.BackgroundProperty, r.Passed ? "SuccessBrush" : "DangerBrush");
                track.Child = fill;
                rightPanel.Children.Add(track);
            }
            var right = new TextBlock
            {
                Text = r.LimitDb.HasValue
                    ? string.Format(inv, "{0:F2} / ≤ {1:F2} dB", r.FlatnessDb, r.LimitDb.Value)
                    : string.Format(inv, "{0:F2} dB (P-P)", r.FlatnessDb),
                FontSize = 12,
                FontWeight = r.Passed ? FontWeights.Normal : FontWeights.Bold
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(right, FontNumeralAlignment.Tabular);
            right.SetResourceReference(TextBlock.ForegroundProperty, r.Passed ? "TextSecondaryBrush" : "DangerTextBrush");
            rightPanel.Children.Add(right);
            DockPanel.SetDock(rightPanel, Dock.Right);
            row.Children.Add(rightPanel);

            var left = new TextBlock
            {
                Text = $"{r.StateName} · {r.TempC:0}°C ({r.MinGainDb:+0.0;-0.0;0.0} ~ {r.MaxGainDb:+0.0;-0.0;0.0} dB)",
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            left.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            row.Children.Add(left);
            rowBd.Child = row;
            FlatnessHost.Children.Add(rowBd);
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
