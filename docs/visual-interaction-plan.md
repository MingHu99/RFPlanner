# RFPlanner v1.3.2 视觉与交互优化方案（只读研究）

> 依据：19 张实拍截图中的 12 张重点审阅 + 主题/壳层/6 个工作台 XAML 与 C# 构建器源码 + `check-ui-literals.ps1` 8 道门禁。全部结论都对应到截图位置或源码行，没有修改任何代码。

| 级联工作台（明色） | 变频工作台（暗色） |
|---|---|
| ![级联工作台（明色）](screenshots/zh-cascade-light.png) | ![变频工作台（暗色）](screenshots/en-freq-workbench-dark.png) |
| **全角点验证矩阵** | **阻塞干扰** |
| ![全角点验证矩阵](screenshots/zh-verify-compliance-light.png) | ![阻塞干扰](screenshots/zh-blocker-light.png) |
| **架构方案比选** | **传输线计算器** |
| ![架构方案比选](screenshots/zh-verify-trade-light.png) | ![传输线计算器](screenshots/zh-rftools-tline-light.png) |

---

## 1. 现状视觉诊断

### ① 框太多：卡片套卡片，工具栏也做成卡片（违反“简洁”）
- 每个工作台顶部都叠着 2–3 条有边框的横向卡片：**Tab 条卡片 → 控制条卡片 → 内容卡片**。验证中心最典型：Tab 条（`VerificationCenterView.xaml` L14）、控制条（L37）、基线横幅（L139）各是一个 `GlassPanel`。一屏上方约 100px 被三道横框占掉。
- 卡片里面还有卡片：传输线页的 6 个 KPI 用 `SubtleGlassPanel` 套在 `GlassPanel` 里；S2P 附件列表每行都有边框，而且每行一个“Load .s2p”按钮（共 19 个）；最差角点、分段预算、强干扰源配置、匹配方案也都是“卡中卡”。主题里自己写的 *Single-Elevation Rule: ZERO nested panels inside*（`LightGlassTheme.xaml` L86）在页面中被大量违反。
- 根因：明色的三层表面 `#F3F6FA / #F8FAFC / #FFFFFF` 亮度几乎一样，卡片只能靠 1px 框线才看得出边界，于是所有东西都加了框。

### ② 按钮层级扁平，胶囊堆叠（违反“专业 / 简洁”）
- 项目里 `MiniPillButton` 用了 90 次、`CompactPillButton` 86 次，但**没有幽灵按钮**（无边框的低调按钮）这一层。顶部栏 7 个按钮都是同样的白底加边框（文件、撤销、重做、主题、规格、器件库、导出），规格状态这种真正重要的信息反而不突出。
- Tab 有 **4 种写法**：分段控件（Plots/Freq）、胶囊 Tab（S 参数的 `RF Section (10.00 GHz)`）、侧栏导航、双态卡片（Freq 页选“高本振 / 低本振”的两张卡）。同一种操作长得不一样，用户要自己分辨。
- “器件库”在顶部栏和级联画布右上角各出现一次，而且画布那个是主色按钮，一屏上有两个同名入口。

### ③ 对齐与度量不统一，还有布局跳动（违反“工整”）
- **圆角有 11 种值**：`2 / 3.5 / 4 / 4.5 / 5 / 6 / 7 / 8 / 9 / 10 / 19`，而令牌只定义了 4/7/10 三档。**Padding 约 30 种组合**（`12,10`、`12,9`、`10,9`、`14,12`……），卡片间距有时 10 有时 8。
- **字号与自定规范冲突**：XAML 里 `FontSize="11"` 出现 101 次、`11.5` 10 次、`12.5` 1 次；级联卡片的遥测数据、徽标、页脚全是 `10.0`（`CascadeView.Cards.cs` L474/L494/L654）。这违反已定的“整数且 ≥12px”锐利字体规范，门禁只拦 <10，所以没报出来。
- **切换时宽度会变**：`SegmentedBtnActive`、`NavButtonActive`、`ActivePillButton` 选中时都从 Normal 改成 Bold，文字变宽，同一行的兄弟按钮会被挤动。
- **拖拽时卡片内容错位**：拖动插入提示把卡片边框改成 `Thickness(3,1,1,1)`（`Cards.cs` L811/L830），没有补偿 Padding，内容会横移 2px。
- 侧栏导航行距不均：“频率规划 / 链路预算”用 `Margin 0,0,0,5`，其余项用 `0,0,0,2`，截图里能看出 35px 和 32px 两种行距。
- 级联画布固定高 310px，第三排卡片被横向截断了一半（截图 y≈405）。
- 图表刻度不规整：杂散谱 X 轴是 `0 / 1727 / 3453 / 5180…`（`SpurRenderer.cs` 写死 `xDivs = 6` 直接等分，没有用已有的 `ComputeNiceRange`）；反解图 X 轴是 `+10 / +14.2 / +18.4…`。刻度用的是 `Cascadia Mono`，和界面的 Segoe UI 混在一起。其实 Segoe UI 的数字默认就是等宽的，不需要换等宽字体。

