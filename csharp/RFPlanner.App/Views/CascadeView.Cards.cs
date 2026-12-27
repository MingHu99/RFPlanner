using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class CascadeView
{
    private sealed class StageCardHandle
    {
        public required Border Card { get; init; }
        public required Button DeleteBtn { get; init; }
        public required MenuItem BypassMenuItem { get; init; }
        public required RfSymbolIcon Symbol { get; init; }
        public required TrackedTextBlock FooterText { get; init; }
        public TextBlock? GainValText { get; init; }
        public TextBlock? NfValText { get; init; }
        public TextBlock? PoutValText { get; init; }
        public Border? MarginTrack { get; init; }
        public Border? MarginFill { get; init; }
        public double TrackWidth { get; init; }
        public Border? S2pBadge { get; init; }
        public string ActiveBorderKey { get; set; } = "HairlineStrongBrush";
        public string ActiveBgKey { get; set; } = "GlassCardBrush";
        public bool IsSelected { get; set; }
        public bool IsBypassed { get; set; }
    }

    private void BuildComponentDock()
    {
        ComponentDockPanel.Children.Clear();
        _dockTiles.Clear();

        (string Label, string Tip, StageKind Kind, FilterType? Filter)[] palette =
        [
            (Pick("放大器", "AMP"), Pick("放大器 AMP / LNA", "Amplifier (AMP / LNA)"), StageKind.Amplifier, null),
            (Pick("滤波器", "Filter"), Pick("滤波器 LPF / HPF / BPF / BRF", "Filter (LPF / HPF / BPF / BRF)"), StageKind.Filter, FilterType.BandPass),
            (Pick("滤波组", "SFB"), Pick("开关滤波组 SFB", "Switched Filter Bank (SFB)"), StageKind.SwitchFilterBank, null),
            (Pick("混频器", "Mixer"), Pick("混频器 MIX", "Mixer (MIX)"), StageKind.Mixer, null),
            (Pick("衰减器", "Atten"), Pick("衰减器 DSA / VVA / 固定", "Attenuator (DSA / VVA / Fixed)"), StageKind.Attenuator, null),
            (Pick("均衡器", "EQ"), Pick("均衡器 EQ", "Equalizer (EQ)"), StageKind.Equalizer, null),
            (Pick("开关", "Switch"), Pick("射频开关 SPST / SPDT / SPnT", "RF Switch (SPST / SPDT / SPnT)"), StageKind.Switch, null),
            (Pick("功分器", "Split"), Pick("功分器 2 / 3 / 4 / 8 路", "Power Divider (2 / 3 / 4 / 8-Way)"), StageKind.Splitter, null),
            (Pick("耦合器", "CPL"), Pick("定向耦合器 CPL", "Directional Coupler (CPL)"), StageKind.Coupler, null),
            (Pick("限幅器", "LIM"), Pick("限幅器 LIM", "Limiter (LIM)"), StageKind.Limiter, null),
            (Pick("电缆", "Cable"), Pick("同轴电缆 CBL", "Coaxial Cable (CBL)"), StageKind.Cable, null)
        ];

        foreach (var item in palette)
        {
            var entry = item;
            var tile = new Border
            {
                Width = 54,
                MinHeight = 46,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(3, 4, 3, 3),
                Margin = new Thickness(0, 0, 3, 0),
                Cursor = Cursors.Hand,
                ToolTip = entry.Tip
            };

            var sp = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var symIcon = new RfSymbolIcon
            {
                Kind = entry.Kind,
                FilterType = entry.Filter ?? FilterType.BandPass,
                Width = 26,
                Height = 24,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            sp.Children.Add(symIcon);
            var lbl = new TrackedTextBlock
            {
                Text = entry.Label,
                FontSize = 11.0,
                FontWeight = FontWeights.Bold,
                LetterSpacing = IsEnglish ? 0.1 : 0.5,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0)
            };
            lbl.SetResourceReference(TrackedTextBlock.ForegroundProperty, "TextSecondaryBrush");
            sp.Children.Add(lbl);
            tile.Child = sp;

            tile.MouseEnter += (_, _) =>
            {
                tile.SetResourceReference(Border.BackgroundProperty, "HoverSurfaceBrush");
                tile.SetResourceReference(Border.BorderBrushProperty, "AccentBorderBrush");
            };
            tile.MouseLeave += (_, _) =>
            {
                tile.Background = Brushes.Transparent;
                tile.BorderBrush = Brushes.Transparent;
                if (Mouse.LeftButton != MouseButtonState.Pressed)
                    _dragNewItem = null;
            };

            bool dragged = false;
            tile.MouseLeftButtonDown += (_, e) =>
            {
                UiHelpers.CommitFocusedUiEdits(Window.GetWindow(this));
                dragged = false;
                _dragStart = e.GetPosition(null);
                _dragNewItem = (entry.Kind, entry.Filter);
                _dragSourceStageIdx = -1;
            };
            tile.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    if (_dragNewItem is { } armed && armed.Kind == entry.Kind && armed.Filter == entry.Filter)
                        _dragNewItem = null;
                    return;
                }
                if (_dragNewItem is { } cur && cur.Kind == entry.Kind && cur.Filter == entry.Filter)
                {
                    var diff = e.GetPosition(null) - _dragStart;
                    if (Math.Abs(diff.X) > 6 || Math.Abs(diff.Y) > 6)
                    {
                        dragged = true;
                        var data = new DataObject();
                        data.SetData("RFPlannerNewKind", entry.Kind);
                        if (entry.Filter.HasValue) data.SetData("RFPlannerNewFilter", entry.Filter.Value);
                        DragDrop.DoDragDrop(tile, data, DragDropEffects.Copy);
                        _dragNewItem = null;
                        ResetAllDragVisuals();
                    }
                }
            };
            tile.MouseLeftButtonUp += (_, _) =>
            {
                if (!dragged && _dragNewItem is { } cur && cur.Kind == entry.Kind && cur.Filter == entry.Filter)
                {
                    UiHelpers.CommitFocusedUiEdits(Window.GetWindow(this));
                    int insertPos = _app.SelectedStageIndex >= 0 && _app.SelectedStageIndex < _app.Project.Stages.Count
                        ? _app.SelectedStageIndex + 1
                        : _app.Project.Stages.Count;
                    _app.InsertStageAt(entry.Kind, insertPos, entry.Filter);
                }
                _dragNewItem = null;
            };

            _dockTiles.Add((tile, symIcon, lbl));
            ComponentDockPanel.Children.Add(tile);
        }
        UpdateResponsiveDockTiles();
    }

    private void ClearHoveredCardVisual()
    {
        if (_dragHoveredHandle != null)
        {
            _dragHoveredHandle.Card.BorderThickness = new Thickness(_dragHoveredHandle.IsSelected ? 2 : 1);
            _dragHoveredHandle.Card.SetResourceReference(Border.BorderBrushProperty, _dragHoveredHandle.ActiveBorderKey);
            _dragHoveredHandle = null;
        }
    }

    private void ResetAllDragVisuals()
    {
        _dragHoveredHandle = null;
        foreach (var h in _cardHandles)
        {
            h.Card.Opacity = h.IsBypassed ? 0.65 : 1.0;
            h.Card.BorderThickness = new Thickness(h.IsSelected ? 2 : 1);
            h.Card.SetResourceReference(Border.BorderBrushProperty, h.ActiveBorderKey);
        }
        foreach (var (tile, _, _) in _dockTiles)
        {
            tile.Background = Brushes.Transparent;
            tile.BorderBrush = Brushes.Transparent;
        }
    }

    private string ComputeCardStructureSignature(EvaluationResult eval)
    {
        var sb = new StringBuilder(256);
        sb.Append(CurrentTag).Append('|').Append(_app.Preferences.CascadeCardDetailed ? "D|" : "C|");
        for (int i = 0; i < eval.Stages.Count; i++)
        {
            var s = eval.Stages[i];
            bool hasS2p = _app.S2pMap.ContainsKey(s.Id);
            sb.Append(s.Id).Append(':').Append(s.Name).Append(':').Append(s.PartNumber).Append(':')
              .Append((int)s.Kind).Append(':').Append((int)s.EffectiveFilterType).Append(':')
              .Append((int)s.EffectiveSplitterType).Append(':').Append((int)s.EffectiveSwitchType).Append(':')
              .Append((int)s.EffectiveAttenuatorType).Append(':').Append(hasS2p ? '1' : '0').Append(':')
              .Append(s.ActiveSfbChannelIndex).Append(':').Append(s.SfbEnabledChannels).Append(':').Append(s.ActiveSfbChannelName).Append(':').Append(s.ActiveSfbChannelRange).Append(':').Append(s.SfbAllDisabled ? '1' : '0');
            if (s.Kind == StageKind.SwitchFilterBank && i < _app.Project.Stages.Count && _app.Project.Stages[i].FilterBank is { } fbSig)
            {
                sb.Append(':');
                foreach (var chSig in fbSig.Channels) sb.Append(chSig.Enabled ? '1' : '0');
            }
            sb.Append(';');
        }
        return sb.ToString();
    }

    private void SyncStageCards(EvaluationResult eval)
    {
        string sig = ComputeCardStructureSignature(eval);
        if (_lastCardStructureSig != sig || _cardHandles.Count != eval.Stages.Count)
        {
            _lastCardStructureSig = sig;
            BuildStageCards(eval);
        }
        else
        {
            UpdateCardsInPlace(eval);
        }
    }

    private static (string Gain, string Nf, string Pout) FormatCardTelemetryRows(StageResult s) =>
        s.Bypassed
            ? ("0.0 dB", "0.00 dB", $"{s.PoutDbm:+0.0;-0.0;0.0} dBm")
            : ($"{s.StageGainDb:+0.0;-0.0;0.0} dB", $"{s.StageNfDb:0.00} dB", $"{s.PoutDbm:+0.0;-0.0;0.0} dBm");

    private static (double WidthRatio, string BrushKey) ComputeMarginBar(StageResult s)
    {
        if (s.Bypassed) return (0.0, "HairlineStrongBrush");
        if (!s.BackoffToP1db.HasValue) return (1.0, "HairlineStrongBrush");
        double bo = s.BackoffToP1db.Value;
        double ratio = Math.Clamp((bo + 2.0) / 18.0, 0.12, 1.0);
        string key = State.AppController.MarginBrushKey(bo);
        return (ratio, key);
    }

    private static string FormatCardFooterText(StageResult s)
    {
        string pn = (s.PartNumber ?? "").Trim();
        if (s.Bypassed)
            return string.IsNullOrEmpty(pn) ? "BYPASS" : $"{pn} · BYP";
        return string.IsNullOrEmpty(pn) ? "—" : pn;
    }

    private static string ResolveBorderKey(StageResult s, bool selected) =>
        s.ArchitectureWarning != null || s.Status == LevelStatus.Overloaded
            ? "DangerBrush"
            : s.Status == LevelStatus.NearCompression
                ? "WarningBrush"
                : selected ? "AccentBrush" : "HairlineStrongBrush";

    private static string ResolveBgKey(StageResult s, bool selected) =>
        selected ? "AccentSoftBrush" : s.Bypassed ? "BypassSurfaceBrush" : "GlassCardBrush";

    private void UpdateCardsInPlace(EvaluationResult eval)
    {
        for (int i = 0; i < _cardHandles.Count && i < eval.Stages.Count; i++)
        {
            var h = _cardHandles[i];
            var s = eval.Stages[i];
            bool selected = i == _app.SelectedStageIndex;

            string borderKey = ResolveBorderKey(s, selected);
            string bgKey = ResolveBgKey(s, selected);

            h.IsSelected = selected;
            h.IsBypassed = s.Bypassed;
            if (h.ActiveBorderKey != borderKey)
            {
                h.ActiveBorderKey = borderKey;
                h.Card.SetResourceReference(Border.BorderBrushProperty, borderKey);
            }
            if (h.ActiveBgKey != bgKey)
            {
                h.ActiveBgKey = bgKey;
                h.Card.SetResourceReference(Border.BackgroundProperty, bgKey);
            }
            var targetThick = new Thickness(selected ? 2 : 1);
            var targetPad = selected ? new Thickness(4, 2, 4, 2) : new Thickness(5, 3, 5, 3);
            if (h.Card.BorderThickness != targetThick) h.Card.BorderThickness = targetThick;
            if (h.Card.Padding != targetPad) h.Card.Padding = targetPad;
            double targetOp = s.Bypassed ? 0.65 : 1.0;
            if (Math.Abs(h.Card.Opacity - targetOp) > 1e-3) h.Card.Opacity = targetOp;

            var delVis = selected ? Visibility.Visible : Visibility.Collapsed;
            if (h.DeleteBtn.Visibility != delVis) h.DeleteBtn.Visibility = delVis;

            if (h.Symbol.Bypassed != s.Bypassed) h.Symbol.Bypassed = s.Bypassed;

            string bypHeader = s.Bypassed ? Pick("恢复本级 (Space)", "Restore Stage (Space)") : Pick("旁路本级 (Space)", "Bypass Stage (Space)");
            if (!Equals(h.BypassMenuItem.Header, bypHeader)) h.BypassMenuItem.Header = bypHeader;

            string fText = FormatCardFooterText(s);
            if (h.FooterText.Text != fText) h.FooterText.Text = fText;
            if (h.GainValText != null && h.NfValText != null && h.PoutValText != null)
            {
                var (gStr, nfStr, pStr) = FormatCardTelemetryRows(s);
                if (h.GainValText.Text != gStr) h.GainValText.Text = gStr;
                if (h.NfValText.Text != nfStr) h.NfValText.Text = nfStr;
                if (h.PoutValText.Text != pStr) h.PoutValText.Text = pStr;
                h.GainValText.SetResourceReference(TextBlock.ForegroundProperty,
                    s.Bypassed ? "TextMutedBrush" : (s.StageGainDb >= 0 ? "AccentTextBrush" : "TextPrimaryBrush"));
                h.NfValText.SetResourceReference(TextBlock.ForegroundProperty, s.Bypassed ? "TextMutedBrush" : "TextPrimaryBrush");
                h.PoutValText.SetResourceReference(TextBlock.ForegroundProperty, s.Bypassed ? "TextMutedBrush" : "TextSecondaryBrush");
            }
            if (h.MarginTrack != null)
            {
                h.MarginTrack.ToolTip = s.BackoffToP1db.HasValue
                    ? Pick($"P1dB 裕量 {s.BackoffToP1db.Value:+0.0;-0.0;0.0} dB", $"P1dB Margin {s.BackoffToP1db.Value:+0.0;-0.0;0.0} dB")
                    : Pick("线性无压缩限制", "Linear (no compression limit)");
            }
            if (h.MarginFill != null)
            {
                var (ratio, mKey) = ComputeMarginBar(s);
                h.MarginFill.Width = Math.Round(h.TrackWidth * ratio);
                h.MarginFill.SetResourceReference(Border.BackgroundProperty, mKey);
            }
            if (h.S2pBadge != null)
            {
                bool hasS2p = _app.S2pMap.ContainsKey(s.Id);
                h.S2pBadge.Visibility = hasS2p ? Visibility.Visible : Visibility.Collapsed;
                if (hasS2p)
                {
                    string? p = i < _app.Project.Stages.Count ? _app.Project.Stages[i].S2pPath : null;
                    h.S2pBadge.ToolTip = string.IsNullOrWhiteSpace(p)
                        ? Pick("实测 S2P（已内嵌）", "Measured S2P (Embedded)")
                        : Pick($"实测 S2P：{System.IO.Path.GetFileName(p)}", $"Measured S2P: {System.IO.Path.GetFileName(p)}");
                }
                else
                {
                    h.S2pBadge.ToolTip = null;
                }
            }
            h.Card.ToolTip = BuildCardTooltip(s);
        }
        bool hasActiveMixer = eval.Stages.Any(x => !x.Bypassed && x.Kind == StageKind.Mixer);
        _connectorOverlay?.UpdateState(
            _app.SelectedStageIndex,
            eval.Stages.Select(x => x.Bypassed).ToArray(),
            eval.Summary.Direction == ChainDirection.Transmit,
            hasActiveMixer);
    }

    private static string BuildCardTooltip(StageResult s)
    {
        var sb = new StringBuilder(128);
        sb.Append($"S{s.Index} {s.Name} ({s.PartNumber})");
        if (s.Bypassed)
        {
            sb.Append(Pick("\n状态：旁路直通 (0 dB)", "\nStatus: Bypassed Thru (0 dB)"));
        }
        else
        {
            sb.Append($"\nGain {s.StageGainDb:+0.0;-0.0;0.0} dB · NF {s.StageNfDb:F2} dB");
            if (s.StageOip3Dbm.HasValue) sb.Append($" · OIP3 {s.StageOip3Dbm.Value:+0.0;-0.0;0.0} dBm");
            if (s.StageOp1dbDbm.HasValue) sb.Append($" · OP1dB {s.StageOp1dbDbm.Value:+0.0;-0.0;0.0} dBm");
            sb.Append($"\nPin {s.PinDbm:+0.0;-0.0;0.0} → Pout {s.PoutDbm:+0.0;-0.0;0.0} dBm · {CascadeEngine.FormatFreq(s.FreqOutMhz)}");
            if (s.BackoffToP1db.HasValue) sb.Append(Pick($" · P1dB 裕量 {s.BackoffToP1db.Value:+0.0;-0.0;0.0} dB", $" · P1dB Margin {s.BackoffToP1db.Value:+0.0;-0.0;0.0} dB"));
            if (!string.IsNullOrEmpty(s.StatusReason)) sb.Append($"\n⚠ {s.StatusReason}");
        }
        return sb.ToString();
    }

    private void BuildStageCards(EvaluationResult eval)
    {
        _cardHandles.Clear();
        _dragHoveredHandle = null;

        CardsScrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        CardsScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        string firstId = eval.Stages.Count > 0 ? eval.Stages[0].Id : "";
        if (_lastFirstStageId != firstId)
        {
            _lastFirstStageId = firstId;
            CardsScrollViewer.ScrollToTop();
        }

        bool detailed = _app.Preferences.CascadeCardDetailed;
        bool hasSfb = eval.Stages.Any(x => x.Kind == StageKind.SwitchFilterBank);
        const double hGap = 14.0;
        const double vGap = 11.0;
        double cardW = detailed ? 134.0 : 110.0;
        double cardH = detailed ? 130.0 : (hasSfb ? 92.0 : 80.0);

        var cardsHost = new Grid { Background = Brushes.Transparent };
        var overlay = new ChainConnectorOverlay();
        Panel.SetZIndex(overlay, 0);

        Panel container = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(24, 3, 28, 0)
        };
        Panel.SetZIndex(container, 1);

        cardsHost.Children.Add(overlay);
        cardsHost.Children.Add(container);

        for (int i = 0; i < eval.Stages.Count; i++)
        {
            int idx = i;
            var s = eval.Stages[i];
            bool selected = idx == _app.SelectedStageIndex;

            string borderKey = ResolveBorderKey(s, selected);
            string bgKey = ResolveBgKey(s, selected);

            var card = new Border
            {
                Width = cardW,
                Height = cardH,
                BorderThickness = new Thickness(selected ? 2 : 1),
                CornerRadius = new CornerRadius(10),
                Padding = selected ? new Thickness(4, 2, 4, 2) : new Thickness(5, 3, 5, 3),
                Margin = new Thickness(0, 0, hGap, vGap),
                Cursor = Cursors.Hand,
                AllowDrop = true,
                Focusable = true,
                FocusVisualStyle = null,
                ClipToBounds = true,
                Opacity = s.Bypassed ? 0.65 : 1.0,
                ToolTip = BuildCardTooltip(s)
            };
            card.SetResourceReference(Border.BackgroundProperty, bgKey);
            card.SetResourceReference(Border.BorderBrushProperty, borderKey);

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var topRow = new DockPanel { MinHeight = 15 };
            var delX = new Button
            {
                Content = "×",
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(4, 0, 2, 0),
                MinHeight = 15,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FocusVisualStyle = null,
                Cursor = Cursors.Hand,
                ToolTip = Loc.Get("Common.Delete"),
                Visibility = selected ? Visibility.Visible : Visibility.Collapsed
            };
            delX.SetResourceReference(FrameworkElement.StyleProperty, "MicroIconButton");
            delX.SetResourceReference(Button.ForegroundProperty, "DangerTextBrush");
            DockPanel.SetDock(delX, Dock.Right);
            delX.Click += (_, evArgs) =>
            {
                evArgs.Handled = true;
                _app.DeleteStageAt(idx);
            };
            topRow.Children.Add(delX);

            bool hasS2p = _app.S2pMap.ContainsKey(s.Id);
            string? s2pPath = idx < _app.Project.Stages.Count ? _app.Project.Stages[idx].S2pPath : null;
            var s2pBadge = new Border
            {
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(3, 0, 3, 0),
                Margin = new Thickness(2, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = hasS2p ? Visibility.Visible : Visibility.Collapsed,
                ToolTip = hasS2p ? (string.IsNullOrWhiteSpace(s2pPath) ? Pick("实测 S2P（已内嵌）", "Measured S2P (Embedded)") : Pick($"实测 S2P：{System.IO.Path.GetFileName(s2pPath)}", $"Measured S2P: {System.IO.Path.GetFileName(s2pPath)}")) : null
            };
            s2pBadge.SetResourceReference(Border.BackgroundProperty, "SuccessSoftBrush");
            s2pBadge.SetResourceReference(Border.BorderBrushProperty, "SuccessBorderBrush");
            s2pBadge.BorderThickness = new Thickness(1);
            var s2pTb = new TextBlock { Text = "S2P", FontSize = 10.0, FontWeight = FontWeights.Bold };
            s2pTb.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
            s2pBadge.Child = s2pTb;
            DockPanel.SetDock(s2pBadge, Dock.Right);
            topRow.Children.Add(s2pBadge);

            string badgeText = s.Kind switch
            {
                StageKind.Filter => $"S{s.Index} · {s.EffectiveFilterType.ShortLabel()}",
                StageKind.SwitchFilterBank => s.SfbAllDisabled
                    ? Pick($"S{s.Index} · 断路", $"S{s.Index} · Open")
                    : $"S{s.Index} · {s.ActiveSfbChannelName} {s.ActiveSfbChannelRange}",
                StageKind.Splitter => $"S{s.Index} · {s.EffectiveSplitterType.ShortLabel()}",
                StageKind.Switch => $"S{s.Index} · {s.EffectiveSwitchType.ShortLabel()}",
                StageKind.Attenuator => $"S{s.Index} · {s.EffectiveAttenuatorType.ShortLabel()}",
                _ => $"S{s.Index} · {s.Kind.ShortLabel()}"
            };
            var badgeTb = new TrackedTextBlock
            {
                Text = badgeText,
                FontSize = 10.0,
                FontWeight = FontWeights.Bold,
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                LetterSpacing = 0.35,
                VerticalAlignment = VerticalAlignment.Center
            };
            badgeTb.SetResourceReference(TrackedTextBlock.ForegroundProperty, s.SfbAllDisabled ? "DangerTextBrush" : "AccentTextBrush");
            topRow.Children.Add(badgeTb);
            stack.Children.Add(topRow);

            int sfbVisActive = (s.Kind == StageKind.SwitchFilterBank && !s.SfbAllDisabled && idx < _app.Project.Stages.Count)
                ? (_app.Project.Stages[idx].FilterBank ?? FilterBankSpec.DefaultBroadband4Band())
                    .GetVisualSlotIndex(s.ActiveSfbChannelIndex, Math.Max(s.SfbEnabledChannels, 1))
                : -1;

            var symbolIcon = new RfSymbolIcon
            {
                Kind = s.Kind,
                FilterType = s.EffectiveFilterType,
                SplitterType = s.EffectiveSplitterType,
                SwitchType = s.EffectiveSwitchType,
                AttenuatorType = s.EffectiveAttenuatorType,
                SfbBranchCount = s.Kind == StageKind.SwitchFilterBank ? s.SfbEnabledChannels : 3,
                SfbActiveBranch = s.Kind == StageKind.SwitchFilterBank ? sfbVisActive : 1,
                Bypassed = s.Bypassed,
                Width = detailed ? 24 : 20,
                Height = detailed ? 20 : 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 1)
            };
            stack.Children.Add(symbolIcon);

            var nameTb = new TrackedTextBlock
            {
                Text = s.Name,
                FontSize = 12.0,
                FontWeight = FontWeights.Bold,
                LetterSpacing = 0.65,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0)
            };
            nameTb.SetResourceReference(TrackedTextBlock.ForegroundProperty, "TextPrimaryBrush");
            stack.Children.Add(nameTb);

            if (s.Kind == StageKind.SwitchFilterBank && idx < _app.Project.Stages.Count)
            {
                var fb = _app.Project.Stages[idx].EnsureFilterBank();
                var enabledIndices = fb.Channels
                    .Select((ch, ci) => (ch, ci))
                    .Where(x => x.ch.Enabled)
                    .ToList();

                var chStrip = new DockPanel
                {
                    LastChildFill = true,
                    Height = 16,
                    Margin = new Thickness(0, 1, 0, 0)
                };

                if (enabledIndices.Count == 0)
                {
                    var offTb = new TextBlock
                    {
                        Text = Pick("未启用通道", "No Active Ch"),
                        FontSize = 10.0,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    offTb.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                    chStrip.Children.Add(offTb);
                }
                else
                {
                    int curPos = enabledIndices.FindIndex(x => x.ci == s.ActiveSfbChannelIndex);
                    if (curPos < 0) curPos = 0;
                    int prevCi = enabledIndices[(curPos - 1 + enabledIndices.Count) % enabledIndices.Count].ci;
                    int nextCi = enabledIndices[(curPos + 1) % enabledIndices.Count].ci;

                    var prevB = new Button
                    {
                        Content = "‹", Height = 15, MinHeight = 15, Width = 16, Padding = new Thickness(0), FontSize = 11, FocusVisualStyle = null,
                        BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = Pick("上一启用通道", "Previous enabled channel")
                    };
                    prevB.SetResourceReference(FrameworkElement.StyleProperty, "MicroIconButton");
                    prevB.SetResourceReference(Button.BackgroundProperty, "ButtonBgBrush");
                    prevB.SetResourceReference(Button.ForegroundProperty, "TextPrimaryBrush");
                    prevB.SetResourceReference(Button.BorderBrushProperty, "HairlineStrongBrush");
                    prevB.Click += (_, evArgs) => { evArgs.Handled = true; _app.SelectSfbChannel(idx, prevCi); };
                    DockPanel.SetDock(prevB, Dock.Left);

                    var nextB = new Button
                    {
                        Content = "›", Height = 15, MinHeight = 15, Width = 16, Padding = new Thickness(0), FontSize = 11, FocusVisualStyle = null,
                        BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = Pick("下一启用通道", "Next enabled channel")
                    };
                    nextB.SetResourceReference(FrameworkElement.StyleProperty, "MicroIconButton");
                    nextB.SetResourceReference(Button.BackgroundProperty, "ButtonBgBrush");
                    nextB.SetResourceReference(Button.ForegroundProperty, "TextPrimaryBrush");
                    nextB.SetResourceReference(Button.BorderBrushProperty, "HairlineStrongBrush");
                    nextB.Click += (_, evArgs) => { evArgs.Handled = true; _app.SelectSfbChannel(idx, nextCi); };
                    DockPanel.SetDock(nextB, Dock.Right);

                    var chLbl = new TextBlock
                    {
                        Text = $"{s.ActiveSfbChannelName} ({curPos + 1}/{enabledIndices.Count})",
                        FontSize = 10.0,
                        FontWeight = FontWeights.Bold,
                        TextAlignment = TextAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(2, 0, 2, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    chLbl.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");

                    chStrip.Children.Add(prevB);
                    chStrip.Children.Add(nextB);
                    chStrip.Children.Add(chLbl);
                }
                stack.Children.Add(chStrip);
            }

            var footerText = new TrackedTextBlock
            {
                Text = FormatCardFooterText(s),
                FontSize = 10.0,
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                LetterSpacing = 0.25,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, detailed ? 2 : 0)
            };
            footerText.SetResourceReference(TrackedTextBlock.ForegroundProperty, "TextMutedBrush");
            stack.Children.Add(footerText);

            TextBlock? gainValTb = null;
            TextBlock? nfValTb = null;
            TextBlock? poutValTb = null;
            Border? marginTrack = null;
            Border? marginFill = null;
            double trackWidth = Math.Max(cardW - 14.0, 48.0);
            if (detailed && s.Kind != StageKind.SwitchFilterBank)
            {
                var (gStr, nfStr, pStr) = FormatCardTelemetryRows(s);
                var telBox = new Border
                {
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(2, 2, 2, 2),
                    Margin = new Thickness(0, 1, 0, 2)
                };
                telBox.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
                var telGrid = new Grid();
                telGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                telGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                telGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                telGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                telGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var telFont = new FontFamily("Segoe UI, Microsoft YaHei UI");
                TextBlock AddTelRow(int row, string lbl, string val, string valBrush)
                {
                    var l = new TextBlock { Text = lbl, FontSize = 10.0, FontFamily = telFont, VerticalAlignment = VerticalAlignment.Center };
                    l.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                    Grid.SetRow(l, row); Grid.SetColumn(l, 0);
                    telGrid.Children.Add(l);
                    var v = new TextBlock
                    {
                        Text = val, FontSize = 10.0, FontFamily = telFont, FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
                    };
                    Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
                    v.SetResourceReference(TextBlock.ForegroundProperty, s.Bypassed ? "TextMutedBrush" : valBrush);
                    Grid.SetRow(v, row); Grid.SetColumn(v, 1);
                    telGrid.Children.Add(v);
                    return v;
                }

                gainValTb = AddTelRow(0, "G", gStr, s.StageGainDb >= 0 ? "AccentTextBrush" : "TextPrimaryBrush");
                nfValTb = AddTelRow(1, "NF", nfStr, "TextPrimaryBrush");
                poutValTb = AddTelRow(2, "Pout", pStr, "TextSecondaryBrush");
                telBox.Child = telGrid;
                stack.Children.Add(telBox);
            }

            if (detailed)
            {
                var (ratio, mKey) = ComputeMarginBar(s);
                marginTrack = new Border
                {
                    Height = 3,
                    CornerRadius = new CornerRadius(1.5),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    ToolTip = s.BackoffToP1db.HasValue
                        ? Pick($"P1dB 裕量 {s.BackoffToP1db.Value:+0.0;-0.0;0.0} dB", $"P1dB Margin {s.BackoffToP1db.Value:+0.0;-0.0;0.0} dB")
                        : Pick("线性无压缩限制", "Linear (no compression limit)")
                };
                marginTrack.SetResourceReference(Border.BackgroundProperty, "TrackBgBrush");
                marginFill = new Border
                {
                    Height = 3,
                    Width = Math.Round(trackWidth * ratio),
                    CornerRadius = new CornerRadius(1.5),
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                marginFill.SetResourceReference(Border.BackgroundProperty, mKey);
                marginTrack.Child = marginFill;
                stack.Children.Add(marginTrack);
            }

            card.Child = stack;

            var cardMenu = new ContextMenu();
            var miEdit = new MenuItem { Header = Loc.Get("Cascade.Ctx.Edit") };
            miEdit.Click += (_, _) => OpenStageEditor(idx);
            var miReplaceLib = new MenuItem { Header = Loc.Get("Cascade.Ctx.ReplaceLib") };
            miReplaceLib.Click += (_, _) => ReplaceStageFromLibrary(idx);
            var miByp = new MenuItem { Header = s.Bypassed ? Pick("恢复本级 (Space)", "Restore Stage (Space)") : Pick("旁路本级 (Space)", "Bypass Stage (Space)") };
            miByp.Click += (_, _) => _app.ToggleBypassAt(idx);
            var miPrev = new MenuItem { Header = Loc.Get("Cascade.Ctx.MovePrev"), IsEnabled = idx > 0 };
            miPrev.Click += (_, _) => _app.MoveStage(idx, idx - 1);
            var miNext = new MenuItem { Header = Loc.Get("Cascade.Ctx.MoveNext"), IsEnabled = idx + 1 < eval.Stages.Count };
            miNext.Click += (_, _) => _app.MoveStage(idx, idx + 1);
            var miDup = new MenuItem { Header = Loc.Get("Cascade.Ctx.Duplicate") };
            miDup.Click += (_, _) => { _app.SelectStage(idx); _app.DuplicateSelectedStage(); };
            var miDel = new MenuItem { Header = Loc.Get("Cascade.Ctx.Delete"), IsEnabled = eval.Stages.Count > 1 };
            miDel.Click += (_, _) => _app.DeleteStageAt(idx);
            cardMenu.Items.Add(miEdit);
            cardMenu.Items.Add(miReplaceLib);
            cardMenu.Items.Add(miByp);
            cardMenu.Items.Add(new Separator());
            cardMenu.Items.Add(miPrev);
            cardMenu.Items.Add(miNext);
            cardMenu.Items.Add(new Separator());
            cardMenu.Items.Add(miDup);
            cardMenu.Items.Add(miDel);
            card.ContextMenu = cardMenu;

            var handle = new StageCardHandle
            {
                Card = card,
                DeleteBtn = delX,
                BypassMenuItem = miByp,
                Symbol = symbolIcon,
                FooterText = footerText,
                GainValText = gainValTb,
                NfValText = nfValTb,
                PoutValText = poutValTb,
                MarginTrack = marginTrack,
                MarginFill = marginFill,
                TrackWidth = trackWidth,
                S2pBadge = s2pBadge,
                ActiveBorderKey = borderKey,
                ActiveBgKey = bgKey,
                IsSelected = selected,
                IsBypassed = s.Bypassed
            };
            _cardHandles.Add(handle);

            card.MouseLeftButtonDown += (_, e) =>
            {
                var src = e.OriginalSource as DependencyObject;
                if (FindVisualAncestor<Button>(src) != null || FindVisualAncestor<TextBox>(src) != null)
                {
                    _dragSourceStageIdx = -1;
                    return;
                }
                if (e.ClickCount == 2)
                {
                    _dragSourceStageIdx = -1;
                    OpenStageEditor(idx);
                    e.Handled = true;
                    return;
                }
                _dragStart = e.GetPosition(null);
                _dragSourceStageIdx = idx;
                UiHelpers.CommitFocusedUiEdits(Window.GetWindow(this));
                card.Focus();
                _app.SelectStage(idx);
            };
            card.MouseLeave += (_, _) =>
            {
                if (Mouse.LeftButton != MouseButtonState.Pressed && _dragSourceStageIdx == idx)
                    _dragSourceStageIdx = -1;
            };
            card.MouseLeftButtonUp += (_, _) =>
            {
                if (_dragSourceStageIdx == idx)
                    _dragSourceStageIdx = -1;
            };
            card.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    if (_dragSourceStageIdx == idx) _dragSourceStageIdx = -1;
                    return;
                }
                if (_dragSourceStageIdx == idx)
                {
                    var diff = e.GetPosition(null) - _dragStart;
                    if (Math.Abs(diff.X) > 6 || Math.Abs(diff.Y) > 6)
                    {
                        card.Opacity = 0.52;
                        DragDrop.DoDragDrop(card, new DataObject("RFPlannerStageIdx", idx), DragDropEffects.Move);
                        _dragSourceStageIdx = -1;
                        ResetAllDragVisuals();
                    }
                }
            };

            card.DragOver += (_, e) =>
            {
                if (!ReferenceEquals(_dragHoveredHandle, handle))
                    ClearHoveredCardVisual();

                Point p = e.GetPosition(card);
                bool before = p.X < card.ActualWidth * 0.5;
                if (e.Data.GetDataPresent("RFPlannerNewKind"))
                {
                    card.BorderThickness = before ? new Thickness(3, 1, 1, 1) : new Thickness(1, 1, 3, 1);
                    card.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                    _dragHoveredHandle = handle;
                    e.Effects = DragDropEffects.Copy;
                    e.Handled = true;
                }
                else if (e.Data.GetDataPresent("RFPlannerStageIdx"))
                {
                    int from = (int)e.Data.GetData("RFPlannerStageIdx")!;
                    int to = CascadeEngine.NormalizeDragReorderTarget(from, idx, before, _app.Project.Stages.Count);
                    if (to == from)
                    {
                        card.BorderThickness = new Thickness(handle.IsSelected ? 2 : 1);
                        card.SetResourceReference(Border.BorderBrushProperty, handle.ActiveBorderKey);
                        _dragHoveredHandle = null;
                        e.Effects = DragDropEffects.None;
                        e.Handled = true;
                        return;
                    }
                    card.BorderThickness = before ? new Thickness(3, 1, 1, 1) : new Thickness(1, 1, 3, 1);
                    card.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                    _dragHoveredHandle = handle;
                    e.Effects = DragDropEffects.Move;
                    e.Handled = true;
                }
            };
            card.DragLeave += (_, _) =>
            {
                card.BorderThickness = new Thickness(handle.IsSelected ? 2 : 1);
                card.SetResourceReference(Border.BorderBrushProperty, handle.ActiveBorderKey);
                if (ReferenceEquals(_dragHoveredHandle, handle))
                    _dragHoveredHandle = null;
            };
            card.Drop += (_, e) =>
            {
                UiHelpers.CommitFocusedUiEdits(Window.GetWindow(this));
                ResetAllDragVisuals();
                Point p = e.GetPosition(card);
                bool before = p.X < card.ActualWidth * 0.5;
                if (e.Data.GetDataPresent("RFPlannerNewKind"))
                {
                    var k = (StageKind)e.Data.GetData("RFPlannerNewKind")!;
                    FilterType? ft = e.Data.GetDataPresent("RFPlannerNewFilter") ? (FilterType)e.Data.GetData("RFPlannerNewFilter")! : null;
                    _app.InsertStageAt(k, before ? idx : idx + 1, ft);
                    e.Handled = true;
                }
                else if (e.Data.GetDataPresent("RFPlannerStageIdx"))
                {
                    int from = (int)e.Data.GetData("RFPlannerStageIdx")!;
                    int to = CascadeEngine.NormalizeDragReorderTarget(from, idx, before, _app.Project.Stages.Count);
                    if (to != from) _app.MoveStage(from, to);
                    e.Handled = true;
                }
            };

            container.Children.Add(card);
        }

        _connectorOverlay = overlay;
        bool hasActiveMixer = eval.Stages.Any(x => !x.Bypassed && x.Kind == StageKind.Mixer);
        overlay.Bind(container, _app.SelectedStageIndex, eval.Stages.Select(x => x.Bypassed).ToArray(), eval.Summary.Direction == ChainDirection.Transmit, hasActiveMixer);
        container.SizeChanged += (_, _) => overlay.InvalidateVisual();
        cardsHost.SizeChanged += (_, _) => overlay.InvalidateVisual();

        CardsScrollViewer.Content = cardsHost;
    }

    private void CardsScrollViewer_DragOver(object sender, DragEventArgs e)
    {
        ClearHoveredCardVisual();
        if (e.Data.GetDataPresent("RFPlannerNewKind"))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
        else if (e.Data.GetDataPresent("RFPlannerStageIdx"))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        }
    }

    private void CardsScrollViewer_DragLeave(object sender, DragEventArgs e) => ClearHoveredCardVisual();

    private void CardsScrollViewer_Drop(object sender, DragEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(Window.GetWindow(this));
        ResetAllDragVisuals();
        if (e.Data.GetDataPresent("RFPlannerNewKind"))
        {
            var k = (StageKind)e.Data.GetData("RFPlannerNewKind")!;
            FilterType? ft = e.Data.GetDataPresent("RFPlannerNewFilter") ? (FilterType)e.Data.GetData("RFPlannerNewFilter")! : null;
            _app.InsertStageAt(k, _app.Project.Stages.Count, ft);
            e.Handled = true;
        }
        else if (e.Data.GetDataPresent("RFPlannerStageIdx"))
        {
            e.Handled = true;
        }
    }
}
