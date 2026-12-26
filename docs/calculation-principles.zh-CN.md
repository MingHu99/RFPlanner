# RFPlanner 射频计算原理与模型适用范围

[English](calculation-principles.md) | **简体中文** | [可复算验证文档](verification.zh-CN.md)

本文档给出 `RFPlanner.Core` 内部实现的射频/微波计算公式、物理约定、数值保护机制及模型适用边界。文中所有公式均与当前生产源码一一对应，并由 [可复算验证文档](verification.zh-CN.md) 中的自动化回归测试持续验证。

---

## 1. 物理常数与通用约定

| 物理量 | 符号 | 取值 / 约定 | 源码位置 |
|---|---|---|---|
| 玻尔兹曼常数 | $k_B$ | $1.380649 \times 10^{-23}\ \text{J/K}$ | `CascadeEngine.KBoltzmann` |
| IEEE 标准参考噪温 | $T_0$ | $290.0\ \text{K}$ | `CascadeEngine.T0Kelvin` |
| 默认常温工作温度 | $T_{\text{amb}}$ | $298.15\ \text{K}$（$25.0\,^\circ\text{C}$） | `CascadeEngine.DefaultAmbientTempK` |
| 热噪声功率谱密度 | $N_0(T)$ | $10\log_{10}(k_B T \cdot 1000)\ \text{dBm/Hz}$（$290\ \text{K}$ 下为 $-173.98\ \text{dBm/Hz}$） | `CascadeEngine.ThermalNoiseDensityDbmHz` |
| 数值解析与格式 | — | 无论界面语言为何，始终采用 `CultureInfo.InvariantCulture`（小数点 `.`） | `AppLanguage` / `CascadeEngine` |

所有功率以 $\text{dBm}$（$1\ \text{mW}$ 参考）计算，内部频率单位为 $\text{MHz}$（界面支持 $\text{Hz}/\text{kHz}/\text{MHz}/\text{GHz}$ 自适应显示）；旁路（Bypass）级等效为 $G = 0\ \text{dB}$、$\text{NF} = 0\ \text{dB}$、无非线性失真且不改变频点。

---

## 2. 级联链路预算（`CascadeEngine.cs`）

### 2.1 增益与器件物理约束
设第 $i$ 级线性功率增益 $G_i = 10^{G_{i,\text{dB}}/10}$，累计增益为：

$$G_{\text{cum},i} = \prod_{k=1}^{i} G_k, \qquad G_{\text{prev},i} = \prod_{k=1}^{i-1} G_k \quad (G_{\text{prev},1} = 1)$$

- **无源器件**（衰减器、滤波器、开关滤波组、开关、功分器、均衡器、限幅器、电缆）：净增益强制钳位 $G_{i,\text{dB}} \le 0\ \text{dB}$。
- **定向耦合器**：增益受耦合/直通理论插损下限约束（`EffectiveCouplerBaseGainDb`）。
- **S2P 联动级联**：启用 `FollowS2pInCascade` 且挂载 `.s2p` 时，以该频点采样 $|S_{21}(f)|$ 替代标称增益（无源器件同时施加 Schur 无源性约束 $I - S^H S \succeq 0$），若文件含 5 列噪声参数则同步采样实测 NF。
- **工况增益变化与线性度折算**：对于输入参考非线性器件，若工况状态引入增益偏移 $\Delta G$，其有效 $\text{OIP3}$、$\text{OIP2}$ 与非限幅器 $\text{OP1dB}$ 同步平移 $\Delta G$，保持输入参考非线性门限一致。

### 2.2 Friis 级联噪声系数与热噪声一致性
设第 $i$ 级线性噪声因子 $F_i = 10^{\text{NF}_i/10}$，级联噪声因子按 Friis 公式计算：

$$F_{\text{cum}} = F_1 + \sum_{i=2}^{N} \frac{F_i - 1}{G_{\text{prev},i}}, \qquad \text{NF}_{\text{tot}} = 10\log_{10}(F_{\text{cum}})$$