### ④ 语义色用得太多，成了“圣诞树”（违反“专业”）
- 级联卡片上每类器件的图标颜色都不同（放大器蓝、衰减器橙、混频器紫、限幅器红、滤波器绿），级号徽标一律用主色，正增益数值也标蓝。结果是颜色分不出“状态”和“类别”。
- m×n 杂散表的 64 个格子和全角点热力图的 90 个格子，都是满填充色 + 彩色边框 + 彩色文字三重着色。暗色主题下红、绿、琥珀色块尤其刺眼（见暗色截图右侧）。
- 一条 KPI 带里同时出现红、橙、绿、蓝（EVM 页：5.15% 红、64-QAM 橙、36.2 dB 绿）；∑Gain 默认用主色。主色同时承担了“链接 / 选中 / 强调数值 / 类别”四种含义。

### ⑤ 交互反馈缺失（违反“可交互性强”）
- 全局把 `Button / ToggleButton / RadioButton` 的 `FocusVisualStyle` 设成了 `{x:Null}`，但 `NavButton`、`SegmentedBtn`、`MicroIconButton`、级联卡片都没有补上键盘焦点样式。用 Tab 键移动时看不到焦点在哪。
- 除 `MicroIconButton` 外，按钮模板**都没有按下（Pressed）状态**。
- **级联卡片没有悬停状态**，删除按钮 × 只在选中后才出现；右键菜单功能很全，但用户看不出来有这些操作。
- 阻塞页默认勾选“显示数值”，19 级 × 3 条曲线的数据标签大量重叠（S11/S12 附近的 `12.7 / 2.7 / -3.9` 叠在一起）。
- 能点的值和只是强调的值看起来一样：汇总表里“S7 一级低噪放 (32%)”（可跳转）和“-70.8 dBm”（只是强调）都是蓝字。

### ⑥ 暗色主题有层级反转
- `SegmentedBtnActive` 的背景用 `GlassCardBrush`（暗色 `#1A2232`），但外框 `SegmentedHost` 用 `GlassSubtleBrush`（`#1F293B`）。**选中项比外框还暗**，暗色截图里的“Spectrum / m×n Matrix”能看出来。
- 暗色主按钮 `#38BDF8` 亮度很高，在克制的暗色界面里“Add Mixer”过于抢眼。

---

## 2. 全局设计系统升级方案（令牌与外框）

### 2.1 表面层级与去框降噪

| 层级 | 用途 | 明色（建议） | 暗色（现值保留） | 边框 |
|---|---|---|---|---|
| L0 Canvas | 窗口底、页头条 | `#F3F6FA`→可选 `#EEF2F6` | `#0B0E14` | 无 |
| L1 Card | 唯一有框的容器 | `#FFFFFF` | `#1A2232` | 1px `Hairline` |
| L1.5 Inset | 卡片内分区（KPI 带、表头、检查器） | `#F8FAFC` | `#161D2B` | 只用 1px **Divider** 分隔，不加四边框 |
| L2 Popup | 下拉/菜单 | `#FFFFFF` | `#1E2738` | `HairlineStrong` + 阴影放在兄弟 Border 上（现做法保留） |

**三条规则（写进主题注释，并由评审执行）：**
1. **一个区域只允许一层有框容器。** 卡片内部分区一律用单边 Divider（`BorderThickness="0,0,0,1"`）或底色阶梯，不再嵌套四边框。
2. **工具栏和 Tab 条不再做成卡片**，改为新建的 `PageHeaderBar` 样式：透明背景、高 36–40px、直接放在画布上。
3. 新增 **`DividerColor`** 令牌，用于卡片内部分隔线，比描边更浅：明色 `#EDF1F6`，暗色 `#263247`。`Hairline` 只留给卡片外框。

