using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

/// <summary>
/// Native WPF crisp vector renderer for both Brief Principle Block Diagram and Detailed
/// Engineering Block Diagram (IEEE RF schematic vector symbols, dashed subsystem boxes, LO arrows,
/// multi-row auto-wrap for 15-20+ stages). Supports zero-latency WYSIWYG preview AND instant
/// native 2x Retina PNG export &amp; Windows clipboard copy (Ctrl+V directly into PPT/Word).
/// </summary>
public sealed class DiagramCanvas : FrameworkElement
{
    private ChainProject? _project;
    private EvaluationResult? _eval;
    private bool _detailed;
    private Size _logicalSize = new(960, 360);

    private static readonly Typeface YaHei = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface YaHeiBold = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface SegoeBold = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface Segoe = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    public Size LogicalDiagramSize => _logicalSize;

    public DiagramCanvas()
    {
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
            InvalidateVisual();
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(AppThemeMode _) => InvalidateVisual();

    public void UpdateDiagram(ChainProject project, EvaluationResult eval, bool detailed)
    {
        _project = project;
        _eval = eval;
        _detailed = detailed;
        _logicalSize = ComputeLogicalSize(eval, detailed);
        Width = _logicalSize.Width;
        Height = _logicalSize.Height;
        InvalidateMeasure();
        InvalidateVisual();
    }

    public static Size ComputeLogicalSize(EvaluationResult eval, bool detailed)
    {
        string kpiText = BuildKpiSummaryText(eval.Summary, detailed);
        if (!detailed)
        {
            var blocks = CascadeEngine.BuildBriefBlocks(eval);
            int n = Math.Max(blocks.Count, 1);
            double minKpiWidth = Math.Max(1240.0, 120.0 + kpiText.Length * 9.5);
            double w = Math.Max(40.0 * 2 + 88.0 * 2 + 42.0 * (n + 1) + 222.0 * n, minKpiWidth);
            return new Size(w, 340.0);
        }

        int cnt = eval.Stages.Count;
        if (cnt == 0) return new Size(840, 240);
        int maxPerRow = cnt <= 8 ? cnt : 7;
        int rowCount = (cnt + maxPerRow - 1) / maxPerRow;
        double minDetKpiWidth = Math.Max(1140.0, 110.0 + kpiText.Length * 9.0);
        double totalW = Math.Max(56.0 + 78.0 + 154.0 * maxPerRow + 136.0, minDetKpiWidth);
        double totalH = 154.0 + rowCount * 294.0;
        return new Size(totalW, totalH);
    }

    private static string BuildKpiSummaryText(ChainSummary sum, bool detailed)
    {
        bool isTx = sum.Direction == ChainDirection.Transmit;
        string sfdrTxt = FmtOptSfdr(sum.SfdrDb, sum.HasIncompleteOip3Data);
        if (!detailed)
        {
            return isTx
                ? Pick(
                    $"系统指标汇总：  总增益 {sum.TotalGainDb:+0.00;-0.00;0.00} dB   |   Pout {sum.OutputPowerDbm:+0.0;-0.0;0.0} dBm   |   OIP3 {FmtOptDbm(sum.TotalOip3Dbm, sum.HasIncompleteOip3Data, "OIP3")}   |   OP1dB {FmtOptDbm(sum.TotalOp1dbDbm, sum.HasIncompleteOp1dbData, "OP1dB")}   |   SFDR {sfdrTxt}   |   DC {sum.TotalDcPowerW:F2} W{(sum.PaePct.HasValue ? $"   |   PAE {sum.PaePct.Value:F1}%" : "")}",
                    $"System Summary:  Gain {sum.TotalGainDb:+0.00;-0.00;0.00} dB   |   Pout {sum.OutputPowerDbm:+0.0;-0.0;0.0} dBm   |   OIP3 {FmtOptDbm(sum.TotalOip3Dbm, sum.HasIncompleteOip3Data, "OIP3")}   |   OP1dB {FmtOptDbm(sum.TotalOp1dbDbm, sum.HasIncompleteOp1dbData, "OP1dB")}   |   SFDR {sfdrTxt}   |   DC {sum.TotalDcPowerW:F2} W{(sum.PaePct.HasValue ? $"   |   PAE {sum.PaePct.Value:F1}%" : "")}")
                : Pick(
                    $"系统指标汇总：  总增益 {sum.TotalGainDb:+0.00;-0.00;0.00} dB   |   级联 NF {sum.TotalNfDb:F2} dB   |   IIP3 {FmtOptDbm(sum.TotalIip3Dbm, sum.HasIncompleteOip3Data, "OIP3")}   |   IIP2 {FmtOptDbm(sum.TotalIip2Dbm)}   |   OP1dB {FmtOptDbm(sum.TotalOp1dbDbm, sum.HasIncompleteOp1dbData, "OP1dB")}   |   SFDR {sfdrTxt}   |   灵敏度 {sum.SensitivityDbm:F1} dBm",
                    $"System Summary:  Gain {sum.TotalGainDb:+0.00;-0.00;0.00} dB   |   NF {sum.TotalNfDb:F2} dB   |   IIP3 {FmtOptDbm(sum.TotalIip3Dbm, sum.HasIncompleteOip3Data, "OIP3")}   |   IIP2 {FmtOptDbm(sum.TotalIip2Dbm)}   |   OP1dB {FmtOptDbm(sum.TotalOp1dbDbm, sum.HasIncompleteOp1dbData, "OP1dB")}   |   SFDR {sfdrTxt}   |   Sens. {sum.SensitivityDbm:F1} dBm");
        }
        return isTx
            ? Pick(
                $"级联结果：Gain {sum.TotalGainDb:+0.00;-0.00;0.00} dB  |  Pout {sum.OutputPowerDbm:+0.0;-0.0;0.0} dBm  |  OIP3 {FmtOptDbm(sum.TotalOip3Dbm, sum.HasIncompleteOip3Data, "OIP3")}  |  OP1dB {FmtOptDbm(sum.TotalOp1dbDbm, sum.HasIncompleteOp1dbData, "OP1dB")}  |  SFDR {sfdrTxt}  |  DC {sum.TotalDcPowerW:F2} W{(sum.PaePct.HasValue ? $"  |  PAE {sum.PaePct.Value:F1}%" : "")}",
                $"Cascade: Gain {sum.TotalGainDb:+0.00;-0.00;0.00} dB  |  Pout {sum.OutputPowerDbm:+0.0;-0.0;0.0} dBm  |  OIP3 {FmtOptDbm(sum.TotalOip3Dbm, sum.HasIncompleteOip3Data, "OIP3")}  |  OP1dB {FmtOptDbm(sum.TotalOp1dbDbm, sum.HasIncompleteOp1dbData, "OP1dB")}  |  SFDR {sfdrTxt}  |  DC {sum.TotalDcPowerW:F2} W{(sum.PaePct.HasValue ? $"  |  PAE {sum.PaePct.Value:F1}%" : "")}")
            : Pick(
                $"级联结果：Gain {sum.TotalGainDb:+0.00;-0.00;0.00} dB  |  NF {sum.TotalNfDb:F2} dB  |  IIP3 {FmtOptDbm(sum.TotalIip3Dbm, sum.HasIncompleteOip3Data, "OIP3")}  |  IIP2 {FmtOptDbm(sum.TotalIip2Dbm)}  |  OP1dB {FmtOptDbm(sum.TotalOp1dbDbm, sum.HasIncompleteOp1dbData, "OP1dB")}  |  SNR {sum.SnrOutDb:F1} dB  |  SFDR {sfdrTxt}",
                $"Cascade: Gain {sum.TotalGainDb:+0.00;-0.00;0.00} dB  |  NF {sum.TotalNfDb:F2} dB  |  IIP3 {FmtOptDbm(sum.TotalIip3Dbm, sum.HasIncompleteOip3Data, "OIP3")}  |  IIP2 {FmtOptDbm(sum.TotalIip2Dbm)}  |  OP1dB {FmtOptDbm(sum.TotalOp1dbDbm, sum.HasIncompleteOp1dbData, "OP1dB")}  |  SNR {sum.SnrOutDb:F1} dB  |  SFDR {sfdrTxt}");
    }

    protected override Size MeasureOverride(Size availableSize) => _logicalSize;

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_project == null || _eval == null) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        DrawDiagram(dc, _project, _eval, _detailed, dpi, dark: ThemeManager.IsDark);
    }

    /// <summary>Render exact 2x Retina PNG BitmapSource natively in memory (~5ms) without double-scaling.</summary>
    public static BitmapSource RenderToBitmap(ChainProject project, EvaluationResult eval, bool detailed, double scale = 2.0, bool dark = false)
    {
        Size size = ComputeLogicalSize(eval, detailed);
        int pxW = Math.Max(1, (int)Math.Ceiling(size.Width * scale));
        int pxH = Math.Max(1, (int)Math.Ceiling(size.Height * scale));

        // RenderTargetBitmap automatically maps WPF DIPs (0..size.Width, 0..size.Height) across (pxW, pxH)
        // using dpiX/96 = scale; pushing an extra ScaleTransform would double-scale and clip 75% of the diagram!
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            DrawDiagram(dc, project, eval, detailed, scale, dark);

        var rtb = new RenderTargetBitmap(pxW, pxH, 96.0 * scale, 96.0 * scale, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    public static void SaveAsPng(string path, ChainProject project, EvaluationResult eval, bool detailed, double scale = 2.0)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var bmp = RenderToBitmap(project, eval, detailed, scale);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    public static void CopyToClipboard(ChainProject project, EvaluationResult eval, bool detailed, double scale = 2.0)
    {
        var bmp = RenderToBitmap(project, eval, detailed, scale);
        Clipboard.SetImage(bmp);
    }

    private static readonly Dictionary<uint, SolidColorBrush> BrushCache = new();
    private static readonly Dictionary<(uint Color, int W10, bool Dashed), Pen> PenCache = new();

    private static SolidColorBrush B(byte r, byte g, byte b)
    {
        uint key = ((uint)r << 16) | ((uint)g << 8) | b;
        if (!BrushCache.TryGetValue(key, out var br))
        {
            br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            BrushCache[key] = br;
        }
        return br;
    }

    private static Pen P(byte r, byte g, byte b, double w = 1.5, bool dashed = false)
    {
        uint cKey = ((uint)r << 16) | ((uint)g << 8) | b;
        var key = (cKey, (int)Math.Round(w * 10.0), dashed);
        if (!PenCache.TryGetValue(key, out var pen))
        {
            pen = new Pen(B(r, g, b), w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (dashed) pen.DashStyle = new DashStyle([5, 4], 0);
            pen.Freeze();
            PenCache[key] = pen;
        }
        return pen;
    }

    private static FormattedText Txt(string s, double size, Brush brush, double dpi, Typeface? tf = null, double maxWidth = 0)
    {
        var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf ?? YaHei, Math.Ceiling(size - 1e-6), brush, null, TextFormattingMode.Display, dpi);
        if (maxWidth > 0)
        {
            ft.MaxTextWidth = maxWidth;
            ft.MaxLineCount = 1;
            ft.Trimming = TextTrimming.CharacterEllipsis;
        }
        return ft;
    }

    private static void DrawCentered(DrawingContext dc, string s, double cx, double y, double size, Brush brush, double dpi, Typeface? tf = null, double maxWidth = 0)
    {
        var ft = Txt(s, size, brush, dpi, tf, maxWidth);
        dc.DrawText(ft, new Point(cx - ft.Width * 0.5, y - ft.Baseline));
    }

    private static void DrawRight(DrawingContext dc, string s, double rx, double y, double size, Brush brush, double dpi, Typeface? tf = null)
    {
        var ft = Txt(s, size, brush, dpi, tf);
        dc.DrawText(ft, new Point(rx - ft.Width, y - ft.Baseline));
    }

    private static void DrawLeft(DrawingContext dc, string s, double x, double y, double size, Brush brush, double dpi, Typeface? tf = null, double maxWidth = 0)
    {
        var ft = Txt(s, size, brush, dpi, tf, maxWidth);
        dc.DrawText(ft, new Point(x, y - ft.Baseline));
    }

    private static void DrawArrow(DrawingContext dc, Point from, Point to, Pen pen)
    {
        dc.DrawLine(pen, from, to);
        Vector v = to - from;
        if (v.Length < 1e-3) return;
        v.Normalize();
        Vector perp = new(-v.Y, v.X);
        Point p1 = to - v * 7.5 + perp * 3.8;
        Point p2 = to - v * 7.5 - perp * 3.8;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(to, true, true);
            ctx.LineTo(p1, false, false);
            ctx.LineTo(p2, false, false);
        }
        geo.Freeze();
        dc.DrawGeometry(pen.Brush, null, geo);
    }

    private static string FmtOptDbm(double? v, bool incomplete = false, string tag = "") =>
        incomplete
            ? (v.HasValue ? Pick($"{CascadeEngine.FormatOpt(v)} dBm (缺 {tag})", $"{CascadeEngine.FormatOpt(v)} dBm (no {tag})") : Pick($"未知 (缺 {tag})", $"N/A (no {tag})"))
            : (v.HasValue ? $"{CascadeEngine.FormatOpt(v)} dBm" : "—");

    private static string FmtOptSfdr(double? v, bool incomplete) =>
        incomplete
            ? (v.HasValue ? Pick($"{v.Value:F1} dB (缺 OIP3)", $"{v.Value:F1} dB (no OIP3)") : Pick("未知 (缺 OIP3)", "N/A (no OIP3)"))
            : (v.HasValue ? $"{v.Value:F1} dB" : "—");

    private static void DrawDiagram(DrawingContext dc, ChainProject project, EvaluationResult eval, bool detailed, double dpi, bool dark)
    {
        if (!detailed) DrawBrief(dc, project, eval, dpi, dark);
        else DrawDetailed(dc, project, eval, dpi, dark);
    }

    private static void DrawBrief(DrawingContext dc, ChainProject project, EvaluationResult eval, double dpi, bool dark)
    {
        var blocks = CascadeEngine.BuildBriefBlocks(eval);
        var size = ComputeLogicalSize(eval, false);
        double totalW = size.Width, totalH = size.Height, cy = 158.0;
        const double blockW = 222.0, blockH = 114.0, gap = 42.0, portW = 88.0, padX = 40.0;
        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;

        Brush bgOuter = dark ? B(0x0F, 0x14, 0x1D) : B(0xF8, 0xFA, 0xFC);
        Brush bgSheet = dark ? B(0x15, 0x1B, 0x26) : Brushes.White;
        Pen sheetBorder = dark ? P(0x28, 0x34, 0x47, 1.2) : P(0xE2, 0xE8, 0xF0, 1.2);
        Brush inkPrimary = dark ? B(0xF1, 0xF5, 0xF9) : B(0x0F, 0x17, 0x2A);
        Brush inkSecondary = dark ? B(0xCB, 0xD5, 0xE1) : B(0x33, 0x41, 0x55);
        Brush inkBody = dark ? B(0xA8, 0xB8, 0xCE) : B(0x47, 0x55, 0x69);
        Brush inkMuted = dark ? B(0x94, 0xA3, 0xB8) : B(0x64, 0x74, 0x8B);
        Brush inkAccent = dark ? B(0x38, 0xBD, 0xF8) : B(0x02, 0x84, 0xC7);
        Brush inPortBg = dark ? B(0x13, 0x24, 0x3D) : B(0xEF, 0xF6, 0xFF);
        Brush inPortFg = dark ? B(0x60, 0xA5, 0xFA) : B(0x1D, 0x4E, 0xD8);
        Brush outPortBg = dark ? B(0x10, 0x2A, 0x1E) : B(0xF0, 0xFD, 0xF4);
        Brush outPortFg = dark ? B(0x4A, 0xDE, 0x80) : B(0x15, 0x80, 0x3D);

        dc.DrawRectangle(bgOuter, null, new Rect(0, 0, totalW, totalH));
        dc.DrawRoundedRectangle(bgSheet, sheetBorder, new Rect(14, 14, totalW - 28, totalH - 28), 14, 14);
        DrawLeft(dc, Pick($"{project.Config.Name} — 简要原理框图", $"{project.Config.Name} — High-Level Block Diagram"), 38, 48, 18, inkPrimary, dpi, YaHeiBold, maxWidth: totalW - 76);
        DrawLeft(dc, $"{sum.ActiveStateName}  |  {CascadeEngine.FormatFreq(sum.EffectiveFreqMhz)} → {CascadeEngine.FormatFreq(sum.FinalFreqMhz)}  |  BW {sum.EffectiveBandwidthMhz:0.######} MHz  |  Pin {sum.EffectivePinDbm:+0.0;-0.0;0.0} dBm",
            38, 69, 12, inkMuted, dpi, maxWidth: totalW - 76);

        double x = padX;
        dc.DrawRoundedRectangle(inPortBg, P(0x3B, 0x82, 0xF6, 1.5), new Rect(x, cy - 32, portW, 64), 10, 10);
        DrawCentered(dc, isTx ? "TX IN" : "RF IN", x + portW * 0.5, cy - 12, 12, inPortFg, dpi, YaHeiBold);
        DrawCentered(dc, CascadeEngine.FormatFreq(sum.EffectiveFreqMhz), x + portW * 0.5, cy + 6, 11, inkSecondary, dpi);
        DrawCentered(dc, $"{sum.EffectivePinDbm:+0.0;-0.0;0.0} dBm", x + portW * 0.5, cy + 22, 10.5, inkMuted, dpi);

        var arrowPen = dark ? P(0x94, 0xA3, 0xB8, 1.8) : P(0x47, 0x55, 0x69, 1.8);
        DrawArrow(dc, new Point(x + portW, cy), new Point(x + portW + gap, cy), arrowPen);
        x += portW + gap;

        foreach (var b in blocks)
        {
            var stroke = b.HasWarning ? P(0xE1, 0x1D, 0x48, 1.6) : b.HasMixer ? P(0x3B, 0x82, 0xF6, 1.6) : (dark ? P(0x33, 0x41, 0x55, 1.5) : P(0xCB, 0xD5, 0xE1, 1.5));
            var fill = b.HasMixer ? (dark ? B(0x16, 0x26, 0x3A) : B(0xF0, 0xF9, 0xFF)) : (dark ? B(0x1C, 0x24, 0x33) : Brushes.White);
            dc.DrawRoundedRectangle(fill, stroke, new Rect(x, cy - blockH * 0.5, blockW, blockH), 12, 12);

            string members = string.Join(" · ", b.StageNames);
            if (members.Length > 16) members = members[..15] + "…";
            string freqLine = Math.Abs(b.FreqInMhz - b.FreqOutMhz) > 1.0
                ? $"{CascadeEngine.FormatFreq(b.FreqInMhz)}→{CascadeEngine.FormatFreq(b.FreqOutMhz)}"
                : CascadeEngine.FormatFreq(b.FreqOutMhz);

            double tx = x + 14, rx = x + blockW - 14;
            DrawLeft(dc, b.GroupName, tx, cy - 30, 14, inkPrimary, dpi, YaHeiBold, maxWidth: blockW - 74);
            DrawRight(dc, Pick($"{b.StageCount} 级", $"{b.StageCount} stg"), rx, cy - 30, 11, inkMuted, dpi);
            DrawLeft(dc, members, tx, cy - 10, 11, inkBody, dpi, maxWidth: blockW - 28);
            dc.DrawLine(dark ? P(0x28, 0x34, 0x47, 1.0) : P(0xE2, 0xE8, 0xF0, 1.0), new Point(tx, cy + 2), new Point(rx, cy + 2));
            DrawLeft(dc, $"Gain {b.BlockGainDb:+0.0;-0.0;0.0} dB", tx, cy + 22, 12, inkAccent, dpi, YaHeiBold, maxWidth: blockW - 96);
            DrawRight(dc, $"NF {b.BlockNfDb:F1} dB", rx, cy + 22, 12, inkSecondary, dpi);
            DrawLeft(dc, freqLine, tx, cy + 42, 11, inkMuted, dpi, maxWidth: blockW - 96);
            DrawRight(dc, $"{b.PoutDbm:+0.0;-0.0;0.0} dBm", rx, cy + 42, 11, inkBody, dpi);

            DrawArrow(dc, new Point(x + blockW, cy), new Point(x + blockW + gap, cy), arrowPen);
            x += blockW + gap;
        }

        dc.DrawRoundedRectangle(outPortBg, P(0x16, 0xA3, 0x4A, 1.5), new Rect(x, cy - 32, portW, 64), 10, 10);
        DrawCentered(dc, isTx ? "RF OUT" : "OUTPUT", x + portW * 0.5, cy - 12, 12, outPortFg, dpi, YaHeiBold);
        DrawCentered(dc, CascadeEngine.FormatFreq(sum.FinalFreqMhz), x + portW * 0.5, cy + 6, 11, inkSecondary, dpi);
        DrawCentered(dc, $"{sum.OutputPowerDbm:+0.0;-0.0;0.0} dBm", x + portW * 0.5, cy + 22, 10.5, inkMuted, dpi);

        double kpiY = totalH - 68.0;
        dc.DrawRoundedRectangle(dark ? B(0x1C, 0x24, 0x33) : B(0xF1, 0xF5, 0xF9), dark ? P(0x28, 0x34, 0x47, 1.0) : P(0xE2, 0xE8, 0xF0, 1.0), new Rect(38, kpiY, totalW - 76, 38), 9, 9);
        string briefSummary = BuildKpiSummaryText(sum, detailed: false);
        DrawLeft(dc, briefSummary, 56, kpiY + 23, 12, inkPrimary, dpi, YaHeiBold, maxWidth: totalW - 112);
    }

    private static void DrawDetailed(DrawingContext dc, ChainProject project, EvaluationResult eval, double dpi, bool dark)
    {
        int n = eval.Stages.Count;
        var size = ComputeLogicalSize(eval, true);
        double totalW = size.Width, totalH = size.Height;
        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;

        Brush bgOuter = dark ? B(0x0F, 0x14, 0x1D) : B(0xF8, 0xFA, 0xFC);
        Brush bgSheet = dark ? B(0x15, 0x1B, 0x26) : Brushes.White;
        Pen sheetBorder = dark ? P(0x28, 0x34, 0x47, 1.2) : P(0xE2, 0xE8, 0xF0, 1.2);
        Brush inkPrimary = dark ? B(0xF1, 0xF5, 0xF9) : B(0x0F, 0x17, 0x2A);
        Brush inkSecondary = dark ? B(0xCB, 0xD5, 0xE1) : B(0x33, 0x41, 0x55);
        Brush inkBody = dark ? B(0xA8, 0xB8, 0xCE) : B(0x47, 0x55, 0x69);
        Brush inkMuted = dark ? B(0x94, 0xA3, 0xB8) : B(0x64, 0x74, 0x8B);
        Brush inkAccent = dark ? B(0x38, 0xBD, 0xF8) : B(0x02, 0x84, 0xC7);
        Brush inkDanger = dark ? B(0xF8, 0x71, 0x71) : B(0xDC, 0x26, 0x26);
        Brush inPortBg = dark ? B(0x13, 0x24, 0x3D) : B(0xEF, 0xF6, 0xFF);
        Brush inPortFg = dark ? B(0x60, 0xA5, 0xFA) : B(0x1D, 0x4E, 0xD8);
        Brush outPortBg = dark ? B(0x10, 0x2A, 0x1E) : B(0xF0, 0xFD, 0xF4);
        Brush outPortFg = dark ? B(0x4A, 0xDE, 0x80) : B(0x15, 0x80, 0x3D);
        Brush pillBg = dark ? B(0x1C, 0x24, 0x33) : B(0xF1, 0xF5, 0xF9);

        dc.DrawRectangle(bgOuter, null, new Rect(0, 0, totalW, totalH));
        dc.DrawRoundedRectangle(bgSheet, sheetBorder, new Rect(14, 14, totalW - 28, totalH - 28), 14, 14);
        DrawLeft(dc, Pick($"{project.Config.Name} — 详细工程原理框图", $"{project.Config.Name} — Detailed Engineering Block Diagram"), 36, 46, 18, inkPrimary, dpi, YaHeiBold, maxWidth: totalW - 72);

        if (n == 0)
        {
            DrawLeft(dc, Pick("当前链路暂无器件（0 级直通）", "No stages in current chain (0-stage thru)"), 36, 67, 12, inkMuted, dpi);
            dc.DrawRoundedRectangle(inPortBg, P(0x3B, 0x82, 0xF6, 1.4), new Rect(64, 106, 88, 48), 8, 8);
            DrawCentered(dc, isTx ? "TX IN" : "RF IN", 108, 135, 12, inPortFg, dpi, SegoeBold);
            DrawArrow(dc, new Point(152, 130), new Point(684, 130), P(0x94, 0xA3, 0xB8, 1.6, dashed: true));
            DrawCentered(dc, Pick("0 级空链路（请添加射频器件）", "Empty 0-stage chain (add RF stages)"), 418, 120, 12, inkMuted, dpi);
            dc.DrawRoundedRectangle(outPortBg, P(0x16, 0xA3, 0x4A, 1.4), new Rect(688, 106, 88, 48), 8, 8);
            DrawCentered(dc, isTx ? "RF OUT" : "OUT", 732, 135, 12, outPortFg, dpi, SegoeBold);
            return;
        }

        int maxPerRow = n <= 8 ? n : 7;
        int rowCount = (n + maxPerRow - 1) / maxPerRow;
        const double colW = 154.0, startX = 134.0, rowPitch = 294.0;
        DrawLeft(dc, $"{sum.ActiveStateName}  |  {CascadeEngine.FormatFreq(sum.EffectiveFreqMhz)} → {CascadeEngine.FormatFreq(sum.FinalFreqMhz)}  |  BW {sum.EffectiveBandwidthMhz:0.######} MHz  |  Pin {sum.EffectivePinDbm:+0.0;-0.0;0.0} dBm",
            36, 67, 12, inkMuted, dpi, maxWidth: totalW - 72);

        var arrowPen = dark ? P(0x94, 0xA3, 0xB8, 1.6) : P(0x47, 0x55, 0x69, 1.6);

        for (int row = 0; row < rowCount; row++)
        {
            int rowStart = row * maxPerRow;
            int rowEnd = Math.Min((row + 1) * maxPerRow, n);
            double rowTop = 92.0 + row * rowPitch;
            double symCy = rowTop + 92.0;

            int gIdx = rowStart;
            while (gIdx < rowEnd)
            {
                string gName = eval.Stages[gIdx].Group;
                int gStart = gIdx;
                while (gIdx < rowEnd && eval.Stages[gIdx].Group == gName) gIdx++;
                double gx1 = startX + (gStart - rowStart) * colW - 8.0;
                double gx2 = startX + (gIdx - rowStart) * colW - 18.0;
                double gw = Math.Max(gx2 - gx1, 110.0);
                dc.DrawRoundedRectangle(dark ? B(0x19, 0x20, 0x2D) : B(0xF8, 0xFA, 0xFC), dark ? P(0x33, 0x41, 0x55, 1.1, dashed: true) : P(0xCB, 0xD5, 0xE1, 1.1, dashed: true), new Rect(gx1, rowTop, gw, 262), 10, 10);
                DrawCentered(dc, string.IsNullOrEmpty(gName) ? Pick("未分组", "Ungrouped") : gName, gx1 + gw * 0.5, rowTop + 18, 11.5, inkBody, dpi, YaHeiBold, maxWidth: gw - 16);
            }

            if (row == 0)
            {
                dc.DrawRoundedRectangle(inPortBg, P(0x3B, 0x82, 0xF6, 1.4), new Rect(34, symCy - 22, 66, 44), 8, 8);
                DrawCentered(dc, isTx ? "TX IN" : "RF IN", 67, symCy - 4, 11, inPortFg, dpi, SegoeBold);
                DrawCentered(dc, $"{sum.EffectivePinDbm:+0.0;-0.0;0.0}dBm", 67, symCy + 12, 10, inkBody, dpi, Segoe);
            }
            else
            {
                dc.DrawRoundedRectangle(pillBg, dark ? P(0x47, 0x55, 0x69, 1.2) : P(0x94, 0xA3, 0xB8, 1.2), new Rect(34, symCy - 18, 66, 36), 18, 18);
                DrawCentered(dc, Pick($"接 S{rowStart}", $"From S{rowStart}"), 67, symCy + 4, 10, inkBody, dpi, YaHeiBold);
            }

            double prevX = 100.0;
            for (int localI = 0, i = rowStart; i < rowEnd; localI++, i++)
            {
                var s = eval.Stages[i];
                double cx = startX + localI * colW + 64.0;
                double leftPin = cx - 26.0, rightPin = cx + 26.0;

                DrawArrow(dc, new Point(prevX, symCy), new Point(leftPin, symCy), arrowPen);
                DrawCentered(dc, $"S{s.Index} {s.Name}", cx, rowTop + 42, 11.5, s.Bypassed ? inkMuted : inkPrimary, dpi, YaHeiBold, maxWidth: 142);
                DrawCentered(dc, s.Bypassed ? $"{s.PartNumber} [BYP]" : s.PartNumber, cx, rowTop + 58, 10, inkMuted, dpi, Segoe, maxWidth: 142);

                string? loStr = (!s.Bypassed && i < project.Stages.Count && project.Stages[i].Mixer != null)
                    ? CascadeEngine.FormatFreq(s.EffectiveLoFreqMhz ?? project.Stages[i].Mixer!.LoFreqMhz)
                    : null;
                string? sfbLabel = s.Kind == StageKind.SwitchFilterBank
                    ? (s.SfbAllDisabled ? Pick("无启用通道", "No Active Ch") : $"{s.ActiveSfbChannelName} {s.ActiveSfbChannelRange}")
                    : null;
                int sfbVisualActive = (s.Kind == StageKind.SwitchFilterBank && !s.SfbAllDisabled && i < project.Stages.Count)
                    ? (project.Stages[i].FilterBank ?? FilterBankSpec.DefaultBroadband4Band())
                        .GetVisualSlotIndex(s.ActiveSfbChannelIndex, Math.Max(s.SfbEnabledChannels, 1))
                    : -1;
                if (s.Bypassed) dc.PushOpacity(0.5);
                DrawRfSymbol(dc, s.Kind, s.EffectiveFilterType, s.EffectiveSplitterType, s.EffectiveSwitchType, s.EffectiveAttenuatorType, s.SfbEnabledChannels, sfbVisualActive, cx, symCy, loStr, sfbLabel, dpi, dark);
                if (s.Bypassed) dc.Pop();

                double py = symCy + 74.0;
                Pen boxBorder = s.Bypassed
                    ? P(0x94, 0xA3, 0xB8, 1.1, dashed: true)
                    : s.Status == LevelStatus.Overloaded
                        ? P(0xDC, 0x26, 0x26, 1.6)
                        : s.Status == LevelStatus.NearCompression
                            ? P(0xD9, 0x77, 0x06, 1.4)
                            : (dark ? P(0x28, 0x34, 0x47, 1.0) : P(0xE2, 0xE8, 0xF0, 1.0));
                Brush boxBg = s.Bypassed
                    ? pillBg
                    : s.Status == LevelStatus.Overloaded
                        ? (dark ? B(0x2B, 0x16, 0x1A) : B(0xFE, 0xF2, 0xF2))
                        : (dark ? B(0x1C, 0x24, 0x33) : Brushes.White);
                dc.DrawRoundedRectangle(boxBg, boxBorder, new Rect(cx - 63, py, 126, 80), 7, 7);
                double tx = cx - 55.0;
                DrawLeft(dc, s.Bypassed ? "G: BYPASS (0 dB)" : $"G: {s.StageGainDb:+0.0;-0.0;0.0} dB", tx, py + 15, 10.5, s.Bypassed ? inkMuted : inkAccent, dpi, SegoeBold, maxWidth: 112);
                DrawLeft(dc, $"NF: {s.StageNfDb:F2} dB", tx, py + 30, 10.5, inkSecondary, dpi, Segoe, maxWidth: 112);
                DrawLeft(dc, $"OIP3: {CascadeEngine.FormatOpt(s.StageOip3Dbm)} / P1: {CascadeEngine.FormatOpt(s.StageOp1dbDbm)}", tx, py + 45, 10, inkBody, dpi, Segoe, maxWidth: 112);
                DrawLeft(dc, $"Pout: {s.PoutDbm:+0.0;-0.0;0.0} dBm", tx, py + 60, 10, s.Status == LevelStatus.Overloaded ? inkDanger : inkPrimary, dpi, SegoeBold, maxWidth: 112);
                DrawLeft(dc, CascadeEngine.FormatFreq(s.FreqOutMhz), tx, py + 73, 10.0, inkMuted, dpi, Segoe, maxWidth: 112);

                prevX = rightPin;
            }

            double lastGroupRight = startX + (rowEnd - rowStart) * colW - 18.0;
            double outX = Math.Max(prevX + 34.0, lastGroupRight + 26.0);
            DrawArrow(dc, new Point(prevX, symCy), new Point(outX, symCy), arrowPen);
            if (row + 1 < rowCount)
            {
                dc.DrawRoundedRectangle(pillBg, dark ? P(0x47, 0x55, 0x69, 1.2) : P(0x94, 0xA3, 0xB8, 1.2), new Rect(outX, symCy - 18, 66, 36), 18, 18);
                DrawCentered(dc, Pick($"至 S{rowEnd + 1}", $"To S{rowEnd + 1}"), outX + 33, symCy + 4, 10, inkBody, dpi, YaHeiBold);
            }
            else
            {
                dc.DrawRoundedRectangle(outPortBg, P(0x16, 0xA3, 0x4A, 1.4), new Rect(outX, symCy - 22, 68, 44), 8, 8);
                DrawCentered(dc, isTx ? "RF OUT" : "OUT", outX + 34, symCy - 4, 11, outPortFg, dpi, SegoeBold);
                DrawCentered(dc, $"{sum.OutputPowerDbm:+0.0;-0.0;0.0}dBm", outX + 34, symCy + 12, 10, inkBody, dpi, Segoe);
            }
        }

        double kpiY = totalH - 56.0;
        dc.DrawRoundedRectangle(pillBg, dark ? P(0x28, 0x34, 0x47, 1.0) : P(0xE2, 0xE8, 0xF0, 1.0), new Rect(36, kpiY, totalW - 72, 34), 8, 8);
        string detSummary = BuildKpiSummaryText(sum, detailed: true);
        DrawLeft(dc, detSummary, 52, kpiY + 21, 11.5, inkPrimary, dpi, YaHeiBold, maxWidth: totalW - 104);
    }

    private static void DrawRfSymbol(DrawingContext dc, StageKind kind, FilterType filterType, SplitterType splitterType, SwitchType switchType, AttenuatorType attenuatorType, int sfbBranches, int sfbActive, double cx, double cy, string? loLabel, string? sfbLabel, double dpi, bool dark)
    {
        Brush symBg = dark ? B(0x1C, 0x24, 0x33) : B(0xF8, 0xFA, 0xFC);
        Pen symFrame = dark ? P(0x94, 0xA3, 0xB8, 1.8) : P(0x33, 0x41, 0x55, 1.8);
        Pen symStrong = dark ? P(0xCB, 0xD5, 0xE1, 1.8) : P(0x0F, 0x17, 0x2A, 1.8);
        Brush accBr = dark ? B(0x38, 0xBD, 0xF8) : B(0x02, 0x84, 0xC7);
        Pen accPen = dark ? P(0x38, 0xBD, 0xF8, 1.9) : P(0x02, 0x84, 0xC7, 1.9);
        switch (kind)
        {
            case StageKind.Amplifier:
                {
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 22, cy - 20), true, true);
                        ctx.LineTo(new Point(cx + 24, cy), true, false);
                        ctx.LineTo(new Point(cx - 22, cy + 20), true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(dark ? B(0x13, 0x24, 0x3D) : B(0xEF, 0xF6, 0xFF), dark ? P(0x60, 0xA5, 0xFA, 2.0) : P(0x1D, 0x4E, 0xD8, 2.0), geo);
                    break;
                }
            case StageKind.Mixer:
                {
                    const double r = 19.0, d = 13.4;
                    dc.DrawEllipse(dark ? B(0x13, 0x26, 0x3A) : B(0xF0, 0xF9, 0xFF), accPen, new Point(cx, cy), r, r);
                    var xPen = dark ? P(0x38, 0xBD, 0xF8, 1.8) : P(0x02, 0x84, 0xC7, 1.8);
                    dc.DrawLine(xPen, new Point(cx - d, cy - d), new Point(cx + d, cy + d));
                    dc.DrawLine(xPen, new Point(cx - d, cy + d), new Point(cx + d, cy - d));
                    if (loLabel != null)
                    {
                        DrawArrow(dc, new Point(cx, cy + r + 26), new Point(cx, cy + r + 1), dark ? P(0x38, 0xBD, 0xF8, 1.6) : P(0x02, 0x84, 0xC7, 1.6));
                        DrawCentered(dc, $"LO {loLabel}", cx, cy + r + 39, 10, accBr, dpi, YaHeiBold, maxWidth: 142);
                    }
                    break;
                }
            case StageKind.Filter:
                {
                    dc.DrawRoundedRectangle(symBg, symStrong, new Rect(cx - 23, cy - 18, 46, 36), 5, 5);
                    bool passTop = filterType is FilterType.HighPass or FilterType.BandStop;
                    bool passMid = filterType is FilterType.BandPass;
                    bool passBot = filterType is FilterType.LowPass or FilterType.BandStop;

                    void Wave(double wy, bool pass)
                    {
                        var pen = pass ? accPen : P(0x94, 0xA3, 0xB8, 1.3);
                        var geo = new StreamGeometry();
                        using (var ctx = geo.Open())
                        {
                            ctx.BeginFigure(new Point(cx - 15, wy), false, false);
                            ctx.QuadraticBezierTo(new Point(cx - 7.5, wy - 4.8), new Point(cx, wy), true, false);
                            ctx.QuadraticBezierTo(new Point(cx + 7.5, wy + 4.8), new Point(cx + 15, wy), true, false);
                        }
                        geo.Freeze();
                        dc.DrawGeometry(null, pen, geo);
                        if (!pass)
                            dc.DrawLine(P(0x64, 0x74, 0x8B, 1.4), new Point(cx - 4.5, wy + 3.2), new Point(cx + 4.5, wy - 3.2));
                    }
                    Wave(cy - 9, passTop);
                    Wave(cy, passMid);
                    Wave(cy + 9, passBot);
                    break;
                }
            case StageKind.SwitchFilterBank:
                {
                    bool allOff = sfbBranches <= 0 || sfbActive < 0;
                    var errPen = dark ? P(0xF8, 0x71, 0x71, 1.8) : P(0xDC, 0x26, 0x26, 1.8);
                    var errBr = dark ? B(0xF8, 0x71, 0x71) : B(0xDC, 0x26, 0x26);
                    dc.DrawRoundedRectangle(symBg, allOff ? errPen : symStrong, new Rect(cx - 25, cy - 19, 50, 38), 5, 5);
                    var actPen = accPen;
                    var dimPen = P(0x94, 0xA3, 0xB8, 1.15);
                    var nodeBrush = allOff ? errBr : accBr;
                    dc.DrawEllipse(nodeBrush, null, new Point(cx - 18.5, cy), 2.3, 2.3);
                    dc.DrawEllipse(nodeBrush, null, new Point(cx + 18.5, cy), 2.3, 2.3);

                    int n = Math.Clamp(sfbBranches <= 0 ? 3 : sfbBranches, 1, 5);
                    double boxH = n switch { 1 => 11.0, 2 => 9.0, 3 => 7.0, 4 => 5.6, _ => 4.6 };
                    double span = n == 1 ? 0.0 : (n <= 3 ? 21.0 : 25.0);
                    double y0 = cy - span * 0.5;
                    double step = n == 1 ? 0.0 : span / (n - 1);
                    int actSlot = allOff ? -1 : Math.Clamp(sfbActive, 0, n - 1);

                    for (int b = 0; b < n; b++)
                    {
                        if (b == actSlot) continue;
                        double by = y0 + b * step;
                        dc.DrawLine(dimPen, new Point(cx - 18.5, cy), new Point(cx - 9, by));
                        dc.DrawLine(dimPen, new Point(cx + 9, by), new Point(cx + 18.5, cy));
                        dc.DrawRoundedRectangle(dark ? B(0x15, 0x1B, 0x26) : Brushes.White, dimPen, new Rect(cx - 9, by - boxH * 0.5, 18, boxH), 1.6, 1.6);
                    }
                    if (actSlot >= 0)
                    {
                        double by = y0 + actSlot * step;
                        dc.DrawLine(actPen, new Point(cx - 18.5, cy), new Point(cx - 9, by));
                        dc.DrawLine(actPen, new Point(cx + 9, by), new Point(cx + 18.5, cy));
                        dc.DrawRoundedRectangle(dark ? B(0x13, 0x2D, 0x45) : B(0xE0, 0xF2, 0xFE), actPen, new Rect(cx - 9, by - boxH * 0.5, 18, boxH), 1.8, 1.8);
                    }
                    if (!string.IsNullOrEmpty(sfbLabel))
                        DrawCentered(dc, sfbLabel, cx, cy + 32, 10.0, allOff ? errBr : accBr, dpi, YaHeiBold, maxWidth: 142);
                    break;
                }
            case StageKind.Attenuator:
                {
                    dc.DrawRoundedRectangle(dark ? B(0x2A, 0x20, 0x10) : B(0xFF, 0xFB, 0xEB), P(0xD9, 0x77, 0x06, 1.8), new Rect(cx - 23, cy - 17, 46, 34), 5, 5);
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 16, cy), false, false);
                        ctx.PolyLineTo([
                            new Point(cx - 10, cy - 7), new Point(cx - 4, cy + 7),
                            new Point(cx + 2, cy - 7), new Point(cx + 8, cy + 7), new Point(cx + 16, cy)
                        ], true, false);
                    }
                    geo.Freeze();
                    var attPen = dark ? P(0xFB, 0xBF, 0x24, 1.8) : P(0xB4, 0x53, 0x09, 1.8);
                    dc.DrawGeometry(null, attPen, geo);
                    if (attenuatorType.IsTunable())
                        DrawArrow(dc, new Point(cx - 13, cy + 13), new Point(cx + 13, cy - 13), dark ? P(0xFB, 0xBF, 0x24, 1.4) : P(0xB4, 0x53, 0x09, 1.4));
                    break;
                }
            case StageKind.Equalizer:
                {
                    dc.DrawRoundedRectangle(symBg, symFrame, new Rect(cx - 23, cy - 17, 46, 34), 5, 5);
                    dc.DrawLine(accPen, new Point(cx - 14, cy + 8), new Point(cx + 14, cy - 8));
                    DrawCentered(dc, "EQ", cx, cy + 13, 10, dark ? B(0xCB, 0xD5, 0xE1) : B(0x47, 0x55, 0x69), dpi, SegoeBold);
                    break;
                }
            case StageKind.Switch:
                {
                    dc.DrawRoundedRectangle(symBg, symFrame, new Rect(cx - 23, cy - 17, 46, 34), 5, 5);
                    dc.DrawEllipse(accBr, null, new Point(cx - 12, cy), 2.8, 2.8);
                    if (switchType == SwitchType.Spst)
                    {
                        dc.DrawEllipse(accBr, null, new Point(cx + 12, cy), 2.8, 2.8);
                        dc.DrawLine(accPen, new Point(cx - 12, cy), new Point(cx + 10.5, cy - 6));
                    }
                    else
                    {
                        double[] ys = switchType switch
                        {
                            SwitchType.Sp4t => [cy - 10.5, cy - 3.5, cy + 3.5, cy + 10.5],
                            SwitchType.Sp6t => [cy - 11.0, cy - 6.6, cy - 2.2, cy + 2.2, cy + 6.6, cy + 11.0],
                            _ => [cy - 7.0, cy + 7.0]
                        };
                        double r = ys.Length >= 4 ? 2.0 : 2.7;
                        for (int i = 0; i < ys.Length; i++)
                            dc.DrawEllipse(i == 0 ? accBr : B(0x94, 0xA3, 0xB8), null, new Point(cx + 12, ys[i]), r, r);
                        dc.DrawLine(accPen, new Point(cx - 12, cy), new Point(cx + 12, ys[0]));
                    }
                    break;
                }
            case StageKind.Splitter:
                {
                    dc.DrawRoundedRectangle(symBg, symFrame, new Rect(cx - 23, cy - 17, 46, 34), 5, 5);
                    dc.DrawLine(accPen, new Point(cx - 15, cy), new Point(cx - 2, cy));
                    double[] ys = splitterType switch
                    {
                        SplitterType.Way3 => [cy - 9.5, cy, cy + 9.5],
                        SplitterType.Way4 => [cy - 10.5, cy - 3.5, cy + 3.5, cy + 10.5],
                        SplitterType.Way8 => [cy - 11.0, cy - 5.5, cy, cy + 5.5, cy + 11.0],
                        _ => [cy - 8.5, cy + 8.5]
                    };
                    foreach (double y in ys)
                        dc.DrawLine(accPen, new Point(cx - 2, cy), new Point(cx + 14, y));
                    break;
                }
            case StageKind.Coupler:
                {
                    dc.DrawRoundedRectangle(symBg, symFrame, new Rect(cx - 23, cy - 17, 46, 34), 5, 5);
                    dc.DrawLine(symStrong, new Point(cx - 15, cy - 5), new Point(cx + 15, cy - 5));
                    dc.DrawLine(accPen, new Point(cx - 15, cy + 7), new Point(cx + 15, cy + 7));
                    var diag = dark ? P(0x38, 0xBD, 0xF8, 1.4) : P(0x02, 0x84, 0xC7, 1.4);
                    dc.DrawLine(diag, new Point(cx - 6, cy - 5), new Point(cx - 1, cy + 7));
                    dc.DrawLine(diag, new Point(cx + 1, cy - 5), new Point(cx + 6, cy + 7));
                    break;
                }
            case StageKind.Limiter:
                {
                    dc.DrawRoundedRectangle(dark ? B(0x2B, 0x16, 0x1A) : B(0xFE, 0xF2, 0xF2), P(0xDC, 0x26, 0x26, 1.8), new Rect(cx - 23, cy - 17, 46, 34), 5, 5);
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(cx - 15, cy + 8), false, false);
                        ctx.PolyLineTo([new Point(cx - 6, cy + 8), new Point(cx + 6, cy - 8), new Point(cx + 15, cy - 8)], true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, dark ? P(0xF8, 0x71, 0x71, 2.0) : P(0xDC, 0x26, 0x26, 2.0), geo);
                    break;
                }
            case StageKind.Cable:
                {
                    dc.DrawRoundedRectangle(dark ? B(0x1C, 0x24, 0x33) : B(0xF1, 0xF5, 0xF9), symFrame, new Rect(cx - 23, cy - 8, 46, 16), 8, 8);
                    dc.DrawLine(symStrong, new Point(cx - 23, cy), new Point(cx + 23, cy));
                    break;
                }
        }
    }
}
