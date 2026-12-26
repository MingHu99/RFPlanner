using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

/// <summary>
/// Modular handler for standalone Filter detailed specifications inside StageEditorDialog:
/// distinct topology-specific UI for LPF / HPF / BPF / BSF (with explicit BSF dual-passband shoulders),
/// in-band insertion loss profile (center IL + ripple + band-edge roll-off), filter order N,
/// and multi-band stopband rejection segments with 1-click auto-generation.
/// </summary>
public partial class StageEditorDialog
{
    private sealed record StopbandRowControls(TextBox F1Box, TextBox F2Box, TextBox RejBox, FilterStopbandSpec Spec);
    private sealed record StopbandRawDraft(string F1, string F2, string Rej);
    private static readonly int[] StandardFilterOrders = [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];
    private List<FilterStopbandSpec> _filterStopbandsDraft = new();
    private readonly List<StopbandRowControls> _filterStopbandControls = new();
    private readonly List<StopbandRowControls> _sfbActiveStopbandControls = new();
    private readonly Dictionary<FilterStopbandSpec, StopbandRawDraft> _sfbStopbandDraftText = new(ReferenceEqualityComparer.Instance);
    private bool _filterUiSyncing;

    private void PopulateFilterFieldsFromStage(Stage src)
    {
        _filterUiSyncing = true;
        try
        {
            FilterStartBox.Text = src.FilterPassbandStartMhz?.ToString(CultureInfo.InvariantCulture) ?? "";
            FilterStopBox.Text = src.FilterPassbandStopMhz?.ToString(CultureInfo.InvariantCulture) ?? "";
            FilterRejBox.Text = src.FilterRejectionDb?.ToString(CultureInfo.InvariantCulture) ?? "";
            FilterRippleBox.Text = src.FilterPassbandRippleDb > 0.0
                ? src.FilterPassbandRippleDb.ToString(CultureInfo.InvariantCulture)
                : "";
            FilterEdgeLossBox.Text = src.FilterBandEdgeLossDb > 0.0
                ? src.FilterBandEdgeLossDb.ToString(CultureInfo.InvariantCulture)
                : "";
            FilterBsfPassLowBox.Text = src.FilterBsfPassLowMhz?.ToString(CultureInfo.InvariantCulture) ?? "";
            FilterBsfPassHighBox.Text = src.FilterBsfPassHighMhz?.ToString(CultureInfo.InvariantCulture) ?? "";
            FilterApplyOobCheck.IsChecked = src.FilterApplyOutOfBandRejection;

            int order = Math.Clamp(src.FilterOrder <= 0 ? 5 : src.FilterOrder, 2, 15);
            int ordIdx = Array.IndexOf(StandardFilterOrders, order);
            if (ordIdx < 0)
            {
                ordIdx = 3; // default 5-order
                for (int i = 0; i < StandardFilterOrders.Length; i++)
                    if (Math.Abs(StandardFilterOrders[i] - order) < Math.Abs(StandardFilterOrders[ordIdx] - order))
                        ordIdx = i;
            }
            FilterOrderCombo.SelectedIndex = ordIdx;

            _filterStopbandsDraft = (src.FilterStopbandBands ?? new List<FilterStopbandSpec>())
                .Select(b => b.Clone())
                .ToList();
        }
        finally
        {
            _filterUiSyncing = false;
        }

        UpdateFilterTypeButtons();
        RebuildFilterStopbandRows();
        RefreshFilterLiveSummary();
    }

