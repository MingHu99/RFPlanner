using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

/// <summary>
/// High-DPI interactive vector chart control with mouse-hover crosshair &amp; glass tooltip.
/// Supports multi-series line/area plots, grouped/horizontal bar charts, histograms, and AWR Spur Charts.
/// </summary>
public sealed partial class RfChartCanvas : FrameworkElement
{
    private enum Mode { None, Line, GroupedBars, HorizontalBars, Histogram, Spur, SpurSpectrum, WhatIf, Smith, LogPhaseNoise }

    private Mode _mode = Mode.None;
    private string _title = "";
    private string _yUnit = "";
    private string _rightYUnit = "";
    private string _xAxisTitle = "";
    private List<string> _xLabels = new();
    private List<string>? _xTooltipLabels;
    private List<ChartSeries> _series = new();
    private List<ChartReferenceLine> _refLines = new();
    private List<ChartPointAnnotation> _pointAnnotations = new();
    private List<ChartStageAxisItem> _stageAxisItems = new();
    private List<BarCategoryItem> _bars = new();
    private string _barALabel = "";
    private string _barBLabel = "";
    private Color _barAColor = Color.FromRgb(0x02, 0x84, 0xC7);
    private Color _barBColor = Color.FromRgb(0xD9, 0x77, 0x06);
    private HistogramData? _hist;
    private SpurAnalysisResult? _spur;
    private string? _selectedSpurFormula;
    private WhatIfScanResult? _whatIf;
    private double _whatIfActiveIfMhz;
    private double? _whatIfCandidateIfMhz;
    private double _spurSpecThresholdDbc = -65.0;
    private bool _useGhz;
    private bool _showPointValues;
    private bool _forceLightExport;
    private double? _exportDpiOverride;
    private bool UseDarkPalette => !_forceLightExport && ThemeManager.IsDark;

    public static event Action<string>? GlobalToastRequested;
    public event Action<double>? WhatIfClickedIfMhz;
    public event Action<int, int, string>? SpurClicked;
    public event Action<double, double>? SpectrumRangeChanged;
    public event Action<double, double, double, double>? SpurChartRangeChanged;
    public event Action<double, double>? WhatIfRangeChanged;
    public event Action? FrequencyZoomResetRequested;

    private Point? _hoverPt;
    private bool _panPressed;
    private bool _isPanning;
    private Point _panStartPt;
    private double _panStartXLo, _panStartXHi, _panStartYLo, _panStartYHi;
    private MenuItem? _miResetZoom;
    private Separator? _miResetZoomSep;
    private double? _pendingWhatIfClickMhz;
    private readonly System.Windows.Threading.DispatcherTimer _whatIfClickTimer = new() { Interval = TimeSpan.FromMilliseconds(210) };

