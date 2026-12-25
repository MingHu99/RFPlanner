# RFPlanner 可复算验证与黄金基准文档

[English](verification.md) | **简体中文** | [射频计算原理](calculation-principles.zh-CN.md)

RFPlanner 的全部射频物理引擎、多格式导出器、存储安全防护与桌面界面布局规则均由自动化回归测试守护（**189 项核心测试 + 146 项 WPF 桌面端测试 + 7 项静态质量门禁**），任何工程师均可在本地一键复算。

---

## 1. 一键复算命令

在 Windows 环境下（需安装 `.NET 10 SDK`）于仓库根目录执行：

```powershell
# 1. 编译 Release 版本（要求 0 警告 / 0 错误）
dotnet build csharp/RFPlanner.sln -c Release

# 2. 运行全部 189 项核心射频物理、存储安全、模糊测试与导出回归测试
dotnet run --project csharp/RFPlanner.Tests/RFPlanner.Tests.csproj -c Release --no-build

# 3. 运行全部 146 项 WPF 桌面端交互、布局、DPI、明暗主题与双语测试
dotnet run --project csharp/RFPlanner.App.Tests/RFPlanner.App.Tests.csproj -c Release --no-build

# 4. 运行全部 7 项界面、WCAG AA 对比度、清晰字体与模块行数静态门禁
powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-ui-literals.ps1
```

---

## 2. 可手算核对的黄金射频物理基准

以下基准用例均可通过手算、MATLAB RF Budget Analyzer 或 ADIsimRF 独立复算，并在 `csharp/RFPlanner.Tests/CorePhysicsTests.cs` 中直接断言核验。

### 基准 1 — 双级 Friis 噪声系数与相干 / RSS IIP3
- **测试条件**（`TestHarness.TwoStageGolden`，$T = 290\ \text{K}$，$B = 1\ \text{MHz}$，$P_{\text{in}} = -60\ \text{dBm}$）：
  - 第 1 级（LNA）：$G_1 = 20.0\ \text{dB}$，$\text{NF}_1 = 3.0\ \text{dB}$，$\text{OIP3}_1 = 25.0\ \text{dBm}$（$\text{IIP3}_1 = 5.0\ \text{dBm}$）
  - 第 2 级（AMP2）：$G_2 = 10.0\ \text{dB}$，$\text{NF}_2 = 10.0\ \text{dB}$，$\text{OIP3}_2 = 30.0\ \text{dBm}$（$\text{IIP3}_2 = 20.0\ \text{dBm}$）
- **解析手算结果**：
  - 总增益 $G_{\text{tot}} = 20 + 10 = \mathbf{30.000\ \text{dB}}$
  - $F_1 = 10^{0.3} \approx 1.995262$，$F_2 = 10$，$G_1 = 100 \implies F_{\text{tot}} = 2.085262 \implies \text{NF}_{\text{tot}} = \mathbf{3.1916\ \text{dB}}$
  - 倒数项 $t_1 = 1/10^{0.5} = 0.316228\ \text{mW}^{-1}$，$t_2 = 100/10^{2.0} = 1.000000\ \text{mW}^{-1}$
  - 相干电压 IIP3：$10\log_{10}\!\left(\frac{1}{t_1 + t_2}\right) = \mathbf{-1.1933\ \text{dBm}}$
  - 非相干 RSS IIP3：$10\log_{10}\!\left(\frac{1}{\sqrt{t_1^2 + t_2^2}}\right) = \mathbf{-0.2070\ \text{dBm}}$
- **对应自动测试**：`golden_friis_and_coherent_iip3_match_matlab_adisimrf`（NF 容差 $\pm 10^{-4}\ \text{dB}$，IIP3 容差 $\pm 10^{-3}\ \text{dBm}$）、`golden_noncoherent_rss_iip3_is_less_conservative_than_coherent`。

