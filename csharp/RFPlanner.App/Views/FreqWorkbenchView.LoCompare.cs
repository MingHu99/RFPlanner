using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

/// <summary>
/// Compact 36px engineer-focused High/Low-Side LO switcher paired with IF bandwidth and LO coverage telemetry.
/// </summary>
public partial class FreqWorkbenchView
{
    private void RefreshLoCompareStrip(EvaluationResult eval, int stageIdx, SpurAnalysisConfig? focusedSpurCfg)
    {
        if (_upperCollapsed || stageIdx < 0 || stageIdx >= _app.Project.Stages.Count)
        {
            _lastLoComparison = null;
            LoCompareStrip.Visibility = Visibility.Collapsed;
            return;
        }

        var cmp = LoInjectionAdvisor.CompareDownConversion(
            _app.Project,
            eval,
            stageIdx,
            thresholdDbc: _app.WhatIfThresholdDbc,
            maxOrder: _app.SpurMaxOrder,
            activeOverrideCfg: focusedSpurCfg,
            manualPreRejOverride: _app.SpurManualPreRejOverride);
        _lastLoComparison = cmp;

        bool isUp = cmp.IsUpConvert;
        string bwText = FormatKpiFreq(cmp.IfBandwidthMhz);
        string outBandText = $"{FormatDisplayVal(cmp.IfLowMhz)}~{FormatDisplayVal(cmp.IfHighMhz)} {UnitSuffix}";
        string activeLoSpan = cmp.ActiveIsSweptLo
            ? Pick($"LO 范围 {FormatDisplayVal(cmp.ActiveLoMinMhz)}~{FormatDisplayVal(cmp.ActiveLoMaxMhz)} {UnitSuffix}", $"LO {FormatDisplayVal(cmp.ActiveLoMinMhz)}~{FormatDisplayVal(cmp.ActiveLoMaxMhz)} {UnitSuffix}")
            : $"LO {FormatKpiFreq(cmp.ActiveLoMhz)} ({(cmp.AutoTrackLo ? Pick("跟踪", "Track") : Pick("定频", "Fixed"))})";

        if (!cmp.IsApplicable || cmp.HighSide == null || cmp.LowSide == null)
        {
            if (isUp)
            {
                LoCompareStrip.Visibility = Visibility.Visible;
                LoCompareDownGrid.Visibility = Visibility.Collapsed;
                LoCompareUpSummary.Visibility = Visibility.Visible;
                LoUpModeBadgeText.Text = Pick($"S{stageIdx + 1} 上变频", $"S{stageIdx + 1} Up-Conv");
                string rejTag = cmp.ActiveFilterRejDb > 0.1
                    ? Pick($"后级抑 {cmp.ActiveFilterRejDb:F0} dB", $"Post-Filt {cmp.ActiveFilterRejDb:F0} dB")
                    : Pick("无后级滤", "No Post-Filt");
                LoCompareUpText.Text = Pick(
                    $"{activeLoSpan} · 射频带宽 {bwText} ({outBandText}) · {rejTag}",
                    $"{activeLoSpan} · RF BW {bwText} ({outBandText}) · {rejTag}");
                return;
            }
            LoCompareStrip.Visibility = Visibility.Collapsed;
            return;
        }

        LoCompareStrip.Visibility = Visibility.Visible;
        LoCompareUpSummary.Visibility = Visibility.Collapsed;
        LoCompareDownGrid.Visibility = Visibility.Visible;

        LoCompareStageLbl.Text = $"S{stageIdx + 1}";
        LoCompareStageLbl.ToolTip = isUp
            ? $"{cmp.StageLabel} · IF {FormatKpiFreq(cmp.FreqInMhz)} → RF {FormatKpiFreq(cmp.FreqOutMhz)}"
            : $"{cmp.StageLabel} · RF {FormatKpiFreq(cmp.FreqInMhz)} → IF {FormatKpiFreq(cmp.FreqOutMhz)}";

        LoHighLabelText.Text = isUp ? Pick("高本振 (LO−IF)", "High LO (LO−IF)") : Pick("高本振", "High LO");
        LoLowLabelText.Text = isUp ? Pick("低本振 (IF+LO)", "Low LO (IF+LO)") : Pick("低本振", "Low LO");

        BindCompactLoOption(cmp.HighSide, cmp.SummaryReason, LoCompareHighBtn, LoHighDot, LoHighLabelText, LoHighFreqText, isUp);
        BindCompactLoOption(cmp.LowSide, cmp.SummaryReason, LoCompareLowBtn, LoLowDot, LoLowLabelText, LoLowFreqText, isUp);

        string bandLblCn = isUp ? "射频带宽" : "中频带宽";
        string bandLblEn = isUp ? "RF BW" : "IF BW";
        LoRangeSummaryText.Text = Pick($"{bandLblCn} {bwText} ({outBandText}) · {activeLoSpan}", $"{bandLblEn} {bwText} ({outBandText}) · {activeLoSpan}");
        LoRangeSummaryText.ToolTip = cmp.ActiveIsSweptLo
            ? Pick(
                $"{(isUp ? "输出射频通带" : "中频通带")}：{outBandText}（带宽 {bwText}）\n本振覆盖范围：{FormatDisplayVal(cmp.ActiveLoMinMhz)} ~ {FormatDisplayVal(cmp.ActiveLoMaxMhz)} {UnitSuffix}（跨度 {FormatKpiFreq(cmp.ActiveLoMaxMhz - cmp.ActiveLoMinMhz)}）",
                $"{(isUp ? "RF Output Passband" : "IF Passband")}: {outBandText} (BW {bwText})\nLO Coverage: {FormatDisplayVal(cmp.ActiveLoMinMhz)} ~ {FormatDisplayVal(cmp.ActiveLoMaxMhz)} {UnitSuffix} (Span {FormatKpiFreq(cmp.ActiveLoMaxMhz - cmp.ActiveLoMinMhz)})")
            : Pick(
                $"{(isUp ? "输出射频通带" : "中频通带")}：{outBandText}（带宽 {bwText}）\n当前本振：{FormatKpiFreq(cmp.ActiveLoMhz)}（{(cmp.AutoTrackLo ? $"已开启跟踪；在「分析假设」设置宽带扫频 {(isUp ? "IF" : "RF")} 或添加多频工况即可查看宽带 LO 覆盖范围" : "定频本振")}）",
                $"{(isUp ? "RF Output Passband" : "IF Passband")}: {outBandText} (BW {bwText})\nActive LO: {FormatKpiFreq(cmp.ActiveLoMhz)} ({(cmp.AutoTrackLo ? $"Tracking enabled; set swept {(isUp ? "IF" : "RF")} span in Assumptions or add multi-frequency states to view wideband LO coverage" : "Fixed LO")})");
    }