**新增的对称令牌**（两份 Palette 各加一次，满足门禁 #7 的键对等）：

| Key | Light | Dark | 用途 |
|---|---|---|---|
| `DividerColor` | `#EDF1F6` | `#263247` | 卡片内部分隔 |
| `SegmentActiveBgColor` | `#FFFFFF` | `#2A3650` | **修复暗色分段控件反转** |
| `PressedSurfaceColor` | `#E2E8F0` | `#2B3A55` | 按下态 |
| `FocusRingColor` | `#0284C7` | `#7DD3FC` | 键盘焦点环 |
| `NavIndicatorColor` | `#0369A1` | `#38BDF8` | 导航和 Tab 的 2–3px 指示条 |

### 2.2 字体、数字排布与留白标尺

**字号阶梯**（全部为整数且 ≥12，延续已定的锐利显示规范）：

| Token | 值 | 字重 | 用途 |
|---|---|---|---|
| `TypeDisplaySize` | 20 | Bold | 空状态标题 |
| `TypeKpiSize` | 15→**18** | Bold + Tabular | KPI 主值（和 13px 标题拉开层级） |
| `TypeTitleSize` | 14 | Bold | 卡片标题、项目名 |
| `TypeLabelSize` | 13 | Normal | 导航、Tab |
| `TypeBodySize` | 12 | Normal | 表格、表单 |
| `TypeCaptionSize` | 12 | Normal + Muted 色 | 说明、单位、图例（靠颜色区分层级，不靠缩小字号） |

- **全量替换**：XAML 中的 `11 / 11.5 / 12.5` 改为令牌；`CascadeView.Cards.cs` 中的 10.0 改为 12（卡片内单位可以省略，完整单位放进已有的 ToolTip）。
- **图表**：`RfChartCanvas.cs` L77 的 `MonoFont` 改为 `Segoe UI`（数字本身等宽），刻度字号统一 11→12。`SpurRenderer` 和反解图的 X 轴改用 `ComputeNiceRange`，按 1-2-2.5-5 取整。
- **中文不加字距**：`TrackedTextBlock` 的 `LetterSpacing`（0.65 / 0.35）只用于纯拉丁字符的级号徽标，中文器件名设为 0。
- 所有数值列统一**右对齐 + `Typography.NumeralAlignment="Tabular"`**，做成一个 `NumericCell` 样式，不再逐处手写。

**留白标尺（4px 网格）**：把 `sys:Double` 和 `Thickness` 令牌写进 `LightGlassTheme.xaml`：
- `Space` 取 4 / 8 / 12 / 16 / 24
- `PageMargin = 12,8,12,12`（现为 `14,10,14,12`）
- `CardPadding = 12`，卡片标题区 `CardHeaderPadding = 12,8`
- 卡片之间统一 **8**（消除 8 和 10 混用）
- 控件高度三档：**28（MD）/ 24（SM）/ 20（XS，仅用于状态栏和行内）**，淘汰 19 / 21 / 22 / 23 / 26 这类临时值

**圆角三档**：`RadiusSm 4`（徽标、热力格、复选框）/ `RadiusMd 6`（按钮、输入框、分段外框；内嵌分段按钮用 4，保持同心）/ `RadiusLg 8`（卡片、弹层）。现在卡片 R10 配极浅的底色显得“软”，专业仪器类软件通常用 6–8。

### 2.3 顶部栏、侧栏导航与按钮层级

**按钮四级体系**（新增 2 个样式，其余保留）：

| 级别 | 样式 | 外观 | 使用约束 |
|---|---|---|---|
| Primary | `AccentButton` | 实底主色 | **每个页面区域最多 1 个** |
| Secondary | `GlassButton / MiniPill` | 白底 + 边框 | 表单提交、次要确认 |
| **Ghost（新）** | `GhostButton` / `GhostIconButton` | 无底无框；悬停用 `HoverSurface`，按下用 `PressedSurface` | 顶部栏、图表“导出▾”、行内操作、侧栏折叠按钮 |
| Toggle Chip | `ActivePill` | 浅主色底 | **只用于筛选和多选**，不再当 Tab 用 |

**Tab 只保留两种：**
- `SegmentedBtn`：局部视图切换，2–4 项，例如“汇总 | 详情”“输出频谱 | m×n 轨迹”。
- **`PageTabBtn`（新）**：页面级子页，例如验证中心 3 页、Plots 7 页、RF 工具 3 页、S 参数 3 个分段。外观是文字加底部 2px `NavIndicator` 指示条，不带外框。这是 Linear / PathWave 常用的做法，可以少掉一圈外框。