    private static readonly Typeface UiFont = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface UiBold = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface MonoFont = new(new FontFamily("Cascadia Mono, Consolas, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    // Frozen brush/pen caches eliminate per-frame allocations during mouse-hover redraws
    private static readonly Dictionary<Color, SolidColorBrush> BrushCache = new();
    private static readonly Dictionary<(Color Color, int WidthHundredths, int DashKind, bool Round), Pen> PenCache = new();
    private static readonly Dictionary<Color, LinearGradientBrush> AreaGradientCache = new();

    private static readonly DashStyle DashSeriesStyle = CreateFrozenDash(6.0, 3.6);
    private static readonly DashStyle DashLegendStyle = CreateFrozenDash(4.2, 2.4);
    private static readonly DashStyle DashMarkerStyle = CreateFrozenDash(3.5, 3.0);
    private static readonly DashStyle DashDotSeriesStyle = CreateFrozenDash(6.5, 2.8, 1.3, 2.8);
    private static readonly DashStyle DashDotLegendStyle = CreateFrozenDash(4.5, 2.0, 1.1, 2.0);
    private static readonly DashStyle DotSeriesStyle = CreateFrozenDash(1.4, 3.0);
    private static readonly DashStyle DotLegendStyle = CreateFrozenDash(1.2, 2.2);

    // Light Print Palette vs Linear Dark Precision Palette (RenderToBitmap forces Light Print Palette!)
    private static readonly Color LightInkPrimaryColor = Color.FromRgb(0x00, 0x00, 0x00);
    private static readonly Color LightInkMutedColor = Color.FromRgb(0x33, 0x41, 0x55);
    private static readonly Color DarkInkPrimaryColor = Color.FromRgb(0xF1, 0xF5, 0xF9);
    private static readonly Color DarkInkMutedColor = Color.FromRgb(0x94, 0xA3, 0xB8);

    private static readonly SolidColorBrush LightInkPrimaryBrush = GetBrush(LightInkPrimaryColor);
    private static readonly SolidColorBrush LightInkMutedBrush = GetBrush(LightInkMutedColor);
    private static readonly SolidColorBrush DarkInkPrimaryBrush = GetBrush(DarkInkPrimaryColor);
    private static readonly SolidColorBrush DarkInkMutedBrush = GetBrush(DarkInkMutedColor);

    private static readonly SolidColorBrush LightSurfaceFillBrush = Brushes.White;
    private static readonly SolidColorBrush DarkSurfaceFillBrush = GetBrush(Color.FromRgb(0x15, 0x1B, 0x26));
    private static readonly SolidColorBrush LightHoverTintBrush = GetBrush(Color.FromArgb(26, 0x02, 0x84, 0xC7));
    private static readonly SolidColorBrush DarkHoverTintBrush = GetBrush(Color.FromArgb(38, 0x38, 0xBD, 0xF8));
    private static readonly SolidColorBrush LightTrackBrush = GetBrush(Color.FromRgb(0xEC, 0xF2, 0xF8));
    private static readonly SolidColorBrush DarkTrackBrush = GetBrush(Color.FromRgb(0x1E, 0x29, 0x3B));
    private static readonly SolidColorBrush HistBarBrush = GetBrush(Color.FromArgb(200, 0x02, 0x84, 0xC7));
    private static readonly SolidColorBrush LightHistBarHoverBrush = GetBrush(Color.FromRgb(0x03, 0x69, 0xA1));
    private static readonly SolidColorBrush DarkHistBarHoverBrush = GetBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
    private SolidColorBrush HistBarHoverBrush => UseDarkPalette ? DarkHistBarHoverBrush : LightHistBarHoverBrush;
    private static readonly SolidColorBrush LightMarkerPillBgBrush = GetBrush(Color.FromArgb(232, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush DarkMarkerPillBgBrush = GetBrush(Color.FromArgb(232, 0x18, 0x20, 0x2E));
    private static readonly SolidColorBrush LightTooltipBgBrush = GetBrush(Color.FromArgb(244, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush DarkTooltipBgBrush = GetBrush(Color.FromArgb(246, 0x18, 0x20, 0x2E));
    private static readonly SolidColorBrush LightIfPassbandFillBrush = GetBrush(Color.FromArgb(46, 0x02, 0x84, 0xC7));
    private static readonly SolidColorBrush DarkIfPassbandFillBrush = GetBrush(Color.FromArgb(52, 0x38, 0xBD, 0xF8));
    private static readonly SolidColorBrush LightMainPillBgBrush = GetBrush(Color.FromArgb(238, 0xE0, 0xF2, 0xFE));
    private static readonly SolidColorBrush DarkMainPillBgBrush = GetBrush(Color.FromArgb(238, 0x0E, 0x2C, 0x47));
    private static readonly SolidColorBrush LightMainPillFgBrush = GetBrush(Color.FromRgb(0x03, 0x69, 0xA1));
    private static readonly SolidColorBrush DarkMainPillFgBrush = GetBrush(Color.FromRgb(0x7D, 0xD3, 0xFC));

    private static readonly Pen LightGridPen = GetPen(Color.FromRgb(0xE2, 0xE8, 0xF0), 1.0);
    private static readonly Pen DarkGridPen = GetPen(Color.FromRgb(0x23, 0x2D, 0x3F), 1.0);
    private static readonly Pen LightAxisPen = GetPen(Color.FromRgb(0xCB, 0xD5, 0xE1), 1.1);
    private static readonly Pen DarkAxisPen = GetPen(Color.FromRgb(0x33, 0x41, 0x55), 1.1);
    private static readonly Pen LightTooltipBorderPen = GetPen(Color.FromRgb(0xCB, 0xD5, 0xE1), 1.0);
    private static readonly Pen DarkTooltipBorderPen = GetPen(Color.FromRgb(0x33, 0x41, 0x55), 1.0);
    private static readonly Pen LightDotRingPen = GetPen(Colors.White, 2.0);
    private static readonly Pen DarkDotRingPen = GetPen(Color.FromRgb(0x15, 0x1B, 0x26), 2.0);
    private static readonly Pen CrosshairPen = GetPen(Color.FromArgb(150, 0x38, 0xBD, 0xF8), 1.1, dashKind: 3);
    private static readonly Pen SpurCrosshairPen = GetPen(Color.FromArgb(135, 0x38, 0xBD, 0xF8), 1.0, dashKind: 3);
    private static readonly Pen IfPassbandBorderPen = GetPen(Color.FromArgb(145, 0x02, 0x84, 0xC7), 1.2);

    private Color InkPrimaryColor => UseDarkPalette ? DarkInkPrimaryColor : LightInkPrimaryColor;
    private Color InkMutedColor => UseDarkPalette ? DarkInkMutedColor : LightInkMutedColor;
    private SolidColorBrush InkPrimaryBrush => UseDarkPalette ? DarkInkPrimaryBrush : LightInkPrimaryBrush;
    private SolidColorBrush InkMutedBrush => UseDarkPalette ? DarkInkMutedBrush : LightInkMutedBrush;
    private SolidColorBrush SurfaceFillBrush => UseDarkPalette ? DarkSurfaceFillBrush : LightSurfaceFillBrush;
    private SolidColorBrush HoverTintBrush => UseDarkPalette ? DarkHoverTintBrush : LightHoverTintBrush;
    private SolidColorBrush TrackBrush => UseDarkPalette ? DarkTrackBrush : LightTrackBrush;
    private SolidColorBrush MarkerPillBgBrush => UseDarkPalette ? DarkMarkerPillBgBrush : LightMarkerPillBgBrush;
    private SolidColorBrush TooltipBgBrush => UseDarkPalette ? DarkTooltipBgBrush : LightTooltipBgBrush;
    private SolidColorBrush IfPassbandFillBrush => UseDarkPalette ? DarkIfPassbandFillBrush : LightIfPassbandFillBrush;
    private SolidColorBrush MainPillBgBrush => UseDarkPalette ? DarkMainPillBgBrush : LightMainPillBgBrush;
    private SolidColorBrush MainPillFgBrush => UseDarkPalette ? DarkMainPillFgBrush : LightMainPillFgBrush;
    private Pen GridPen => UseDarkPalette ? DarkGridPen : LightGridPen;
    private Pen AxisPen => UseDarkPalette ? DarkAxisPen : LightAxisPen;
    private Pen TooltipBorderPen => UseDarkPalette ? DarkTooltipBorderPen : LightTooltipBorderPen;
    private Pen WhiteDotRingPen => UseDarkPalette ? DarkDotRingPen : LightDotRingPen;

    public RfChartCanvas()
    {
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        Focusable = true;
        FocusVisualStyle = null;
        AttachThemeRefreshHandlers();
        MouseMove += (_, e) =>
        {
            Point p = e.GetPosition(this);
            _hoverPt = p;
            if (HandleCalloutDragMove(p))
                return;
            if (_panPressed)
            {
                HandlePanMove(p);
                return;
            }
            if (HitTestPinnedCallout(p) != null)
            {
                if (Cursor != Cursors.SizeAll) Cursor = Cursors.SizeAll;
                InvalidateVisual();
                return;
            }
            UpdateInteractiveCursor(p);
            InvalidateVisual();
        };
        MouseLeave += (_, _) =>
        {
            if (_panPressed || _dragCallout != null) return;
            _hoverPt = null;
            if (Cursor != Cursors.Arrow)
                Cursor = Cursors.Arrow;
            InvalidateVisual();
        };
        PreviewMouseRightButtonDown += (_, e) =>
        {
            CaptureRightClickContext(e.GetPosition(this));
        };
        _whatIfClickTimer.Tick += (_, _) =>
        {
            _whatIfClickTimer.Stop();
            if (_pendingWhatIfClickMhz is double targetIf && _mode == Mode.WhatIf)
            {
                _pendingWhatIfClickMhz = null;
                WhatIfClickedIfMhz?.Invoke(targetIf);
            }
        };
        MouseLeftButtonDown += (_, e) =>
        {
            Point p = e.GetPosition(this);
            if (TryBeginCalloutDrag(p, e.ClickCount))
            {
                e.Handled = true;
                return;
            }
            if (_mode is Mode.SpurSpectrum or Mode.Spur or Mode.WhatIf)
            {
                Focus();
                if (e.ClickCount == 2)
                {
                    _whatIfClickTimer.Stop();
                    _pendingWhatIfClickMhz = null;
                    FrequencyZoomResetRequested?.Invoke();
                    e.Handled = true;
                    return;
                }
                if (TryBeginPan(p))
                {
                    e.Handled = true;
                }
            }
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (_dragCallout != null)
            {
                EndCalloutDrag();
                UpdateInteractiveCursor(e.GetPosition(this));
                InvalidateVisual();
                return;
            }
            if (!_panPressed) return;
            bool wasPanning = _isPanning;
            Point p = e.GetPosition(this);
            EndPan();
            if (!wasPanning && _mode == Mode.WhatIf && _whatIf != null && _whatIf.Bins.Count > 0)
            {
                var rect = GetPlotRect();
                if (rect.Contains(p))
                {
                    double frac = Math.Clamp((p.X - rect.Left) / rect.Width, 0.0, 1.0);
                    int idx = Math.Clamp((int)Math.Round(frac * (_whatIf.Bins.Count - 1)), 0, _whatIf.Bins.Count - 1);
                    var bin = _whatIf.Bins[idx];
                    if (bin.IsAchievable)
                    {
                        _pendingWhatIfClickMhz = bin.IfCenterMhz;
                        _whatIfClickTimer.Stop();
                        _whatIfClickTimer.Start();
                    }
                }
            }
            else if (!wasPanning && (_mode == Mode.SpurSpectrum || _mode == Mode.Spur))
                TryDispatchSpurClick();
            UpdateInteractiveCursor(p);
            InvalidateVisual();
        };
        LostMouseCapture += (_, _) =>
        {
            if (_dragCallout != null)
            {
                EndCalloutDrag();
                InvalidateVisual();
            }
            if (_panPressed)
            {
                EndPan();
                InvalidateVisual();
            }
        };
        MouseWheel += (_, e) =>
        {
            if (HandleFrequencyWheelZoom(e))
                e.Handled = true;
        };
        ContextMenu = BuildExportContextMenu();
    }

    private Rect GetPlotRect() =>
        _framePlotRect.Width > 20.0 && _framePlotRect.Height > 20.0
            ? _framePlotRect
            : new Rect(56.0, 36.0, Math.Max(ActualWidth - 76.0, 20.0), Math.Max(ActualHeight - 78.0, 20.0));

    private bool TryBeginPan(Point p)
    {
        var rect = GetPlotRect();
        if (!rect.Contains(p)) return false;

        if (_mode == Mode.SpurSpectrum && _spur != null)
        {
            _panStartXLo = _spur.SpectrumMinMhz;
            _panStartXHi = Math.Max(_spur.SpectrumMaxMhz, _panStartXLo + 1.0);
        }
        else if (_mode == Mode.Spur && _spur != null)
        {
            _panStartXLo = _spur.ChartRfMinMhz;
            _panStartXHi = Math.Max(_spur.ChartRfMaxMhz, _panStartXLo + 1.0);
            _panStartYLo = _spur.ChartIfMinMhz;
            _panStartYHi = Math.Max(_spur.ChartIfMaxMhz, _panStartYLo + 1.0);
        }
        else if (_mode == Mode.WhatIf && _whatIf != null && _whatIf.Bins.Count > 0)
        {
            _panStartXLo = _whatIf.ScanStartMhz;
            _panStartXHi = Math.Max(_whatIf.ScanStopMhz, _panStartXLo + SpurEngine.MinWhatIfScanSpanMhz);
        }
        else
        {
            return false;
        }

        _panPressed = true;
        _isPanning = false;
        _panStartPt = p;
        CaptureMouse();
        return true;
    }

    private void HandlePanMove(Point p)
    {
        double dx = p.X - _panStartPt.X;
        double dy = p.Y - _panStartPt.Y;
        if (!_isPanning && Math.Abs(dx) < 4.0 && Math.Abs(dy) < 4.0)
            return;

        if (!_isPanning)
        {
            _isPanning = true;
            Cursor = Cursors.SizeAll;
        }

        var rect = GetPlotRect();
        double xSpan = Math.Max(_panStartXHi - _panStartXLo, 1.0);
        double deltaX = -(dx / rect.Width) * xSpan;

        if (_mode == Mode.SpurSpectrum)
        {
            double newLo = Math.Max(0.0, _panStartXLo + deltaX);
            SpectrumRangeChanged?.Invoke(Math.Round(newLo, 2), Math.Round(newLo + xSpan, 2));
        }
        else if (_mode == Mode.Spur)
        {
            double ySpan = Math.Max(_panStartYHi - _panStartYLo, 1.0);
            double newXLo = Math.Max(0.0, _panStartXLo + deltaX);
            double newYLo = Math.Max(0.0, _panStartYLo + (dy / rect.Height) * ySpan);
            SpurChartRangeChanged?.Invoke(Math.Round(newXLo, 2), Math.Round(newXLo + xSpan, 2), Math.Round(newYLo, 2), Math.Round(newYLo + ySpan, 2));
        }
        else if (_mode == Mode.WhatIf)
        {
            double newLo = Math.Max(1.0, _panStartXLo + deltaX);
            int dec = xSpan < 20.0 ? 3 : 1;
            WhatIfRangeChanged?.Invoke(Math.Round(newLo, dec), Math.Round(newLo + xSpan, dec));
        }
    }

    private void EndPan()
    {
        _panPressed = false;
        _isPanning = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (Cursor == Cursors.SizeAll) Cursor = Cursors.Arrow;
    }

    private bool HandleFrequencyWheelZoom(MouseWheelEventArgs e)
    {
        if (_mode is not (Mode.SpurSpectrum or Mode.Spur or Mode.WhatIf))
            return false;

        Point p = e.GetPosition(this);
        var rect = GetPlotRect();
        double fracX = Math.Clamp((p.X - rect.Left) / rect.Width, 0.0, 1.0);
        double fracY = Math.Clamp(1.0 - (p.Y - rect.Top) / rect.Height, 0.0, 1.0);
        double notches = Math.Clamp(e.Delta / 120.0, -3.0, 3.0);
        if (Math.Abs(notches) < 1e-4) return false;
        double factor = Math.Pow(0.8, notches);

        if (_mode == Mode.SpurSpectrum && _spur != null)
        {
            double fLo = _spur.SpectrumMinMhz;
            double fHi = Math.Max(_spur.SpectrumMaxMhz, fLo + 1.0);
            double span = fHi - fLo;
            double cursorF = fLo + fracX * span;
            double newSpan = Math.Clamp(span * factor, 2.0, 80000.0);
            double newLo = Math.Max(0.0, cursorF - fracX * newSpan);
            SpectrumRangeChanged?.Invoke(Math.Round(newLo, 2), Math.Round(newLo + newSpan, 2));
            return true;
        }

        if (_mode == Mode.Spur && _spur != null)
        {
            var mods = Keyboard.Modifiers;
            bool zoomX = !mods.HasFlag(ModifierKeys.Shift), zoomY = !mods.HasFlag(ModifierKeys.Control);
            if (!zoomX && !zoomY) return false;

            double rfLo = _spur.ChartRfMinMhz;
            double rfHi = Math.Max(_spur.ChartRfMaxMhz, rfLo + 1.0);
            double ifLo = _spur.ChartIfMinMhz;
            double ifHi = Math.Max(_spur.ChartIfMaxMhz, ifLo + 1.0);

            double newRfLo = rfLo, newRfHi = rfHi;
            if (zoomX)
            {
                double rfSpan = rfHi - rfLo;
                double rfCur = rfLo + fracX * rfSpan;
                double nextSpan = Math.Clamp(rfSpan * factor, 2.0, 80000.0);
                newRfLo = Math.Max(0.0, rfCur - fracX * nextSpan);
                newRfHi = newRfLo + nextSpan;
            }

            double newIfLo = ifLo, newIfHi = ifHi;
            if (zoomY)
            {
                double ifSpan = ifHi - ifLo;
                double ifCur = ifLo + fracY * ifSpan;
                double nextSpan = Math.Clamp(ifSpan * factor, 2.0, 80000.0);
                newIfLo = Math.Max(0.0, ifCur - fracY * nextSpan);
                newIfHi = newIfLo + nextSpan;
            }

            SpurChartRangeChanged?.Invoke(Math.Round(newRfLo, 2), Math.Round(newRfHi, 2), Math.Round(newIfLo, 2), Math.Round(newIfHi, 2));
            return true;
        }

        if (_mode == Mode.WhatIf && _whatIf != null && _whatIf.Bins.Count > 0)
        {
            double fLo = _whatIf.ScanStartMhz;
            double fHi = Math.Max(_whatIf.ScanStopMhz, fLo + SpurEngine.MinWhatIfScanSpanMhz);
            double span = fHi - fLo;
            double cursorF = fLo + fracX * span;
            double newSpan = Math.Clamp(span * factor, SpurEngine.MinWhatIfScanSpanMhz, 40000.0);
            double newLo = Math.Max(1.0, cursorF - fracX * newSpan);
            int dec = newSpan < 20.0 ? 3 : 1;
            WhatIfRangeChanged?.Invoke(Math.Round(newLo, dec), Math.Round(newLo + newSpan, dec));
            return true;
        }

        return false;
    }

    private void UpdateInteractiveCursor(Point p)
    {
        if (_isPanning) return;
        if (_mode != Mode.WhatIf || _whatIf == null || _whatIf.Bins.Count == 0)
        {
            if (Cursor != Cursors.Arrow)
                Cursor = Cursors.Arrow;
            return;
        }
        var rect = GetPlotRect();
        bool clickable = false;
        if (rect.Contains(p))
        {
            double frac = Math.Clamp((p.X - rect.Left) / rect.Width, 0.0, 1.0);
            int idx = Math.Clamp((int)Math.Round(frac * (_whatIf.Bins.Count - 1)), 0, _whatIf.Bins.Count - 1);
            clickable = _whatIf.Bins[idx].IsAchievable;
        }
        var target = clickable ? Cursors.Hand : Cursors.Arrow;
        if (Cursor != target) Cursor = target;
    }

    private string FreqUnitLabel => _useGhz ? "GHz" : "MHz";

    private string FormatAxisFreq(double mhz, double spanMhz)
    {
        if (_useGhz)
        {
            double g = mhz * 0.001;
            double spanG = spanMhz * 0.001;
            string fmt = spanG < 0.05 ? "F4" : spanG < 0.5 ? "F3" : spanG < 5.0 ? "F2" : "F1";
            return g.ToString(fmt, CultureInfo.InvariantCulture);
        }
        string mFmt = spanMhz < 5.0 ? "F2" : spanMhz < 50.0 ? "F1" : "F0";
        return mhz.ToString(mFmt, CultureInfo.InvariantCulture);
    }

    private string FormatReadoutFreq(double mhz) => _useGhz
        ? $"{(mhz * 0.001):0.###} GHz"
        : $"{mhz:0.#} MHz";

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
    }

    private ContextMenu BuildExportContextMenu()
    {
        var menu = new ContextMenu();
        PopulateCalloutMenuItems(menu);
        _miResetZoom = new MenuItem { Header = Pick("重置频率缩放", "Reset Frequency Zoom") };
        _miResetZoom.Click += (_, _) => FrequencyZoomResetRequested?.Invoke();
        _miResetZoomSep = new Separator();
        menu.Items.Add(_miResetZoom);
        menu.Items.Add(_miResetZoomSep);
        ConfigureContextMenuLifecycle(menu);

        _miCopy = new MenuItem { Header = Pick("复制高清图表", "Copy Hi-Res Chart") };
        _miCopy.Click += (_, _) =>
        {
            try
            {
                CopyToClipboard(scale: 2.0);
                NotifyToast(Pick("已复制 2× 高清白底图表到剪贴板", "Copied 2× hi-res light-background chart to clipboard"));
            }
            catch (Exception ex)
            {
                NotifyToast(Pick($"复制图表失败：{ex.Message}", $"Copy chart failed: {ex.Message}"));
            }
        };
        _miPng = new MenuItem { Header = Pick("导出 PNG 图片...", "Export PNG Image...") };
        _miPng.Click += (_, _) =>
        {
            var dlg = new SaveFileDialog
            {
                InitialDirectory = WorkspacePaths.ExportsDir(),
                FileName = $"{WorkspacePaths.SanitizeFileName(string.IsNullOrWhiteSpace(_title) ? "rf_chart" : _title)}.png",
                Filter = Pick("PNG 高清图片 (*.png)|*.png", "PNG Image (*.png)|*.png")
            };
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    SaveAsPng(dlg.FileName, scale: 2.0);
                    NotifyToast(Pick($"已导出高清图表：{Path.GetFileName(dlg.FileName)}", $"Exported chart: {Path.GetFileName(dlg.FileName)}"));
                }
                catch (Exception ex)
                {
                    NotifyToast(Pick($"导出图表失败：{ex.Message}", $"Export chart failed: {ex.Message}"));
                }
            }
        };
        _miCsv = new MenuItem { Header = Pick("导出数据 CSV...", "Export Data CSV...") };
        _miCsv.Click += (_, _) =>
        {
            if (_mode == Mode.None) { NotifyToast(Pick("当前图表无有效曲线数据可导出", "No valid chart curve data to export")); return; }
            var dlg = new SaveFileDialog
            {
                InitialDirectory = WorkspacePaths.ExportsDir(),
                FileName = $"{WorkspacePaths.SanitizeFileName(string.IsNullOrWhiteSpace(_title) ? "rf_chart_data" : _title)}.csv",
                Filter = Pick("CSV 数据表 (*.csv)|*.csv", "CSV Data Table (*.csv)|*.csv")
            };
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    ExportCsv(dlg.FileName);
                    NotifyToast(Pick($"已导出曲线数据：{Path.GetFileName(dlg.FileName)}", $"Exported curve data: {Path.GetFileName(dlg.FileName)}"));
                }
                catch (Exception ex)
                {
                    NotifyToast(Pick($"导出数据失败：{ex.Message}", $"Export data failed: {ex.Message}"));
                }
            }
        };
        menu.Items.Add(_miCopy);
        menu.Items.Add(_miPng);
        menu.Items.Add(new Separator());
        menu.Items.Add(_miCsv);
        return menu;
    }

    private void NotifyToast(string msg)
    {
        if (!string.IsNullOrWhiteSpace(msg))
            GlobalToastRequested?.Invoke(msg);
    }

    /// <summary>Renders a print-ready white-background Retina PNG BitmapSource without hover crosshair or double-scaling.</summary>
    public BitmapSource RenderToBitmap(double? widthOverride = null, double? heightOverride = null, double scale = 2.0)
    {
        double w = Math.Max(widthOverride ?? (ActualWidth > 120 ? ActualWidth : 920.0), 320.0);
        double h = Math.Max(heightOverride ?? (ActualHeight > 120 ? ActualHeight : 420.0), 220.0);
        int pxW = Math.Max(1, (int)Math.Ceiling(w * scale));
        int pxH = Math.Max(1, (int)Math.Ceiling(h * scale));

        Point? savedHover = _hoverPt;
        bool savedForceLight = _forceLightExport;
        double? savedDpi = _exportDpiOverride;
        var savedBounds = (_framePlotRect, _frameHasDataBounds, _frameDataXMin, _frameDataXMax, _frameDataYMin, _frameDataYMax, _frameHasRightDataBounds, _frameDataYMinR, _frameDataYMaxR, _frameAxisUnitSig);
        _hoverPt = null;
        _forceLightExport = true;
        _exportDpiOverride = scale;
        try
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                RenderCurrentMode(dc, w, h);
            }
            var rtb = new RenderTargetBitmap(pxW, pxH, 96.0 * scale, 96.0 * scale, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            return rtb;
        }
        finally
        {
            (_framePlotRect, _frameHasDataBounds, _frameDataXMin, _frameDataXMax, _frameDataYMin, _frameDataYMax, _frameHasRightDataBounds, _frameDataYMinR, _frameDataYMaxR, _frameAxisUnitSig) = savedBounds;
            _exportDpiOverride = savedDpi;
            _forceLightExport = savedForceLight;
            _hoverPt = savedHover;
        }
    }

