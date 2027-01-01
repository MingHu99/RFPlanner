# RFPlanner

[English](README.md) | **简体中文**

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Platform: Windows x64](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0284c7.svg)](#安装与运行)
[![.NET 10 WPF](https://img.shields.io/badge/.NET-10.0%20WPF-512bd4.svg)](#从源码构建与测试)
[![Offline First](https://img.shields.io/badge/Runtime-100%25%20%E7%BA%AF%E7%A6%BB%E7%BA%BF-059669.svg)](#安装与运行)

**RFPlanner** 是一款面向射频 / 微波工程师的开源、**纯离线**桌面级射频前期规划工具，一站式集成 **射频链路预算与级联分析**（增益 / 噪声系数 NF / IIP3 / P1dB / SFDR）、**多级变频与混频杂散规划**（WhatIF / `m×n`）、**Touchstone S2P S 参数级联与 Smith 圆图**、**本振相位噪声与倒易混频**、**蒙特卡洛容差分析** 以及 **IEEE 原理框图与 Word / Excel 工程方案导出**（基于 C# / .NET 10 + WPF 原生开发）。

> **English Summary**: Open-source, 100% offline Windows desktop workbench for RF & microwave link budget, cascade analysis, multi-stage frequency & mixer spur planning, S2P Redheffer cascade, LO phase noise, Monte Carlo yield, and IEEE block diagram / Word / Excel deliverables.

> [!NOTE]
> **项目定位与说明（先叠个甲）**：本项目基于 **纯 Vibe Coding + 射频工程实践经验** 打造，初衷非常直接——解决射频电路设计前期方案规划时，需要在链路预算表、频率/杂散工具、S 参数级联、相噪计算和框图/方案文档等多个软件之间反复来回切换的痛点，把前期架构论证浓缩到一个纯离线、轻量的桌面工具中。
> 本工具定位为**射频前期快速估算与方案权衡助手**，并非商业级电路或全波电磁场仿真软件（如 ADS / AWR / HFSS 等），亦不承诺零缺陷。正式硬件设计、器件定型与投板前，请务必以器件厂商最新官方数据手册、专业电路/电磁场仿真以及实验室实测数据为准。

![RFPlanner 链路预算主工作台（简体中文明色主题）](docs/screenshots/zh-cascade-light.png)

---

## 核心功能模块

### 1. 多级变频规划与杂散分析工作台（接收 RX & 发射 TX）
- 垂直多级混频架构表（`Mix 1 → Mix 2 → ... → Mix N`），完整支持 **接收下变频（`RF → IF`）** 与 **发射上变频（`IF → RF`）** 双向规划，自动级联前级输出至后级输入，支持高本振 / 低本振 / 上变频模式、一键高低本振对比切换、连续滚降滤波器镜像抑制与 LO 跟踪。
- 可编辑 `5×5` / `7×7` / `9×9` 器件手册 `m×n` 杂散抑制表与内置模型预设，计入高阶 RF 输入功率标度与本振驱动修正。
- 左侧图表与右侧明细并排联动：支持 **输出频谱**、**`m×n` 杂散轨迹（Spur Chart）**、**WhatIF 洁净中频窗扫描**、**多级频率分布总览** 以及 **多级级联镜像与直通评估**。

![RFPlanner 变频规划与杂散分析工作台（简体中文）](docs/screenshots/zh-freq-workbench-light.png)

### 2. 级联链路预算工作台
- **11 类射频器件模型**：放大器（LNA / 驱动 / PA）、滤波器（`LPF` / `HPF` / `BPF` / `BRF` 及自定义阻带）、开关滤波组（`SFB`）、混频器（`SSB` / `DSB` 镜像噪声）、衰减器（`DSA` / `VVA` / 固定）、斜率均衡器、射频开关、功分器、定向耦合器、PIN 限幅器与同轴电缆。
- **完整级联物理计算**：总增益、Friis 级联噪声系数（含无源器件物理温度修正、IEEE/Bosma 无源 S2P 耗散噪声分离与 5 列实测噪声参数）、IIP3/OIP3 与 IIP2/OIP2（支持相干电压叠加 / 非相干 RSS 切换）、精确二分 Rapp 软压缩级联传播与 P1dB 裕量、MDS、接收灵敏度、输出 SNR、SFDR、发射效率 PAE 及整机直流功耗与 BOM 成本统计。
- 精简 **汇总 | 详情** 双栏工作台（详情表支持自定义列显示勾选与着色状态栏），支持多工况状态（标称态 / 高低温 / 衰减态）同屏对比、单级侧栏快编、直通旁路增量预览（`ΔΣ`）、4 列对齐实时规格核查与全局撤销/重做。

### 3. 级联曲线、调制 EVM 与星座图、带外强干扰阻塞、S 参数与本振相噪
- **调制链路 EVM 恶化与矢量 I/Q 星座图**：覆盖 `QPSK` 至 `4096-QAM` 与自定义波形，按 6 项物理误差源 RSS 合成（热噪声/阻塞压敏、宽带 IM3/NPR + 64 点 Bussgang PAPR 削波与 AM-PM、本振积分相噪、单级与多级级联带内杂散、带内 S21 幅相纹波及 EQ 开关），内置 **浴盆曲线 / 逐级恶化 / 误差分解 / 1:1 矢量星座图** 四视图（含 MER、经验/解析 SER、单载波压角与 OFDM 等效分布、悬停局部簇 EVM 及 2× 白底 PNG / CSV 导出）。
- **多维扫频与阻塞干扰分析**：逐级累计分布、输入功率压缩扫描（`Pin Sweep`）、宽带频率扫描（支持 TX 扫输出 RF/输入 IF 与滤波组自动切段/锁定工况切换）、离散步进 AGC 扫描（自动标注推荐步进），以及 **带外强干扰 / 阻塞分析（Blocker & Desense）**（逐级残余阻塞电平与预选滚降、小信号 `B1dB` 压敏 NF 恶化、双音 `2f1 − f2` 带内互调与本振倒易混频综合诊断）。
- **S 参数与失配分析**：原生解析 Touchstone `.s2p` 文件（`RI` / `MA` / `DB`、任意参考阻抗 $Z_0$ 归一化、5 列噪声参数），采用精确二端口 **Redheffer 星乘**级联计算 S21/S11/S22、带内平坦度、VSWR、群时延、Edwards-Sinsky $\mu_1$ 与 Rollett $K$ 稳定因子、**Smith 圆图**及级间失配不确定度包络。
- **本振相位噪声与倒易混频**：支持多本振独立配置与 RSS 合成、分段对数积分相噪、RMS 相位误差、时间抖动（`fs`）、EVM 底噪与邻道阻塞引起的倒易混频灵敏度恶化。

![RFPlanner 调制 EVM 与矢量 I/Q 星座图（简体中文）](docs/screenshots/zh-evm-constellation-light.png)

![RFPlanner 带外强干扰与阻塞分析（简体中文）](docs/screenshots/zh-blocker-light.png)

![RFPlanner S 参数与失配分析](docs/screenshots/en-sparam-light.png)

### 4. 蒙特卡洛容差、全角点验证中心、多架构比选与指标可行域
- **多线程蒙特卡洛容差与灵敏度**：多核并行 100–20,000 次高斯 / 均匀分布仿真，覆盖总增益、NF、IIP3/OIP3、输出功率及级联 OP1dB，输出直方图、P5/P50/P95 区间、$C_{pk}$、联合与单项良率及正交器件灵敏度。
- **全频段 × 全温度 × 全工况 自动指标验证矩阵**：支持增益上下限、带内峰峰值平坦度与多频段差异化规格规则，一键生成可点击跳转的红/黄/绿 **指标裕量热力图** 与最差角点定位。
- **器件多维模型、温漂与数据可信度**：支持器件温漂系数（`ΔGain/°C`、`ΔNF/°C`、`ΔOIP3/°C`、`ΔOP1dB/°C`）、手册多频点线性插值表（支持与实测 `.s2p` 逐指标融合）以及 `实测 S2P / 器件手册 / 工程估算 / 占位假设` 成熟度统计。
- **设计基线 Diff、多架构横向比选与 2D 指标反解可行域**：支持一键钉选基线实时显示 `ΔGain / ΔNF / ΔIIP3 / ΔEVM / ΔDC`；同工程管理最多 6 套独立架构方案并加权评分导出；对任意关键级解析反算 **2D 增益-最大允许 NF 可行域** 及链路分段预算超支检查。

![RFPlanner 全角点自动指标验证矩阵与裕量热力图（简体中文）](docs/screenshots/zh-verify-compliance-light.png)

![RFPlanner 单级 2D 参数可行域与分段预算分配（简体中文）](docs/screenshots/zh-verify-inverse-light.png)

### 5. IEEE 原理框图、自由框图编辑器与多格式工程交付
- 实时生成 **简要框图**（按功能分区折叠）、**详细工程原理框图**（标准 IEEE 射频符号与逐级参数卡片），并提供自由 **自定义框图编辑器**（射频/本振/电源/控制符号拖拽、正交连线、自适应分区框与符号镜像）。
- 所有报告共享 `EngineeringReportSnapshot` 单一真相源，支持一键导出：
  - **Word 工程方案报告（`.docx`）** 与单框图 `.docx`
  - **独立 HTML 评审报告（`.html`）**
  - **含实时级联公式的 Excel 多表工作簿（`.xlsx`）**
  - **级联 / 图表 CSV（`.csv`）**、**Word / WPS 剪贴板表格（`CF_HTML` + TSV）**
  - **2x 高清 PNG**、**矢量 SVG（`.svg`）** 与 **Draw.io（`.drawio`）**
- **Print-White 白底印刷保证**：即使在深色模式下工作，导出与复制的图表、框图及报告均自动采用高对比白底工程文档配色。

![RFPlanner 详细工程原理框图](docs/screenshots/en-diagram-light.png)

### 6. 离线 SQLite 器件库与侧栏射频工具（微带线 + L/Pi/T 匹配 + 换算器）
- 侧滑抽屉式离线 SQLite 器件库，支持 `.s2p` / PDF 附件保险库、**抽屉内 S21/S11 矢量迷你曲线预览与工作频点覆盖提示**、自定义频点/增益/NF/OIP3 条件筛选、一键 **匹配当前级** 与底栏一键 **替换 S#**、CSV/JSON 导入及 `.rfplib.zip` 共享包导入导出。
- 独立侧栏 **射频工具** 模块集成三大工作台：
  - **传输线阻抗计算器**：微带线 Microstrip / 带状线 Stripline / 接地共面波导 CPWG 阻抗正算与目标 $Z_0$ 线宽反算、有效介电常数、导体/介质损耗、导波波长与实时截面图。
  - **L / Π / T 集总阻抗匹配综合**：复阻抗 $Z_S \to Z_L$ 全解综合、负载 $Q$ 与有限元件 $Q_L / Q_C$ 损耗评估、宽带 $S_{11}/S_{21}$ 扫频（`-10 dB` 相对带宽）以及 **内置 Smith 圆图等电阻/等电导圆匹配轨迹**（支持导纳网格开关）。
  - **8 项离线射频工程换算器**：功率/电压、VSWR/回波/失配、Friis 噪声/噪温、热噪/MDS、自由空间损耗、衰减网络、波长/趋肤深度、三阶交调/OIP3。

![RFPlanner L/Pi/T 阻抗匹配与 Smith 圆图轨迹（简体中文）](docs/screenshots/zh-matching-light.png)

![RFPlanner 微带线与平面传输线阻抗计算器（简体中文）](docs/screenshots/zh-rftools-tline-light.png)

### 7. 原生中英双语、明暗双主题与安全检查更新
- **简体中文 / English 实时切换**：首次启动默认跟随 Windows 系统语言，也可在 **文件 → 语言 / Language** 菜单随时免重启切换（跟随系统 / 简体中文 / English）。
- **Apple Precision Daylight 明色 + Linear Dark Precision 深色**双主题，所有文本对比度均通过自动化 WCAG AA 静态门禁检查。
- **内置 GitHub Releases 检查更新**：支持启动静默检测与 **文件 → 检查更新…**，具备无 API 限流网页通道自动回退、`SHA256SUMS.txt` 完整性校验与一键启动升级安装。

---

## 安装与运行

RFPlanner 面向 **Windows 10 / Windows 11（64 位）** 发布，官方发行包内置完整独立 .NET 10 桌面运行库，**无需联网、无需预先安装 .NET 环境、无需管理员权限**。

GitHub Releases 将提供两种离线发行包：

| 发行版本 | 适用场景 | 用户数据位置 |
|---|---|---|
| `RFPlanner_Setup_v*_win-x64.exe` | 标准安装（开始菜单、桌面快捷方式、`.rfp` 文件关联及按清单安全卸载） | `%LOCALAPPDATA%\RFPlanner`（升级与卸载默认保留工程） |
| `RFPlanner_Portable_v*_win-x64.zip` | 绿色免安装，U 盘或离线涉密/实验室环境直接运行（含 `portable.mode`） | 解压目录内部（`projects/`、`library/`、`exports/`、`config/`） |

- 离线安装程序默认自动识别 Windows 显示语言，支持界面右上角 **中文 / English** 一键切换，也支持命令行 `--lang zh|en`、`--silent`、`--dir <目录>`。
- 建议使用随包提供的 `SHA256SUMS.txt` 核验文件完整性。

---

## 从源码构建与测试

### 环境要求
- Windows 10 / 11（x64）
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（含 Windows Desktop / WPF 组件）

### 构建与验证命令

```powershell
# 1. 编译 Release 版本
dotnet build csharp/RFPlanner.sln -c Release

# 2. 运行核心射频物理、存储与导出回归测试（230 项）
dotnet run --project csharp/RFPlanner.Tests/RFPlanner.Tests.csproj -c Release --no-build

# 3. 运行 WPF 桌面端交互、布局与双语测试（168 项）
dotnet run --project csharp/RFPlanner.App.Tests/RFPlanner.App.Tests.csproj -c Release --no-build

# 4. 运行 10 项界面、WCAG AA 对比度、模块化与版本一致性静态门禁
powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-ui-literals.ps1

# 5. 启动桌面程序
dotnet run --project csharp/RFPlanner.App/RFPlanner.App.csproj -c Release --no-build
# 或在 Release 编译完成后直接双击根目录 launch-rfplanner.bat
```

### 本地离线打包（安装版 + 便携版）

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/package-release.ps1 -Version 1.3.3
```

打包完成后会在 `dist/` 目录生成 `RFPlanner_Setup_v1.3.3_win-x64.exe`、`RFPlanner_Portable_v1.3.3_win-x64.zip` 与 `SHA256SUMS.txt`。

---

## 仓库目录结构

```text
RFPlanner/
├── .github/workflows/ci.yml     # GitHub Actions Windows CI（编译、双测试套件、7 项门禁与安装程序检查）
├── csharp/
│   ├── RFPlanner.Core/          # 纯 .NET 10 射频物理内核、S2P/SQLite 存储、双语本地化与多格式导出器
│   ├── RFPlanner.App/           # 原生 WPF 桌面应用（明暗双主题令牌、分析视图、矢量图表与对话框）
│   ├── RFPlanner.Tests/         # 核心物理、存储安全、导出一致性与双语回归测试套件
│   └── RFPlanner.App.Tests/     # 桌面端控制器、布局、DPI、明暗主题与双语测试套件
├── examples/                    # 标准工程案例（RX 接收机 / TX 发射机 / 限幅低噪放 .rfp.json）
├── samples/                     # 内置参考 Touchstone .s2p 示例文件
├── docs/
│   ├── quickstart.zh-CN.md             # 5 分钟快速入门与标准案例实战（中 / 英）
│   ├── calculation-principles.zh-CN.md # 射频计算原理与模型适用范围（中 / 英）
│   ├── verification.zh-CN.md           # 可手算复核的黄金基准与测试矩阵（中 / 英）
│   └── screenshots/                    # 可复现生成的新版中英文界面截图
├── tools/
│   ├── check-ui-literals.ps1    # 7 项静态质量门禁（主题字面量、WCAG AA 对比度、清晰字体与模块行数）
│   ├── RFPlannerSetup.cs        # 中英双语离线 Windows 图形安装程序与清单安全卸载程序
│   └── package-release.ps1      # 离线自包含发行包打包脚本（安装版 + 便携版）
├── LICENSE                      # GNU General Public License v3.0 协议全文
└── THIRD_PARTY_NOTICES.md       # 第三方开源组件、图标与内置参考器件声明
```

---

## 技术文档与可复算验证

- **快速入门与标准案例（RX / TX / 限幅低噪放）**：[简体中文](docs/quickstart.zh-CN.md) | [English](docs/quickstart.md)
- **计算原理与适用边界**：[简体中文](docs/calculation-principles.zh-CN.md) | [English](docs/calculation-principles.md)
- **黄金基准与可复算验证**：[简体中文](docs/verification.zh-CN.md) | [English](docs/verification.md)

---

## 工程使用说明与免责声明

- 内置器件库与模板链路中的参数仅作为**典型工程参考值**，用于快速系统方案论证与架构权衡；正式硬件设计与投板前请务必依据厂商官方数据手册、实测 S 参数以及必要的谐波平衡 / 电磁场仿真结果进行复核。
- 文中及内置器件库涉及的第三方厂商名称与器件型号均归各自权利人所有，详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

---

## 开源协议

Copyright © 2026 冥狐.

RFPlanner 基于 **GNU General Public License v3.0**（`GPL-3.0-only`）开源发布，详见 [LICENSE](LICENSE) 与 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