- **无源有损网络的物理温度修正**：损耗 $L = 10^{\text{Loss}_{\text{dB}}/10} \ge 1$ 在物理温度 $T_{\text{phys}}$ 下的等效 IEEE 噪声因子（$T_0 = 290\ \text{K}$ 参考）为：

$$F_{\text{eff}} = 1 + (L - 1)\frac{T_{\text{phys}}}{T_0}, \qquad \text{NF}_{\text{eff}} = 10\log_{10}(F_{\text{eff}})$$

- **混频器镜像噪声**：当混频器设为 `DSB -> SSB` 模式时，在钳位非负后的 DSB 噪声系数基础上叠加 $+10\log_{10}(2) \approx +3.0103\ \text{dB}$ 镜像噪声折算。
- **系统等效噪温、MDS 与接收灵敏度**：

$$T_{\text{sys}} = T_{\text{source}} + (F_{\text{cum}} - 1)\,T_0$$

$$\text{MDS} = 10\log_{10}(k_B T_{\text{sys}} \cdot 1000) + 10\log_{10}(B_{\text{Hz}})\ \text{[dBm]}$$

$$\text{Sensitivity} = \text{MDS} + \text{SNR}_{\text{req}}, \qquad \text{SNR}_{\text{out}} = P_{\text{out}} - (\text{MDS} + G_{\text{tot,dB}})$$

当 $T_{\text{source}} = 290\ \text{K}$ 时严格退化为经典 $\text{MDS} = k_B T_0 B F_{\text{cum}}$，同时在高低温工况下保持热力学自洽。

### 2.3 级联非线性（IIP3 / OIP3 / IIP2 / SFDR）
令各有效非线性级的输入三阶截点贡献项 $t_{3,i} = G_{\text{prev},i} / \text{IIP3}_{i,\text{mW}}$（其中 $\text{IIP3}_{i,\text{mW}} = \text{OIP3}_{i,\text{mW}} / G_i$）：

- **相干电压叠加（最坏情况，默认）**：

$$\frac{1}{\text{IIP3}_{\text{tot,mW}}} = \sum_{i} t_{3,i}$$

- **非相干功率 RSS（统计口径）**：

$$\frac{1}{\text{IIP3}_{\text{tot,mW}}} = \sqrt{\sum_{i} t_{3,i}^2}$$

同理，对于二阶截点贡献项 $t_{2,i} = G_{\text{prev},i} / \text{IIP2}_{i,\text{mW}}$：

- **相干电压叠加**：$\text{IIP2}_{\text{tot,mW}}^{-1} = \left(\sum_i \sqrt{t_{2,i}}\right)^2$
- **非相干功率叠加**：$\text{IIP2}_{\text{tot,mW}}^{-1} = \sum_i t_{2,i}$

输出截点与无杂散动态范围：

$$\text{OIP3}_{\text{tot}} = \text{IIP3}_{\text{tot}} + G_{\text{tot,dB}}, \qquad \text{SFDR}_3 = \frac{2}{3}(\text{IIP3}_{\text{tot}} - \text{MDS}), \qquad \text{SFDR}_2 = \frac{1}{2}(\text{IIP2}_{\text{tot}} - \text{MDS})$$

若有源器件未填 $\text{OIP3}$ 或 $\text{OP1dB}$，引擎会显式标记数据不完整（`HasIncompleteOip3Data` / `HasIncompleteOp1dbData`），不会将其隐式当作理想无限线性。

### 2.4 级联 P1dB、Rapp 软压缩与 PIN 限幅器钳位
- **IEEE 1 dB 压缩点级联**：单级输入压缩点 $\text{IP1dB}_i = \text{OP1dB}_i - G_{i,\text{dB}} + 1.0\ \text{dB}$，按功率倒数级联：

$$\frac{1}{\text{IP1dB}_{\text{tot,mW}}} = \sum_{i} \frac{G_{\text{prev},i}}{\text{IP1dB}_{i,\text{mW}}}, \qquad \text{OP1dB}_{\text{tot}} = \text{IP1dB}_{\text{tot}} + G_{\text{tot,dB}} - 1.0\ \text{dB}$$

