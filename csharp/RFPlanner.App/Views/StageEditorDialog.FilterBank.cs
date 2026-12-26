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

public partial class StageEditorDialog
{
    private bool _syncingSfb;
    private bool _sfbDetailSyncing;
    private FilterBankChannel? _lastSfbDetailChannel;
    private int _lastSfbDetailStopbandCount = -1;
    private readonly List<SfbRowControl> _sfbRowControls = new();

    private sealed class SfbRowControl
    {
        public required Border RowBorder { get; init; }
        public required Button SelBtn { get; init; }
        public required int Index { get; init; }
        public required TextBox F1Box { get; init; }
        public required TextBox F2Box { get; init; }
        public required TextBox IlBox { get; init; }
        public required TextBox RippleBox { get; init; }
        public required TextBox RejBox { get; init; }
    }

    private double ComputeNominalSfbGainDb()
    {
        if (_sfbDraft == null) return _stage.GainDb;
        double nomFreq = GetNominalStageFreqInMhz();
        var resolved = _sfbDraft.Resolve(nomFreq, null);
        if (!resolved.AllDisabled && resolved.Channel != null)
            return -Math.Max(resolved.Channel.InsertionLossDb, 0.0);
        return Math.Min(_stage.GainDb, 0.0);
    }

    private void RefreshSfbRowActiveHighlights(int activeIdx, bool allDisabled)
    {
        if (_sfbDraft == null || _sfbRowControls.Count != _sfbDraft.Channels.Count) return;
        var actStyle = (Style)FindResource("ActivePillButton");
        var miniStyle = (Style)FindResource("MiniPillButton");
        for (int i = 0; i < _sfbRowControls.Count; i++)
        {
            var row = _sfbRowControls[i];
            var ch = _sfbDraft.Channels[row.Index];
            bool isActive = !allDisabled && activeIdx == row.Index;
            row.SelBtn.Content = isActive ? Pick("当前", "Act") : Pick("选通", "Sel");
            row.SelBtn.Style = isActive ? actStyle : miniStyle;
            row.RowBorder.SetResourceReference(Border.BackgroundProperty, isActive ? "AccentSoftBrush" : ch.Enabled ? "GlassCardBrush" : "BypassSurfaceBrush");
            row.RowBorder.SetResourceReference(Border.BorderBrushProperty, isActive ? "AccentBorderBrush" : "HairlineBrush");
        }
    }

    private double GetStageFreqInMhz()
    {
        var ev = _app.GetCachedEval();
        if (_stageIdx >= 0 && _stageIdx < ev.Stages.Count)
            return ev.Stages[_stageIdx].FreqInMhz;
        return _app.Project.EffectiveConfig(_app.Project.ActiveState).CenterFreqMhz;
    }

    private void SyncSfbSummaryFields()
    {
        if (_sfbDraft == null || _syncingSfb) return;
        _syncingSfb = true;
        try
        {
            double curFreq = GetStageFreqInMhz();
            var resolved = _sfbDraft.Resolve(curFreq, _sfbStateChannelOverride);
            if (resolved.AllDisabled || resolved.Channel == null)
            {
                double iso = Math.Abs(_sfbDraft.IsolationDb);
                GainBox.Text = iso.ToString("0.####", CultureInfo.InvariantCulture);
                NfBox.Text = FormatPassiveEffectiveNf(iso);
            }
            else
            {
                double il = Math.Max(resolved.Channel.InsertionLossDb, 0.0);
                GainBox.Text = il.ToString("0.####", CultureInfo.InvariantCulture);
                NfBox.Text = FormatPassiveEffectiveNf(il);
                VswrInBox.Text = resolved.Channel.VswrIn.ToString("0.####", CultureInfo.InvariantCulture);
                VswrOutBox.Text = resolved.Channel.VswrOut.ToString("0.####", CultureInfo.InvariantCulture);
            }
            RefreshSfbRowActiveHighlights(resolved.Index, resolved.AllDisabled);
            RefreshSfbActiveDetailPanel();
        }
        finally
        {
            _syncingSfb = false;
        }
        UpdatePreview();
        RefreshValidationAndImpact();
    }

