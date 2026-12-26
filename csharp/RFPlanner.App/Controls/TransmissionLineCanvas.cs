using System.Globalization;
using System.Windows;
using System.Windows.Media;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Engines;

namespace RFPlanner.App.Controls;

/// <summary>
/// Crisp DPI-aware vector cross-section renderer for planar RF transmission lines
/// (Microstrip, Coupled Microstrip, Grounded CPW, and Symmetric Stripline).
/// Adapts automatically to Light and Dark themes.
/// </summary>
public sealed class TransmissionLineCanvas : FrameworkElement
{
    private static readonly Typeface NormalTypeface = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface BoldTypeface = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static readonly SolidColorBrush BgLight = FrozenBrush(Color.FromRgb(0xF8, 0xFA, 0xFC));
    private static readonly SolidColorBrush BgDark = FrozenBrush(Color.FromRgb(0x11, 0x18, 0x27));
    private static readonly Pen BgPenLight = FrozenPen(Color.FromRgb(0xCB, 0xD5, 0xE1), 1.0);
    private static readonly Pen BgPenDark = FrozenPen(Color.FromRgb(0x33, 0x41, 0x55), 1.0);
    private static readonly SolidColorBrush DielLight = FrozenBrush(Color.FromRgb(0xD1, 0xFA, 0xE5));
    private static readonly SolidColorBrush DielDark = FrozenBrush(Color.FromRgb(0x1E, 0x3A, 0x2F));
    private static readonly Pen DielPenLight = FrozenPen(Color.FromRgb(0x05, 0x96, 0x69), 1.1);
    private static readonly Pen DielPenDark = FrozenPen(Color.FromRgb(0x10, 0xB9, 0x81), 1.1);
    private static readonly SolidColorBrush CuLight = FrozenBrush(Color.FromRgb(0xD9, 0x77, 0x06));
    private static readonly SolidColorBrush CuDark = FrozenBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
    private static readonly Pen CuPenLight = FrozenPen(Color.FromRgb(0x92, 0x40, 0x0E), 1.1);
    private static readonly Pen CuPenDark = FrozenPen(Color.FromRgb(0xFD, 0xE6, 0x8A), 1.1);
    private static readonly SolidColorBrush GndLight = FrozenBrush(Color.FromRgb(0x47, 0x55, 0x69));
    private static readonly SolidColorBrush GndDark = FrozenBrush(Color.FromRgb(0x64, 0x74, 0x8B));
    private static readonly Pen GndPenLight = FrozenPen(Color.FromRgb(0x1E, 0x29, 0x3B), 1.1);
    private static readonly Pen GndPenDark = FrozenPen(Color.FromRgb(0x94, 0xA3, 0xB8), 1.1);
    private static readonly SolidColorBrush DimLight = FrozenBrush(Color.FromRgb(0x03, 0x69, 0xA1));
    private static readonly SolidColorBrush DimDark = FrozenBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
    private static readonly Pen DimPenLight = FrozenPen(Color.FromRgb(0x03, 0x69, 0xA1), 1.1);
    private static readonly Pen DimPenDark = FrozenPen(Color.FromRgb(0x38, 0xBD, 0xF8), 1.1);
    private static readonly SolidColorBrush InkPrimaryLight = FrozenBrush(Color.FromRgb(0x0F, 0x17, 0x2A));
    private static readonly SolidColorBrush InkPrimaryDark = FrozenBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
    private static readonly SolidColorBrush InkMutedLight = FrozenBrush(Color.FromRgb(0x47, 0x55, 0x69));
    private static readonly SolidColorBrush InkMutedDark = FrozenBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

    private TransmissionLineInput _input = new();
    private TransmissionLineResult? _result;
    private bool _useMils;

    public TransmissionLineCanvas()
    {
        MinHeight = 160;
        ClipToBounds = true;
    }

    public void UpdateModel(TransmissionLineInput input, TransmissionLineResult? result, bool useMils)
    {
        _input = input.Clone();
        _result = result;
        _useMils = useMils;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 60 || h < 60) return;