- **Rapp 软压缩模型（$p = 2$，在 $\text{IP1dB}$ 处严格压缩 $1.0\ \text{dB}$）**：定义 $P_{\text{ref}} = \text{OP1dB}_i + 1.0 - 10\log_{10}(x_{1\text{dB}})$，其中 $x_{1\text{dB}} = 0.7647833$，采用防溢出的对数域形式：

$$P_{\text{out,dBm}} = P_{\text{lin,dBm}} - 5\log_{10}\!\left(1 + 10^{0.2\,(P_{\text{lin,dBm}} - P_{\text{ref}})}\right)$$

当 $P_{\text{lin}} = \text{OP1dB}_i + 1.0\ \text{dB}$ 时，压缩量精确为 $1.000\ \text{dB}$，$P_{\text{out}} = \text{OP1dB}_i$。
- **PIN 限幅器**：开启限幅钳位时，低于限幅门限（$\text{OP1dB}_i$）保持线性，高于门限则平坦钳位在 $P_{\text{out}} = \text{OP1dB}_i$；若输入超过 `MaxPinDbm` 仍触发过载烧毁告警。
- **P1dB 回退与状态判定**：$\text{Backoff}_i = (\text{OP1dB}_i + 1.0) - P_{\text{lin},i}$（限幅器为 $\text{OP1dB}_i - P_{\text{lin},i}$）。裕量 $\le 4.0\ \text{dB}$ 报临近压缩，$\le 0.0\ \text{dB}$ 或超 `MaxPinDbm` 报过载。

### 2.5 主导贡献占比与发射 PAE
- **NF 贡献占比**：$\Delta F_i / (F_{\text{cum}} - 1) \times 100\%$（全链路之和为 $100\%$）。
- **IIP3 贡献占比**：相干模式按 $t_{3,i}/\sum t_{3,k}$，非相干模式按 $t_{3,i}^2/\sum t_{3,k}^2$（之和为 $100\%$）。
- **发射功率附加效率（PAE）**：发射模式下 $\text{PAE} = \mathrm{clamp}\!\left(\frac{P_{\text{out,W}} - P_{\text{in,W}}}{P_{\text{DC,W}}} \times 100\%,\, 0,\, 100\%\right)$。

---

## 3. 变频规划与混频杂散分析（`FreqPlanEngine.cs`、`SpurEngine.cs`）

- **变频关系**：
  - 高本振下变频：$f_{\text{IF}} = |f_{\text{LO}} - f_{\text{RF}}|$，本级镜像 $f_{\text{img}} = 2f_{\text{LO}} - f_{\text{RF}}$（频谱倒置）。
  - 低本振下变频：$f_{\text{IF}} = |f_{\text{RF}} - f_{\text{LO}}|$，本级镜像 $f_{\text{img}} = |2f_{\text{LO}} - f_{\text{RF}}|$。
  - 上变频：$f_{\text{IF}} = f_{\text{RF}} + f_{\text{LO}}$。
- **多级级联中间镜像与直通**：针对多级超外差链路，将后级混频的镜像频段与中频通带逐级向前反算至射频输入端，并累计前级预选滤波器抑制量。
- **杂散频点轨迹**：$f_{\text{spur}}(m, n) = |m f_{\text{RF}} + n f_{\text{LO}}|$（$|m| \le M_{\max},\; |n| \le N_{\max}$）。
- **杂散电平估算**：
  - **手册 `m×n` 杂散表模式**：基于可编辑 `5×5` / `7×7` / `9×9` 标定表，按 $(|m| - 1)(P_{\text{RF}} - P_{\text{RF,ref}})$ 计入高阶射频输入标度，并结合本振驱动偏差进行修正。
  - **Henderson 经验模型回退**：在未指定自定义矩阵时，依据 $\Delta P = P_{\text{RF}} - P_{\text{LO}}$ 与变频增益给出闭合经验估算。
- **WhatIF 洁净中频窗扫描**：在设定中频扫频区间内逐点反算所需 LO、最差带内杂散电平并提取连续无超标杂散的推荐中频窗口。

