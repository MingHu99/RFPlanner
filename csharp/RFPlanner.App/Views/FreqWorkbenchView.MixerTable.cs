using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

/// <summary>
/// Multi-stage N-row mixer conversion plan table, inline LO/IF/Mode editing,
/// live per-stage in-band spur status badges, and FreqPlanMapCanvas / CascadedImagePage sync.
/// </summary>
public partial class FreqWorkbenchView
{
    private static readonly double[] StandardIfMhz = [70, 140, 300, 750, 1200, 1500, 2400, 3600, 5100];
    private static readonly double[] StandardTxOutMhz = [1200, 2400, 3600, 6000, 8000, 10000, 12000, 15000, 18000];

    private sealed class LoCandidateItem
    {
        public double LoFreqMhz { get; init; }
        public MixerMode Mode { get; init; }
        public string LoText { get; init; } = "";
        public string ModeTag { get; init; } = "";
        public override string ToString() => LoText;
    }

    private sealed class MixerRowHandle
    {
        public int StageIdx { get; set; }
        public int ActiveOrdinal { get; set; }
        public int RowIndex { get; init; }
        public double FreqInMhz { get; set; }
        public double FreqOutMhz { get; set; }
        public double LoFreqMhz { get; set; }
        public string LastFormattedLoText { get; set; } = "";
        public string LastFormattedOutText { get; set; } = "";
        public string LastCandSig { get; set; } = "";
        public FreqDisplayUnit? LastIfUnit { get; set; }
        public bool? LastOutPresetIsUp { get; set; }
        public required Border RowBorder { get; init; }
        public required Border ActiveAccentBar { get; init; }
        public required TextBlock NameText { get; init; }
        public required TextBlock SubText { get; init; }
        public required TextBlock InFreqText { get; init; }
        public required ComboBox ModeCombo { get; init; }
        public required ComboBox LoCombo { get; init; }
        public required ComboBox OutCombo { get; init; }
        public required TextBlock ImageText { get; init; }
        public required TextBlock ImageSubText { get; init; }
        public required Border SpurBadge { get; init; }
        public required TextBlock SpurBadgeText { get; init; }
        public required CheckBox AutoTrackCheck { get; init; }
        public required MenuItem BypassMenuItem { get; init; }
        public required MenuItem DeleteMenuItem { get; init; }
    }

    private void RebuildRows(List<(int StageIdx, bool Bypassed, int ActiveOrd)> mixers)
    {
        MixerRowsPanel.Children.Clear();
        _rowHandles.Clear();

        for (int rIdx = 0; rIdx < mixers.Count; rIdx++)
        {
            int si = mixers[rIdx].StageIdx;
            var rowBorder = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0),
                Cursor = Cursors.Hand
            };
            rowBorder.SetResourceReference(Border.BorderBrushProperty, "TableGridLineBrush");
            rowBorder.SetResourceReference(Border.BackgroundProperty, rIdx % 2 == 0 ? "TableRowBrush" : "TableAltRowBrush");

            var outerDock = new DockPanel();
            var accentBar = new Border
            {
                Width = 3,
                VerticalAlignment = VerticalAlignment.Stretch,
                Visibility = Visibility.Hidden
            };
            accentBar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            DockPanel.SetDock(accentBar, Dock.Left);
            outerDock.Children.Add(accentBar);

