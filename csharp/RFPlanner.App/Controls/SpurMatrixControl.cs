using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Controls;

/// <summary>Live linkage metadata connecting an (m, n) spur table cell to the active left-hand spectrum/trajectory chart.</summary>
public sealed record SpurCellLinkInfo(
    bool InIfBand,
    bool VisibleInSpectrum,
    bool VisibleOnChart,
    bool VisibleOnActiveChart,
    double NearestFreqMhz,
    string NearestFormula,
    double OperatingDbc,
    string? SpectrumFormula,
    string? ChartFormula);

/// <summary>
/// Reusable zero-lag, zero-jitter interactive Mixer m×n datasheet spur suppression matrix.
/// Pre-allocates a 10×10 pool (0..9 RF × 0..9 LO) of lightweight Border+TextBlock cells ONCE and
/// reuses ONE floating inline TextBox overlay on click, supporting 5×5, 7×7, and 9×9 orders
/// with full Tab/Shift+Tab/Enter/Esc keyboard navigation and dynamic Light/Dark theme support.
/// </summary>
public sealed class SpurMatrixControl : Grid
{
    public const int MaxSupportedOrder = 9;

    private bool _poolInitialized;
    private bool _themeDirty;
    private bool _lastThemeDark;
    private readonly RowDefinition[] _rowDefs = new RowDefinition[MaxSupportedOrder + 2];
    private readonly ColumnDefinition[] _colDefs = new ColumnDefinition[MaxSupportedOrder + 2];
    private readonly Border[] _colHeaders = new Border[MaxSupportedOrder + 1];
    private readonly Border[] _rowHeaders = new Border[MaxSupportedOrder + 1];
    private readonly Border _cornerHeader = new();
    private readonly Border[,] _cellBorders = new Border[MaxSupportedOrder + 1, MaxSupportedOrder + 1];
    private readonly TextBlock[,] _cellTexts = new TextBlock[MaxSupportedOrder + 1, MaxSupportedOrder + 1];
    private readonly Ellipse[,] _cellDots = new Ellipse[MaxSupportedOrder + 1, MaxSupportedOrder + 1];
    private readonly Polygon[,] _cellCustomMarks = new Polygon[MaxSupportedOrder + 1, MaxSupportedOrder + 1];
    private TextBox? _inlineEditor;

    private (int M, int N)? _editingCell;
    private bool _committing;
    private int _activeMaxOrder = 7;
    private double _rfPinDbm = -30.0;
    private double _loDriveDbm = 13.0;
    private double? _conversionGainDb;
    private bool _editBaseline = true;
    private bool _isUpConvert;
    private double _thresholdDbc = -65.0;
    private (int M, int N)? _highlightedCell;
    private IReadOnlyDictionary<(int M, int N), SpurCellLinkInfo>? _cellLinks;
    private FreqDisplayUnit _freqUnit = FreqDisplayUnit.Mhz;
    private MixerSpurTable? _table;
    private string _lastRenderSig = "";

    public double CellRowHeight { get; set; } = 26.0;
    public double HeaderRowHeight { get; set; } = 25.0;

    /// <summary>Raised when a valid datasheet dBc suppression value is committed for cell (m, n).</summary>
    public event Action<int, int, double>? CellCommitted;

    /// <summary>Raised when user clicks or edits cell (m, n) so the host can highlight or locate it on the left chart.</summary>
    public event Action<int, int>? CellSelected;

    /// <summary>Raised when user clicks a cell while viewing live operating values, asking host to switch to baseline editing.</summary>
    public event Action? RequestBaselineEditMode;