**顶部栏改造（`MainWindow.xaml` L280–L400）：**
```
[项目名 14B  · 通带可行▸ · RX · 标称态]      [文件▾][↶][↷] │ [● 规格 3/4 · 1 未达标] │ [器件库][导出▾][☾]
  Ghost 组（无框）                                          只有状态胶囊保留底色                Ghost
```
- 画面上只剩**一个有颜色的元素**，也就是规格状态胶囊，让它成为视觉焦点。
- `ArchitectureButton`（“通带可行”）悬停时加下划线和 `›`，提示它可以点击。
- 画布上的“器件库”改为“插入器件”（Primary）；顶部栏的入口降为 Ghost，避免一屏两个同名按钮。

**侧栏导航：**
- 选中态改为 `AccentSoft` 底 + 左侧 3px `NavIndicator` 指示条，**去掉 1px 主色边框**，字重保持不变（避免宽度跳动）。
- 所有导航项统一 `Height=30`、`Margin=0,0,0,2`；分组标题上方留 12px，这样能看出分组节奏。
- 工作点表单：单位从标签中拿出来，作为输入框内右侧的灰色后缀（`Freq In` + `MHz`）。英文标签随之变短，不会截断。`→`、`▾` 等行内按钮统一换成 Lucide 图标（`ChevronDown / ArrowRight`），尺寸 12。

### 2.4 明暗主题色彩约束与微交互规范

**语义色只用于三件事：状态（成功/警告/危险）、选中、可交互提示。** 具体约束：
- 数据值一律用 `TextPrimary`。只有**不达标**时换成 `DangerText`；达标时不上绿色，最多在标签旁放一个 `✓` 字形。
- 器件图标默认用**单色** `TextSecondary`；选中时用 `AccentText`，失败时用 `DangerText`。类别靠图形区分，不靠颜色。
- 主色文字只用于链接、选中和可点击的值。可点击的值悬停时加下划线和 `›`，和只是强调的值区分开。
- 暗色主按钮 `AccentButtonBgColor` 从 `#38BDF8` 降一档到 `#0EA5E9`，深色文字对比度约 6.8:1，仍满足 AA。

**统一的交互状态（写进所有按钮模板）：**

| 状态 | 视觉 | 实现（不使用 Effect） |
|---|---|---|
| Hover | 背景改为 `HoverSurface`；有边框的控件改为 `AccentBorder` | Trigger |
| Pressed | 背景改为 `PressedSurface` | `IsPressed` Trigger |
| Focus（键盘） | 外圈 2px `FocusRing` | 模板内加一个兄弟 Border：`Margin=-3`、`CornerRadius=Md+3`、`IsHitTestVisible=False`，由 `IsKeyboardFocused` 控制显示 |
| Selected | 指示条或浅主色底，**字重不变** | 见下 |
| Disabled | `Opacity 0.45` | 保持现状 |

**防止宽度跳动的写法**：分段、导航、胶囊按钮模板里的 ContentPresenter 外面包一层 Grid，放一个隐藏的加粗副本占宽，例如 `<TextBlock Text="{TemplateBinding Content}" FontWeight="Bold" Visibility="Hidden"/>`。这样切换选中时宽度固定，同时保留“选中加粗”。

---

## 3. 重点工作台逐页改造

### 3.1 主壳层 + 级联预算工作台（CascadeView）

