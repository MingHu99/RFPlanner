using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class CascadeView
{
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
                CornerRadius = new CornerRadius(6),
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
                Monochrome = true,
                Tone = RfIconTone.Normal,
                Width = 24,
                Height = 22,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            sp.Children.Add(symIcon);
            var lbl = new TextBlock
            {
                Text = entry.Label,
                FontSize = 12.0,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0)
            };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            sp.Children.Add(lbl);
            tile.Child = sp;

            tile.MouseEnter += (_, _) =>
            {
                tile.SetResourceReference(Border.BackgroundProperty, "HoverSurfaceBrush");
                tile.SetResourceReference(Border.BorderBrushProperty, "AccentBorderBrush");
                symIcon.Tone = RfIconTone.Accent;
                lbl.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            };
            tile.MouseLeave += (_, _) =>
            {
                tile.Background = Brushes.Transparent;
                tile.BorderBrush = Brushes.Transparent;
                symIcon.Tone = RfIconTone.Normal;
                lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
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
}