    private void BindCompactLoOption(
        LoInjectionOption opt,
        string recReason,
        Button btn,
        Ellipse statusDot,
        TextBlock labelText,
        TextBlock freqText,
        bool isUp = false)
    {
        if (!opt.IsFeasible || !opt.LoFreqMhz.HasValue)
        {
            btn.IsEnabled = false;
            btn.Tag = "Infeasible";
            btn.SetResourceReference(Button.BackgroundProperty, "GlassSubtleBrush");
            btn.SetResourceReference(Button.BorderBrushProperty, "HairlineBrush");
            statusDot.SetResourceReference(Shape.FillProperty, "TextMutedBrush");
            labelText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            freqText.Text = Pick("不可行", "Infeasible");
            freqText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            btn.ToolTip = opt.InfeasibleReason ?? Pick("当前频率不可实现", "Not feasible at current frequency");
            return;
        }

        btn.IsEnabled = true;
        btn.Tag = opt.IsCurrent ? "Active" : "Inactive";
        freqText.Text = opt.IsSweptLo
            ? $"{FormatDisplayVal(opt.LoMinMhz!.Value)}~{FormatDisplayVal(opt.LoMaxMhz!.Value)} {UnitSuffix}"
            : FormatKpiFreq(opt.LoFreqMhz.Value);

        if (opt.IsCurrent)
        {
            btn.SetResourceReference(Button.BackgroundProperty, "AccentSoftBrush");
            btn.SetResourceReference(Button.BorderBrushProperty, "AccentBorderBrush");
            labelText.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            freqText.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
        }
        else
        {
            btn.SetResourceReference(Button.BackgroundProperty, "GlassCardBrush");
            btn.SetResourceReference(Button.BorderBrushProperty, "HairlineStrongBrush");
            labelText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            freqText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        }

        // Silent 6px semantic spur indicator dot (Green = clean/pass, Amber = warn, Red = fail)
        string dotKey = !opt.SpurPasses
            ? "DangerBrush"
            : (opt.WorstInBandSpurDbc.HasValue && opt.WorstInBandSpurDbc.Value >= _app.WhatIfThresholdDbc - 10.0
                ? "WarningBrush"
                : "SuccessBrush");
        statusDot.SetResourceReference(Shape.FillProperty, dotKey);

        string modeName = opt.Mode switch
        {
            MixerMode.HighSideDown => Pick("高本振 (LO−RF)", "High LO (LO−RF)"),
            MixerMode.LowSideDown => Pick("低本振 (RF−LO)", "Low LO (RF−LO)"),
            MixerMode.UpConvertDiff => Pick("高本振上变频 (LO−IF)", "High-LO Up-Conv (LO−IF)"),
            MixerMode.UpConvert => Pick("低本振上变频 (IF+LO)", "Low-LO Up-Conv (IF+LO)"),
            _ => opt.Mode.Label()
        };
        string loDesc = opt.IsSweptLo
            ? Pick(
                $"LO 覆盖 {FormatDisplayVal(opt.LoMinMhz!.Value)} ~ {FormatDisplayVal(opt.LoMaxMhz!.Value)} {UnitSuffix}（中心 {FormatKpiFreq(opt.LoFreqMhz.Value)}）",
                $"LO Range {FormatDisplayVal(opt.LoMinMhz!.Value)} ~ {FormatDisplayVal(opt.LoMaxMhz!.Value)} {UnitSuffix} (Center {FormatKpiFreq(opt.LoFreqMhz.Value)})")
            : $"LO = {FormatKpiFreq(opt.LoFreqMhz.Value)}";
        string imgStr = opt.ImageFreqMhz.HasValue ? FormatKpiFreq(opt.ImageFreqMhz.Value) : "—";
        string filtWordCn = isUp ? "后级滤波" : "预选";
        string filtWordEn = isUp ? "Post-filter" : "Preselector";
        string preStr = opt.PreselectorRejDb > 0.1
            ? Pick($"{filtWordCn} {opt.PreselectorRejDb:F0} dB（裕量 {opt.ImageMarginDb:+0;-0;0} dB）", $"{filtWordEn} {opt.PreselectorRejDb:F0} dB (Margin {opt.ImageMarginDb:+0;-0;0} dB)")
            : Pick(isUp ? "无后级滤波" : "无预选", isUp ? "No Post-Filter" : "No Preselector");
        string spurStr = !opt.WorstInBandSpurDbc.HasValue
            ? Pick("无带内杂散", "No in-band spurs")
            : $"{opt.WorstSpurOrder} {opt.WorstInBandSpurDbc.Value:0.#} dBc" + (opt.WorstSpurFormula != null ? $" [{opt.WorstSpurFormula}]" : "");
        string recNote = opt.IsRecommended && !string.IsNullOrWhiteSpace(recReason) ? Pick($" · 建议：{recReason}", $" · Advice: {recReason}") : "";
        btn.ToolTip = Pick(
            $"{modeName} · {loDesc}{recNote}\n{(isUp ? "无用边带" : "镜像")} {imgStr} · {preStr}\n带内杂散：{spurStr}",
            $"{modeName} · {loDesc}{recNote}\n{(isUp ? "Sideband" : "Image")} {imgStr} · {preStr}\nIn-band spurs: {spurStr}");
    }

