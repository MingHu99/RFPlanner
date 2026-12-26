using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

/// <summary>
/// Vector multi-stage frequency allocation spectrum map for FreqPlanView:
/// renders one clean horizontal swimlane per active mixer (Per-Stage Adaptive or Shared Global Axis),
/// overlaying ONLY the extra back-propagated cascaded intermediate-stage images directly onto the
/// 1st mixer's RF input lane so no already-shown frequencies are duplicated.
/// </summary>
public sealed class FreqPlanMapCanvas : FrameworkElement
{
    public sealed class StageBandRow
    {
        public int ActiveOrdinal { get; init; }
        public required string Label { get; init; }
        public required string ModeShort { get; init; }
        public double FreqInMhz { get; init; }
        public double FreqOutMhz { get; init; }
        public double LoFreqMhz { get; init; }
        public double ImageFreqMhz { get; init; }
        public double BandwidthMhz { get; init; }
        public double? FilterStartMhz { get; init; }
        public double? FilterStopMhz { get; init; }
        public string? FilterLabel { get; init; }
        public bool FilterIsBandStop { get; init; }
        public bool IsUpConvert { get; init; }
        public double PreselectorRejDb { get; init; }
        public bool SidebandInverted { get; init; }
        public bool Highlighted { get; init; }
        public List<CascadedImageResponse> CascadedResponses { get; init; } = new();
    }

    private sealed class HoverLaneInfo
    {
        public Rect Bounds { get; init; }
        public required List<(string Text, Color Color)> Lines { get; init; }
    }