---

## 4. 二端口 S 参数级联与失配分析（`SParamEngine.cs`）

### 4.1 精确 Redheffer 星乘级联
为避免传统 $T$ 参数矩阵在滤波器深阻带因 $1/S_{21}$ 除法导致数值溢出或灾难性消去，RFPlanner 采用 **Redheffer 星乘**直接级联相邻二端口网络 $A$ 与 $B$：

$$D = 1 - S_{22}^A S_{11}^B$$

$$S_{11} = S_{11}^A + \frac{S_{12}^A S_{11}^B S_{21}^A}{D}, \qquad S_{21} = \frac{S_{21}^B S_{21}^A}{D}, \qquad S_{12} = \frac{S_{12}^A S_{12}^B}{D}, \qquad S_{22} = S_{22}^B + \frac{S_{21}^B S_{22}^A S_{12}^B}{D}$$

- 激活混频级自动将整条链路切分为独立频域分段（如 `RF 射频段`、`IF1 中频段`、`IF2 中频段`）。
- 原生支持 Touchstone `.s2p`（`RI` / `MA` / `DB` 与任意参考阻抗 $Z_0$ 归一化），无源器件自动校验 Schur 无源性（$I - S^H S \succeq 0$）。

### 4.2 稳定性、群时延与失配不确定度
- **Edwards-Sinsky 无条件稳定因子 $\mu_1$**：

$$\Delta = S_{11}S_{22} - S_{12}S_{21}, \qquad \mu_1 = \frac{1 - |S_{11}|^2}{|S_{22} - \Delta\,S_{11}^*| + |S_{12}S_{21}|}$$

$\mu_1 > 1$ 是二端口无条件稳定的充要条件，同时并行计算 Rollett $K$ 因子。
- **群时延**：$\tau_g(f) = -\frac{1}{2\pi}\frac{d\angle S_{21}}{df}$，局部差分步长被严格限制在 Touchstone 数据域及开关滤波组单通道边界之内，避免通道跳变或边界截断引入虚假尖峰。
- **级间驻波失配不确定度**：$50\ \Omega$ 标称增益 $|S_{21}|^2$ 已含端口回波损耗 $(1 - |\Gamma|^2)$，相邻级间失配波动包络为：

$$\Delta G_{\max} = -20\log_{10}(1 - |\Gamma_{\text{out},a}||\Gamma_{\text{in},b}|), \qquad \Delta G_{\min} = -20\log_{10}(1 + |\Gamma_{\text{out},a}||\Gamma_{\text{in},b}|)$$

---

## 5. 本振相位噪声与倒易混频（`PhaseNoiseEngine.cs`）

### 5.1 分段对数精确解析积分
给定单边带相噪折线节点 $(f_k, \mathcal{L}(f_k))$（$\text{dBc/Hz}$）与倍频系数 $N$（引入 $+20\log_{10} N\ \text{dB}$ 恶化），每个子区间 $[a, b]$ 的幂律斜率为 $\alpha = \frac{\mathcal{L}(b) - \mathcal{L}(a)}{10\log_{10}(b/a)}$，解析积分为：

$$I_{a,b} = \begin{cases}
\dfrac{L(b)\,b - L(a)\,a}{\alpha + 1}, & |\alpha + 1| \ge 10^{-5} \\[8pt]
\dfrac{1}{2}\bigl(L(a)\,a + L(b)\,b\bigr)\ln\!\left(\dfrac{b}{a}\right), & |\alpha + 1| < 10^{-5}
\end{cases}$$

$M$ 路独立本振按功率叠加合成双边带总积分相噪 $P_{\text{DSB}} = 2 \sum_{j=1}^{M} I_{\text{SSB},j}$：

$$\text{积分相噪} = 10\log_{10}(P_{\text{DSB}})\ \text{[dBc]}, \qquad \sigma_\phi = \sqrt{P_{\text{DSB}}}\ \text{[rad]}, \qquad \sigma_t = \frac{\sigma_\phi}{2\pi f_{\text{LO}}}\ \text{[s]}$$