    private void BuildSfbChannelRows()
    {
        if (_sfbDraft == null) return;
        SfbChannelsPanel.Children.Clear();
        _sfbRowControls.Clear();
        _lastSfbDetailChannel = null;
        _lastSfbDetailStopbandCount = -1;

        double curFreq = GetStageFreqInMhz();
        var resolved = _sfbDraft.Resolve(curFreq, _sfbStateChannelOverride);

        for (int i = 0; i < _sfbDraft.Channels.Count; i++)
        {
            int idx = i;
            var ch = _sfbDraft.Channels[i];
            bool isActive = !resolved.AllDisabled && resolved.Index == idx;

            var rowBorder = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(2, 3, 2, 3),
                Margin = new Thickness(0, 0, 0, 4),
                Opacity = ch.Enabled ? 1.0 : 0.6
            };
            rowBorder.SetResourceReference(Border.BackgroundProperty, isActive ? "AccentSoftBrush" : ch.Enabled ? "GlassCardBrush" : "BypassSurfaceBrush");
            rowBorder.SetResourceReference(Border.BorderBrushProperty, isActive ? "AccentBorderBrush" : "HairlineBrush");

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star), MinWidth = 54 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star), MinWidth = 68 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star), MinWidth = 58 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star), MinWidth = 58 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.82, GridUnitType.Star), MinWidth = 46 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.72, GridUnitType.Star), MinWidth = 42 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.82, GridUnitType.Star), MinWidth = 48 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });

            // 0: Active channel selector button
            var selBtn = new Button
            {
                Content = isActive ? Pick("当前", "Act") : Pick("选通", "Sel"),
                Style = (Style)FindResource(isActive ? "ActivePillButton" : "MiniPillButton"),
                Height = 24,
                Padding = new Thickness(4, 0, 4, 0),
                FontSize = 12.0,
                IsEnabled = ch.Enabled,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(1, 0, 3, 0)
            };
            selBtn.Click += (_, _) =>
            {
                bool isNonNominal = _app.Project.ActiveState > 0 && _app.Project.ActiveState < _app.Project.States.Count;
                if (isNonNominal)
                {
                    _sfbStateChannelOverride = idx;
                }
                else
                {
                    _sfbDraft.AutoSelectByFreq = false;
                    SfbAutoFreqCheck.IsChecked = false;
                    _sfbDraft.ActiveChannel = idx;
                }
                BuildSfbChannelRows();
                SyncSfbSummaryFields();
            };
            Grid.SetColumn(selBtn, 0);
            g.Children.Add(selBtn);

            // 1: Enabled checkbox
            var enChk = new CheckBox
            {
                IsChecked = ch.Enabled,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Pick("勾选启用该滤波段；取消勾选则该段停用不参与选通", "Enable this filter channel; uncheck to disable")
            };
            enChk.Checked += (_, _) => { ch.Enabled = true; BuildSfbChannelRows(); SyncSfbSummaryFields(); };
            enChk.Unchecked += (_, _) => { ch.Enabled = false; BuildSfbChannelRows(); SyncSfbSummaryFields(); };
            Grid.SetColumn(enChk, 1);
            g.Children.Add(enChk);

            // 2: Channel Name
            var nameBox = new TextBox { Text = ch.Name, Height = 24, FontSize = 11, Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(2, 0, 2, 0) };
            nameBox.TextChanged += (_, _) => { ch.Name = nameBox.Text.Trim(); UpdatePreview(); };
            Grid.SetColumn(nameBox, 2);
            g.Children.Add(nameBox);

            bool isBsfCh = !ch.IsThru && ch.FilterType == FilterType.BandStop;

            // 3: Filter Type / Thru combo
            var typeCombo = new ComboBox
            {
                Height = 24,
                FontSize = 12.0,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 2, 0),
                ItemsSource = new[] { "BPF", "LPF", "HPF", Pick("BSF(阻)", "BSF"), Pick("直通", "Thru") },
                SelectedIndex = ch.IsThru ? 4 : ch.FilterType switch
                {
                    FilterType.LowPass => 1,
                    FilterType.HighPass => 2,
                    FilterType.BandStop => 3,
                    _ => 0
                }
            };
            if (isBsfCh)
                typeCombo.SetResourceReference(Control.BorderBrushProperty, "WarningBrush");
            Grid.SetColumn(typeCombo, 3);
            g.Children.Add(typeCombo);

            // 4: Freq Start (or BSF Notch Start)
            var f1Box = new TextBox
            {
                Text = ch.FreqStartMhz.ToString("0.######", CultureInfo.InvariantCulture),
                Height = 24,
                FontSize = 11,
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(2, 0, 2, 0),
                IsEnabled = !ch.IsThru && ch.FilterType != FilterType.LowPass,
                ToolTip = isBsfCh
                    ? Pick("带阻陷波阻带起频 (MHz，支持 2.4G 后缀)", "Notch stopband start (MHz; supports 2.4G)")
                    : Pick("通带起频 / 高通截止频率 (MHz，支持 2G 后缀)", "Passband start / HPF cutoff (MHz; supports 2G)")
            };
            if (isBsfCh)
                f1Box.SetResourceReference(Control.BorderBrushProperty, "WarningBorderBrush");
            f1Box.TextChanged += (_, _) =>
            {
                if (FreqRangeParser.TryParseSingleFreqMhz(f1Box.Text.Trim(), out double v, defaultUnitIsGhz: false, allowZero: true) && v >= 0.0)
                {
                    ch.FreqStartMhz = Math.Max(v, 0.0);
                    SyncSfbSummaryFields();
                }
                else
                {
                    RefreshValidationAndImpact();
                }
            };
            Grid.SetColumn(f1Box, 4);
            g.Children.Add(f1Box);

            // 5: Freq Stop (or BSF Notch Stop)
            var f2Box = new TextBox
            {
                Text = ch.FreqStopMhz.ToString("0.######", CultureInfo.InvariantCulture),
                Height = 24,
                FontSize = 11,
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(2, 0, 2, 0),
                IsEnabled = !ch.IsThru && ch.FilterType != FilterType.HighPass,
                ToolTip = isBsfCh
                    ? Pick("带阻陷波阻带止频 (MHz，支持 2.5G 后缀)", "Notch stopband stop (MHz; supports 2.5G)")
                    : Pick("通带止频 / 低通截止频率 (MHz，支持 4G 后缀)", "Passband stop / LPF cutoff (MHz; supports 4G)")
            };
            if (isBsfCh)
                f2Box.SetResourceReference(Control.BorderBrushProperty, "WarningBorderBrush");
            f2Box.TextChanged += (_, _) =>
            {
                if (FreqRangeParser.TryParseSingleFreqMhz(f2Box.Text.Trim(), out double v, defaultUnitIsGhz: false) && v >= 0.0)
                {
                    ch.FreqStopMhz = Math.Max(v, 0.0);
                    SyncSfbSummaryFields();
                }
                else
                {
                    RefreshValidationAndImpact();
                }
            };
            Grid.SetColumn(f2Box, 5);
            g.Children.Add(f2Box);

            // 6: Insertion Loss
            var ilBox = new TextBox
            {
                Text = ch.InsertionLossDb.ToString("0.####", CultureInfo.InvariantCulture),
                Height = 24,
                FontSize = 11,
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(2, 0, 2, 0),
                ToolTip = Pick("该通道通带插损 IL (dB，输正负均可，自动按损耗计入)", "Channel passband IL (dB; positive or negative treated as loss)")
            };
            ilBox.TextChanged += (_, _) =>
            {
                if (double.TryParse(ilBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v))
                {
                    ch.InsertionLossDb = Math.Clamp(Math.Abs(v), 0.0, 60.0);
                    SyncSfbSummaryFields();
                }
                else
                {
                    RefreshValidationAndImpact();
                }
            };
            Grid.SetColumn(ilBox, 6);
            g.Children.Add(ilBox);

            // 7: In-band Passband Ripple (dB)
            var rippleBox = new TextBox
            {
                Text = ch.PassbandRippleDb > 0.0 ? ch.PassbandRippleDb.ToString("0.####", CultureInfo.InvariantCulture) : "",
                Height = 24,
                FontSize = 11,
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(2, 0, 2, 0),
                IsEnabled = !ch.IsThru,
                ToolTip = Pick("该通道通带内插损波动 / 纹波 (dB，留空为 0 平坦)", "Channel in-band ripple (dB; blank = flat)")
            };
            rippleBox.TextChanged += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(rippleBox.Text))
                    ch.PassbandRippleDb = 0.0;
                else if (double.TryParse(rippleBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v))
                    ch.PassbandRippleDb = Math.Clamp(v, 0.0, 10.0);
                RefreshValidationAndImpact();
            };
            Grid.SetColumn(rippleBox, 7);
            g.Children.Add(rippleBox);

            // 8: Stopband Rejection (or BSF Notch Depth)
            var rejBox = new TextBox
            {
                Text = ch.RejectionDb.ToString("0.####", CultureInfo.InvariantCulture),
                Height = 24,
                FontSize = 11,
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(2, 0, 2, 0),
                IsEnabled = !ch.IsThru,
                ToolTip = isBsfCh
                    ? Pick("带阻陷波阻带深度 (dB，输正负均可，自动按抑制度计入)", "Notch stopband depth (dB; positive or negative treated as attenuation)")
                    : Pick("带外默认抑制 (dB，输正负均可，自动按抑制度计入)", "Default OOB rejection (dB; positive or negative treated as attenuation)")
            };
            if (isBsfCh)
                rejBox.SetResourceReference(Control.BorderBrushProperty, "WarningBorderBrush");
            rejBox.TextChanged += (_, _) =>
            {
                if (double.TryParse(rejBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v))
                    ch.RejectionDb = Math.Clamp(Math.Abs(v), 0.0, 140.0);
                RefreshValidationAndImpact();
            };
            Grid.SetColumn(rejBox, 8);
            g.Children.Add(rejBox);

            typeCombo.SelectionChanged += (_, _) =>
            {
                int si = typeCombo.SelectedIndex;
                ch.IsThru = si == 4;
                if (!ch.IsThru)
                {
                    ch.FilterType = si switch
                    {
                        1 => FilterType.LowPass,
                        2 => FilterType.HighPass,
                        3 => FilterType.BandStop,
                        _ => FilterType.BandPass
                    };
                }
                else
                {
                    ch.RejectionDb = 0.0;
                    if (ch.InsertionLossDb > 3.0) ch.InsertionLossDb = 2.2;
                    if (ch.StopbandBands != null)
                        foreach (var sb in ch.StopbandBands) _sfbStopbandDraftText.Remove(sb);
                }
                BuildSfbChannelRows();
                SyncSfbSummaryFields();
            };

            // 9: Delete button
            var delBtn = new Button
            {
                Content = "×",
                Style = (Style)FindResource("MiniPillButton"),
                Height = 24,
                Width = 24,
                Padding = new Thickness(0),
                FontSize = 12,
                IsEnabled = _sfbDraft.Channels.Count > 1,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                ToolTip = Pick("删除该通道", "Delete this channel")
            };
            delBtn.SetResourceReference(Control.ForegroundProperty, "DangerTextBrush");
            delBtn.Click += (_, _) =>
            {
                if (_sfbDraft.Channels.Count <= 1) return;
                if (_sfbDraft.Channels[idx].StopbandBands != null)
                    foreach (var sb in _sfbDraft.Channels[idx].StopbandBands) _sfbStopbandDraftText.Remove(sb);
                _sfbDraft.Channels.RemoveAt(idx);
                if (idx < _sfbDraft.ActiveChannel)
                    _sfbDraft.ActiveChannel--;
                else if (_sfbDraft.ActiveChannel >= _sfbDraft.Channels.Count)
                    _sfbDraft.ActiveChannel = Math.Max(_sfbDraft.Channels.Count - 1, 0);
                if (_sfbStateChannelOverride.HasValue)
                {
                    if (idx == _sfbStateChannelOverride.Value) _sfbStateChannelOverride = null;
                    else if (idx < _sfbStateChannelOverride.Value) _sfbStateChannelOverride--;
                }
                BuildSfbChannelRows();
                SyncSfbSummaryFields();
            };
            Grid.SetColumn(delBtn, 9);
            g.Children.Add(delBtn);

            rowBorder.Child = g;
            SfbChannelsPanel.Children.Add(rowBorder);
            _sfbRowControls.Add(new SfbRowControl
            {
                RowBorder = rowBorder,
                SelBtn = selBtn,
                Index = idx,
                F1Box = f1Box,
                F2Box = f2Box,
                IlBox = ilBox,
                RippleBox = rippleBox,
                RejBox = rejBox
            });
        }

        RefreshSfbActiveDetailPanel(forceRebuildStopbands: true);
        RefreshValidationAndImpact();
    }

    private FilterBankChannel? GetActiveSfbChannel()
    {
        if (_sfbDraft == null) return null;
        var resolved = _sfbDraft.Resolve(GetStageFreqInMhz(), _sfbStateChannelOverride);
        return resolved.AllDisabled ? null : resolved.Channel;
    }

    private void RefreshSfbActiveDetailPanel(bool forceRebuildStopbands = false)
    {
        if (SfbActiveDetailCard == null) return;
        var ch = GetActiveSfbChannel();
        if (ch == null || ch.IsThru)
        {
            _lastSfbDetailChannel = null;
            _lastSfbDetailStopbandCount = -1;
            _sfbActiveStopbandControls.Clear();
            SfbActiveDetailCard.Visibility = Visibility.Collapsed;
            return;
        }

        SfbActiveDetailCard.Visibility = Visibility.Visible;
        bool isBsf = ch.FilterType == FilterType.BandStop;
        SfbDetailHeaderText.Text = Pick(
            $"当前通道详细频响：{ch.Name} · {(isBsf ? "带阻 BSF" : ch.FilterType.DisplayName())} ({ch.FreqRangeShort()})",
            $"Active Channel Response: {ch.Name} · {(isBsf ? "Band-Stop BSF" : ch.FilterType.DisplayName())} ({ch.FreqRangeShort()})");
        SfbDetailHeaderText.SetResourceReference(TextBlock.ForegroundProperty, isBsf ? "WarningTextBrush" : "AccentTextBrush");

        SfbActiveBsfLowPanel.Visibility = isBsf ? Visibility.Visible : Visibility.Collapsed;
        SfbActiveBsfHighPanel.Visibility = isBsf ? Visibility.Visible : Visibility.Collapsed;
        SfbBsfGapCol.Width = isBsf ? new GridLength(8) : new GridLength(0);
        SfbBsfLowCol.Width = isBsf ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        SfbBsfMidGapCol.Width = isBsf ? new GridLength(8) : new GridLength(0);
        SfbBsfHighCol.Width = isBsf ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

        _sfbDetailSyncing = true;
        try
        {
            string edgeStr = ch.BandEdgeLossDb > 0.0 ? ch.BandEdgeLossDb.ToString("0.####", CultureInfo.InvariantCulture) : "";
            if (!SfbActiveEdgeBox.IsKeyboardFocused && SfbActiveEdgeBox.Text != edgeStr)
                SfbActiveEdgeBox.Text = edgeStr;

            int order = Math.Clamp(ch.FilterOrder <= 0 ? 5 : ch.FilterOrder, 2, 15);
            int ordIdx = Array.IndexOf(StandardFilterOrders, order);
            if (ordIdx < 0) ordIdx = 3;
            if (SfbActiveOrderCombo.SelectedIndex != ordIdx)
                SfbActiveOrderCombo.SelectedIndex = ordIdx;

            string bsfLowStr = ch.BsfPassLowMhz?.ToString("0.######", CultureInfo.InvariantCulture) ?? "";
            string bsfHighStr = ch.BsfPassHighMhz?.ToString("0.######", CultureInfo.InvariantCulture) ?? "";
            if (!SfbActiveBsfLowBox.IsKeyboardFocused && SfbActiveBsfLowBox.Text != bsfLowStr)
                SfbActiveBsfLowBox.Text = bsfLowStr;
            if (!SfbActiveBsfHighBox.IsKeyboardFocused && SfbActiveBsfHighBox.Text != bsfHighStr)
                SfbActiveBsfHighBox.Text = bsfHighStr;
        }
        finally
        {
            _sfbDetailSyncing = false;
        }

        int sbCount = ch.StopbandBands?.Count ?? 0;
        if (forceRebuildStopbands || !ReferenceEquals(_lastSfbDetailChannel, ch) || _lastSfbDetailStopbandCount != sbCount)
        {
            _lastSfbDetailChannel = ch;
            _lastSfbDetailStopbandCount = sbCount;
            RebuildSfbActiveStopbandRows(ch);
        }
    }

    private void RebuildSfbActiveStopbandRows(FilterBankChannel ch)
    {
        if (SfbActiveStopbandsPanel == null || SfbActiveStopbandsHost == null) return;
        ch.StopbandBands ??= new List<FilterStopbandSpec>();
        SfbActiveStopbandsPanel.Children.Clear();
        _sfbActiveStopbandControls.Clear();
        SfbActiveStopbandsHost.Visibility = ch.StopbandBands.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        for (int i = 0; i < ch.StopbandBands.Count; i++)
        {
            int idx = i;
            var spec = ch.StopbandBands[idx];
            _sfbStopbandDraftText.TryGetValue(spec, out var rawDraft);
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });

            var f1Box = new TextBox
            {
                Text = rawDraft?.F1 ?? spec.FreqStartMhz.ToString("0.######", CultureInfo.InvariantCulture),
                Height = 23, FontSize = 12.0, Padding = new Thickness(4, 0, 4, 0), IsUndoEnabled = false
            };
            var f2Box = new TextBox
            {
                Text = rawDraft?.F2 ?? spec.FreqStopMhz.ToString("0.######", CultureInfo.InvariantCulture),
                Height = 23, FontSize = 12.0, Padding = new Thickness(4, 0, 4, 0), IsUndoEnabled = false
            };
            var rejBox = new TextBox
            {
                Text = rawDraft?.Rej ?? spec.RejectionDb.ToString("0.####", CultureInfo.InvariantCulture),
                Height = 23, FontSize = 12.0, Padding = new Thickness(4, 0, 4, 0), TextAlignment = TextAlignment.Center, IsUndoEnabled = false
            };
            void RecordRawDraft() => _sfbStopbandDraftText[spec] = new StopbandRawDraft(f1Box.Text, f2Box.Text, rejBox.Text);

            Typography.SetNumeralAlignment(f1Box, FontNumeralAlignment.Tabular);
            f1Box.TextChanged += (_, _) =>
            {
                RecordRawDraft();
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
                    RecordRawDraft();
                }
            };
            Grid.SetColumn(f1Box, 0);
            row.Children.Add(f1Box);

            var tilde = new TextBlock { Text = "~", FontSize = 12.0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            tilde.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Grid.SetColumn(tilde, 1);
            row.Children.Add(tilde);

            Typography.SetNumeralAlignment(f2Box, FontNumeralAlignment.Tabular);
            f2Box.TextChanged += (_, _) =>
            {
                RecordRawDraft();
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
                    RecordRawDraft();
                }
            };
            Grid.SetColumn(f2Box, 2);
            row.Children.Add(f2Box);

            var geLbl = new TextBlock { Text = Pick("抑 ≥", "Rej ≥"), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            geLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Grid.SetColumn(geLbl, 3);
            row.Children.Add(geLbl);

            Typography.SetNumeralAlignment(rejBox, FontNumeralAlignment.Tabular);
            rejBox.TextChanged += (_, _) =>
            {
                RecordRawDraft();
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
                    RecordRawDraft();
                }
            };
            Grid.SetColumn(rejBox, 4);
            row.Children.Add(rejBox);

            var dbLbl = new TextBlock { Text = "dB", FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            dbLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Grid.SetColumn(dbLbl, 5);
            row.Children.Add(dbLbl);

            var delBtn = new Button
            {
                Content = "×",
                Style = (Style)FindResource("MiniPillButton"),
                Height = 21, Width = 21, Padding = new Thickness(0), FontSize = 12.0, Cursor = Cursors.Hand
            };
            delBtn.SetResourceReference(Control.ForegroundProperty, "DangerTextBrush");
            delBtn.Click += (_, _) =>
            {
                if (idx >= 0 && idx < ch.StopbandBands.Count)
                {
                    _sfbStopbandDraftText.Remove(ch.StopbandBands[idx]);
                    ch.StopbandBands.RemoveAt(idx);
                    _lastSfbDetailStopbandCount = ch.StopbandBands.Count;
                    RebuildSfbActiveStopbandRows(ch);
                    RefreshValidationAndImpact();
                }
            };
            Grid.SetColumn(delBtn, 6);
            row.Children.Add(delBtn);

            _sfbActiveStopbandControls.Add(new StopbandRowControls(f1Box, f2Box, rejBox, spec));
            SfbActiveStopbandsPanel.Children.Add(row);
        }
    }

    private void SfbActiveEdge_Changed(object sender, TextChangedEventArgs e)
    {
        if (_sfbDetailSyncing) return;
        var ch = GetActiveSfbChannel();
        if (ch == null || ch.IsThru) return;
        if (string.IsNullOrWhiteSpace(SfbActiveEdgeBox.Text))
            ch.BandEdgeLossDb = 0.0;
        else if (TryParse(SfbActiveEdgeBox, out double v))
            ch.BandEdgeLossDb = Math.Clamp(v, 0.0, 15.0);
        RefreshValidationAndImpact();
    }

    private void SfbActiveOrder_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_sfbDetailSyncing) return;
        var ch = GetActiveSfbChannel();
        if (ch == null || ch.IsThru) return;
        int ordIdx = Math.Clamp(SfbActiveOrderCombo.SelectedIndex, 0, StandardFilterOrders.Length - 1);
        ch.FilterOrder = StandardFilterOrders[ordIdx];
        RefreshValidationAndImpact();
    }

    private void SfbActiveBsfEdge_Changed(object sender, TextChangedEventArgs e)
    {
        if (_sfbDetailSyncing) return;
        var ch = GetActiveSfbChannel();
        if (ch == null || ch.IsThru || ch.FilterType != FilterType.BandStop) return;
        ch.BsfPassLowMhz = string.IsNullOrWhiteSpace(SfbActiveBsfLowBox.Text) ? null
            : TryParseFreqMhz(SfbActiveBsfLowBox, out double pl, allowZero: true) ? Math.Max(pl, 0.0) : ch.BsfPassLowMhz;
        ch.BsfPassHighMhz = string.IsNullOrWhiteSpace(SfbActiveBsfHighBox.Text) ? null
            : TryParseFreqMhz(SfbActiveBsfHighBox, out double ph) ? Math.Max(ph, 0.0) : ch.BsfPassHighMhz;
        RefreshValidationAndImpact();
    }

    private void SfbAddStopband_Click(object sender, RoutedEventArgs e)
    {
        var ch = GetActiveSfbChannel();
        if (ch == null || ch.IsThru) return;
        ch.StopbandBands ??= new List<FilterStopbandSpec>();
        double baseRej = Math.Clamp(ch.RejectionDb > 0 ? ch.RejectionDb : 50.0, 10.0, 120.0);
        double lo = Math.Min(ch.FreqStartMhz, ch.FreqStopMhz);
        double hi = Math.Max(ch.FreqStartMhz, ch.FreqStopMhz);
        double bw = Math.Max(hi - lo, 200.0);

        double sLo, sHi;
        if (ch.FilterType == FilterType.LowPass)
        {
            double fc = Math.Max(ch.FreqStopMhz, 100.0);
            sLo = Math.Round(fc * 1.25, 1);
            sHi = Math.Round(Math.Max(fc * 3.0, sLo + 500.0), 1);
        }
        else if (ch.FilterType == FilterType.HighPass)
        {
            double fc = Math.Max(ch.FreqStartMhz, 100.0);
            sLo = 0.0;
            sHi = Math.Round(Math.Max(fc * 0.75, 10.0), 1);
        }
        else if (ch.FilterType == FilterType.BandStop) { sLo = Math.Round(lo, 1); sHi = Math.Round(Math.Max(hi, lo + 100.0), 1); }
        else if (!ch.StopbandBands.Any(b => b.FreqStopMhz <= lo) && lo > bw * 0.3) { sLo = 0.0; sHi = Math.Round(Math.Max(lo - bw * 0.25, 1.0), 1); }
        else { sLo = Math.Round(hi + bw * 0.25, 1); sHi = Math.Round(Math.Max(hi * 2.2, sLo + bw * 2.0), 1); }

        ch.StopbandBands.Add(new FilterStopbandSpec { FreqStartMhz = sLo, FreqStopMhz = sHi, RejectionDb = baseRej });
        _lastSfbDetailChannel = ch;
        _lastSfbDetailStopbandCount = ch.StopbandBands.Count;
        RebuildSfbActiveStopbandRows(ch);
        RefreshValidationAndImpact();
    }

    private void SfbAutoStopbands_Click(object sender, RoutedEventArgs e)
    {
        var ch = GetActiveSfbChannel();
        if (ch == null || ch.IsThru) return;
        ch.StopbandBands ??= new List<FilterStopbandSpec>();
        foreach (var oldSb in ch.StopbandBands) _sfbStopbandDraftText.Remove(oldSb);
        ch.StopbandBands.Clear();

        double lo = Math.Min(ch.FreqStartMhz, ch.FreqStopMhz);
        double hi = Math.Max(ch.FreqStartMhz, ch.FreqStopMhz);
        double baseRej = Math.Clamp(ch.RejectionDb > 0 ? ch.RejectionDb : 50.0, 20.0, 120.0);
        double nearRej = Math.Max(Math.Round(baseRej * 0.65, 0), 20.0);

        if (ch.FilterType == FilterType.LowPass)
        {
            double fc = Math.Max(ch.FreqStopMhz, 100.0);
            ch.StopbandBands.Add(new FilterStopbandSpec { FreqStartMhz = Math.Round(fc * 1.15, 1), FreqStopMhz = Math.Round(fc * 1.4, 1), RejectionDb = nearRej });
            ch.StopbandBands.Add(new FilterStopbandSpec { FreqStartMhz = Math.Round(fc * 1.4, 1), FreqStopMhz = Math.Round(fc * 3.0, 1), RejectionDb = baseRej });
        }
        else if (ch.FilterType == FilterType.HighPass)
        {
            double fc = Math.Max(ch.FreqStartMhz, 100.0);
            ch.StopbandBands.Add(new FilterStopbandSpec { FreqStartMhz = 0.0, FreqStopMhz = Math.Round(fc * 0.65, 1), RejectionDb = baseRej });
            ch.StopbandBands.Add(new FilterStopbandSpec { FreqStartMhz = Math.Round(fc * 0.65, 1), FreqStopMhz = Math.Round(fc * 0.85, 1), RejectionDb = nearRej });
        }
        else if (ch.FilterType == FilterType.BandStop)
        {
            if (hi <= lo) hi = lo + 100.0;
            double bw = hi - lo;
            double mid = 0.5 * (lo + hi);
            int dec = bw < 2.0 ? 4 : 1;
            double sbLo = Math.Round(lo, dec), sbHi = Math.Round(hi, dec);
            if (sbHi <= sbLo) { sbLo = lo; sbHi = hi; }
            ch.StopbandBands.Add(new FilterStopbandSpec { FreqStartMhz = sbLo, FreqStopMhz = sbHi, RejectionDb = baseRej });
            double inLo = Math.Round(mid - bw * 0.25, dec), inHi = Math.Round(mid + bw * 0.25, dec);
            if (inHi <= inLo) { inLo = mid - bw * 0.25; inHi = mid + bw * 0.25; }
            if (inHi > inLo)
                ch.StopbandBands.Add(new FilterStopbandSpec { FreqStartMhz = inLo, FreqStopMhz = inHi, RejectionDb = Math.Min(baseRej + 10.0, 110.0) });
            if (!ch.BsfPassLowMhz.HasValue && lo > bw * 0.6) ch.BsfPassLowMhz = Math.Round(lo - bw * 0.5, dec);
            if (!ch.BsfPassHighMhz.HasValue) ch.BsfPassHighMhz = Math.Round(hi + bw * 0.5, dec);
        }
        else
        {
            double bw = Math.Max(hi - lo, 200.0);
            double lowFar = Math.Round(Math.Max(lo - bw * 0.6, 0.0), 1);
            double lowNear = Math.Round(Math.Max(lo - bw * 0.2, 0.0), 1);
            if (lowFar > 1.0) ch.StopbandBands.Add(new FilterStopbandSpec { FreqStartMhz = 0.0, FreqStopMhz = lowFar, RejectionDb = baseRej });
            if (lowNear > lowFar + 1.0) ch.StopbandBands.Add(new FilterStopbandSpec { FreqStartMhz = lowFar, FreqStopMhz = lowNear, RejectionDb = nearRej });
            double hiNear = Math.Round(hi + bw * 0.2, 1);
            double hiFar = Math.Round(hi + bw * 0.6, 1);
            double hiEnd = Math.Round(Math.Max(hi * 2.2, hiFar + bw * 2.0), 1);
            ch.StopbandBands.Add(new FilterStopbandSpec { FreqStartMhz = hiNear, FreqStopMhz = hiFar, RejectionDb = nearRej });
            ch.StopbandBands.Add(new FilterStopbandSpec { FreqStartMhz = hiFar, FreqStopMhz = hiEnd, RejectionDb = baseRej });
        }

        RefreshSfbActiveDetailPanel(forceRebuildStopbands: true);
        RefreshValidationAndImpact();
    }

    private void SfbMode_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready || _sfbDraft == null) return;
        if (ReferenceEquals(sender, SfbAutoFreqCheck))
        {
            _sfbDraft.AutoSelectByFreq = SfbAutoFreqCheck.IsChecked == true;
            if (_sfbDraft.AutoSelectByFreq) _sfbStateChannelOverride = null;
        }
        else if (ReferenceEquals(sender, SfbOobRejCheck))
        {
            _sfbDraft.ApplyOutOfBandRejection = SfbOobRejCheck.IsChecked == true;
        }
        else
        {
            _sfbDraft.AutoSelectByFreq = SfbAutoFreqCheck.IsChecked == true;
            _sfbDraft.ApplyOutOfBandRejection = SfbOobRejCheck.IsChecked == true;
        }
        BuildSfbChannelRows();
        SyncSfbSummaryFields();
    }

    private void SfbPreset4_Click(object sender, RoutedEventArgs e)
    {
        if (_sfbDraft == null) return;
        bool autoF = _sfbDraft.AutoSelectByFreq;
        bool oob = _sfbDraft.ApplyOutOfBandRejection;
        _sfbDraft = FilterBankSpec.DefaultBroadband4Band();
        _sfbStopbandDraftText.Clear();
        _sfbDraft.AutoSelectByFreq = autoF;
        _sfbDraft.ApplyOutOfBandRejection = oob;
        _sfbStateChannelOverride = null;
        BuildSfbChannelRows();
        SyncSfbSummaryFields();
    }

    private void SfbPreset6_Click(object sender, RoutedEventArgs e)
    {
        if (_sfbDraft == null) return;
        bool autoF = _sfbDraft.AutoSelectByFreq;
        bool oob = _sfbDraft.ApplyOutOfBandRejection;
        _sfbDraft = FilterBankSpec.DefaultBroadband6Band();
        _sfbStopbandDraftText.Clear();
        _sfbDraft.AutoSelectByFreq = autoF;
        _sfbDraft.ApplyOutOfBandRejection = oob;
        _sfbStateChannelOverride = null;
        BuildSfbChannelRows();
        SyncSfbSummaryFields();
    }

    private void SfbAddBand_Click(object sender, RoutedEventArgs e)
    {
        if (_sfbDraft == null || _sfbDraft.Channels.Count >= 12) return;
        int n = _sfbDraft.Channels.Count + 1;
        double lastStop = _sfbDraft.Channels.Where(c => !c.IsThru).Select(c => c.FreqStopMhz).DefaultIfEmpty(2000.0).Max();
        _sfbDraft.Channels.Add(new FilterBankChannel
        {
            Id = $"ch{n}-{Guid.NewGuid().ToString("N")[..3]}",
            Name = $"CH{n}",
            Enabled = true,
            FilterType = FilterType.BandPass,
            FreqStartMhz = lastStop,
            FreqStopMhz = lastStop + 2000.0,
            InsertionLossDb = 4.5,
            RejectionDb = 50.0
        });
        BuildSfbChannelRows();
        SyncSfbSummaryFields();
    }

    private void SfbAddThru_Click(object sender, RoutedEventArgs e)
    {
        if (_sfbDraft == null || _sfbDraft.Channels.Count >= 12) return;
        _sfbDraft.Channels.Add(new FilterBankChannel
        {
            Id = $"thru-{Guid.NewGuid().ToString("N")[..3]}",
            Name = Pick("直通", "Thru"),
            Enabled = true,
            IsThru = true,
            FilterType = FilterType.BandPass,
            FreqStartMhz = 0,
            FreqStopMhz = 0,
            InsertionLossDb = 2.2,
            RejectionDb = 0.0,
            VswrIn = 1.4,
            VswrOut = 1.4
        });
        BuildSfbChannelRows();
        SyncSfbSummaryFields();
    }
}
