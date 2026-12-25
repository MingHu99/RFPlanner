using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RFPlanner.App.Helpers;

namespace RFPlanner.App.Controls;

/// <summary>
/// Vector overlay drawn behind the wrapped stage cards in CascadeView.
/// Renders crisp RF signal wires, port pads, directional arrowheads between stages on the same row,
/// and smooth orthogonal S-turn return traces across wrapped rows so every cascade link is unmistakable.
/// </summary>
public sealed class ChainConnectorOverlay : FrameworkElement
{
    private static readonly SolidColorBrush LightNormalBrush = UiHelpers.FreezeBrush(0x5B, 0x87, 0xB3);
    private static readonly SolidColorBrush LightActiveBrush = UiHelpers.FreezeBrush(0x02, 0x84, 0xC7);
    private static readonly SolidColorBrush LightBypassBrush = UiHelpers.FreezeBrush(0x94, 0xA3, 0xB8);
    private static readonly SolidColorBrush LightBadgeBgBrush = UiHelpers.FreezeBrush(0xE8, 0xF0, 0xF7, 0xFF);
    private static readonly SolidColorBrush LightBadgeBorderBrush = UiHelpers.FreezeBrush(0xBA, 0xDB, 0xF7);

    private static readonly SolidColorBrush DarkNormalBrush = UiHelpers.FreezeBrush(0x4E, 0x67, 0x85);
    private static readonly SolidColorBrush DarkActiveBrush = UiHelpers.FreezeBrush(0x38, 0xBD, 0xF8);
    private static readonly SolidColorBrush DarkBypassBrush = UiHelpers.FreezeBrush(0x47, 0x55, 0x69);
    private static readonly SolidColorBrush DarkBadgeBgBrush = UiHelpers.FreezeBrush(0xEC, 0x17, 0x22, 0x33);
    private static readonly SolidColorBrush DarkBadgeBorderBrush = UiHelpers.FreezeBrush(0x1E, 0x5B, 0x88);

    private static readonly Pen LightNormalPen = FreezePen(LightNormalBrush, 1.75, dashed: false);
    private static readonly Pen LightActivePen = FreezePen(LightActiveBrush, 2.2, dashed: false);
    private static readonly Pen LightBypassPen = FreezePen(LightBypassBrush, 1.5, dashed: true);
    private static readonly Pen LightBadgeBorderPen = FreezePen(LightBadgeBorderBrush, 1.0, dashed: false);

    private static readonly Pen DarkNormalPen = FreezePen(DarkNormalBrush, 1.75, dashed: false);
    private static readonly Pen DarkActivePen = FreezePen(DarkActiveBrush, 2.2, dashed: false);
    private static readonly Pen DarkBypassPen = FreezePen(DarkBypassBrush, 1.5, dashed: true);
    private static readonly Pen DarkBadgeBorderPen = FreezePen(DarkBadgeBorderBrush, 1.0, dashed: false);

    private static SolidColorBrush NormalBrush => ThemeManager.IsDark ? DarkNormalBrush : LightNormalBrush;
    private static SolidColorBrush ActiveBrush => ThemeManager.IsDark ? DarkActiveBrush : LightActiveBrush;
    private static SolidColorBrush BypassBrush => ThemeManager.IsDark ? DarkBypassBrush : LightBypassBrush;
    private static SolidColorBrush BadgeBgBrush => ThemeManager.IsDark ? DarkBadgeBgBrush : LightBadgeBgBrush;
    private static Pen NormalPen => ThemeManager.IsDark ? DarkNormalPen : LightNormalPen;
    private static Pen ActivePen => ThemeManager.IsDark ? DarkActivePen : LightActivePen;
    private static Pen BypassPen => ThemeManager.IsDark ? DarkBypassPen : LightBypassPen;
    private static Pen BadgeBorderPen => ThemeManager.IsDark ? DarkBadgeBorderPen : LightBadgeBorderPen;

    private static readonly Typeface TagFont = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private Panel? _cardsPanel;
    private int _selectedIndex = -1;
    private IReadOnlyList<bool>? _bypassedFlags;
    private string _inTag = "RF";
    private string _outTag = "OUT";

    private bool _themeDirty;
    internal bool IsThemeDirty => _themeDirty;

    public ChainConnectorOverlay()
    {
        IsHitTestVisible = false;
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
    }