    public SpurMatrixControl()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Top;
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
            if (_poolInitialized && _lastThemeDark != ThemeManager.IsDark)
                RefreshTheme();
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _themeDirty)
            {
                _themeDirty = false;
                RefreshTheme();
            }
        };
    }

    private void OnThemeChanged(AppThemeMode _)
    {
        if (IsVisible) RefreshTheme();
        else _themeDirty = true;
    }

    private void EnsurePoolInitialized()
    {
        if (_poolInitialized) return;
        _poolInitialized = true;

        Children.Clear();
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();

        for (int r = 0; r <= MaxSupportedOrder + 1; r++)
        {
            var rd = new RowDefinition { Height = new GridLength(r == 0 ? HeaderRowHeight : CellRowHeight) };
            _rowDefs[r] = rd;
            RowDefinitions.Add(rd);
        }

        _colDefs[0] = new ColumnDefinition { Width = new GridLength(38) };
        ColumnDefinitions.Add(_colDefs[0]);
        for (int c = 1; c <= MaxSupportedOrder + 1; c++)
        {
            var cd = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
            _colDefs[c] = cd;
            ColumnDefinitions.Add(cd);
        }

        Border MakeHeader(int row, int col, string text, Border? existing = null)
        {
            var b = existing ?? new Border();
            b.BorderThickness = new Thickness(0.5);
            b.SetResourceReference(Border.BackgroundProperty, "GlassSubtleBrush");
            b.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
            var tb = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            b.Child = tb;
            Grid.SetRow(b, row);
            Grid.SetColumn(b, col);
            Children.Add(b);
            return b;
        }

        MakeHeader(0, 0, "RF\\LO", _cornerHeader);
        for (int n = 0; n <= MaxSupportedOrder; n++)
            _colHeaders[n] = MakeHeader(0, n + 1, $"{n}LO");
        for (int m = 0; m <= MaxSupportedOrder; m++)
            _rowHeaders[m] = MakeHeader(m + 1, 0, $"{m}RF");

        for (int m = 0; m <= MaxSupportedOrder; m++)
        {
            for (int n = 0; n <= MaxSupportedOrder; n++)
            {
                int mCopy = m, nCopy = n;
                var tb = new TextBlock
                {
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);

                var dot = new Ellipse
                {
                    Width = 5,
                    Height = 5,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 2, 2, 0),
                    IsHitTestVisible = false,
                    Visibility = Visibility.Collapsed
                };

                var customMark = new Polygon
                {
                    Points = new PointCollection { new Point(0, 0), new Point(6, 0), new Point(0, 6) },
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    IsHitTestVisible = false,
                    Visibility = Visibility.Collapsed
                };

                var cellInner = new Grid();
                cellInner.Children.Add(tb);
                cellInner.Children.Add(dot);
                cellInner.Children.Add(customMark);

                var cell = new Border
                {
                    BorderThickness = new Thickness(0.5),
                    Child = cellInner
                };
                cell.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");

                if (m == 0 && n == 0)
                {
                    cell.SetResourceReference(Border.BackgroundProperty, "GlassSubtleBrush");
                    tb.Text = "DC";
                    tb.FontSize = 11;
                    tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                }
                else if (m == 1 && n == 1)
                {
                    cell.SetResourceReference(Border.BackgroundProperty, "GlassSubtleBrush");
                    cell.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
                    cell.BorderThickness = new Thickness(0.5);
                    cell.ToolTip = Loc.Get("SpurMatrix.MainSignalTip");
                    tb.Text = "0.0";
                    tb.FontWeight = FontWeights.Bold;
                    tb.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
                }
                else
                {
                    cell.Cursor = Cursors.Hand;
                    cell.MouseLeftButtonDown += (_, ev) =>
                    {
                        ev.Handled = true;
                        BeginInlineEdit(mCopy, nCopy);
                    };
                }

                Grid.SetRow(cell, m + 1);
                Grid.SetColumn(cell, n + 1);
                Children.Add(cell);
                _cellBorders[m, n] = cell;
                _cellTexts[m, n] = tb;
                _cellDots[m, n] = dot;
                _cellCustomMarks[m, n] = customMark;
            }
        }

        _inlineEditor = new TextBox
        {
            Visibility = Visibility.Collapsed,
            Height = Math.Max(CellRowHeight - 2, 22),
            Margin = new Thickness(0.5),
            Padding = new Thickness(1, 0, 1, 0),
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(1.4),
            IsUndoEnabled = false
        };
        _inlineEditor.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
        _inlineEditor.SetResourceReference(Control.BackgroundProperty, "GlassCardBrush");
        _inlineEditor.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        Panel.SetZIndex(_inlineEditor, 20);
        _inlineEditor.PreviewKeyDown += InlineEditor_PreviewKeyDown;
        _inlineEditor.LostKeyboardFocus += (_, _) => CommitInlineEdit(closeEditor: true);
        MouseLeftButtonDown += (_, _) => CommitInlineEdit(closeEditor: true);
        Children.Add(_inlineEditor);
    }

    public void Bind(
        MixerSpurTable table,
        int maxOrder,
        double rfPinDbm,
        double loDriveDbm,
        bool editBaseline,
        bool forceRefresh = false,
        double thresholdDbc = -65.0,
        (int M, int N)? highlightedCell = null,
        IReadOnlyDictionary<(int M, int N), SpurCellLinkInfo>? cellLinks = null,
        string? linkContextSig = null,
        FreqDisplayUnit freqUnit = FreqDisplayUnit.Mhz,
        bool isUpConvert = false,
        double? conversionGainDb = null)
    {
        EnsurePoolInitialized();

        int clampedOrder = Math.Clamp(maxOrder, 3, MaxSupportedOrder);
        if (_editingCell is { } ed && (!ReferenceEquals(_table, table) || ed.M > clampedOrder || ed.N > clampedOrder))
            CancelEdit();

        _table = table;
        _activeMaxOrder = clampedOrder;
        _rfPinDbm = rfPinDbm;
        _loDriveDbm = loDriveDbm;
        _conversionGainDb = conversionGainDb;
        _editBaseline = editBaseline;
        _isUpConvert = isUpConvert;
        _thresholdDbc = thresholdDbc;
        _cellLinks = cellLinks;
        _freqUnit = freqUnit;
        _highlightedCell = highlightedCell.HasValue
            ? (Math.Abs(highlightedCell.Value.M), Math.Abs(highlightedCell.Value.N))
            : null;

        string hiSig = _highlightedCell.HasValue ? $"{_highlightedCell.Value.M},{_highlightedCell.Value.N}" : "";
        bool isDark = ThemeManager.IsDark;
        string cgSig = conversionGainDb.HasValue ? conversionGainDb.Value.ToString("F2") : "";
        string sig = $"{AppLanguage.CurrentTag}|{(isDark ? "D" : "L")}|{(isUpConvert ? "U" : "D")}|{_activeMaxOrder}|{editBaseline}|{rfPinDbm:F1}|{loDriveDbm:F1}|{cgSig}|{thresholdDbc:F1}|{hiSig}|{(int)_freqUnit}|{linkContextSig ?? ""}|{table.ComputeSignature()}";
        if (!forceRefresh && _lastRenderSig == sig) return;
        _lastRenderSig = sig;
        _lastThemeDark = isDark;

        UpdateCellsInPlace();
    }

    public void SetHighlightedCell((int M, int N)? cell)
    {
        (int M, int N)? norm = cell.HasValue ? (Math.Abs(cell.Value.M), Math.Abs(cell.Value.N)) : null;
        if (_highlightedCell == norm) return;
        _highlightedCell = norm;
        _lastRenderSig = "";
        if (_poolInitialized && _table != null)
            UpdateCellsInPlace();
    }

    public void RefreshTheme()
    {
        if (!_poolInitialized || _table == null) return;
        _lastRenderSig = "";
        UpdateCellsInPlace();
    }

    public void CancelEdit()
    {
        _editingCell = null;
        if (_inlineEditor != null)
            _inlineEditor.Visibility = Visibility.Collapsed;
    }

    public void CommitPendingEdit() => CommitInlineEdit(closeEditor: true);

    private void UpdateCellsInPlace()
    {
        if (_table == null) return;

        var hairline = UiHelpers.ResolveBrush(this, "HairlineBrush", Brushes.LightGray);
        var accent = UiHelpers.ResolveBrush(this, "AccentBrush", Brushes.DeepSkyBlue);
        var dangerBrush = UiHelpers.ResolveBrush(this, "DangerBrush", Brushes.Crimson);
        var warningBrush = UiHelpers.ResolveBrush(this, "WarningBrush", Brushes.DarkOrange);
        var successBrush = UiHelpers.ResolveBrush(this, "SuccessBrush", Brushes.SeaGreen);
        var dangerText = UiHelpers.ResolveBrush(this, "DangerTextBrush", Brushes.Crimson);
        var dangerSoft = UiHelpers.ResolveBrush(this, "DangerSoftBrush", Brushes.MistyRose);
        var warningText = UiHelpers.ResolveBrush(this, "WarningTextBrush", Brushes.DarkOrange);
        var warningSoft = UiHelpers.ResolveBrush(this, "WarningSoftBrush", Brushes.Cornsilk);
        var successText = UiHelpers.ResolveBrush(this, "SuccessTextBrush", Brushes.SeaGreen);
        var successSoft = UiHelpers.ResolveBrush(this, "SuccessSoftBrush", Brushes.Honeydew);
        _lastThemeDark = ThemeManager.IsDark;

        bool compact = _activeMaxOrder >= 8;
        double fontSize = compact ? 11.0 : 12.0;
        double headerFont = 11.0;
        double rowH = compact ? Math.Max(CellRowHeight - 2, 23) : CellRowHeight;
        _colDefs[0].Width = new GridLength(compact ? 38 : 44);

        if (_cornerHeader.Child is TextBlock cornerTb)
            cornerTb.Text = _isUpConvert ? "IF\\LO" : "RF\\LO";
        string inRowSym = _isUpConvert ? "IF" : "RF";
        for (int i = 0; i <= MaxSupportedOrder; i++)
        {
            bool vis = i <= _activeMaxOrder;
            _rowDefs[i + 1].Height = vis ? new GridLength(rowH) : new GridLength(0);
            _colDefs[i + 1].Width = vis ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            _colDefs[i + 1].MinWidth = vis ? (compact ? 46.0 : 48.0) : 0.0;
            _rowHeaders[i].Visibility = vis ? Visibility.Visible : Visibility.Collapsed;
            _colHeaders[i].Visibility = vis ? Visibility.Visible : Visibility.Collapsed;
            if (_rowHeaders[i].Child is TextBlock rtb)
            {
                rtb.FontSize = headerFont;
                rtb.Text = $"{i}{inRowSym}";
            }
            if (_colHeaders[i].Child is TextBlock ctb) ctb.FontSize = headerFont;
        }

        if (_inlineEditor != null)
        {
            _inlineEditor.FontSize = fontSize;
            _inlineEditor.Height = Math.Max(rowH - 2, 20);
        }

        for (int m = 0; m <= MaxSupportedOrder; m++)
        {
            for (int n = 0; n <= MaxSupportedOrder; n++)
            {
                var cell = _cellBorders[m, n];
                bool vis = m <= _activeMaxOrder && n <= _activeMaxOrder;
                var targetVis = vis ? Visibility.Visible : Visibility.Collapsed;
                if (cell.Visibility != targetVis) cell.Visibility = targetVis;
                if (!vis) continue;

                var tb = _cellTexts[m, n];
                var dot = _cellDots[m, n];
                var customMark = _cellCustomMarks[m, n];
                tb.FontSize = (m == 0 && n == 0) ? 11.0 : fontSize;
                if ((m == 0 && n == 0) || (m == 1 && n == 1))
                {
                    if (m == 1 && n == 1) cell.ToolTip = Loc.Get("SpurMatrix.MainSignalTip");
                    dot.Visibility = Visibility.Collapsed;
                    customMark.Visibility = Visibility.Collapsed;
                    continue;
                }

                double baseDbc = _table.GetBaseDbc(m, n);
                double opDbc = _table.EvaluateOperatingDbc(m, n, _rfPinDbm, _loDriveDbm, _conversionGainDb);
                bool isCustomCell = _table.CustomOverrides.ContainsKey(MixerSpurTable.CellKey(m, n));
                bool isHighlighted = _highlightedCell.HasValue && _highlightedCell.Value.M == m && _highlightedCell.Value.N == n;
                double critThr = _thresholdDbc;
                double warnThr = _thresholdDbc - 10.0;

                // Subtle top-left corner dog-ear marks custom-edited cells without creating fake blue selection boxes
                customMark.Fill = accent;
                customMark.Visibility = isCustomCell ? Visibility.Visible : Visibility.Collapsed;

                SpurCellLinkInfo? link = null;
                _cellLinks?.TryGetValue((m, n), out link);
                bool inIfBand = link?.InIfBand == true;
                bool visOnActive = link?.VisibleOnActiveChart == true;

                if (inIfBand)
                {
                    bool opFailDot = !SpurEngine.IsSpurPassing(opDbc, critThr);
                    dot.Fill = opFailDot ? dangerBrush : opDbc >= warnThr ? warningBrush : successBrush;
                    dot.Visibility = Visibility.Visible;
                }
                else if (visOnActive)
                {
                    dot.Fill = accent;
                    dot.Visibility = Visibility.Visible;
                }
                else
                {
                    dot.Visibility = Visibility.Collapsed;
                }

                string nearFreqTxt = link == null ? ""
                    : (_freqUnit == FreqDisplayUnit.Ghz
                        ? $"{link.NearestFreqMhz * 0.001:0.###} GHz"
                        : $"{link.NearestFreqMhz:0.#} MHz");
                string locDesc = inIfBand ? Loc.Get(_isUpConvert ? "SpurMatrix.LocInBandRf" : "SpurMatrix.LocInBand")
                    : visOnActive ? Loc.Get("SpurMatrix.LocVisibleOob")
                    : Loc.Get("SpurMatrix.LocHidden");
                string freqLine = link != null
                    ? Loc.Format("SpurMatrix.NearestFreq", link.NearestFormula, nearFreqTxt, locDesc)
                    : "";
                string customNote = isCustomCell ? Loc.Get("SpurMatrix.CustomNote") : "";

                if (_editBaseline)
                {
                    bool baseFail = !SpurEngine.IsSpurPassing(baseDbc, critThr);
                    bool baseWarn = !baseFail && baseDbc >= warnThr;
                    tb.Text = baseDbc.ToString("0.#", CultureInfo.InvariantCulture);
                    tb.Foreground = baseFail ? dangerText : baseWarn ? warningText : successText;
                    tb.FontWeight = baseFail || inIfBand || visOnActive || isHighlighted ? FontWeights.Bold : FontWeights.Normal;
                    cell.Background = baseFail ? dangerSoft : baseWarn ? warningSoft : successSoft;
                    cell.BorderBrush = isHighlighted ? accent : hairline;
                    cell.BorderThickness = new Thickness(isHighlighted ? 1.8 : 0.5);
                    Panel.SetZIndex(cell, isHighlighted ? 5 : 0);
                    cell.ToolTip = Loc.Format(_isUpConvert ? "SpurMatrix.BaseTipTx" : "SpurMatrix.BaseTip", m, n,
                        baseDbc.ToString("F1", CultureInfo.InvariantCulture), customNote,
                        opDbc.ToString("F1", CultureInfo.InvariantCulture),
                        critThr.ToString("F0", CultureInfo.InvariantCulture), freqLine);
                }
                else
                {
                    bool opFail = !SpurEngine.IsSpurPassing(opDbc, critThr);
                    bool opWarn = !opFail && opDbc >= warnThr;
                    double delta = opDbc - baseDbc;
                    tb.Text = $"{opDbc:F0}";
                    tb.Foreground = opFail ? dangerText : opWarn ? warningText : successText;
                    tb.FontWeight = opFail || inIfBand || visOnActive || isHighlighted ? FontWeights.Bold : FontWeights.Normal;
                    cell.Background = opFail ? dangerSoft : opWarn ? warningSoft : successSoft;
                    cell.BorderBrush = isHighlighted ? accent : hairline;
                    cell.BorderThickness = new Thickness(isHighlighted ? 1.8 : 0.5);
                    Panel.SetZIndex(cell, isHighlighted ? 5 : 0);
                    cell.ToolTip = Loc.Format(_isUpConvert ? "SpurMatrix.OpTipTx" : "SpurMatrix.OpTip", m, n, customNote,
                        baseDbc.ToString("F1", CultureInfo.InvariantCulture),
                        delta.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture),
                        opDbc.ToString("F1", CultureInfo.InvariantCulture),
                        critThr.ToString("F0", CultureInfo.InvariantCulture),
                        (critThr - opDbc).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture), freqLine);
                }
            }
        }
    }

    internal void EditAndCommitCell(int m, int n, string text)
    {
        BeginInlineEdit(m, n);
        if (_inlineEditor != null)
        {
            _inlineEditor.Text = text;
            CommitInlineEdit(closeEditor: true);
        }
    }

    private void BeginInlineEdit(int m, int n)
    {
        if (_inlineEditor == null || _table == null) return;
        if ((m == 0 && n == 0) || (m == 1 && n == 1)) return;

        if (_editingCell.HasValue && _editingCell.Value != (m, n))
            CommitInlineEdit(closeEditor: false);

        if (!_editBaseline)
        {
            _editBaseline = true;
            RequestBaselineEditMode?.Invoke();
            _lastRenderSig = "";
            UpdateCellsInPlace();
        }

        _editingCell = (m, n);
        SetHighlightedCell((m, n));
        CellSelected?.Invoke(m, n);
        Grid.SetRow(_inlineEditor, m + 1);
        Grid.SetColumn(_inlineEditor, n + 1);
        _inlineEditor.Text = _table.GetBaseDbc(m, n).ToString("0.#", CultureInfo.InvariantCulture);
        _inlineEditor.Visibility = Visibility.Visible;
        _inlineEditor.Focus();
        _inlineEditor.SelectAll();
    }

    private void CommitInlineEdit(bool closeEditor)
    {
        if (_committing || _inlineEditor == null || !_editingCell.HasValue || _table == null)
        {
            if (closeEditor && _inlineEditor != null)
                _inlineEditor.Visibility = Visibility.Collapsed;
            return;
        }

        _committing = true;
        var (m, n) = _editingCell.Value;
        string raw = (_inlineEditor.Text ?? "").Trim();
        if (closeEditor)
        {
            _editingCell = null;
            _inlineEditor.Visibility = Visibility.Collapsed;
        }

        try
        {
            if (UiHelpers.TryParseDouble(raw, out double v))
            {
                double signed = (m > 0 && v > 0.0) ? -v : v;
                double normalized = Math.Round(Math.Clamp(signed, -150.0, m == 0 ? 80.0 : 0.0), 1);
                if (Math.Abs(normalized - _table.GetBaseDbc(m, n)) > 1e-4)
                    CellCommitted?.Invoke(m, n, normalized);
            }
        }
        finally
        {
            _committing = false;
        }
    }

    private (int M, int N)? NextEditableCell(int m, int n, int delta)
    {
        int dim = _activeMaxOrder + 1;
        int idx = m * dim + n;
        int total = dim * dim;
        for (int step = 0; step < total; step++)
        {
            idx = (idx + delta + total) % total;
            int nm = idx / dim;
            int nn = idx % dim;
            if ((nm == 0 && nn == 0) || (nm == 1 && nn == 1)) continue;
            return (nm, nn);
        }
        return null;
    }

    private void InlineEditor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_editingCell.HasValue) return;
        var (m, n) = _editingCell.Value;
        if (e.Key == Key.Enter)
        {
            CommitInlineEdit(closeEditor: true);
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelEdit();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Tab)
        {
            int dir = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1;
            CommitInlineEdit(closeEditor: true);
            var next = NextEditableCell(m, n, dir);
            if (next.HasValue)
                BeginInlineEdit(next.Value.M, next.Value.N);
            e.Handled = true;
        }
    }
}
