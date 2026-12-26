# RFPlanner Calculation Principles & Model Applicability

**English** | [简体中文](calculation-principles.zh-CN.md) | [Verification & Benchmarks](verification.md)

This document specifies the exact RF/microwave equations, conventions, numerical safeguards, and applicability boundaries implemented in `RFPlanner.Core`. All formulas below match the production source code directly and are cross-verified by the automated regression suite in [verification.md](verification.md).

---

## 1. Physical Constants & Conventions

| Quantity | Symbol | Value / Convention | Source |
|---|---|---|---|
| Boltzmann constant | $k_B$ | $1.380649 \times 10^{-23}\ \text{J/K}$ | `CascadeEngine.KBoltzmann` |
| IEEE reference noise temperature | $T_0$ | $290.0\ \text{K}$ | `CascadeEngine.T0Kelvin` |
| Default ambient temperature | $T_{\text{amb}}$ | $298.15\ \text{K}$ ($25.0\,^\circ\text{C}$) | `CascadeEngine.DefaultAmbientTempK` |
| Thermal noise density | $N_0(T)$ | $10\log_{10}(k_B T \cdot 1000)\ \text{dBm/Hz}$ ($-173.98\ \text{dBm/Hz}$ at $290\ \text{K}$) | `CascadeEngine.ThermalNoiseDensityDbmHz` |
| Numeric formatting | — | Always `CultureInfo.InvariantCulture` (`.` decimal separator) regardless of UI language | `AppLanguage` / `CascadeEngine` |

All RF powers use $\text{dBm}$ (linear reference $1\ \text{mW}$), frequencies use $\text{MHz}$ internally (displayed in $\text{Hz}/\text{kHz}/\text{MHz}/\text{GHz}$), and bypassed stages contribute $G = 0\ \text{dB}$, $\text{NF} = 0\ \text{dB}$, and infinite linearity (no distortion or frequency conversion).

---

## 2. Cascade Link Budget (`CascadeEngine.cs`)

### 2.1 Gain & Stage-Specific Constraints
For an active stage $i$ with linear power gain $G_i = 10^{G_{i,\text{dB}}/10}$, cumulative linear gain up to stage $i$ is:

$$G_{\text{cum},i} = \prod_{k=1}^{i} G_k, \qquad G_{\text{prev},i} = \prod_{k=1}^{i-1} G_k \quad (G_{\text{prev},1} = 1)$$

- **Passive stages** (Attenuator, Filter, Switch Filter Bank, Switch, Splitter, Equalizer, Limiter, Cable): net gain is clamped to $G_{i,\text{dB}} \le 0\ \text{dB}$.
- **Directional couplers**: gain is clamped to the coupling/through physical floor (`EffectiveCouplerBaseGainDb`).
- **S2P-backed cascade**: when `FollowS2pInCascade` is enabled and a stage has an attached Touchstone `.s2p`, $|S_{21}(f)|$ replaces nominal gain (with passive Schur enforcement $I - S^H S \succeq 0$ for passive stages) and optional 5-column measured noise figure replaces nominal NF.
- **State gain-delta linearity tracking**: for input-referred nonlinear stages whose gain shifts by $\Delta G$ in an operating state, effective $\text{OIP3}$, $\text{OIP2}$, and $\text{OP1dB}$ (except Limiters) shift by $\Delta G$ so input-referred thresholds remain physically consistent.

### 2.2 Friis Noise Figure & Thermal Noise Consistency
With linear noise factor $F_i = 10^{\text{NF}_i/10}$, the cumulative IEEE noise factor follows Friis' formula:

$$F_{\text{cum}} = F_1 + \sum_{i=2}^{N} \frac{F_i - 1}{G_{\text{prev},i}}, \qquad \text{NF}_{\text{tot}} = 10\log_{10}(F_{\text{cum}})$$

- **Passive lossy networks at physical temperature $T_{\text{phys}}$**: for passive loss $L = 10^{\text{Loss}_{\text{dB}}/10} \ge 1$, the effective IEEE noise factor referenced to $T_0 = 290\ \text{K}$ is:

$$F_{\text{eff}} = 1 + (L - 1)\frac{T_{\text{phys}}}{T_0}, \qquad \text{NF}_{\text{eff}} = 10\log_{10}(F_{\text{eff}})$$

- **Mixer image noise**: when a mixer is configured as `DSB -> SSB`, an image-band penalty of $+10\log_{10}(2) \approx +3.0103\ \text{dB}$ is added on top of the clamped DSB noise figure.
- **System noise temperature, MDS & sensitivity**:

$$T_{\text{sys}} = T_{\text{source}} + (F_{\text{cum}} - 1)\,T_0$$

$$\text{MDS} = 10\log_{10}(k_B T_{\text{sys}} \cdot 1000) + 10\log_{10}(B_{\text{Hz}})\ \text{[dBm]}$$

$$\text{Sensitivity} = \text{MDS} + \text{SNR}_{\text{req}}, \qquad \text{SNR}_{\text{out}} = P_{\text{out}} - (\text{MDS} + G_{\text{tot,dB}})$$

At $T_{\text{source}} = T_0 = 290\ \text{K}$, this reduces identically to $\text{MDS} = k_B T_0 B F_{\text{cum}}$ while remaining thermodynamically consistent at arbitrary hot/cold corners.

### 2.3 Cascade Linearity (IIP3 / OIP3 / IIP2 / SFDR)
For each stage $i$ with defined $\text{OIP3}_i$ ($\text{IIP3}_{i,\text{mW}} = \text{OIP3}_{i,\text{mW}} / G_i$), let $t_{3,i} = G_{\text{prev},i} / \text{IIP3}_{i,\text{mW}}$:

- **Coherent Voltage Addition (Worst-Case, Default)**:

$$\frac{1}{\text{IIP3}_{\text{tot,mW}}} = \sum_{i} t_{3,i}$$

- **Non-Coherent Power RSS (Statistical)**:

$$\frac{1}{\text{IIP3}_{\text{tot,mW}}} = \sqrt{\sum_{i} t_{3,i}^2}$$

Similarly, for second-order intercept with $t_{2,i} = G_{\text{prev},i} / \text{IIP2}_{i,\text{mW}}$:

- **Coherent Voltage**: $\text{IIP2}_{\text{tot,mW}}^{-1} = \left(\sum_i \sqrt{t_{2,i}}\right)^2$
- **Non-Coherent Power**: $\text{IIP2}_{\text{tot,mW}}^{-1} = \sum_i t_{2,i}$

Output-referred intercepts and spurious-free dynamic range follow directly:

$$\text{OIP3}_{\text{tot}} = \text{IIP3}_{\text{tot}} + G_{\text{tot,dB}}, \qquad \text{SFDR}_3 = \frac{2}{3}(\text{IIP3}_{\text{tot}} - \text{MDS}), \qquad \text{SFDR}_2 = \frac{1}{2}(\text{IIP2}_{\text{tot}} - \text{MDS})$$

Active stages with omitted $\text{OIP3}$ or $\text{OP1dB}$ are explicitly flagged as incomplete (`HasIncompleteOip3Data` / `HasIncompleteOp1dbData`) rather than silently treated as infinitely linear.

### 2.4 Cascade P1dB, Rapp Soft Compression & PIN Limiter Clamping
- **IEEE 1 dB Compression Point Cascade**: for each stage, $\text{IP1dB}_i = \text{OP1dB}_i - G_{i,\text{dB}} + 1.0\ \text{dB}$, cascaded by power reciprocals:

$$\frac{1}{\text{IP1dB}_{\text{tot,mW}}} = \sum_{i} \frac{G_{\text{prev},i}}{\text{IP1dB}_{i,\text{mW}}}, \qquad \text{OP1dB}_{\text{tot}} = \text{IP1dB}_{\text{tot}} + G_{\text{tot,dB}} - 1.0\ \text{dB}$$

- **Rapp Soft Compression ($p = 2$ calibrated to exact $1.0\ \text{dB}$ at $\text{IP1dB}$)**: with $P_{\text{ref}} = \text{OP1dB}_i + 1.0 - 10\log_{10}(x_{1\text{dB}})$ where $x_{1\text{dB}} = 0.7647833$ ($\sqrt{10^{0.2} - 1} \approx 0.7647833$), the overflow-safe log-domain output power is:

$$P_{\text{out,dBm}} = P_{\text{lin,dBm}} - 5\log_{10}\!\left(1 + 10^{0.2\,(P_{\text{lin,dBm}} - P_{\text{ref}})}\right)$$

When $P_{\text{lin}} = \text{OP1dB}_i + 1.0\ \text{dB}$, compression is identically $1.000\ \text{dB}$ so $P_{\text{out}} = \text{OP1dB}_i$.
- **PIN Limiters**: when clamping is enabled, a limiter remains linear below its flat-leakage knee ($\text{OP1dB}_i$) and hard-clamps to $P_{\text{out}} = \text{OP1dB}_i$ above the knee; exceeding `MaxPinDbm` raises a hard overload warning regardless of clamping.
- **Stage Backoff & Warning Threshold**: $\text{Backoff}_i = (\text{OP1dB}_i + 1.0) - P_{\text{lin},i}$ (for limiters: $\text{OP1dB}_i - P_{\text{lin},i}$). `NearCompression` triggers at $\le 4.0\ \text{dB}$; `Overloaded` triggers at $\le 0.0\ \text{dB}$ or $P_{\text{in}} > P_{\text{in,max}}$.

### 2.5 Bottleneck Contributions & TX PAE
- **NF contribution share**: $\Delta F_i / (F_{\text{cum}} - 1) \times 100\%$ (sums to $100\%$).
- **IIP3 contribution share**: $t_{3,i}/\sum t_{3,k}$ (coherent) or $t_{3,i}^2/\sum t_{3,k}^2$ (non-coherent), summing to $100\%$.
- **TX PAE**: in Transmit mode, $\text{PAE} = \mathrm{clamp}\!\left(\frac{P_{\text{out,W}} - P_{\text{in,W}}}{P_{\text{DC,W}}} \times 100\%,\, 0,\, 100\%\right)$.

---

## 3. Frequency Planning & Mixer Spur Analysis (`FreqPlanEngine.cs`, `SpurEngine.cs`)

- **Mixing relations**:
  - High-Side Down-Convert: $f_{\text{IF}} = |f_{\text{LO}} - f_{\text{RF}}|$, local image $f_{\text{img}} = f_{\text{LO}} + f_{\text{IF}} = 2f_{\text{LO}} - f_{\text{RF}}$ (sideband-inverted).
  - Low-Side Down-Convert: $f_{\text{IF}} = |f_{\text{RF}} - f_{\text{LO}}|$, local image $f_{\text{img}} = |f_{\text{LO}} - f_{\text{IF}}| = |2f_{\text{LO}} - f_{\text{RF}}|$.
  - Up-Convert: $f_{\text{IF}} = f_{\text{RF}} + f_{\text{LO}}$.
- **Cascaded intermediate images & direct IF feedthrough**: for $N$-stage superheterodyne chains, downstream mixer images and IF passbands are algebraically back-propagated through upstream mixers to determine external RF frequencies that convert into the final IF band, along with cumulative upstream filter rejection.
- **Spur frequency loci**: $f_{\text{spur}}(m, n) = |m f_{\text{RF}} + n f_{\text{LO}}|$ over $|m| \le M_{\max}$, $|n| \le N_{\max}$.
- **Spur levels**:
  - **Datasheet `m×n` Matrix Mode**: starts from user/preset $5\times 5$, $7\times 7$, or $9\times 9$ reference suppression at $(P_{\text{RF,ref}}, P_{\text{LO,ref}})$ and scales higher-order RF intermodulation by $(|m| - 1)(P_{\text{RF}} - P_{\text{RF,ref}})$ plus LO-drive delta adjustments.
  - **Henderson Empirical Fallback**: closed-form estimate parameterized by $\Delta P = P_{\text{RF}} - P_{\text{LO}}$ and mixer conversion gain when no custom table is active.