    private void OnThemeChanged(AppThemeMode _)
    {
        if (IsVisible) { _themeDirty = false; InvalidateVisual(); }
        else _themeDirty = true;
    }

    public void Bind(Panel cardsPanel, int selectedIndex, IReadOnlyList<bool>? bypassedFlags, bool isTransmit, bool hasActiveMixer)
    {
        _cardsPanel = cardsPanel;
        _selectedIndex = selectedIndex;
        _bypassedFlags = bypassedFlags;
        (_inTag, _outTag) = ResolvePortTags(isTransmit, hasActiveMixer);
        InvalidateVisual();
    }

    public void UpdateState(int selectedIndex, IReadOnlyList<bool>? bypassedFlags, bool isTransmit, bool hasActiveMixer)
    {
        _selectedIndex = selectedIndex;
        _bypassedFlags = bypassedFlags;
        (_inTag, _outTag) = ResolvePortTags(isTransmit, hasActiveMixer);
        InvalidateVisual();
    }

    private static (string InTag, string OutTag) ResolvePortTags(bool isTransmit, bool hasActiveMixer)
    {
        if (isTransmit)
            return hasActiveMixer ? ("IF", "RF") : ("IN", "OUT");
        return hasActiveMixer ? ("RF", "IF") : ("RF", "OUT");
    }

    private static Pen FreezePen(Brush brush, double thickness, bool dashed)
    {
        var p = new Pen(brush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        if (dashed)
            p.DashStyle = new DashStyle(new[] { 4.0, 3.0 }, 0.0);
        p.Freeze();
        return p;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_cardsPanel == null || _cardsPanel.Children.Count == 0) return;

        Vector panelOffset = VisualTreeHelper.GetOffset(_cardsPanel);
        int count = _cardsPanel.Children.Count;
        var rects = new List<Rect>(count);

        for (int i = 0; i < count; i++)
        {
            if (_cardsPanel.Children[i] is not FrameworkElement child) continue;
            Size sz = child.RenderSize;
            if (sz.Width <= 1.0 || sz.Height <= 1.0) return;
            Vector off = VisualTreeHelper.GetOffset(child);
            rects.Add(new Rect(panelOffset.X + off.X, panelOffset.Y + off.Y, sz.Width, sz.Height));
        }
        if (rects.Count == 0) return;

        bool IsBypassed(int idx) => _bypassedFlags != null && idx >= 0 && idx < _bypassedFlags.Count && _bypassedFlags[idx];
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // 1. Input port stub into S1
        {
            Rect r0 = rects[0];
            double midY = r0.Top + r0.Height * 0.5;
            double x0 = Math.Max(3.0, r0.Left - 17.0);
            double x1 = r0.Left - 0.5;
            bool byp = IsBypassed(0);
            bool act = _selectedIndex == 0;
            var pen = byp ? BypassPen : (act ? ActivePen : NormalPen);
            var br = byp ? BypassBrush : (act ? ActiveBrush : NormalBrush);

            dc.DrawLine(pen, new Point(x0, midY), new Point(x1 - 4.0, midY));
            DrawArrowRight(dc, br, x1, midY, 5.6, 3.4);
            DrawPortBadge(dc, _inTag, Math.Max(2.0, r0.Left - 21.0), midY - 18.0, dpi);
        }

        // 2. Inter-stage links: S[i] -> S[i+1]
        for (int i = 0; i + 1 < rects.Count; i++)
        {
            Rect a = rects[i];
            Rect b = rects[i + 1];
            double midYA = a.Top + a.Height * 0.5;
            double midYB = b.Top + b.Height * 0.5;

            bool byp = IsBypassed(i) || IsBypassed(i + 1);
            bool act = i == _selectedIndex || i + 1 == _selectedIndex;
            Pen pen = byp ? BypassPen : (act ? ActivePen : NormalPen);
            Brush fill = byp ? BypassBrush : (act ? ActiveBrush : NormalBrush);

            bool sameRow = Math.Abs(a.Top - b.Top) < Math.Min(a.Height, b.Height) * 0.45 && b.Left > a.Right - 2.0;

            if (sameRow)
            {
                double xStart = a.Right;
                double xEnd = b.Left - 0.5;
                if (xEnd > xStart + 2.0)
                {
                    dc.DrawLine(pen, new Point(xStart, midYA), new Point(Math.Max(xStart, xEnd - 4.5), midYB));
                    DrawArrowRight(dc, fill, xEnd, midYB, 5.8, 3.5);
                }
            }
            else
            {
                // Clean orthogonal wrap-around bus from right of Row r -> inter-row gutter -> left of Row r+1
                double xRight = a.Right + 10.0;
                double xLeft = Math.Max(5.0, b.Left - 12.0);
                double yMid = (a.Bottom + b.Top) * 0.5;
                double r = Math.Min(4.0, Math.Max(2.0, Math.Min(Math.Abs(yMid - midYA) * 0.35, Math.Abs(midYB - yMid) * 0.35)));
                double xEnd = b.Left - 0.5;

                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(new Point(a.Right, midYA), false, false);
                    ctx.LineTo(new Point(xRight - r, midYA), true, true);
                    ctx.QuadraticBezierTo(new Point(xRight, midYA), new Point(xRight, midYA + r), true, true);
                    ctx.LineTo(new Point(xRight, yMid - r), true, true);
                    ctx.QuadraticBezierTo(new Point(xRight, yMid), new Point(xRight - r, yMid), true, true);
                    ctx.LineTo(new Point(xLeft + r, yMid), true, true);
                    ctx.QuadraticBezierTo(new Point(xLeft, yMid), new Point(xLeft, yMid + r), true, true);
                    ctx.LineTo(new Point(xLeft, midYB - r), true, true);
                    ctx.QuadraticBezierTo(new Point(xLeft, midYB), new Point(xLeft + r, midYB), true, true);
                    ctx.LineTo(new Point(Math.Max(xLeft + r, xEnd - 4.5), midYB), true, true);
                }
                geo.Freeze();
                dc.DrawGeometry(null, pen, geo);

                // Mid-span leftward flow chevron in the gutter so multi-row direction is effortless to follow
                double xChevron = 0.5 * (xLeft + xRight);
                DrawArrowLeft(dc, fill, xChevron - 3.5, yMid, 5.8, 3.3);

                // Entry arrowhead into Row r+1's first card
                DrawArrowRight(dc, fill, xEnd, midYB, 5.8, 3.5);
            }
        }