    private static readonly FontFamily UiFontFamily = new("Segoe UI, Microsoft YaHei UI");
    private static readonly Typeface UiTypeface = new(UiFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface UiBoldTypeface = new(UiFontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly DashStyle ImgDashStyle = CreateFrozenDash(3.0, 2.5);
    private static readonly DashStyle CascDashStyle = CreateFrozenDash(3.5, 2.0);
    private static readonly DashStyle FlowDashStyle = CreateFrozenDash(2.5, 2.5);
    private static readonly DashStyle FilterDashStyle = CreateFrozenDash(4.0, 3.0);
    private static readonly SolidColorBrush TipBgDark = FrozenBrush(Color.FromArgb(245, 24, 32, 46));
    private static readonly SolidColorBrush TipBgLight = FrozenBrush(Color.FromArgb(246, 255, 255, 255));

    private static DashStyle CreateFrozenDash(params double[] dashes)
    {
        var ds = new DashStyle(dashes, 0);
        ds.Freeze();
        return ds;
    }

    private sealed class CachedThemePens
    {
        public bool Dark;
        public Brush? Hairline, TextMuted, Danger, Warning, LoPurple, Accent, Success, FilterStroke;
        public required Pen GridPen, AxisPen, ImgDashPen, CascDashPen, LoPen, InPen, OutPen, FlowPen, FilterPen;
    }

    private CachedThemePens? _cachedPens;

    private List<StageBandRow> _rows = new();
    private FreqPlanAnalysis? _analysis;
    private FreqDisplayUnit _unit = FreqDisplayUnit.Mhz;
    private bool _perStageAutoScale = true;
    private bool _isTransmit;
    private Point? _hoverPt;
    private readonly List<HoverLaneInfo> _laneHitRegions = new();

    private const double GlobalLaneHeight = 72.0;
    private const double AdaptiveLaneHeight = 86.0;
    private double EffectiveLaneHeight => _perStageAutoScale ? AdaptiveLaneHeight : GlobalLaneHeight;

    public bool PerStageAutoScale
    {
        get => _perStageAutoScale;
        set
        {
            if (_perStageAutoScale == value) return;
            _perStageAutoScale = value;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    private bool _themeDirty;
    internal bool IsThemeDirty => _themeDirty;

    public FreqPlanMapCanvas()
    {
        SnapsToDevicePixels = true;
        ClipToBounds = true;
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
            if (_themeDirty && IsVisible) { _themeDirty = false; InvalidateVisual(); }
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _themeDirty) { _themeDirty = false; InvalidateVisual(); }
        };
        MouseMove += (_, e) => { _hoverPt = e.GetPosition(this); InvalidateVisual(); };
        MouseLeave += (_, _) => { _hoverPt = null; InvalidateVisual(); };
    }

    private void OnThemeChanged(AppThemeMode _)
    {
        if (IsVisible) { _themeDirty = false; InvalidateVisual(); }
        else _themeDirty = true;
    }

    public void UpdateData(List<StageBandRow> rows, FreqPlanAnalysis? analysis, FreqDisplayUnit unit, bool perStageAutoScale, bool isTransmit = false)
    {
        _rows = rows;
        _analysis = analysis;
        _unit = unit;
        _perStageAutoScale = perStageAutoScale;
        _isTransmit = isTransmit;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private List<CascadedImageResponse> GetExtraCascadedImages() =>
        _analysis?.Responses
            .Where(r => r.Kind is CascadedResponseKind.CascadedPrimaryImage or CascadedResponseKind.CascadedDoubleImage)
            .ToList()
        ?? new List<CascadedImageResponse>();

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 720.0 : Math.Max(availableSize.Width, 320.0);
        int laneCount = Math.Max(_rows.Count, 1);
        double bottomSpace = _perStageAutoScale ? 6.0 : 26.0;
        double desiredH = Math.Max(80.0, 4.0 + laneCount * EffectiveLaneHeight + bottomSpace);
        double h = double.IsInfinity(availableSize.Height) ? desiredH : Math.Max(availableSize.Height, desiredH);
        return new Size(w, h);
    }

    private Brush ResBrush(string key, Color fallback)
    {
        if (TryFindResource(key) is Brush b) return b;
        var s = new SolidColorBrush(fallback);
        s.Freeze();
        return s;
    }

    private static SolidColorBrush FrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen FrozenPen(Brush brush, double thickness, DashStyle? dash = null)
    {
        var p = new Pen(brush, thickness) { DashStyle = dash ?? DashStyles.Solid };
        if (p.CanFreeze) p.Freeze();
        return p;
    }

    private string FormatAxisTick(double mhz) => _unit == FreqDisplayUnit.Ghz
        ? (mhz * 0.001).ToString("0.##", CultureInfo.InvariantCulture)
        : (mhz >= 1000.0 ? mhz.ToString("0", CultureInfo.InvariantCulture) : mhz.ToString("0.#", CultureInfo.InvariantCulture));

    private string FormatBadgeFreq(double mhz) => _unit == FreqDisplayUnit.Ghz
        ? $"{mhz * 0.001:0.#####}G"
        : mhz < 1.0 ? $"{mhz * 1000.0:0.##}k" : $"{mhz:0.#}M";

    private string FormatTooltipFreq(double mhz) => _unit == FreqDisplayUnit.Ghz
        ? $"{mhz * 0.001:0.###} GHz"
        : $"{mhz:0.#} MHz";

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        _laneHitRegions.Clear();
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 60 || h < 60) return;

        bool dark = ThemeManager.IsDark;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var textPrimary = ResBrush("TextPrimaryBrush", Color.FromRgb(15, 23, 42));
        var textMuted = ResBrush("TextMutedBrush", Color.FromRgb(100, 116, 139));
        var hairline = ResBrush("HairlineBrush", Color.FromRgb(226, 232, 240));
        var subtleFill = ResBrush("GlassSubtleBrush", Color.FromRgb(241, 245, 249));
        var accent = ResBrush("AccentBrush", Color.FromRgb(2, 132, 199));
        var accentSoft = ResBrush("AccentSoftBrush", Color.FromRgb(224, 242, 254));
        var success = ResBrush("SuccessBrush", Color.FromRgb(5, 150, 105));
        var successSoft = ResBrush("SuccessSoftBrush", Color.FromRgb(236, 253, 245));
        var danger = ResBrush("DangerBrush", Color.FromRgb(220, 38, 38));
        var dangerSoft = ResBrush("DangerSoftBrush", Color.FromRgb(254, 242, 242));
        var warning = ResBrush("WarningBrush", Color.FromRgb(217, 119, 6));
        var warningSoft = ResBrush("WarningSoftBrush", dark ? Color.FromArgb(46, 245, 158, 11) : Color.FromRgb(254, 243, 199));
        var loPurple = ResBrush("ChartLoBrush", dark ? Color.FromRgb(167, 139, 250) : Color.FromRgb(124, 58, 237));

        FormattedText MakeText(string s, double size, Brush brush, bool bold = false) =>
            new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? UiBoldTypeface : UiTypeface, Math.Ceiling(size - 1e-6), brush, null, TextFormattingMode.Display, dpi);

        if (_rows.Count == 0)
        {
            var empty = MakeText(Pick("暂无启用的混频级", "No active mixer stages"), 12, textMuted);
            dc.DrawText(empty, new Point((w - empty.Width) * 0.5, (h - empty.Height) * 0.5));
            return;
        }

        var extraCascaded = GetExtraCascadedImages();

        // Compute global frequency domain [0, globalMax]
        double rawGlobalMax = 1000.0;
        foreach (var r in _rows)
        {
            double hb = r.BandwidthMhz * 0.5;
            rawGlobalMax = Math.Max(rawGlobalMax, r.FreqInMhz + hb);
            rawGlobalMax = Math.Max(rawGlobalMax, r.FreqOutMhz + hb);
            rawGlobalMax = Math.Max(rawGlobalMax, r.LoFreqMhz);
            rawGlobalMax = Math.Max(rawGlobalMax, r.ImageFreqMhz + hb);
        }
        foreach (var resp in extraCascaded)
            rawGlobalMax = Math.Max(rawGlobalMax, resp.InputFreqMhz + (_analysis?.BandwidthMhz ?? 0) * 0.5);