- **WhatIF Clean-Window Scan**: evaluates candidate IF center frequencies across the user scan span for fixed or swept LO, computing required LO, worst in-band spur level, and contiguous spur-free IF intervals exceeding the target threshold (e.g., $-65\ \text{dBc}$).

---

## 4. 2-Port S-Parameter Cascade & Mismatch (`SParamEngine.cs`)

### 4.1 Exact Redheffer Star Product
Rather than converting to $T$-parameters (which divide by $S_{21}$ and suffer catastrophic loss of precision in deep filter stopbands), RFPlanner cascades two 2-port stages $A$ and $B$ via the **Redheffer star product**:

$$D = 1 - S_{22}^A S_{11}^B$$

$$S_{11} = S_{11}^A + \frac{S_{12}^A S_{11}^B S_{21}^A}{D}, \qquad S_{21} = \frac{S_{21}^B S_{21}^A}{D}, \qquad S_{12} = \frac{S_{12}^A S_{12}^B}{D}, \qquad S_{22} = S_{22}^B + \frac{S_{21}^B S_{22}^A S_{12}^B}{D}$$

- Frequency-converting mixers partition the chain into independent S-parameter frequency segments (`RF Section`, `IF1 Section`, `IF2 Section`, ...).
- Touchstone `.s2p` files (`RI` / `MA` / `DB`, arbitrary reference impedance $Z_0$) are renormalized to the system $Z_0$, interpolated linearly in frequency, and checked for Schur passivity ($I - S^H S \succeq 0$) on passive components.

### 4.2 Stability, Group Delay & Mismatch Uncertainty
- **Edwards-Sinsky Unconditional Stability Factor ($\mu_1$)**:

$$\Delta = S_{11}S_{22} - S_{12}S_{21}, \qquad \mu_1 = \frac{1 - |S_{11}|^2}{|S_{22} - \Delta\,S_{11}^*| + |S_{12}S_{21}|}$$

($\mu_1 > 1$ is both necessary and sufficient for unconditional 2-port stability). Rollett's $K$ is also computed alongside $\mu_1$.
- **Group Delay**: $\tau_g(f) = -\frac{1}{2\pi}\frac{d\angle S_{21}}{df}$, evaluated with a local frequency probe clamped within each Touchstone file's domain and within active Switch Filter Bank channel boundaries to prevent boundary-wrap spikes.
- **Interstage VSWR Mismatch Uncertainty**: since $50\ \Omega$ insertion gain $|S_{21}|^2$ already includes port return loss $(1 - |\Gamma|^2)$, cascade gain uncertainty across adjacent interface $(a, b)$ is bounded by:

$$\Delta G_{\max} = -20\log_{10}(1 - |\Gamma_{\text{out},a}||\Gamma_{\text{in},b}|), \qquad \Delta G_{\min} = -20\log_{10}(1 + |\Gamma_{\text{out},a}||\Gamma_{\text{in},b}|)$$

---

## 5. LO Phase Noise & Reciprocal Mixing (`PhaseNoiseEngine.cs`)

### 5.1 Analytical Piecewise-Log Integration
Given SSB phase noise knots $(f_k, \mathcal{L}(f_k))$ in $\text{dBc/Hz}$ and frequency multiplier $N$ (adding $20\log_{10} N\ \text{dB}$), each segment $[a, b]$ has power-law slope $\alpha = \frac{\mathcal{L}(b) - \mathcal{L}(a)}{10\log_{10}(b/a)}$ and exact SSB integral:

$$I_{a,b} = \begin{cases}
\dfrac{L(b)\,b - L(a)\,a}{\alpha + 1}, & |\alpha + 1| \ge 10^{-5} \\[8pt]
\dfrac{1}{2}\bigl(L(a)\,a + L(b)\,b\bigr)\ln\!\left(\dfrac{b}{a}\right), & |\alpha + 1| < 10^{-5}
\end{cases}$$

For $M$ independent LOs summed in power, total DSB integrated phase noise power is $P_{\text{DSB}} = 2 \sum_{j=1}^{M} I_{\text{SSB},j}$:

$$\text{Int. PN} = 10\log_{10}(P_{\text{DSB}})\ \text{[dBc]}, \qquad \sigma_\phi = \sqrt{P_{\text{DSB}}}\ \text{[rad]}, \qquad \sigma_t = \frac{\sigma_\phi}{2\pi f_{\text{LO}}}\ \text{[s]}$$

$$\text{EVM}_{\text{floor}} = \sqrt{2\!\left(1 - e^{-\sigma_\phi^2/2}\right)} \times 100\%$$

### 5.2 Reciprocal Mixing Desensitization
For an external blocker at offset $f_{\text{off}}$ with power $P_{\text{blk}}$ subject to cumulative upstream filter rejection $R_{\text{cum},j}$ before mixer $j$:

- When $f_{\text{off}} > B/2$, $\mathcal{L}_j(f)$ is analytically integrated across the signal passband $[f_{\text{off}} - B/2,\; f_{\text{off}} + B/2]$ to avoid narrowband spot error on wideband channels:

$$P_{\text{RM,mW}} = \sum_{j=1}^{M} 10^{(P_{\text{blk}} - R_{\text{cum},j})/10} \int_{f_{\text{off}} - B/2}^{f_{\text{off}} + B/2} L_j(f)\,df$$

- Effective noise floor and desensitization:

$$\text{MDS}_{\text{eff}} = 10\log_{10}\!\left(10^{\text{MDS}_{\text{th}}/10} + P_{\text{RM,mW}}\right), \qquad \Delta\text{MDS} = \max(\text{MDS}_{\text{eff}} - \text{MDS}_{\text{th}},\, 0)$$

When $f_{\text{off}} \le B/2$, the blocker falls inside the signal passband and RFPlanner emits an explicit warning noting that the spot approximation is for reference only.

---

## 6. Monte Carlo Tolerance & Sensitivity (`MonteCarloEngine.cs`)

- Runs 100–20,000 deterministic-seed parallel trials perturbing each active stage's Gain, NF, and OIP3 tolerances (Gaussian $3\sigma = \pm\text{tol}$ or Uniform $[-\text{tol}, +\text{tol}]$).
- Reports Nominal, Mean, Standard Deviation $\sigma$, P5/P50/P95, analytical Worst-Case bounds, $C_{pk}$ (guarded for zero-tolerance/non-finite edges), joint & per-spec Yield % (including cascaded OP1dB yield), and one-at-a-time orthogonal stage sensitivity shares normalized to $100\%$.

---

## 7. Modulation-Aware Link EVM & Quasi-Static Constellation (`EvmEngine.cs`, `EvmEngine.Constellation.cs`)

### 7.1 Six-Source RSS Link EVM Budget
RFPlanner synthesizes total RMS EVM across six orthogonal quasi-static RF impairment mechanisms plus an optional input-source floor:

$$\text{EVM}_{\text{total}} = \sqrt{\text{EVM}_{\text{src}}^2 + \text{EVM}_{\text{th}}^2 + \text{EVM}_{\text{NL}}^2 + \text{EVM}_{\text{PN}}^2 + \text{EVM}_{\text{spur}}^2 + \text{EVM}_{\text{ripple}}^2}$$