    private void ApplyFilterFieldsToDraft(Stage draft)
    {
        if (_filterManuallyPicked || _filterType != _stage.EffectiveFilterType())
            draft.FilterType = _filterType;

        if (_filterType == FilterType.LowPass)
        {
            draft.FilterPassbandStartMhz = null;
            draft.FilterPassbandStopMhz = string.IsNullOrWhiteSpace(FilterStopBox.Text) ? null
                : TryParseFreqMhz(FilterStopBox, out double fe) ? Math.Max(fe, 0.0) : draft.FilterPassbandStopMhz;
        }
        else if (_filterType == FilterType.HighPass)
        {
            draft.FilterPassbandStartMhz = string.IsNullOrWhiteSpace(FilterStartBox.Text) ? null
                : TryParseFreqMhz(FilterStartBox, out double fs, allowZero: true) ? Math.Max(fs, 0.0) : draft.FilterPassbandStartMhz;
            draft.FilterPassbandStopMhz = null;
        }
        else
        {
            draft.FilterPassbandStartMhz = string.IsNullOrWhiteSpace(FilterStartBox.Text) ? null
                : TryParseFreqMhz(FilterStartBox, out double fs, allowZero: true) ? Math.Max(fs, 0.0) : draft.FilterPassbandStartMhz;
            draft.FilterPassbandStopMhz = string.IsNullOrWhiteSpace(FilterStopBox.Text) ? null
                : TryParseFreqMhz(FilterStopBox, out double fe) ? Math.Max(fe, 0.0) : draft.FilterPassbandStopMhz;
        }

        draft.FilterRejectionDb = string.IsNullOrWhiteSpace(FilterRejBox.Text) ? null
            : TryParse(FilterRejBox, out double fr) ? Math.Clamp(fr, 0.0, 140.0) : draft.FilterRejectionDb;

        draft.FilterPassbandRippleDb = string.IsNullOrWhiteSpace(FilterRippleBox.Text) ? 0.0
            : TryParse(FilterRippleBox, out double rip) ? Math.Clamp(rip, 0.0, 10.0) : draft.FilterPassbandRippleDb;
        draft.FilterBandEdgeLossDb = string.IsNullOrWhiteSpace(FilterEdgeLossBox.Text) ? 0.0
            : TryParse(FilterEdgeLossBox, out double edge) ? Math.Clamp(edge, 0.0, 15.0) : draft.FilterBandEdgeLossDb;

        int ordIdx = Math.Clamp(FilterOrderCombo.SelectedIndex, 0, StandardFilterOrders.Length - 1);
        draft.FilterOrder = StandardFilterOrders[ordIdx];
        draft.FilterApplyOutOfBandRejection = FilterApplyOobCheck.IsChecked == true;

        if (_filterType == FilterType.BandStop)
        {
            draft.FilterBsfPassLowMhz = string.IsNullOrWhiteSpace(FilterBsfPassLowBox.Text) ? null
                : TryParseFreqMhz(FilterBsfPassLowBox, out double pl, allowZero: true) ? Math.Max(pl, 0.0) : draft.FilterBsfPassLowMhz;
            draft.FilterBsfPassHighMhz = string.IsNullOrWhiteSpace(FilterBsfPassHighBox.Text) ? null
                : TryParseFreqMhz(FilterBsfPassHighBox, out double ph) ? Math.Max(ph, 0.0) : draft.FilterBsfPassHighMhz;
        }
        else
        {
            draft.FilterBsfPassLowMhz = null;
            draft.FilterBsfPassHighMhz = null;
        }

        draft.FilterStopbandBands = _filterStopbandsDraft
            .Where(b => b.FreqStopMhz > b.FreqStartMhz && b.RejectionDb > 0.0)
            .OrderBy(b => b.FreqStartMhz)
            .Select(b => b.Clone())
            .ToList();
    }

    private void ClearFilterFieldsOnDraft(Stage draft)
    {
        draft.FilterType = null;
        draft.FilterPassbandStartMhz = null;
        draft.FilterPassbandStopMhz = null;
        draft.FilterRejectionDb = null;
        draft.FilterPassbandRippleDb = 0.0;
        draft.FilterBandEdgeLossDb = 0.0;
        draft.FilterOrder = 5;
        draft.FilterBsfPassLowMhz = null;
        draft.FilterBsfPassHighMhz = null;
        draft.FilterApplyOutOfBandRejection = false;
        draft.FilterStopbandBands.Clear();
    }