        double globalStep = NiceGridStep(rawGlobalMax * 1.12 / 5.0);
        double globalMax = Math.Max(Math.Ceiling(rawGlobalMax * 1.12 / globalStep) * globalStep, 100.0);

        double leftPad = Math.Clamp(w * 0.22, 118.0, 156.0);
        double rightPad = 20.0;
        double topPad = 2.0;
        double bottomPad = _perStageAutoScale ? 4.0 : 24.0;
        double plotW = Math.Max(w - leftPad - rightPad, 120.0);
        double plotH = Math.Max(h - topPad - bottomPad, 60.0);

        var filterStroke = ResBrush("ChartFilterStrokeBrush", dark ? Color.FromArgb(115, 56, 189, 248) : Color.FromArgb(100, 2, 132, 199));
        var pens = _cachedPens;
        if (pens == null || pens.Dark != dark
            || !ReferenceEquals(pens.Hairline, hairline) || !ReferenceEquals(pens.TextMuted, textMuted)
            || !ReferenceEquals(pens.Danger, danger) || !ReferenceEquals(pens.Warning, warning)
            || !ReferenceEquals(pens.LoPurple, loPurple) || !ReferenceEquals(pens.Accent, accent)
            || !ReferenceEquals(pens.Success, success) || !ReferenceEquals(pens.FilterStroke, filterStroke))
        {
            pens = new CachedThemePens
            {
                Dark = dark,
                Hairline = hairline,
                TextMuted = textMuted,
                Danger = danger,
                Warning = warning,
                LoPurple = loPurple,
                Accent = accent,
                Success = success,
                FilterStroke = filterStroke,
                GridPen = FrozenPen(hairline, 1.0),
                AxisPen = FrozenPen(textMuted, 1.0),
                ImgDashPen = FrozenPen(danger, 1.25, ImgDashStyle),
                CascDashPen = FrozenPen(warning, 1.35, CascDashStyle),
                LoPen = FrozenPen(loPurple, 1.8),
                InPen = FrozenPen(accent, 1.25),
                OutPen = FrozenPen(success, 1.25),
                FlowPen = FrozenPen(textMuted, 1.0, FlowDashStyle),
                FilterPen = FrozenPen(filterStroke, 1.0, FilterDashStyle)
            };
            _cachedPens = pens;
        }
        var gridPen = pens.GridPen;
        var axisPen = pens.AxisPen;
        var imgDashPen = pens.ImgDashPen;
        var cascDashPen = pens.CascDashPen;
        var loPen = pens.LoPen;
        var inPen = pens.InPen;
        var outPen = pens.OutPen;
        var flowPen = pens.FlowPen;
        var filterPen = pens.FilterPen;

        // Shared global gridlines & bottom X axis (only in Unified Axis mode)
        if (!_perStageAutoScale)
        {
            double GlobalToX(double mhz) => leftPad + Math.Clamp(mhz / globalMax, 0.0, 1.0) * plotW;
            dc.DrawLine(axisPen, new Point(leftPad, topPad + plotH), new Point(leftPad + plotW, topPad + plotH));
            int tickCount = Math.Max((int)Math.Round(globalMax / globalStep), 2);
            for (int t = 0; t <= tickCount; t++)
            {
                double f = t * globalStep;
                if (f > globalMax + 1e-6) break;
                double x = Math.Round(GlobalToX(f)) + 0.5;
                dc.DrawLine(gridPen, new Point(x, topPad), new Point(x, topPad + plotH));
                var lbl = MakeText(FormatAxisTick(f), 10, textMuted);
                double lx = Math.Clamp(x - lbl.Width * 0.5, leftPad, Math.Max(leftPad, leftPad + plotW - lbl.Width));
                dc.DrawText(lbl, new Point(lx, topPad + plotH + 5));
            }
            var unitLbl = MakeText(_unit == FreqDisplayUnit.Ghz ? Pick("频率 (GHz)", "Freq (GHz)") : Pick("频率 (MHz)", "Freq (MHz)"), 10, textMuted, bold: true);
            dc.DrawText(unitLbl, new Point(8, topPad + plotH + 5));
        }

        double laneH = Math.Min(Math.Max(plotH / _rows.Count, EffectiveLaneHeight - 2.0), 94.0);
        double startY = topPad;

