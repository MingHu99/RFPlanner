namespace RFPlanner.Core.Localization;

public static partial class Loc
{
    private static void RegisterDialogsCatalog()
    {
        // Core Enum & Model Labels
        Register("Kind.Limiter", "限幅器", "Limiter");
        Register("Kind.Filter", "滤波器", "Filter");
        Register("Kind.SwitchFilterBank", "开关滤波组", "Filter Bank");
        Register("Kind.Amplifier", "放大器", "Amplifier");
        Register("Kind.Equalizer", "均衡器", "Equalizer");
        Register("Kind.Attenuator", "衰减器", "Attenuator");
        Register("Kind.Switch", "开关", "Switch");
        Register("Kind.Splitter", "功分器", "Power Divider");
        Register("Kind.Coupler", "耦合器", "Coupler");
        Register("Kind.Mixer", "混频器", "Mixer");
        Register("Kind.Cable", "传输线", "Cable / Line");
        Register("Kind.Generic", "射频器件", "RF Stage");

        Register("FilterType.LowPass", "低通 LPF", "Low-Pass (LPF)");
        Register("FilterType.HighPass", "高通 HPF", "High-Pass (HPF)");
        Register("FilterType.BandPass", "带通 BPF", "Band-Pass (BPF)");
        Register("FilterType.BandStop", "带阻 BSF", "Band-Stop (BSF)");
        Register("FilterName.LowPass", "低通滤波器", "Low-Pass Filter");
        Register("FilterName.HighPass", "高通滤波器", "High-Pass Filter");
        Register("FilterName.BandPass", "带通滤波器", "Band-Pass Filter");
        Register("FilterName.BandStop", "带阻陷波器", "Band-Stop Filter");

        Register("Splitter.Way2", "一分二 (1:2)", "2-Way (1:2)");
        Register("Splitter.Way3", "一分三 (1:3)", "3-Way (1:3)");
        Register("Splitter.Way4", "一分四 (1:4)", "4-Way (1:4)");
        Register("Splitter.Way8", "一分八 (1:8)", "8-Way (1:8)");

        Register("Switch.Spst", "单刀单掷 SPST", "SPST Switch");
        Register("Switch.Spdt", "单刀双掷 SPDT", "SPDT Switch");
        Register("Switch.Sp4t", "单刀四掷 SP4T", "SP4T Switch");
        Register("Switch.Sp6t", "单刀六掷 SP6T", "SP6T Switch");

        Register("Atten.Dsa", "数控衰减器 DSA", "Digital Step Atten (DSA)");
        Register("Atten.Vva", "压控衰减器 VVA", "Voltage-Var Atten (VVA)");
        Register("Atten.Fixed", "固定衰减器", "Fixed Attenuator");

        Register("MixerMode.HighSideDown", "高本振下变频 |fLO - fRF|", "High-Side LO |fLO - fRF|");
        Register("MixerMode.LowSideDown", "低本振下变频 |fRF - fLO|", "Low-Side LO |fRF - fLO|");
        Register("MixerMode.UpConvert", "低本振上变频 fIF + fLO", "Low-LO Up-Convert fIF + fLO");
        Register("MixerMode.UpConvertDiff", "高本振上变频 |fLO - fIF|", "High-LO Up-Convert |fLO - fIF|");
        Register("MixerNf.Ssb", "SSB 单边带", "SSB (Single Sideband)");
        Register("MixerNf.DsbToSsb", "DSB→SSB (+3dB)", "DSB→SSB (+3 dB)");
        Register("Iip3Method.Coherent", "相干电压叠加", "Coherent Voltage");
        Register("Iip3Method.Rss", "非相干功率叠加 (RSS)", "Non-Coherent Power (RSS)");
        Register("Direction.Receive", "接收链路 (RX)", "Receive Chain (RX)");
        Register("Direction.Transmit", "发射链路 (TX)", "Transmit Chain (TX)");

        Register("Project.WorkBandPending", "待补充", "Not Set");
        Register("Project.OutOfRange.Freq", "频点", "Frequency");
        Register("Project.OutOfRange.Pin", "输入功率", "Input Power");
        Register("Project.OutOfRange.Temp", "温度", "Temperature");
        Register("Project.OutOfRange.Sep", "、", ", ");
        Register("Project.OutOfRange.Suffix", "{0}超出工程范围", "{0} outside project range");

        // Core Spec Compliance Labels
        Register("Spec.Name.Gain", "链路总增益", "Total Cascade Gain");
        Register("Spec.Name.Nf", "级联噪声系数 NF", "Cascade Noise Figure");
        Register("Spec.Name.Op1db", "输出压缩点 OP1dB", "Output P1dB (OP1dB)");
        Register("Spec.Name.Iip3", "系统 IIP3", "System IIP3");
        Register("Spec.Name.Oip3", "输出三阶截点 OIP3", "Output IP3 (OIP3)");
        Register("Spec.Name.Pout", "输出功率 Pout", "Output Power (Pout)");
        Register("Spec.Name.Vswr", "端口驻波 VSWR", "Port VSWR");
        Register("Spec.Name.Spur", "混频带内杂散", "In-Band Mixer Spur");
        Register("Spec.Name.Sfdr", "无杂散动态范围 SFDR", "SFDR");
        Register("Spec.Name.Dc", "整机直流功耗 DC", "Total DC Power");
        Register("Spec.MissingOip3", "缺 OIP3", "No OIP3");
        Register("Spec.MissingOp1db", "缺 OP1dB", "No OP1dB");
        Register("Spec.UnknownMissing", "未知 ({0})", "Unknown ({0})");
        Register("Spec.Incomplete", "数据不全", "Incomplete");
        Register("Spec.InfiniteLinear", "∞ (线性)", "∞ (Linear)");
        Register("Spec.NoInBandSpur", "无带内杂散", "No In-Band");
        Register("Spec.Clean", "洁净", "Clean");

        // ModernMessageDialog
        Register("MsgDlg.DefaultTitle", "提示", "Notice");
        Register("MsgDlg.CloseTip", "关闭 (Esc)", "Close (Esc)");

        // SystemSettingsDialog
        Register("Settings.Title", "工程定义与系统设置", "Project Definition & System Settings");
        Register("Settings.Tab.Requirements", "工程定义", "Project");
        Register("Settings.Tab.Specs", "指标规格", "Specs");
        Register("Settings.Tab.Models", "计算模型", "Models");
        Register("Settings.Tab.Document", "文档信息", "Document");

        Register("Settings.Req.Title", "射频工作条件", "RF Operating Conditions");
        Register("Settings.Req.Direction", "链路方向", "Direction");
        Register("Settings.Req.DirRx", "接收 RX", "Receive (RX)");
        Register("Settings.Req.DirTx", "发射 TX", "Transmit (TX)");
        Register("Settings.Req.FreqStart", "工作频率下限 (MHz)", "Freq Start (MHz)");
        Register("Settings.Req.FreqStop", "工作频率上限 (MHz)", "Freq Stop (MHz)");
        Register("Settings.Req.Bw", "瞬时带宽 (MHz)", "Inst. BW (MHz)");
        Register("Settings.Req.PinMin", "输入功率下限 (dBm)", "Min Pin (dBm)");
        Register("Settings.Req.PinTyp", "典型输入功率 (dBm)", "Typical Pin (dBm)");
        Register("Settings.Req.PinMax", "输入功率上限 (dBm)", "Max Pin (dBm)");
        Register("Settings.Req.TempMin", "温度下限 (°C)", "Min Temp (°C)");
        Register("Settings.Req.TempMax", "温度上限 (°C)", "Max Temp (°C)");
        Register("Settings.Req.Z0", "参考阻抗", "Reference Z0");
        Register("Settings.Req.Z0Custom", "{0} Ω（原值）", "{0} Ω (Custom)");
        Register("Settings.Req.Help", "频率支持 2G、200M、500k。参考阻抗用于功率与电压换算。",
            "Frequency accepts 2G, 200M, or 500k. Reference impedance Z0 is used for power/voltage conversion.");
        Register("Settings.Req.HintBand", "工作频段待补充", "Operating band not set");
        Register("Settings.Req.HintPower", "功率范围待补充", "Power range not set");
        Register("Settings.Req.HintTemp", "温度范围待补充", "Temp range not set");
        Register("Settings.Req.HintArch", "架构不可行 {0} 级", "{0} infeasible stage(s)");
        Register("Settings.Req.Summary", "{0} · 工作频段 {1} · 标称带宽 {2}", "{0} · Band {1} · Nominal BW {2}");
        Register("Settings.Req.SourceOverride", "工况覆写", "State Override");
        Register("Settings.Req.SourceNominal", "标称", "Nominal");
        Register("Settings.Req.PointSummary",
            "当前工作点  {0} · {1} · {2} dBm · {3} °C\n有效带宽 {4}（{5}） · 仅核验当前工作点",
            "Active Point  {0} · {1} · {2} dBm · {3} °C\nEffective BW {4} ({5}) · Verifies active operating point only");
        Register("Settings.Req.FixPrompt", "请修正工程定义", "Please fix project definition");
        Register("Settings.Req.FixShort", "工程定义待修正", "Invalid project definition");

        Register("Settings.Spec.Title", "设计指标目标", "Design Specification Targets");
        Register("Settings.Spec.ColMetric", "指标项目", "Metric");
        Register("Settings.Spec.ColTarget", "目标", "Target");
        Register("Settings.Spec.ColPredicted", "链路预计", "Predicted");
        Register("Settings.Spec.ColUnit", "单位", "Unit");
        Register("Settings.Spec.ColMargin", "裕量", "Margin");
        Register("Settings.Spec.ColVerdict", "判定", "Status");
        Register("Settings.Spec.RowIip3", "系统三阶截点 IIP3", "System IIP3");
        Register("Settings.Spec.RowSpur", "最大杂散电平", "Max In-Band Spur");
        Register("Settings.Spec.TipGain", "链路总增益目标下限（≥ 目标值，dB）", "Minimum total cascade gain target (≥ target, dB)");
        Register("Settings.Spec.TipNf", "级联噪声系数目标上限（≤ 目标值，dB）", "Maximum cascade noise figure target (≤ target, dB)");
        Register("Settings.Spec.TipOp1db", "整机输出 1 dB 压缩点（P-1）目标下限（≥ 目标值，dBm）", "Minimum output 1 dB compression point target (≥ target, dBm)");
        Register("Settings.Spec.TipPout", "发射输出功率目标下限（≥ 目标值，dBm）", "Minimum TX output power target (≥ target, dBm)");
        Register("Settings.Spec.TipIip3", "系统三阶截点目标下限（≥ 目标值，dBm）", "Minimum system IIP3 target (≥ target, dBm)");
        Register("Settings.Spec.TipOip3", "输出三阶截点目标下限（≥ 目标值，dBm）", "Minimum system OIP3 target (≥ target, dBm)");
        Register("Settings.Spec.TipVswr", "端口驻波目标上限（≤ 目标值，须 ≥ 1.0，无量纲）", "Maximum port VSWR target (≤ target, ≥ 1.0, unitless)");
        Register("Settings.Spec.TipSpur", "最大杂散电平目标上限（≤ 目标值，例如 -65，同步驱动杂散分析与 WhatIF 规格目标）",
            "Maximum in-band spur target (≤ target, e.g., -65 dBc; drives Spur & WhatIF thresholds)");
        Register("Settings.Spec.TipSfdr", "无杂散动态范围目标下限（≥ 目标值，dB）", "Minimum SFDR target (≥ target, dB)");
        Register("Settings.Spec.TipDc", "整机直流功耗目标上限（≤ 目标值，W）", "Maximum total DC power target (≤ target, W)");
        Register("Settings.Spec.MirrorHeader", "镜像抑制条件（各级共用）", "Image Rejection Criteria (Shared)");
        Register("Settings.Spec.MirrorHelp", "两路功率须在同一参考面，假设变频增益相同。缺项时裕量待确认。",
            "Both powers must share the same reference plane assuming equal conversion gain. Missing values leave margin pending.");
        Register("Settings.Spec.MirrorInterferer", "镜像干扰 (dBm)", "Image Interferer (dBm)");
        Register("Settings.Spec.MirrorWanted", "有用信号 (dBm)", "Wanted Signal (dBm)");
        Register("Settings.Spec.MirrorAllowed", "允许干扰 (dBc，≤ 0)", "Allowed Image (dBc, ≤ 0)");
        Register("Settings.Spec.MirrorIntrinsic", "混频器自身抑制 (dB，≥ 0)", "Mixer Intrinsic Rej. (dB, ≥ 0)");
        Register("Settings.Spec.SnrLabel", "解调 SNR (dB)", "Demod SNR (dB)");
        Register("Settings.Spec.SnrTip", "灵敏度 = MDS + SNR", "Sensitivity = MDS + SNR");
        Register("Settings.Spec.SensitivityPreview", "灵敏度预览：{0} dBm (MDS {1})", "Sensitivity Est.: {0} dBm (MDS {1})");

        Register("Settings.Verdict.Invalid", "无效", "Invalid");
        Register("Settings.Verdict.None", "不限", "None");
        Register("Settings.Verdict.Na", "不适用", "N/A");
        Register("Settings.Spec.NoMixer", "无混频器", "No Mixer");
        Register("Settings.Overall.NoStages", "待添加有效器件", "Add Active Stages");
        Register("Settings.Overall.ArchInfeasible", "架构不可行 · 规格 {0}/{1}", "Infeasible · Specs {0}/{1}");
        Register("Settings.Overall.NoTargets", "未设定目标", "No Targets Set");
        Register("Settings.Overall.AllPass", "全部达标 ({0}/{1}) ✓", "All Pass ({0}/{1}) ✓");
        Register("Settings.Overall.Failed", "未达标 ({0}/{1})", "Failed ({0}/{1})");

        Register("Settings.Model.Title", "级联计算模型", "Cascade Calculation Models");
        Register("Settings.Model.ImdLabel", "交调合成 (IIP3 / IIP2)", "IMD Combining (IIP3 / IIP2)");
        Register("Settings.Model.CoherentBtn", "相干叠加", "Coherent");
        Register("Settings.Model.RssBtn", "非相干 RSS", "Non-Coherent RSS");
        Register("Settings.Model.LimiterClamp", "启用限幅器平坦钳位", "Enable Flat Limiter Clamping");
        Register("Settings.Model.LimiterClampTip", "输入超过限幅门限时输出锁定在限幅电平", "Clamps output at limiter threshold when input exceeds limit");
        Register("Settings.Model.CompProp", "启用增益压缩逐级传递", "Enable Stage-by-Stage Gain Compression");
        Register("Settings.Model.CompPropTip", "按 Rapp 模型依据各级 OP1dB 软压缩后向后级传递", "Propagates Rapp soft-compression power levels across stages");

        Register("Settings.Doc.Title", "工程文档信息", "Project Document Metadata");
        Register("Settings.Doc.ProjectName", "工程名称", "Project Name");
        Register("Settings.Doc.DocNumber", "文档编号", "Document No.");
        Register("Settings.Doc.DocRev", "版本号", "Revision");
        Register("Settings.Doc.Author", "设计人", "Author");
        Register("Settings.Doc.Notes", "设计备注", "Design Notes");
        Register("Settings.Footer.ApplyTip", "立即应用并保持窗口打开", "Apply changes without closing");
        Register("Settings.Footer.OkTip", "应用并关闭 (Ctrl+Enter)", "Apply and close (Ctrl+Enter)");
        Register("Settings.Status.Updated", "已更新工程定义与系统设置", "Updated project definition and system settings");

        Register("Settings.Err.NeedNumber", "「{0}」需为有效数字", "\"{0}\" must be a valid number");
        Register("Settings.Err.MinVal", "「{0}」不能小于 {1}", "\"{0}\" cannot be less than {1}");
        Register("Settings.Err.MaxVal", "「{0}」不能大于 {1}", "\"{0}\" cannot exceed {1}");
        Register("Settings.Err.InvalidFreq", "{0}需为有效频率（至少 10 Hz）", "{0} must be a valid frequency (≥ 10 Hz)");
        Register("Settings.Err.TypPinBounds", "典型输入功率应在上下限之间", "Typical Pin must lie between Min and Max Pin");
        Register("Settings.Err.NeedZ0", "请选择参考阻抗", "Select a reference impedance Z0");
        Register("Settings.Err.BandRange", "工作频段请同时填写上下限，下限须小于上限", "Operating band requires both start and stop frequencies (start < stop)");
        Register("Settings.Err.PowerRange", "功率范围须完整且下限不高于上限", "Power range must be complete with Min ≤ Max");
        Register("Settings.Err.TempRange", "温度范围须完整且下限不高于上限", "Temperature range must be complete with Min ≤ Max");
        Register("Settings.Err.Sep", "；", "; ");

        // ComponentPickerDialog & FastVirtualTable
        Register("Picker.Title", "器件库选型", "Component Library Picker");
        Register("Picker.TitleWithKind", "器件库选型 — {0}", "Component Picker — {0}");
        Register("Picker.TitleInsert", "从器件库选型插入", "Insert Part from Library");
        Register("Picker.SameKindDefault", "仅看当前类型", "Same type only");
        Register("Picker.SameKindFmt", "仅显示 {0}", "{0} only");
        Register("Picker.OnlyS2p", "仅含 S2P", "S2P only");
        Register("Picker.ImportBtn", "导入", "Import");
        Register("Picker.ImportTip", "导入 .rflib 器件包、JSON 或 CSV 表格", "Import .rflib package, JSON, or CSV catalog");
        Register("Picker.SearchTip", "按型号、名称、频段或说明检索（Esc 清空）", "Search by part number, name, band, or notes (Esc to clear)");
        Register("Picker.SearchPlaceholder", "搜索型号 / 名称 / 频段…", "Search part / name / band…");
        Register("Picker.SearchClearTip", "清空搜索", "Clear search");
        Register("Picker.VendorsHeader", "按厂商分类", "Vendors");
        Register("Picker.AllVendors", "全部厂商", "All Vendors");
        Register("Picker.EmptyText", "未找到匹配器件", "No matching components found");
        Register("Picker.ClearFilters", "清空筛选", "Clear Filters");
        Register("Picker.OpenPdf", "打开 PDF", "Open PDF");
        Register("Picker.SelectBtn", "选用此器件", "Select Part");
        Register("Picker.SelectTip", "双击行或按 Ctrl+Enter 选用", "Double-click row or press Ctrl+Enter to select");
        Register("Picker.Col.Vendor", "厂商", "Vendor");
        Register("Picker.Col.Part", "型号", "Part No.");
        Register("Picker.Col.Name", "器件名称", "Name");
        Register("Picker.Col.Type", "类型", "Type");
        Register("Picker.Col.Band", "频段", "Freq Band");
        Register("Picker.Col.Assets", "附件", "Assets");
        Register("Picker.Col.Notes", "说明", "Notes");
        Register("Picker.Asset.Matching", "匹配", "Match");
        Register("Picker.SelectedS2pNote", "  |  含默认 S2P（{0}）", "  |  Default S2P ({0})");
        Register("Picker.SelectedSummary", "已选：{0}  {1} · {2}  |  {3}  |  Gain {4} dB  |  NF {5} dB  |  OIP3 {6}{7}",
            "Selected: {0}  {1} · {2}  |  {3}  |  Gain {4} dB  |  NF {5} dB  |  OIP3 {6}{7}");
        Register("Picker.PdfMissing", "找不到已归档的规格书 PDF 文件。", "Archived datasheet PDF file not found.");
        Register("Picker.PdfOpenFail", "无法打开 PDF：{0}", "Unable to open PDF: {0}");
        Register("Picker.ImportTitle", "导入器件库 (.rflib / JSON / CSV)", "Import Component Library (.rflib / JSON / CSV)");
        Register("Picker.ImportFilter", "支持的器件库 (*.rflib;*.json;*.csv)|*.rflib;*.json;*.csv|RFPlanner 器件包 (*.rflib)|*.rflib|JSON 文件 (*.json)|*.json|CSV 表格 (*.csv)|*.csv",
            "Supported Libraries (*.rflib;*.json;*.csv)|*.rflib;*.json;*.csv|RFPlanner Package (*.rflib)|*.rflib|JSON Files (*.json)|*.json|CSV Files (*.csv)|*.csv");
        Register("Picker.ImportStatus", "已导入器件库：新增 {0} 款，更新 {1} 款", "Imported library: {0} added, {1} updated");
        Register("Picker.ImportDone", "导入完成：新增 {0} 款，更新 {1} 款。", "Import complete: {0} added, {1} updated.");
        Register("Picker.ImportFail", "导入失败：{0}", "Import failed: {0}");
        Register("Picker.ImportDialogTitle", "导入器件库", "Import Library");

        // Shared PlotCurveSelectorList & PlotCurveConfig
        Register("PlotCurve.Unitless", "无量纲", "Unitless");
        Register("PlotCurve.SelectUnitTip", "选择「{0}」显示单位", "Select display unit for \"{0}\"");
        Register("PlotCurve.AxisLeftShort", "左", "L");
        Register("PlotCurve.AxisRightShort", "右", "R");
        Register("PlotCurve.AxisLeftTip", "使用左侧 Y 轴刻度", "Plotted on Left Y-axis");
        Register("PlotCurve.AxisRightTip", "使用右侧 Y 轴刻度", "Plotted on Right Y-axis");
        Register("PlotCurve.NoCurves", "未勾选曲线", "No curves selected");
        Register("PlotCurve.SingleAxis", "Y 轴：{0}", "Y-Axis: {0}");
        Register("PlotCurve.DualAxis", "左轴：{0}   ·   右轴：{1}", "Left: {0}   ·   Right: {1}");
        Register("PlotCurve.DualAxisWarn", "左：{0} · 右：{1}（建议 ≤ 2 种单位）", "Left: {0} · Right: {1} (≤ 2 units recommended)");

        Register("Curve.Pout.Name", "输出电平 Pout", "Output Power Pout");
        Register("Curve.Pout.Tip", "逐级信号输出功率（压缩时显示实际压缩电平）", "Stage output signal power (shows compressed power when active)");
        Register("Curve.CumOp1.Name", "级联 OP1dB", "Cascade OP1dB");
        Register("Curve.CumOp1.Tip", "从输入到本级输出端的等效级联 1 dB 压缩点", "Cumulative output-referred 1 dB compression point");
        Register("Curve.CumGain.Name", "累计增益 Gain", "Cum. Gain");
        Register("Curve.CumGain.Tip", "从输入端口到当前级输出的累计功率增益", "Cumulative power gain from chain input to stage output");
        Register("Curve.CumNf.Name", "累计 NF", "Cum. NF");
        Register("Curve.CumNf.Tip", "从输入到当前级的 Friis 级联噪声系数 / 等效噪声温度", "Cumulative Friis noise figure / noise temperature");
        Register("Curve.CumOip3.Name", "累计 OIP3", "Cum. OIP3");
        Register("Curve.CumOip3.Tip", "从输入到当前级输出端的级联三阶输出截点", "Cumulative output-referred third-order intercept point");
        Register("Curve.CumIip3.Name", "累计 IIP3", "Cum. IIP3");
        Register("Curve.CumIip3.Tip", "折算到链路输入端的级联三阶输入截点", "Cumulative input-referred third-order intercept point");
        Register("Curve.NoiseOut.Name", "输出噪底", "Output Noise Floor");
        Register("Curve.NoiseOut.Tip", "当前级输出端带宽内等效热噪声基底", "In-band thermal noise floor at stage output");
        Register("Curve.PoutComp.Name", "压缩输出 Pout", "Compressed Pout");
        Register("Curve.PoutComp.Tip", "含 Rapp 软压缩与限幅钳位的实际输出功率", "Actual output power including Rapp compression and limiter clamping");
        Register("Curve.PoutLin.Name", "理想线性输出", "Ideal Linear Pout");
        Register("Curve.PoutLin.Tip", "理想无压缩线性外推输出", "Ideal uncompressed linear extrapolation");
        Register("Curve.Im3Out.Name", "输出 IM3", "Output IM3");
        Register("Curve.Im3Out.Tip", "双音三阶互调产物输出电平", "Two-tone third-order intermodulation output power");
        Register("Curve.SysNoiseOut.Tip", "系统输出端带内热噪声基底", "In-band thermal noise floor at system output");
        Register("Curve.SnrOut.Name", "输出 SNR", "Output SNR");
        Register("Curve.SnrOut.Tip", "输出载噪比 (Pout - NoiseOut)", "Output signal-to-noise ratio (Pout - NoiseOut)");
        Register("Curve.TotalGain.Name", "总增益 Gain", "Total Gain");
        Register("Curve.FreqGain.Tip", "全链路宽带传输增益（含 S2P 与开关滤波组自动切段）", "Broadband cascade gain (with S2P and auto SFB switching)");
        Register("Curve.CascadeNf.Name", "级联 NF", "Cascade NF");
        Register("Curve.FreqNf.Tip", "随频率变化的级联噪声系数 / 噪声温度", "Cascade noise figure / noise temperature vs. frequency");
        Register("Curve.SysIip3.Name", "系统 IIP3", "System IIP3");
        Register("Curve.SysOip3.Name", "系统 OIP3", "System OIP3");
        Register("Curve.FreqIip3.Tip", "随频率变化的系统输入三阶截点（自动分配右轴）", "System IIP3 vs. frequency (auto-assigned to right axis)");
        Register("Curve.FreqOip3.Tip", "随频率变化的系统输出三阶截点（自动分配右轴）", "System OIP3 vs. frequency (auto-assigned to right axis)");
        Register("Curve.FreqPout.Tip", "扫描频段内末端输出功率", "Chain output power across sweep band");
        Register("Curve.AgcGain.Tip", "不同衰减态下的系统总增益", "Total system gain vs. attenuation step");
        Register("Curve.AgcNf.Tip", "衰减量增大时的级联噪声系数恶化轨迹", "Cascade NF degradation as attenuation increases");
        Register("Curve.AgcIip3.Tip", "衰减量增大时的系统 IIP3 改善轨迹（自动分配右轴）", "System IIP3 improvement as attenuation increases (right axis)");
        Register("Curve.AgcOip3.Tip", "衰减量增大时的系统 OIP3 变化轨迹（自动分配右轴）", "System OIP3 vs. attenuation step (right axis)");
        Register("Curve.Sfdr.Name", "动态 SFDR", "SFDR");
        Register("Curve.AgcSfdr.Tip", "三阶无杂散动态范围 SFDR", "Third-order spurious-free dynamic range (SFDR)");
        Register("Curve.AgcPout.Tip", "各衰减态下的链路输出功率", "Chain output power across attenuation steps");
        Register("Curve.S21.Name", "传输增益 S21", "Forward Gain S21");
        Register("Curve.S21.Tip", "级联正向传输系数 S21", "Cascaded forward transmission S21");
        Register("Curve.S11.Name", "输入回损 S11", "Input Return S11");
        Register("Curve.S11.Tip", "级联输入反射系数 S11", "Cascaded input reflection S11");
        Register("Curve.S22.Name", "输出回损 S22", "Output Return S22");
        Register("Curve.S22.Tip", "级联输出反射系数 S22", "Cascaded output reflection S22");
        Register("Curve.VswrIn.Name", "输入驻波 VSWR", "Input VSWR");
        Register("Curve.VswrIn.Tip", "输入端口驻波比 VSWR In", "Input port voltage standing wave ratio");
        Register("Curve.VswrOut.Name", "输出驻波 VSWR", "Output VSWR");
        Register("Curve.VswrOut.Tip", "输出端口驻波比 VSWR Out", "Output port voltage standing wave ratio");
        Register("Curve.Gd.Name", "群时延 GD", "Group Delay");
        Register("Curve.Gd.Tip", "带内群时延（自动使用右轴与 S21 同图对比）", "In-band group delay (auto right-axis overlay with S21)");
        Register("Curve.Mu.Name", "稳定性因子 μ1", "Stability μ1");
        Register("Curve.Mu.Tip", "Edwards-Sinsky 无条件稳定因子 μ1(f)，全带 > 1.0 无条件稳定",
            "Edwards-Sinsky stability factor μ1(f); unconditionally stable when > 1.0");

        // Shared SpurMatrixControl
        Register("SpurMatrix.MainSignalTip", "1×1 期望主信号基准 (0.0 dBc)", "1×1 Desired main signal reference (0.0 dBc)");
        Register("SpurMatrix.LocInBand", "落入中频通带", "In IF passband");
        Register("SpurMatrix.LocInBandRf", "落入发射通带", "In RF passband");
        Register("SpurMatrix.LocVisibleOob", "左图可见（带外）", "Visible on chart (out-of-band)");
        Register("SpurMatrix.LocHidden", "超出左图视口或低于底噪", "Outside chart viewport or below floor");
        Register("SpurMatrix.NearestFreq", "\n最近频点：{0} ≈ {1}（{2}）", "\nNearest freq: {0} ≈ {1} ({2})");
        Register("SpurMatrix.CustomNote", " · 已手工修改", " · Custom edited");
        Register("SpurMatrix.BaseTip", "({0}·RF ± {1}·LO) 手册基准 {2} dBc{3} · 当前工况 {4} dBc · 门限 {5} dBc{6}",
            "({0}·RF ± {1}·LO) Datasheet {2} dBc{3} · Operating {4} dBc · Limit {5} dBc{6}");
        Register("SpurMatrix.BaseTipTx", "({0}·IF ± {1}·LO) 手册基准 {2} dBc{3} · 当前工况 {4} dBc · 门限 {5} dBc{6}",
            "({0}·IF ± {1}·LO) Datasheet {2} dBc{3} · Operating {4} dBc · Limit {5} dBc{6}");
        Register("SpurMatrix.OpTip", "({0}·RF ± {1}·LO){2}\n手册基准：{3} dBc\n功率修正：{4} dB\n实时工况：{5} dBc（门限 {6} dBc，裕量 {7} dB）{8}",
            "({0}·RF ± {1}·LO){2}\nDatasheet: {3} dBc\nPower Scaling: {4} dB\nOperating: {5} dBc (Limit {6} dBc, Margin {7} dB){8}");
        Register("SpurMatrix.OpTipTx", "({0}·IF ± {1}·LO){2}\n手册基准：{3} dBc\n功率修正：{4} dB\n实时工况：{5} dBc（门限 {6} dBc，裕量 {7} dB）{8}",
            "({0}·IF ± {1}·LO){2}\nDatasheet: {3} dBc\nPower Scaling: {4} dB\nOperating: {5} dBc (Limit {6} dBc, Margin {7} dB){8}");
    }
}