        bool dark = ThemeManager.IsDark;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Cached theme-adaptive RF CAD palette (zero per-frame allocations)
        var bgBrush = dark ? BgDark : BgLight;
        var bgPen = dark ? BgPenDark : BgPenLight;
        var dielBrush = dark ? DielDark : DielLight;
        var dielPen = dark ? DielPenDark : DielPenLight;
        var cuBrush = dark ? CuDark : CuLight;
        var cuPen = dark ? CuPenDark : CuPenLight;
        var gndBrush = dark ? GndDark : GndLight;
        var gndPen = dark ? GndPenDark : GndPenLight;
        var dimBrush = dark ? DimDark : DimLight;
        var dimPen = dark ? DimPenDark : DimPenLight;
        var inkPrimary = dark ? InkPrimaryDark : InkPrimaryLight;
        var inkMuted = dark ? InkMutedDark : InkMutedLight;

        dc.DrawRoundedRectangle(bgBrush, bgPen, new Rect(0.5, 0.5, w - 1.0, h - 1.0), 8, 8);

        double padX = Math.Clamp(w * 0.10, 26, 56);
        double subL = padX;
        double subW = Math.Max(w - padX * 2.0, 80);
        double subCx = subL + subW * 0.5;

        double gndH = 11.0;
        double cuH = Math.Clamp(6.0 + (_input.ThicknessMm / Math.Max(_input.HeightMm, 0.05)) * 18.0, 6.0, 14.0);
        // Reserve top y=0..25 for the live impedance readout badge so geometry/labels never collide with it.
        double subTop = _input.Kind switch
        {
            TransmissionLineKind.Stripline => Math.Max(h * 0.30, 56.0),
            TransmissionLineKind.CoupledMicrostrip or TransmissionLineKind.CoplanarWaveguideGrounded => Math.Max(h * 0.49, 88.0),
            _ => Math.Max(h * 0.44, 74.0)
        };
        double subBot = Math.Max(h - 28.0, subTop + 44.0);
        double subH = Math.Max(subBot - subTop, 44.0);

        // Compute normalized trace width / gap visuals (clamped for clarity across extreme ratios)
        double whRatio = Math.Clamp(_input.WidthMm / Math.Max(_input.HeightMm, 0.01), 0.15, 6.0);
        double traceW = Math.Clamp(subW * (0.14 + 0.085 * Math.Log(1.0 + whRatio * 2.4)), 24.0, subW * 0.44);

        string FmtDim(double mm) => _useMils
            ? $"{mm / 0.0254:0.##} mil"
            : $"{mm:0.###} mm";

        // 1. Dielectric Slab
        dc.DrawRectangle(dielBrush, dielPen, new Rect(subL, subTop, subW, subH));

        // 2. Bottom Ground Plane (all 4 topologies)
        dc.DrawRectangle(gndBrush, gndPen, new Rect(subL, subBot, subW, gndH));
        DrawCenteredText(dc, "GND", subCx, subBot + gndH + 2.0, 10.5, inkMuted, dpi, bold: true);

