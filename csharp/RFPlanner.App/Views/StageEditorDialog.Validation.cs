using System.IO;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class StageEditorDialog
{
    private void RefreshS2pStatusDisplay()
    {
        if (_draftKind == StageKind.SwitchFilterBank)
        {
            _draftS2p = null;
            _draftS2pError = null;
            return;
        }
        string? curPath = _s2pManuallyEdited ? _draftS2pPath : (_pickedFromLibrary ? _pickedS2pStoredPath : _stage.S2pPath);
        _draftS2p = null;
        _draftS2pError = null;
        bool edited = _s2pManuallyEdited || _pickedFromLibrary;
        if (!edited)
            _draftS2p = _app.S2pMap.GetValueOrDefault(_stage.Id);
        else if (!string.IsNullOrWhiteSpace(curPath))
        {
            try
            {
                string? dir = Path.GetDirectoryName(_app.CurrentFilePath);
                string? resolved = _s2pManuallyEdited ? curPath : AppController.ResolveStageS2pPath(curPath, dir);
                if (resolved == null) throw new FileNotFoundException(Pick("找不到所选文件", "Selected file not found"));
                _draftS2p = ProjectStorage.LoadTouchstoneFile(resolved);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
            {
                _draftS2pError = Pick($"S2P 加载失败，重新选择或清除后再保存。{ex.Message}", $"S2P load failed; reselect or clear before saving. {ex.Message}");
            }
        }
        bool has = !string.IsNullOrWhiteSpace(curPath) || _draftS2p != null;
        StageS2pStatusText.Text = _draftS2p != null ? Pick($"S2P 已绑定 · {_draftS2p.Name}", $"S2P Bound · {_draftS2p.Name}")
            : has ? Pick($"S2P 未载入 · {Path.GetFileName(curPath)}", $"S2P Missing · {Path.GetFileName(curPath)}") : Pick("未绑定", "Not bound");
        StageS2pStatusText.SetResourceReference(TextBlock.ForegroundProperty,
            _draftS2p != null ? "SuccessTextBrush" : has ? "WarningTextBrush" : "TextSecondaryBrush");
        ClearStageS2pBtn.Visibility = has ? Visibility.Visible : Visibility.Collapsed;

        // S2P Frequency Coverage Check against this stage's active operating frequency (M5 Pin 4)
        if (!has)
        {
            StageS2pCoverageText.Visibility = Visibility.Collapsed;
            return;
        }
        var ts = _draftS2p;
        if (ts != null && ts.Points.Count > 0)
        {
            double fMin = ts.Points[0].FreqMhz;
            double fMax = ts.Points[^1].FreqMhz;
            double fOp = GetStageFreqInMhz();
            bool covered = fOp >= fMin - 1e-3 && fOp <= fMax + 1e-3;
            StageS2pCoverageText.Text = covered
                ? Pick($"✓ 覆盖当前工作频点 {CascadeEngine.FormatFreq(fOp)}（实测 {CascadeEngine.FormatFreq(fMin)} ~ {CascadeEngine.FormatFreq(fMax)}，{ts.Points.Count} 点）", $"✓ Covers operating point {CascadeEngine.FormatFreq(fOp)} ({CascadeEngine.FormatFreq(fMin)} ~ {CascadeEngine.FormatFreq(fMax)}, {ts.Points.Count} pts)")
                : Pick($"⚠ 当前工作频点 {CascadeEngine.FormatFreq(fOp)} 超出实测频段（仅 {CascadeEngine.FormatFreq(fMin)} ~ {CascadeEngine.FormatFreq(fMax)}，将边界外推）", $"⚠ Operating point {CascadeEngine.FormatFreq(fOp)} is outside S2P span ({CascadeEngine.FormatFreq(fMin)} ~ {CascadeEngine.FormatFreq(fMax)}; edge-clamped)");
            StageS2pCoverageText.SetResourceReference(TextBlock.ForegroundProperty, covered ? "SuccessTextBrush" : "WarningTextBrush");
            StageS2pCoverageText.Visibility = Visibility.Visible;
        }
        else
        {
            StageS2pCoverageText.Text = _draftS2pError ?? Pick("当前使用标称参数，请重新选择有效的 S2P 文件。", "Using nominal parameters; reselect a valid S2P file.");
            StageS2pCoverageText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            StageS2pCoverageText.Visibility = Visibility.Visible;
        }
    }

    private void BindStageS2p_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Pick($"为 S{_stageIdx + 1} 绑定 Touchstone S2P 文件", $"Bind Touchstone S2P File for S{_stageIdx + 1}"),
            Filter = Pick("Touchstone S2P (*.s2p)|*.s2p|所有文件 (*.*)|*.*", "Touchstone S2P (*.s2p)|*.s2p|All Files (*.*)|*.*")
        };
        if (dlg.ShowDialog(this) == true) SetDraftS2pPath(dlg.FileName);
    }

    private void ClearStageS2p_Click(object sender, RoutedEventArgs e) => SetDraftS2pPath(null);

    internal void SetDraftS2pPath(string? path)
    {
        _s2pManuallyEdited = true;
        _draftS2pPath = path;
        RefreshS2pStatusDisplay();
        RefreshValidationAndImpact();
    }

    private bool RefreshValidationAndImpact()
    {
        if (!_ready) return true;
        var errors = new List<string>();
        var notices = new List<string>();

        void CheckReq(TextBox box, string label, double? minClamp = null, double? maxClamp = null)
        {
            if (box.IsReadOnly) { box.Tag = null; return; }
            if (!TryParse(box, out double v))
            {
                box.Tag = "Invalid";
                errors.Add(Pick($"{label}须为数字", $"{label} must be numeric"));
                return;
            }
            if ((minClamp.HasValue && v < minClamp.Value) || (maxClamp.HasValue && v > maxClamp.Value))
            {
                box.Tag = "Clamped";
                notices.Add(Pick($"{label}超界将自动限幅", $"{label} out of range (auto-clamped)"));
            }
            else box.Tag = null;
        }

        void CheckOpt(TextBox box, string label, double? minClamp = null, double? maxClamp = null)
        {
            string raw = (box.Text ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) { box.Tag = null; return; }
            if (!TryParse(box, out double v))
            {
                box.Tag = "Invalid";
                errors.Add(Pick($"{label}须为数字", $"{label} must be numeric"));
                return;
            }
            if ((minClamp.HasValue && v < minClamp.Value) || (maxClamp.HasValue && v > maxClamp.Value))
            {
                box.Tag = "Clamped";
                notices.Add(Pick($"{label}超界将自动限幅", $"{label} out of range (auto-clamped)"));
            }
            else box.Tag = null;
        }

        if (_draftKind != StageKind.SwitchFilterBank)
        {
            CheckReq(GainBox, _draftKind.IsPassive() ? Pick("插损 IL", "IL") : Pick("增益 G", "Gain"));
            if (_draftKind.IsPassive() && TryParse(GainBox, out double rawIl))
            {
                double signedG = NormalizePassiveGainInput(rawIl);
                if (_draftKind == StageKind.Coupler)
                {
                    double maxG = new Stage { Kind = StageKind.Coupler, CouplerCouplingDb = _couplerCouplingDb, CouplerIsCoupledPort = _couplerIsCoupledPort }.CouplerMaxGainDb();
                    if (signedG > maxG + 1e-9)
                    {
                        signedG = maxG;
                        GainBox.Tag = "Clamped";
                        notices.Add(Pick($"耦合器最小物理插损为 {-maxG:0.##} dB，保存将自动限幅", $"Coupler min physical loss is {-maxG:0.##} dB (clamped on save)"));
                    }
                }
                double absIl = Math.Max(-signedG, 0.0);
                GainLbl.Text = Pick("插损 IL (dB)", "IL (dB)");
                string effGainTip = Pick($"等效增益 G = −{absIl:0.##} dB", $"Effective Gain G = −{absIl:0.##} dB");
                GainLbl.ToolTip = effGainTip;
                GainBox.ToolTip = effGainTip;
            }
        }
        else
        {
            GainBox.Tag = null;
        }
        if (!_draftKind.IsPassive()) CheckReq(NfBox, "NF", 0.0);
        else NfBox.Tag = null;
        CheckOpt(Oip3Box, Ip3Lbl.Text);
        CheckOpt(Oip2Box, Ip2Lbl.Text);
        CheckOpt(Op1Box, P1Lbl.Text);
        CheckReq(VswrInBox, "VSWR In", 1.0, 20.0);
        CheckReq(VswrOutBox, "VSWR Out", 1.0, 20.0);
        CheckReq(GainTolBox, Pick("±G 容差", "±G Tol"), 0.0);
        CheckReq(NfTolBox, Pick("±NF 容差", "±NF Tol"), 0.0);
        CheckReq(Oip3TolBox, Pick("±OIP3 容差", "±OIP3 Tol"), 0.0);
        CheckOpt(MaxPinBox, Pick("耐受 Pin", "Max Pin"));
        if (StageKindUsesDcPower())
        {
            CheckOpt(DcVoltBox, Pick("供电 Vdc", "Supply Vdc"), 0.0);
            CheckOpt(DcCurrBox, Pick("电流 Idc", "Current Idc"), 0.0);
        }
        else
        {
            DcVoltBox.Tag = null;
            DcCurrBox.Tag = null;
        }
        CheckOpt(UnitCostBox, Pick("BOM 单价", "BOM Unit Cost"), 0.0);
        if (_app.Project.ActiveState > 0)
        {
            CheckReq(StateDeltaGainBox, Pick("状态增益偏移", "State ΔGain"));
            if (!_draftKind.IsPassive()) CheckReq(StateDeltaNfBox, Pick("状态噪声偏移", "State ΔNF"));
            else StateDeltaNfBox.Tag = null;
        }
        else
        {
            StateDeltaGainBox.Tag = null;
            StateDeltaNfBox.Tag = null;
        }

        bool idErr = string.IsNullOrWhiteSpace(NameBox.Text);
        NameBox.Tag = idErr ? "Invalid" : null;
        ValidateStageSpecificInputs(errors, notices);
        CheckOpt(TdRefTempBox, Pick("温漂参考温度", "Drift Ref Temp"), -100.0, 150.0);
        CheckOpt(TdGainBox, "ΔG/°C", -1.0, 1.0);
        CheckOpt(TdNfBox, "ΔNF/°C", -1.0, 1.0);
        CheckOpt(TdOip3Box, "ΔOIP3/°C", -1.0, 1.0);
        CheckOpt(TdOp1dbBox, "ΔOP1dB/°C", -1.0, 1.0);
        if (!Stage.TryParseFreqParamTable(FreqParamTableBox.Text, out _, out string? fpErr) && !string.IsNullOrEmpty(fpErr))
        {
            FreqParamTableBox.Tag = "Invalid";
            errors.Add(fpErr);
        }
        else
        {
            FreqParamTableBox.Tag = null;
        }
        bool hasTdGain = TryParse(TdGainBox, out double tdg) && Math.Abs(tdg) > 1e-9;
        bool hasStateGainOv = _app.Project.ActiveState > 0 && TryParse(StateDeltaGainBox, out double sdg) && Math.Abs(sdg) > 1e-9;
        if (hasTdGain && hasStateGainOv)
            notices.Add(Pick("当前级同时配置了温漂 ΔG/°C 与非标称工况增益偏移，两者会叠加计算，请确认未重复计入温漂",
                "Both TempDrift ΔG/°C and state ΔGain are set; they combine additively — avoid double-counting temperature drift"));
        if (_draftS2pError != null) errors.Add(_draftS2pError);
        if (idErr) errors.Add(Pick("器件名称不能为空", "Stage name is required"));

        bool ok = errors.Count == 0;
        SaveBtn.IsEnabled = ok;
        if (!ok)
        {
            ValidationBanner.SetResourceReference(Border.BackgroundProperty, "DangerSoftBrush");
            ValidationBanner.SetResourceReference(Border.BorderBrushProperty, "DangerBorderBrush");
            ValidationBannerText.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
            ValidationBannerText.Text = Pick("输入校验未通过：", "Validation failed: ") + string.Join(Pick("；", "; "), errors);
            ValidationBanner.Visibility = Visibility.Visible;
        }
        else if (notices.Count > 0)
        {
            ValidationBanner.SetResourceReference(Border.BackgroundProperty, "WarningSoftBrush");
            ValidationBanner.SetResourceReference(Border.BorderBrushProperty, "WarningBorderBrush");
            ValidationBannerText.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
            ValidationBannerText.Text = Pick("数值范围提示：", "Range notice: ") + string.Join(Pick("；", "; "), notices);
            ValidationBanner.Visibility = Visibility.Visible;
        }
        else
        {
            ValidationBanner.Visibility = Visibility.Collapsed;
        }

        // Right Side Panel (or Top Compact Bar for SwitchFilterBank): Structured Before -> After + Δ Cascade Impact
        ImpactSidePanel.Children.Clear();
        ImpactCompactPanel.Children.Clear();
        void AddImpactPlaceholder(string message)
        {
            var sideTb = new TextBlock { Text = message, FontSize = 11, TextWrapping = TextWrapping.Wrap };
            sideTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            ImpactSidePanel.Children.Add(sideTb);
            var compactTb = new TextBlock { Text = message, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            compactTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            ImpactCompactPanel.Children.Add(compactTb);
        }
        if (!ok)
        {
            AddImpactPlaceholder(Pick("修正红色校验项后将实时刷新整机影响", "Fix highlighted inputs to preview live cascade impact"));
        }
        else if (_baselineSummary != null)
        {
            try
            {
                var projClone = _app.Project.Clone();
                var draft = BuildDraftStage();
                projClone.Stages[_stageIdx] = draft;
                ApplyStateEdits(projClone.States, draft);
                var map = _app.S2pMap;
                if (_s2pManuallyEdited || _pickedFromLibrary)
                {
                    map = new Dictionary<string, Touchstone2Port>(map);
                    if (_draftS2p != null) map[draft.Id] = _draftS2p;
                    else map.Remove(draft.Id);
                }
                var nextEval = CascadeEngine.EvaluateChain(projClone, map);
                var nextSum = nextEval.Summary;
                double? nextMinP1 = nextEval.Stages.Where(s => !s.Bypassed && s.BackoffToP1db.HasValue).Select(s => s.BackoffToP1db).Min();
                bool compactMode = _draftKind == StageKind.SwitchFilterBank;

                void AddImpactRow(string label, double? beforeVal, double? afterVal, string unit, bool lowerIsBetter = false, bool isLast = false)
                {
                    bool changed = beforeVal.HasValue && afterVal.HasValue && Math.Abs(afterVal.Value - beforeVal.Value) > 0.005;
                    string bStr = beforeVal.HasValue ? $"{beforeVal.Value:0.00}" : "—";
                    string aStr = afterVal.HasValue ? $"{afterVal.Value:0.00}" : "—";
                    if (compactMode)
                    {
                        var chip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 14, 1) };
                        var l = new TextBlock { Text = $"{label.Split(' ')[0]} ", FontSize = 12.0 };
                        l.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                        var v = new TextBlock
                        {
                            Text = changed ? $"{bStr}→{aStr}{unit}" : $"{aStr}{unit}",
                            FontSize = 12.0,
                            FontWeight = FontWeights.Bold
                        };
                        System.Windows.Documents.Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
                        v.SetResourceReference(TextBlock.ForegroundProperty, changed ? "AccentTextBrush" : "TextPrimaryBrush");
                        chip.Children.Add(l);
                        chip.Children.Add(v);
                        ImpactCompactPanel.Children.Add(chip);
                        return;
                    }
                    var row = new Border
                    {
                        BorderThickness = isLast ? new Thickness(0) : new Thickness(0, 0, 0, 1),
                        Padding = new Thickness(0, 5, 0, 5)
                    };
                    if (!isLast) row.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
                    var sp = new StackPanel();
                    var top = new DockPanel();
                    if (changed)
                    {
                        double d = afterVal!.Value - beforeVal!.Value;
                        bool improved = lowerIsBetter ? d < 0 : d > 0;
                        var dtb = new TextBlock
                        {
                            Text = $"{d:+0.00;-0.00;0.00}", FontSize = 12.0, FontWeight = FontWeights.Bold,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        dtb.SetResourceReference(TextBlock.ForegroundProperty, improved ? "SuccessTextBrush" : "WarningTextBrush");
                        DockPanel.SetDock(dtb, Dock.Right);
                        top.Children.Add(dtb);
                    }
                    var ltb = new TextBlock { Text = label, FontSize = 12.0 };
                    ltb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                    top.Children.Add(ltb);
                    sp.Children.Add(top);

                    var vtb = new TextBlock
                    {
                        Text = changed ? $"{bStr} → {aStr} {unit}" : $"{aStr} {unit}",
                        FontSize = 12, FontWeight = FontWeights.Bold,
                        Margin = new Thickness(0, 1, 0, 0)
                    };
                    System.Windows.Documents.Typography.SetNumeralAlignment(vtb, FontNumeralAlignment.Tabular);
                    vtb.SetResourceReference(TextBlock.ForegroundProperty, changed ? "AccentTextBrush" : "TextPrimaryBrush");
                    sp.Children.Add(vtb);
                    row.Child = sp;
                    ImpactSidePanel.Children.Add(row);
                }

                bool isTx = nextSum.Direction == ChainDirection.Transmit;
                AddImpactRow(Pick("∑Gain 级联增益", "∑Gain Cascade"), _baselineSummary.TotalGainDb, nextSum.TotalGainDb, "dB");
                AddImpactRow(Pick("∑NF 噪声系数", "∑NF Noise Fig"), _baselineSummary.TotalNfDb, nextSum.TotalNfDb, "dB", lowerIsBetter: true);
                AddImpactRow(isTx ? Pick("∑OIP3 截点", "∑OIP3 Intercept") : Pick("∑IIP3 截点", "∑IIP3 Intercept"),
                    isTx ? _baselineSummary.TotalOip3Dbm : _baselineSummary.TotalIip3Dbm,
                    isTx ? nextSum.TotalOip3Dbm : nextSum.TotalIip3Dbm, "dBm");
                AddImpactRow(Pick("∑OP1dB 压缩点", "∑OP1dB Comp"), _baselineSummary.TotalOp1dbDbm, nextSum.TotalOp1dbDbm, "dBm");
                AddImpactRow(Pick("最小P1 裕量", "MinP1 Margin"), _baselineMinP1, nextMinP1, "dB");
                AddImpactRow(Pick("整机直流功耗", "DC Power"), _baselineSummary.TotalDcPowerW, nextSum.TotalDcPowerW, "W", lowerIsBetter: true, isLast: true);
            }
            catch
            {
                AddImpactPlaceholder(Pick("实时链路影响预览待就绪", "Live cascade preview pending"));
            }
        }
        return ok;
    }
}