$$\text{EVM}_{\text{底噪}} = \sqrt{2\!\left(1 - e^{-\sigma_\phi^2/2}\right)} \times 100\%$$

### 5.2 倒易混频灵敏度恶化
对频偏 $f_{\text{off}}$、输入功率 $P_{\text{blk}}$ 的带外阻塞信号，计入第 $j$ 级混频前累计滤波抑制 $R_{\text{cum},j}$：

- 当 $f_{\text{off}} > B/2$ 时，将 $\mathcal{L}_j(f)$ 在整个信号通带 $[f_{\text{off}} - B/2,\; f_{\text{off}} + B/2]$ 上精确解析积分（消除宽带信号下仅按单点频偏估算的误差）：

$$P_{\text{RM,mW}} = \sum_{j=1}^{M} 10^{(P_{\text{blk}} - R_{\text{cum},j})/10} \int_{f_{\text{off}} - B/2}^{f_{\text{off}} + B/2} L_j(f)\,df$$

- 合成等效底噪与灵敏度恶化：

$$\text{MDS}_{\text{eff}} = 10\log_{10}\!\left(10^{\text{MDS}_{\text{th}}/10} + P_{\text{RM,mW}}\right), \qquad \Delta\text{MDS} = \max(\text{MDS}_{\text{eff}} - \text{MDS}_{\text{th}},\, 0)$$

若 $f_{\text{off}} \le B/2$，阻塞信号已落入信号通带内，软件会明确提示窄带倒易混频近似仅供参考。

---

## 6. 蒙特卡洛容差与灵敏度分析（`MonteCarloEngine.cs`）

- 支持 100–20,000 次固定随机种子多核并行仿真，对各激活器件的增益、噪声系数与 OIP3 施加高斯（$3\sigma = \pm\text{tol}$）或均匀（$[-\text{tol}, +\text{tol}]$）容差扰动。
- 输出标称值、均值、标准差 $\sigma$、P5/P50/P95、最坏情况边界、过程能力指数 $C_{pk}$（对零容差与非法值做保护）、联合与单项良率（含级联 OP1dB 良率），以及归一化至 $100\%$ 的单因素正交灵敏度贡献。

---

## 7. 调制链路 EVM 恶化与准静态星座图（`EvmEngine.cs`、`EvmEngine.Constellation.cs`）

### 7.1 六项物理误差源 RSS 链路 EVM 预算
RFPlanner 将系统级准静态射频损伤按正交均方根（RSS）合成为总 EVM，并支持输入源本底叠加：

$$\text{EVM}_{\text{total}} = \sqrt{\text{EVM}_{\text{src}}^2 + \text{EVM}_{\text{th}}^2 + \text{EVM}_{\text{NL}}^2 + \text{EVM}_{\text{PN}}^2 + \text{EVM}_{\text{spur}}^2 + \text{EVM}_{\text{ripple}}^2}$$

1. **热噪声与阻塞压敏**：$\text{EVM}_{\text{th}} = 10^{-(\text{SNR}_{\text{out}} - \Delta\text{MDS}_{\text{blk}})/20}$。
2. **非线性失真（IM3/NPR + PAPR 削波 + AM-PM）**：结合宽带三阶互调 NPR 与 64 点确定性 Bussgang 包络功率求积（$99.99\%$ CCDF 匹配目标调制 PAPR），逐级通过 Rapp AM-AM（$p=2$）/ 限幅器硬钳位及 AM-PM（$\text{°/dB}$）转换，并取 $\max(\text{EVM}_{\text{IM3}}, \text{EVM}_{\text{clip}})$ 避免三次非线性重复计入。
3. **本振积分相噪**：对各激活混频级本振相噪在 $[f_{\text{PN,low}}, B/2]$ 区间做解析积分（下限偏移可随调制载波跟踪环/子载波间隔调整）。
4. **带内混频杂散**：按功率汇总单级及多级级联混频落入最终通带内的所有杂散分量。
5. **带内幅相纹波与群时延**：在信号通带内评估 $|S_{21}|$ 幅度 RMS 波动及相位偏离线性拟合的残余 RMS 误差，支持开启/关闭数字均衡器（EQ）残余系数。

