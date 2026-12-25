using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Localization;

namespace RFPlanner.App.Controls;

/// <summary>
/// Fast, zero-boxing row data interface consumed by <see cref="FastVirtualTable"/>.
/// </summary>
public interface IFastTableRow
{
    string GetCellText(int columnIndex);
}

/// <summary>
/// Column definition for <see cref="FastVirtualTable"/>.
/// </summary>
public sealed class FastTableColumn
{
    public string HeaderText { get; init; } = "";
    public UIElement? HeaderElement { get; init; }
    public GridLength Width { get; init; } = new(80);
    public double MinWidth { get; init; }
    public FontWeight FontWeight { get; init; } = FontWeights.Normal;
    public Brush? Foreground { get; init; }
    public string? ForegroundResourceKey { get; init; }
    public bool Visible { get; set; } = true;
}

/// <summary>
/// Zero-layout-churn virtualized table control.
/// Renders visible rows directly via DrawingContext + cached Display/ClearType FormattedText,
/// eliminating WPF DataGrid row-inflation and TextBlock layout bubbling completely
/// (~425 ms -> &lt; 5 ms on vendor/filter switches, even at 100,000+ rows).
/// </summary>
public sealed class FastVirtualTable : Grid
{
    public const double DefaultRowHeight = 31.0;
    private const double ScrollBarGutterWidth = 10.0;

