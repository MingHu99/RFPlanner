# RFPlanner Quickstart & Standard Examples

**English** | [简体中文](quickstart.zh-CN.md) | [Calculation Principles](calculation-principles.md) | [Verification](verification.md)

Get started with RFPlanner in 5 minutes using the three curated RF engineering projects in [`examples/`](../examples/).

---

## 1. First Launch (30 Seconds)

1. Launch `RFPlanner.exe` (installed edition, portable folder, or `launch-rfplanner.bat` after building from source).
2. **Language**: RFPlanner automatically follows your Windows display language. Switch live anytime via **File → Language** (`Follow System` / `简体中文` / `English`).
3. **Theme**: Toggle **Apple Precision Daylight (Light)** and **Linear Dark Precision (Dark)** via **File → Appearance**.
4. **Open an Example**: Click **File → Open Project...** (`Ctrl+O`) and pick any `.rfp.json` file in `examples/`, or use **File → Built-in Templates** directly.

---

## 2. Standard Engineering Examples (`examples/`)

### Example 1 — Dual-Conversion Wideband Receiver (RX)
- **File**: [`examples/01_rx_dual_conversion_2_18ghz.rfp.json`](../examples/01_rx_dual_conversion_2_18ghz.rfp.json)
- **Architecture**: 19 stages · `2–18 GHz` RF front-end → 1st Mixer (`LO 13.6 GHz`, High-LO) → `3.6 GHz` 1st IF → 2nd Mixer (`LO 4.0 GHz`, High-LO) → `400 MHz` 2nd IF (`200 MHz` BW).

| Operating State | Pin (dBm) | Gain (dB) | NF (dB) | IIP3 (dBm) | OP1dB (dBm) | SFDR3 (dB) | Sens. (dBm) |
|---|---:|---:|---:|---:|---:|---:|---:|
| Nominal (`25°C`) | `-55.0` | `+26.40` | `10.18` | `+2.12` | `+14.90` | `55.3` | `-70.8` |
| Weak Signal / High Gain | `-85.0` | `+36.40` | `9.77` | `-5.69` | `+16.70` | `50.3` | `-71.2` |
| Strong Signal / Dual DSA | `-15.0` | `-7.60` | `28.63` | `+15.78` | `-4.31` | `52.1` | `-52.3` |
| Hot Corner (`+85°C`) | `-55.0` | `+21.70` | `11.60` | `+5.30` | `+13.97` | `56.4` | `-69.3` |

**Try this**:
1. In **Link Budget**, click **Compare** next to the State selector to inspect all 4 states side by side, and check the **Contributors** tab to see why `S7 1st-Stage LNA` dominates NF (`32%`) while `S16 2nd IF Mixer` dominates IMD3 (`42%`).
2. Switch to **Freq Planning**: click `S12` or `S16` in the multi-stage mixer table, toggle **High LO** vs. **Low LO** in the compact switcher bar, and inspect the **Output Spectrum**, **WhatIF** clean IF windows, and editable **`m×n` Matrix** simultaneously.
3. Switch to **S-Parameters**: view the 3 automatically split frequency segments (`RF Section`, `IF1 Section`, `IF2 Section`), and click **Load .s2p** on `S5 Preselector BPF` (`samples/BPF_6_12GHz_sample.s2p`) or `S7 1st-Stage LNA` (`samples/LNA_2_18GHz_sample.s2p`) to overlay measured Touchstone data.

---

### Example 2 — Dual-Upconversion Wideband Transmitter (TX)
- **File**: [`examples/02_tx_dual_conversion_upconverter.rfp.json`](../examples/02_tx_dual_conversion_upconverter.rfp.json)
- **Architecture**: 12 stages · `400 MHz` 2nd IF drive → 1st Up-Mixer (`LO 3.2 GHz`) → `3.6 GHz` 1st IF + DSA → 2nd Up-Mixer (`LO 6.4 GHz`) → 4-Band Switch Filter Bank (`SFB`) → `QPA2966` GaN PA (`10 GHz` RF output, soft compression enabled).

| Operating State | Pin (dBm) | Small-Signal Gain (dB) | Pout (dBm) | OIP3 (dBm) | OP1dB (dBm) | DC Power (W) | TX PAE (%) |
|---|---:|---:|---:|---:|---:|---:|---:|
| Nominal TX | `-14.0` | `+38.90` | `+24.87` | `+39.12` | `+30.41` | `10.90` | `2.8%` |
| Linear Backoff (`-6 dB`) | `-20.0` | `+32.90` | `+12.90` | `+37.91` | `+28.76` | `10.90` | `0.2%` |
| Full Power TX | `-10.0` | `+42.90` | `+32.01` | `+39.41` | `+30.84` | `10.90` | `14.6%` |

