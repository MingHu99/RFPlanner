using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Localization;

namespace RFPlanner.App.Controls;

/// <summary>
/// Reusable AWR RF Planner-style curve visibility &amp; per-row unit selector list.
/// Builds row visuals once per curve group and updates states / Left-Right axis badges in place (zero flicker).
/// </summary>
public sealed class PlotCurveSelectorList : StackPanel
{
    private sealed class RowHandle
    {
        public required PlotCurveOption Option { get; init; }
        public required Border RowHost { get; init; }
        public required CheckBox Check { get; init; }
        public required CurveSwatchElement Swatch { get; init; }
        public required TextBlock NameText { get; init; }
        public required Border AxisBadge { get; init; }
        public required TextBlock AxisBadgeText { get; init; }
        public ComboBox? UnitCombo { get; init; }
        public TextBlock? StaticUnitText { get; init; }
    }

    private IReadOnlyList<PlotCurveOption>? _boundOptions;
    private readonly List<RowHandle> _rows = new();
    private bool _syncing;

    public event Action? SelectionChanged;

    private static readonly SolidColorBrush LeftBg = UiHelpers.FreezeBrush(0xE0, 0xF2, 0xFE);
    private static readonly SolidColorBrush LeftFg = UiHelpers.FreezeBrush(0x03, 0x69, 0xA1);
    private static readonly SolidColorBrush RightBg = UiHelpers.FreezeBrush(0xF3, 0xE8, 0xFF);
    private static readonly SolidColorBrush RightFg = UiHelpers.FreezeBrush(0x6D, 0x28, 0xD9);
    private static readonly SolidColorBrush DarkLeftBg = UiHelpers.FreezeBrush(0x0C, 0x35, 0x56);
    private static readonly SolidColorBrush DarkLeftFg = UiHelpers.FreezeBrush(0x38, 0xBD, 0xF8);
    private static readonly SolidColorBrush DarkRightBg = UiHelpers.FreezeBrush(0x2E, 0x1A, 0x47);
    private static readonly SolidColorBrush DarkRightFg = UiHelpers.FreezeBrush(0xC0, 0x84, 0xFC);

    public bool IsDarkTheme { get; set; }

    private PlotAxisAssignment _lastAssignment;
    private bool _themeDirty;