| 改造点 | 现状（截图 / 源码） | 改造 | 预期观感 |
|---|---|---|---|
| 器件面板（11 类） | 每个图标一种颜色 | 单色图标，悬停显示 `AccentText` 并加底色块 | 顶栏从“彩色”变“仪器面板” |
| 级联卡片头部 | `S7 · AMP` 10px 主色粗体 | `S7` 用 Muted 色等宽数字 + 类别简称 Muted，12px | 卡片头安静，视线落到器件名 |
| 卡片遥测 | 10px，正增益标蓝 | 12px，数值用 Primary 右对齐，标签用 Muted | 三行数字严格对齐 |
| P1dB 裕量条 | 每张卡都有一根绿条 | **只在裕量 <3 dB 时显示**（警告或危险色） | 19 根绿条消失，有风险的级自然突出 |
| 选中态 | 边框 1→2 并调 Padding | 边框始终 1px，外面叠一个 2px `FocusRing` 覆盖层 | 零布局变化 |
| 悬停 | 无 | 边框变 `AccentBorder`，右上角淡入三个 Ghost 小图标：⏻旁路 / ✎编辑 / ×删除 | 一眼看出“这里能操作” |
| 失败级 | 仅靠边框颜色 | 内部左侧 3px `Danger` 竖条（放在内层 Border，不影响布局）+ 图标变危险色 | 扫一眼就能找到失败级 |
| 拖拽插入 | 3px 不对称边框，内容横移 | 在卡片间隙画 2px 主色插入竖线（Adorner） | 拖拽过程不抖动 |
| 画布截断 | 310px 固定高，第三排露半截 | `ChainGridSplitter_DragCompleted` 里把高度吸附到整排卡片高度；溢出时底部淡出并提示“↓ 还有 5 级” | 画布边缘整齐 |
| KPI 带 | 5 张带框小卡 + 彩色胶囊 `✓ +11.40 dB` | 改为**扁平指标带**：列之间用 Divider 分隔；标签 12 Muted + 右侧 ✓/✕ 字形；主值 18B；副行“门限 ≥15.00 · 裕量 +11.40”。失败列只把主值染红，并在列顶加 2px 危险色线 | 去掉 5 框 5 胶囊，信息一样多 |
| 汇总三栏 | 可跳转值和强调值都是蓝字 | 可跳转值用 `AccentText`，悬停加下划线和 `›`，点击在画布中定位并选中该级；强调值用 Primary 粗体；表格行悬停高亮 | 一看就知道哪些能点、点了会去哪 |
| 右侧检查器 | 输入框、“理想”框和纯文本混排 | 做成 **Ghost 输入框**：平时无框、右对齐；悬停出现框线，聚焦时框线变主色 | 检查器变成一张整齐的参数表 |
| 详情表头 | `G ✎ / NF ✎` | 表头去掉 ✎，可编辑单元格悬停时显示边框和 ✎ | 表头干净 |

### 3.2 变频规划与杂散工作台（FreqWorkbenchView）

- **页头去卡片化**：`FreqWorkbenchTopBar`（L56）改为 `PageHeaderBar`。`RX·二次变频`、`终频 400 MHz` 两个胶囊改成纯文本 `RX · 二次变频 → 终频 400 MHz`，门限、阶数和“新增混频级”放在右侧。
- **混频级表格**：
  - 输入频率是推导值，现在显示在一个灰色只读框里，看起来像禁用的输入框。改成纯文本、右对齐、等宽数字。
  - `洁净 ✓` 胶囊改为 `SuccessText` 字形加文字。
  - `⋯` 改为 Ghost 按钮，仅在行悬停时显示；“跟踪”复选框列表头加图标提示。
  - 表格高度自适应行数（最少 2 行），现在空出来的约 50px 让给下方图表。
- **LO 方案选择**：现在是两张边框卡（`● 高本振 13600 MHz` / `● 低本振 6400 MHz`），改成 `SegmentedBtn` 二选一，明确表达“只能选一个”。
- **杂散谱**：
  - X 轴改为取整刻度（0 / 2000 / 4000…），刻度字体换成 Segoe UI。
  - 带外杂散条现在是细小的淡紫矩形，颜色改走 `Chart*` 令牌；最小宽度 ≥ 6px，悬停时放大并显示已有的提示框。
- **m×n 矩阵改为“安静热力图”**：
  - 达标格：不填色，文字用 Muted。
  - 临界格：`WarningSoft` 底，不加框。
  - 超标格：`DangerSoft` 底 + `DangerText` 粗体。
  - 格子之间用 1px Divider 分隔。
  - 预计有 60% 以上的格子会变成中性色，真正的问题格会明显突出。暗色主题收益最大。
- **图例**：底部的 `□超标 □临界…` 改为 12px 色块图例，并放进卡片标题行右侧，不再单独占一行。

### 3.3 验证决策中心（3 个子页）

**共用框架**：把 Tab 卡片（L14）和控制卡片（L37 / L121 / L176）合并成一个 `PageHeaderBar`：
```
全角点验证矩阵 | 架构方案比选 | 指标反解与可行域          数据成熟度 100%（实测/手册 19 · 估算 0 · 占位 0）
━━━━━━━━━━━━
```
子页自己的控件放到内容卡片的标题行里。这样少掉 2 道横框，纵向多出约 50px。