    private void UpdateFilterTopologyLayout()
    {
        if (FilterStartPanel == null || FilterStopPanel == null) return;

        bool isLpf = _filterType == FilterType.LowPass;
        bool isHpf = _filterType == FilterType.HighPass;
        bool isBsf = _filterType == FilterType.BandStop;

        FilterSectionTitleText.Text = _filterType switch
        {
            FilterType.LowPass => Pick("低通滤波器 (LPF)", "Low-Pass Filter (LPF)"),
            FilterType.HighPass => Pick("高通滤波器 (HPF)", "High-Pass Filter (HPF)"),
            FilterType.BandStop => Pick("带阻 / 陷波滤波器 (BSF)", "Band-Stop / Notch Filter (BSF)"),
            _ => Pick("带通滤波器 (BPF)", "Band-Pass Filter (BPF)")
        };
        FilterSectionTitleText.SetResourceReference(
            TextBlock.ForegroundProperty, isBsf ? "WarningTextBrush" : "AccentTextBrush");

        // Collapse unused cutoff column cleanly for LPF/HPF so remaining fields stretch cleanly with zero gap
        FilterStartPanel.Visibility = isLpf ? Visibility.Collapsed : Visibility.Visible;
        FilterStartCol.Width = isLpf ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        FilterStartGapCol.Width = isLpf ? new GridLength(0) : new GridLength(8);

        FilterStopPanel.Visibility = isHpf ? Visibility.Collapsed : Visibility.Visible;
        FilterStopCol.Width = isHpf ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        FilterStopGapCol.Width = isHpf ? new GridLength(0) : new GridLength(8);

        FilterStartBox.IsEnabled = !isLpf;
        FilterStopBox.IsEnabled = !isHpf;

        FilterStartLbl.Text = isHpf ? Pick("高通截止 fc (MHz)", "HPF Cutoff fc (MHz)") : isBsf ? Pick("阻带起频 (MHz)", "Stop Start (MHz)") : Pick("通带起频 (MHz)", "Pass Start (MHz)");
        FilterStopLbl.Text = isLpf ? Pick("低通截止 fc (MHz)", "LPF Cutoff fc (MHz)") : isBsf ? Pick("阻带止频 (MHz)", "Stop End (MHz)") : Pick("通带止频 (MHz)", "Pass End (MHz)");
        FilterRejLbl.Text = isBsf ? Pick("阻带陷波深度 (dB)", "Notch Depth (dB)") : isLpf ? Pick("高阻带抑制 (dB)", "Upper Rej. (dB)") : isHpf ? Pick("低阻带抑制 (dB)", "Lower Rej. (dB)") : Pick("默认带外抑制 (dB)", "Default OOB Rej. (dB)");

        FilterStartLbl.SetResourceReference(TextBlock.ForegroundProperty, isBsf ? "WarningTextBrush" : "TextMutedBrush");
        FilterStopLbl.SetResourceReference(TextBlock.ForegroundProperty, isBsf ? "WarningTextBrush" : "TextMutedBrush");
        FilterRejLbl.SetResourceReference(TextBlock.ForegroundProperty, isBsf ? "WarningTextBrush" : "AccentTextBrush");

        FilterStartBox.ToolTip = isBsf
            ? Pick("带阻/陷波阻带的起始频率（支持 2.4G / 2400M 后缀），此频段内信号将被强烈抑制", "Notch stopband start frequency (supports 2.4G / 2400M)")
            : isHpf
                ? Pick("高通滤波器通带下截止频率 fc（支持 2G / 2000M 后缀）", "High-pass lower cutoff frequency fc (supports 2G / 2000M)")
                : Pick("带通滤波器通带下边频（支持 950M / 2G 后缀）", "Band-pass lower edge frequency (supports 950M / 2G)");
        FilterStopBox.ToolTip = isBsf
            ? Pick("带阻/陷波阻带的终止频率（支持 2.5G / 2500M 后缀），此频段内信号将被强烈抑制", "Notch stopband stop frequency (supports 2.5G / 2500M)")
            : isLpf
                ? Pick("低通滤波器通带上截止频率 fc（支持 4G / 4000M 后缀）", "Low-pass upper cutoff frequency fc (supports 4G / 4000M)")
                : Pick("带通滤波器通带上边频（支持 1450M / 6G 后缀）", "Band-pass upper edge frequency (supports 1450M / 6G)");

        // Distinct BSF dual-passband shoulder configuration bar
        FilterBsfPassRow.Visibility = isBsf ? Visibility.Visible : Visibility.Collapsed;
        FilterStopbandListLbl.Text = isBsf ? Pick("附加分段抑制指标 (可选)", "Extra Stopband Segments (Optional)") : Pick("分段带外抑制指标 (可选)", "Segmented Stopband Specs (Optional)");

        RefreshFilterLiveSummary();
    }