1. **Thermal Noise & Blocker Desense**: $\text{EVM}_{\text{th}} = 10^{-(\text{SNR}_{\text{out}} - \Delta\text{MDS}_{\text{blk}})/20}$.
2. **Nonlinear Distortion (IM3/NPR + PAPR Clipping + AM-PM)**: combines wideband 3rd-order NPR scaling with a deterministic 64-point Bussgang envelope-power quadrature (whose $99.99\%$ CCDF matches the selected modulation's PAPR) propagated through every active stage's Rapp AM-AM ($p = 2$) / PIN limiter clamping and AM-PM conversion ($\text{°/dB}$), using $\max(\text{EVM}_{\text{IM3}}, \text{EVM}_{\text{clip}})$ to avoid double-counting cubic compression.
3. **Integrated LO Phase Noise**: analytically integrates every active mixer's SSB phase noise over $[f_{\text{PN,low}}, B/2]$ (with modulation-aware lower offset reflecting carrier-tracking / subcarrier spacing).
4. **In-Band Mixer Spurs**: power-sums single-stage and cascaded multi-mixer in-band spurs falling inside the final passband.
5. **Passband Amplitude Ripple & Group Delay**: evaluates RMS $|S_{21}|$ ripple and residual phase deviation from linear-phase regression across the passband, with an optional digital equalizer (EQ) attenuation factor.

### 7.2 Quasi-Static Symbol-Level I/Q Constellation
To visualize impairment geometry alongside scalar EVM, `EvmEngine.SynthesizeConstellation` generates a deterministic stratified square-QAM symbol set ($M \in \{4, 16, 64, 256, 1024, 4096\}$, normalized to $\mathbb{E}[|s|^2] = 1$) applying:
- **Single-Carrier (QPSK / 16-QAM SC)**: per-symbol instantaneous Rapp AM-AM corner compression and amplitude-dependent AM-PM spiral rotation.
- **OFDM (64–4096-QAM)**: Bussgang frequency-domain equivalent nonlinear spread matching Gaussian time-domain envelopes.
- **LO Phase Noise, Spurs, Ripple & AWGN**: tangential phase jitter $e^{j\Delta\phi}$, constant-envelope random-phase spur rings $r_s e^{j\theta}$, passband dispersion, and isotropic complex Gaussian noise.
- **Demodulator Complex Gain Normalization**: removes common AGC/carrier rotation via $\hat{g} = \frac{\sum s_k^* y_k}{\sum |s_k|^2}$ and closes the finite-sample RMS EVM to `LinkEvmResult.TotalEvmPct`, reporting estimated MER (dB) and hard-decision SER.

---

## 8. Model Applicability & Known Limitations

RFPlanner is engineered for **system-level RF architecture design, frequency planning, link budgeting, and rapid design-review documentation**. Engineers should keep the following scope boundaries in mind:

| Area | What RFPlanner Models | When to Use Full Circuit / EM Simulators (ADS, AWR, HFSS) |
|---|---|---|
| **Cascade Budget vs. S-Parameters** | Cascade Gain/NF/IP3 use matched $50\ \Omega$ scalar parameters (plus optional `.s2p` $|S_{21}|$ and 5-column NF); vector ripple & VSWR mismatch are analyzed separately in the S-Parameter module. | Exact load-pull / source-pull noise-circle interaction ($F_{\min}, \Gamma_{\text{opt}}, R_n$) under severe mismatch. |
| **Nonlinear Compression** | Single-tone Rapp AM-AM soft compression ($p = 2$) and hard PIN limiter clamping; scalar 2-tone IP3/IP2 cascades. | Multi-tone ACPR with dynamic PA memory effects, Doherty/DPD load modulation, or harmonic balance. |
| **Modulation EVM & Constellation** | System-level quasi-static behavioral EVM budget (6-source RSS, Bussgang PAPR clipping/AM-PM) and deterministic I/Q constellation visualization for architecture trade-offs, PA backoff, and phase-noise bottleneck diagnosis. | Full baseband/RF co-simulation with RRC pulse shaping, digital predistortion (DPD), PA thermal/electrical memory effects, I/Q modulator imbalance, or FEC BER/BLER curves. |
| **Mixers & Spurs** | Datasheet `m×n` tables and Henderson scaling with scalar RF/LO levels; frequency-converting segments split S-parameter cascades. | Port-to-port LO leakage nonlinear re-mixing, time-varying conversion matrices, or exact mixer impedance pull. |
| **Filters & SFBs** | Behavioral analytical slopes + custom stopband markers, or measured `.s2p` linear interpolation (extrapolation triggers explicit warnings). | Cavity/microstrip coupling synthesis, waveguide modes, or out-of-band parasitic re-entrant resonances beyond `.s2p` range. |
| **Reciprocal Mixing** | Analytical integral of LO phase noise across passband with cumulative filter rejection; warns when blocker offset $\le B/2$. | Co-channel / in-band blocker compression, ADC quantization/clock jitter co-simulation, or AGC dynamic attack/release loops. |
| **Built-in Component Catalog** | Typical datasheet reference values for fast trade studies. | Final production sign-off — always substitute official vendor datasheets, corner specs, and measured `.s2p` files. |