        List<Rect> DrawResolvedLabels(List<(double AnchorX, FormattedText Text, Brush StrokeBrush)> items, double yText, double barEdgeY, bool isTop)
        {
            var placed = new List<Rect>(items.Count);
            if (items.Count == 0) return placed;
            items.Sort((a, b) => a.AnchorX.CompareTo(b.AnchorX));
            const double minGap = 8.0;
            double[] xs = new double[items.Count];
            for (int k = 0; k < items.Count; k++)
                xs[k] = Math.Clamp(items[k].AnchorX - items[k].Text.Width * 0.5, leftPad + 2, Math.Max(leftPad + 2, leftPad + plotW - items[k].Text.Width - 2));

            for (int k = 1; k < items.Count; k++)
            {
                double minX = xs[k - 1] + items[k - 1].Text.Width + minGap;
                if (xs[k] < minX) xs[k] = minX;
            }
            double rightEdge = leftPad + plotW - 2;
            double overflow = (xs[^1] + items[^1].Text.Width) - rightEdge;
            if (overflow > 0)
            {
                xs[^1] -= overflow;
                for (int k = items.Count - 2; k >= 0; k--)
                {
                    double maxX = xs[k + 1] - items[k].Text.Width - minGap;
                    if (xs[k] > maxX) xs[k] = maxX;
                }
                if (xs[0] < leftPad + 2)
                {
                    xs[0] = leftPad + 2;
                    for (int k = 1; k < items.Count; k++)
                    {
                        double minX = xs[k - 1] + items[k - 1].Text.Width + minGap;
                        if (xs[k] < minX) xs[k] = minX;
                    }
                }
            }

            for (int k = 0; k < items.Count; k++)
            {
                if (xs[k] + items[k].Text.Width <= leftPad + plotW + 2)
                {
                    var rect = new Rect(xs[k], yText, items[k].Text.Width, items[k].Text.Height);
                    placed.Add(rect);
                    double labelCx = xs[k] + items[k].Text.Width * 0.5;
                    if (Math.Abs(labelCx - items[k].AnchorX) > 10.0)
                    {
                        var leaderBrush = items[k].StrokeBrush is SolidColorBrush scb
                            ? FrozenBrush(Color.FromArgb(120, scb.Color.R, scb.Color.G, scb.Color.B))
                            : textMuted;
                        var leaderPen = FrozenPen(leaderBrush, 0.9);
                        double ly = isTop ? yText + items[k].Text.Height : yText;
                        dc.DrawLine(leaderPen, new Point(labelCx, ly), new Point(items[k].AnchorX, barEdgeY));
                    }
                    dc.DrawText(items[k].Text, new Point(xs[k], yText));
                }
            }
            return placed;
        }

        void DrawPerLaneMiniAxis(double laneTop, double laneHeight, double laneMinMhz, double laneMaxMhz)
        {
            double yAxis = Math.Round(laneTop + laneHeight - 16.5) + 0.5;
            dc.DrawLine(gridPen, new Point(leftPad, yAxis), new Point(leftPad + plotW, yAxis));
            double span = Math.Max(laneMaxMhz - laneMinMhz, 10.0);
            double step = NiceGridStep(span / 5.0);
            double firstTick = Math.Ceiling(laneMinMhz / step) * step;
            double prevR = double.NegativeInfinity;
            for (double f = firstTick; f <= laneMaxMhz + 1e-6; f += step)
            {
                double x = leftPad + Math.Clamp((f - laneMinMhz) / span, 0.0, 1.0) * plotW;
                dc.DrawLine(gridPen, new Point(Math.Round(x) + 0.5, yAxis - 2.5), new Point(Math.Round(x) + 0.5, yAxis + 1.5));
                var ft = MakeText(FormatAxisTick(f), 10.0, textMuted);
                double lx = Math.Clamp(x - ft.Width * 0.5, leftPad, Math.Max(leftPad, leftPad + plotW - ft.Width));
                if (lx >= prevR + 10.0)
                {
                    dc.DrawText(ft, new Point(lx, yAxis + 1.5));
                    prevR = lx + ft.Width;
                }
            }
        }

        var filterFill = ResBrush("ChartFilterFillBrush", dark ? Color.FromArgb(42, 34, 211, 238) : Color.FromArgb(31, 8, 145, 178));