            var grid = new Grid { Margin = new Thickness(7, 6, 10, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.22, GridUnitType.Star), MinWidth = 102 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.78, GridUnitType.Star), MinWidth = 82 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.18, GridUnitType.Star), MinWidth = 126 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.82, GridUnitType.Star), MinWidth = 82 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.82, GridUnitType.Star), MinWidth = 82 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.16, GridUnitType.Star), MinWidth = 108 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.96, GridUnitType.Star), MinWidth = 96 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });

            // Col 0: Stage Name & Clean Part Number
            var nameStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            var nameTxt = new TextBlock { FontSize = 12, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
            nameTxt.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            var subTxt = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            subTxt.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            nameStack.Children.Add(nameTxt);
            nameStack.Children.Add(subTxt);
            Grid.SetColumn(nameStack, 0);
            grid.Children.Add(nameStack);

            // Col 1: Auto-Cascaded Input Frequency Badge
            var inBadge = new Border
            {
                Height = 26,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(3, 0, 3, 0),
                Margin = new Thickness(6, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Pick("自动由上游链路/前级混频输出级联推算", "Cascaded automatically from upstream stage or prior mixer output")
            };
            inBadge.SetResourceReference(Border.BackgroundProperty, "InputReadOnlyBgBrush");
            inBadge.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
            var inFreqTxt = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Typography.SetNumeralAlignment(inFreqTxt, FontNumeralAlignment.Tabular);
            inFreqTxt.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            inBadge.Child = inFreqTxt;
            Grid.SetColumn(inBadge, 1);
            grid.Children.Add(inBadge);

            // Col 2: Conversion Mode ComboBox
            var modeCombo = new ComboBox
            {
                Margin = new Thickness(6, 0, 4, 0),
                ToolTip = Pick("切换变频关系（保持当前目标输出并自动重算本振 LO）", "Switch mixing mode (keeps target output and recalculates LO)")
            };
            modeCombo.Items.Add(Pick("高本振 (LO − RF)", "High LO (LO − RF)"));
            modeCombo.Items.Add(Pick("低本振 (RF − LO)", "Low LO (RF − LO)"));
            modeCombo.Items.Add(Pick("低本振上变频 (IF + LO)", "Low-LO Up (IF + LO)"));
            modeCombo.Items.Add(Pick("高本振上变频 (LO − IF)", "High-LO Up (LO − IF)"));
            Grid.SetColumn(modeCombo, 2);
            grid.Children.Add(modeCombo);

            // Col 3: LO Editable ComboBox with Smart Candidates
            var loCombo = new ComboBox
            {
                IsEditable = true,
                IsTextSearchEnabled = false,
                Margin = new Thickness(6, 0, 4, 0),
                ToolTip = Pick("下拉可选匹配本振方案，或直接输入频率（支持 17.1G / 4000M 后缀或当前单位）后回车", "Pick a candidate LO or type a frequency (e.g. 17.1G / 4000M) and press Enter")
            };
            TextSearch.SetTextPath(loCombo, "LoText");
            loCombo.ItemTemplate = BuildLoCandidateTemplate();
            Grid.SetColumn(loCombo, 3);
            grid.Children.Add(loCombo);

            // Col 4: Output Target IF/RF Editable ComboBox
            var outCombo = new ComboBox
            {
                IsEditable = true,
                IsTextSearchEnabled = false,
                Margin = new Thickness(6, 0, 4, 0),
                ToolTip = Pick("选择常用中频或直接输入目标输出频点，回车自动反算 LO 并级联刷新后级混频", "Select standard IF or type target output frequency; Enter solves LO and updates downstream mixers")
            };
            Grid.SetColumn(outCombo, 4);
            grid.Children.Add(outCombo);

            // Col 5: Local Image + Preselector Rejection
            var imgStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
            var imgTxt = new TextBlock { FontSize = 12, FontWeight = FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
            Typography.SetNumeralAlignment(imgTxt, FontNumeralAlignment.Tabular);
            var imgSubTxt = new TextBlock { FontSize = 11, FontWeight = FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, Visibility = Visibility.Collapsed };
            Typography.SetNumeralAlignment(imgSubTxt, FontNumeralAlignment.Tabular);
            imgStack.Children.Add(imgTxt);
            imgStack.Children.Add(imgSubTxt);
            Grid.SetColumn(imgStack, 5);
            grid.Children.Add(imgStack);

            // Col 6: NEW Live In-Band Spur Status Badge
            var spurBadge = new Border
            {
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(6, 0, 4, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            var spurBadgeTxt = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Typography.SetNumeralAlignment(spurBadgeTxt, FontNumeralAlignment.Tabular);
            spurBadge.Child = spurBadgeTxt;
            Grid.SetColumn(spurBadge, 6);
            grid.Children.Add(spurBadge);

            // Col 7: Auto-Track LO Checkbox
            var trackChk = new CheckBox
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Pick("勾选后输入频率变化时自动跟踪本振 LO 以维持目标输出中频恒定", "Auto-track LO when input frequency changes to keep target IF constant")
            };
            Grid.SetColumn(trackChk, 7);
            grid.Children.Add(trackChk);

            // Col 8: Overflow Action Menu
            var moreMenu = new ContextMenu();
            var miEdit = new MenuItem { Header = Pick("编辑混频器参数…", "Edit Mixer Parameters…") };
            var miBypass = new MenuItem { Header = Pick("旁路此混频级", "Bypass Mixer Stage") };
            var miDelete = new MenuItem { Header = Pick("删除此混频级", "Delete Mixer Stage") };
            moreMenu.Items.Add(miEdit);
            moreMenu.Items.Add(miBypass);
            moreMenu.Items.Add(new Separator());
            moreMenu.Items.Add(miDelete);
            var moreBtn = new Button
            {
                Content = "⋯",
                Width = 28,
                Padding = new Thickness(0),
                Style = (Style)FindResource("CompactPillButton"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                ContextMenu = moreMenu,
                ToolTip = Pick("编辑参数 / 旁路 / 删除", "Edit / Bypass / Delete")
            };
            moreBtn.Click += (_, _) =>
            {
                moreMenu.PlacementTarget = moreBtn;
                moreMenu.Placement = PlacementMode.Bottom;
                moreMenu.IsOpen = true;
            };
            Grid.SetColumn(moreBtn, 8);
            grid.Children.Add(moreBtn);

            outerDock.Children.Add(grid);
            rowBorder.Child = outerDock;
            MixerRowsPanel.Children.Add(rowBorder);

            var handle = new MixerRowHandle
            {
                StageIdx = si,
                ActiveOrdinal = mixers[rIdx].ActiveOrd,
                RowIndex = rIdx,
                RowBorder = rowBorder,
                ActiveAccentBar = accentBar,
                NameText = nameTxt,
                SubText = subTxt,
                InFreqText = inFreqTxt,
                ModeCombo = modeCombo,
                LoCombo = loCombo,
                OutCombo = outCombo,
                ImageText = imgTxt,
                ImageSubText = imgSubTxt,
                SpurBadge = spurBadge,
                SpurBadgeText = spurBadgeTxt,
                AutoTrackCheck = trackChk,
                BypassMenuItem = miBypass,
                DeleteMenuItem = miDelete
            };

            WireMixerRowEvents(handle, miEdit, miBypass, miDelete);
            _rowHandles.Add(handle);
        }
    }

    private void WireMixerRowEvents(MixerRowHandle handle, MenuItem miEdit, MenuItem miBypass, MenuItem miDelete)
    {
        handle.RowBorder.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (handle.ActiveOrdinal >= 0 && handle.ActiveOrdinal != _activeMixerOrdinal)
                SelectActiveMixerOrdinal(handle.ActiveOrdinal, handle.StageIdx);
            else if (handle.StageIdx >= 0 && handle.StageIdx < _app.Project.Stages.Count)
                _app.SelectedStageIndex = handle.StageIdx;
        };

        handle.ModeCombo.SelectionChanged += (_, _) =>
        {
            if (_syncing || handle.ModeCombo.SelectedIndex < 0) return;
            _app.SetMixerMode(handle.StageIdx, UiHelpers.IndexToMixerMode(handle.ModeCombo.SelectedIndex), handle.FreqInMhz, keepIfMhz: handle.FreqOutMhz);
        };

        handle.LoCombo.SelectionChanged += (_, _) =>
        {
            if (_syncing) return;
            if (handle.LoCombo.SelectedItem is LoCandidateItem opt)
            {
                var mx = handle.StageIdx >= 0 && handle.StageIdx < _app.Project.Stages.Count
                    ? _app.Project.Stages[handle.StageIdx].Mixer
                    : null;
                if (mx == null) return;
                _syncing = true;
                Keyboard.ClearFocus();
                _syncing = false;
                if (mx.Mode != opt.Mode)
                    _app.SetMixerMode(handle.StageIdx, opt.Mode, handle.FreqInMhz, keepIfMhz: handle.FreqOutMhz);
                else if (Math.Abs(handle.LoFreqMhz - opt.LoFreqMhz) >= 0.05)
                    _app.SetMixerLoMhz(handle.StageIdx, opt.LoFreqMhz);
            }
        };
        handle.LoCombo.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                string rawText = handle.LoCombo.Text;
                _syncing = true;
                Keyboard.ClearFocus();
                _syncing = false;
                CommitLoInput(handle, rawText);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                RestoreRowInputs(handle);
                _syncing = true;
                Keyboard.ClearFocus();
                _syncing = false;
                e.Handled = true;
            }
        };
        handle.LoCombo.LostKeyboardFocus += (_, _) =>
        {
            if (!_syncing && !handle.LoCombo.IsKeyboardFocusWithin)
                CommitLoInput(handle, handle.LoCombo.Text);
        };

        handle.OutCombo.SelectionChanged += (_, _) =>
        {
            if (_syncing) return;
            if (handle.OutCombo.SelectedItem is string picked && TryParseUnitAwareFreqMhz(picked, out double ifMhz))
            {
                _syncing = true;
                Keyboard.ClearFocus();
                _syncing = false;
                CommitOutFreq(handle, ifMhz);
            }
        };
        handle.OutCombo.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                string rawText = handle.OutCombo.Text;
                _syncing = true;
                Keyboard.ClearFocus();
                _syncing = false;
                CommitOutInput(handle, rawText);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                RestoreRowInputs(handle);
                _syncing = true;
                Keyboard.ClearFocus();
                _syncing = false;
                e.Handled = true;
            }
        };
        handle.OutCombo.LostKeyboardFocus += (_, _) =>
        {
            if (!_syncing && !handle.OutCombo.IsKeyboardFocusWithin)
                CommitOutInput(handle, handle.OutCombo.Text);
        };

        handle.AutoTrackCheck.Click += (_, _) =>
        {
            if (_syncing) return;
            _app.SetMixerAutoTrack(handle.StageIdx, handle.AutoTrackCheck.IsChecked == true, handle.FreqOutMhz);
        };

        miEdit.Click += (_, _) =>
        {
            if (handle.StageIdx < 0 || handle.StageIdx >= _app.Project.Stages.Count) return;
            _app.SelectStage(handle.StageIdx);
            var dlg = new StageEditorDialog(_app, handle.StageIdx) { Owner = Window.GetWindow(this) };
            dlg.ShowDialog();
        };

        miBypass.Click += (_, _) => _app.ToggleBypassAt(handle.StageIdx);
        miDelete.Click += (_, _) => _app.DeleteStageAt(handle.StageIdx);
    }

    private void UpdateRowsInPlace(
        EvaluationResult eval,
        List<(int StageIdx, bool Bypassed, int ActiveOrd)> mixers,
        double bwMhz,
        SpurAnalysisConfig? focusedSpurCfg)
    {
        bool isNonNominal = _app.Project.ActiveState > 0 && _app.Project.ActiveState < _app.Project.States.Count;
        var activeState = _app.Project.ActiveState >= 0 && _app.Project.ActiveState < _app.Project.States.Count
            ? _app.Project.States[_app.Project.ActiveState]
            : null;
        var mapRows = new List<FreqPlanMapCanvas.StageBandRow>();

        var activeNodes = new List<ActiveMixerNode>();
        foreach (var (si, bypassed, _) in mixers)
        {
            if (bypassed) continue;
            var st = _app.Project.Stages[si];
            var res = eval.Stages[si];
            var mx = st.Mixer!;
            double fIn = res.FreqInMhz;
            double fLo = res.EffectiveLoFreqMhz ?? mx.LoFreqMhz;
            double fOut = res.FreqOutMhz;
            activeNodes.Add(new ActiveMixerNode
            {
                StageIndex = si,
                StageNumber = si + 1,
                StageName = st.Name,
                Mode = mx.Mode,
                FreqInMhz = fIn,
                LoFreqMhz = fLo,
                FreqOutMhz = fOut,
                LocalImageMhz = FreqPlanEngine.ComputeLocalImageMhz(fIn, fLo, mx.Mode)
            });
        }
        bool multiStage = activeNodes.Count >= 2;
        bool useCascaded = multiStage && _app.EnableCascadedImages;
        var planAnalysis = FreqPlanEngine.Analyze(activeNodes, eval.Summary.EffectiveFreqMhz, bwMhz, includeCascaded: useCascaded, direction: _app.Project.Config.Direction);
        double thrDbc = _app.WhatIfThresholdDbc;

        _syncing = true;
        try
        {
            for (int k = 0; k < _rowHandles.Count && k < mixers.Count; k++)
            {
                var h = _rowHandles[k];
                var (si, bypassed, activeOrd) = mixers[k];
                h.StageIdx = si;
                h.ActiveOrdinal = activeOrd;

                var st = _app.Project.Stages[si];
                var res = eval.Stages[si];
                var mx = st.Mixer!;

                double fIn = res.FreqInMhz;
                double fLo = res.EffectiveLoFreqMhz ?? mx.LoFreqMhz;
                double fOut = bypassed ? SpurEngine.ComputeOutputFreq(fIn, fLo, mx.Mode) : res.FreqOutMhz;
                h.FreqInMhz = fIn;
                h.FreqOutMhz = fOut;
                h.LoFreqMhz = fLo;

                bool isFocused = !bypassed && si == _activeMixerStageIdx;
                h.ActiveAccentBar.Visibility = isFocused ? Visibility.Visible : Visibility.Hidden;
                h.RowBorder.SetResourceReference(Border.BackgroundProperty,
                    isFocused ? "SelectedRowBrush" : (h.RowIndex % 2 == 0 ? "TableRowBrush" : "TableAltRowBrush"));
                h.RowBorder.Opacity = bypassed ? 0.58 : 1.0;

                h.NameText.Text = $"S{si + 1} · {st.Name}";
                h.NameText.ToolTip = h.NameText.Text;
                string partTag = string.IsNullOrWhiteSpace(st.PartNumber) ? Pick("混频器", "Mixer") : st.PartNumber.Trim();
                h.SubText.Text = bypassed ? Pick($"{partTag} · 已旁路", $"{partTag} · Bypassed") : partTag;
                h.SubText.ToolTip = bypassed
                    ? Pick($"{partTag} · 已旁路", $"{partTag} · Bypassed")
                    : Pick(
                        $"{partTag} · 变频损耗 {res.StageGainDb:+0.#;-0.#;0.0} dB · LO {mx.LoDriveDbm:+0.#;-0.#;0} dBm",
                        $"{partTag} · Conv. Loss {res.StageGainDb:+0.#;-0.#;0.0} dB · LO {mx.LoDriveDbm:+0.#;-0.#;0} dBm");

                h.InFreqText.Text = FormatDisplayWithUnit(fIn);

                int modeIdx = UiHelpers.MixerModeToIndex(mx.Mode);
                if (h.ModeCombo.SelectedIndex != modeIdx) h.ModeCombo.SelectedIndex = modeIdx;
                h.ModeCombo.IsEnabled = !bypassed;
                h.LoCombo.IsEnabled = !bypassed;
                h.OutCombo.IsEnabled = !bypassed;
                h.BypassMenuItem.Header = bypassed ? Pick("恢复此混频级", "Restore Mixer Stage") : Pick("旁路此混频级", "Bypass Mixer Stage");
                h.DeleteMenuItem.IsEnabled = _app.Project.Stages.Count > 1;

                var cands = SpurEngine.ComputeLoCandidates(fIn, fOut);
                string candSig = $"{(UseGhz ? "G" : "M")}|{fIn:F1}|{fOut:F1}|" + string.Join("|", cands.Select(c => $"{c.LoFreqMhz:F1}:{c.Mode}"));
                if (h.LastCandSig != candSig)
                {
                    h.LastCandSig = candSig;
                    h.LoCombo.ItemsSource = cands.Select(c => new LoCandidateItem
                    {
                        LoFreqMhz = c.LoFreqMhz,
                        Mode = c.Mode,
                        LoText = FormatDisplayVal(c.LoFreqMhz),
                        ModeTag = c.ModeTag
                    }).ToList();
                }

                if (!h.LoCombo.IsKeyboardFocusWithin
                    || string.Equals((h.LoCombo.Text ?? "").Trim(), h.LastFormattedLoText, StringComparison.Ordinal))
                {
                    int matched = cands.FindIndex(c => c.Mode == mx.Mode && Math.Abs(c.LoFreqMhz - fLo) < 0.25);
                    if (h.LoCombo.SelectedIndex != matched) h.LoCombo.SelectedIndex = matched;
                    string loStr = FormatDisplayVal(fLo);
                    if (h.LoCombo.Text != loStr) h.LoCombo.Text = loStr;
                    h.LastFormattedLoText = loStr;
                }

                bool rowIsUp = mx.Mode.IsUpConversion();
                if (h.LastIfUnit != _app.SpurFreqUnit || h.LastOutPresetIsUp != rowIsUp)
                {
                    h.LastIfUnit = _app.SpurFreqUnit;
                    h.LastOutPresetIsUp = rowIsUp;
                    h.OutCombo.ItemsSource = (rowIsUp ? StandardTxOutMhz : StandardIfMhz).Select(FormatDisplayVal).ToList();
                }
                if (!h.OutCombo.IsKeyboardFocusWithin
                    || string.Equals((h.OutCombo.Text ?? "").Trim(), h.LastFormattedOutText, StringComparison.Ordinal))
                {
                    string outStr = FormatDisplayVal(fOut);
                    if (h.OutCombo.Text != outStr) h.OutCombo.Text = outStr;
                    h.LastFormattedOutText = outStr;
                }

                // Image & Preselector Column
                double fImg = FreqPlanEngine.ComputeLocalImageMhz(fIn, fLo, mx.Mode);
                bool inverted = (mx.Mode == MixerMode.HighSideDown && fLo < fIn)
                    || (mx.Mode == MixerMode.LowSideDown && fLo > fIn)
                    || (mx.Mode == MixerMode.UpConvertDiff && fLo < fIn);
                var stageCascaded = (!bypassed && activeOrd >= 0)
                    ? planAnalysis.GetForMixer(activeOrd).ToList()
                    : new List<CascadedImageResponse>();

                bool isUpConv = mx.Mode.IsUpConversion();
                double preRejDb = 0.0;
                double? upFiltStart = null, upFiltStop = null;
                string? upFiltLabel = null;
                bool upFiltIsBandStop = false;
                if (!bypassed)
                {
                    var (rejDb, domIdx) = SpurAnalysisConfig.EvaluateMixerImageBandRejection(_app.Project, eval, si, bwMhz);
                    preRejDb = rejDb;
                    if (domIdx >= 0 && domIdx < _app.Project.Stages.Count && domIdx < eval.Stages.Count)
                    {
                        var filt = _app.Project.Stages[domIdx];
                        if (filt.Kind == StageKind.Filter)
                        {
                            var ft = filt.EffectiveFilterType();
                            upFiltIsBandStop = ft == FilterType.BandStop;
                            upFiltStart = ft == FilterType.LowPass ? null : filt.FilterPassbandStartMhz;
                            upFiltStop = ft == FilterType.HighPass ? null : filt.FilterPassbandStopMhz;
                            upFiltLabel = string.IsNullOrWhiteSpace(filt.PartNumber) ? filt.Name : filt.PartNumber;
                        }
                        else if (filt.FilterBank != null)
                        {
                            int? chOv = activeState != null && activeState.StageChannelOverrides.TryGetValue(filt.Id, out int ov) ? ov : null;
                            var (_, ch, _, _) = filt.FilterBank.Resolve(eval.Stages[domIdx].FreqInMhz, chOv);
                            if (ch != null && !ch.IsThru)
                            {
                                upFiltIsBandStop = ch.FilterType == FilterType.BandStop;
                                upFiltStart = ch.FilterType == FilterType.LowPass ? null : ch.FreqStartMhz;
                                upFiltStop = ch.FilterType == FilterType.HighPass ? null : ch.FreqStopMhz;
                                upFiltLabel = $"{filt.Name} {ch.Name}";
                            }
                        }
                    }
                }
                double? reqImgRejDb = _app.Project.Config.RequiredImageFilterRejectionDb();
                double? imgMarginDb = preRejDb - reqImgRejDb;

                UpdateRowImageCell(h, si, bypassed, isUpConv, inverted, fImg, preRejDb, reqImgRejDb, imgMarginDb, stageCascaded);

                // NEW: Live In-Band Spur Status Column
                var spurSummary = bypassed
                    ? new MixerSpurSummary { Health = MixerSpurHealth.Bypassed }
                    : isFocused && _lastSpurResult != null
                        ? SummarizeFromResult(_lastSpurResult, thrDbc)
                        : LoInjectionAdvisor.EvaluateMixerSpurSummary(_app.Project, eval, si, thrDbc, _app.SpurMaxOrder, isFocused ? focusedSpurCfg : null);
                UpdateRowSpurBadge(h, spurSummary, thrDbc);
                if (res.ArchitectureWarning is string warning)
                {
                    h.SpurBadgeText.Text = Pick("架构不可行", "Invalid Plan");
                    h.SpurBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                    h.SpurBadge.SetResourceReference(Border.BackgroundProperty, "DangerSoftBrush");
                    h.SpurBadge.SetResourceReference(Border.BorderBrushProperty, "DangerBorderBrush");
                    h.SpurBadge.ToolTip = warning;
                }

                bool hasStateLoOv = activeState != null && activeState.StageLoOverrides.ContainsKey(st.Id);
                h.AutoTrackCheck.IsChecked = isNonNominal ? (mx.AutoTrackLo && !hasStateLoOv) : mx.AutoTrackLo;
                h.AutoTrackCheck.IsEnabled = !bypassed && (!isNonNominal || mx.AutoTrackLo);

                if (!bypassed)
                {
                    string modeShort = mx.Mode switch
                    {
                        MixerMode.HighSideDown => Pick("高本振 LO−RF", "High LO (LO−RF)"),
                        MixerMode.LowSideDown => Pick("低本振 RF−LO", "Low LO (RF−LO)"),
                        MixerMode.UpConvert => Pick("低本振上混 IF+LO", "Low-LO Up (IF+LO)"),
                        MixerMode.UpConvertDiff => Pick("高本振上混 LO−IF", "High-LO Up (LO−IF)"),
                        _ => Pick("混频", "Mixer")
                    };
                    mapRows.Add(new FreqPlanMapCanvas.StageBandRow
                    {
                        ActiveOrdinal = activeOrd,
                        Label = $"S{si + 1} {st.Name}",
                        ModeShort = modeShort,
                        FreqInMhz = fIn,
                        FreqOutMhz = fOut,
                        LoFreqMhz = fLo,
                        ImageFreqMhz = fImg,
                        BandwidthMhz = bwMhz,
                        FilterStartMhz = upFiltStart,
                        FilterStopMhz = upFiltStop,
                        FilterLabel = upFiltLabel,
                        FilterIsBandStop = upFiltIsBandStop,
                        IsUpConvert = isUpConv,
                        PreselectorRejDb = preRejDb,
                        SidebandInverted = inverted,
                        Highlighted = isFocused,
                        CascadedResponses = stageCascaded
                    });
                }
            }
        }
        finally
        {
            _syncing = false;
        }

        UpdateCascadedAndMapViews(planAnalysis, activeNodes.Count, mapRows);
    }

    private static MixerSpurSummary SummarizeFromResult(SpurAnalysisResult res, double thrDbc)
    {
        if (!res.WorstInBandDbc.HasValue || res.InBandSpurs.Count == 0)
            return new MixerSpurSummary { Health = MixerSpurHealth.Clean, InBandCount = 0 };
        var w = res.InBandSpurs[0];
        double dbc = w.LevelDbc;
        var health = !SpurEngine.IsSpurPassing(dbc, thrDbc)
            ? MixerSpurHealth.Fail
            : dbc >= thrDbc - 10.0 ? MixerSpurHealth.Warning : MixerSpurHealth.Pass;
        return new MixerSpurSummary
        {
            Health = health,
            WorstInBandDbc = dbc,
            WorstOrder = $"{w.M}×{Math.Abs(w.N)}",
            WorstFormula = w.Formula,
            InBandCount = res.InBandSpurs.Count,
            MarginDb = thrDbc - dbc
        };
    }

    private void UpdateRowSpurBadge(MixerRowHandle h, MixerSpurSummary s, double thrDbc)
    {
        switch (s.Health)
        {
            case MixerSpurHealth.Bypassed:
                h.SpurBadgeText.Text = "—";
                h.SpurBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                h.SpurBadge.SetResourceReference(Border.BackgroundProperty, "GlassSubtleBrush");
                h.SpurBadge.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
                h.SpurBadge.ToolTip = Pick("该混频级已旁路", "This mixer stage is bypassed");
                break;
            case MixerSpurHealth.Clean:
                h.SpurBadgeText.Text = Pick("洁净 ✓", "Clean ✓");
                h.SpurBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
                h.SpurBadge.SetResourceReference(Border.BackgroundProperty, "SuccessSoftBrush");
                h.SpurBadge.SetResourceReference(Border.BorderBrushProperty, "SuccessBorderBrush");
                h.SpurBadge.ToolTip = Pick(
                    $"当前 {_app.SpurMaxOrder}×{_app.SpurMaxOrder} 阶内无带内杂散（门限 {thrDbc:0.#} dBc）",
                    $"No in-band spurs up to order {_app.SpurMaxOrder}×{_app.SpurMaxOrder} (Limit {thrDbc:0.#} dBc)");
                break;
            case MixerSpurHealth.Pass:
                h.SpurBadgeText.Text = $"{s.WorstOrder} {s.WorstInBandDbc:0.#} dBc";
                h.SpurBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
                h.SpurBadge.SetResourceReference(Border.BackgroundProperty, "SuccessSoftBrush");
                h.SpurBadge.SetResourceReference(Border.BorderBrushProperty, "SuccessBorderBrush");
                h.SpurBadge.ToolTip = Pick(
                    $"带内 {s.InBandCount} 条 · 最差 {s.WorstOrder} ({s.WorstFormula}) = {s.WorstInBandDbc:F1} dBc · 裕量 {s.MarginDb:+0.0;-0.0;0.0} dB (PASS)",
                    $"{s.InBandCount} in-band · Worst {s.WorstOrder} ({s.WorstFormula}) = {s.WorstInBandDbc:F1} dBc · Margin {s.MarginDb:+0.0;-0.0;0.0} dB (PASS)");
                break;
            case MixerSpurHealth.Warning:
                h.SpurBadgeText.Text = $"{s.WorstOrder} {s.WorstInBandDbc:0.#} dBc";
                h.SpurBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
                h.SpurBadge.SetResourceReference(Border.BackgroundProperty, "WarningSoftBrush");
                h.SpurBadge.SetResourceReference(Border.BorderBrushProperty, "WarningBorderBrush");
                h.SpurBadge.ToolTip = Pick(
                    $"带内 {s.InBandCount} 条 · 临界 {s.WorstOrder} ({s.WorstFormula}) = {s.WorstInBandDbc:F1} dBc · 裕量 {s.MarginDb:+0.0;-0.0;0.0} dB",
                    $"{s.InBandCount} in-band · Near limit {s.WorstOrder} ({s.WorstFormula}) = {s.WorstInBandDbc:F1} dBc · Margin {s.MarginDb:+0.0;-0.0;0.0} dB");
                break;
            case MixerSpurHealth.Fail:
                h.SpurBadgeText.Text = $"{s.WorstOrder} {s.WorstInBandDbc:0.#} dBc";
                h.SpurBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                h.SpurBadge.SetResourceReference(Border.BackgroundProperty, "DangerSoftBrush");
                h.SpurBadge.SetResourceReference(Border.BorderBrushProperty, "DangerBorderBrush");
                h.SpurBadge.ToolTip = Pick(
                    $"带内 {s.InBandCount} 条 · 超标 {s.WorstOrder} ({s.WorstFormula}) = {s.WorstInBandDbc:F1} dBc · 裕量 {s.MarginDb:+0.0;-0.0;0.0} dB (FAIL)",
                    $"{s.InBandCount} in-band · Exceeded {s.WorstOrder} ({s.WorstFormula}) = {s.WorstInBandDbc:F1} dBc · Margin {s.MarginDb:+0.0;-0.0;0.0} dB (FAIL)");
                break;
        }
    }

    private void UpdateRowImageCell(
        MixerRowHandle h,
        int si,
        bool bypassed,
        bool isUpConv,
        bool inverted,
        double fImg,
        double preRejDb,
        double? reqImgRejDb,
        double? imgMarginDb,
        List<CascadedImageResponse> stageCascaded)
    {
        if (bypassed)
        {
            h.ImageText.Text = "—";
            h.ImageText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            h.ImageText.ToolTip = Pick("该混频级当前已旁路", "This mixer stage is bypassed");
            h.ImageSubText.Visibility = Visibility.Collapsed;
            return;
        }

        if (inverted)
        {
            h.ImageText.Text = $"⚠ {FormatDisplayWithUnit(fImg)}";
            h.ImageText.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
        }
        else
        {
            h.ImageText.Text = FormatDisplayWithUnit(fImg);
            h.ImageText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        }

        var cascOnly = stageCascaded
            .Where(r => r.Kind is CascadedResponseKind.CascadedPrimaryImage or CascadedResponseKind.CascadedDoubleImage)
            .ToList();

        string rejScopeLbl = isUpConv ? Pick("输出端后级滤波", "Output post-filter") : Pick("输入端前级预选", "Input preselector");
        string rejShortLbl = isUpConv ? Pick("后级滤", "Post") : Pick("预选", "Pre");
        string noRejLbl = isUpConv ? Pick("无后级滤", "No Post") : Pick("无预选", "No Pre");
        var tipSb = new System.Text.StringBuilder();
        bool isDiffUp = si < _app.Project.Stages.Count && _app.Project.Stages[si].Mixer?.Mode == MixerMode.UpConvertDiff;
        tipSb.Append(isUpConv
            ? (isDiffUp
                ? Pick($"本级上边带镜像：fLO + fIF = {CascadeEngine.FormatFreq(fImg)}", $"Local USB image: fLO + fIF = {CascadeEngine.FormatFreq(fImg)}")
                : Pick($"本级下边带镜像：|fLO − fIF| = {CascadeEngine.FormatFreq(fImg)}", $"Local LSB image: |fLO − fIF| = {CascadeEngine.FormatFreq(fImg)}"))
            : Pick($"本级镜像 (S{si + 1} 输入端)：|2·fLO − fIN| = {CascadeEngine.FormatFreq(fImg)}", $"Local image (S{si + 1} input): |2·fLO − fIN| = {CascadeEngine.FormatFreq(fImg)}"));
        tipSb.Append(Pick($"\n{rejScopeLbl}抑制 {preRejDb:0.##} dB", $"\n{rejScopeLbl} rejection {preRejDb:0.##} dB"));
        if (reqImgRejDb.HasValue)
        {
            var cfg = _app.Project.Config;
            if (isUpConv && (!cfg.MirrorInterfererDbm.HasValue || !cfg.MirrorWantedSignalDbm.HasValue))
                tipSb.Append(Pick(
                    $"\n发射边带允许 {cfg.MirrorAllowedDbc} dBc · 自身抑制 {cfg.MirrorIntrinsicRejectionDb} dB",
                    $"\nTX sideband limit {cfg.MirrorAllowedDbc} dBc · Intrinsic {cfg.MirrorIntrinsicRejectionDb} dB"));
            else
                tipSb.Append(Pick(
                    $"\n镜像 {cfg.MirrorInterfererDbm} dBm · 有用信号 {cfg.MirrorWantedSignalDbm} dBm · 允许 {cfg.MirrorAllowedDbc} dBc · 自身抑制 {cfg.MirrorIntrinsicRejectionDb} dB",
                    $"\nImage {cfg.MirrorInterfererDbm} dBm · Wanted {cfg.MirrorWantedSignalDbm} dBm · Limit {cfg.MirrorAllowedDbc} dBc · Intrinsic {cfg.MirrorIntrinsicRejectionDb} dB"));
            tipSb.Append(Pick(
                $"\n按等变频增益估算，需额外抑制 {reqImgRejDb:0.##} dB · 裕量 {imgMarginDb:+0.##;-0.##;0} dB",
                $"\nAssuming equal conv. gain, extra rejection needed {reqImgRejDb:0.##} dB · Margin {imgMarginDb:+0.##;-0.##;0} dB"));
        }
        else
            tipSb.Append(Pick("\n镜像裕量待确认，请在系统设置中补齐镜像抑制条件。", "\nImage margin pending; complete mirror rejection requirements in System Settings."));
        if (inverted)
            tipSb.Append(Pick("\n⚠ 警告：当前本振 LO 位于信号另一侧（边带反转）", "\n⚠ Warning: LO is on the opposite side of the signal (spectral inversion)."));
        if (cascOnly.Count > 0)
        {
            tipSb.Append(isUpConv
                ? Pick("\n\n折算至系统输出端（级联边带公式）：", "\n\nReferred to system RF output (cascaded sideband formulas):")
                : Pick("\n\n折算至系统输入端（级联镜像公式）：", "\n\nReferred to system input (cascaded image formulas):"));
            foreach (var c in cascOnly)
                tipSb.Append(Pick(
                    $"\n• [{c.ShortTag}] {c.SymbolicFormula} = {FormatDisplayWithUnit(c.InputFreqMhz)}\n   路径：{c.PathFormula}\n   {c.RiskNote}",
                    $"\n• [{c.ShortTag}] {c.SymbolicFormula} = {FormatDisplayWithUnit(c.InputFreqMhz)}\n   Path: {c.PathFormula}\n   {c.RiskNote}"));
        }
        string fullTip = tipSb.ToString();
        h.ImageText.ToolTip = fullTip;
        h.ImageSubText.ToolTip = fullTip;

        string marginLabel = imgMarginDb.HasValue
            ? Pick($"裕量 {imgMarginDb:+0.##;-0.##;0} dB", $"Marg {imgMarginDb:+0.##;-0.##;0} dB")
            : Pick("裕量待确认", "Margin TBD");
        string marginBrush = !imgMarginDb.HasValue ? "TextMutedBrush"
            : imgMarginDb < 0 ? "WarningTextBrush" : "SuccessTextBrush";
        if (cascOnly.Count > 0)
        {
            bool anyOverlap = cascOnly.Any(c => c.OverlapsSystemInputBand);
            string freqs = string.Join("/", cascOnly.Take(2).Select(c => FormatDisplayVal(c.InputFreqMhz)));
            string preTag = preRejDb > 0.1 ? $"{rejShortLbl} {preRejDb:F0} dB" : noRejLbl;
            h.ImageSubText.Text = anyOverlap
                ? Pick($"⚠ 折算 {freqs}{UnitSuffix} · {preTag}", $"⚠ Ref {freqs}{UnitSuffix} · {preTag}")
                : Pick($"{preTag} · {marginLabel} · 折算 {freqs}{UnitSuffix}", $"{preTag} · {marginLabel} · Ref {freqs}{UnitSuffix}");
            h.ImageSubText.SetResourceReference(TextBlock.ForegroundProperty,
                anyOverlap ? "DangerTextBrush" : marginBrush);
            h.ImageSubText.Visibility = Visibility.Visible;
        }
        else
        {
            h.ImageSubText.Text = $"{rejShortLbl} {preRejDb:0.##} dB · {marginLabel}";
            h.ImageSubText.SetResourceReference(TextBlock.ForegroundProperty, marginBrush);
            h.ImageSubText.Visibility = Visibility.Visible;
        }
    }

    private void UpdateCascadedAndMapViews(
        FreqPlanAnalysis analysis,
        int activeMixerCount,
        List<FreqPlanMapCanvas.StageBandRow> mapRows)
    {
        _lastAnalysis = analysis;
        bool multiStage = activeMixerCount >= 2;
        bool useCascaded = multiStage && _app.EnableCascadedImages;
        var extraImages = analysis.Responses
            .Where(r => r.Kind is CascadedResponseKind.CascadedPrimaryImage or CascadedResponseKind.CascadedDoubleImage)
            .ToList();

        bool isTx = _app.Project.Config.Direction == ChainDirection.Transmit;
        ImageColHeader.Text = useCascaded
            ? Pick("本级 / 级联镜像", "Local / Cascaded Img")
            : Loc.Get(isTx ? "Freq.Col.ImagePost" : "Freq.Col.ImagePre");
        FreqMapFilterLegendLbl.Text = Loc.Get(isTx ? "Freq.Legend.PostFilter" : "Freq.Legend.PreFilter");
        LegendCascadedGroup.Visibility = useCascaded && extraImages.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        bool overlap = analysis.Responses.Any(r => r.OverlapsSystemInputBand || r.OverlapsIntermediateBand);
        string imgTabLbl = Loc.Get("Freq.RightTab.Images");
        RightTabImageBtn.Content = overlap ? $"{imgTabLbl} ⚠" : imgTabLbl;

        CascadedSubPage.Bind(analysis, _app.SpurFreqUnit, _lastStateName, _lastFlowPreview, _app.EnableCascadedImages, isTransmit: isTx);
        UpdateMapScaleButtons();
        PlanMapCanvas.UpdateData(mapRows, analysis, _app.SpurFreqUnit, _app.MapPerStageAutoScale, isTransmit: isTx);
    }

    private void CommitLoInput(MixerRowHandle h, string? rawText = null)
    {
        string text = (rawText ?? h.LoCombo.Text ?? "").Trim();
        if (string.Equals(text, h.LastFormattedLoText, StringComparison.Ordinal))
        {
            if (!string.Equals(text, FormatDisplayVal(h.LoFreqMhz), StringComparison.Ordinal))
                RestoreRowInputs(h);
            return;
        }
        if (TryParseUnitAwareFreqMhz(text, out double loMhz) && loMhz >= 10.0)
        {
            if (Math.Abs(loMhz - h.LoFreqMhz) >= 1e-4)
                _app.SetMixerLoMhz(h.StageIdx, loMhz);
            RestoreRowInputs(h);
        }
        else
        {
            RestoreRowInputs(h);
        }
    }

    private void CommitOutInput(MixerRowHandle h, string? rawText = null)
    {
        string text = (rawText ?? h.OutCombo.Text ?? "").Trim();
        if (string.Equals(text, h.LastFormattedOutText, StringComparison.Ordinal))
        {
            if (!string.Equals(text, FormatDisplayVal(h.FreqOutMhz), StringComparison.Ordinal))
                RestoreRowInputs(h);
            return;
        }
        if (TryParseUnitAwareFreqMhz(text, out double ifMhz))
            CommitOutFreq(h, ifMhz);
        else
            RestoreRowInputs(h);
    }

    private void CommitOutFreq(MixerRowHandle h, double targetOutMhz)
    {
        double clampedOut = Math.Max(targetOutMhz, 0.1);
        if (Math.Abs(clampedOut - h.FreqOutMhz) < 1e-4)
        {
            RestoreRowInputs(h);
            return;
        }
        if (h.StageIdx < 0 || h.StageIdx >= _app.Project.Stages.Count) return;
        var mx = _app.Project.Stages[h.StageIdx].Mixer;
        if (mx == null) return;

        if (SpurEngine.ComputeLoForTargetIf(h.FreqInMhz, clampedOut, mx.Mode).HasValue)
        {
            _app.SetMixerTargetIfMhz(h.StageIdx, clampedOut, h.FreqInMhz);
        }
        else
        {
            bool txFallback = mx.Mode.IsUpConversion() || _app.Project.Config.Direction == ChainDirection.Transmit;
            var autoMode = clampedOut > h.FreqInMhz + 10.0
                ? MixerMode.UpConvert
                : (txFallback ? MixerMode.UpConvertDiff : MixerMode.HighSideDown);
            _app.SetMixerMode(h.StageIdx, autoMode, h.FreqInMhz, keepIfMhz: clampedOut);
        }
        RestoreRowInputs(h);
    }

    private void RestoreRowInputs(MixerRowHandle h)
    {
        _syncing = true;
        string loStr = FormatDisplayVal(h.LoFreqMhz);
        string outStr = FormatDisplayVal(h.FreqOutMhz);
        h.LoCombo.Text = loStr;
        h.OutCombo.Text = outStr;
        h.LastFormattedLoText = loStr;
        h.LastFormattedOutText = outStr;
        _syncing = false;
    }

    private void MixerTableScroll_SizeChanged(object sender, SizeChangedEventArgs e) => SyncMixerTableWidth();
    private void MixerTableScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (Math.Abs(e.ViewportWidthChange) > 0.5) SyncMixerTableWidth();
    }

    private void SyncMixerTableWidth()
    {
        if (MixerTableScroll == null || MixerTableGrid == null) return;
        double vp = MixerTableScroll.ViewportWidth > 1.0 ? MixerTableScroll.ViewportWidth : MixerTableScroll.ActualWidth;
        if (vp <= 1.0) return;
        double target = Math.Max(786.0, Math.Floor(vp));
        if (double.IsNaN(MixerTableGrid.Width) || Math.Abs(MixerTableGrid.Width - target) > 0.5)
            MixerTableGrid.Width = target;
    }

    private void UpdateMapScaleButtons()
    {
        var act = (Style)FindResource("SegmentedBtnActive");
        var norm = (Style)FindResource("SegmentedBtn");
        MapScaleAutoBtn.Style = _app.MapPerStageAutoScale ? act : norm;
        MapScaleGlobalBtn.Style = !_app.MapPerStageAutoScale ? act : norm;
    }

    private void MapScaleAuto_Click(object s, RoutedEventArgs e)
    {
        if (_app.MapPerStageAutoScale) return;
        _app.MapPerStageAutoScale = true;
        UpdateMapScaleButtons();
        PlanMapCanvas.PerStageAutoScale = true;
    }

    private void MapScaleGlobal_Click(object s, RoutedEventArgs e)
    {
        if (!_app.MapPerStageAutoScale) return;
        _app.MapPerStageAutoScale = false;
        UpdateMapScaleButtons();
        PlanMapCanvas.PerStageAutoScale = false;
    }

    private static DataTemplate BuildLoCandidateTemplate()
    {
        var dpFactory = new FrameworkElementFactory(typeof(DockPanel));
        dpFactory.SetValue(FrameworkElement.MinWidthProperty, 152.0);

        var modeFactory = new FrameworkElementFactory(typeof(TextBlock));
        modeFactory.SetValue(DockPanel.DockProperty, Dock.Right);
        modeFactory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("ModeTag"));
        modeFactory.SetValue(TextBlock.FontSizeProperty, 11.0);
        modeFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        modeFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
        modeFactory.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");

        var loFactory = new FrameworkElementFactory(typeof(TextBlock));
        loFactory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("LoText"));
        loFactory.SetValue(TextBlock.FontSizeProperty, 12.0);
        loFactory.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        loFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        loFactory.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

        dpFactory.AppendChild(modeFactory);
        dpFactory.AppendChild(loFactory);
        return new DataTemplate { VisualTree = dpFactory };
    }
}