        // 3. Topology-specific Copper Traces & Upper Ground
        switch (_input.Kind)
        {
            case TransmissionLineKind.Microstrip:
            {
                double tx = subCx - traceW * 0.5;
                double ty = subTop - cuH;
                dc.DrawRectangle(cuBrush, cuPen, new Rect(tx, ty, traceW, cuH));
                DrawHorizontalDim(dc, dimPen, dimBrush, tx, tx + traceW, Math.Max(ty - 13.0, 42.0), $"W = {FmtDim(_input.WidthMm)}", dpi);
                DrawThicknessCallout(dc, dimPen, dimBrush, tx + traceW, ty, cuH, $"T = {FmtDim(_input.ThicknessMm)}", dpi);
                DrawCenteredText(dc, $"εr = {_input.Er:0.##}", subCx, subTop + subH * 0.5 - 7.0, 11.5, inkPrimary, dpi, bold: true);
                break;
            }

            case TransmissionLineKind.CoupledMicrostrip:
            {
                double pairTraceW = Math.Clamp(traceW * 0.72, 22.0, subW * 0.28);
                double shRatio = Math.Clamp(_input.GapMm / Math.Max(_input.WidthMm, 0.01), 0.12, 3.0);
                double gapPx = Math.Clamp(pairTraceW * (0.35 + 0.42 * shRatio), 18.0, subW * 0.24);
                double x1 = subCx - gapPx * 0.5 - pairTraceW;
                double x2 = subCx + gapPx * 0.5;
                double ty = subTop - cuH;
                dc.DrawRectangle(cuBrush, cuPen, new Rect(x1, ty, pairTraceW, cuH));
                dc.DrawRectangle(cuBrush, cuPen, new Rect(x2, ty, pairTraceW, cuH));
                DrawHorizontalDim(dc, dimPen, dimBrush, x1, x1 + pairTraceW, Math.Max(ty - 11.0, 54.0), $"W={FmtDim(_input.WidthMm)}", dpi);
                DrawHorizontalDim(dc, dimPen, dimBrush, x1 + pairTraceW, x2, Math.Max(ty - 27.0, 39.0), $"S={FmtDim(_input.GapMm)}", dpi);
                DrawCenteredText(dc, "+", x1 + pairTraceW * 0.5, ty + cuH + 2, 10.5, inkPrimary, dpi, bold: true);
                DrawCenteredText(dc, "−", x2 + pairTraceW * 0.5, ty + cuH + 2, 10.5, inkPrimary, dpi, bold: true);
                DrawCenteredText(dc, $"εr = {_input.Er:0.##}", subCx, subTop + subH * 0.5 - 2.0, 11.5, inkPrimary, dpi, bold: true);
                break;
            }

            case TransmissionLineKind.CoplanarWaveguideGrounded:
            {
                double sigW = Math.Clamp(traceW * 0.78, 24.0, subW * 0.30);
                double ghRatio = Math.Clamp(_input.GapMm / Math.Max(_input.WidthMm, 0.01), 0.12, 2.5);
                double gapPx = Math.Clamp(sigW * (0.28 + 0.35 * ghRatio), 16.0, subW * 0.16);
                double sx = subCx - sigW * 0.5;
                double ty = subTop - cuH;
                double leftGndW = Math.Max(sx - gapPx - subL, 14.0);
                double rightGndX = sx + sigW + gapPx;
                double rightGndW = Math.Max(subL + subW - rightGndX, 14.0);

                dc.DrawRectangle(gndBrush, gndPen, new Rect(subL, ty, leftGndW, cuH));
                dc.DrawRectangle(cuBrush, cuPen, new Rect(sx, ty, sigW, cuH));
                dc.DrawRectangle(gndBrush, gndPen, new Rect(rightGndX, ty, rightGndW, cuH));
                DrawCenteredText(dc, "GND", subL + Math.Min(leftGndW * 0.42, leftGndW - 14.0), ty - 14.5, 10.0, inkMuted, dpi, bold: true);
                DrawCenteredText(dc, "GND", rightGndX + Math.Max(rightGndW * 0.58, 16.0), ty - 14.5, 10.0, inkMuted, dpi, bold: true);
                DrawHorizontalDim(dc, dimPen, dimBrush, sx, sx + sigW, Math.Max(ty - 11.0, 54.0), $"W={FmtDim(_input.WidthMm)}", dpi);
                DrawHorizontalDim(dc, dimPen, dimBrush, sx + sigW, rightGndX, Math.Max(ty - 27.0, 39.0), $"G={FmtDim(_input.GapMm)}", dpi);
                DrawCenteredText(dc, $"εr = {_input.Er:0.##}", subCx, subTop + subH * 0.5 - 7.0, 11.5, inkPrimary, dpi, bold: true);
                break;
            }

            case TransmissionLineKind.Stripline:
            {
                // Top Ground Plane + Centered Buried Copper Trace (plenty of dielectric headroom for W dimension)
                dc.DrawRectangle(gndBrush, gndPen, new Rect(subL, subTop - gndH, subW, gndH));
                DrawCenteredText(dc, "GND", subCx, Math.Max(subTop - gndH - 14.5, 28.0), 10.5, inkMuted, dpi, bold: true);
                double tx = subCx - traceW * 0.5;
                double ty = subTop + (subH - cuH) * 0.5;
                dc.DrawRectangle(cuBrush, cuPen, new Rect(tx, ty, traceW, cuH));
                double wDimY = Math.Max(ty - 10.0, subTop + 17.0);
                DrawHorizontalDim(dc, dimPen, dimBrush, tx, tx + traceW, wDimY, $"W = {FmtDim(_input.WidthMm)}", dpi);
                DrawCenteredText(dc, $"εr = {_input.Er:0.##}", subL + subW * 0.16, subTop + subH * 0.5 - 7.0, 11.0, inkPrimary, dpi, bold: true);
                break;
            }
        }