    public void CopyToClipboard(double scale = 2.0) => Clipboard.SetImage(RenderToBitmap(scale: scale));

    public void SaveAsPng(string path, double? widthOverride = null, double? heightOverride = null, double scale = 2.0)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var bmp = RenderToBitmap(widthOverride, heightOverride, scale);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    public void ExportCsv(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;

        switch (_mode)
        {
            case Mode.Line:
                sb.Append(string.IsNullOrWhiteSpace(_xAxisTitle) ? "X" : CsvCell(_xAxisTitle));
                foreach (var sr in _series)
                {
                    string u = string.IsNullOrWhiteSpace(sr.Unit) ? (sr.UseRightAxis ? _rightYUnit : _yUnit) : sr.Unit!;
                    string colName = string.IsNullOrWhiteSpace(u) ? sr.Name : $"{sr.Name} ({u})";
                    sb.Append(',').Append(CsvCell(colName));
                }
                sb.AppendLine();
                for (int i = 0; i < _xLabels.Count; i++)
                {
                    sb.Append(CsvCell(_xLabels[i]));
                    foreach (var sr in _series)
                    {
                        sb.Append(',');
                        if (i < sr.Values.Count && sr.Values[i] is double v && double.IsFinite(v))
                            sb.Append(v.ToString("G6", inv));
                    }
                    sb.AppendLine();
                }
                break;
            case Mode.GroupedBars:
                sb.AppendLine(Pick($"类别,说明,{CsvCell(_barALabel)},{CsvCell(_barBLabel)}", $"Category,Note,{CsvCell(_barALabel)},{CsvCell(_barBLabel)}"));
                foreach (var b in _bars)
                    sb.AppendLine($"{CsvCell(b.Label)},{CsvCell(b.SubLabel)},{b.ValueA.ToString("F3", inv)},{b.ValueB.ToString("F3", inv)}");
                break;
            case Mode.HorizontalBars:
                sb.AppendLine(Pick($"项目,数值({_yUnit})", $"Item,Value({_yUnit})"));
                foreach (var b in _bars)
                    sb.AppendLine($"{CsvCell(b.Label)},{b.ValueA.ToString("F3", inv)}");
                break;
            case Mode.Histogram when _hist != null:
                sb.AppendLine(Pick($"区间中心({_hist.Unit}),样本次数", $"BinCenter({_hist.Unit}),Count"));
                foreach (var (c, cnt) in _hist.Bins)
                    sb.AppendLine($"{c.ToString("F4", inv)},{cnt}");
                break;
            case Mode.Spur when _spur != null:
                sb.AppendLine(_spur.Config.Mode.IsUpConversion() ? Pick("杂散公式,类型,起点RF(MHz),终点RF(MHz),抑制比(dBc),是否带内", "SpurFormula,Type,StartRF(MHz),StopRF(MHz),Level(dBc),InBand") : Pick("杂散公式,类型,起点IF(MHz),终点IF(MHz),抑制比(dBc),是否带内", "SpurFormula,Type,StartIF(MHz),StopIF(MHz),Level(dBc),InBand"));
                foreach (var l in _spur.ChartLines)
                    sb.AppendLine($"{CsvCell(l.Formula)},{(l.IsDesired ? Pick("主信号", "Desired") : $"M={l.M}/N={l.N}")},{l.FIfAtRfStart.ToString("F2", inv)},{l.FIfAtRfStop.ToString("F2", inv)},{l.LevelDbc.ToString("F2", inv)},{(l.InIfBand ? Pick("是", "Yes") : Pick("否", "No"))}");
                break;
            case Mode.SpurSpectrum when _spur != null:
                sb.AppendLine(Pick("信号/杂散公式,类型,起点(MHz),终点(MHz),相对主信号(dBc),绝对电平(dBm),是否带内", "Formula,Type,Start(MHz),Stop(MHz),Level(dBc),Level(dBm),InBand"));
                sb.AppendLine($"{CsvCell(_spur.DesiredFormula + Pick(" (主信号)", " (Desired)"))},{Pick("主信号", "Desired")},{_spur.IfLowMhz.ToString("F2", inv)},{_spur.IfHighMhz.ToString("F2", inv)},0.00,{_spur.DesiredIfDbm.ToString("F2", inv)},{Pick("是", "Yes")}");
                foreach (var sp in _spur.SpectrumSpurs)
                    sb.AppendLine($"{CsvCell(sp.Formula)},{CsvCell(sp.Category)},{sp.SpurMinMhz.ToString("F2", inv)},{sp.SpurMaxMhz.ToString("F2", inv)},{sp.LevelDbc.ToString("F2", inv)},{sp.LevelDbm.ToString("F2", inv)},{(sp.InIfBand ? Pick("是", "Yes") : Pick("否", "No"))}");
                break;
            case Mode.WhatIf when _whatIf != null:
                sb.AppendLine(_whatIf.Mode.IsUpConversion() ? Pick("候选RF(MHz),所需LO(MHz),最差带内杂散(dBc),主杂散公式,带内杂散数,是否洁净", "CandidateRF(MHz),RequiredLO(MHz),WorstInBandSpur(dBc),WorstFormula,InBandCount,SpurFree") : Pick("候选IF(MHz),所需LO(MHz),最差带内杂散(dBc),主杂散公式,带内杂散数,是否洁净", "CandidateIF(MHz),RequiredLO(MHz),WorstInBandSpur(dBc),WorstFormula,InBandCount,SpurFree"));
                foreach (var b in _whatIf.Bins)
                    sb.AppendLine($"{b.IfCenterMhz.ToString("F2", inv)},{(b.RequiredLoMhz?.ToString("F2", inv) ?? "")},{b.WorstSpurDbc.ToString("F2", inv)},{CsvCell(b.WorstFormula)},{b.InBandSpurCount},{(b.IsSpurFree ? Pick("是", "Yes") : Pick("否", "No"))}");
                break;
            case Mode.Smith: AppendSmithCsv(sb); break;
            case Mode.LogPhaseNoise: AppendLogPnCsv(sb); break;
        }
        if (sb.Length == 0)
            throw new InvalidOperationException(Pick("当前视图无可导出的有效曲线数据", "No exportable curve data in current view"));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    private static string CsvCell(string? raw)
    {
        string s = raw ?? "";
        if (s.Length > 0 && (s[0] == '=' || s[0] == '@' || s[0] == '\t' || s[0] == '\r'
            || ((s[0] == '+' || s[0] == '-') && !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _))))
            s = "'" + s;
        return (s.Contains(',') || s.Contains('"') || s.Contains('\n') || s.Contains('\r'))
            ? $"\"{s.Replace("\"", "\"\"")}\""
            : s;
    }

    private static DashStyle CreateFrozenDash(params double[] dashes)
    {
        var ds = new DashStyle(dashes, 0);
        ds.Freeze();
        return ds;
    }

    private static SolidColorBrush GetBrush(Color color)
    {
        if (BrushCache.TryGetValue(color, out var b)) return b;
        b = new SolidColorBrush(color);
        b.Freeze();
        BrushCache[color] = b;
        return b;
    }

    /// <summary>
    /// dashKind: 0=solid, 1=series dash, 2=legend dash, 3=standard Dash, 4=marker/ref dash,
    /// 5=series dash-dot, 6=legend dash-dot, 7=series dot, 8=legend dot
    /// </summary>
    private static Pen GetPen(Color color, double thickness, int dashKind = 0, bool round = false)
    {
        var key = (color, (int)Math.Round(thickness * 100.0), dashKind, round);
        if (PenCache.TryGetValue(key, out var pen)) return pen;

        pen = new Pen(GetBrush(color), thickness);
        if (round || dashKind is 5 or 6 or 7 or 8)
        {
            pen.LineJoin = PenLineJoin.Round;
            pen.StartLineCap = PenLineCap.Round;
            pen.EndLineCap = PenLineCap.Round;
            pen.DashCap = PenLineCap.Round;
        }
        pen.DashStyle = dashKind switch
        {
            1 => DashSeriesStyle,
            2 => DashLegendStyle,
            3 => DashStyles.Dash,
            4 => DashMarkerStyle,
            5 => DashDotSeriesStyle,
            6 => DashDotLegendStyle,
            7 => DotSeriesStyle,
            8 => DotLegendStyle,
            _ => DashStyles.Solid
        };
        pen.Freeze();
        PenCache[key] = pen;
        return pen;
    }

    private static int SeriesDashKind(ChartLineStyle style, bool forLegend) => style switch
    {
        ChartLineStyle.Dash => forLegend ? 2 : 1,
        ChartLineStyle.DashDot => forLegend ? 6 : 5,
        ChartLineStyle.Dot => forLegend ? 8 : 7,
        _ => 0
    };

    private static LinearGradientBrush GetAreaGradient(Color color)
    {
        if (AreaGradientCache.TryGetValue(color, out var grad)) return grad;
        grad = new LinearGradientBrush(
            Color.FromArgb(65, color.R, color.G, color.B),
            Color.FromArgb(4, color.R, color.G, color.B),
            90);
        grad.Freeze();
        AreaGradientCache[color] = grad;
        return grad;
    }

    public void SetLineChart(
        string title,
        string yUnit,
        List<string> xLabels,
        List<ChartSeries> series,
        List<ChartReferenceLine>? referenceLines = null,
        List<ChartPointAnnotation>? pointAnnotations = null,
        bool showPointValues = false,
        List<ChartStageAxisItem>? stageAxisItems = null,
        string? rightYUnit = null,
        string? xAxisTitle = null,
        List<string>? xTooltipLabels = null,
        double? yMinOverride = null,
        double? yMaxOverride = null,
        double? yStepOverride = null)
    {
        SwitchChartMode(Mode.Line);
        _lineYMinOverride = yMinOverride;
        _lineYMaxOverride = yMaxOverride;
        _lineYStepOverride = yStepOverride;
        _title = title;
        _yUnit = yUnit;
        _rightYUnit = rightYUnit ?? "";
        _xAxisTitle = xAxisTitle ?? "";
        _xLabels = xLabels;
        _xTooltipLabels = xTooltipLabels;
        _series = series;
        _refLines = referenceLines ?? new List<ChartReferenceLine>();
        _pointAnnotations = pointAnnotations ?? new List<ChartPointAnnotation>();
        _stageAxisItems = stageAxisItems ?? new List<ChartStageAxisItem>();
        _showPointValues = showPointValues;
        Cursor = Cursors.Arrow;
        InvalidateVisual();
    }

    public void SetGroupedBarChart(
        string title,
        string yUnit,
        List<BarCategoryItem> items,
        string labelA,
        Color colorA,
        string labelB,
        Color colorB,
        bool showPointValues = false,
        List<ChartStageAxisItem>? stageAxisItems = null)
    {
        SwitchChartMode(Mode.GroupedBars);
        _title = title;
        _yUnit = yUnit;
        _bars = items;
        _barALabel = labelA;
        _barAColor = colorA;
        _barBLabel = labelB;
        _barBColor = colorB;
        _stageAxisItems = stageAxisItems ?? new List<ChartStageAxisItem>();
        _showPointValues = showPointValues;
        Cursor = Cursors.Arrow;
        InvalidateVisual();
    }

    public void SetHorizontalBarChart(string title, string unit, List<BarCategoryItem> items, Color barColor)
    {
        SwitchChartMode(Mode.HorizontalBars);
        _title = title;
        _yUnit = unit;
        _bars = items;
        _barAColor = barColor;
        Cursor = System.Windows.Input.Cursors.Arrow;
        InvalidateVisual();
    }

    public void SetHistogram(string title, HistogramData data)
    {
        SwitchChartMode(Mode.Histogram);
        _title = title;
        _hist = data;
        Cursor = System.Windows.Input.Cursors.Arrow;
        InvalidateVisual();
    }

    public void SetSpurChart(SpurAnalysisResult result, string? selectedFormula, bool useGhz = false, double thresholdDbc = -65.0)
    {
        SwitchChartMode(Mode.Spur, alwaysReset: false);
        _title = Pick("m×n 杂散轨迹图", "m×n Spur Trajectories");
        _spur = result;
        _selectedSpurFormula = selectedFormula;
        _useGhz = useGhz;
        _spurSpecThresholdDbc = thresholdDbc;
        if (!_isPanning) Cursor = Cursors.Arrow;
        InvalidateVisual();
    }

    public void SetSpurSpectrumChart(SpurAnalysisResult result, string? selectedFormula, bool useGhz = false, double thresholdDbc = -65.0)
    {
        SwitchChartMode(Mode.SpurSpectrum, alwaysReset: false);
        _title = Pick("混频器输出频谱（主信号 vs 杂散）", "Mixer Output Spectrum (Desired vs Spurs)");
        _spur = result;
        _selectedSpurFormula = selectedFormula;
        _useGhz = useGhz;
        _spurSpecThresholdDbc = thresholdDbc;
        if (!_isPanning) Cursor = Cursors.Arrow;
        InvalidateVisual();
    }

    public void SetWhatIfChart(WhatIfScanResult result, double activeIfMhz, bool useGhz = false, double? candidateIfMhz = null)
    {
        SwitchChartMode(Mode.WhatIf, alwaysReset: false);
        _title = Pick("Genesys WhatIF 风格无杂散中频规划图", "WhatIF Spur-Free IF Plan");
        _whatIf = result;
        _whatIfActiveIfMhz = activeIfMhz;
        _whatIfCandidateIfMhz = candidateIfMhz;
        _spurSpecThresholdDbc = result.ThresholdDbc;
        _useGhz = useGhz;
        if (_hoverPt is Point hp) UpdateInteractiveCursor(hp);
        else if (!_isPanning) Cursor = Cursors.Arrow;
        InvalidateVisual();
    }

    private FormattedText MakeText(string text, double size, Brush brush, bool bold = false, bool mono = false)
    {
        double dpi = _exportDpiOverride ?? VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double crispSize = Math.Ceiling(size - 1e-6);
        return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            mono ? MonoFont : (bold ? UiBold : UiFont), crispSize, brush, null, TextFormattingMode.Display, dpi);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 60 || h < 60) return;

        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        RenderCurrentMode(dc, w, h);
    }

    private void RenderCurrentMode(DrawingContext dc, double w, double h)
    {
        BeginRenderFrame(w, h);
        switch (_mode)
        {
            case Mode.None: RenderEmptyState(dc, w, h); break;
            case Mode.Line: RenderLineChart(dc, w, h); break;
            case Mode.GroupedBars: RenderGroupedBars(dc, w, h); break;
            case Mode.HorizontalBars: RenderHorizontalBars(dc, w, h); break;
            case Mode.Histogram: RenderHistogram(dc, w, h); break;
            case Mode.Spur: RenderSpurChart(dc, w, h); break;
            case Mode.SpurSpectrum: RenderSpurSpectrumChart(dc, w, h); break;
            case Mode.WhatIf: RenderWhatIfChart(dc, w, h); break;
            case Mode.Smith: RenderSmithChart(dc, w, h); break;
            case Mode.LogPhaseNoise: RenderLogPhaseNoiseChart(dc, w, h); break;
        }
        RenderPinnedCallouts(dc, w, h);
    }

    private static (double Min, double Max, double Step) ComputeNiceRange(double rawMin, double rawMax, int targetTicks = 5)
    {
        if (!double.IsFinite(rawMin) || !double.IsFinite(rawMax))
            return (-10.0, 10.0, 5.0);
        double range = rawMax - rawMin;
        double scaleEps = Math.Max(Math.Max(Math.Abs(rawMin), Math.Abs(rawMax)) * 1e-9, 1e-18);
        if (range <= scaleEps)
        {
            double pad = Math.Abs(rawMin) > 1e-15 ? Math.Abs(rawMin) * 0.15 : 1.0;
            rawMin -= pad;
            rawMax += pad;
            range = rawMax - rawMin;
        }
        else
        {
            rawMin -= range * 0.08;
            rawMax += range * 0.08;
            range = rawMax - rawMin;
        }

        double roughStep = Math.Max(range / Math.Max(targetTicks, 2), 1e-18);
        double mag = Math.Pow(10.0, Math.Floor(Math.Log10(roughStep)));
        double norm = roughStep / mag;
        double niceNorm = norm <= 1.2 ? 1.0 : norm <= 2.2 ? 2.0 : norm <= 3.0 ? 2.5 : norm <= 6.0 ? 5.0 : 10.0;
        double step = niceNorm * mag;
        double niceMin = Math.Floor(rawMin / step) * step;
        double niceMax = Math.Ceiling(rawMax / step) * step;
        if (niceMax - niceMin < step) niceMax = niceMin + step;
        return (niceMin, niceMax, step);
    }

    private static string FormatTick(double val, double step)
    {
        if (Math.Abs(val) < step * 1e-6) return "0";
        double absVal = Math.Abs(val);
        if (step < 1e-3 || absVal >= 1e5)
        {
            int sigDec = Math.Clamp((int)Math.Ceiling(Math.Log10(Math.Max(absVal / Math.Max(step, 1e-30), 1.0))) + 1, 1, 4);
            return val.ToString("0." + new string('#', sigDec) + "e+0", CultureInfo.InvariantCulture);
        }
        if (step >= 1.0 && Math.Abs(val - Math.Round(val)) < 1e-4)
            return val.ToString("0", CultureInfo.InvariantCulture);
        if (step >= 0.1 && Math.Abs(val * 10.0 - Math.Round(val * 10.0)) < 1e-4)
            return val.ToString("F1", CultureInfo.InvariantCulture);
        if (step >= 0.01)
            return val.ToString("F2", CultureInfo.InvariantCulture);
        if (step >= 0.001)
            return val.ToString("F3", CultureInfo.InvariantCulture);
        return val.ToString("F4", CultureInfo.InvariantCulture);
    }

    private void DrawGlassTooltip(DrawingContext dc, double w, double h, double anchorX, double anchorY, List<(string Text, Color Color)> lines)
    {
        // Suppress live hover tooltip while hovering or dragging an existing pinned callout bubble
        if (_dragCallout != null || (_hoverPt is Point hp && HitTestPinnedCallout(hp) != null))
            return;

        RecordHoverSnapshot(anchorX, anchorY, lines);

        var fts = lines.Select((l, idx) => MakeText(l.Text, idx == 0 ? 11 : 10.5, GetBrush(l.Color), bold: idx == 0)).ToList();
        double boxW = fts.Max(f => f.Width) + 20;
        double boxH = fts.Sum(f => f.Height + 2) + 12;
        double bx = anchorX + 14;
        if (bx + boxW > w - 8) bx = anchorX - boxW - 14;
        bx = Math.Max(8, bx);
        double by = Math.Clamp(anchorY - boxH * 0.5, 8, Math.Max(8, h - boxH - 8));

        dc.DrawRoundedRectangle(TooltipBgBrush, TooltipBorderPen, new Rect(bx, by, boxW, boxH), 8, 8);

        double ty = by + 6;
        foreach (var ft in fts)
        {
            dc.DrawText(ft, new Point(bx + 10, ty));
            ty += ft.Height + 2;
        }
    }
}