        // Render one clean lane per active mixer; overlay extra cascaded responses on Lane 0 (RX input) or last lane (TX output)
        bool isTxMap = _isTransmit || (_rows.Count > 0 && _rows[^1].IsUpConvert);
        int cascadedLaneIdx = isTxMap ? _rows.Count - 1 : 0;
        for (int i = 0; i < _rows.Count; i++)
        {
            var r = _rows[i];
            double y0 = startY + i * laneH;
            double barH = Math.Min(laneH - (_perStageAutoScale ? 56.0 : 44.0), 16.0);
            barH = Math.Max(barH, 12.0);
            double barY = _perStageAutoScale
                ? y0 + 21.0
                : y0 + Math.Max(26.0, (laneH - barH) * 0.5 - 1.0);
            double yTopLabel = barY - 16.5;
            double yBotLabel = barY + barH + 3.5;

            var bgRect = new Rect(4, y0 + 2, leftPad + plotW - 4, laneH - 4);
            if (i % 2 == 1 || r.Highlighted)
                dc.DrawRoundedRectangle(r.Highlighted ? accentSoft : subtleFill, null, bgRect, 6, 6);
            if (i > 0)
                dc.DrawLine(gridPen, new Point(8, Math.Round(y0) + 0.5), new Point(leftPad + plotW, Math.Round(y0) + 0.5));

            double laneMin = 0.0;
            double laneMax = globalMax;
            if (_perStageAutoScale)
            {
                double hbRaw = r.BandwidthMhz * 0.5;
                var pts = new List<double> { Math.Max(r.FreqInMhz - hbRaw, 0), r.FreqInMhz + hbRaw, Math.Max(r.FreqOutMhz - hbRaw, 0), r.FreqOutMhz + hbRaw, r.LoFreqMhz };
                if (r.ImageFreqMhz > 0.1) { pts.Add(Math.Max(r.ImageFreqMhz - hbRaw, 0)); pts.Add(r.ImageFreqMhz + hbRaw); }
                if (r.FilterStartMhz.HasValue) pts.Add(r.FilterStartMhz.Value);
                if (r.FilterStopMhz.HasValue && r.FilterStopMhz.Value < 1e6) pts.Add(r.FilterStopMhz.Value);
                if (i == cascadedLaneIdx)
                {
                    foreach (var ci in extraCascaded)
                    {
                        pts.Add(Math.Max(ci.InputFreqMhz - hbRaw, 0));
                        pts.Add(ci.InputFreqMhz + hbRaw);
                    }
                }
                double rawMin = pts.Min();
                double rawMax = Math.Max(pts.Max(), 50.0);
                // Smart ROI auto-zoom: avoid wasting left half of lane from 0 MHz when band starts high
                if (rawMin > rawMax * 0.30 && rawMax - rawMin > 50.0)
                {
                    double pad = Math.Max((rawMax - rawMin) * 0.14, 100.0);
                    double step = NiceGridStep((rawMax - rawMin + 2 * pad) / 5.0);
                    laneMin = Math.Max(0.0, Math.Floor((rawMin - pad) / step) * step);
                    laneMax = Math.Max(laneMin + step, Math.Ceiling((rawMax + pad) / step) * step);
                }
                else
                {
                    double localStep = NiceGridStep(rawMax * 1.15 / 5.0);
                    laneMin = 0.0;
                    laneMax = Math.Max(Math.Ceiling(rawMax * 1.15 / localStep) * localStep, 50.0);
                }
                DrawPerLaneMiniAxis(y0, laneH, laneMin, laneMax);
            }
            double laneSpan = Math.Max(laneMax - laneMin, 10.0);
            double FreqToX(double mhz) => leftPad + Math.Clamp((mhz - laneMin) / laneSpan, 0.0, 1.0) * plotW;

            // Optional upstream BPF/SFB passband shading behind lane bars ONLY (strictly [barY-3, barY+barH+3] so it NEVER crosses top/bottom labels!)
            double? pendingFilterX1 = null;
            double? pendingFilterX2 = null;
            if (r.FilterStartMhz.HasValue || r.FilterStopMhz.HasValue)
            {
                double f1 = Math.Max(r.FilterStartMhz ?? laneMin, laneMin);
                double f2 = Math.Min(r.FilterStopMhz ?? laneMax, laneMax);
                if (f2 > f1)
                {
                    double fx1 = FreqToX(f1);
                    double fx2 = FreqToX(f2);
                    double fw = Math.Max(fx2 - fx1, 4.0);
                    var filtRect = new Rect(fx1, barY - 3.0, fw, barH + 6.0);
                    dc.DrawRoundedRectangle(r.FilterIsBandStop ? warningSoft : filterFill, r.FilterIsBandStop ? cascDashPen : filterPen, filtRect, 4, 4);
                    pendingFilterX1 = fx1;
                    pendingFilterX2 = fx1 + fw;
                }
            }

            var nameTxt = MakeText(r.Label, 11, textPrimary, bold: true);
            nameTxt.MaxTextWidth = leftPad - 18;
            nameTxt.Trimming = TextTrimming.CharacterEllipsis;
            nameTxt.MaxLineCount = 1;
            dc.DrawText(nameTxt, new Point(10, barY - 3));

            string subLine = r.SidebandInverted
                ? Pick($"{r.ModeShort} · ⚠ 边带反转", $"{r.ModeShort} · ⚠ Inverted")
                : (_perStageAutoScale ? $"{r.ModeShort} · {FormatBadgeFreq(laneMin)}~{FormatBadgeFreq(laneMax)}" : r.ModeShort);
            var subTxt = MakeText(subLine, 10.0, r.SidebandInverted ? warning : textMuted);
            subTxt.MaxTextWidth = leftPad - 18;
            subTxt.Trimming = TextTrimming.CharacterEllipsis;
            subTxt.MaxLineCount = 1;
            dc.DrawText(subTxt, new Point(10, barY + 13));

            double hb = Math.Max(r.BandwidthMhz * 0.5, laneMax * 0.004);
            var topLabels = new List<(double AnchorX, FormattedText Text, Brush StrokeBrush)>();
            var bottomLabels = new List<(double AnchorX, FormattedText Text, Brush StrokeBrush)>();

            // When adjacent markers (e.g., S16 3600/4000/4400 MHz on a 0..20000 MHz global axis) sit within 12 px,
            // slim down minimum bar width so adjacent glyphs stay visually distinct instead of mashing together.
            double xInProbe = FreqToX(r.FreqInMhz);
            double xLoProbe = FreqToX(r.LoFreqMhz);
            double xImgProbe = r.ImageFreqMhz > 0.1 ? FreqToX(r.ImageFreqMhz) : double.NaN;
            bool tightlyPacked = Math.Abs(xInProbe - xLoProbe) < 12.0
                || (!double.IsNaN(xImgProbe) && (Math.Abs(xImgProbe - xLoProbe) < 12.0 || Math.Abs(xImgProbe - xInProbe) < 12.0));
            double minHalfW = tightlyPacked ? 2.25 : 4.0;

            void DrawBand(double centerMhz, Brush fill, Pen stroke, string tag, bool placeBottom = false)
            {
                double x1 = FreqToX(Math.Max(centerMhz - hb, 0.0));
                double x2 = FreqToX(centerMhz + hb);
                if (x2 - x1 < minHalfW * 2.0)
                {
                    double cx = FreqToX(centerMhz);
                    x1 = Math.Max(leftPad, cx - minHalfW);
                    x2 = Math.Min(leftPad + plotW, cx + minHalfW);
                }
                dc.DrawRoundedRectangle(fill, stroke, new Rect(x1, barY, Math.Max(x2 - x1, 4.5), barH), 2.5, 2.5);
                var lbl = MakeText(tag, 10.0, stroke.Brush, bold: true);
                double anchorX = 0.5 * (x1 + x2);
                if (placeBottom) bottomLabels.Add((anchorX, lbl, stroke.Brush));
                else topLabels.Add((anchorX, lbl, stroke.Brush));
            }

            // On the system-port mixer lane (1st mixer for RX input, last mixer for TX RF output), overlay extra cascaded images
            if (i == cascadedLaneIdx && extraCascaded.Count > 0)
            {
                foreach (var ci in extraCascaded)
                {
                    string tag = ci.OverlapsSystemInputBand
                        ? $"⚠{ci.ShortTag} {FormatBadgeFreq(ci.InputFreqMhz)}"
                        : $"{ci.ShortTag} {FormatBadgeFreq(ci.InputFreqMhz)}";
                    DrawBand(ci.InputFreqMhz,
                        ci.OverlapsSystemInputBand ? dangerSoft : warningSoft,
                        ci.OverlapsSystemInputBand ? imgDashPen : cascDashPen,
                        tag,
                        placeBottom: true);
                }
            }

            // 1. Local Image band
            if (r.ImageFreqMhz > 1e-4)
                DrawBand(r.ImageFreqMhz, dangerSoft, imgDashPen, Pick($"镜像 {FormatBadgeFreq(r.ImageFreqMhz)}", $"Img {FormatBadgeFreq(r.ImageFreqMhz)}"));

            // 2. Input RF/IF passband
            DrawBand(r.FreqInMhz, accentSoft, inPen, Pick($"入 {FormatBadgeFreq(r.FreqInMhz)}", $"In {FormatBadgeFreq(r.FreqInMhz)}"));

            // 3. Output IF/RF passband
            DrawBand(r.FreqOutMhz, successSoft, outPen, Pick($"出 {FormatBadgeFreq(r.FreqOutMhz)}", $"Out {FormatBadgeFreq(r.FreqOutMhz)}"));

            // 4. Conversion arrow connecting Input -> Output along centerline
            double xInC = FreqToX(r.FreqInMhz);
            double xOutC = FreqToX(r.FreqOutMhz);
            if (Math.Abs(xOutC - xInC) > 22.0)
            {
                double dir = xOutC > xInC ? 1.0 : -1.0;
                double ax1 = xInC + dir * 7.0;
                double ax2 = xOutC - dir * 7.0;
                double ay = barY + barH * 0.5;
                dc.DrawLine(flowPen, new Point(ax1, ay), new Point(ax2, ay));
                dc.DrawLine(flowPen, new Point(ax2, ay), new Point(ax2 - dir * 4.5, ay - 3.0));
                dc.DrawLine(flowPen, new Point(ax2, ay), new Point(ax2 - dir * 4.5, ay + 3.0));
            }

            // 5. LO vertical tone needle + cap dot
            double xLo = Math.Round(FreqToX(r.LoFreqMhz)) + 0.5;
            dc.DrawLine(loPen, new Point(xLo, barY - 2), new Point(xLo, barY + barH + 2));
            dc.DrawEllipse(loPurple, null, new Point(xLo, barY - 2), 2.5, 2.5);
            bottomLabels.Add((xLo, MakeText($"LO {FormatBadgeFreq(r.LoFreqMhz)}", 10.0, loPurple, bold: true), loPurple));

            var placedTop = DrawResolvedLabels(topLabels, yTopLabel, barY - 1.5, isTop: true);
            var placedBot = DrawResolvedLabels(bottomLabels, yBotLabel, barY + barH + 1.5, isTop: false);

            // Draw optional upstream filter name badge ONLY in a collision-free slot (never overlaps top/bottom labels!)
            if (pendingFilterX1 is double fx1Val && pendingFilterX2 is double fx2Val
                && !string.IsNullOrEmpty(r.FilterLabel) && fx2Val - fx1Val >= 46.0)
            {
                var fl = MakeText(r.FilterLabel, 10.0, filterStroke);
                fl.MaxTextWidth = Math.Max(fx2Val - fx1Val - 6.0, 20.0);
                fl.MaxLineCount = 1;
                fl.Trimming = TextTrimming.CharacterEllipsis;
                double bw = Math.Min(fl.Width, fl.MaxTextWidth);

                static bool CollidesAny(Rect cand, List<Rect> others)
                {
                    var padded = new Rect(cand.X - 5.0, cand.Y - 1.0, cand.Width + 10.0, cand.Height + 2.0);
                    foreach (var o in others)
                        if (padded.IntersectsWith(o)) return true;
                    return false;
                }

                var candTopL = new Rect(fx1Val + 3.0, yTopLabel, bw, fl.Height);
                var candTopR = new Rect(fx2Val - bw - 3.0, yTopLabel, bw, fl.Height);
                var candBotL = new Rect(fx1Val + 3.0, yBotLabel, bw, fl.Height);
                if (!CollidesAny(candTopL, placedTop))
                    dc.DrawText(fl, candTopL.TopLeft);
                else if (!CollidesAny(candTopR, placedTop))
                    dc.DrawText(fl, candTopR.TopLeft);
                else if (!CollidesAny(candBotL, placedBot))
                    dc.DrawText(fl, candBotL.TopLeft);
            }

            // Register hover tooltip lines (pure stage data + extra cascaded image paths, dark-mode contrast safe)
            Color inkPri = dark ? Color.FromRgb(241, 245, 249) : Color.FromRgb(15, 23, 42);
            Color tipAccent = RfChartCanvas.AdaptSeriesColor(Color.FromRgb(2, 132, 199), dark);
            Color tipDanger = RfChartCanvas.AdaptSeriesColor(Color.FromRgb(220, 38, 38), dark);
            Color tipWarn = RfChartCanvas.AdaptSeriesColor(Color.FromRgb(217, 119, 6), dark);
            Color tipFilter = dark ? Color.FromRgb(34, 211, 238) : Color.FromRgb(8, 145, 178);
            string filtSideWord = r.IsUpConvert ? Pick("后级", "Post-mixer ") : Pick("前级", "Preselector ");
            string filtRoleWord = r.FilterIsBandStop ? Pick("陷波阻带", "Notch Stopband") : Pick("滤波通带", "Filter Passband");
            var tipLines = new List<(string Text, Color Color)>
            {
                ($"{r.Label} ({r.ModeShort})", inkPri),
                (Pick($"输入 {FormatTooltipFreq(r.FreqInMhz)}  ·  LO {FormatTooltipFreq(r.LoFreqMhz)}  ·  输出 {FormatTooltipFreq(r.FreqOutMhz)}", $"In {FormatTooltipFreq(r.FreqInMhz)}  ·  LO {FormatTooltipFreq(r.LoFreqMhz)}  ·  Out {FormatTooltipFreq(r.FreqOutMhz)}"), tipAccent),
                (r.PreselectorRejDb > 0.1
                    ? Pick($"本级镜像: {FormatTooltipFreq(r.ImageFreqMhz)}  ·  {(r.IsUpConvert ? "后级镜像抑" : "前级预选抑")} {r.PreselectorRejDb:F0} dB", $"Local Image: {FormatTooltipFreq(r.ImageFreqMhz)}  ·  {(r.IsUpConvert ? "Post-filter Rej" : "Preselector Rej")} {r.PreselectorRejDb:F0} dB")
                    : Pick($"本级镜像: {FormatTooltipFreq(r.ImageFreqMhz)}  ·  {(r.IsUpConvert ? "后级无镜像滤波" : "前级无预选滤波")}", $"Local Image: {FormatTooltipFreq(r.ImageFreqMhz)}  ·  {(r.IsUpConvert ? "No Post-Filter" : "No Preselector")}"), tipDanger)
            };
            if (!string.IsNullOrEmpty(r.FilterLabel))
                tipLines.Add(($"{filtSideWord}{filtRoleWord}: {r.FilterLabel}", r.FilterIsBandStop ? tipWarn : tipFilter));
            var laneExtras = i == cascadedLaneIdx
                ? extraCascaded
                : r.CascadedResponses.Where(c => c.Kind is CascadedResponseKind.CascadedPrimaryImage or CascadedResponseKind.CascadedDoubleImage).ToList();
            foreach (var cr in laneExtras)
            {
                Color c = cr.OverlapsSystemInputBand ? tipDanger : tipWarn;
                string warn = cr.OverlapsSystemInputBand
                    ? (isTxMap ? Pick(" [⚠落入输出通带]", " [⚠ In Output Band]") : Pick(" [⚠落入输入通带]", " [⚠ In Input Band]"))
                    : "";
                string fml = string.IsNullOrEmpty(cr.SymbolicFormula) ? "" : $" ({cr.SymbolicFormula})";
                tipLines.Add(($"{cr.ShortTag}{fml} = {FormatTooltipFreq(cr.InputFreqMhz)}{warn}: {cr.PathFormula}", c));
            }
            _laneHitRegions.Add(new HoverLaneInfo { Bounds = bgRect, Lines = tipLines });
        }

