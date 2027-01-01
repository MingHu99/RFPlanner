using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class StageEditorDialog
{
    private VvaCurveSpec? _vvaCurveDraft;
    private bool _vvaSyncing;
    private bool _vvaDraggingCurve;

    private void SyncVvaSliderBoundsAndValue(VvaCurveSpec curve, double voltageV)
    {
        if (VvaCtrlSlider == null) return;
        var (minV, maxV, _, _) = curve.Bounds();
        VvaCtrlSlider.Minimum = minV;
        VvaCtrlSlider.Maximum = Math.Max(maxV, minV + 0.01);
        VvaCtrlSlider.Value = Math.Clamp(voltageV, VvaCtrlSlider.Minimum, VvaCtrlSlider.Maximum);
    }

    private void LoadVvaCurveFromStage(Stage src)
    {
        _vvaCurveDraft = (src.VvaCurve ?? VvaCurveSpec.DefaultPositive5V()).Clone();
        double curAtten = Math.Max(-src.GainDb, 0.0);
        var (solvedV, _) = _vvaCurveDraft.SolveVoltageWithRangeCheck(curAtten);
        _vvaCurveDraft.ControlVoltageV = Math.Round(solvedV, 3);

        _vvaSyncing = true;
        try
        {
            VvaPointsBox.Text = _vvaCurveDraft.FormatPointsText();
            VvaCtrlVoltageBox.Text = _vvaCurveDraft.ControlVoltageV.ToString("0.###", CultureInfo.InvariantCulture);
            SyncVvaSliderBoundsAndValue(_vvaCurveDraft, _vvaCurveDraft.ControlVoltageV);
            VvaPointsBox.Tag = null;
            VvaCtrlVoltageBox.Tag = null;
        }
        finally
        {
            _vvaSyncing = false;
        }
        UpdateVvaHintAndPlot();
    }

    private void ApplyVvaPreset(VvaCurveSpec preset)
    {
        _vvaCurveDraft = preset.Clone();
        double curAtten = TryParse(GainBox, out double g) ? Math.Max(-NormalizePassiveGainInput(g), 0.0) : Math.Max(-_stage.GainDb, 0.0);
        var (solvedV, inRange) = _vvaCurveDraft.SolveVoltageWithRangeCheck(curAtten);
        _vvaCurveDraft.ControlVoltageV = Math.Round(solvedV, 3);

        _vvaSyncing = true;
        try
        {
            VvaPointsBox.Text = _vvaCurveDraft.FormatPointsText();
            VvaCtrlVoltageBox.Text = _vvaCurveDraft.ControlVoltageV.ToString("0.###", CultureInfo.InvariantCulture);
            SyncVvaSliderBoundsAndValue(_vvaCurveDraft, _vvaCurveDraft.ControlVoltageV);
            if (!inRange)
            {
                double clampedAtten = _vvaCurveDraft.EvaluateAttenDb(_vvaCurveDraft.ControlVoltageV);
                GainBox.Text = (-clampedAtten).ToString("0.##", CultureInfo.InvariantCulture);
                NfBox.Text = FormatPassiveEffectiveNf(clampedAtten);
            }
        }
        finally
        {
            _vvaSyncing = false;
        }
        UpdateVvaHintAndPlot();
        RefreshValidationAndImpact();
    }

    private void VvaPresetPos5_Click(object s, RoutedEventArgs e) => ApplyVvaPreset(VvaCurveSpec.DefaultPositive5V());
    private void VvaPresetHmc346_Click(object s, RoutedEventArgs e) => ApplyVvaPreset(VvaCurveSpec.Hmc346Negative3V());
    private void VvaPresetHmc712_Click(object s, RoutedEventArgs e) => ApplyVvaPreset(VvaCurveSpec.Hmc712Negative5V());
    private void VvaPresetLin_Click(object s, RoutedEventArgs e) => ApplyVvaPreset(VvaCurveSpec.LinearDbPerVolt());

    private void VvaCtrlVoltageBox_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _vvaSyncing || _draftKind != StageKind.Attenuator || _attenuatorType != AttenuatorType.Vva) return;
        if (!TryParse(VvaCtrlVoltageBox, out double v))
        {
            RefreshValidationAndImpact();
            return;
        }
        var curve = _vvaCurveDraft ?? VvaCurveSpec.DefaultPositive5V();
        curve.ControlVoltageV = v;
        double attenDb = Math.Round(curve.EvaluateAttenDb(v), 2);
        _vvaSyncing = true;
        try
        {
            SyncVvaSliderBoundsAndValue(curve, v);
            GainBox.Text = (-attenDb).ToString("0.##", CultureInfo.InvariantCulture);
            NfBox.Text = FormatPassiveEffectiveNf(attenDb);
        }
        finally
        {
            _vvaSyncing = false;
        }
        UpdateVvaHintAndPlot();
        RefreshValidationAndImpact();
    }

    private void VvaCtrlSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready || _vvaSyncing || _draftKind != StageKind.Attenuator || _attenuatorType != AttenuatorType.Vva) return;
        ApplyVvaControlVoltageInteractive(e.NewValue);
    }

    private void ApplyVvaControlVoltageInteractive(double rawVoltage)
    {
        var curve = _vvaCurveDraft ?? VvaCurveSpec.DefaultPositive5V();
        var (minV, maxV, _, _) = curve.Bounds();
        double v = Math.Round(Math.Clamp(rawVoltage, minV, maxV), 3);
        curve.ControlVoltageV = v;
        double attenDb = Math.Round(curve.EvaluateAttenDb(v), 2);
        _vvaSyncing = true;
        try
        {
            VvaCtrlVoltageBox.Text = v.ToString("0.###", CultureInfo.InvariantCulture);
            SyncVvaSliderBoundsAndValue(curve, v);
            GainBox.Text = (-attenDb).ToString("0.##", CultureInfo.InvariantCulture);
            NfBox.Text = FormatPassiveEffectiveNf(attenDb);
        }
        finally
        {
            _vvaSyncing = false;
        }
        UpdateVvaHintAndPlot();
        RefreshValidationAndImpact();
    }

    private void ScrubVvaCurveAtPoint(Point pt)
    {
        double w = VvaCurveCanvas.ActualWidth > 40 ? VvaCurveCanvas.ActualWidth : 220;
        const double padL = 32, padR = 10;
        double plotW = Math.Max(w - padL - padR, 20);
        double frac = Math.Clamp((pt.X - padL) / plotW, 0.0, 1.0);
        var curve = _vvaCurveDraft ?? VvaCurveSpec.DefaultPositive5V();
        var (minV, maxV, _, _) = curve.Bounds();
        ApplyVvaControlVoltageInteractive(minV + frac * (maxV - minV));
    }

    private void VvaCurveCanvas_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_ready || _draftKind != StageKind.Attenuator || _attenuatorType != AttenuatorType.Vva) return;
        _vvaDraggingCurve = true;
        VvaCurveCanvas.CaptureMouse();
        ScrubVvaCurveAtPoint(e.GetPosition(VvaCurveCanvas));
    }

    private void VvaCurveCanvas_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_vvaDraggingCurve) return;
        ScrubVvaCurveAtPoint(e.GetPosition(VvaCurveCanvas));
    }

    private void VvaCurveCanvas_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_vvaDraggingCurve) return;
        _vvaDraggingCurve = false;
        VvaCurveCanvas.ReleaseMouseCapture();
    }

    private void VvaCurveCanvas_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _vvaDraggingCurve = false;
    }

    private void SyncVvaControlVoltageFromGainBox()
    {
        if (_vvaSyncing || _draftKind != StageKind.Attenuator || _attenuatorType != AttenuatorType.Vva) return;
        if (!TryParse(GainBox, out double g)) return;
        double attenDb = Math.Max(-NormalizePassiveGainInput(g), 0.0);
        var curve = _vvaCurveDraft ?? VvaCurveSpec.DefaultPositive5V();
        var (solvedV, _) = curve.SolveVoltageWithRangeCheck(attenDb);
        curve.ControlVoltageV = Math.Round(solvedV, 3);
        _vvaSyncing = true;
        try
        {
            VvaCtrlVoltageBox.Text = curve.ControlVoltageV.ToString("0.###", CultureInfo.InvariantCulture);
            SyncVvaSliderBoundsAndValue(curve, curve.ControlVoltageV);
        }
        finally
        {
            _vvaSyncing = false;
        }
        UpdateVvaHintAndPlot();
    }

    private void VvaPointsBox_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _vvaSyncing || _draftKind != StageKind.Attenuator || _attenuatorType != AttenuatorType.Vva) return;
        if (VvaCurveSpec.TryParsePointsText(VvaPointsBox.Text, out var pts, out _, out _))
        {
            _vvaCurveDraft ??= new VvaCurveSpec();
            _vvaCurveDraft.Points = pts;
            if (TryParse(GainBox, out double g))
            {
                double attenDb = Math.Max(-NormalizePassiveGainInput(g), 0.0);
                var (solvedV, _) = _vvaCurveDraft.SolveVoltageWithRangeCheck(attenDb);
                _vvaCurveDraft.ControlVoltageV = Math.Round(solvedV, 3);
                _vvaSyncing = true;
                try
                {
                    VvaCtrlVoltageBox.Text = _vvaCurveDraft.ControlVoltageV.ToString("0.###", CultureInfo.InvariantCulture);
                    SyncVvaSliderBoundsAndValue(_vvaCurveDraft, _vvaCurveDraft.ControlVoltageV);
                }
                finally
                {
                    _vvaSyncing = false;
                }
            }
            else
            {
                _vvaSyncing = true;
                try { SyncVvaSliderBoundsAndValue(_vvaCurveDraft, _vvaCurveDraft.ControlVoltageV); }
                finally { _vvaSyncing = false; }
            }
            UpdateVvaHintAndPlot();
        }
        RefreshValidationAndImpact();
    }

    private void VvaCurveCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => RenderVvaCurvePreview();

    private void UpdateVvaHintAndPlot()
    {
        if (VvaRangeHintText == null) return;
        var curve = _vvaCurveDraft ?? VvaCurveSpec.DefaultPositive5V();
        var (minV, maxV, minA, maxA) = curve.Bounds();
        double curAtten = TryParse(GainBox, out double g) ? Math.Max(-NormalizePassiveGainInput(g), 0.0) : Math.Max(-_stage.GainDb, 0.0);
        bool inRange = curAtten >= minA - 1e-4 && curAtten <= maxA + 1e-4;
        VvaRangeHintText.Text = inRange
            ? Pick($"范围 {minV:0.##}~{maxV:0.##} V · {minA:0.#}~{maxA:0.#} dB", $"Span {minV:0.##}..{maxV:0.##} V · {minA:0.#}..{maxA:0.#} dB")
            : Pick($"⚠ 当前 {curAtten:0.#} dB 超出曲线 {minA:0.#}~{maxA:0.#} dB", $"⚠ {curAtten:0.#} dB outside curve {minA:0.#}..{maxA:0.#} dB");
        VvaRangeHintText.SetResourceReference(TextBlock.ForegroundProperty, inRange ? "TextMutedBrush" : "WarningTextBrush");
        RenderVvaCurvePreview();
    }

    private void RenderVvaCurvePreview()
    {
        if (VvaCurveCanvas == null) return;
        VvaCurveCanvas.Children.Clear();
        double w = VvaCurveCanvas.ActualWidth > 40 ? VvaCurveCanvas.ActualWidth : 220;
        double h = VvaCurveCanvas.ActualHeight > 30 ? VvaCurveCanvas.ActualHeight : 96;

        var curve = _vvaCurveDraft ?? VvaCurveSpec.DefaultPositive5V();
        var pts = curve.NormalizedPoints();
        if (pts.Count < 2) return;

        var (minV, maxV, minA, maxA) = curve.Bounds();
        double spanV = Math.Max(maxV - minV, 1e-3);
        double loA = Math.Max(0.0, Math.Floor(minA * 0.9));
        double hiA = Math.Max(loA + 1.0, Math.Ceiling(maxA * 1.05));
        double spanA = hiA - loA;

        double padL = 32, padR = 10, padT = 10, padB = 18;
        double plotW = Math.Max(w - padL - padR, 20);
        double plotH = Math.Max(h - padT - padB, 20);

        double MapX(double v) => padL + (v - minV) / spanV * plotW;
        double MapY(double a) => padT + (1.0 - (a - loA) / spanA) * plotH;

        // Horizontal guide lines (top / mid / bottom)
        for (int i = 0; i <= 2; i++)
        {
            double frac = i / 2.0;
            double aVal = loA + frac * spanA;
            double y = MapY(aVal);
            var hLine = new Line
            {
                X1 = padL, X2 = w - padR, Y1 = y, Y2 = y,
                StrokeThickness = i == 0 ? 1.0 : 0.7,
                StrokeDashArray = i == 0 ? null : new DoubleCollection { 2, 2 }
            };
            hLine.SetResourceReference(Shape.StrokeProperty, "HairlineBrush");
            VvaCurveCanvas.Children.Add(hLine);

            var lbl = new TextBlock { Text = $"{aVal:0.#}", FontSize = 10.0 };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Canvas.SetLeft(lbl, 2);
            Canvas.SetTop(lbl, y - 6);
            VvaCurveCanvas.Children.Add(lbl);
        }

        // Y-axis line & X-axis endpoint labels
        var yAxis = new Line { X1 = padL, X2 = padL, Y1 = padT, Y2 = padT + plotH, StrokeThickness = 1.0 };
        yAxis.SetResourceReference(Shape.StrokeProperty, "HairlineBrush");
        VvaCurveCanvas.Children.Add(yAxis);

        var minVLbl = new TextBlock { Text = $"{minV:0.#}V", FontSize = 10.0 };
        minVLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        Canvas.SetLeft(minVLbl, padL - 2);
        Canvas.SetTop(minVLbl, padT + plotH + 2);
        VvaCurveCanvas.Children.Add(minVLbl);

        var maxVLbl = new TextBlock { Text = $"{maxV:0.#}V", FontSize = 10.0 };
        maxVLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        Canvas.SetLeft(maxVLbl, Math.Max(padL + 28, w - padR - 28));
        Canvas.SetTop(maxVLbl, padT + plotH + 2);
        VvaCurveCanvas.Children.Add(maxVLbl);

        // Polyline curve + sample nodes
        var poly = new Polyline { StrokeThickness = 1.8 };
        poly.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
        foreach (var p in pts)
            poly.Points.Add(new Point(MapX(p.VoltageV), MapY(p.AttenDb)));
        VvaCurveCanvas.Children.Add(poly);

        foreach (var p in pts)
        {
            var dot = new Ellipse { Width = 4.5, Height = 4.5 };
            dot.SetResourceReference(Shape.FillProperty, "AccentBrush");
            Canvas.SetLeft(dot, MapX(p.VoltageV) - 2.25);
            Canvas.SetTop(dot, MapY(p.AttenDb) - 2.25);
            VvaCurveCanvas.Children.Add(dot);
        }

        // Active operating point marker
        double opV = TryParse(VvaCtrlVoltageBox, out double parsedV) ? parsedV : curve.ControlVoltageV;
        double clampedV = Math.Clamp(opV, minV, maxV);
        double opA = curve.EvaluateAttenDb(clampedV);
        double ox = MapX(clampedV);
        double oy = MapY(opA);
        bool opOut = opV < minV - 1e-4 || opV > maxV + 1e-4;
        string opBrushKey = opOut ? "WarningTextBrush" : "AccentBrush";

        var opGuide = new Line
        {
            X1 = ox, X2 = ox, Y1 = padT, Y2 = padT + plotH,
            StrokeThickness = 0.8, StrokeDashArray = new DoubleCollection { 2, 2 }, Opacity = 0.7
        };
        opGuide.SetResourceReference(Shape.StrokeProperty, opBrushKey);
        VvaCurveCanvas.Children.Add(opGuide);

        var ring = new Ellipse { Width = 8.5, Height = 8.5, StrokeThickness = 1.8 };
        ring.SetResourceReference(Shape.StrokeProperty, opBrushKey);
        ring.SetResourceReference(Shape.FillProperty, "GlassCardBrush");
        Canvas.SetLeft(ring, ox - 4.25);
        Canvas.SetTop(ring, oy - 4.25);
        VvaCurveCanvas.Children.Add(ring);

        var opTag = new TextBlock
        {
            Text = $"{clampedV:0.##}V → {opA:0.#}dB",
            FontSize = 10.0,
            FontWeight = FontWeights.SemiBold
        };
        opTag.SetResourceReference(TextBlock.ForegroundProperty, opBrushKey);
        double tagX = ox + 6 + 78 > w - padR ? Math.Max(padL + 2, ox - 80) : ox + 6;
        double tagY = oy - 15 < padT ? oy + 4 : oy - 15;
        Canvas.SetLeft(opTag, tagX);
        Canvas.SetTop(opTag, tagY);
        VvaCurveCanvas.Children.Add(opTag);
    }

    private bool ValidateVvaCurveInputs(List<string> errors, List<string> notices)
    {
        bool hasErr = false;
        if (!VvaCurveSpec.TryParsePointsText(VvaPointsBox.Text, out var pts, out string errZh, out string errEn))
        {
            VvaPointsBox.Tag = "Invalid";
            errors.Add(Pick(errZh, errEn));
            hasErr = true;
        }
        else
        {
            VvaPointsBox.Tag = null;
            var testCurve = new VvaCurveSpec { Points = pts };
            if (!testCurve.IsMonotonic())
                notices.Add(Pick("压控曲线非严格单调，反查控制电压将取首段匹配点", "VVA curve is non-monotonic; voltage lookup uses first matching segment"));
        }

        if (!TryParse(VvaCtrlVoltageBox, out double cv))
        {
            VvaCtrlVoltageBox.Tag = "Invalid";
            errors.Add(Pick("控制电压须为数字", "Control voltage must be numeric"));
            hasErr = true;
        }
        else
        {
            var curve = _vvaCurveDraft ?? VvaCurveSpec.DefaultPositive5V();
            var (minV, maxV, _, _) = curve.Bounds();
            if (cv < minV - 1e-4 || cv > maxV + 1e-4)
            {
                VvaCtrlVoltageBox.Tag = "Clamped";
                notices.Add(Pick($"控制电压超出曲线范围 ({minV:0.##}~{maxV:0.##} V)，按端点钳位", $"Control voltage outside curve ({minV:0.##}..{maxV:0.##} V), clamped to endpoint"));
            }
            else
            {
                VvaCtrlVoltageBox.Tag = null;
            }
        }
        return !hasErr;
    }
}