**① 全角点验证矩阵**
- 热力图格子去掉边框，改为“安静热力图”（规则同 3.2）。
- 行头改为**两级结构**：左侧是工况名，纵向合并 3 行；右侧是 `-40 / 25 / 70 °C` 子标签。这样解决了 `强信号双DSA衰减 · -4…` 被截断的问题，中英文都能放下。同时把 `Compliance.cs` L53 固定的 136px 行头改为 `Auto` 并设 MinWidth。
- 悬停格子时，对应的行头和列头同时高亮（十字定位）。“点击格点跳转”这句说明从右上角文字改成光标和 ToolTip。
- 通过率胶囊 `通过率 27% · 通过 7 / 紧 17 / 败 66` 改为一根 **7:17:66 三段比例条** + 数字。
- “各指标最差角点”现在是 5 张红底带框卡，改成扁平列表行：左侧 3px 状态条，指标名和角点用 Muted，数值右对齐；行悬停时显示 Ghost 按钮“定位 ›”。
- 平坦度列表每行末尾加一根迷你对比条（实测 / 门限），10 行都是 `3.50 / ≤3.20` 时比纯文字更直观。

**② 架构方案比选**
- 表格改为**全宽**（现为固定列宽，右侧留出参差空白），数值列右对齐等宽。
- **每列最优值加粗，并加 2px `Success` 下划线**，一眼能看出哪个方案在哪项领先。
- 当前方案用左侧主色指示条 + `当前` 小标签标出，取代现在临时加的 `•` 和 `★`。
- `切换 / 删除` 两个带框按钮改为行悬停时出现的 Ghost 图标。
- 基线差异卡片合并为表格上方的副标题行，或作为“Δ基线”可切换行。
- 表格下方大片空白：放一张**归一化指标对比条形图**（复用 `RfChartCanvas` 的 BarHist 渲染器）。

**③ 指标反解与可行域**
- X 轴刻度取整；右轴橙色刻度改为 `ChartS11` 令牌色，并在轴标题前加图例短线。
- 分段预算的 6 张带框卡改成扁平列表行，有风险的段保留 `WarningSoft` 底和左侧竖条。
- **交互增强（P2）**：“当前 S7”工作点可以拖动，拖动时实时显示右侧允许范围和裕量变化，松开后可选择“应用到器件”。

### 3.4 图表与分析工作台

**共用的图表卡片结构**（Plots / SParam / EVM / Blocker / PN / MC 全部统一）：
```
[分段 Tab]  [小开关：显示数值 · % · 理想点]                         [导出▾ Ghost]
─────────────────────────────────────────────── Divider
标题（canvas 内，13B）                     交互式图例（点击隐藏/显示曲线）
```
- 顶部 Tab 卡片和 KPI 卡片合并（`PlotsView.xaml` L15 + L45）：Tab 放进页头，KPI 用 2.3 的扁平指标带。
- 删掉和 KPI 重复的图下说明行，例如星座图底部的 `256-QAM · EVM 5.15%…` 和 KPI 完全相同。
- **数据标签**：“显示数值”默认关闭；打开后只标极值、越限点和选中级，并做简单的防重叠（纵向错位或隐藏）。阻塞页的标签重叠会明显改善。
- **图例可交互**：阻塞页目前图例折成两行，改为标题行右侧的可点击图例，点击可以显隐曲线。
- **跨视图选中级联动**：在级联页选中 S12 后，阻塞、曲线、框图中 S12 对应的竖带或符号同步高亮。阻塞页 X 轴的器件图标也改为单色，选中级用主色。

