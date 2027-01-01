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
        public required Border SelectionRing { get; init; }
        public required Border FaultStrip { get; init; }
        public required Border DragLeftStrip { get; init; }
        public required Border DragRightStrip { get; init; }
        public required Border HoverActions { get; init; }
        public required Button DeleteBtn { get; init; }
        public required MenuItem BypassMenuItem { get; init; }
        public required RfSymbolIcon Symbol { get; init; }
        public required TextBlock FooterText { get; init; }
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
        public bool IsHovered { get; set; }
        public bool IsFocused { get; set; }
        public bool IsFaulted { get; set; }
        public bool IsBypassed { get; set; }
    }

    private static void SyncCardInteractiveVisual(StageCardHandle h)
    {
        h.SelectionRing.Visibility = (h.IsSelected || h.IsFocused) ? Visibility.Visible : Visibility.Collapsed;
        h.HoverActions.Visibility = (h.IsHovered || h.IsSelected) ? Visibility.Visible : Visibility.Collapsed;
        h.DeleteBtn.Visibility = (h.IsHovered || h.IsSelected) ? Visibility.Visible : Visibility.Collapsed;
        if (h.S2pBadge != null)
            h.S2pBadge.Opacity = (h.IsHovered || h.IsSelected) ? 0.0 : 1.0;
        h.Symbol.Tone = h.IsFaulted
            ? RfIconTone.Danger
            : (h.IsSelected || h.IsHovered) ? RfIconTone.Accent : RfIconTone.Normal;
        string borderKey = h.IsHovered && !h.IsSelected && h.ActiveBorderKey == "HairlineStrongBrush"
            ? "AccentBorderBrush"
            : h.ActiveBorderKey;
        h.Card.SetResourceReference(Border.BorderBrushProperty, borderKey);
    }

    private void ClearHoveredCardVisual()
    {
        if (_dragHoveredHandle != null)
        {
            _dragHoveredHandle.DragLeftStrip.Visibility = Visibility.Collapsed;
            _dragHoveredHandle.DragRightStrip.Visibility = Visibility.Collapsed;
            _dragHoveredHandle = null;
        }
    }

    private void ResetAllDragVisuals()
    {
        _dragHoveredHandle = null;
        foreach (var h in _cardHandles)
        {
            h.Card.Opacity = h.IsBypassed ? 0.65 : 1.0;
            h.DragLeftStrip.Visibility = Visibility.Collapsed;
            h.DragRightStrip.Visibility = Visibility.Collapsed;
            SyncCardInteractiveVisual(h);
        }
        foreach (var (tile, symIcon, lbl) in _dockTiles)
        {
            tile.Background = Brushes.Transparent;
            tile.BorderBrush = Brushes.Transparent;
            symIcon.Tone = RfIconTone.Normal;
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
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

    private static bool ShouldShowMarginBar(StageResult s) =>
        !s.Bypassed && (s.Status == LevelStatus.Overloaded
            || s.Status == LevelStatus.NearCompression
            || s.LimiterClamped
            || (s.BackoffToP1db.HasValue && s.BackoffToP1db.Value < 3.0));

    private static bool IsStageFaulted(StageResult s) =>
        s.ArchitectureWarning != null || s.Status == LevelStatus.Overloaded || s.SfbAllDisabled;

    private static bool IsStageWarned(StageResult s) =>
        !IsStageFaulted(s) && (s.Status == LevelStatus.NearCompression || s.LimiterClamped || s.SfbOutOfBand);

    private void UpdateCardsInPlace(EvaluationResult eval)
    {
        for (int i = 0; i < _cardHandles.Count && i < eval.Stages.Count; i++)
        {
            var h = _cardHandles[i];
            var s = eval.Stages[i];
            bool selected = i == _app.SelectedStageIndex;
            bool faulted = IsStageFaulted(s);
            bool warned = IsStageWarned(s);

            string borderKey = ResolveBorderKey(s, selected);
            string bgKey = ResolveBgKey(s, selected);

            h.IsSelected = selected;
            h.IsBypassed = s.Bypassed;
            h.IsFaulted = faulted;
            h.ActiveBorderKey = borderKey;
            if (h.ActiveBgKey != bgKey)
            {
                h.ActiveBgKey = bgKey;
                h.Card.SetResourceReference(Border.BackgroundProperty, bgKey);
            }
            if (faulted || warned)
            {
                h.FaultStrip.Visibility = Visibility.Visible;
                h.FaultStrip.SetResourceReference(Border.BackgroundProperty, faulted ? "DangerBrush" : "WarningBrush");
            }
            else
            {
                h.FaultStrip.Visibility = Visibility.Collapsed;
            }
            double targetOp = s.Bypassed ? 0.65 : 1.0;
            if (Math.Abs(h.Card.Opacity - targetOp) > 1e-3) h.Card.Opacity = targetOp;

            if (h.Symbol.Bypassed != s.Bypassed) h.Symbol.Bypassed = s.Bypassed;
            SyncCardInteractiveVisual(h);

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
                h.GainValText.SetResourceReference(TextBlock.ForegroundProperty, s.Bypassed ? "TextMutedBrush" : "TextPrimaryBrush");
                h.NfValText.SetResourceReference(TextBlock.ForegroundProperty, s.Bypassed ? "TextMutedBrush" : "TextPrimaryBrush");
                h.PoutValText.SetResourceReference(TextBlock.ForegroundProperty, s.Bypassed ? "TextMutedBrush" : "TextSecondaryBrush");
            }
            if (h.MarginTrack != null)
            {
                bool showBar = ShouldShowMarginBar(s);
                h.MarginTrack.Visibility = showBar ? Visibility.Visible : Visibility.Collapsed;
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
        double cardW = detailed ? 142.0 : 118.0;
        double cardH = detailed ? 140.0 : (hasSfb ? 98.0 : 86.0);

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
            bool faulted = IsStageFaulted(s);
            bool warned = IsStageWarned(s);

            string borderKey = ResolveBorderKey(s, selected);
            string bgKey = ResolveBgKey(s, selected);

            // Fixed 1px BorderThickness always -> zero layout jitter on select/focus/drag
            var card = new Border
            {
                Width = cardW,
                Height = cardH,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(0),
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

            var cardRoot = new Grid();
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 4, 7, 4) };
            var topRow = new DockPanel { MinHeight = 16 };

            bool hasS2p = _app.S2pMap.ContainsKey(s.Id);
            string? s2pPath = idx < _app.Project.Stages.Count ? _app.Project.Stages[idx].S2pPath : null;
            var s2pBadge = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(2, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = hasS2p ? Visibility.Visible : Visibility.Collapsed,
                Opacity = selected ? 0.0 : 1.0,
                ToolTip = hasS2p ? (string.IsNullOrWhiteSpace(s2pPath) ? Pick("实测 S2P（已内嵌）", "Measured S2P (Embedded)") : Pick($"实测 S2P：{System.IO.Path.GetFileName(s2pPath)}", $"Measured S2P: {System.IO.Path.GetFileName(s2pPath)}")) : null
            };
            s2pBadge.SetResourceReference(Border.BackgroundProperty, "SuccessSoftBrush");
            s2pBadge.SetResourceReference(Border.BorderBrushProperty, "SuccessBorderBrush");
            s2pBadge.BorderThickness = new Thickness(1);
            var s2pTb = new TextBlock { Text = "S2P", FontSize = 11.0, FontWeight = FontWeights.SemiBold };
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
            var badgeTb = new TextBlock
            {
                Text = badgeText,
                FontSize = 12.0,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            badgeTb.SetResourceReference(TextBlock.ForegroundProperty, s.SfbAllDisabled ? "DangerTextBrush" : "TextMutedBrush");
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
                Monochrome = true,
                Tone = faulted ? RfIconTone.Danger : selected ? RfIconTone.Accent : RfIconTone.Normal,
                Width = detailed ? 24 : 20,
                Height = detailed ? 20 : 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 1)
            };
            stack.Children.Add(symbolIcon);

            var nameTb = new TextBlock
            {
                Text = s.Name,
                FontSize = 12.0,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1, 0, 0)
            };
            nameTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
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

            var footerText = new TextBlock
            {
                Text = FormatCardFooterText(s),
                FontSize = 12.0,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, detailed ? 2 : 0)
            };
            footerText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            stack.Children.Add(footerText);

            TextBlock? gainValTb = null;
            TextBlock? nfValTb = null;
            TextBlock? poutValTb = null;
            Border? marginTrack = null;
            Border? marginFill = null;
            double trackWidth = Math.Max(cardW - 16.0, 48.0);
            if (detailed && s.Kind != StageKind.SwitchFilterBank)
            {
                var (gStr, nfStr, pStr) = FormatCardTelemetryRows(s);
                var telBox = new Border
                {
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(1, 2, 1, 1),
                    Margin = new Thickness(0, 1, 0, 1)
                };
                telBox.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
                var telGrid = new Grid();
                telGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                telGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                telGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                telGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                telGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                TextBlock AddTelRow(int row, string lbl, string val, string valBrush)
                {
                    var l = new TextBlock { Text = lbl, FontSize = 12.0, VerticalAlignment = VerticalAlignment.Center };
                    l.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                    Grid.SetRow(l, row); Grid.SetColumn(l, 0);
                    telGrid.Children.Add(l);
                    var v = new TextBlock
                    {
                        Text = val, FontSize = 12.0, FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
                    };
                    Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
                    v.SetResourceReference(TextBlock.ForegroundProperty, s.Bypassed ? "TextMutedBrush" : valBrush);
                    Grid.SetRow(v, row); Grid.SetColumn(v, 1);
                    telGrid.Children.Add(v);
                    return v;
                }

                gainValTb = AddTelRow(0, "G", gStr, "TextPrimaryBrush");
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
                    Visibility = ShouldShowMarginBar(s) ? Visibility.Visible : Visibility.Collapsed,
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

            // Overlay layers: fault strip, inner focus/selection ring, zero-shift drag indicators, hover quick-actions
            var faultStrip = new Border
            {
                Width = 3,
                HorizontalAlignment = HorizontalAlignment.Left,
                IsHitTestVisible = false,
                Visibility = (faulted || warned) ? Visibility.Visible : Visibility.Collapsed
            };
            if (faulted || warned)
                faultStrip.SetResourceReference(Border.BackgroundProperty, faulted ? "DangerBrush" : "WarningBrush");

            var selectionRing = new Border
            {
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(7),
                IsHitTestVisible = false,
                Visibility = selected ? Visibility.Visible : Visibility.Collapsed
            };
            selectionRing.SetResourceReference(Border.BorderBrushProperty, "FocusRingBrush");

            var dragLeft = new Border { Width = 3, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            dragLeft.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            var dragRight = new Border { Width = 3, HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            dragRight.SetResourceReference(Border.BackgroundProperty, "AccentBrush");

            var hoverPanel = new StackPanel { Orientation = Orientation.Horizontal };
            var bypMicro = new Button
            {
                Content = "⏻", FontSize = 11, Padding = new Thickness(3, 0, 3, 0), MinHeight = 16,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), FocusVisualStyle = null, Cursor = Cursors.Hand,
                ToolTip = s.Bypassed ? Pick("恢复本级 (Space)", "Restore Stage (Space)") : Pick("旁路本级 (Space)", "Bypass Stage (Space)")
            };
            bypMicro.SetResourceReference(FrameworkElement.StyleProperty, "MicroIconButton");
            bypMicro.SetResourceReference(Button.ForegroundProperty, "TextSecondaryBrush");
            bypMicro.Click += (_, evArgs) => { evArgs.Handled = true; _app.ToggleBypassAt(idx); };

            var editMicro = new Button
            {
                Content = "✎", FontSize = 11, Padding = new Thickness(3, 0, 3, 0), MinHeight = 16,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), FocusVisualStyle = null, Cursor = Cursors.Hand,
                ToolTip = Loc.Get("Cascade.Ctx.Edit")
            };
            editMicro.SetResourceReference(FrameworkElement.StyleProperty, "MicroIconButton");
            editMicro.SetResourceReference(Button.ForegroundProperty, "TextSecondaryBrush");
            editMicro.Click += (_, evArgs) => { evArgs.Handled = true; OpenStageEditor(idx); };

            var delX = new Button
            {
                Content = "×", FontSize = 12, FontWeight = FontWeights.Bold, Padding = new Thickness(3, 0, 3, 0), MinHeight = 16,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), FocusVisualStyle = null, Cursor = Cursors.Hand,
                ToolTip = Loc.Get("Common.Delete"), Visibility = selected ? Visibility.Visible : Visibility.Collapsed
            };
            delX.SetResourceReference(FrameworkElement.StyleProperty, "MicroIconButton");
            delX.SetResourceReference(Button.ForegroundProperty, "DangerTextBrush");
            delX.Click += (_, evArgs) => { evArgs.Handled = true; _app.DeleteStageAt(idx); };

            hoverPanel.Children.Add(bypMicro);
            hoverPanel.Children.Add(editMicro);
            hoverPanel.Children.Add(delX);

            var hoverActions = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 3, 4, 0),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(1, 0, 1, 0),
                Visibility = selected ? Visibility.Visible : Visibility.Collapsed,
                Child = hoverPanel
            };
            hoverActions.SetResourceReference(Border.BackgroundProperty, "GlassCardBrush");

            cardRoot.Children.Add(stack);
            cardRoot.Children.Add(faultStrip);
            cardRoot.Children.Add(selectionRing);
            cardRoot.Children.Add(dragLeft);
            cardRoot.Children.Add(dragRight);
            cardRoot.Children.Add(hoverActions);
            card.Child = cardRoot;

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
                SelectionRing = selectionRing,
                FaultStrip = faultStrip,
                DragLeftStrip = dragLeft,
                DragRightStrip = dragRight,
                HoverActions = hoverActions,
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
                IsFaulted = faulted,
                IsBypassed = s.Bypassed
            };
            _cardHandles.Add(handle);

            card.MouseEnter += (_, _) => { handle.IsHovered = true; SyncCardInteractiveVisual(handle); };
            card.MouseLeave += (_, _) =>
            {
                handle.IsHovered = false;
                SyncCardInteractiveVisual(handle);
                if (Mouse.LeftButton != MouseButtonState.Pressed && _dragSourceStageIdx == idx)
                    _dragSourceStageIdx = -1;
            };
            card.GotKeyboardFocus += (_, _) => { handle.IsFocused = true; SyncCardInteractiveVisual(handle); };
            card.LostKeyboardFocus += (_, _) => { handle.IsFocused = false; SyncCardInteractiveVisual(handle); };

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
                    handle.DragLeftStrip.Visibility = before ? Visibility.Visible : Visibility.Collapsed;
                    handle.DragRightStrip.Visibility = before ? Visibility.Collapsed : Visibility.Visible;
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
                        handle.DragLeftStrip.Visibility = Visibility.Collapsed;
                        handle.DragRightStrip.Visibility = Visibility.Collapsed;
                        _dragHoveredHandle = null;
                        e.Effects = DragDropEffects.None;
                        e.Handled = true;
                        return;
                    }
                    handle.DragLeftStrip.Visibility = before ? Visibility.Visible : Visibility.Collapsed;
                    handle.DragRightStrip.Visibility = before ? Visibility.Collapsed : Visibility.Visible;
                    _dragHoveredHandle = handle;
                    e.Effects = DragDropEffects.Move;
                    e.Handled = true;
                }
            };
            card.DragLeave += (_, _) =>
            {
                handle.DragLeftStrip.Visibility = Visibility.Collapsed;
                handle.DragRightStrip.Visibility = Visibility.Collapsed;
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