### 基准 2 — 等贡献双级 IIP2（相干 vs. 非相干）
- **测试条件**：第 1 级（$G_1 = 10\ \text{dB}, \text{OIP2}_1 = 40\ \text{dBm} \Rightarrow \text{IIP2}_1 = 30\ \text{dBm}$）；第 2 级（$G_2 = 0\ \text{dB}, \text{OIP2}_2 = 40\ \text{dBm}$），两级折算至输入贡献均为 $t_2 = 10^{-3}\ \text{mW}^{-1}$。
- **解析结果**：
  - 相干电压叠加：$\text{IIP2} = 30 - 20\log_{10}(2) = \mathbf{23.9794\ \text{dBm}}$
  - 非相干功率叠加：$\text{IIP2} = 30 - 10\log_{10}(2) = \mathbf{26.9897\ \text{dBm}}$
- **对应自动测试**：`golden_iip2_coherent_vs_noncoherent_equal_contributors`（$\pm 10^{-3}\ \text{dBm}$）。

### 基准 3 — 无源衰减器物理温度噪声系数修正
- **测试条件**：单级 $10.0\ \text{dB}$ 无源衰减器（$L = 10$）。
- **解析结果**：
  - $T = 290\ \text{K}$：$F = 10 \implies \text{NF} = \mathbf{10.0000\ \text{dB}}$
  - $T = 580\ \text{K}$（$2 T_0$）：$F = 1 + 9 \times 2 = 19 \implies \text{NF} = 10\log_{10}(19) = \mathbf{12.7875\ \text{dB}}$
- **对应自动测试**：`golden_passive_loss_scales_with_physical_temperature`（$\pm 10^{-3}\ \text{dB}$）。

### 基准 4 — 混频器 DSB 转 SSB 镜像噪声折算
- **测试条件**：单级混频器由 `SSB` 切换至 `DSB -> SSB`。
- **解析结果**：$\Delta\text{NF} = 10\log_{10}(2) = \mathbf{+3.0103\ \text{dB}}$。
- **对应自动测试**：`golden_mixer_dsb_to_ssb_adds_3db_image_noise`（$\pm 10^{-3}\ \text{dB}$）。

### 基准 5 — 19 级双变频宽带接收机多工况与 Rapp 1 dB 压缩
- **测试条件**：内置模板 `2-18 GHz 双变频宽带接收机`（19 级、4 工况，$10\ \text{GHz} \to 3.6\ \text{GHz} \to 400\ \text{MHz}$）。
- **验证结果**：
  - 标称总增益 = $\mathbf{+26.40\ \text{dB}}$；高增益态 $\mathbf{+10.00\ \text{dB}}$；强信号衰减态 $\mathbf{-34.00\ \text{dB}}$；高温态 $\mathbf{-4.70\ \text{dB}}$。
  - 各级 NF 贡献占比与 IIP3 贡献占比均严格求和等于 $\mathbf{100.000\%}$（$\pm 10^{-4}$）。
  - 在 $P_{\text{in}} = \text{IP1dB}_{\text{tot}}$ 处，输入功率扫描压缩量精确为 $\mathbf{1.00 \pm 0.02\ \text{dB}}$。
- **对应自动测试**：`golden_19_stage_dual_conversion_tracks_two_ifs`、`bottleneck_contributions_sum_to_100_and_pin_sweep_compresses_at_ip1db`。

### 基准 6 — 半中频杂散检出与 S 参数 Redheffer 星乘级联
- **杂散检出**：RF $9.8\text{–}10.8\ \text{GHz}$、LO $11.2\ \text{GHz}$、IF $1.2\ \text{GHz} \pm 250\ \text{MHz}$ 精确捕获 $2 f_{\text{RF}} - 2 f_{\text{LO}}$ 带内半中频杂散，并拒绝物理不可达本振目标（$f_{\text{LO}} < 10\ \text{MHz}$）。
- **Redheffer 星乘**：两级匹配 $3.0\ \text{dB}$ 衰减器级联输出 $S_{21} = \mathbf{-6.000000\ \text{dB}}$（$\pm 10^{-6}\ \text{dB}$）；内置样本 `LNA_2_18GHz_sample.s2p` 在 $10\ \text{GHz}$ 采样 $S_{21} = \mathbf{19.10 \pm 0.05\ \text{dB}}$。
- **对应自动测试**：`spur_detects_2x2_half_if_and_rejects_impossible_lo_targets`、`sparam_touchstone_parser_and_t_matrix_cascade_and_active_state_s2p_delta`。

