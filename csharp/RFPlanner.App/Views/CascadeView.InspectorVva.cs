using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class CascadeView
{
    private Slider? _inspectorVvaSlider;
    private TextBlock? _inspectorVvaValTb;
    private TextBlock? _inspectorVvaAttenTb;
    private string? _inspectorVvaStageId;
    private bool _inspectorVvaSyncing;
    private bool _inspectorVvaDragging;

    private bool IsInspectorVvaDraggingFor(string stageId) =>
        _inspectorVvaDragging && string.Equals(_inspectorVvaStageId, stageId, StringComparison.Ordinal);

    private void UpdateInspectorVvaReadoutsInPlace(StageResult sr)
    {
        double attDb = sr.Bypassed ? 0.0 : Math.Max(-sr.StageGainDb, 0.0);
        if (_inspectorVvaAttenTb != null)
            _inspectorVvaAttenTb.Text = $"{attDb:0.##} dB";
        if (_inspectorVvaValTb != null && sr.VvaControlVoltageV.HasValue)
        {
            _inspectorVvaValTb.Text = sr.VvaOutOfCurveRange
                ? Pick($"{sr.VvaControlVoltageV.Value:0.##} V (超曲线)", $"{sr.VvaControlVoltageV.Value:0.##} V (clamped)")
                : $"{sr.VvaControlVoltageV.Value:0.##} V";
            _inspectorVvaValTb.SetResourceReference(TextBlock.ForegroundProperty, sr.VvaOutOfCurveRange ? "WarningTextBrush" : "AccentTextBrush");
        }
    }

    private void AppendInspectorVvaControls(StackPanel host, StageResult sr, Stage? stage, TextBlock attenValLbl)
    {
        _inspectorVvaAttenTb = attenValLbl;
        if (sr.EffectiveAttenuatorType != AttenuatorType.Vva || !sr.VvaControlVoltageV.HasValue || stage == null)
        {
            _inspectorVvaSlider = null;
            _inspectorVvaValTb = null;
            _inspectorVvaStageId = null;
            return;
        }

        _inspectorVvaStageId = sr.Id;
        var curve = stage.EffectiveVvaCurve();
        var (minV, maxV, _, _) = curve.Bounds();
        double curV = Math.Clamp(sr.VvaControlVoltageV.Value, minV, Math.Max(maxV, minV + 0.01));

        var vRow = new DockPanel { Margin = new Thickness(0, 2, 0, 1) };
        var vVal = new TextBlock
        {
            Text = sr.VvaOutOfCurveRange
                ? Pick($"{sr.VvaControlVoltageV.Value:0.##} V (超曲线)", $"{sr.VvaControlVoltageV.Value:0.##} V (clamped)")
                : $"{sr.VvaControlVoltageV.Value:0.##} V",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Typography.SetNumeralAlignment(vVal, FontNumeralAlignment.Tabular);
        vVal.SetResourceReference(TextBlock.ForegroundProperty, sr.VvaOutOfCurveRange ? "WarningTextBrush" : "AccentTextBrush");
        DockPanel.SetDock(vVal, Dock.Right);
        vRow.Children.Add(vVal);
        var vLbl = new TextBlock { Text = Pick("控制电压 Vctrl", "Control Vctrl"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        vLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        vRow.Children.Add(vLbl);
        host.Children.Add(vRow);
        _inspectorVvaValTb = vVal;

        var slider = new Slider
        {
            Minimum = minV,
            Maximum = Math.Max(maxV, minV + 0.01),
            Value = curV,
            SmallChange = Math.Max((maxV - minV) / 50.0, 0.02),
            LargeChange = Math.Max((maxV - minV) / 10.0, 0.1),
            IsEnabled = !sr.Bypassed,
            Margin = new Thickness(0, 1, 0, 3),
            ToolTip = Pick($"拖动实时调节 VVA 控制电压 ({minV:0.##}~{maxV:0.##} V)", $"Drag to scrub VVA control voltage ({minV:0.##}..{maxV:0.##} V)")
        };

        string stId = sr.Id;
        slider.PreviewMouseLeftButtonDown += (_, _) => _inspectorVvaDragging = true;
        slider.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (!_inspectorVvaDragging) return;
            _inspectorVvaDragging = false;
            // Final full refresh after drag ends so every readout row is in sync
            Refresh();
        };
        slider.LostMouseCapture += (_, _) =>
        {
            if (!_inspectorVvaDragging) return;
            _inspectorVvaDragging = false;
            Refresh();
        };
        slider.ValueChanged += (_, e) =>
        {
            if (_inspectorVvaSyncing) return;
            int liveIdx = _app.Project.Stages.FindIndex(x => x.Id == stId);
            if (liveIdx < 0) return;
            _inspectorVvaSyncing = true;
            try
            {
                _app.SetVvaControlVoltageAt(liveIdx, e.NewValue, coalesce: true);
            }
            finally
            {
                _inspectorVvaSyncing = false;
            }
        };

        _inspectorVvaSlider = slider;
        host.Children.Add(slider);
    }
}
