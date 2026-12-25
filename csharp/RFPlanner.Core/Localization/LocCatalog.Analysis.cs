namespace RFPlanner.Core.Localization;

public static partial class Loc
{
    private static void RegisterAnalysisCatalog()
    {
        // PlotsView XAML
        Register("Plots.ShowValues", "显示数值", "Show Values");
        Register("Plots.ShowValuesTip", "在曲线节点与柱状图上显示/隐藏各点数值", "Show or hide numeric labels on chart points and bars");
        Register("Plots.CurveRailTip", "展开 / 收起右侧曲线选择面板", "Show / hide right curve selector panel");
        Register("Plots.Mode.Cascade", "逐级级联", "Cascade");
        Register("Plots.Mode.CascadeTip", "在右侧自由勾选需要叠加显示的级联曲线（电平/OP1dB/增益/NF/IP3/噪底）并为每栏独立选择单位",
            "Overlay cascaded curves (Pout/OP1dB/Gain/NF/IP3/Noise) with per-curve unit selection");
        Register("Plots.Mode.Bottle", "贡献度", "Contributors");
        Register("Plots.Mode.PinSweep", "Pin 扫描", "Pin Sweep");
        Register("Plots.Mode.FreqSweep", "频率响应", "Freq Sweep");
        Register("Plots.Mode.AgcSweep", "AGC 扫描", "AGC Sweep");
        Register("Plots.ExportBtn", "导出 ▾", "Export ▾");
        Register("Plots.ExportTip", "复制高清图表、导出 PNG 图片或导出曲线数据 CSV", "Copy chart image, export PNG, or export CSV data");
        Register("Plots.PinSweepLbl", "Pin 扫描：", "Pin Sweep: ");
        Register("Plots.PinUnitTip", "选择输入扫描功率轴单位", "Select input power sweep axis unit");
        Register("Plots.FreqSweepLbl", "扫频范围：", "Freq Span: ");
        Register("Plots.UseProjectRange", "取工程范围", "Project Band");
        Register("Plots.AgcStageTip", "选择参与 AGC 衰减扫描的数控/可调衰减器", "Select attenuator stage for AGC attenuation sweep");
        Register("Plots.AgcMaxLbl", "最大衰减：", "Max Atten: ");
        Register("Plots.CurvesTitle", "曲线选择与单位", "Curves & Units");
        Register("Plots.ResetBtn", "重置", "Reset");
        Register("Plots.ResetTip", "恢复当前页默认显示的曲线与工程单位", "Restore default curves and units for this view");
        Register("Plots.Preset.Level", "电平/压缩", "Level");
        Register("Plots.Preset.LevelTip", "输出电平 Pout + 级联 OP1dB", "Output level Pout + cascaded OP1dB");
        Register("Plots.Preset.GainNf", "增益+NF", "Gain+NF");
        Register("Plots.Preset.GainNfTip", "累计增益 + 累计噪声系数", "Cumulative Gain + Cumulative NF");
        Register("Plots.Preset.Lin", "线性度", "Linearity");
        Register("Plots.Preset.LinTip", "累计 OIP3 + 累计 IIP3 + 级联 OP1dB", "Cumulative OIP3 + IIP3 + cascaded OP1dB");
        Register("Plots.Preset.Overview", "综合双轴", "Overview");
        Register("Plots.Preset.OverviewTip", "左轴 Pout/OP1dB + 右轴 累计增益/NF", "Left axis Pout/OP1dB + Right axis Gain/NF");

        // SParamView XAML
        Register("SParam.ModelChipTip", "当前频段实测 Touchstone (.s2p) 挂载数量", "Count of attached Touchstone (.s2p) models in this segment");
        Register("SParam.ModelBehavioral", "行为模型", "Behavioral");
        Register("SParam.SweepLbl", "扫频：", "Sweep: ");
        Register("SParam.RailTip", "展开 / 收起右侧曲线与 S2P 面板", "Show / hide right curves and S2P panel");
        Register("SParam.Kpi.S21", "带内 S21", "In-Band S21");
        Register("SParam.Kpi.S11", "最差 S11 / VSWR", "Worst S11 / VSWR");
        Register("SParam.Kpi.Stab", "稳定性 μ / K", "Stability μ / K");
        Register("SParam.Kpi.Gd", "群时延纹波", "Group Delay Ripple");
        Register("SParam.ExportTip", "导出图表或 S 参数 CSV", "Export chart or S-parameter CSV");
        Register("SParam.Tab.Mag", "幅度 |S|", "Mag |S|");
        Register("SParam.Tab.Smith", "Smith 圆图", "Smith");
        Register("SParam.Tab.SmithTip", "交互式 50 Ω 史密斯圆图：叠加 S11 / S22 阻抗轨迹、等电阻/电抗圆与 VSWR=2 环",
            "Interactive 50 Ω Smith chart with S11/S22 loci, resistance/reactance circles, and VSWR=2 ring");
        Register("SParam.Tab.Phase", "相位 ∠S", "Phase ∠S");
        Register("SParam.Tab.PhaseTip", "解卷绕传输相位 ∠S21 与输入反射相位 ∠S11", "Unwrapped transmission phase ∠S21 and reflection phase ∠S11");
        Register("SParam.Tab.Gd", "群时延 GD", "Group Delay");
        Register("SParam.Tab.GdTip", "宽带群时延响应 (ns) 与带内纹波", "Wideband group delay response (ns) and in-band ripple");
        Register("SParam.Smith.S11", "S11 输入", "S11 In");
        Register("SParam.Smith.S22", "S22 输出", "S22 Out");
        Register("SParam.ResetTip", "恢复默认 S21 + S11 叠加视图与标准单位", "Restore default S21 + S11 overlay and standard units");
        Register("SParam.FixedCurves", "固定曲线", "Fixed Traces");
        Register("SParam.FixedCurvesTip", "当前视图采用固定曲线，切回「幅度 |S|」可自定义叠加曲线。",
            "Current view uses fixed traces; switch back to Mag |S| to customize overlays.");
        Register("SParam.Preset.S21Rl", "S21+回损", "S21+RL");
        Register("SParam.Preset.S21RlTip", "S21 + S11 + S22 经典 VNA 叠加", "Classic VNA S21 + S11 + S22 overlay");
        Register("SParam.Preset.Vswr", "驻波比", "VSWR");
        Register("SParam.Preset.VswrTip", "输入 / 输出端口驻波比 VSWR", "Input / output port VSWR");
        Register("SParam.Preset.S21Gd", "S21+GD", "S21+GD");
        Register("SParam.Preset.S21GdTip", "左轴 S21 (dB) + 右轴 群时延 (ns)", "Left axis S21 (dB) + Right axis Group Delay (ns)");
        Register("SParam.Preset.Stab", "稳定性", "Stability");
        Register("SParam.Preset.StabTip", "Edwards-Sinsky 无条件稳定因子 μ1", "Edwards-Sinsky stability factor μ1");
        Register("SParam.S2pTitle", "S2P 挂接", "S2P Attachments");

        // PhaseNoiseView XAML
        Register("Pn.ExportTip", "复制高清图表、导出 PNG 图片或导出相噪 CSV", "Copy chart, export PNG, or export phase noise CSV");
        Register("Pn.RailTip", "展开 / 收起右侧相噪参数面板", "Show / hide right phase noise settings panel");
        Register("Pn.Kpi.IntPn", "积分相噪", "Int. Phase Noise");
        Register("Pn.Kpi.RmsPhase", "RMS 相偏", "RMS Phase Error");
        Register("Pn.Kpi.Jitter", "时间抖动", "RMS Jitter");
        Register("Pn.Kpi.Evm", "EVM 下限", "EVM Floor");
        Register("Pn.Kpi.Desense", "倒易混频", "Reciprocal Mixing");
        Register("Pn.DualReadOnly", "合成模式只读 · 切至单本振编辑", "Composite read-only · Select a single LO to edit");
        Register("Pn.Section.IntBlocker", "积分与倒易混频", "Integration & Blocker");
        Register("Pn.Lbl.MultN", "倍频 N", "Mult N");
        Register("Pn.Lbl.IntStart", "积分起(kHz)", "Start (kHz)");
        Register("Pn.Lbl.IntStop", "积分止(MHz)", "Stop (MHz)");
        Register("Pn.Lbl.Blocker", "阻塞(dBm)", "Block (dBm)");
        Register("Pn.Lbl.Offset", "频偏(kHz)", "Offset (kHz)");
        Register("Pn.Lbl.PreRej", "预选抑制 (dB)", "PreRej (dB)");
        Register("Pn.Section.Ssb", "SSB 相噪模板 L(f) · dBc/Hz", "SSB Phase Noise L(f) · dBc/Hz");
        Register("Pn.Preset.OcxoTip", "套用超低相噪 OCXO+PLL 模板", "Apply ultra-low-noise OCXO+PLL profile");
        Register("Pn.Preset.Pll", "宽带PLL", "WB PLL");
        Register("Pn.Preset.PllTip", "套用集成宽带锁相环模板", "Apply wideband integrated PLL profile");
        Register("Pn.Preset.YigTip", "套用 2-18 GHz YIG 调谐源模板", "Apply 2–18 GHz YIG-tuned oscillator profile");

        // MonteCarloView XAML
        Register("Mc.TempTarget", "临时门限", "Temp Limits");
        Register("Mc.TempTargetTip", "勾选后仅在本次试算临时覆写门限，不修改系统全局规格", "Temporarily override spec limits for this run without changing global targets");
        Register("Mc.SeedLbl", "种子:", "Seed:");
        Register("Mc.SeedTip", "确定性随机种子", "Deterministic RNG seed");
        Register("Mc.RunBtn", "运行仿真", "Run Sim");
        Register("Mc.RunTip", "执行蒙特卡洛良率仿真", "Run Monte Carlo yield simulation");
        Register("Mc.DistLbl", "分布:", "Dist:");
        Register("Mc.Dist.Gauss", "高斯 3σ", "Gaussian 3σ");
        Register("Mc.Dist.Unif", "均匀", "Uniform");
        Register("Mc.IterLbl", "样本:", "Trials:");
        Register("Mc.Kpi.Yield", "联合良率", "Joint Yield");
        Register("Mc.Kpi.Mean", "均值 ± σ", "Mean ± σ");
        Register("Mc.Kpi.Range", "极值范围", "Min ~ Max");
        Register("Mc.StaleBtn", "⚠ 结果已过期 · 重算", "⚠ Stale · Re-run");
        Register("Mc.StaleTip", "链路参数或仿真设置已变更，点击立即重新抽样", "Chain parameters or settings changed; click to re-run");
        Register("Mc.ExportTip", "导出图表或分布 CSV", "Export chart or distribution CSV");
        Register("Mc.Metric.Gain", "增益", "Gain");
        Register("Mc.Tab.Hist", "直方图 + Tornado", "Histogram + Tornado");
        Register("Mc.Tab.Cdf", "CDF 累积分布", "CDF");
        Register("Mc.Tab.CdfTip", "累积分布函数 S 曲线（0%~100% 分位与规格门限交点）", "Cumulative distribution S-curve (0%–100% quantiles vs. spec limit)");
        Register("Mc.EmptyTitle", "尚未运行蒙特卡洛仿真", "Monte Carlo simulation not yet run");

        // DiagramView XAML
        Register("Diag.ZoomOutTip", "缩小（或向下滚动滚轮）", "Zoom out (or scroll down)");
        Register("Diag.ZoomResetTip", "点击一键还原 100% 缩放", "Reset zoom to 100%");
        Register("Diag.ZoomInTip", "放大（或向上滚动滚轮）", "Zoom in (or scroll up)");
        Register("Diag.ZoomFit", "自适应", "Fit");
        Register("Diag.ZoomFitTip", "自动缩放以完整显示框图", "Fit entire diagram into view");
        Register("Diag.InspectorTip", "展开 / 收起右侧属性检查器", "Show / hide right property inspector");
        Register("Diag.ExportTip", "复制或导出高清原理框图", "Copy or export high-resolution block diagram");
        Register("Diag.Export.Copy", "复制 2× 高清框图到 Word / WPS", "Copy 2× HD Diagram to Clipboard");
        Register("Diag.Export.Docx", "导出独立 Word 框图文档 (.docx)", "Export Standalone Word Diagram (.docx)");
        Register("Diag.Export.Png", "导出 2× 高清图片 (.png)", "Export 2× HD Image (.png)");
        Register("Diag.Export.Svg", "导出矢量图 (.svg)", "Export Vector Graphics (.svg)");
        Register("Diag.Export.Drawio", "导出 Draw.io 可编辑文件 (.drawio)", "Export Editable Draw.io (.drawio)");
        Register("Diag.Mode.Brief", "简图", "Brief");
        Register("Diag.Mode.BriefTip", "简要原理框图", "Compact chain block diagram");
        Register("Diag.Mode.Detailed", "详图", "Detailed");
        Register("Diag.Mode.DetailedTip", "详细工程原理框图", "Detailed engineering block diagram");
        Register("Diag.Mode.Custom", "自由编辑", "Custom");
        Register("Diag.Mode.CustomTip", "自由新建/编辑原理框图", "Freeform custom RF block diagram editor");
        Register("Diag.Tool.Select", "选择", "Select");
        Register("Diag.Tool.Wire", "连线", "Wire");
        Register("Diag.CanvasBtn", "画布 ▾", "Canvas ▾");
        Register("Diag.CanvasTip", "新建空白 / 导入链路 / 同步参数", "New blank / import chain / sync parameters");
        Register("Diag.Canvas.NewBlank", "新建空白框图", "New Blank Diagram");
        Register("Diag.Canvas.ImportChain", "从当前链路重新导入", "Re-import from Current Chain");
        Register("Diag.Canvas.SyncParams", "增量同步链路参数（保留排布）", "Sync Chain Params (Keep Layout)");
        Register("Diag.AddGroupBtn", "+ 分区框", "+ Group");
        Register("Diag.AlignBtn", "对齐 ▾", "Align ▾");
        Register("Diag.AlignTip", "多选元件对齐或等距分布", "Align or evenly distribute selected blocks");
        Register("Diag.Align.H", "水平居中对齐", "Align Middle Horizontally");
        Register("Diag.Align.V", "垂直居中对齐", "Align Center Vertically");
        Register("Diag.Align.DistH", "水平等距分布", "Distribute Horizontally");
        Register("Diag.AutoArrange", "一键整理", "Auto Layout");
        Register("Diag.AutoArrangeTip", "一键排布并优化所有正交连线", "Auto-arrange blocks and optimize orthogonal wires");
        Register("Diag.ReadOnlyTip", "滚轮或 Ctrl+滚轮缩放 · 按住左键/中键拖动画布 · 双击自适应窗口",
            "Scroll to zoom · Drag with left/middle button to pan · Double-click to fit");
        Register("Diag.PaletteExpandTip", "展开 / 收起图标库文字标签", "Expand / collapse symbol palette labels");
        Register("Diag.PaletteTitle", "图标库", "Symbols");
        Register("Diag.Insp.CanvasTitle", "画布设置", "Canvas Settings");
        Register("Diag.Insp.DocTitle", "框图主标题", "Diagram Title");
        Register("Diag.Insp.DocSub", "副标题", "Subtitle");
        Register("Diag.Insp.ShowGrid", "显示点阵网格", "Show Dot Grid");
        Register("Diag.Insp.SnapGrid", "吸附网格", "Snap to Grid");
        Register("Diag.Insp.ShowGroups", "显示分组虚线框", "Show Group Boxes");
        Register("Diag.Insp.NodeTitle", "元件属性", "Block Properties");
        Register("Diag.Insp.SymbolType", "标准图标类型", "IEEE Symbol");
        Register("Diag.Insp.Name", "名称", "Name");
        Register("Diag.Insp.PartSub", "型号 / 副标题", "Part / Subtitle");
        Register("Diag.Insp.ParamTag", "参数标注", "Parameters");
        Register("Diag.Insp.GroupName", "所属分组框", "Group Box");
        Register("Diag.Insp.Width", "宽度 (px)", "Width (px)");
        Register("Diag.Insp.Height", "高度 (px)", "Height (px)");
        Register("Diag.Insp.FlipH", "水平翻转图标方向", "Flip Symbol Horizontally");
        Register("Diag.Insp.LiveSynced", "已同步 ✓", "Synced ✓");
        Register("Diag.Insp.LiveData", "链路实时数据", "Live Chain Data");
        Register("Diag.Insp.DupBlock", "复制元件", "Duplicate");
        Register("Diag.Insp.DelBlock", "删除元件", "Delete");
        Register("Diag.Insp.MultiHeader", "已选中多个元件", "Multiple Blocks Selected");
        Register("Diag.Insp.BatchGroup", "批量设置分组框名称", "Batch Group Name");
        Register("Diag.Insp.Apply", "应用", "Apply");
        Register("Diag.Insp.DupSel", "复制所选", "Duplicate");
        Register("Diag.Insp.DelSel", "删除所选", "Delete");
        Register("Diag.Insp.WireTitle", "连线属性", "Wire Properties");
        Register("Diag.Insp.WireLabel", "连线标注", "Wire Label");
        Register("Diag.Insp.WireKind", "信号线类型", "Signal Type");
        Register("Diag.WireKind.Rf", "RF 主通路", "RF Main Path");
        Register("Diag.WireKind.Lo", "LO 本振", "LO Injection");
        Register("Diag.WireKind.Ctrl", "控制 / 偏置", "Control / Bias");
        Register("Diag.WireKind.Bidir", "双向通道", "Bidirectional");
        Register("Diag.WireKind.Power", "供电电源", "DC Power");
        Register("Diag.Insp.WireOrtho", "正交直角折线", "Orthogonal Routing");
        Register("Diag.Insp.WireReverse", "反向箭头", "Reverse");
        Register("Diag.Insp.WireDel", "删除连线", "Delete Wire");
        Register("Diag.Insp.GroupTitle", "功能分区框属性", "Group Box Properties");
        Register("Diag.Insp.GroupNameLbl", "分区名称", "Group Name");
        Register("Diag.Insp.GroupColor", "分区配色", "Color Theme");
        Register("Diag.Color.Slate", "经典灰蓝", "Slate");
        Register("Diag.Color.Blue", "射频天蓝", "RF Blue");
        Register("Diag.Color.Green", "中频翠绿", "IF Green");
        Register("Diag.Color.Violet", "变频紫罗兰", "Mixer Violet");
        Register("Diag.Color.Amber", "增益琥珀", "Gain Amber");
        Register("Diag.Color.Red", "电源绯红", "Power Red");
        Register("Diag.Color.Teal", "数字青蓝", "Digital Teal");
        Register("Diag.Color.Indigo", "频综靛蓝", "Synth Indigo");
        Register("Diag.Color.Rose", "功放玫红", "PA Rose");
        Register("Diag.Color.Emerald", "监测墨绿", "Monitor Emerald");
        Register("Diag.Insp.GroupAutoFit", "自动贴合伸缩", "Auto-Fit Contents");
        Register("Diag.Insp.GroupAutoFitTip", "开启后拖动框内器件时分区框实时自动扩展或收缩；按住 Alt 拖动可将器件拖出分区",
            "Automatically resize group box when moving inner blocks; hold Alt to drag a block out");
        Register("Diag.Insp.FitGroupBtn", "自动贴合内部器件", "Fit to Inner Blocks");
        Register("Diag.Insp.FitGroupTip", "按当前框内器件边界自动调整本分区框大小", "Resize group box to fit enclosed blocks");
        Register("Diag.Insp.DupGroup", "复制分区框", "Duplicate");
        Register("Diag.Insp.DelGroupOnly", "仅删除框", "Delete Box");
        Register("Diag.Insp.DelGroupTip", "只删除虚线外框，保留里面的全部射频器件", "Delete group outline only; keep all RF blocks inside");
    }
}
