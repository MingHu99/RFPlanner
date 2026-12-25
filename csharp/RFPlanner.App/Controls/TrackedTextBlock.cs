using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace RFPlanner.App.Controls;

/// <summary>
/// Single-line crisp text element with explicit inter-character letter spacing (tracking)
/// and clean ellipsis trimming, without mutating the underlying <see cref="Text"/> string.
/// </summary>
public sealed class TrackedTextBlock : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(TrackedTextBlock),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FontSizeProperty = DependencyProperty.Register(
        nameof(FontSize), typeof(double), typeof(TrackedTextBlock),
        new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FontWeightProperty = DependencyProperty.Register(
        nameof(FontWeight), typeof(FontWeight), typeof(TrackedTextBlock),
        new FrameworkPropertyMetadata(FontWeights.Normal, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly FontFamily DefaultFontFamily = new("Segoe UI, Microsoft YaHei UI");

    public static readonly DependencyProperty FontFamilyProperty = DependencyProperty.Register(
        nameof(FontFamily), typeof(FontFamily), typeof(TrackedTextBlock),
        new FrameworkPropertyMetadata(DefaultFontFamily,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(
        nameof(Foreground), typeof(Brush), typeof(TrackedTextBlock),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LetterSpacingProperty = DependencyProperty.Register(
        nameof(LetterSpacing), typeof(double), typeof(TrackedTextBlock),
        new FrameworkPropertyMetadata(0.6, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TextAlignmentProperty = DependencyProperty.Register(
        nameof(TextAlignment), typeof(TextAlignment), typeof(TrackedTextBlock),
        new FrameworkPropertyMetadata(TextAlignment.Left, FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value ?? ""); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double LetterSpacing { get => (double)GetValue(LetterSpacingProperty); set => SetValue(LetterSpacingProperty, value); }
    public TextAlignment TextAlignment { get => (TextAlignment)GetValue(TextAlignmentProperty); set => SetValue(TextAlignmentProperty, value); }

    public TrackedTextBlock()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        ClipToBounds = true;
    }

    private string? _cacheText;
    private double _cacheFontSize;
    private FontWeight _cacheFontWeight;
    private FontFamily? _cacheFontFamily;
    private Brush? _cacheBrush;
    private double _cacheSpacing;
    private double _cacheDpi;
    private TextFormattingMode _cacheMode;
    private List<FormattedText>? _cacheGlyphs;
    private FormattedText? _cacheEllipsis;
    private double _cacheTotalWidth;
    private double _cacheMaxHeight;
    private double _cacheMaxBaseline;

    private static FormattedText BuildGlyph(string s, Typeface tf, double size, Brush brush, double dpi, TextFormattingMode mode) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, size, brush, null, mode, dpi);

    private List<FormattedText> EnsureGlyphCache(Brush brush, out double totalWidth, out double maxHeight, out double maxBaseline, out FormattedText ellipsis)
    {
        string text = Text ?? "";
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (!double.IsFinite(dpi) || dpi <= 0.0) dpi = 1.0;
        var mode = TextOptions.GetTextFormattingMode(this);
        var family = FontFamily ?? DefaultFontFamily;
        var weight = FontWeight;
        double size = Math.Max(FontSize, 1.0);
        double spacing = double.IsFinite(LetterSpacing) ? LetterSpacing : 0.0;

        if (_cacheGlyphs != null
            && _cacheEllipsis != null
            && string.Equals(_cacheText, text, StringComparison.Ordinal)
            && Math.Abs(_cacheFontSize - size) < 1e-9
            && _cacheFontWeight == weight
            && ReferenceEquals(_cacheFontFamily, family)
            && ReferenceEquals(_cacheBrush, brush)
            && Math.Abs(_cacheSpacing - spacing) < 1e-9
            && Math.Abs(_cacheDpi - dpi) < 1e-6
            && _cacheMode == mode)
        {
            totalWidth = _cacheTotalWidth;
            maxHeight = _cacheMaxHeight;
            maxBaseline = _cacheMaxBaseline;
            ellipsis = _cacheEllipsis;
            return _cacheGlyphs;
        }

        var list = new List<FormattedText>();
        var tf = new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal);
        ellipsis = BuildGlyph("…", tf, size, brush, dpi, mode);

        if (text.Length == 0)
        {
            var probe = BuildGlyph("A", tf, size, brush, dpi, mode);
            totalWidth = 0.0;
            maxHeight = probe.Height;
            maxBaseline = probe.Baseline;
        }
        else
        {
            double w = 0.0, h = 0.0, bl = 0.0;
            var e = StringInfo.GetTextElementEnumerator(text);
            while (e.MoveNext())
            {
                string elem = e.GetTextElement();
                var ft = BuildGlyph(elem, tf, size, brush, dpi, mode);
                if (list.Count > 0) w += spacing;
                w += ft.WidthIncludingTrailingWhitespace;
                if (ft.Height > h) h = ft.Height;
                if (ft.Baseline > bl) bl = ft.Baseline;
                list.Add(ft);
            }
            totalWidth = Math.Max(w, 0.0);
            maxHeight = h;
            maxBaseline = bl;
        }

        _cacheText = text;
        _cacheFontSize = size;
        _cacheFontWeight = weight;
        _cacheFontFamily = family;
        _cacheBrush = brush;
        _cacheSpacing = spacing;
        _cacheDpi = dpi;
        _cacheMode = mode;
        _cacheGlyphs = list;
        _cacheEllipsis = ellipsis;
        _cacheTotalWidth = totalWidth;
        _cacheMaxHeight = maxHeight;
        _cacheMaxBaseline = maxBaseline;
        return list;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        EnsureGlyphCache(Foreground ?? Brushes.Black, out double w, out double h, out _, out _);
        double clampedW = double.IsFinite(availableSize.Width) ? Math.Min(w, availableSize.Width) : w;
        return new Size(Math.Max(clampedW, 0.0), Math.Max(h, 0.0));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var brush = Foreground ?? Brushes.Black;
        var glyphs = EnsureGlyphCache(brush, out double totalW, out double maxH, out double maxBaseline, out var ell);
        if (glyphs.Count == 0 || ActualWidth <= 0.5) return;

        double spacing = double.IsFinite(LetterSpacing) ? LetterSpacing : 0.0;
        double availW = ActualWidth;
        double baseTop = Math.Max(0.0, (ActualHeight - maxH) * 0.5);

        if (totalW <= availW + 0.5)
        {
            double x = TextAlignment switch
            {
                TextAlignment.Center => Math.Max(0.0, (availW - totalW) * 0.5),
                TextAlignment.Right => Math.Max(0.0, availW - totalW),
                _ => 0.0
            };
            for (int i = 0; i < glyphs.Count; i++)
            {
                var ft = glyphs[i];
                dc.DrawText(ft, new Point(x, baseTop + (maxBaseline - ft.Baseline)));
                x += ft.WidthIncludingTrailingWhitespace + spacing;
            }
            return;
        }

        // Character ellipsis truncation when line exceeds available width
        double ellW = ell.WidthIncludingTrailingWhitespace;
        double usedW = 0.0;
        int fitCount = 0;
        for (int i = 0; i < glyphs.Count; i++)
        {
            double gw = glyphs[i].WidthIncludingTrailingWhitespace;
            double nextW = usedW + (fitCount > 0 ? spacing : 0.0) + gw;
            // Drawing appends one `spacing` after the last fitted glyph before the ellipsis.
            if (nextW + spacing + ellW > availW + 0.25) break;
            usedW = nextW;
            fitCount++;
        }

        double drawW = (fitCount > 0 ? usedW + spacing : 0.0) + ellW;
        double startX = TextAlignment switch
        {
            TextAlignment.Center => Math.Max(0.0, (availW - drawW) * 0.5),
            TextAlignment.Right => Math.Max(0.0, availW - drawW),
            _ => 0.0
        };
        double cx = startX;
        for (int i = 0; i < fitCount; i++)
        {
            var ft = glyphs[i];
            dc.DrawText(ft, new Point(cx, baseTop + (maxBaseline - ft.Baseline)));
            cx += ft.WidthIncludingTrailingWhitespace + spacing;
        }
        dc.DrawText(ell, new Point(cx, baseTop + (maxBaseline - ell.Baseline)));
    }
}