    private void RefreshFilterLiveSummary()
    {
        RefreshValidationAndImpact();
        if (FilterLossSummaryText == null) return;
        double centerIl = TryParse(GainBox, out double g) ? Math.Abs(g) : Math.Max(-_stage.GainDb, 0.0);
        double ripple = TryParse(FilterRippleBox, out double r) ? Math.Max(r, 0.0) : 0.0;
        double edge = TryParse(FilterEdgeLossBox, out double e) ? Math.Max(e, 0.0) : 0.0;
        double maxIl = centerIl + ripple + edge;

        FilterLossSummaryText.Text = (ripple > 1e-4 || edge > 1e-4)
            ? $"{centerIl:0.##} ~ {maxIl:0.##} dB"
            : Pick($"{centerIl:0.##} dB (平坦)", $"{centerIl:0.##} dB (Flat)");

        if (_filterType == FilterType.BandStop && FilterBsfSummaryText != null)
        {
            static string F(double mhz) => mhz >= 1000.0 ? $"{mhz / 1000.0:0.##}G" : $"{mhz:0.#}M";
            bool hasS1 = TryParseFreqMhz(FilterStartBox, out double s1, allowZero: true);
            bool hasS2 = TryParseFreqMhz(FilterStopBox, out double s2);
            bool hasPl = TryParseFreqMhz(FilterBsfPassLowBox, out double pl) && pl > 0;
            bool hasPh = TryParseFreqMhz(FilterBsfPassHighBox, out double ph) && ph > 0;

            string notchStr = hasS1 && hasS2 ? $"{F(Math.Min(s1, s2))}~{F(Math.Max(s1, s2))}" : Pick("未设阻带", "Notch unset");
            string lowStr = hasPl ? $"DC~{F(pl)}" : Pick("下通带", "Low PB");
            string highStr = hasPh ? $"{F(ph)}~∞" : Pick("上通带", "High PB");
            FilterBsfSummaryText.Text = Pick($"通带：{lowStr} / {highStr}   ·   陷波阻带：{notchStr}", $"Passband: {lowStr} / {highStr}   ·   Notch: {notchStr}");
        }
    }