### 7.2 准静态符号级 I/Q 矢量星座图
为直观呈现不同瓶颈对应的几何失真形态，`EvmEngine.SynthesizeConstellation` 基于固定随机种子生成归一化方阵 QAM 分层样本（$M \in \{4, 16, 64, 256, 1024, 4096\}$，$\mathbb{E}[|s|^2] = 1$）：
- **单载波（QPSK / 16-QAM SC）**：按符号瞬时幅度施加 Rapp AM-AM 软压角内缩与幅度相关 AM-PM 螺旋扭转。
- **多载波 OFDM（64–4096-QAM）**：按高斯时域包络的频域 Bussgang 等效统计分布合成非线性弥散，保持物理一致性。
- **相噪、杂散、纹波与热噪声**：分别映射为纯切向相位抖动 $e^{j\Delta\phi}$（弧化展宽）、恒包络随机相位圆环 $r_s e^{j\theta}$（杂散环）、带内幅相弥散及各向同性复高斯云团。
- **解调复增益归一化与 EVM 闭环**：按最小二乘 $\hat{g} = \frac{\sum s_k^* y_k}{\sum |s_k|^2}$ 扣除公共 AGC/载波相偏并将有限样本方差对齐至 `LinkEvmResult.TotalEvmPct`，同步给出估算 MER (dB) 与硬判决 SER。

---

## 8. 适用范围与已知局限

RFPlanner 定位为**系统级射频架构规划、频率方案权衡、链路预算评估与工程方案交付工具**，请结合以下边界合理使用：

| 模块 | RFPlanner 适用范围 | 需配合电路级 / 电磁场仿真工具（ADS / AWR / HFSS）的场景 |
|---|---|---|
| **级联预算 vs. S 参数** | 级联预算采用 $50\ \Omega$ 标量参数（可选联动 `.s2p` $|S_{21}|$ 与 5 列 NF）；矢量驻波纹波与失配不确定度在 S 参数模块独立计算。 | 严重失配下的精确源/负载牵引与噪声圆（$F_{\min}, \Gamma_{\text{opt}}, R_n$）交互分析。 |
| **非线性压缩** | 单音 Rapp AM-AM 软压缩（$p=2$）、PIN 限幅器硬钳位与双音标量 IP3/IP2 级联。 | 含功放记忆效应、Doherty/DPD 负载牵引或谐波平衡的大信号非线性电路仿真。 |
| **调制 EVM 与星座图** | 系统级准静态行为模型（6 项误差源 RSS、Bussgang PAPR 削波/AM-PM 与矢量星座可视化），适用于前期架构权衡、PA/LNA 回退与相噪瓶颈诊断。 | 含脉冲成型滤波、数字预失真（DPD）、功放热/电记忆效应、正交调制器 I/Q 不平衡或信道编解码 BER/BLER 的基带-射频协同仿真。 |
| **混频与杂散** | 基于手册 `m×n` 表与 Henderson 标度的系统级杂散规划；混频级按频域分段隔离 S 参数级联。 | 端口间本振泄漏二次非线性混频、时变变频矩阵或混频器端口失配牵引。 |
| **滤波器与 SFB** | 行为级解析滚降 + 自定义阻带节点，或实测 `.s2p` 线性插值（超出 `.s2p` 频段会给出显式外推提示）。 | 腔体/微带耦合综合、波导高次模或超出实测频段的寄生通带预测。 |
| **倒易混频** | 通带积分倒易混频与多级累计滤波抑制；阻塞落入通带内（$\le B/2$）给出提示。 | 同频阻塞饱和压缩、ADC 量化/时钟抖动联合仿真或 AGC 动态环路瞬态响应。 |
| **内置器件库** | 典型工程参考值，用于快速方案论证与教学演示。 | 正式工程投板定型前，请务必替换为厂商官方手册、角点参数与实测 `.s2p` 文件。 |