        // 3. Output port stub & symmetric RF / IF / OUT badge out of S_last
        {
            Rect rLast = rects[^1];
            double midY = rLast.Top + rLast.Height * 0.5;
            double x0 = rLast.Right;
            double x1 = rLast.Right + 15.0;
            bool byp = IsBypassed(rects.Count - 1);
            bool act = _selectedIndex == rects.Count - 1;
            var pen = byp ? BypassPen : (act ? ActivePen : NormalPen);
            var br = byp ? BypassBrush : (act ? ActiveBrush : NormalBrush);

            dc.DrawLine(pen, new Point(x0, midY), new Point(x1 - 4.0, midY));
            DrawArrowRight(dc, br, x1, midY, 5.6, 3.4);
            DrawPortBadge(dc, _outTag, rLast.Right + 2.5, midY - 18.0, dpi);
        }
    }

    private static void DrawPortBadge(DrawingContext dc, string text, double x, double y, double dpi)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, TagFont, 11.0, ActiveBrush, null, TextFormattingMode.Display, dpi);
        var rect = new Rect(Math.Max(1.0, x), y - 1.5, ft.Width + 6.0, ft.Height + 2.0);
        dc.DrawRoundedRectangle(BadgeBgBrush, BadgeBorderPen, rect, 3.0, 3.0);
        dc.DrawText(ft, new Point(rect.X + 3.0, rect.Y + 0.5));
    }

    private static void DrawArrowRight(DrawingContext dc, Brush fill, double tipX, double tipY, double len, double halfH)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(tipX, tipY), true, true);
            ctx.LineTo(new Point(tipX - len, tipY - halfH), false, false);
            ctx.LineTo(new Point(tipX - len * 0.78, tipY), false, false);
            ctx.LineTo(new Point(tipX - len, tipY + halfH), false, false);
        }
        geo.Freeze();
        dc.DrawGeometry(fill, null, geo);
    }

    private static void DrawArrowLeft(DrawingContext dc, Brush fill, double tipX, double tipY, double len, double halfH)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(tipX, tipY), true, true);
            ctx.LineTo(new Point(tipX + len, tipY - halfH), false, false);
            ctx.LineTo(new Point(tipX + len * 0.78, tipY), false, false);
            ctx.LineTo(new Point(tipX + len, tipY + halfH), false, false);
        }
        geo.Freeze();
        dc.DrawGeometry(fill, null, geo);
    }
}
