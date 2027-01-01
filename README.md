# RFPlanner

**English** | [简体中文](README.zh-CN.md)

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Platform: Windows x64](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0284c7.svg)](#installation)
[![.NET 10 WPF](https://img.shields.io/badge/.NET-10.0%20WPF-512bd4.svg)](#build-and-test-from-source)
[![Offline First](https://img.shields.io/badge/Runtime-100%25%20Offline-059669.svg)](#installation)

**RFPlanner** is an open-source, fully offline desktop workbench for RF & microwave link budget engineering, cascade analysis (Gain / NF / IIP3 / P1dB / SFDR), multi-stage frequency & mixer spur planning, Touchstone S-parameter cascade, LO phase noise, Monte Carlo tolerance simulation, and engineering documentation — built natively with C# / .NET 10 and WPF.

**中文简介**：面向射频/微波工程师的开源纯离线桌面工具，集成**射频链路预算**、**级联分析（增益 / 噪声系数 NF / IIP3 / P1dB / SFDR）**、**多级变频与混频杂散规划（WhatIF / m×n）**、**Touchstone S2P S 参数级联与 Smith 圆图**、**本振相位噪声**、**蒙特卡洛容差**及 **IEEE 原理框图与 Word/Excel 方案导出**。

> [!NOTE]
> **About & Disclaimer**: Built through **pure vibe coding combined with hands-on RF engineering experience**, RFPlanner was created to solve a practical early-stage RF design pain point — having to switch back and forth across multiple spreadsheets and standalone tools during preliminary architecture and frequency planning.
> It is intended as a **fast, offline early-stage planning and trade-study assistant**, not a replacement for commercial circuit/EM simulators (such as ADS, AWR, or HFSS) or bench measurements, and is provided as-is. Always verify final hardware designs against official manufacturer datasheets, full simulation, and measured hardware data.

![RFPlanner Cascade Link Budget Workbench (English Daylight)](docs/screenshots/en-cascade-light.png)

---

## Key Capabilities

### 1. Multi-Stage Frequency Planning & Spur Workbench (RX & TX)
- Vertical multi-stage conversion chain (`Mix 1 → Mix 2 → ... → Mix N`) for both **RX down-conversion** (`RF → IF`) and **TX up-conversion** (`IF → RF`), with automatic upstream-to-downstream frequency propagation, High-LO / Low-LO / Up-Convert modes, one-click High/Low LO comparison, continuous filter roll-off image rejection, and LO tracking.
- Editable `5×5`, `7×7`, and `9×9` datasheet `m×n` mixer spur tables with built-in presets, RF input level scaling, and LO drive correction.
- Side-by-side **Output Spectrum**, **Spur Chart (`m×n` loci)**, **WhatIF Spur-Free IF Window Scan**, **Multi-Stage Frequency Allocation Map**, and **Cascaded Intermediate Image & Direct IF Feedthrough** analysis.

![RFPlanner Frequency Planning & Spur Workbench (Dark Theme)](docs/screenshots/en-freq-workbench-dark.png)

### 2. Cascade Link Budget Workbench
- **11 RF stage types**: Amplifier (LNA / Driver / PA), Filter (`LPF` / `HPF` / `BPF` / `BRF` with custom stopband markers), Switch Filter Bank (`SFB`), Mixer (`SSB` / `DSB` image noise), Attenuator (`DSA` / `VVA` / Fixed), Slope Equalizer, RF Switch, Power Splitter, Directional Coupler, PIN Limiter, and Coaxial Cable.
- **System cascade physics**: Cumulative Gain, Friis Noise Figure (with physical passive temperature scaling, IEEE/Bosma dissipative S2P noise separation, and 5-column noise parameters), IIP3/OIP3 & IIP2/OIP2 (switchable Coherent Voltage vs. Non-Coherent RSS), exact binary-search Rapp soft compression & P1dB backoff tracking, MDS, Receiver Sensitivity, Output SNR, SFDR, TX PAE, and DC power/BOM cost rollups.
- Consolidated **Summary | Details** two-tab workspace with customizable detail column chooser, color-coded status column, multi-operating-state comparison (Nominal / Temp corners / Attenuation states), inline editing, stage bypass preview (`ΔΣ`), aligned 4-column spec compliance popup, and full undo/redo.

### 3. Multi-Dimensional Sweeps, Modulation EVM & Constellation, Blocker & Desense, S-Parameters & LO Phase Noise
- **Modulation-Aware Link EVM & Vector I/Q Constellation**: Evaluates 6 physical error sources via RSS (thermal noise + optional blocker desense, wideband IM3/NPR + 64-point Bussgang PAPR clipping & AM-PM, integrated LO phase noise, single/cascaded in-band spurs, and passband S21 ripple/group delay with EQ toggle) across `QPSK` through `4096-QAM` with 4 views: **Pin Bathtub Curve**, **Per-Stage Progression**, **6-Source Breakdown**, and a **1:1 Vector I/Q Constellation** (MER, analytical/empirical SER, SC corner compression/AM-PM vs. OFDM Bussgang spread, hover cluster EVM, and 2× PNG / CSV export).
- **Sweeps & Out-of-Band Blocker / Desense**: Stage-by-stage cumulative curves, Input Power (`Pin`) compression sweep, Broadband Frequency sweep (with explicit TX output-RF/input-IF and SFB auto/lock toggles), discrete-step AGC sweep (with recommended step callout), and **Out-of-Band Blocker & Desense analysis** (per-stage residual blocker levels, small-signal `B1dB` compression NF degradation, two-tone `2f1 − f2` in-band IM3, and LO reciprocal mixing).
- **S-Parameters**: Native Touchstone `.s2p` parser (`RI` / `MA` / `DB`, arbitrary $Z_0$ renormalization, 5-column noise parameters), exact 2-port **Redheffer star-product** cascade, in-band flatness, VSWR, Group Delay, Edwards-Sinsky $\mu_1$ & Rollett $K$ stability factors, **Smith Chart**, and interstage mismatch uncertainty bounds.
- **LO Phase Noise**: Multi-LO profiles and RSS synthesis, analytical piecewise-log integration, RMS phase error, RMS timing jitter (`fs`), EVM noise floor, and adjacent-channel blocker reciprocal mixing desensitization.

![RFPlanner Modulation EVM & Vector I/Q Constellation](docs/screenshots/en-evm-constellation-light.png)

![RFPlanner Out-of-Band Blocker & Desense Analysis](docs/screenshots/en-blocker-light.png)

![RFPlanner S-Parameter & Mismatch Analysis](docs/screenshots/en-sparam-light.png)

### 4. Multi-Threaded Monte Carlo Tolerance, Multi-Corner Verification & Trade-Study Workbench
- **Monte Carlo Tolerance & Sensitivity**: Parallel 100–20,000 trial Gaussian/Uniform simulation for Gain, NF, IIP3/OIP3, Pout, and cascaded OP1dB, with histograms, P5/P50/P95 intervals, $C_{pk}$, joint & per-metric Yield %, and orthogonal stage sensitivity breakdown.
- **Multi-Corner Automated Compliance Matrix**: Cross-sweeps `Frequency Band × Temperature Corners × Operating States` against gain min/max, peak-to-peak in-band flatness, and subband differentiated spec rules, rendering a clickable green/amber/red **Spec Margin Heatmap** with one-click worst-case corner drilldown.
- **Multi-Dimensional Stage Modeling**: Optional per-stage temperature drift coefficients (`ΔGain/°C`, `ΔNF/°C`, `ΔOIP3/°C`, `ΔOP1dB/°C`), datasheet multi-frequency parametric tables (linear interpolation & per-metric fusion with `.s2p` files), and **Data Provenance** tiers (`Measured S2P` / `Datasheet` / `Estimated` / `Placeholder`) with chain maturity rollups.
- **Baseline Diff, Multi-Architecture Trade Study & 2D Inverse Feasible Region**: Pin a design baseline for live `ΔGain / ΔNF / ΔIIP3 / ΔEVM / ΔDC` readouts; compare up to 6 independent architecture variants side-by-side with weighted scoring; and analytically invert system specs into a **2D Stage Gain vs. Max Allowed NF Feasible Region** chart and segment budget check.

![RFPlanner Multi-Corner Compliance Matrix & Margin Heatmap](docs/screenshots/en-verify-compliance-light.png)

![RFPlanner 2D Inverse Parameter Feasible Region & Segment Budget](docs/screenshots/en-verify-inverse-light.png)

### 5. IEEE Block Diagrams, Freeform Schematic Editor & Engineering Reports
- Real-time **Brief Block Diagram** (grouped by functional section), **Detailed Engineering Block Diagram** (standard IEEE RF symbols with per-stage telemetry), and a freeform **Custom Diagram Editor** (drag-and-drop RF/LO/Power/Control symbols, orthogonal wiring, auto-fit zones, symbol flip).
- Unified `EngineeringReportSnapshot` single source of truth exporting:
  - **Word Engineering Proposal (`.docx`)** & single-diagram `.docx`
  - **Self-contained HTML Review Report (`.html`)**
  - **Multi-sheet Excel Workbook (`.xlsx`) with live cascade formulas**
  - **Cascade / Chart CSV (`.csv`)**, **Word/WPS Clipboard (`CF_HTML` + TSV)**
  - **High-DPI 2x PNG**, **Vector SVG (`.svg`)**, and **Draw.io (`.drawio`)**
- **Print-White Export Guarantee**: Exported charts, diagrams, and documents always use high-contrast white print styling even when working in Dark mode.

![RFPlanner Detailed Engineering Block Diagram](docs/screenshots/en-diagram-light.png)

### 6. Offline SQLite Component Library & Sidebar RF Tools (T-Line + L/Pi/T Matching + Calculators)
- Slide-over offline SQLite component catalog with `.s2p` / PDF attachment vault, **inline S21/S11 vector mini-curve preview** with active operating-frequency coverage check, custom frequency/Gain/NF/OIP3 filtering, one-click **Match Stage** & **Replace Stage**, CSV/JSON import, and `.rfplib.zip` pack export/import.
- Dedicated sidebar **RF Tools** module combining:
  - **Transmission Line Impedance Solver**: Microstrip, Stripline, and Grounded CPWG analysis & synthesis ($\varepsilon_{\text{eff}}$, conductor/dielectric loss, wavelength & cross-section visualizer).
  - **L / Pi / T Lumped Impedance Matching Synthesizer**: Complex-to-complex ($Z_S \to Z_L$) synthesis with loaded $Q$ / finite component $Q_L, Q_C$ loss, broadband $S_{11}/S_{21}$ sweep (`-10 dB` BW), and interactive **Smith Chart constant-R / constant-G trajectory** overlay.
  - **8 Offline RF Calculators**: dBm/V/W, VSWR/RL/Mismatch, Friis NF/Temp, Thermal Noise/MDS, FSPL, Attenuator Pads, Wavelength/Skin Depth, IMD/OIP3.

![RFPlanner L/Pi/T Impedance Matching with Smith Chart Trajectory](docs/screenshots/en-matching-light.png)

### 7. Native Bilingual UI, Dual Themes & Verified Updates
- **English / Simplified Chinese (`简体中文`)**: Automatically follows Windows display language on first launch and switches live without restart via **File → Language** (`Follow System` / `简体中文` / `English`).
- **Dual Precision Themes**: Apple Precision Daylight (**Light**) and Linear Dark Precision (**Dark**), enforced by automated WCAG AA contrast checks.
- **Built-in Release Updater**: Optional GitHub Releases update check (**File → Check for Updates…**) with automatic rate-limit-free fallback, SHA-256 verification against `SHA256SUMS.txt`, and one-click installer launch.

---

## Installation

RFPlanner runs **100% offline** on **Windows 10 / Windows 11 (64-bit)** with a self-contained .NET 10 desktop runtime bundled in release builds — no separate .NET installation or internet connection required.

Two Windows x64 distributions are provided on GitHub Releases:

| Package | Best For | User Data Location |
|---|---|---|
| `RFPlanner_Setup_v*_win-x64.exe` | Standard installation with Start Menu, Desktop shortcut, `.rfp` file association & clean manifest-verified uninstaller | `%LOCALAPPDATA%\RFPlanner` (preserved on upgrade/uninstall) |
| `RFPlanner_Portable_v*_win-x64.zip` | Zero-install USB / air-gapped lab deployment (`portable.mode`) | Inside the extracted folder (`projects/`, `library/`, `exports/`, `config/`) |

- The offline installer auto-detects Windows language and includes a top-right **English / 中文** toggle (and CLI `--lang en|zh`, `--silent`, `--dir <path>`).
- Verify downloads against the accompanying `SHA256SUMS.txt`.

---

## Build and Test from Source

### Prerequisites
- Windows 10/11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (with Windows Desktop / WPF workload)

### Commands

```powershell
# 1. Build Release solution
dotnet build csharp/RFPlanner.sln -c Release

# 2. Run Core RF physics, storage & export tests (230 tests)
dotnet run --project csharp/RFPlanner.Tests/RFPlanner.Tests.csproj -c Release --no-build

# 3. Run Desktop WPF UI, layout & localization tests (168 tests)
dotnet run --project csharp/RFPlanner.App.Tests/RFPlanner.App.Tests.csproj -c Release --no-build

# 4. Run all 10 static UI, WCAG AA contrast, modularity & version-parity gates
powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-ui-literals.ps1

# 5. Launch the desktop app
dotnet run --project csharp/RFPlanner.App/RFPlanner.App.csproj -c Release --no-build
# Or double-click launch-rfplanner.bat after building Release
```

### Offline Packaging (Installer + Portable ZIP)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/package-release.ps1 -Version 1.3.3
```

Outputs `RFPlanner_Setup_v1.3.3_win-x64.exe`, `RFPlanner_Portable_v1.3.3_win-x64.zip`, and `SHA256SUMS.txt` inside `dist/`.

---

## Repository Structure

```text
RFPlanner/
├── .github/workflows/ci.yml     # GitHub Actions Windows CI (build, 2 test suites, 7 gates & setup check)
├── csharp/
│   ├── RFPlanner.Core/          # Pure .NET 10 RF physics engines, S2P/SQLite storage, localization & exporters
│   ├── RFPlanner.App/           # Native WPF desktop app (Light/Dark palettes, views, charts & dialogs)
│   ├── RFPlanner.Tests/         # Core RF physics, storage security, export & bilingual regression suite
│   └── RFPlanner.App.Tests/     # Desktop WPF controller, layout, DPI, theme & localization test suite
├── examples/                    # Curated RX, TX & Limiter+LNA reference projects (.rfp.json)
├── samples/                     # Built-in reference Touchstone .s2p files
├── docs/
│   ├── quickstart.md                   # 5-minute quickstart & standard examples walkthrough (EN / ZH)
│   ├── calculation-principles.md       # RF/microwave math models & applicability limits (EN / ZH)
│   ├── verification.md                 # Hand-verifiable golden benchmarks & test matrix (EN / ZH)
│   └── screenshots/                    # Reproducible English & Chinese UI screenshots
├── tools/
│   ├── check-ui-literals.ps1    # 7 automated UI, WCAG AA contrast, ClearType & file-size gates
│   ├── RFPlannerSetup.cs        # Bilingual offline Windows GUI installer & manifest-safe uninstaller
│   └── package-release.ps1      # Offline self-contained release packager (Setup EXE + Portable ZIP)
├── LICENSE                      # GNU General Public License v3.0
└── THIRD_PARTY_NOTICES.md       # Third-party libraries, icons & reference catalog disclaimers
```

---

## Documentation & Verification

- **Quickstart & Standard Examples (RX / TX / Limiter+LNA)**: [English](docs/quickstart.md) | [简体中文](docs/quickstart.zh-CN.md)
- **Calculation Principles & Model Limits**: [English](docs/calculation-principles.md) | [简体中文](docs/calculation-principles.zh-CN.md)
- **Golden Benchmarks & Reproducible Verification**: [English](docs/verification.md) | [简体中文](docs/verification.zh-CN.md)

---

## Engineering Reference Notice

- Built-in catalog parameters and template chains are provided as **typical engineering reference values** for rapid system trade studies and architecture planning. Always verify final hardware designs against official manufacturer datasheets, measured Touchstone S-parameters, and full harmonic-balance / EM simulation where required.
- All third-party manufacturer names and part numbers belong to their respective owners; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

---

## License

Copyright © 2026 冥狐.

RFPlanner is free software licensed under the **GNU General Public License v3.0** (`GPL-3.0-only`). See [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for details.