**Try this**:
1. Compare **Nominal TX** (`Pout +24.87 dBm`, linear) vs. **Full Power TX** (`Pout +32.01 dBm` compressed vs. `+32.90 dBm` linear, `PAE 14.6%`).
2. Open **Cascade Plots → Pin Sweep** to observe the exact `1 dB` gain compression knee of the GaN PA chain and pin a draggable callout marker on the curve.
3. Click **Export → Word Proposal (.docx)** or **Excel Workbook (.xlsx)** to generate a TX engineering review package with live cascade formulas and aggregated BOM/SWaP-C totals.

---

### Example 3 — Protected PIN Limiter + Ultra-Low-NF LNA Front-End
- **File**: [`examples/03_limiter_lna_front_end.rfp.json`](../examples/03_limiter_lna_front_end.rfp.json)
- **Architecture**: 6 stages at `10 GHz` (`200 MHz` BW) · Input Cable → High-Power PIN Limiter (`VLM-183+`, `OP1dB +14 dBm`, `MaxPin +33 dBm`) → Preselector BPF (`6–12 GHz`) → 1st-Stage LNA (`TGA2525`, `MaxPin +15 dBm`) → Interstage Pad → 2nd-Stage Driver (`HMC462`).

| Operating State | Pin (dBm) | Gain (dB) | NF (dB) | IIP3 (dBm) | Pout (dBm) | Limiter Clamped |
|---|---:|---:|---:|---:|---:|---|
| Nominal (`25°C`) | `-55.0` | `+30.30` | `4.20` | `+2.18` | `-24.70` | No |
| Strong Signal (`+20 dBm Limiting`) | `+20.0` | `+30.30` | `4.20` | `+2.18` | `+22.14` | **Yes (`+14.0 dBm` clamp)** |
| Hot Corner (`+85°C`) | `-55.0` | `+28.10` | `5.07` | `+4.26` | `-26.90` | No |

**Try this**:
1. Switch to **Strong Signal (`+20 dBm Limiting`)**: notice `S2 High-Power PIN Limiter` clamps output at `+14.0 dBm`, keeping `S4 1st-Stage LNA` input at `+12.5 dBm` (safely below its `+15.0 dBm` `MaxPin` damage limit), while Rapp soft compression shapes the saturated downstream output (`+22.14 dBm`).
2. Temporarily bypass `S2` (double-click `S2` or check **Bypass**) to verify how `S4` immediately flags a `MaxPin` overload warning (`+17.3 dBm > +15.0 dBm`) — then press `Ctrl+Z` to undo.
3. Open **Monte Carlo** and click **Run** to evaluate production yield against the front-end Gain/NF/IIP3 goals and see the top tolerance contributors.

---

## 3. Building Your Own RF Chain (5-Step Workflow)

1. **Define System Specs**: Click **File → New Project** (or top-bar **Specs** pill) to set Direction (`RX` / `TX`), operating frequency band, bandwidth, input power, ambient temperature, and target Gain / NF / IIP3 / OP1dB / VSWR / Spur limits.
2. **Plan Frequency Conversion**: In **Freq Planning**, add 1 or more mixers, set High-LO / Low-LO / Up-Convert, inspect WhatIF clean IF windows, and edit `m×n` datasheet spur cells if needed.
3. **Assemble Stages**: In **Link Budget**, click toolbar icons (`AMP`, `Filter`, `SFB`, `Mixer`, `Atten`, ...) or open **Library & Tools** (`Ctrl+L`) to insert reference components, drag cards to reorder, and double-click any stage to fine-tune parameters or attach `.s2p` files.
4. **Verify Across Physics Modules**: Check **Cascade Plots** (Pin / Freq / AGC sweeps), **S-Parameters** (S21/S11/VSWR/$\mu_1$/Smith), **Phase Noise** (RMS jitter & reciprocal mixing), and **Monte Carlo** (yield & sensitivity).
5. **Deliver Engineering Package**: Switch to **Block Diagram** (Brief / Detailed / Custom editor) and use **Export ▾** for Word `.docx`, HTML `.html`, live-formula Excel `.xlsx`, 2x print-white PNG, vector SVG, or Draw.io `.drawio`.