| 页面 | 关键改造 |
|---|---|
| **S 参数** | 分段胶囊 Tab 改为 `PageTabBtn`。`Curves & Units` 里 4 个预设胶囊改为一个分段控件或下拉框。S2P 附件列表改为扁平行（两行显示：级名 / 型号，避免 `SUCOFLE…` 截断）；“Load .s2p”只在行悬停时出现，或换成图标按钮。`Behavioral` 徽标改为 Muted 文字。 |
| **EVM** | KPI 去掉红橙绿蓝混用，只有越限项染色。`% / 理想点` 两个胶囊移到卡片标题行右侧，做成小开关组，不再和分段控件挤在一起。右侧误差分解条目加一根小比例条。 |
| **阻塞** | 见上文的数据标签和图例；右侧强干扰源配置去掉卡中卡，改成分组行 + 行内开关。 |
| **RF 工具 · 传输线** | 6 个 KPI 去掉嵌套 `SubtleGlassPanel`，改为 3×2 扁平指标格。Z0 和 θ 不再用蓝、绿色，改为 Primary。截面示意图的介质填充改走令牌色（中性偏冷）。`综合反算 W/L` 的全宽主按钮改为常规宽度、右对齐。 |
| **RF 工具 · 匹配** | 方案列表固定高度导致第 3 项被截一半，改为 `ListBox` 行式选择（选中项用左侧竖条，不加框），最少完整显示 3 项。底部的 `Zin / S11 / VSWR` 读数移到圆图卡片标题行，做成指标带。P2：悬停圆图路径时显示该点阻抗。 |
| **原理框图** | 现在是三重外框：卡片 → 灰色画布 → 白色纸面，外加虚线分组框和逐级数据框。去掉外层卡片边框，让画布铺满视口；数据框去掉边框，只保留对齐的文字；分组框只保留顶部标签和更浅的虚线。交互上补齐滚轮缩放、空格拖动平移，点击符号同步选中对应级。 |

---

## 4. 分阶段落地建议

```mermaid
flowchart LR
  P0["P0 令牌与交互状态<br/>约 2 天 · 全局见效"] --> P1["P1 结构去框<br/>约 4–5 天 · 页面质变"] --> P2["P2 图表与高级交互<br/>约 4 天 · 专业深度"]
```

### P0：令牌收敛与交互状态（收益最大，工作量最小）

| # | 改造包 | 涉及文件 | 改完后肉眼可见的变化 |
|---|---|---|---|
| P0-1 | 新增 5 个对称令牌（Divider / SegmentActiveBg / PressedSurface / FocusRing / NavIndicator）；**修复暗色分段控件反转** | `LightPrecisionPalette.xaml`、`DarkPrecisionPalette.xaml`、`LightGlassTheme.xaml` L78 | 暗色分段控件的选中项明显“浮起” |
| P0-2 | 圆角收敛为 4/6/8，间距和控件高度令牌化 | `LightGlassTheme.xaml` 全部模板 + 各 View 中的字面量 CornerRadius（约 70 处） | 全局圆角统一，卡片更利落 |
| P0-3 | **字号整数化扫描**：11 / 11.5 / 12.5 改为令牌；`Cards.cs` 中的 10.0 改为 12 | 所有 `*.xaml`、`CascadeView.Cards.cs`、`Compliance.cs`、`InverseBudget.cs`、`TradeStudy.cs` | 小字更清楚，ClearType 更锐 |
| P0-4 | 新增 `GhostButton / GhostIconButton`；顶部栏、图表“导出▾”、侧栏折叠按钮改用 Ghost | `LightGlassTheme.xaml`、`MainWindow.xaml` L280–L400、各 View 的导出按钮 | 顶部栏从 7 个框变成 1 个状态胶囊 + 干净的图标 |
| P0-5 | **零宽度跳动**：加粗占宽模板；导航项间距统一；级联卡片选中改为覆盖层；拖拽改为插入竖线 | `LightGlassTheme.xaml`（Segmented / Nav / Pill）、`MainWindow.xaml` 导航、`CascadeView.Cards.cs` L170–L182 / L415–L425 / L805–L840 | 切 Tab、切页、选卡、拖拽时都不抖动 |
| P0-6 | 焦点环 + 按下态写进所有按钮模板；级联卡片加悬停 | `LightGlassTheme.xaml`、`CascadeView.Cards.cs` | Tab 键能看到焦点；点击有按下反馈 |
| P0-7 | **门禁升级**（防止回退）：#1 的 XAML FontSize 要求整数且 ≥12；新增 #9：Theme 目录外禁止字面量 CornerRadius（0 除外）；新增 #10：Controls 目录下 `Color.FromRgb` 数量只能减不能增（基线 192） | `tools/check-ui-literals.ps1` | 以后不会再出现 11px 字号或临时圆角 |

### P1：结构去框（页面观感质变）