        // Draw crisp glass hover tooltip when hovering over a lane (never clips past canvas height)
        if (_hoverPt is Point hp)
        {
            var hit = _laneHitRegions.FirstOrDefault(r => r.Bounds.Contains(hp));
            if (hit != null && hit.Lines.Count > 0)
            {
                var allFts = hit.Lines.Select((l, idx) => MakeText(l.Text, idx == 0 ? 10.8 : 10.0, FrozenBrush(l.Color), bold: idx == 0)).ToList();
                double maxTipH = Math.Max(h - 10, 44);
                var fts = new List<FormattedText>(allFts.Count);
                double usedH = 12;
                double reserveMoreH = 18.0;
                for (int li = 0; li < allFts.Count; li++)
                {
                    double lineH = allFts[li].Height + 2;
                    bool hasRemainingAfter = li + 1 < allFts.Count;
                    if (fts.Count > 0 && usedH + lineH + (hasRemainingAfter ? reserveMoreH : 0.0) > maxTipH)
                    {
                        fts.Add(MakeText(Pick($"… 其余 {allFts.Count - li} 项请点击「级联镜像明细」查看", $"… +{allFts.Count - li} more (see Images tab)"), 10.0, textMuted));
                        break;
                    }
                    fts.Add(allFts[li]);
                    usedH += lineH;
                }
                double boxW = Math.Min(fts.Max(f => f.Width) + 20, w - 20);
                double boxH = Math.Min(fts.Sum(f => f.Height + 2) + 12, Math.Max(h - 8, 36));
                double bx = hp.X + 16;
                if (bx + boxW > w - 8) bx = hp.X - boxW - 16;
                bx = Math.Max(8, bx);
                double by = Math.Clamp(hp.Y - boxH * 0.5, 4, Math.Max(4, h - boxH - 4));

                var tipBg = dark ? TipBgDark : TipBgLight;
                var tipBd = gridPen;
                dc.DrawRoundedRectangle(tipBg, tipBd, new Rect(bx, by, boxW, boxH), 8, 8);
                double ty = by + 6;
                foreach (var ft in fts)
                {
                    if (ty + ft.Height > by + boxH - 2) break;
                    ft.MaxTextWidth = boxW - 20;
                    ft.MaxLineCount = 1;
                    ft.Trimming = TextTrimming.CharacterEllipsis;
                    dc.DrawText(ft, new Point(bx + 10, ty));
                    ty += ft.Height + 2;
                }
            }
        }
    }

    private static double NiceGridStep(double rough)
    {
        if (rough <= 0 || !double.IsFinite(rough)) return 100.0;
        double exp = Math.Pow(10.0, Math.Floor(Math.Log10(rough)));
        double frac = rough / exp;
        double nice = frac <= 1.0 ? 1.0 : frac <= 2.0 ? 2.0 : frac <= 5.0 ? 5.0 : 10.0;
        return nice * exp;
    }
}
