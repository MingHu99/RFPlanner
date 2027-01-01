namespace RFPlanner.Core.Localization;

public static partial class Loc
{
    private static void RegisterFreqCascadeCatalog()
    {
        // CascadeView XAML
        Register("Cascade.Ctx.Edit", "编辑器件参数… (F2)", "Edit Stage Parameters… (F2)");
        Register("Cascade.Ctx.ReplaceLib", "从器件库替换型号…", "Replace from Library…");
        Register("Cascade.Ctx.BypassToggle", "旁路 / 恢复 (Space)", "Bypass / Restore (Space)");
        Register("Cascade.Ctx.MovePrev", "前移一级 (Alt+←)", "Move Left (Alt+←)");
        Register("Cascade.Ctx.MoveNext", "后移一级 (Alt+→)", "Move Right (Alt+→)");
        Register("Cascade.Ctx.Duplicate", "复制本级 (Ctrl+D)", "Duplicate Stage (Ctrl+D)");
        Register("Cascade.Ctx.Delete", "删除本级 (Del)", "Delete Stage (Del)");
        Register("Cascade.LibraryBtn", "+ 从库插入", "+ Insert");
        Register("Cascade.LibraryTip", "从器件库选型插入", "Insert component from library");
        Register("Cascade.DensityCompact", "切至紧凑", "Compact");
        Register("Cascade.DensityDetailed", "切至详细", "Detailed");
        Register("Cascade.DensityTip", "切换卡片详细 / 紧凑显示", "Toggle detailed / compact stage cards");
        Register("Cascade.StatePrefix", "状态：", "State: ");
        Register("Cascade.StateSelectorTip", "切换或管理工作状态（标称态 / 高低温 / 衰减态）", "Switch or manage operating states (Nominal / Temp / Atten)");
        Register("Cascade.RenameStateTitle", "重命名当前工作状态", "Rename Active State");
        Register("Cascade.CompareBtn", "⇄ 对比", "⇄ Compare");
        Register("Cascade.CompareTip", "同屏对比各工作状态核心指标", "Compare key metrics across all operating states");
        Register("Cascade.InspectorTip", "展开 / 收起右侧当前选中级检查器", "Show / hide right selected-stage inspector");
        Register("Cascade.Tab.Summary", "汇总", "Summary");
        Register("Cascade.Tab.Panoramic", "详情", "Details");
        Register("Cascade.Tab.Margin", "功率与频率", "Power & Freq");
        Register("Cascade.Tab.Bottleneck", "贡献与告警", "Contributors");
        Register("Cascade.DetailCols.Btn", "显示列 ▾", "Columns ▾");
        Register("Cascade.DetailCols.Tip", "自定义详情表格显示的数据列", "Choose visible columns in the Details table");
        Register("Cascade.DetailCols.Title", "显示数据列", "Visible Columns");
        Register("Cascade.DetailCols.Default", "恢复默认", "Default");
        Register("Cascade.DetailCols.All", "全选", "All");

        Register("Cascade.Col.StagePart", "器件 / 型号", "Stage / Part");
        Register("Cascade.Col.P1Margin", "P1裕量", "P1 Margin");
        Register("Cascade.Col.Status", "状态", "Status");
        Register("Cascade.Col.Group", "分组 ✎", "Group ✎");
        Register("Cascade.Col.FreqIn", "输入频率", "Freq In");
        Register("Cascade.Col.FreqOut", "输出频率", "Freq Out");
        Register("Cascade.Col.NfContrib", "NF影响", "NF %");
        Register("Cascade.Col.NfDegrade", "NF恶化", "ΔNF");
        Register("Cascade.Col.Ip3Contrib", "IP3影响", "IP3 %");
        Register("Cascade.Col.Reason", "诊断说明", "Diagnostics");
        Register("Cascade.Col.StateName", "工作状态", "State");
        Register("Cascade.Col.Freq", "频率", "Freq");
        Register("Cascade.Col.Temp", "温度", "Temp");
        Register("Cascade.Col.TotalGain", "总增益", "Gain");
        Register("Cascade.Col.CascadeNf", "级联NF", "NF");
        Register("Cascade.Col.Sensitivity", "灵敏度", "Sensitivity");

        // FreqWorkbenchView XAML
        Register("Freq.OutFreqTip", "当前工作状态下链路最终输出频点", "Final chain output frequency at active operating state");
        Register("Freq.OutFreqLbl", "终频", "Out");
        Register("Freq.ThrLbl", "门限:", "Limit:");
        Register("Freq.ThrTip", "杂散规格门限（与系统设置同步，驱动混频表状态、高/低本振对比、频谱、WhatIF、明细表与矩阵着色）",
            "Spur spec limit (synced with System Settings; drives mixer table, LO compare, spectrum, WhatIF, table, and matrix)");
        Register("Freq.OrderLbl", "阶数:", "Order:");
        Register("Freq.OrderTip", "最高交调阶数 m×n", "Maximum intermodulation order m×n");
        Register("Freq.AddMixerBtn", "新增混频级", "Add Mixer");
        Register("Freq.AddMixerTip", "在链路末尾新增一级混频器", "Append a mixer stage to the end of the chain");
        Register("Freq.NoMixerTitle", "当前链路无混频器", "No Mixers in Current Chain");
        Register("Freq.NoMixerAddBtn", "添加混频器到链路", "Add Mixer Stage");
        Register("Freq.UpperCollapse", "▴ 收起", "▴ Collapse");
        Register("Freq.UpperExpand", "▾ 展开", "▾ Expand");
        Register("Freq.UpperCollapseTip", "紧凑折叠 / 展开多级混频表，释放更多图表视野", "Collapse / expand multi-stage mixer table for larger chart view");
        Register("Freq.ArchTitle", "多级混频架构", "Multi-Stage Mixing Architecture");
        Register("Freq.Col.MixerPart", "混频级 / 型号", "Mixer / Part");
        Register("Freq.Col.FreqIn", "输入频率", "Input Freq");
        Register("Freq.Col.Mode", "变频关系", "Mixing Mode");
        Register("Freq.Col.Lo", "本振 LO", "LO Freq");
        Register("Freq.Col.FreqOut", "输出频点", "Output Freq");
        Register("Freq.Col.ImagePre", "镜像与预选", "Image & Preselect");
        Register("Freq.Col.ImagePost", "镜像与后级", "Image & Post-Filt");
        Register("Freq.Col.InBandSpur", "带内杂散", "In-Band Spur");
        Register("Freq.Col.Track", "跟踪", "Track");
        Register("Freq.Col.Action", "操作", "More");
        Register("Freq.LoHigh", "高本振", "High LO");
        Register("Freq.LoLow", "低本振", "Low LO");
        Register("Freq.LoHighUp", "高本振 (LO−IF)", "High LO (LO−IF)");
        Register("Freq.LoLowUp", "低本振 (IF+LO)", "Low LO (IF+LO)");
        Register("Freq.UpConvert", "上变频", "Up-Conv");
        Register("Freq.VertSplitterTip", "拖拽调整上方混频表与下方联合分析区高度比例", "Drag to resize mixer table and joint analysis workspace");
        Register("Freq.AllBypassedMsg", "当前所有混频级均已旁路，请在上方「操作」菜单恢复任意混频级以展开杂散与频率分析。",
            "All mixers are bypassed. Restore any mixer via the More menu above to run spur and frequency analysis.");

        Register("Freq.ResetZoom", "⟲ 重置缩放", "⟲ Reset Zoom");
        Register("Freq.ResetZoomTip", "恢复默认频率显示范围（也可双击图表或右键重置）", "Restore default frequency span (or double-click / right-click chart)");
        Register("Freq.ExportChartTip", "复制图表、导出 PNG 或 CSV 数据", "Copy chart, export PNG, or export CSV data");
        Register("Freq.MapScaleAuto", "分级自适应", "Per-Stage");
        Register("Freq.MapScaleAutoTip", "各级混频按自身频段独立缩放，避免二中频/低中频图标挤在左侧重叠",
            "Auto-scale each mixer independently so low-IF bands stay readable");
        Register("Freq.MapScaleGlobal", "统一频率轴", "Shared Axis");
        Register("Freq.MapScaleGlobalTip", "所有混频级共用同一全局频率刻度，直观对比射频至末级中频跨度与折算轨迹",
            "Share one global frequency axis across all mixers");
        Register("Freq.Tab.Spectrum", "输出频谱", "Spectrum");
        Register("Freq.Tab.SpurLines", "m×n 轨迹", "m×n Lines");
        Register("Freq.Tab.WhatIf", "WhatIF", "WhatIF");
        Register("Freq.Tab.FreqMap", "频率分布总览", "Freq Map");
        Register("Freq.LoDriveTip", "本振驱动功率（回车/失焦直接写回主链路混频器）", "LO drive power (Enter / blur writes back to chain mixer)");
        Register("Freq.AssumptionsBtn", "分析假设 ▾", "Assumptions ▾");
        Register("Freq.AssumptionsTip", "调整局部杂散分析假设（扫频范围 / 通带 / RF功率 / 预选抑制，不污染主链路）",
            "Adjust local spur assumptions (sweep span / BW / RF Pin / preselector rej.) without mutating the chain");
        Register("Freq.SyncChainBtn", "⟲ 同步链路", "⟲ Sync Chain");
        Register("Freq.SyncChainTip", "将局部假设恢复与主链路一致", "Reset local assumptions to match the active chain");
        Register("Freq.AssumptionsTitle", "局部杂散分析假设", "Local Spur Analysis Assumptions");
        Register("Freq.RfStartTip", "分析输入频段起点（局部假设）", "Sweep input start frequency (local assumption)");
        Register("Freq.RfStopTip", "分析输入频段终点（局部假设）", "Sweep input stop frequency (local assumption)");
        Register("Freq.IfBwTip", "输出通带宽度（局部假设）", "Output passband width (local assumption)");
        Register("Freq.RfPowerTip", "进入混频器的输入功率（局部假设）", "Input power at mixer port (local assumption)");
        Register("Freq.PreRejTip", "前级预选抑制量（局部假设）", "Upstream preselector rejection (local assumption)");
        Register("Freq.RestoreAllBtn", "⟲ 全部恢复", "⟲ Reset All");
        Register("Freq.OverridePrefix", "⚠ 覆写：", "⚠ Override: ");
        Register("Freq.WhatIfScanLbl", "IF 扫频:", "IF Scan:");
        Register("Freq.WhatIfScanRfLbl", "RF 扫频:", "RF Scan:");
        Register("Freq.WhatIfBestWin", "★ 预览推荐窗", "★ Best Window");
        Register("Freq.ApplyWhatIfBtn", "应用到混频器", "Apply to Mixer");
        Register("Freq.Legend.InputBand", "输入通带", "Input Band");
        Register("Freq.Legend.Lo", "本振 LO", "LO");
        Register("Freq.Legend.LocalImg", "本级镜像", "Local Image");
        Register("Freq.Legend.CascadedImg", "级联镜像", "Cascaded Image");
        Register("Freq.Legend.OutputBand", "输出通带", "Output Band");
        Register("Freq.Legend.PreFilter", "前级滤波", "Preselector");
        Register("Freq.Legend.PostFilter", "后级滤波", "Post-Filter");
        Register("Freq.SplitSplitterTip", "拖拽调整左侧图表与右侧联动数据面板宽度（左侧受最小宽度保护）",
            "Drag to resize chart and linked data pane");
        Register("Freq.ShowOob", "含带外", "OOB");
        Register("Freq.ShowOobTip", "勾选后在列表中一并展示临近带外杂散产物", "Include nearby out-of-band spurs in the table");
        Register("Freq.ClearSelBtn", "✕ 取消", "✕ Clear");
        Register("Freq.ClearSelTip", "取消当前选中杂散高亮", "Clear active spur highlight");
        Register("Freq.RightTab.List", "杂散明细表", "Spurs");
        Register("Freq.RightTab.Matrix", "m×n 杂散表", "m×n Matrix");
        Register("Freq.RightTab.Images", "镜像与直通", "Images");
        Register("Freq.SpurCol.Order", "阶数", "Order");
        Register("Freq.SpurCol.Formula", "公式", "Formula");
        Register("Freq.SpurCol.Band", "频段 (MHz)", "Band (MHz)");
        Register("Freq.SpurCol.Level", "电平 (dBc)", "Level (dBc)");
        Register("Freq.SpurCol.MarginVerdict", "裕量 (dB) / 判定", "Margin (dB) / Status");
        Register("Freq.Matrix.ModelLbl", "杂散模型:", "Model:");
        Register("Freq.Matrix.ResetDefault", "重置默认", "Reset Default");
        Register("Freq.Matrix.ViewLbl", "视图:", "View:");
        Register("Freq.Matrix.ViewBase", "手册标定表", "Datasheet Table");
        Register("Freq.Matrix.ViewOp", "实时工况值", "Operating Level");
        Register("Freq.Matrix.RefRfLbl", "标定RF(dBm):", "Ref RF(dBm):");
        Register("Freq.Matrix.RefIfLbl", "标定IF(dBm):", "Ref IF(dBm):");
        Register("Freq.Matrix.LocateBtn", "定位左图", "Locate");
        Register("Freq.Matrix.LocateTip", "自动缩放左侧频谱/轨迹视口以显示并高亮此阶杂散",
            "Zoom left chart to locate and highlight this spur order");
        Register("Freq.Matrix.LegFail", "超标", "Fail");
        Register("Freq.Matrix.LegWarn", "临界", "Near");
        Register("Freq.Matrix.LegPass", "达标", "Pass");
        Register("Freq.Matrix.LegInBand", "带内", "In-Band");
        Register("Freq.Matrix.LegOnChart", "左图", "On Chart");
        Register("Freq.Matrix.LegEdited", "已改", "Edited");

        // CascadedImagePage XAML
        Register("ImgPage.Title", "镜像明细", "Image Details");
        Register("ImgPage.MultiStage", "多级级联", "Multi-Stage");
        Register("ImgPage.MultiStageTip", "开启多级折算镜像与直通路径分析", "Enable cascaded multi-stage image and feedthrough analysis");
        Register("ImgPage.FilterAll", "全部", "All");
        Register("ImgPage.FilterExtra", "仅级联", "Cascaded");
        Register("ImgPage.CloseTip", "收起抽屉 (Esc)", "Close drawer (Esc)");
        Register("ImgPage.Col.Type", "类型", "Type");
        Register("ImgPage.Col.Formula", "代数公式", "Formula");
        Register("ImgPage.Col.Freq", "镜像频点", "Image Freq");
        Register("ImgPage.Col.Status", "判定", "Status");
        Register("ImgPage.EmptySingle", "当前仅单级混频，无多级折算镜像；请切换至「全部」查看本级镜像。",
            "Single-stage mixing has no cascaded images. Switch to All to inspect the local image.");
    }
}