| # | 改造包 | 涉及文件 | 可见变化 |
|---|---|---|---|
| P1-1 | 新增 `PageHeaderBar` + `PageTabBtn`，6 个工作台的 Tab 条和控制条去卡片化 | `LightGlassTheme.xaml`、`VerificationCenterView.xaml`、`PlotsView.xaml`、`FreqWorkbenchView.xaml`、`DiagramView.xaml`、`RfToolsView.xaml`、`SParamView.xaml` | 每页少 1–2 道横框，纵向多出 40–60px |
| P1-2 | 统一的 **MetricStrip / MetricTile**（扁平指标带） | 新建 `Controls/MetricStrip`（或主题 Style）；替换 `CascadeView.Summary.cs` 的 KPI 带、`PlotsView.xaml` L45、S 参数 / EVM / 阻塞 / 传输线 KPI | 所有 KPI 长得一样，不再嵌套卡片 |
| P1-3 | **安静热力图** + 两级行头 | `VerificationCenterView.Compliance.cs`、`SpurMatrixControl.cs` / `FreqWorkbenchView.SpurMatrix.cs` | 热力图从满屏色块变成只标出问题格 |
| P1-4 | 级联卡片改版：单色图标、12px 遥测、条件显示裕量条、失败竖条、悬停快捷操作；器件面板单色 | `CascadeView.Cards.cs`、`Controls/RfSymbolIcon` | 主工作台安静、整齐，风险级明显 |
| P1-5 | 列表去嵌套：最差角点、分段预算、S2P 附件、强干扰源、匹配方案改为扁平行 + 状态竖条 + 悬停操作 | `Compliance.cs`、`InverseBudget.cs`、`SParamView.xaml(.cs)`、`PlotsView.Blocker.cs`、`RfToolsView.xaml` / `Matching.cs` | 右侧面板变成一张干净的表 |
| P1-6 | 比选表全宽 + 每列最优值标记 + 悬停操作 + 归一化对比图 | `VerificationCenterView.TradeStudy.cs` | 比选页从“半空表格”变成决策面板 |
| P1-7 | 顶部栏和侧栏细化：Ghost 分组、导航左侧指示条、单位后缀、“器件库”入口去重 | `MainWindow.xaml`、`CascadeView.xaml` L70–L85 | 壳层完成“专业仪器”观感 |

### P2：图表工艺与高级交互

| # | 改造包 | 涉及文件 | 可见变化 |
|---|---|---|---|
| P2-1 | 图表刻度改用 Segoe UI 12px；杂散谱和反解图用取整刻度 | `RfChartCanvas.cs` L77、`SpurRenderer.cs` 的 `xDivs` 段、反解渲染器 | 坐标轴整齐，字体统一 |
| P2-2 | 图表颜色令牌化：192 处 `Color.FromRgb` 改为从 Palette 读取的 `ChartPalette`（用 `SetResourceReference` 驱动，避免门禁 #2 禁止的静态 FindResource） | `Controls/RfChartCanvas*.cs`、两份 Palette | 切换明暗主题时图表颜色完全一致 |
| P2-3 | 数据标签防重叠 + 交互式图例 + 跨视图选中级联动 | `RfChartCanvas.LineRenderer.cs`、`Callouts.cs`、`PlotsView*.cs` | 阻塞页不再满屏数字；点选一级，各图同步高亮 |
| P2-4 | 反解图可拖动工作点；圆图悬停显示阻抗；框图滚轮缩放和平移 | `InverseBudget.cs`、`SmithRenderer.cs`、`DiagramView.xaml.cs` | 直接在图上操作，不需要弹窗 |
| P2-5 | 检查器和侧栏改用 Ghost 输入框 | `CascadeView.InspectorVva.cs` / `Summary.cs`、`MainWindow.xaml` | 参数面板没有多余的框 |
| P2-6 | **需要你决定**：明色 `TextMutedColor` 从 `#334155` 改为 `#475569`（白底对比度 7.6:1，仍满足 AAA），并可选把画布调深到 `#EEF2F6` | 两份 Palette | 恢复三级文字层级，卡片不靠框线也能区分 |

> [!IMPORTANT]
> P2-6 会改动之前确认过的“Scheme 1 锐利高对比”文字色（`#334155`），需要你明确同意再做。如果不改，P1 里就只能靠字重和字号来区分 Muted 和 Secondary，层级效果会弱一些。

### 验证建议
- 每个包完成后运行 `tools/check-ui-literals.ps1`（P0-7 升级后是 10 道门禁），并按现有的静默离屏流程重新生成 `docs/screenshots/` 中明暗、中英四组截图，逐页对比改造前后。
- 双语回归重点看这几处：`PageTabBtn` 的英文长标签（Verify & Trade / Component Library）、热力图两级行头、MetricTile 的 `TextTrimming` + ToolTip、Ghost 输入框的单位后缀宽度。
