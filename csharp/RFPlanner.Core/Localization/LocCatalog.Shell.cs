namespace RFPlanner.Core.Localization;

public static partial class Loc
{
    private static void RegisterShellCatalog()
    {
        // Sidebar & workflow navigation
        Register("Nav.CollapseSidebarTip", "收起/展开侧边栏 (Ctrl+B)", "Collapse/Expand Sidebar (Ctrl+B)");
        Register("Nav.ExpandSidebarTip", "点击展开侧边栏编辑系统条件", "Click to expand sidebar and edit operating conditions");
        Register("Nav.Group.Design", "工程设计", "Design");
        Register("Nav.Group.Verify", "性能验证", "Verify");
        Register("Nav.Group.Deliver", "设计交付", "Deliver");

        Register("Nav.FreqPlan", "频率规划", "Freq Planning");
        Register("Nav.FreqPlanTip", "统一频率规划工作台（多级变频、高/低本振对比、杂散频谱与 WhatIF 洁净窗） · Ctrl+1",
            "Unified Frequency Planning Workbench (Multi-stage mixing, High/Low LO comparison, Spur spectrum & WhatIF) · Ctrl+1");
        Register("Nav.Cascade", "链路预算", "Link Budget");
        Register("Nav.CascadeTip", "级联链路预算与逐级调参 · Ctrl+2", "Cascade Link Budget & Stage Tuning · Ctrl+2");
        Register("Nav.Plots", "级联曲线", "Cascade Plots");
        Register("Nav.PlotsTip", "级联曲线与功率/频率/AGC 扫频 · Ctrl+3", "Cascade Plots & Pin / Freq / AGC Sweeps · Ctrl+3");
        Register("Nav.SParam", "S 参数", "S-Parameters");
        Register("Nav.SParamTip", "S 参数扫频、Smith 圆图与 S2P 管理 · Ctrl+4", "S-Parameter Sweeps, Smith Chart & S2P Management · Ctrl+4");
        Register("Nav.PhaseNoise", "相位噪声", "Phase Noise");
        Register("Nav.PhaseNoiseTip", "本振相位噪声与倒易混频 · Ctrl+5", "LO Phase Noise & Reciprocal Mixing · Ctrl+5");
        Register("Nav.MonteCarlo", "蒙特卡洛", "Monte Carlo");
        Register("Nav.MonteCarloTip", "蒙特卡洛良率与容差灵敏度分析 · Ctrl+6", "Monte Carlo Yield & Tolerance Sensitivity · Ctrl+6");
        Register("Nav.Diagram", "原理框图", "Block Diagram");
        Register("Nav.DiagramTip", "原理框图与自由编辑导出 · Ctrl+7", "RF Block Diagram & Custom Diagram Export · Ctrl+7");
        Register("Nav.RfTools", "射频工具", "RF Tools");
        Register("Nav.RfToolsTip", "微带线 / 传输线阻抗计算与射频单位换算工具箱 · Ctrl+8", "Microstrip / Transmission-Line Impedance & RF Engineering Calculators · Ctrl+8");

        // Sidebar Operating Point Panel
        Register("Side.OperatingPoint", "工作点", "Operating Point");
        Register("Side.ResetOverrideTip", "清除当前工作态的系统条件覆写，恢复为标称基准值",
            "Clear active state overrides and restore nominal baseline");
        Register("Side.OverrideCount", "覆写 {0} 项", "{0} Override(s)");
        Register("Side.FreqIn", "输入频率 (MHz)", "Freq In (MHz)");
        Register("Side.FreqOut", "最终输出 (MHz)", "Freq Out (MHz)");
        Register("Side.Pin", "输入功率 (dBm)", "Pin (dBm)");
        Register("Side.Bw", "带宽 (MHz)", "BW (MHz)");
        Register("Side.Temp", "温度 (°C)", "Temp (°C)");
        Register("Side.State", "工况", "State");
        Register("Side.OpenFreqPlanTip", "打开频率规划", "Open Frequency Planning");
        Register("Side.PinPresetTip", "选择输入功率预设", "Select input power preset");
        Register("Side.TempPresetTip", "选择温度预设", "Select temperature preset");
        Register("Side.FreqBoxTip", "支持 10G / 400M / 10000（默认 MHz）", "Supports 10G / 400M / 10000 (default MHz)");
        Register("Side.FreqBoxOverrideTip", "状态覆写中（标称基准：{0} MHz）· 支持 10G / 400M",
            "State override active (nominal: {0} MHz) · Supports 10G / 400M");
        Register("Side.PinBoxTip", "系统输入信号功率 (dBm)", "System input signal power (dBm)");
        Register("Side.PinBoxOverrideTip", "状态覆写中（标称基准：{0} dBm）", "State override active (nominal: {0} dBm)");
        Register("Side.BwBoxTip", "支持 500 / 0.5G / 200k", "Supports 500 / 0.5G / 200k");
        Register("Side.BwBoxNominalTip", "修改工程标称瞬时带宽，支持 500 / 0.5G / 200k",
            "Edit nominal instantaneous bandwidth (supports 500 / 0.5G / 200k)");
        Register("Side.BwBoxStateTip", "只修改当前工况的瞬时带宽", "Modify instantaneous bandwidth for active state only");
        Register("Side.BwBoxOverrideTip", "状态覆写中（标称基准：{0} MHz）· 支持 500 / 0.5G / 200k",
            "State override active (nominal: {0} MHz) · Supports 500 / 0.5G / 200k");
        Register("Side.TempBoxTip", "环境温度（默认 25°C）", "Ambient temperature (default 25 °C)");
        Register("Side.TempBoxOverrideTip", "状态覆写中（标称基准：{0} °C）", "State override active (nominal: {0} °C)");
        Register("Side.OutFreqNoMixerTip", "无启用的混频器，输出跟随输入频率。点击箭头进入频率规划。",
            "No active mixer; output follows input frequency. Click arrow to open Frequency Planning.");
        Register("Side.OutFreqMixerTip", "按当前变频模式反算 S{0} 本振，支持 1G / 400M。点击箭头进入频率规划。",
            "Back-calculates S{0} LO for active mixing mode (supports 1G / 400M). Click arrow to open Frequency Planning.");
        Register("Side.WorkBand", "工作频段 {0}", "Band {0}");
        Register("Side.Field.Freq", "频率", "Frequency");
        Register("Side.Field.OutFreq", "最终输出", "Output Frequency");
        Register("Side.Field.Bw", "带宽", "Bandwidth");
        Register("Side.Field.Pin", "输入功率", "Input Power");
        Register("Side.Field.Temp", "温度", "Temperature");
        Register("Side.InvalidInput", "{0}格式无效，仍使用原值。示例 {1}。按 Esc 恢复。",
            "Invalid {0}; keeping previous value. Example: {1}. Press Esc to revert.");
        Register("Side.Preset.Max", "最大值", "Max");
        Register("Side.Preset.Typical", "典型值", "Typical");
        Register("Side.Preset.Min", "最小值", "Min");
        Register("Side.Preset.HighTemp", "高温", "High Temp");
        Register("Side.Preset.RoomTemp", "常温", "Room Temp");
        Register("Side.Preset.LowTemp", "低温", "Low Temp");
        Register("Side.Preset.Undefined", "待定义", "Not Set");
        Register("Side.NominalState", "标称态", "Nominal");

        // Top Bar & Menus
        Register("Top.FileBtn", "文件 ▾", "File ▾");
        Register("Top.FileBtnTip", "新建、模板、打开、保存、外观主题 (Ctrl+N/O/S)", "New, Templates, Open, Save, Appearance & Language (Ctrl+N/O/S)");
        Register("Menu.File.NewBlank", "从需求开始（空链路）", "New from Requirements (Blank)");
        Register("Menu.File.Templates", "预置模板…", "Templates…");
        Register("Menu.File.TplAmp", "单级放大器", "Single Amplifier");
        Register("Menu.File.TplRx2", "双变频接收机", "Dual-Conversion Receiver");
        Register("Menu.File.TplTx2", "发射链路", "Transmit Chain");
        Register("Menu.File.TplLnaFe", "接收前端", "Receiver Front-End");
        Register("TplGal.Title", "预置模板", "Templates");
        Register("TplGal.Subtitle", "选择要载入的射频链路模板，载入后将替换当前链路。", "Choose an RF chain template to load (replaces the active chain).");
        Register("TplGal.All", "全部", "All");
        Register("TplGal.Rx", "接收 RX", "Receive (RX)");
        Register("TplGal.Tx", "发射 TX", "Transmit (TX)");
        Register("TplGal.Starter", "基础", "Starter");
        Register("TplGal.Load", "载入模板", "Load Template");
        Register("TplGal.Cancel", "取消", "Cancel");
        Register("Menu.File.Open", "打开工程…", "Open Project…");
        Register("Menu.File.Recent", "最近打开", "Recent Projects");
        Register("Menu.File.RecentEmpty", "（暂无最近工程）", "(No Recent Projects)");
        Register("Menu.File.RecentClear", "清空最近记录", "Clear Recent List");
        Register("Menu.File.Definition", "工程定义…", "Project Definition…");
        Register("Menu.File.DefinitionTip", "射频工作条件、指标规格、计算模型与文档信息",
            "RF operating conditions, spec targets, calculation models, and document metadata");
        Register("Menu.File.Save", "保存工程", "Save Project");
        Register("Menu.File.SaveAs", "另存为…", "Save As…");
        Register("Menu.File.CheckUpdate", "检查更新…", "Check for Updates…");
        Register("Menu.File.AutoCheckUpdates", "启动时自动检查更新", "Auto-Check Updates on Startup");
        Register("Menu.File.Shortcuts", "快捷键速查…", "Keyboard Shortcuts…");
        Register("Top.ThemeBtnTip", "一键切换明色 / 深色主题", "Toggle Light / Dark theme");
        Register("Shortcuts.Title", "快捷键速查", "Keyboard Shortcuts");
        Register("Shortcuts.Close", "关闭", "Close");
        Register("Lib.QuickInsert", "插入链路", "Insert");
        Register("Cascade.StateCompareHint", "点击任意工况行可直接切换当前工作状态", "Click any state row to switch the active operating state");
        Register("Cascade.StateDeltaBtn", "Δ 相对标称", "Δ vs Nominal");
        Register("RfTools.SyncChain", "从当前链路同步", "Sync from Chain");
        Register("RfTools.SyncChainTip", "将当前链路的工作频点、Z0、带宽、总 NF 与输出功率同步至射频工具", "Populate T-Line, Matching & Calculators from active chain");
        Register("RfTools.CopyResult", "复制结果", "Copy Result");
        Register("RfTools.CopyTip", "复制当前射频工具计算结果", "Copy active RF tool results");
        Register("Top.UpdateBadgeTip", "发现远程仓库新版本，点击查看更新详情并安装", "New version available on GitHub Releases; click to view and install");
        Register("Update.Title", "软件更新", "Software Update");
        Register("Update.Checking", "正在检查更新…", "Checking for Updates…");
        Register("Update.NotesHeader", "更新说明", "Release Notes");
        Register("Update.AutoCheck", "启动时自动检查更新", "Auto-check on startup");
        Register("Update.SkipBtn", "跳过此版本", "Skip Version");
        Register("Update.OpenGitHub", "GitHub 发布页", "GitHub Release");
        Register("Update.DownloadInstallBtn", "下载并安装", "Download & Install");
        Register("Update.DownloadPortableBtn", "下载便携版 (.zip)", "Download Portable (.zip)");
        Register("Update.CancelDownloadBtn", "取消下载", "Cancel Download");
        Register("Update.RecheckBtn", "重新检查", "Check Again");

        Register("Top.UndoTip", "撤销 (Ctrl+Z)", "Undo (Ctrl+Z)");
        Register("Top.RedoTip", "重做 (Ctrl+Y / Ctrl+Shift+Z)", "Redo (Ctrl+Y / Ctrl+Shift+Z)");
        Register("Top.SpecBtnDefault", "规格设置", "Specs");
        Register("Top.SpecBtnTip", "查看全链路规格核验摘要或配置门限与计算模型", "View spec compliance summary or configure targets & models");
        Register("Top.SpecBtnNoActiveTip", "请添加或启用器件", "Add or enable at least one stage");
        Register("Top.SpecBtnSummaryTip", "通过 {0} · 未达标 {1} · 待确认 {2}，点击查看明细",
            "Pass {0} · Fail {1} · Pending {2}. Click for details");
        Register("Top.SpecNotComputed", "未计算", "Not Eval");
        Register("Top.SpecPassAll", "规格 {0}/{1} ✓", "Specs {0}/{1} ✓");
        Register("Top.SpecFailCount", "规格 {0}/{1} · {2} 未达标", "Specs {0}/{1} · {2} Fail");
        Register("Top.SpecPending", "规格 {0}/{1} 待确认", "Specs {0}/{1} Pending");

        Register("Top.Arch.Infeasible", "架构不可行 · S{0}", "Infeasible · S{0}");
        Register("Top.Arch.DeviceWarn", "器件告警 · S{0}", "Stage Alert · S{0}");
        Register("Top.Arch.NeedEnable", "待启用器件", "No Active Stage");
        Register("Top.Arch.NeedAdd", "待添加器件", "No Stages");
        Register("Top.Arch.PassbandOk", "通带可行", "Passband OK");
        Register("Top.Arch.NoMixer", "无变频级", "No Mixer");
        Register("Top.Arch.ViewDetailsTip", "查看规格与器件明细", "View spec and stage diagnostics");

        Register("Top.LibDrawerBtn", "器件库", "Component Library");
        Register("Top.LibDrawerTip", "全局展开/收起离线器件库抽屉（Esc 关闭）",
            "Toggle offline component library drawer (Esc to close)");
        Register("Top.LibScrimTip", "点击遮罩收起器件库抽屉 (Esc)", "Click backdrop to close Component Library drawer (Esc)");

        Register("Top.ExportBtn", "导出 ▾", "Export ▾");
        Register("Top.ExportBtnTip", "导出报告或表格", "Export reports or spreadsheets");
        Register("Menu.Export.Word", "Word 报告 (.docx)", "Word Report (.docx)");
        Register("Menu.Export.Html", "HTML 报告 (.html)", "HTML Report (.html)");
        Register("Menu.Export.Excel", "Excel 工作簿 (.xlsx)", "Excel Workbook (.xlsx)");
        Register("Menu.Export.Csv", "CSV 级联表 (.csv)", "CSV Table (.csv)");

        // Spec Bus Popup
        Register("SpecPopup.Title", "系统规格核验", "System Spec Compliance");
        Register("SpecPopup.ConfigBtn", "配置规格…", "Configure…");
        Register("SpecPopup.EmptyNoActive", "未计算，请先添加或启用器件。", "Not evaluated. Add or enable a stage first.");
        Register("SpecPopup.EmptyNoTarget", "尚未设定设计指标门限，点击右侧配置。", "No spec targets configured yet. Click Configure to set limits.");
        Register("SpecPopup.Pending", "待确认", "Pending");
        Register("SpecPopup.Pass", "通过 {0}", "PASS {0}");
        Register("SpecPopup.Fail", "未达标 {0}", "FAIL {0}");
        Register("SpecPopup.RowFormat", "{0} ({1}) · 预计 {2}", "{0} ({1}) · Est. {2}");
        Register("SpecPopup.LocateTip", "点击定位相关参数", "Click to locate governing stage");
        Register("SpecPopup.WarningsHeader", "架构与器件告警 ({0}) · 点击定位", "Architecture & Stage Alerts ({0}) · Click to locate");
        Register("SpecPopup.WarningFallback", "电平或频带告警 · 点击定位", "Level or passband alert · Click to locate");
        Register("SpecPopup.ReasonMissing", "缺少参数", "Missing data");
        Register("SpecPopup.ReasonWorstSpur", "最差带内杂散", "Worst in-band spur");
        Register("SpecPopup.ReasonDominant", "主要贡献级", "Dominant stage");
        Register("SpecPopup.LocateStatus", "{0} · {1} S{2} {3}", "{0} · {1}: S{2} {3}");
        Register("SpecPopup.SummaryStatus", "{0} · 目标 {1} · 当前 {2}", "{0} · Target {1} · Est. {2}");

        // Status bar
        Register("Status.Ready", "计算就绪", "Ready");
        Register("Status.ChainStats", "{0} 级 · {1} ms", "{0} Stages · {1} ms");
        Register("Status.FreqUnitTip", "全局频率单位切换 (MHz / GHz)，同步联动频率规划、级联曲线与 S 参数",
            "Toggle global frequency unit (MHz / GHz) across Frequency Planning, Plots, and S-Parameters");
        Register("Status.MinP1Margin", "最小 P1 裕量 {0} dB", "Min P1dB Margin {0} dB");
        Register("Status.MinP1Missing", "最小 P1 裕量 缺 OP1dB", "Min P1dB Margin: No OP1dB");
        Register("Status.MinP1Dash", "最小 P1 裕量 —", "Min P1dB Margin —");

        // File dialogs & lifecycle messages
        Register("FileFilter.Project", "RFPlanner 工程 (*.rfp.json)|*.rfp.json|JSON 文件 (*.json)|*.json",
            "RFPlanner Project (*.rfp.json)|*.rfp.json|JSON Files (*.json)|*.json");
        Register("FileFilter.Word", "Word 工程方案报告 (*.docx)|*.docx", "Word Engineering Proposal (*.docx)|*.docx");
        Register("FileFilter.Excel", "Excel 多表工作簿 (*.xlsx)|*.xlsx", "Excel Multi-Sheet Workbook (*.xlsx)|*.xlsx");
        Register("FileFilter.Html", "HTML 评审报告 (*.html)|*.html", "HTML Review Report (*.html)|*.html");
        Register("FileFilter.Csv", "CSV 表格 (*.csv)|*.csv", "CSV Table (*.csv)|*.csv");

        Register("Dialog.Unsaved.Title", "未保存的修改", "Unsaved Changes");
        Register("Dialog.Unsaved.Message", "当前工程「{0}」有未保存的修改，是否先保存？",
            "Project \"{0}\" has unsaved changes. Save before continuing?");
        Register("Dialog.S2pMissing.Title", "S2P 文件缺失提醒", "Missing S2P Files");
        Register("Dialog.S2pPartial.Title", "S2P 文件未全部加载", "Some S2P Files Not Loaded");
        Register("Dialog.S2pMissing.Body", "以下器件关联的实测 S2P 文件缺失或无法解析，已自动回退为标称 Gain / NF 参数：\n\n• {0}",
            "The following S2P files are missing or unreadable and fell back to nominal Gain / NF parameters:\n\n• {0}");
        Register("Dialog.StartupOpenFail.Title", "打开工程失败", "Failed to Open Project");
        Register("Dialog.StartupOpenFail.Body", "无法打开启动指定的工程文件：\n{0}\n\n{1}",
            "Unable to open startup project file:\n{0}\n\n{1}");

        Register("Status.StartupOpenFail", "启动加载工程失败：{0}", "Failed to load startup project: {0}");
        Register("Status.SaveFailed", "保存失败：{0}", "Save failed: {0}");
        Register("Status.OpenFailed", "打开失败：{0}", "Open failed: {0}");
        Register("Status.RecentMissing", "工程文件不存在，已从最近列表移除：{0}", "Project file not found; removed from recent list: {0}");
        Register("Status.RecentCleared", "已清空最近打开记录", "Recent project list cleared");
        Register("Status.OverrideCleared", "已清除「{0}」的系统条件覆写，恢复为标称基准",
            "Cleared operating-point overrides for \"{0}\" (restored nominal baseline)");
        Register("Status.ExportWordOk", "已导出 Word 方案报告：{0}", "Exported Word proposal: {0}");
        Register("Status.ExportWordFail", "导出 Word 报告失败：{0}", "Failed to export Word report: {0}");
        Register("Status.ExportExcelOk", "已导出 Excel 工作簿：{0}", "Exported Excel workbook: {0}");
        Register("Status.ExportExcelFail", "导出 Excel 失败：{0}", "Failed to export Excel workbook: {0}");
        Register("Status.ExportHtmlOk", "已导出 HTML 报告：{0}", "Exported HTML report: {0}");
        Register("Status.ExportHtmlFail", "导出报告失败：{0}", "Failed to export HTML report: {0}");
        Register("Status.ExportCsvOk", "已导出 CSV：{0}", "Exported CSV: {0}");
        Register("Status.ExportCsvFail", "导出 CSV 失败：{0}", "Failed to export CSV: {0}");

        // AppController common lifecycle & stage action status strings
        Register("Ctrl.UndoOk", "已撤销上一步修改", "Undid last change");
        Register("Ctrl.RedoOk", "已重做修改", "Redid change");
        Register("Ctrl.OpenOk", "已打开工程：{0}", "Opened project: {0}");
        Register("Ctrl.OpenMissingS2p", "⚠ 已打开 {0}，但 {1} 个 S2P 加载失败（已回退标称参数）",
            "⚠ Opened {0}, but {1} S2P file(s) failed to load (using nominal parameters)");
        Register("Ctrl.OpenEmbeddedS2p", "已打开工程：{0}（从工程内嵌恢复 {1} 个 S2P）",
            "Opened project: {0} (restored {1} embedded S2P file(s))");
        Register("Ctrl.SaveOk", "已保存工程：{0}", "Saved project: {0}");
        Register("Ctrl.NeedBlankSetup", "请先设置输入频率、带宽和功率", "Set input frequency, bandwidth, and input power first");
        Register("Ctrl.PresetLoaded", "已载入模板：{0} · 器件参数为模板默认值", "Loaded template: {0} · Stage parameters are template defaults");
        Register("Ctrl.StateAdded", "已新增工作状态：{0}", "Added operating state: {0}");
        Register("Ctrl.StateDuplicated", "已复制当前工作状态", "Duplicated active operating state");
        Register("Ctrl.StateNominalLocked", "标称基准状态不可删除", "Nominal baseline state cannot be deleted");
        Register("Ctrl.StateDeleted", "已删除工作状态：{0}", "Deleted operating state: {0}");
        Register("Ctrl.StateRenamed", "已重命名工作状态为「{0}」", "Renamed operating state to \"{0}\"");
        Register("Ctrl.CustomStateName", "自定义状态 {0}", "Custom State {0}");
        Register("Ctrl.CopySuffix", " (副本)", " (Copy)");
        Register("Ctrl.McComplete", "蒙特卡洛 {0} 次仿真完成（耗时 {1} ms，良率 {2}%）",
            "Monte Carlo ({0} runs) completed in {1} ms (Yield {2}%)");

        Register("Ctrl.StageInserted", "已插入 S{0} · {1}", "Inserted S{0} · {1}");
        Register("Ctrl.StageInsertedIfPending", "已插入 S{0} · {1}，IF {2} MHz 待规划：当前带宽下没有可用默认 IF",
            "Inserted S{0} · {1} (IF {2} MHz needs planning: no default IF fits current bandwidth)");
        Register("Ctrl.LibInserted", "已从器件库插入 S{0} · {1}", "Inserted S{0} · {1} from library");
        Register("Ctrl.LibInsertedS2p", "已从器件库插入 S{0} · {1}（已自动加载 S2P）", "Inserted S{0} · {1} from library (S2P loaded)");
        Register("Ctrl.LibInsertedIfPending", "已从器件库插入 S{0} · {1}，IF {2} MHz 待规划：当前带宽下没有可用默认 IF",
            "Inserted S{0} · {1} from library (IF {2} MHz needs planning for current bandwidth)");
        Register("Ctrl.LibReplaced", "已将 S{0} 替换为 {1}", "Replaced S{0} with {1}");
        Register("Ctrl.LibReplacedS2p", "已将 S{0} 替换为 {1}（已自动加载 S2P）", "Replaced S{0} with {1} (S2P loaded)");
        Register("Ctrl.LibReplacedIfPending", "已将 S{0} 替换为 {1}，IF {2} MHz 待规划：当前带宽下没有可用默认 IF",
            "Replaced S{0} with {1} (IF {2} MHz needs planning for current bandwidth)");
        Register("Ctrl.StageDuplicated", "已复制至 S{0}（Ctrl+Z 可撤销）", "Duplicated to S{0} (Ctrl+Z to undo)");
        Register("Ctrl.MinOneStage", "链路至少需保留 1 级器件", "Chain must keep at least 1 stage");
        Register("Ctrl.StageDeleted", "已删除 S{0} · {1}（Ctrl+Z 可撤销）", "Deleted S{0} · {1} (Ctrl+Z to undo)");
        Register("Ctrl.StageMoved", "已移动 {0} 至 S{1}", "Moved {0} to S{1}");
        Register("Ctrl.AttenState", "S{0} {1} 衰减量 → {2} dB（仅 {3}）", "S{0} {1} Atten → {2} dB ({3} only)");
        Register("Ctrl.AttenS2p", "S{0} {1} 衰减量 → {2} dB（基于 S2P 叠加增量）", "S{0} {1} Atten → {2} dB (delta over S2P)");
        Register("Ctrl.AttenNominal", "S{0} {1} 衰减量 → {2} dB", "S{0} {1} Atten → {2} dB");
        Register("Ctrl.CouplerFloor", "S{0} 耦合器增益受物理下限约束，已保持 {1} dB", "S{0} coupler gain clamped at physical floor ({1} dB)");
        Register("Ctrl.PassiveFloor", "S{0} 无源插损已保持 {1} dB", "S{0} passive loss kept at {1} dB");
        Register("Ctrl.FilterLossZero", "S{0} 受带外/阻带抑制 {1} dB 约束，标称插损已达 0 dB 下限",
            "S{0} nominal IL reached 0 dB floor (stopband rejection {1} dB)");
        Register("Ctrl.PassiveLossState", "S{0} 无源插损 → {1} dB（已自动取负，仅 {2}）", "S{0} Passive IL → {1} dB (negated, {2} only)");
        Register("Ctrl.GainState", "S{0} 增益 → {1} dB（仅 {2}）", "S{0} Gain → {1} dB ({2} only)");
        Register("Ctrl.PassiveLossS2p", "S{0} 无源插损 → {1} dB（基于 S2P 叠加增量）", "S{0} Passive IL → {1} dB (delta over S2P)");
        Register("Ctrl.GainS2p", "S{0} 增益 → {1} dB（基于 S2P 叠加增量）", "S{0} Gain → {1} dB (delta over S2P)");
        Register("Ctrl.FilterLossZeroEff", "S{0} 受阻带抑制 {1} dB 约束，标称插损已设为 0 dB（有效增益 {1} dB）",
            "S{0} nominal IL set to 0 dB under {1} dB stopband rejection (effective gain {1} dB)");
        Register("Ctrl.FilterLossNomEff", "S{0} 标称插损 → {1} dB（含抑制后有效增益 {2} dB）",
            "S{0} Nominal IL → {1} dB (effective gain {2} dB with rejection)");
        Register("Ctrl.PassiveLossNeg", "S{0} 无源插损 → {1} dB（已自动取负）", "S{0} Passive IL → {1} dB (auto-negated)");
        Register("Ctrl.GainNom", "S{0} 增益 → {1} dB", "S{0} Gain → {1} dB");
        Register("Ctrl.NfState", "S{0} NF → {1} dB（仅 {2}）", "S{0} NF → {1} dB ({2} only)");
        Register("Ctrl.NfS2p", "S{0} NF → {1} dB（基于 S2P 叠加增量）", "S{0} NF → {1} dB (delta over S2P)");
        Register("Ctrl.Oip3Ideal", "S{0} OIP3 → 理想线性", "S{0} OIP3 → Ideal Linear");
        Register("Ctrl.Op1dbIdeal", "S{0} OP1dB → 理想线性", "S{0} OP1dB → Ideal Linear");
        Register("Ctrl.StageName", "S{0} 名称 → {1}", "S{0} Name → {1}");
        Register("Ctrl.CompPropOn", "已开启 Rapp 软压缩电平传递", "Enabled Rapp soft-compression level propagation");
        Register("Ctrl.CompPropOff", "已切回经典线性电平预算", "Switched to linear level budget");
        Register("Ctrl.FollowS2pOn", "已开启主级联跟随实测 S2P 频响插值", "Enabled S2P interpolation in main cascade");
        Register("Ctrl.FollowS2pOff", "主级联已切回标称增益/NF 参数", "Switched main cascade back to nominal Gain/NF");
        Register("Ctrl.GroupChanged", "S{0} 分组 → {1}", "S{0} Group → {1}");
        Register("Ctrl.Ungrouped", "未分组", "Ungrouped");
        Register("Ctrl.OnlyStateTag", "（仅 {0}）", " ({0} only)");
        Register("Ctrl.SfbSelected", "S{0} 选通 {1} ({2}, -{3} dB){4}", "S{0} selected {1} ({2}, -{3} dB){4}");
        Register("Ctrl.SfbOverrideAuto", "S{0} 已恢复跟随自动/默认选通（仅 {1}）", "S{0} restored auto/default channel ({1} only)");
        Register("Ctrl.SfbOverrideLocked", "S{0} 已锁定当前通道（仅 {1}）", "S{0} locked active channel ({1} only)");
        Register("Ctrl.SfbAutoOn", "S{0} 已开启按频点自动选通", "S{0} auto channel switching enabled");
        Register("Ctrl.SfbAutoOff", "S{0} 已切回手动选通", "S{0} switched to manual channel selection");
        Register("Ctrl.S2pLoaded", "已为 S{0} 载入 S2P：{1}", "Loaded S2P for S{0}: {1}");
        Register("Ctrl.S2pCleared", "已清除 S{0} 的 S2P 文件", "Cleared S2P file for S{0}");

        // V1.3.0 Verification Center, Baseline, Variants, Inverse Budget & Stage V1.3.0 Model
        Register("Nav.VerifyCenter", "验证决策", "Verify & Trade");
        Register("Nav.VerifyCenterTip", "全频段/全温度/全工况合规矩阵、多架构方案比选与指标反向可行域",
            "Multi-corner compliance matrix, architecture trade study, and inverse parameter feasible region");
        Register("Verify.Tab.Compliance", "全角点验证矩阵", "Compliance Matrix");
        Register("Verify.Tab.TradeStudy", "架构方案比选", "Variants & Trade");
        Register("Verify.Tab.Inverse", "指标反解与可行域", "Inverse Budget");
        Register("Cascade.PinBaseline", "钉选基线", "Pin Baseline");
        Register("Cascade.ClearBaseline", "清除基线", "Clear Baseline");
        Register("Cascade.PinBaselineTip", "钉选当前指标为设计基线，调参时在 KPI 卡片实时显示 Δ 变化量",
            "Pin current KPIs as a design baseline to display live Δ deltas while iterating");
        Register("Settings.Spec.GainMax", "链路增益上限", "Max Cascade Gain");
        Register("Settings.Spec.Flatness", "带内增益平坦度", "Gain Flatness (P-P)");
        Register("Settings.Spec.BandRulesTitle", "多频段差异化指标规则（可选）", "Subband Differentiated Spec Rules (Optional)");
        Register("Settings.Spec.AddBandRule", "+ 添加频段规则", "+ Add Band Rule");
        Register("StgEd.V130.Title", "温漂系数 · 多频点手册表 · 数据可信度", "Temp Drift · Multi-Freq Table · Data Provenance");
        Register("StgEd.V130.Provenance", "数据可信度", "Data Provenance");
    }
}
