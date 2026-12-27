using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

/// <summary>
/// VNA / Genesys-style right-click pinned callout bubbles for RfChartCanvas:
/// captures the exact hover tooltip content at any spur, curve, or point, pins it onto the chart
/// with a leader line and anchor marker, supports left-drag repositioning, right-click delete/clear,
/// theme adaptation, zoom/pan data-coordinate tracking, and Print-White PNG / Clipboard export.
/// </summary>
public sealed partial class RfChartCanvas
{
    private sealed class HoverSnapshot
    {
        public Mode ChartMode { get; init; }
        public string ContextKey { get; init; } = "";
        public double AnchorX { get; init; }
        public double AnchorY { get; init; }
        public double NormX { get; init; }
        public double NormY { get; init; }
        public bool HasDataCoords { get; init; }
        public double DataX { get; init; }
        public double DataY { get; init; }
        public bool UseRightAxis { get; init; }
        public string AxisUnitSig { get; init; } = "";
        public required List<(string Text, Color Color)> Lines { get; init; }
    }

    private sealed class PinnedCallout
    {
        public Mode ChartMode { get; init; }
        public string ContextKey { get; init; } = "";
        public double NormX { get; init; }
        public double NormY { get; init; }
        public bool HasDataCoords { get; init; }
        public double DataX { get; init; }
        public double DataY { get; init; }
        public bool UseRightAxis { get; init; }
        public string AxisUnitSig { get; init; } = "";
        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        public required List<(string Text, Color Color)> Lines { get; init; }
        public Rect LastBubbleRect { get; set; }
        public Point LastAnchorPt { get; set; }
        public Size LastBoxSize { get; set; }
    }

    private readonly List<PinnedCallout> _pinnedCallouts = new();
    private bool _themeDirty;
    internal bool IsThemeDirty => _themeDirty;
    public string CalloutContextKey { get; set; } = "";
    public event Action? PinnedCalloutsChanged;