    private void LoCompareHigh_Click(object sender, RoutedEventArgs e) =>
        ApplyLoInjectionSwitch(_lastLoComparison?.IsUpConvert == true ? MixerMode.UpConvertDiff : MixerMode.HighSideDown);
    private void LoCompareLow_Click(object sender, RoutedEventArgs e) =>
        ApplyLoInjectionSwitch(_lastLoComparison?.IsUpConvert == true ? MixerMode.UpConvert : MixerMode.LowSideDown);

    private void ApplyLoInjectionSwitch(MixerMode targetMode)
    {
        if (_lastLoComparison == null || !_lastLoComparison.IsApplicable || _activeMixerStageIdx < 0)
            return;
        var opt = targetMode is MixerMode.HighSideDown or MixerMode.UpConvertDiff
            ? _lastLoComparison.HighSide
            : _lastLoComparison.LowSide;
        if (opt == null || !opt.IsFeasible || opt.IsCurrent || !opt.LoFreqMhz.HasValue) return;

        var stage = _app.Project.Stages[_activeMixerStageIdx];
        if (stage.Mixer != null && stage.Mixer.Mode == targetMode)
        {
            var eval = _app.GetCachedEval();
            double curLo = _activeMixerStageIdx < eval.Stages.Count
                ? (eval.Stages[_activeMixerStageIdx].EffectiveLoFreqMhz ?? stage.Mixer.LoFreqMhz)
                : stage.Mixer.LoFreqMhz;
            if (Math.Abs(curLo - opt.LoFreqMhz.Value) >= 0.5)
                _app.SetMixerLoMhz(_activeMixerStageIdx, opt.LoFreqMhz.Value);
            return;
        }

        _app.SetMixerMode(
            _activeMixerStageIdx,
            targetMode,
            _lastLoComparison.FreqInMhz,
            keepIfMhz: _lastLoComparison.FreqOutMhz);
    }
}