    private static readonly FontFamily TableFontFamily = new("Segoe UI, Microsoft YaHei UI");
    private static readonly Typeface NormalTypeface = new(TableFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface SemiBoldTypeface = new(TableFontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface BoldTypeface = new(TableFontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static readonly SolidColorBrush LightTextPrimaryBrush = UiHelpers.FreezeBrush(0x00, 0x00, 0x00);
    private static readonly SolidColorBrush LightTextMutedBrush = UiHelpers.FreezeBrush(0x33, 0x41, 0x55);
    private static readonly SolidColorBrush LightRowEvenBrush = UiHelpers.FreezeBrush(0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush LightRowOddBrush = UiHelpers.FreezeBrush(0xF8, 0xFA, 0xFC);
    private static readonly SolidColorBrush LightRowHoverBrush = UiHelpers.FreezeBrush(0xEF, 0xF6, 0xFF);
    private static readonly SolidColorBrush LightRowSelectedBrush = UiHelpers.FreezeBrush(0xDB, 0xEA, 0xFE);
    private static readonly SolidColorBrush LightRowGridLineBrush = UiHelpers.FreezeBrush(0xE5, 0xEC, 0xF5);

    private static readonly SolidColorBrush DarkTextPrimaryBrush = UiHelpers.FreezeBrush(0xF1, 0xF5, 0xF9);
    private static readonly SolidColorBrush DarkTextMutedBrush = UiHelpers.FreezeBrush(0x8A, 0x99, 0xB0);
    private static readonly SolidColorBrush DarkRowEvenBrush = UiHelpers.FreezeBrush(0x14, 0x1A, 0x24);
    private static readonly SolidColorBrush DarkRowOddBrush = UiHelpers.FreezeBrush(0x17, 0x1F, 0x2C);
    private static readonly SolidColorBrush DarkRowHoverBrush = UiHelpers.FreezeBrush(0x1E, 0x29, 0x3B);
    private static readonly SolidColorBrush DarkRowSelectedBrush = UiHelpers.FreezeBrush(0x17, 0x2B, 0x47);
    private static readonly SolidColorBrush DarkRowGridLineBrush = UiHelpers.FreezeBrush(0x23, 0x2D, 0x3F);

    private static SolidColorBrush TextPrimaryBrush => ThemeManager.IsDark ? DarkTextPrimaryBrush : LightTextPrimaryBrush;
    private static SolidColorBrush TextMutedBrush => ThemeManager.IsDark ? DarkTextMutedBrush : LightTextMutedBrush;
    private static SolidColorBrush RowEvenBrush => ThemeManager.IsDark ? DarkRowEvenBrush : LightRowEvenBrush;
    private static SolidColorBrush RowOddBrush => ThemeManager.IsDark ? DarkRowOddBrush : LightRowOddBrush;
    private static SolidColorBrush RowHoverBrush => ThemeManager.IsDark ? DarkRowHoverBrush : LightRowHoverBrush;
    private static SolidColorBrush RowSelectedBrush => ThemeManager.IsDark ? DarkRowSelectedBrush : LightRowSelectedBrush;
    private static SolidColorBrush RowGridLineBrush => ThemeManager.IsDark ? DarkRowGridLineBrush : LightRowGridLineBrush;

    private readonly struct TextCacheKey : IEquatable<TextCacheKey>
    {
        public readonly string Text;
        public readonly int ColIndex;
        public readonly int WidthPx;

        public TextCacheKey(string text, int colIndex, int widthPx)
        {
            Text = text;
            ColIndex = colIndex;
            WidthPx = widthPx;
        }

        public bool Equals(TextCacheKey other) =>
            ColIndex == other.ColIndex && WidthPx == other.WidthPx && string.Equals(Text, other.Text, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is TextCacheKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Text, ColIndex, WidthPx);
    }

    private sealed class TableViewportCanvas : FrameworkElement
    {
        private readonly FastVirtualTable _owner;

        public TableViewportCanvas(FastVirtualTable owner)
        {
            _owner = owner;
            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            ClipToBounds = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
        }

        protected override void OnRender(DrawingContext dc)
        {
            _owner.RenderViewport(dc, ActualWidth, ActualHeight);
        }
    }

    private readonly Grid _headerGrid;
    private readonly ScrollViewer _headerScroll;
    private readonly TableViewportCanvas _viewport;
    private readonly ScrollBar _scrollBar;
    private readonly ScrollBar _hScrollBar;
    private readonly List<FastTableColumn> _columns = new();
    private readonly List<UIElement> _headerElements = new();
    private readonly Dictionary<TextCacheKey, FormattedText> _textCache = new(512);

    private IReadOnlyList<IFastTableRow> _items = Array.Empty<IFastTableRow>();
    private int _topIndex;
    private double _hOffset;
    private double _lastViewportW;
    private int _selectedIndex = -1;
    private int _hoveredDataIndex = -1;
    private int _visibleRows = 18;
    private bool _pendingEnsureSelectedVisible;
    private bool _syncingScroll;
    private double _lastDpi = 1.0;
    private bool _lastRenderedDark;

    public double RowHeight { get; init; } = DefaultRowHeight;

    private string? _emptyText;
    public string EmptyText
    {
        get => _emptyText ?? Loc.Get("Picker.EmptyText");
        set => _emptyText = value;
    }

    public ContextMenu? RowContextMenu
    {
        get => _viewport.ContextMenu;
        set => _viewport.ContextMenu = value;
    }

    public int ItemCount => _items.Count;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set => SelectIndex(value, ensureVisible: false, raiseEvent: true);
    }

    public IFastTableRow? SelectedItem =>
        _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;

    public event EventHandler? SelectionChanged;
    public event EventHandler<IFastTableRow>? RowDoubleClicked;

    public FastVirtualTable()
    {
        Background = Brushes.Transparent;
        Focusable = true;
        FocusVisualStyle = null;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        RowDefinitions.Add(new RowDefinition { Height = new GridLength(31) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Row 0: Interactive Header Strip (hosts native Excel-style filter buttons, horizontally synced with viewport)
        _headerGrid = new Grid { SnapsToDevicePixels = true, HorizontalAlignment = HorizontalAlignment.Left };
        _headerScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = _headerGrid
        };
        _headerScroll.ScrollChanged += HeaderScroll_ScrollChanged;
        var headerHost = new Grid();
        headerHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ScrollBarGutterWidth) });
        SetColumn(_headerScroll, 0);
        headerHost.Children.Add(_headerScroll);

        var headerBorder = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = headerHost
        };
        headerBorder.SetResourceReference(Border.BackgroundProperty, "TableHeaderBrush");
        headerBorder.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
        SetRow(headerBorder, 0);
        Children.Add(headerBorder);

        // Row 1: Direct-rendered viewport + fixed-width vertical scrollbar gutter (zero horizontal jump)
        var bodyGrid = new Grid();
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ScrollBarGutterWidth) });
        SetRow(bodyGrid, 1);

        _viewport = new TableViewportCanvas(this);
        _headerGrid.SizeChanged += (_, _) => _viewport.InvalidateVisual();
        _viewport.SizeChanged += Viewport_SizeChanged;
        _viewport.MouseMove += Viewport_MouseMove;
        _viewport.MouseLeave += Viewport_MouseLeave;
        _viewport.MouseLeftButtonDown += Viewport_MouseLeftButtonDown;
        _viewport.PreviewMouseRightButtonDown += Viewport_PreviewMouseRightButtonDown;
        _viewport.ContextMenuOpening += Viewport_ContextMenuOpening;
        SetColumn(_viewport, 0);
        bodyGrid.Children.Add(_viewport);

        _scrollBar = new ScrollBar
        {
            Orientation = Orientation.Vertical,
            Minimum = 0,
            Maximum = 0,
            SmallChange = 1,
            LargeChange = 10,
            ViewportSize = 10,
            Width = ScrollBarGutterWidth - 2,
            HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = Visibility.Hidden
        };
        _scrollBar.ValueChanged += ScrollBar_ValueChanged;
        SetColumn(_scrollBar, 1);
        bodyGrid.Children.Add(_scrollBar);

        Children.Add(bodyGrid);

        // Row 2: Optional Horizontal ScrollBar (auto-collapses when all columns fit inside viewport)
        _hScrollBar = new ScrollBar
        {
            Orientation = Orientation.Horizontal,
            Minimum = 0,
            Maximum = 0,
            SmallChange = 32,
            LargeChange = 120,
            ViewportSize = 200,
            Height = 10,
            Visibility = Visibility.Collapsed
        };
        _hScrollBar.ValueChanged += HScrollBar_ValueChanged;
        SetRow(_hScrollBar, 2);
        Children.Add(_hScrollBar);

        PreviewMouseWheel += OnTableMouseWheel;
        KeyDown += OnTableKeyDown;
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
            if (_themeDirty && IsVisible) { _themeDirty = false; _viewport.InvalidateVisual(); }
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _themeDirty) { _themeDirty = false; _viewport.InvalidateVisual(); }
        };
    }

    private bool _themeDirty;

    private void OnThemeChanged(AppThemeMode _)
    {
        _textCache.Clear();
        if (IsVisible) { _themeDirty = false; _viewport.InvalidateVisual(); }
        else _themeDirty = true;
    }

    public void ConfigureColumns(IReadOnlyList<FastTableColumn> columns)
    {
        _columns.Clear();
        _columns.AddRange(columns);
        _textCache.Clear();

        _headerGrid.Children.Clear();
        _headerGrid.ColumnDefinitions.Clear();
        _headerElements.Clear();

        for (int i = 0; i < _columns.Count; i++)
        {
            var col = _columns[i];
            _headerGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = col.Visible ? col.Width : new GridLength(0),
                MinWidth = col.Visible ? col.MinWidth : 0
            });

            UIElement hdrEl;
            if (col.HeaderElement != null)
            {
                hdrEl = col.HeaderElement;
                if (hdrEl is FrameworkElement fe)
                {
                    fe.VerticalAlignment = VerticalAlignment.Center;
                    fe.HorizontalAlignment = HorizontalAlignment.Left;
                    fe.Margin = new Thickness(5, 0, 2, 0);
                }
            }
            else
            {
                var hdrTb = new TextBlock
                {
                    Text = col.HeaderText,
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(8, 0, 4, 0)
                };
                hdrTb.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
                hdrEl = hdrTb;
            }

            hdrEl.Visibility = col.Visible ? Visibility.Visible : Visibility.Collapsed;
            SetColumn(hdrEl, i);
            _headerGrid.Children.Add(hdrEl);
            _headerElements.Add(hdrEl);
        }

        SyncHorizontalScroll(_lastViewportW > 0 ? _lastViewportW : _viewport.ActualWidth);
        _viewport.InvalidateVisual();
    }

    public void SetColumnVisible(int columnIndex, bool visible)
    {
        if (columnIndex < 0 || columnIndex >= _columns.Count) return;
        var col = _columns[columnIndex];
        if (col.Visible == visible) return;
        col.Visible = visible;

        _headerGrid.ColumnDefinitions[columnIndex].Width = visible ? col.Width : new GridLength(0);
        _headerGrid.ColumnDefinitions[columnIndex].MinWidth = visible ? col.MinWidth : 0;
        _headerElements[columnIndex].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _textCache.Clear();
        SyncHorizontalScroll(_lastViewportW > 0 ? _lastViewportW : _viewport.ActualWidth);
        _viewport.InvalidateVisual();
    }

    public double HorizontalScrollMaximum => _hScrollBar.Visibility == Visibility.Visible ? _hScrollBar.Maximum : 0.0;

    private double ComputeRequiredContentWidth()
    {
        double total = 0.0;
        for (int i = 0; i < _columns.Count; i++)
        {
            var col = _columns[i];
            if (!col.Visible) continue;
            total += col.Width.IsAbsolute
                ? Math.Max(col.Width.Value, col.MinWidth)
                : Math.Max(col.MinWidth, 80.0);
        }
        return total;
    }

    private void SyncHorizontalScroll(double viewportWidth)
    {
        if (viewportWidth <= 0) return;
        double required = ComputeRequiredContentWidth();
        double targetW = Math.Max(viewportWidth, required);
        if (double.IsNaN(_headerGrid.Width) || Math.Abs(_headerGrid.Width - targetW) > 0.5)
            _headerGrid.Width = targetW;

        double maxH = Math.Max(0.0, targetW - viewportWidth);
        _hOffset = Math.Clamp(_hOffset, 0.0, maxH);
        _syncingScroll = true;
        try
        {
            _hScrollBar.ViewportSize = viewportWidth;
            _hScrollBar.LargeChange = Math.Max(40.0, viewportWidth * 0.6);
            _hScrollBar.Maximum = maxH;
            _hScrollBar.Value = _hOffset;
            _hScrollBar.Visibility = maxH > 1.0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _syncingScroll = false;
        }
        _headerScroll.ScrollToHorizontalOffset(_hOffset);
    }

    public void SetItems(IReadOnlyList<IFastTableRow> items, int selectedIndex = -1, bool resetScroll = true)
    {
        _items = items ?? Array.Empty<IFastTableRow>();
        _hoveredDataIndex = -1;

        if (_items.Count == 0)
        {
            _selectedIndex = -1;
            _topIndex = 0;
            _pendingEnsureSelectedVisible = false;
        }
        else
        {
            _selectedIndex = selectedIndex >= 0 && selectedIndex < _items.Count ? selectedIndex : -1;
            _topIndex = resetScroll ? 0 : Math.Clamp(_topIndex, 0, MaxTopIndex());
            if (_selectedIndex >= 0)
            {
                ClampTopToShow(_selectedIndex);
                _pendingEnsureSelectedVisible = _viewport.ActualHeight <= 0;
            }
            else
            {
                _pendingEnsureSelectedVisible = false;
            }
        }

        SyncScrollBar();
        _viewport.InvalidateVisual();
    }

    public void SelectIndex(int index, bool ensureVisible = true, bool raiseEvent = true)
    {
        int clamped = _items.Count == 0 ? -1 : Math.Clamp(index, -1, _items.Count - 1);
        bool changed = clamped != _selectedIndex;
        _selectedIndex = clamped;

        if (ensureVisible && _selectedIndex >= 0)
        {
            if (_viewport.ActualHeight <= 0)
                _pendingEnsureSelectedVisible = true;
            if (ClampTopToShow(_selectedIndex))
                SyncScrollBar();
        }

        _viewport.InvalidateVisual();
        if (changed && raiseEvent)
            SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private int MaxTopIndex() => Math.Max(0, _items.Count - _visibleRows);

    private bool ClampTopToShow(int dataIndex)
    {
        int prev = _topIndex;
        if (dataIndex < _topIndex)
            _topIndex = dataIndex;
        else if (dataIndex >= _topIndex + _visibleRows)
            _topIndex = dataIndex - _visibleRows + 1;
        _topIndex = Math.Clamp(_topIndex, 0, MaxTopIndex());
        return _topIndex != prev;
    }

    private void SyncScrollBar()
    {
        int maxTop = MaxTopIndex();
        _syncingScroll = true;
        try
        {
            _scrollBar.ViewportSize = _visibleRows;
            _scrollBar.LargeChange = _visibleRows;
            _scrollBar.Maximum = maxTop;
            _scrollBar.Value = _topIndex;
            _scrollBar.Visibility = maxTop > 0 ? Visibility.Visible : Visibility.Hidden;
        }
        finally
        {
            _syncingScroll = false;
        }
    }

    private void RenderViewport(DrawingContext dc, double width, double height)
    {
        if (width <= 0 || height <= 0) return;

        // Fill background so the entire viewport is hit-testable (including below short lists)
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

        double dpi = VisualTreeHelper.GetDpi(_viewport).PixelsPerDip;
        bool isDark = ThemeManager.IsDark;
        if (Math.Abs(dpi - _lastDpi) > 0.01 || isDark != _lastRenderedDark)
        {
            _lastDpi = dpi;
            _lastRenderedDark = isDark;
            _textCache.Clear();
        }

        if (_items.Count == 0)
        {
            var emptyFt = new FormattedText(
                EmptyText,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                NormalTypeface,
                12.0,
                TextMutedBrush,
                null,
                TextFormattingMode.Display,
                dpi);
            dc.DrawText(emptyFt, new Point(
                Math.Round((width - emptyFt.Width) * 0.5),
                Math.Round((height - emptyFt.Height) * 0.5)));
            return;
        }

        int colCount = _columns.Count;
        if (colCount == 0 || _headerGrid.ColumnDefinitions.Count < colCount) return;

        // Gather exact arranged header column positions shifted by horizontal scroll offset
        Span<double> colX = stackalloc double[colCount];
        Span<double> colW = stackalloc double[colCount];
        double accX = -_hOffset;
        for (int c = 0; c < colCount; c++)
        {
            double w = _columns[c].Visible ? _headerGrid.ColumnDefinitions[c].ActualWidth : 0;
            colX[c] = accX;
            colW[c] = w;
            accX += w;
        }

        int maxSlots = (int)Math.Ceiling(height / RowHeight) + 1;
        int endIdx = Math.Min(_items.Count, _topIndex + maxSlots);

        for (int dataIdx = _topIndex; dataIdx < endIdx; dataIdx++)
        {
            double y = (dataIdx - _topIndex) * RowHeight;
            Brush rowBg = dataIdx == _selectedIndex
                ? RowSelectedBrush
                : (dataIdx == _hoveredDataIndex
                    ? RowHoverBrush
                    : (dataIdx % 2 == 0 ? RowEvenBrush : RowOddBrush));

            dc.DrawRectangle(rowBg, null, new Rect(0, y, width, RowHeight));
            dc.DrawRectangle(RowGridLineBrush, null, new Rect(0, y + RowHeight - 1.0, width, 1.0));

            var item = _items[dataIdx];
            for (int c = 0; c < colCount; c++)
            {
                double w = colW[c];
                if (w <= 16.0 || colX[c] + w < 0 || colX[c] > width) continue;

                string text = item.GetCellText(c);
                if (string.IsNullOrEmpty(text)) continue;

                double maxTextW = w - 14.0;
                var ft = GetOrCreateFormattedText(text, c, maxTextW, dpi);
                double textY = Math.Round(y + (RowHeight - ft.Height) * 0.5);
                dc.DrawText(ft, new Point(colX[c] + 8.0, textY));
            }
        }
    }

    private FormattedText GetOrCreateFormattedText(string text, int colIndex, double maxTextWidth, double dpi)
    {
        int widthBucket = (int)Math.Round(maxTextWidth);
        var key = new TextCacheKey(text, colIndex, widthBucket);
        if (_textCache.TryGetValue(key, out var cached))
            return cached;

        if (_textCache.Count >= 1800)
            _textCache.Clear();

        var col = _columns[colIndex];
        Typeface tf = col.FontWeight == FontWeights.Bold
            ? BoldTypeface
            : (col.FontWeight == FontWeights.SemiBold ? SemiBoldTypeface : NormalTypeface);

        Brush fg = !string.IsNullOrEmpty(col.ForegroundResourceKey)
            ? UiHelpers.ResolveBrush(this, col.ForegroundResourceKey, TextPrimaryBrush)
            : (col.Foreground ?? TextPrimaryBrush);

        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            tf,
            12.0,
            fg,
            null,
            TextFormattingMode.Display,
            dpi)
        {
            MaxTextWidth = Math.Max(4.0, widthBucket),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };

        _textCache[key] = ft;
        return ft;
    }

    private int HitTestRow(Point pos)
    {
        if (pos.Y < 0 || _items.Count == 0) return -1;
        int idx = _topIndex + (int)(pos.Y / RowHeight);
        return idx >= 0 && idx < _items.Count ? idx : -1;
    }

    private void Viewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width > 0)
        {
            _lastViewportW = e.NewSize.Width;
            SyncHorizontalScroll(e.NewSize.Width);
        }
        if (e.NewSize.Height > 0)
        {
            int newVisible = Math.Max(1, (int)Math.Floor(e.NewSize.Height / RowHeight));
            bool changed = newVisible != _visibleRows;
            if (changed)
            {
                _visibleRows = newVisible;
                _topIndex = Math.Clamp(_topIndex, 0, MaxTopIndex());
            }
            if (_pendingEnsureSelectedVisible && _selectedIndex >= 0)
            {
                _pendingEnsureSelectedVisible = false;
                changed |= ClampTopToShow(_selectedIndex);
            }
            if (changed) SyncScrollBar();
        }
        _viewport.InvalidateVisual();
    }

    private void HeaderScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_syncingScroll) return;
        double next = Math.Clamp(_headerScroll.HorizontalOffset, 0.0, Math.Max(0.0, _hScrollBar.Maximum));
        if (Math.Abs(next - _hOffset) < 0.25) return;
        _hOffset = next;
        _syncingScroll = true;
        try { _hScrollBar.Value = _hOffset; }
        finally { _syncingScroll = false; }
        _viewport.InvalidateVisual();
    }

    private void HScrollBar_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingScroll) return;
        double next = Math.Clamp(e.NewValue, 0.0, Math.Max(0.0, _hScrollBar.Maximum));
        if (Math.Abs(next - _hOffset) < 0.25) return;
        _hOffset = next;
        _headerScroll.ScrollToHorizontalOffset(_hOffset);
        _viewport.InvalidateVisual();
    }

    private void ScrollBar_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingScroll) return;
        int newTop = Math.Clamp((int)Math.Round(e.NewValue), 0, MaxTopIndex());
        if (newTop == _topIndex) return;
        _topIndex = newTop;
        _viewport.InvalidateVisual();
    }

    private void OnTableMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && _hScrollBar.Visibility == Visibility.Visible)
        {
            double next = Math.Clamp(_hOffset - e.Delta * 0.6, 0.0, _hScrollBar.Maximum);
            if (Math.Abs(next - _hOffset) > 0.25)
            {
                _hOffset = next;
                _syncingScroll = true;
                _hScrollBar.Value = _hOffset;
                _syncingScroll = false;
                _headerScroll.ScrollToHorizontalOffset(_hOffset);
                _viewport.InvalidateVisual();
            }
            e.Handled = true;
            return;
        }

        int maxTop = MaxTopIndex();
        if (maxTop <= 0) return;
        int step = e.Delta > 0 ? -3 : 3;
        int newTop = Math.Clamp(_topIndex + step, 0, maxTop);
        if (newTop != _topIndex)
        {
            _topIndex = newTop;
            SyncScrollBar();
            _viewport.InvalidateVisual();
        }
        e.Handled = true;
    }

    private void OnTableKeyDown(object sender, KeyEventArgs e)
    {
        if (_items.Count == 0) return;
        int next = _selectedIndex;
        switch (e.Key)
        {
            case Key.Up:
                next = _selectedIndex <= 0 ? 0 : _selectedIndex - 1;
                break;
            case Key.Down:
                next = _selectedIndex < 0 ? 0 : Math.Min(_items.Count - 1, _selectedIndex + 1);
                break;
            case Key.PageUp:
                next = Math.Max(0, (_selectedIndex < 0 ? 0 : _selectedIndex) - _visibleRows);
                break;
            case Key.PageDown:
                next = Math.Min(_items.Count - 1, (_selectedIndex < 0 ? 0 : _selectedIndex) + _visibleRows);
                break;
            case Key.Home:
                next = 0;
                break;
            case Key.End:
                next = _items.Count - 1;
                break;
            default:
                return;
        }
        SelectIndex(next, ensureVisible: true, raiseEvent: true);
        e.Handled = true;
    }

    private void Viewport_MouseMove(object sender, MouseEventArgs e)
    {
        int idx = HitTestRow(e.GetPosition(_viewport));
        if (idx != _hoveredDataIndex)
        {
            _hoveredDataIndex = idx;
            _viewport.InvalidateVisual();
        }
    }

    private void Viewport_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_hoveredDataIndex != -1)
        {
            _hoveredDataIndex = -1;
            _viewport.InvalidateVisual();
        }
    }

    private void Viewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        int idx = HitTestRow(e.GetPosition(_viewport));
        if (idx < 0) return;
        Focus();
        SelectIndex(idx, ensureVisible: false, raiseEvent: true);
        if (e.ClickCount == 2)
        {
            RowDoubleClicked?.Invoke(this, _items[idx]);
            e.Handled = true;
        }
    }

    private void Viewport_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        int idx = HitTestRow(e.GetPosition(_viewport));
        if (idx < 0) return;
        Focus();
        SelectIndex(idx, ensureVisible: false, raiseEvent: true);
    }

    private void Viewport_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // Suppress context menu if right-clicked on empty area below last row
        int idx = HitTestRow(Mouse.GetPosition(_viewport));
        if (idx < 0)
            e.Handled = true;
    }
}