    public PlotCurveSelectorList()
    {
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
            AppLanguage.LanguageChanged -= OnLanguageChanged;
            AppLanguage.LanguageChanged += OnLanguageChanged;
        };
        Unloaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            AppLanguage.LanguageChanged -= OnLanguageChanged;
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _themeDirty && _rows.Count > 0)
            {
                _themeDirty = false;
                SyncInPlace(_lastAssignment);
            }
        };
    }

    private void OnThemeChanged(AppThemeMode _)
    {
        if (IsVisible && _rows.Count > 0)
            SyncInPlace(_lastAssignment);
        else
            _themeDirty = true;
    }

    private void OnLanguageChanged(UiLanguage _)
    {
        if (IsVisible && _rows.Count > 0)
            SyncInPlace(_lastAssignment);
        else
            _themeDirty = true;
    }

    /// <summary>Binds a curve option list (rebuilding visuals only if the list reference changed) and syncs axis badges.</summary>
    public void Bind(IReadOnlyList<PlotCurveOption> options, PlotAxisAssignment assignment)
    {
        if (!ReferenceEquals(_boundOptions, options))
        {
            _boundOptions = options;
            RebuildRows(options);
        }
        SyncInPlace(assignment);
    }

    private void RebuildRows(IReadOnlyList<PlotCurveOption> options)
    {
        _syncing = true;
        Children.Clear();
        _rows.Clear();

        foreach (var opt in options)
        {
            var localOpt = opt;
            var rowHost = new Border
            {
                Height = 30,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(4, 0, 2, 0),
                Margin = new Thickness(0, 0, 0, 2),
                Background = Brushes.Transparent,
                ToolTip = localOpt.Tooltip
            };
            rowHost.MouseEnter += (_, _) => rowHost.SetResourceReference(Border.BackgroundProperty, "GlassSubtleBrush");
            rowHost.MouseLeave += (_, _) => rowHost.Background = Brushes.Transparent;

            var grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });

            var chk = new CheckBox
            {
                IsChecked = localOpt.Enabled,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            Grid.SetColumn(chk, 0);
            grid.Children.Add(chk);

            var swatch = new CurveSwatchElement
            {
                StrokeColor = localOpt.Color,
                LineStyle = localOpt.EffectiveLineStyle,
                Marker = localOpt.Marker,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            Grid.SetColumn(swatch, 1);
            grid.Children.Add(swatch);

            var nameTb = new TextBlock
            {
                Text = localOpt.DisplayName,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(2, 0, 4, 0),
                Cursor = Cursors.Hand
            };
            nameTb.MouseLeftButtonUp += (_, _) =>
            {
                localOpt.Enabled = !localOpt.Enabled;
                if (localOpt.Enabled && _boundOptions != null)
                    PlotAxisResolver.EnforceTwoAxisLimit(_boundOptions, localOpt);
                SelectionChanged?.Invoke();
            };
            Grid.SetColumn(nameTb, 2);
            grid.Children.Add(nameTb);

            var axisTb = new TextBlock
            {
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var axisBadge = new Border
            {
                Width = 19,
                Height = 16,
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(0, 0, 4, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Child = axisTb
            };
            Grid.SetColumn(axisBadge, 3);
            grid.Children.Add(axisBadge);

            ComboBox? unitCombo = null;
            TextBlock? staticUnitTb = null;
            var units = localOpt.UnitLabels;
            if (units.Count > 1)
            {
                unitCombo = new ComboBox
                {
                    Width = 66,
                    Height = 23,
                    FontSize = 12,
                    Padding = new Thickness(5, 0, 2, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    ToolTip = Loc.Format("PlotCurve.SelectUnitTip", localOpt.DisplayName)
                };
                foreach (var u in units) unitCombo.Items.Add(u);
                unitCombo.SelectedIndex = Math.Clamp(localOpt.UnitIndex, 0, units.Count - 1);
                unitCombo.SelectionChanged += (_, _) =>
                {
                    if (_syncing || unitCombo.SelectedIndex < 0) return;
                    localOpt.UnitIndex = unitCombo.SelectedIndex;
                    if (localOpt.Enabled && _boundOptions != null)
                        PlotAxisResolver.EnforceTwoAxisLimit(_boundOptions, localOpt);
                    SelectionChanged?.Invoke();
                };
                Grid.SetColumn(unitCombo, 4);
                grid.Children.Add(unitCombo);
            }
            else
            {
                var staticUnit = new Border
                {
                    Width = 66,
                    Height = 23,
                    CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                staticUnit.SetResourceReference(Border.BackgroundProperty, "GlassSubtleBrush");
                staticUnit.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
                staticUnitTb = new TextBlock
                {
                    Text = units[0],
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                staticUnitTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                staticUnit.Child = staticUnitTb;
                Grid.SetColumn(staticUnit, 4);
                grid.Children.Add(staticUnit);
            }

            chk.Click += (_, _) =>
            {
                if (_syncing) return;
                localOpt.Enabled = chk.IsChecked == true;
                if (localOpt.Enabled && _boundOptions != null)
                    PlotAxisResolver.EnforceTwoAxisLimit(_boundOptions, localOpt);
                SelectionChanged?.Invoke();
            };

            rowHost.Child = grid;
            Children.Add(rowHost);
            _rows.Add(new RowHandle
            {
                Option = localOpt,
                RowHost = rowHost,
                Check = chk,
                Swatch = swatch,
                NameText = nameTb,
                AxisBadge = axisBadge,
                AxisBadgeText = axisTb,
                UnitCombo = unitCombo,
                StaticUnitText = staticUnitTb
            });
        }

        _syncing = false;
    }

    public void SyncInPlace(PlotAxisAssignment assignment)
    {
        _lastAssignment = assignment;
        bool isDark = ThemeManager.IsDark;
        _syncing = true;
        bool dual = assignment.IsDualAxis;
        foreach (var r in _rows)
        {
            var opt = r.Option;
            if (r.Check.IsChecked != opt.Enabled)
                r.Check.IsChecked = opt.Enabled;

            r.Swatch.InvalidateVisual();
            r.NameText.Text = opt.DisplayName;
            r.RowHost.ToolTip = opt.Tooltip;
            r.NameText.SetResourceReference(TextBlock.ForegroundProperty, opt.Enabled ? "TextPrimaryBrush" : "TextMutedBrush");
            r.NameText.FontWeight = opt.Enabled ? FontWeights.Bold : FontWeights.Normal;

            if (r.UnitCombo != null)
            {
                r.UnitCombo.ToolTip = Loc.Format("PlotCurve.SelectUnitTip", opt.DisplayName);
                int clamped = Math.Clamp(opt.UnitIndex, 0, Math.Max(r.UnitCombo.Items.Count - 1, 0));
                if (r.UnitCombo.SelectedIndex != clamped)
                    r.UnitCombo.SelectedIndex = clamped;
            }
            else if (r.StaticUnitText != null)
            {
                r.StaticUnitText.Text = opt.UnitLabels[0];
            }

            if (opt.Enabled && dual && assignment.UseRightByKey.TryGetValue(opt.Key, out bool isRight))
            {
                r.AxisBadge.Visibility = Visibility.Visible;
                r.AxisBadge.Background = isRight
                    ? (isDark ? DarkRightBg : RightBg)
                    : (isDark ? DarkLeftBg : LeftBg);
                r.AxisBadgeText.Foreground = isRight
                    ? (isDark ? DarkRightFg : RightFg)
                    : (isDark ? DarkLeftFg : LeftFg);
                r.AxisBadgeText.Text = isRight ? Loc.Get("PlotCurve.AxisRightShort") : Loc.Get("PlotCurve.AxisLeftShort");
                r.AxisBadge.ToolTip = isRight ? Loc.Get("PlotCurve.AxisRightTip") : Loc.Get("PlotCurve.AxisLeftTip");
            }
            else
            {
                r.AxisBadge.Visibility = Visibility.Collapsed;
            }
        }
        _syncing = false;
    }

    public static string FormatAxisSummary(PlotAxisAssignment assign)
    {
        if (assign.DistinctUnitCount == 0)
            return Loc.Get("PlotCurve.NoCurves");
        string leftLbl = string.IsNullOrEmpty(assign.LeftUnit) ? Loc.Get("PlotCurve.Unitless") : assign.LeftUnit;
        if (!assign.IsDualAxis)
            return Loc.Format("PlotCurve.SingleAxis", leftLbl);
        string rightLbl = string.IsNullOrEmpty(assign.RightUnit) ? Loc.Get("PlotCurve.Unitless") : assign.RightUnit!;
        return assign.DistinctUnitCount > 2
            ? Loc.Format("PlotCurve.DualAxisWarn", leftLbl, rightLbl)
            : Loc.Format("PlotCurve.DualAxis", leftLbl, rightLbl);
    }

    /// <summary>Crisp vector line+marker swatch matching the exact series line style &amp; node marker on RfChartCanvas.</summary>
    private sealed class CurveSwatchElement : FrameworkElement
    {
        private static readonly DashStyle DashPattern = CreateFrozenDash(3.8, 2.2);
        private static readonly DashStyle DashDotPattern = CreateFrozenDash(4.2, 1.8, 1.0, 1.8);
        private static readonly DashStyle DotPattern = CreateFrozenDash(1.1, 2.0);

        private static DashStyle CreateFrozenDash(params double[] dashes)
        {
            var ds = new DashStyle(dashes, 0);
            ds.Freeze();
            return ds;
        }

        private bool? _cachedDark;
        private Pen? _cachedLinePen;
        private Pen? _cachedMarkerPen;

        public Color StrokeColor { get; init; }
        public ChartLineStyle LineStyle { get; init; }
        public ChartMarkerShape Marker { get; init; }

        public CurveSwatchElement()
        {
            Width = 22;
            Height = 14;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double cy = ActualHeight * 0.5;
            bool dark = ThemeManager.IsDark;
            Brush markerFill = UiHelpers.ResolveBrush(this, "GlassCardBrush", Brushes.White);
            if (_cachedDark != dark || _cachedLinePen == null || _cachedMarkerPen == null)
            {
                Color strokeCol = RfChartCanvas.AdaptSeriesColor(StrokeColor, dark);
                var br = new SolidColorBrush(strokeCol);
                br.Freeze();
                var pen = new Pen(br, 2.0)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                    DashCap = PenLineCap.Round,
                    DashStyle = LineStyle switch
                    {
                        ChartLineStyle.Dash => DashPattern,
                        ChartLineStyle.DashDot => DashDotPattern,
                        ChartLineStyle.Dot => DotPattern,
                        _ => DashStyles.Solid
                    }
                };
                pen.Freeze();
                var mPen = new Pen(br, 1.6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                mPen.Freeze();
                _cachedDark = dark;
                _cachedLinePen = pen;
                _cachedMarkerPen = mPen;
            }
            dc.DrawLine(_cachedLinePen, new Point(1, cy), new Point(ActualWidth - 1, cy));

            if (Marker == ChartMarkerShape.None) return;
            double cx = ActualWidth * 0.5;
            var mPenCached = _cachedMarkerPen;
            switch (Marker)
            {
                case ChartMarkerShape.Square:
                    dc.DrawRoundedRectangle(markerFill, mPenCached, new Rect(cx - 2.7, cy - 2.7, 5.4, 5.4), 0.8, 0.8);
                    break;
                case ChartMarkerShape.Diamond:
                    {
                        var g = new StreamGeometry();
                        using (var ctx = g.Open())
                        {
                            ctx.BeginFigure(new Point(cx, cy - 3.4), true, true);
                            ctx.LineTo(new Point(cx + 3.4, cy), true, false);
                            ctx.LineTo(new Point(cx, cy + 3.4), true, false);
                            ctx.LineTo(new Point(cx - 3.4, cy), true, false);
                        }
                        g.Freeze();
                        dc.DrawGeometry(markerFill, mPenCached, g);
                        break;
                    }
                case ChartMarkerShape.TriangleUp:
                    {
                        var g = new StreamGeometry();
                        using (var ctx = g.Open())
                        {
                            ctx.BeginFigure(new Point(cx, cy - 3.3), true, true);
                            ctx.LineTo(new Point(cx + 3.2, cy + 2.4), true, false);
                            ctx.LineTo(new Point(cx - 3.2, cy + 2.4), true, false);
                        }
                        g.Freeze();
                        dc.DrawGeometry(markerFill, mPenCached, g);
                        break;
                    }
                case ChartMarkerShape.TriangleDown:
                    {
                        var g = new StreamGeometry();
                        using (var ctx = g.Open())
                        {
                            ctx.BeginFigure(new Point(cx - 3.2, cy - 2.4), true, true);
                            ctx.LineTo(new Point(cx + 3.2, cy - 2.4), true, false);
                            ctx.LineTo(new Point(cx, cy + 3.3), true, false);
                        }
                        g.Freeze();
                        dc.DrawGeometry(markerFill, mPenCached, g);
                        break;
                    }
                case ChartMarkerShape.Cross:
                    dc.DrawLine(mPenCached, new Point(cx - 3.0, cy), new Point(cx + 3.0, cy));
                    dc.DrawLine(mPenCached, new Point(cx, cy - 3.0), new Point(cx, cy + 3.0));
                    break;
                default:
                    dc.DrawEllipse(markerFill, mPenCached, new Point(cx, cy), 2.9, 2.9);
                    break;
            }
        }
    }
}