    private void AttachThemeRefreshHandlers()
    {
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
            if (_themeDirty && IsVisible) { _themeDirty = false; InvalidateVisual(); }
        };
        Unloaded += (_, _) => { ThemeManager.ThemeChanged -= OnThemeChanged; _whatIfClickTimer.Stop(); _pendingWhatIfClickMhz = null; };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _themeDirty) { _themeDirty = false; InvalidateVisual(); }
        };
    }

    private void OnThemeChanged(AppThemeMode _)
    {
        if (IsVisible) { _themeDirty = false; InvalidateVisual(); }
        else _themeDirty = true;
    }

    private bool MatchesActiveCalloutContext(PinnedCallout c) =>
        c.ChartMode == _mode
        && (string.IsNullOrEmpty(c.ContextKey)
            || string.IsNullOrEmpty(CalloutContextKey)
            || string.Equals(c.ContextKey, CalloutContextKey, StringComparison.Ordinal))
        && (string.IsNullOrEmpty(c.AxisUnitSig)
            || string.IsNullOrEmpty(_frameAxisUnitSig)
            || string.Equals(c.AxisUnitSig, _frameAxisUnitSig, StringComparison.Ordinal));

    public List<PinnedCalloutRecord> ExportPinnedCallouts(string chartKey)
    {
        var list = new List<PinnedCalloutRecord>(_pinnedCallouts.Count);
        foreach (var c in _pinnedCallouts)
        {
            list.Add(new PinnedCalloutRecord
            {
                ChartKey = chartKey,
                ChartMode = c.ChartMode.ToString(),
                ContextKey = c.ContextKey,
                NormX = c.NormX,
                NormY = c.NormY,
                HasDataCoords = c.HasDataCoords,
                DataX = c.DataX,
                DataY = c.DataY,
                OffsetX = c.OffsetX,
                OffsetY = c.OffsetY,
                UseRightAxis = c.UseRightAxis,
                AxisUnitSig = c.AxisUnitSig,
                Lines = c.Lines.Select(l => new PinnedCalloutLine
                {
                    Text = l.Text,
                    ColorHex = $"#{l.Color.A:X2}{l.Color.R:X2}{l.Color.G:X2}{l.Color.B:X2}"
                }).ToList()
            });
        }
        return list;
    }

    public void ImportPinnedCallouts(IEnumerable<PinnedCalloutRecord> records)
    {
        EndCalloutDrag();
        _pinnedCallouts.Clear();
        foreach (var r in records)
        {
            if (r == null || !Enum.TryParse<Mode>(r.ChartMode, out var mode) || mode == Mode.None || r.Lines == null || r.Lines.Count == 0)
                continue;
            var lines = new List<(string Text, Color Color)>(r.Lines.Count);
            foreach (var ln in r.Lines)
            {
                if (ln == null) continue;
                Color col = LightInkPrimaryColor;
                try
                {
                    if (!string.IsNullOrWhiteSpace(ln.ColorHex) && ColorConverter.ConvertFromString(ln.ColorHex) is Color parsed)
                        col = parsed;
                }
                catch { }
                lines.Add((ln.Text ?? "", col));
            }
            if (lines.Count == 0) continue;
            bool hasData = r.HasDataCoords && double.IsFinite(r.DataX) && double.IsFinite(r.DataY);
            _pinnedCallouts.Add(new PinnedCallout
            {
                ChartMode = mode,
                ContextKey = r.ContextKey ?? "",
                NormX = double.IsFinite(r.NormX) ? Math.Clamp(r.NormX, 0.0, 1.0) : 0.5,
                NormY = double.IsFinite(r.NormY) ? Math.Clamp(r.NormY, 0.0, 1.0) : 0.5,
                HasDataCoords = hasData,
                DataX = hasData ? r.DataX : 0.0,
                DataY = hasData ? r.DataY : 0.0,
                OffsetX = double.IsFinite(r.OffsetX) ? Math.Clamp(r.OffsetX, -4000.0, 4000.0) : 24.0,
                OffsetY = double.IsFinite(r.OffsetY) ? Math.Clamp(r.OffsetY, -4000.0, 4000.0) : -24.0,
                UseRightAxis = r.UseRightAxis,
                AxisUnitSig = r.AxisUnitSig ?? "",
                Lines = lines
            });
        }
        InvalidateVisual();
    }
    private HoverSnapshot? _lastHoverSnapshot;
    private HoverSnapshot? _contextHoverSnapshot;
    private PinnedCallout? _contextHitCallout;
    private PinnedCallout? _dragCallout;
    private Point _dragCalloutStartPt;
    private double _dragCalloutOrigOx, _dragCalloutOrigOy;

    // Current frame plot bounds for exact zoom/pan data-coordinate anchoring
    private Rect _framePlotRect = new(56, 36, 400, 240);
    private bool _frameHasDataBounds;
    private double _frameDataXMin, _frameDataXMax, _frameDataYMin, _frameDataYMax;
    private bool _frameHasRightDataBounds;
    private double _frameDataYMinR, _frameDataYMaxR;
    private string _frameAxisUnitSig = "";
    private Point? _snappedHoverAnchor;
    private bool _snappedHoverUseRightAxis;

    private MenuItem? _miPinCallout;
    private MenuItem? _miRemoveCallout;
    private MenuItem? _miClearCallouts;
    private Separator? _miCalloutSep;
    private MenuItem? _miCopy;
    private MenuItem? _miPng;
    private MenuItem? _miCsv;
    private bool _openedFromExportButton;

    private void BeginRenderFrame(double w, double h)
    {
        _framePlotRect = new Rect(56, 36, Math.Max(w - 76, 20), Math.Max(h - 78, 20));
        _frameHasDataBounds = false;
        _frameHasRightDataBounds = false;
        _frameAxisUnitSig = "";
        _snappedHoverAnchor = null;
        _snappedHoverUseRightAxis = false;
        if (!_forceLightExport)
            _lastHoverSnapshot = null;
    }

    private void SetFramePlotBounds(
        Rect plotRect,
        bool hasDataBounds = false,
        double xMin = 0,
        double xMax = 1,
        double yMin = 0,
        double yMax = 1,
        bool hasRightDataBounds = false,
        double yMinR = 0,
        double yMaxR = 1,
        string? axisUnitSig = null)
    {
        _framePlotRect = plotRect;
        _frameHasDataBounds = hasDataBounds && xMax > xMin && yMax > yMin;
        _frameDataXMin = xMin;
        _frameDataXMax = xMax;
        _frameDataYMin = yMin;
        _frameDataYMax = yMax;
        _frameHasRightDataBounds = hasRightDataBounds && yMaxR > yMinR;
        _frameDataYMinR = yMinR;
        _frameDataYMaxR = yMaxR;
        _frameAxisUnitSig = axisUnitSig ?? "";
    }

    private void RecordHoverSnapshot(double anchorX, double anchorY, List<(string Text, Color Color)> lines)
    {
        if (lines.Count == 0 || _forceLightExport) return;
        double ax = _snappedHoverAnchor?.X ?? anchorX;
        double ay = _snappedHoverAnchor?.Y ?? anchorY;

        double normX = _framePlotRect.Width > 1 ? Math.Clamp((ax - _framePlotRect.Left) / _framePlotRect.Width, 0.0, 1.0) : 0.5;
        double normY = _framePlotRect.Height > 1 ? Math.Clamp((ay - _framePlotRect.Top) / _framePlotRect.Height, 0.0, 1.0) : 0.5;

        bool useRight = _snappedHoverUseRightAxis && _frameHasRightDataBounds;
        double dataX = 0, dataY = 0;
        if (_frameHasDataBounds)
        {
            dataX = _frameDataXMin + normX * (_frameDataXMax - _frameDataXMin);
            double yLo = useRight ? _frameDataYMinR : _frameDataYMin;
            double yHi = useRight ? _frameDataYMaxR : _frameDataYMax;
            dataY = yLo + (1.0 - normY) * (yHi - yLo);
        }

        _lastHoverSnapshot = new HoverSnapshot
        {
            ChartMode = _mode,
            ContextKey = CalloutContextKey ?? "",
            AnchorX = ax,
            AnchorY = ay,
            NormX = normX,
            NormY = normY,
            HasDataCoords = _frameHasDataBounds,
            DataX = dataX,
            DataY = dataY,
            UseRightAxis = useRight,
            AxisUnitSig = _frameAxisUnitSig,
            Lines = lines.Select(l => (l.Text, l.Color)).ToList()
        };
    }

    private PinnedCallout? HitTestPinnedCallout(Point p)
    {
        for (int i = _pinnedCallouts.Count - 1; i >= 0; i--)
        {
            var c = _pinnedCallouts[i];
            if (MatchesActiveCalloutContext(c) && c.LastBubbleRect.Contains(p))
                return c;
        }
        return null;
    }

    private bool TryBeginCalloutDrag(Point p, int clickCount)
    {
        var hit = HitTestPinnedCallout(p);
        if (hit == null) return false;

        if (clickCount == 2)
        {
            _pinnedCallouts.Remove(hit);
            PinnedCalloutsChanged?.Invoke();
            UpdateInteractiveCursor(p);
            InvalidateVisual();
            return true;
        }

        _dragCallout = hit;
        _dragCalloutStartPt = p;
        if (!hit.LastBubbleRect.IsEmpty && hit.LastBubbleRect.Width > 0)
        {
            _dragCalloutOrigOx = hit.LastBubbleRect.Left - hit.LastAnchorPt.X;
            _dragCalloutOrigOy = hit.LastBubbleRect.Top - hit.LastAnchorPt.Y;
            hit.OffsetX = _dragCalloutOrigOx;
            hit.OffsetY = _dragCalloutOrigOy;
        }
        else
        {
            _dragCalloutOrigOx = hit.OffsetX;
            _dragCalloutOrigOy = hit.OffsetY;
        }
        // Bring dragged bubble to top Z-order
        _pinnedCallouts.Remove(hit);
        _pinnedCallouts.Add(hit);
        Cursor = Cursors.SizeAll;
        CaptureMouse();
        InvalidateVisual();
        return true;
    }

    private bool HandleCalloutDragMove(Point p)
    {
        if (_dragCallout == null) return false;
        double w = ActualWidth > 20 ? ActualWidth : _framePlotRect.Right + 20;
        double h = ActualHeight > 20 ? ActualHeight : _framePlotRect.Bottom + 20;
        double rawOx = _dragCalloutOrigOx + (p.X - _dragCalloutStartPt.X);
        double rawOy = _dragCalloutOrigOy + (p.Y - _dragCalloutStartPt.Y);
        if (_dragCallout.LastBoxSize.Width > 0 && _dragCallout.LastBoxSize.Height > 0)
        {
            double ax = _dragCallout.LastAnchorPt.X;
            double ay = _dragCallout.LastAnchorPt.Y;
            double minOx = 8.0 - ax;
            double maxOx = Math.Max(8.0, w - _dragCallout.LastBoxSize.Width - 8.0) - ax;
            double minOy = 8.0 - ay;
            double maxOy = Math.Max(8.0, h - _dragCallout.LastBoxSize.Height - 8.0) - ay;
            _dragCallout.OffsetX = Math.Clamp(rawOx, Math.Min(minOx, maxOx), Math.Max(minOx, maxOx));
            _dragCallout.OffsetY = Math.Clamp(rawOy, Math.Min(minOy, maxOy), Math.Max(minOy, maxOy));
        }
        else
        {
            _dragCallout.OffsetX = Math.Clamp(rawOx, -w, w);
            _dragCallout.OffsetY = Math.Clamp(rawOy, -h, h);
        }
        InvalidateVisual();
        return true;
    }

    private void EndCalloutDrag()
    {
        if (_dragCallout == null) return;
        bool moved = Math.Abs(_dragCallout.OffsetX - _dragCalloutOrigOx) > 0.5
            || Math.Abs(_dragCallout.OffsetY - _dragCalloutOrigOy) > 0.5;
        _dragCallout = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (Cursor == Cursors.SizeAll) Cursor = Cursors.Arrow;
        if (moved) PinnedCalloutsChanged?.Invoke();
    }

    private void ResetInteractiveTransientState()
    {
        if (_panPressed) EndPan();
        if (_dragCallout != null) EndCalloutDrag();
        _whatIfClickTimer.Stop();
        _pendingWhatIfClickMhz = null;
        _contextHoverSnapshot = null;
        _contextHitCallout = null;
    }

    private void SwitchChartMode(Mode nextMode, bool alwaysReset = true)
    {
        if (alwaysReset || _mode != nextMode)
            ResetInteractiveTransientState();
        _mode = nextMode;
    }

    private void CaptureRightClickContext(Point p)
    {
        _openedFromExportButton = false;
        if (ContextMenu is ContextMenu cm)
        {
            cm.ClearValue(ContextMenu.PlacementTargetProperty);
            cm.ClearValue(ContextMenu.PlacementProperty);
        }
        _contextHitCallout = HitTestPinnedCallout(p);
        string activeCtx = CalloutContextKey ?? "";
        _contextHoverSnapshot = _lastHoverSnapshot != null
            && _lastHoverSnapshot.ChartMode == _mode
            && string.Equals(_lastHoverSnapshot.ContextKey, activeCtx, StringComparison.Ordinal)
            ? _lastHoverSnapshot
            : null;
    }

    private void PinCurrentHoverAsCallout()
    {
        var snap = _contextHoverSnapshot ?? _lastHoverSnapshot;
        string activeCtx = CalloutContextKey ?? "";
        if (snap == null || snap.ChartMode != _mode || !string.Equals(snap.ContextKey, activeCtx, StringComparison.Ordinal) || snap.Lines.Count == 0) return;

        // Pick a smart default offset that stays inside plot bounds and avoids stacking directly atop prior bubbles
        double defaultOx = snap.NormX > 0.62 ? -210.0 : 26.0;
        double defaultOy = snap.NormY < 0.25 ? 24.0 : -54.0;
        int modeCount = _pinnedCallouts.Count(MatchesActiveCalloutContext);
        if (modeCount > 0)
            defaultOy += ((modeCount % 3) - 1) * 18.0;

        _pinnedCallouts.Add(new PinnedCallout
        {
            ChartMode = snap.ChartMode,
            ContextKey = snap.ContextKey,
            NormX = snap.NormX,
            NormY = snap.NormY,
            HasDataCoords = snap.HasDataCoords,
            DataX = snap.DataX,
            DataY = snap.DataY,
            UseRightAxis = snap.UseRightAxis,
            AxisUnitSig = snap.AxisUnitSig,
            OffsetX = defaultOx,
            OffsetY = defaultOy,
            Lines = snap.Lines.Select(l => (l.Text, l.Color)).ToList()
        });
        NotifyToast(Pick("已添加气泡说明（左键拖拽移动，双击或右键删除）", "Callout pinned (drag to move, double-click or right-click to remove)"));
        PinnedCalloutsChanged?.Invoke();
        InvalidateVisual();
    }

    public void ClearPinnedCallouts(bool currentModeOnly = false)
    {
        EndCalloutDrag();
        int before = _pinnedCallouts.Count;
        if (currentModeOnly)
            _pinnedCallouts.RemoveAll(MatchesActiveCalloutContext);
        else
            _pinnedCallouts.Clear();
        if (_pinnedCallouts.Count != before) PinnedCalloutsChanged?.Invoke();
        InvalidateVisual();
    }

    private Color AdaptCalloutLineColor(Color stored)
    {
        if (stored == LightInkPrimaryColor || stored == DarkInkPrimaryColor)
            return InkPrimaryColor;
        if (stored == LightInkMutedColor || stored == DarkInkMutedColor)
            return InkMutedColor;
        if (UseDarkPalette)
            return ThemeSeriesColor(stored);
        return (stored.R, stored.G, stored.B) switch
        {
            (0x38, 0xBD, 0xF8) => Color.FromRgb(0x02, 0x84, 0xC7),
            (0x34, 0xD3, 0x99) => Color.FromRgb(0x04, 0x78, 0x57),
            (0xFB, 0xBF, 0x24) => Color.FromRgb(0xB4, 0x53, 0x09),
            (0xF8, 0x71, 0x71) => Color.FromRgb(0xDC, 0x26, 0x26),
            (0xFB, 0x71, 0x85) => Color.FromRgb(0xBE, 0x12, 0x3C),
            (0xA7, 0x8B, 0xFA) => Color.FromRgb(0x7C, 0x3A, 0xED),
            (0x81, 0x8C, 0xF8) => Color.FromRgb(0x43, 0x38, 0xCA),
            (0xA5, 0xB4, 0xFC) => Color.FromRgb(0x37, 0x30, 0xA3),
            (0x2D, 0xD4, 0xBF) => Color.FromRgb(0x0D, 0x94, 0x88),
            (0x60, 0xA5, 0xFA) => Color.FromRgb(0x25, 0x63, 0xEB),
            (0xF4, 0x72, 0xB6) => Color.FromRgb(0xDB, 0x27, 0x77),
            (0xE2, 0xE8, 0xF0) => LightInkPrimaryColor,
            (0x94, 0xA3, 0xB8) => LightInkMutedColor,
            _ => stored
        };
    }

    private void RenderPinnedCallouts(DrawingContext dc, double w, double h)
    {
        if (_pinnedCallouts.Count == 0) return;
        var rect = _framePlotRect;

        foreach (var c in _pinnedCallouts)
        {
            if (!MatchesActiveCalloutContext(c) || c.Lines.Count == 0)
            {
                if (!_forceLightExport) c.LastBubbleRect = Rect.Empty;
                continue;
            }

            double ax, ay;
            if (c.HasDataCoords && _frameHasDataBounds)
            {
                if (c.UseRightAxis && !_frameHasRightDataBounds)
                {
                    if (!_forceLightExport) c.LastBubbleRect = Rect.Empty;
                    continue;
                }
                bool useRight = c.UseRightAxis && _frameHasRightDataBounds;
                double yLo = useRight ? _frameDataYMinR : _frameDataYMin;
                double yHi = useRight ? _frameDataYMaxR : _frameDataYMax;
                double nx = (c.DataX - _frameDataXMin) / Math.Max(_frameDataXMax - _frameDataXMin, 1e-18);
                double ny = 1.0 - (c.DataY - yLo) / Math.Max(yHi - yLo, 1e-18);
                if (nx < -0.04 || nx > 1.04 || ny < -0.04 || ny > 1.04)
                {
                    if (!_forceLightExport) c.LastBubbleRect = Rect.Empty;
                    continue;
                }
                ax = rect.Left + Math.Clamp(nx, 0.0, 1.0) * rect.Width;
                ay = rect.Top + Math.Clamp(ny, 0.0, 1.0) * rect.Height;
            }
            else
            {
                ax = rect.Left + c.NormX * rect.Width;
                ay = rect.Top + c.NormY * rect.Height;
            }

            // Pick accent highlight color from the first non-neutral semantic line (or RF sky accent)
            Color accentColor = UseDarkPalette ? Color.FromRgb(0x38, 0xBD, 0xF8) : Color.FromRgb(0x02, 0x84, 0xC7);
            foreach (var ln in c.Lines)
            {
                if (ln.Color != LightInkPrimaryColor && ln.Color != DarkInkPrimaryColor
                    && ln.Color != LightInkMutedColor && ln.Color != DarkInkMutedColor)
                {
                    accentColor = AdaptCalloutLineColor(ln.Color);
                    break;
                }
            }

            var fts = c.Lines.Select((l, idx) =>
                MakeText(l.Text, idx == 0 ? 11.0 : 10.5, GetBrush(AdaptCalloutLineColor(l.Color)), bold: idx == 0)).ToList();

            double boxW = fts.Max(f => f.Width) + 22.0;
            double boxH = fts.Sum(f => f.Height + 2.0) + 12.0;
            double bx = Math.Clamp(ax + c.OffsetX, 8.0, Math.Max(8.0, w - boxW - 8.0));
            double by = Math.Clamp(ay + c.OffsetY, 8.0, Math.Max(8.0, h - boxH - 8.0));
            var bubbleRect = new Rect(bx, by, boxW, boxH);
            if (!_forceLightExport)
            {
                c.LastAnchorPt = new Point(ax, ay);
                c.LastBoxSize = new Size(boxW, boxH);
                c.LastBubbleRect = bubbleRect;
            }

            // Connect anchor point to nearest point on bubble perimeter
            double edgeX = Math.Clamp(ax, bubbleRect.Left, bubbleRect.Right);
            double edgeY = Math.Clamp(ay, bubbleRect.Top, bubbleRect.Bottom);
            var leaderPen = GetPen(accentColor, 1.3, round: true);
            dc.DrawLine(leaderPen, new Point(ax, ay), new Point(edgeX, edgeY));

            // Anchor pin dot with crisp ring
            dc.DrawEllipse(GetBrush(accentColor), WhiteDotRingPen, new Point(ax, ay), 4.0, 4.0);

            // Callout bubble card with subtle left accent bar
            var borderPen = GetPen(accentColor, 1.15);
            dc.DrawRoundedRectangle(TooltipBgBrush, borderPen, bubbleRect, 8, 8);
            dc.DrawRoundedRectangle(GetBrush(accentColor), null, new Rect(bx + 1, by + 6, 3.0, Math.Max(boxH - 12, 8)), 1.5, 1.5);

            double ty = by + 6.0;
            foreach (var ft in fts)
            {
                dc.DrawText(ft, new Point(bx + 11.0, ty));
                ty += ft.Height + 2.0;
            }
        }
    }

    private void PopulateCalloutMenuItems(ContextMenu menu)
    {
        _miPinCallout = new MenuItem { Header = Pick("添加气泡说明", "Pin Callout") };
        _miPinCallout.Click += (_, _) => PinCurrentHoverAsCallout();

        _miRemoveCallout = new MenuItem { Header = Pick("删除气泡说明", "Remove Callout") };
        _miRemoveCallout.Click += (_, _) =>
        {
            if (_contextHitCallout != null)
            {
                _pinnedCallouts.Remove(_contextHitCallout);
                _contextHitCallout = null;
                PinnedCalloutsChanged?.Invoke();
                InvalidateVisual();
            }
        };

        _miClearCallouts = new MenuItem { Header = Pick("清除全部气泡", "Clear All Callouts") };
        _miClearCallouts.Click += (_, _) => ClearPinnedCallouts(currentModeOnly: true);

        _miCalloutSep = new Separator();

        menu.Items.Add(_miPinCallout);
        menu.Items.Add(_miRemoveCallout);
        menu.Items.Add(_miClearCallouts);
        menu.Items.Add(_miCalloutSep);
    }

    private void ConfigureContextMenuLifecycle(ContextMenu menu)
    {
        menu.Opened += (_, _) =>
        {
            bool hasChartData = _mode != Mode.None;
            if (_miResetZoom != null) _miResetZoom.Header = Pick("重置频率缩放", "Reset Frequency Zoom");
            if (_miCopy != null) { _miCopy.Header = Pick("复制高清图表", "Copy Hi-Res Chart"); _miCopy.IsEnabled = hasChartData; }
            if (_miPng != null) { _miPng.Header = Pick("导出 PNG 图片...", "Export PNG Image..."); _miPng.IsEnabled = hasChartData; }
            if (_miCsv != null) { _miCsv.Header = Pick("导出数据 CSV...", "Export Data CSV..."); _miCsv.IsEnabled = hasChartData; }
            if (_miRemoveCallout != null) _miRemoveCallout.Header = Pick("删除气泡说明", "Remove Callout");
            if (_openedFromExportButton)
            {
                if (_miPinCallout != null) _miPinCallout.Visibility = Visibility.Collapsed;
                if (_miRemoveCallout != null) _miRemoveCallout.Visibility = Visibility.Collapsed;
                if (_miClearCallouts != null) _miClearCallouts.Visibility = Visibility.Collapsed;
                if (_miCalloutSep != null) _miCalloutSep.Visibility = Visibility.Collapsed;
                if (_miResetZoom != null) _miResetZoom.Visibility = Visibility.Collapsed;
                if (_miResetZoomSep != null) _miResetZoomSep.Visibility = Visibility.Collapsed;
                return;
            }
            UpdateCalloutMenuVisibility();
            var vis = _mode is Mode.SpurSpectrum or Mode.Spur or Mode.WhatIf ? Visibility.Visible : Visibility.Collapsed;
            if (_miResetZoom != null) _miResetZoom.Visibility = vis;
            if (_miResetZoomSep != null) _miResetZoomSep.Visibility = vis;
        };
        menu.Closed += (_, _) =>
        {
            _openedFromExportButton = false;
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
            menu.ClearValue(ContextMenu.PlacementProperty);
        };
    }

    private void UpdateCalloutMenuVisibility()
    {
        int modeCnt = _pinnedCallouts.Count(MatchesActiveCalloutContext);
        bool hitBubble = _contextHitCallout != null;
        bool canPin = !hitBubble && _contextHoverSnapshot != null && _contextHoverSnapshot.Lines.Count > 0;

        if (_miPinCallout != null)
        {
            _miPinCallout.Visibility = !hitBubble ? Visibility.Visible : Visibility.Collapsed;
            _miPinCallout.IsEnabled = canPin;
            _miPinCallout.Header = Pick("添加气泡说明", "Pin Callout");
        }
        if (_miRemoveCallout != null)
            _miRemoveCallout.Visibility = hitBubble ? Visibility.Visible : Visibility.Collapsed;
        if (_miClearCallouts != null)
        {
            _miClearCallouts.Visibility = modeCnt > 0 ? Visibility.Visible : Visibility.Collapsed;
            _miClearCallouts.Header = Pick($"清除全部气泡 ({modeCnt})", $"Clear All Callouts ({modeCnt})");
        }
        if (_miCalloutSep != null)
            _miCalloutSep.Visibility = Visibility.Visible;
    }

    private static void ResolveLineChartXBounds(List<string> labels, out double xMin, out double xMax)
    {
        int n = labels.Count;
        if (n >= 2
            && double.TryParse(labels[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double v0)
            && double.TryParse(labels[n - 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double vN)
            && double.IsFinite(v0) && double.IsFinite(vN) && vN > v0)
        {
            int midIdx = n / 2;
            if (n == 2
                || (double.TryParse(labels[midIdx], NumberStyles.Float, CultureInfo.InvariantCulture, out double vMid)
                    && double.IsFinite(vMid)
                    && Math.Abs(vMid - (v0 + (vN - v0) * midIdx / (n - 1))) <= (vN - v0) * 0.02))
            {
                xMin = v0;
                xMax = vN;
                return;
            }
        }
        if (n == 1) { xMin = -0.5; xMax = 0.5; return; }
        xMin = 0.0;
        xMax = Math.Max(n - 1, 1);
    }
}