        // 4. Right-Side Vertical Height / Spacing Dimension (H or B)
        double dimX = subL + subW + 10.0;
        if (dimX + 4 < w)
        {
            dc.DrawLine(dimPen, new Point(dimX, subTop), new Point(dimX, subBot));
            dc.DrawLine(dimPen, new Point(dimX - 4, subTop), new Point(dimX + 4, subTop));
            dc.DrawLine(dimPen, new Point(dimX - 4, subBot), new Point(dimX + 4, subBot));
            string hLbl = _input.Kind == TransmissionLineKind.Stripline ? "B" : "H";
            var ftH = MakeText($"{hLbl}={FmtDim(_input.HeightMm)}", 10.5, dimBrush, dpi, bold: true);
            double lx = Math.Min(dimX + 5.0, w - ftH.Width - 6.0);
            double ly = subTop + (subH - ftH.Height) * 0.5;
            if (lx > subL + subW - 2)
                dc.DrawText(ftH, new Point(lx, ly));
            else
                dc.DrawText(ftH, new Point(subL + subW - ftH.Width - 6.0, subTop + 4.0));
        }

        // 5. Top-Left Live Impedance Readout Badge
        if (_result is { IsValid: true } res)
        {
            string zText = _input.Kind == TransmissionLineKind.CoupledMicrostrip
                ? $"Zdiff {res.Z0Ohm:F2} Ω · Z0e {res.Z0EvenOhm:F1} / Z0o {res.Z0OddOhm:F1} Ω"
                : $"Z0 = {res.Z0Ohm:F2} Ω  ·  ε_eff = {res.ErEff:F3}";
            var ftZ = MakeText(zText, 11.5, dimBrush, dpi, bold: true);
            dc.DrawText(ftZ, new Point(12.0, 8.0));
        }
    }

    private static void DrawHorizontalDim(DrawingContext dc, Pen pen, Brush textBrush, double x1, double x2, double y, string label, double dpi)
    {
        if (x2 <= x1 + 2.0) return;
        dc.DrawLine(pen, new Point(x1, y), new Point(x2, y));
        dc.DrawLine(pen, new Point(x1, y - 3.5), new Point(x1, y + 3.5));
        dc.DrawLine(pen, new Point(x2, y - 3.5), new Point(x2, y + 3.5));
        DrawCenteredText(dc, label, 0.5 * (x1 + x2), y - 15.0, 10.5, textBrush, dpi, bold: true);
    }

    private static void DrawThicknessCallout(DrawingContext dc, Pen pen, Brush textBrush, double rightX, double topY, double cuH, string label, double dpi)
    {
        double x = rightX + 8.0;
        dc.DrawLine(pen, new Point(rightX + 2.0, topY), new Point(x + 4.0, topY));
        dc.DrawLine(pen, new Point(rightX + 2.0, topY + cuH), new Point(x + 4.0, topY + cuH));
        var ft = MakeText(label, 10.0, textBrush, dpi, bold: false);
        dc.DrawText(ft, new Point(x + 6.0, topY + cuH * 0.5 - ft.Height * 0.5));
    }

    private static void DrawCenteredText(DrawingContext dc, string text, double cx, double topY, double fontSize, Brush brush, double dpi, bool bold = false)
    {
        var ft = MakeText(text, fontSize, brush, dpi, bold);
        dc.DrawText(ft, new Point(cx - ft.Width * 0.5, topY));
    }

    private static FormattedText MakeText(string text, double fontSize, Brush brush, double dpi, bool bold) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? BoldTypeface : NormalTypeface, fontSize, brush, dpi);

    private static SolidColorBrush FrozenBrush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static Pen FrozenPen(Color c, double t) { var p = new Pen(FrozenBrush(c), t); p.Freeze(); return p; }
}