### 基准 7 — 相位噪声解析积分与倒易混频恶化
- **测试条件**：平坦单边带相噪 $-100\ \text{dBc/Hz}$，积分区间 $[1\ \text{kHz},\, 101\ \text{kHz}]$（$\Delta f = 100\ \text{kHz}$），阻塞信号 $-30\ \text{dBm} @ 100\ \text{kHz}$，$B = 1\ \text{MHz}$，热噪 $\text{MDS} = -110\ \text{dBm}$。
- **解析结果**：
  - 双边带积分相噪：$10\log_{10}(2 \times 10^{-10} \times 10^5) = \mathbf{-46.9897\ \text{dBc}}$
  - RMS 相位抖动：$\sqrt{2 \times 10^{-5}} \times \frac{180}{\pi} = \mathbf{0.2562^\circ}$
  - 倒易混频噪底：$-30 - 100 + 60 = -70\ \text{dBm} \implies$ 灵敏度恶化 $\approx \mathbf{40.00\ \text{dB}}$
  - 双相同本振 RSS 合成增加 $\mathbf{+3.0103\ \text{dB}}$；$2\times$ 倍频增加 $\mathbf{+6.0206\ \text{dB}}$。
- **对应自动测试**：`phase_noise_analytical_integral_multiplier_and_dual_lo`。

---

## 3. 扩展自动化验证覆盖矩阵

| 验证维度 | 覆盖内容 | 规模 / 门禁 | 源码入口 |
|---|---|---|---|
| **核心射频物理与边界回归** | Friis NF、IIP3/IIP2、Rapp 压缩、PIN 限幅器、SFB 开关滤波组、455 kHz / 10 Hz 极窄带、三级变频、扫频 LO WhatIF、$75\ \Omega$ S2P 归一化、Schur 无源性、Rollett $K$ / $\mu_1$ | 含于 189 项核心测试 | `csharp/RFPlanner.Tests/` |
| **Excel 实时公式等价核验** | 独立解析并计算导出 `.xlsx` 中的级联公式，与 `CascadeEngine` 在 RX/TX/旁路/限幅/缺参全场景逐项核对 | `c4_excel_live_formula_evaluator_matches_cascade_engine_across_all_scenarios` | `Cycle4FormulaAndEngineTests.cs` |
| **模糊测试与存储安全** | 200 组随机射频链路物理不变量、XML 特殊字符导出、畸形 `.s2p`、恶意 `.rfplib.zip` 路径穿越与配额测试、50 组随机工程读写回环 | 含于 189 项核心测试 | `Cycle3AdversarialFuzzTests.cs`、`Cycle5CoreAndFuzzTests.cs` |
| **桌面端 WPF 布局与 DPI** | 全 7 个分析模块与 3 类编辑弹窗无头测试、明暗双主题、960–1600 px 响应式防裁切、200 步撤销重做状态机压测 | 146 项桌面测试 | `csharp/RFPlanner.App.Tests/` |
| **双语与数值不变量一致性** | 逗号小数区域（`de-DE`）下射频物理零偏差、`.rfp.json` 中英互转保真、英文模式下界面/图表/CSV/HTML/XLSX/DOCX/SVG/Draw.io 零中文残留 | 核心与桌面端本地化测试 | `LocalizationTests.cs`、`LocalizationDesktopTests.cs` |
| **界面与代码静态门禁** | 禁止硬编码色值、最小字号 $\ge 10$、语义前景色令牌、WCAG AA $\ge 4.5:1$ 对比度、明暗键对称、ClearType 字体保护、单文件 $< 1000$ 行上限 | 7 项静态门禁（0 违规） | `tools/check-ui-literals.ps1` |