    private void FilterLossParam_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _filterUiSyncing) return;
        RefreshFilterLiveSummary();
    }

    private void FilterOrderCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _filterUiSyncing) return;
        RefreshFilterLiveSummary();
    }

    private void FilterOobCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready || _filterUiSyncing) return;
        RefreshFilterLiveSummary();
    }

    private void RebuildFilterStopbandRows()
    {
        if (FilterStopbandsPanel == null || FilterStopbandsHost == null) return;
        FilterStopbandsPanel.Children.Clear();
        _filterStopbandControls.Clear();
        FilterStopbandsHost.Visibility = _filterStopbandsDraft.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        for (int i = 0; i < _filterStopbandsDraft.Count; i++)
        {
            int idx = i;
            var spec = _filterStopbandsDraft[idx];
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });

            var f1Box = new TextBox
            {
                Text = spec.FreqStartMhz.ToString("0.######", CultureInfo.InvariantCulture),
                Height = 24, FontSize = 11, Padding = new Thickness(5, 0, 5, 0),
                IsUndoEnabled = false,
                ToolTip = Pick("该阻带起始频率 (MHz，支持如 2G / 750M 后缀)", "Stopband start frequency (MHz; supports 2G / 750M)")
            };
            Typography.SetNumeralAlignment(f1Box, FontNumeralAlignment.Tabular);
            f1Box.TextChanged += (_, _) =>
            {
                if (FreqRangeParser.TryParseSingleFreqMhz(f1Box.Text.Trim(), out double v, defaultUnitIsGhz: false, allowZero: true) && v >= 0.0)
                    spec.FreqStartMhz = Math.Max(v, 0.0);
                RefreshValidationAndImpact();
            };
            f1Box.LostKeyboardFocus += (_, _) =>
            {
                if (f1Box.Tag == null && FreqRangeParser.TryParseSingleFreqMhz(f1Box.Text.Trim(), out double v, defaultUnitIsGhz: false, allowZero: true) && v >= 0.0)
                {
                    spec.FreqStartMhz = Math.Max(v, 0.0);
                    string formatted = spec.FreqStartMhz.ToString("0.######", CultureInfo.InvariantCulture);
                    if (f1Box.Text != formatted) f1Box.Text = formatted;
                }
            };
            Grid.SetColumn(f1Box, 0);
            row.Children.Add(f1Box);

            var tilde = new TextBlock { Text = "~", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            tilde.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Grid.SetColumn(tilde, 1);
            row.Children.Add(tilde);

            var f2Box = new TextBox
            {
                Text = spec.FreqStopMhz.ToString("0.######", CultureInfo.InvariantCulture),
                Height = 24, FontSize = 11, Padding = new Thickness(5, 0, 5, 0),
                IsUndoEnabled = false,
                ToolTip = Pick("该阻带终止频率 (MHz，支持如 18G / 1600M 后缀)", "Stopband stop frequency (MHz; supports 18G / 1600M)")
            };
            Typography.SetNumeralAlignment(f2Box, FontNumeralAlignment.Tabular);
            f2Box.TextChanged += (_, _) =>
            {
                if (FreqRangeParser.TryParseSingleFreqMhz(f2Box.Text.Trim(), out double v, defaultUnitIsGhz: false) && v >= 0.0)
                    spec.FreqStopMhz = Math.Max(v, 0.0);
                RefreshValidationAndImpact();
            };
            f2Box.LostKeyboardFocus += (_, _) =>
            {
                if (f2Box.Tag == null && FreqRangeParser.TryParseSingleFreqMhz(f2Box.Text.Trim(), out double v, defaultUnitIsGhz: false) && v >= 0.0)
                {
                    spec.FreqStopMhz = Math.Max(v, 0.0);
                    string formatted = spec.FreqStopMhz.ToString("0.######", CultureInfo.InvariantCulture);
                    if (f2Box.Text != formatted) f2Box.Text = formatted;
                }
            };
            Grid.SetColumn(f2Box, 2);
            row.Children.Add(f2Box);

            var geLbl = new TextBlock { Text = Pick("抑 ≥", "Rej ≥"), FontSize = 12.0, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            geLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Grid.SetColumn(geLbl, 3);
            row.Children.Add(geLbl);

            var rejBox = new TextBox
            {
                Text = spec.RejectionDb.ToString("0.####", CultureInfo.InvariantCulture),
                Height = 24, FontSize = 11, Padding = new Thickness(4, 0, 4, 0),
                TextAlignment = TextAlignment.Center,
                IsUndoEnabled = false,
                ToolTip = Pick("该频段要求的带外抑制度 (dB，输正负均可，自动按抑制度计入)", "Required stopband rejection (dB; positive or negative treated as attenuation)")
            };
            Typography.SetNumeralAlignment(rejBox, FontNumeralAlignment.Tabular);
            rejBox.TextChanged += (_, _) =>
            {
                if (UiHelpers.TryParseDouble(rejBox.Text, out double v))
                    spec.RejectionDb = Math.Clamp(Math.Abs(v), 0.0, 140.0);
                RefreshValidationAndImpact();
            };
            rejBox.LostKeyboardFocus += (_, _) =>
            {
                if (rejBox.Tag == null && UiHelpers.TryParseDouble(rejBox.Text, out double v))
                {
                    spec.RejectionDb = Math.Clamp(Math.Abs(v), 0.0, 140.0);
                    string formatted = spec.RejectionDb.ToString("0.####", CultureInfo.InvariantCulture);
                    if (rejBox.Text != formatted) rejBox.Text = formatted;
                }
            };
            Grid.SetColumn(rejBox, 4);
            row.Children.Add(rejBox);

            var dbLbl = new TextBlock { Text = "dB", FontSize = 12.0, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            dbLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Grid.SetColumn(dbLbl, 5);
            row.Children.Add(dbLbl);

            var delBtn = new Button
            {
                Content = "×",
                Style = (Style)FindResource("MiniPillButton"),
                Height = 22, Width = 22, Padding = new Thickness(0),
                FontSize = 12, Cursor = Cursors.Hand,
                ToolTip = Pick("删除该抑制频段", "Delete this stopband segment")
            };
            delBtn.SetResourceReference(Control.ForegroundProperty, "DangerTextBrush");
            delBtn.Click += (_, _) =>
            {
                if (idx >= 0 && idx < _filterStopbandsDraft.Count)
                {
                    _filterStopbandsDraft.RemoveAt(idx);
                    RebuildFilterStopbandRows();
                    RefreshValidationAndImpact();
                }
            };
            Grid.SetColumn(delBtn, 6);
            row.Children.Add(delBtn);

            _filterStopbandControls.Add(new StopbandRowControls(f1Box, f2Box, rejBox, spec));
            FilterStopbandsPanel.Children.Add(row);
        }
    }

    private void AddStopband_Click(object sender, RoutedEventArgs e)
    {
        double fStart = TryParseFreqMhz(FilterStartBox, out double fs, allowZero: true) ? fs : 1000.0;
        double fStop = TryParseFreqMhz(FilterStopBox, out double fe) ? fe : 2000.0;
        double baseRej = TryParse(FilterRejBox, out double fr) ? Math.Clamp(fr, 10.0, 120.0) : 55.0;

        double lo, hi;
        if (_filterType == FilterType.LowPass)
        {
            lo = Math.Round(fStop * 1.25, 1);
            hi = Math.Round(Math.Max(fStop * 3.0, lo + 500.0), 1);
        }
        else if (_filterType == FilterType.HighPass)
        {
            lo = 0.0;
            hi = Math.Round(Math.Max(fStart * 0.75, 10.0), 1);
        }
        else if (_filterType == FilterType.BandStop)
        {
            lo = Math.Round(Math.Min(fStart, fStop), 1);
            hi = Math.Round(Math.Max(fStart, fStop), 1);
            if (hi <= lo) hi = lo + 100.0;
        }
        else
        {
            double bw = Math.Max(fStop - fStart, 100.0);
            bool hasLow = _filterStopbandsDraft.Any(b => b.FreqStopMhz <= fStart);
            if (!hasLow && fStart > bw * 0.3)
            {
                lo = 0.0;
                hi = Math.Round(Math.Max(fStart - bw * 0.25, 1.0), 1);
            }
            else
            {
                lo = Math.Round(fStop + bw * 0.25, 1);
                hi = Math.Round(Math.Max(fStop * 2.5, lo + bw * 2.0), 1);
            }
        }

        _filterStopbandsDraft.Add(new FilterStopbandSpec
        {
            FreqStartMhz = lo,
            FreqStopMhz = hi,
            RejectionDb = baseRej
        });
        RebuildFilterStopbandRows();
        RefreshValidationAndImpact();
    }

    private void AutoGenStopbands_Click(object sender, RoutedEventArgs e)
    {
        double fStart = TryParseFreqMhz(FilterStartBox, out double fs, allowZero: true) ? Math.Max(fs, 0.0) : 950.0;
        double fStop = TryParseFreqMhz(FilterStopBox, out double fe) ? Math.Max(fe, 10.0) : 1450.0;
        double baseRej = TryParse(FilterRejBox, out double fr) ? Math.Clamp(fr, 20.0, 120.0) : 55.0;
        double nearRej = Math.Max(Math.Round(baseRej * 0.65, 0), 20.0);

        _filterStopbandsDraft.Clear();
        if (_filterType == FilterType.LowPass)
        {
            double fc = Math.Max(fStop, 100.0);
            _filterStopbandsDraft.Add(new FilterStopbandSpec { FreqStartMhz = Math.Round(fc * 1.15, 1), FreqStopMhz = Math.Round(fc * 1.4, 1), RejectionDb = nearRej });
            _filterStopbandsDraft.Add(new FilterStopbandSpec { FreqStartMhz = Math.Round(fc * 1.4, 1), FreqStopMhz = Math.Round(fc * 3.0, 1), RejectionDb = baseRej });
        }
        else if (_filterType == FilterType.HighPass)
        {
            double fc = Math.Max(fStart, 100.0);
            _filterStopbandsDraft.Add(new FilterStopbandSpec { FreqStartMhz = 0.0, FreqStopMhz = Math.Round(fc * 0.65, 1), RejectionDb = baseRej });
            _filterStopbandsDraft.Add(new FilterStopbandSpec { FreqStartMhz = Math.Round(fc * 0.65, 1), FreqStopMhz = Math.Round(fc * 0.85, 1), RejectionDb = nearRej });
        }
        else if (_filterType == FilterType.BandStop)
        {
            double lo = Math.Min(fStart, fStop);
            double hi = Math.Max(fStart, fStop);
            if (hi <= lo) hi = lo + 100.0;
            double bw = hi - lo;
            double mid = 0.5 * (lo + hi);
            int dec = bw < 2.0 ? 4 : 1;
            double sbLo = Math.Round(lo, dec), sbHi = Math.Round(hi, dec);
            if (sbHi <= sbLo) { sbLo = lo; sbHi = hi; }
            _filterStopbandsDraft.Add(new FilterStopbandSpec { FreqStartMhz = sbLo, FreqStopMhz = sbHi, RejectionDb = baseRej });
            double inLo = Math.Round(mid - bw * 0.25, dec), inHi = Math.Round(mid + bw * 0.25, dec);
            if (inHi <= inLo) { inLo = mid - bw * 0.25; inHi = mid + bw * 0.25; }
            if (inHi > inLo)
                _filterStopbandsDraft.Add(new FilterStopbandSpec { FreqStartMhz = inLo, FreqStopMhz = inHi, RejectionDb = Math.Min(baseRej + 10.0, 110.0) });
            if (string.IsNullOrWhiteSpace(FilterBsfPassLowBox.Text) && lo > bw * 0.6)
                FilterBsfPassLowBox.Text = Math.Round(lo - bw * 0.5, 4).ToString("0.######", CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(FilterBsfPassHighBox.Text))
                FilterBsfPassHighBox.Text = Math.Round(hi + bw * 0.5, 4).ToString("0.######", CultureInfo.InvariantCulture);
        }
        else
        {
            double lo = Math.Min(fStart, fStop);
            double hi = Math.Max(fStart, fStop);
            double bw = Math.Max(hi - lo, 100.0);
            double lowFar = Math.Round(Math.Max(lo - bw * 0.6, 0.0), 1);
            double lowNear = Math.Round(Math.Max(lo - bw * 0.2, 0.0), 1);
            if (lowFar > 1.0)
                _filterStopbandsDraft.Add(new FilterStopbandSpec { FreqStartMhz = 0.0, FreqStopMhz = lowFar, RejectionDb = baseRej });
            if (lowNear > lowFar + 1.0)
                _filterStopbandsDraft.Add(new FilterStopbandSpec { FreqStartMhz = lowFar, FreqStopMhz = lowNear, RejectionDb = nearRej });

            double hiNear = Math.Round(hi + bw * 0.2, 1);
            double hiFar = Math.Round(hi + bw * 0.6, 1);
            double hiEnd = Math.Round(Math.Max(hi * 2.5, hiFar + bw * 2.0), 1);
            _filterStopbandsDraft.Add(new FilterStopbandSpec { FreqStartMhz = hiNear, FreqStopMhz = hiFar, RejectionDb = nearRej });
            _filterStopbandsDraft.Add(new FilterStopbandSpec { FreqStartMhz = hiFar, FreqStopMhz = hiEnd, RejectionDb = baseRej });
        }

        RebuildFilterStopbandRows();
        RefreshFilterLiveSummary();
    }
}
