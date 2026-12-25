# RFPlanner Verification & Reproducible Benchmarks

**English** | [简体中文](verification.zh-CN.md) | [Calculation Principles](calculation-principles.md)

Every RF physics engine, exporter, storage guard, and desktop layout rule in RFPlanner is backed by automated, reproducible regression tests (`189` Core tests + `146` Desktop WPF tests + `7` static UI/WCAG/modularity gates).

---

## 1. Quick Reproduction Commands

Run the entire verification suite from the repository root on Windows (`.NET 10 SDK` required):

```powershell
# 1. Build Release solution (must compile with 0 warnings, 0 errors)
dotnet build csharp/RFPlanner.sln -c Release

# 2. Run all 189 Core RF physics, storage, fuzzing & export tests
dotnet run --project csharp/RFPlanner.Tests/RFPlanner.Tests.csproj -c Release --no-build

# 3. Run all 146 Desktop WPF controller, layout, DPI, theme & localization tests
dotnet run --project csharp/RFPlanner.App.Tests/RFPlanner.App.Tests.csproj -c Release --no-build

# 4. Run all 7 static UI, WCAG AA contrast, ClearType & modularity quality gates
powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-ui-literals.ps1
```

---

## 2. Hand-Verifiable Golden RF Physics Benchmarks

All benchmark inputs and expected values below can be independently reproduced by hand, MATLAB RF Budget Analyzer, or ADIsimRF, and are asserted directly in `csharp/RFPlanner.Tests/CorePhysicsTests.cs`.

### Benchmark 1 — Two-Stage Friis NF & Coherent vs. RSS IIP3
- **Setup** (`TestHarness.TwoStageGolden`, $T = 290\ \text{K}$, $B = 1\ \text{MHz}$, $P_{\text{in}} = -60\ \text{dBm}$):
  - Stage 1 (LNA): $G_1 = 20.0\ \text{dB}$, $\text{NF}_1 = 3.0\ \text{dB}$, $\text{OIP3}_1 = 25.0\ \text{dBm}$ ($\text{IIP3}_1 = 5.0\ \text{dBm}$)
  - Stage 2 (AMP2): $G_2 = 10.0\ \text{dB}$, $\text{NF}_2 = 10.0\ \text{dB}$, $\text{OIP3}_2 = 30.0\ \text{dBm}$ ($\text{IIP3}_2 = 20.0\ \text{dBm}$)
- **Analytical Hand-Calc**:
  - $G_{\text{tot}} = 20 + 10 = \mathbf{30.000\ \text{dB}}$
  - $F_1 = 10^{0.3} \approx 1.995262$, $F_2 = 10^{1.0} = 10$, $G_1 = 100 \implies F_{\text{tot}} = 1.995262 + \frac{9}{100} = 2.085262 \implies \text{NF}_{\text{tot}} = \mathbf{3.1916\ \text{dB}}$
  - $t_1 = 1 / 10^{0.5} = 0.316228\ \text{mW}^{-1}$, $t_2 = 100 / 10^{2.0} = 1.000000\ \text{mW}^{-1}$
  - Coherent IIP3: $10\log_{10}\!\left(\frac{1}{t_1 + t_2}\right) = 10\log_{10}(0.759747) = \mathbf{-1.1933\ \text{dBm}}$
  - Non-Coherent RSS IIP3: $10\log_{10}\!\left(\frac{1}{\sqrt{t_1^2 + t_2^2}}\right) = 10\log_{10}(0.953463) = \mathbf{-0.2070\ \text{dBm}}$
- **Automated Tests**: `golden_friis_and_coherent_iip3_match_matlab_adisimrf` ($\pm 10^{-4}\ \text{dB}$ NF, $\pm 10^{-3}\ \text{dBm}$ IIP3), `golden_noncoherent_rss_iip3_is_less_conservative_than_coherent`.

### Benchmark 2 — Equal-Contributor IIP2 (Coherent vs. Non-Coherent)
- **Setup**: Stage 1 ($G_1 = 10\ \text{dB}$, $\text{OIP2}_1 = 40\ \text{dBm} \Rightarrow \text{IIP2}_1 = 30\ \text{dBm}$); Stage 2 ($G_2 = 0\ \text{dB}$, $\text{OIP2}_2 = 40\ \text{dBm} \Rightarrow \text{IIP2}_2 = 40\ \text{dBm}$). Both stages contribute identical $t_2 = 10^{-3}\ \text{mW}^{-1}$.
- **Analytical Result**:
  - Coherent Voltage: $\text{IIP2} = 30 - 20\log_{10}(2) = \mathbf{23.9794\ \text{dBm}}$
  - Non-Coherent Power: $\text{IIP2} = 30 - 10\log_{10}(2) = \mathbf{26.9897\ \text{dBm}}$
- **Automated Test**: `golden_iip2_coherent_vs_noncoherent_equal_contributors` ($\pm 10^{-3}\ \text{dBm}$).

### Benchmark 3 — Physical-Temperature Passive Loss Noise Figure
- **Setup**: Single $10.0\ \text{dB}$ passive attenuator ($L = 10$).
- **Analytical Result**:
  - At $T = 290\ \text{K}$: $F = 1 + 9 \times 1 = 10 \implies \text{NF} = \mathbf{10.0000\ \text{dB}}$
  - At $T = 580\ \text{K}$ ($2 T_0$): $F = 1 + 9 \times 2 = 19 \implies \text{NF} = 10\log_{10}(19) = \mathbf{12.7875\ \text{dB}}$
- **Automated Test**: `golden_passive_loss_scales_with_physical_temperature` ($\pm 10^{-3}\ \text{dB}$).

### Benchmark 4 — Mixer DSB-to-SSB Image Noise Conversion
- **Setup**: Standalone mixer toggled from `SSB` to `DSB -> SSB`.
- **Analytical Result**: $\Delta\text{NF} = 10\log_{10}(2) = \mathbf{+3.0103\ \text{dB}}$.
- **Automated Test**: `golden_mixer_dsb_to_ssb_adds_3db_image_noise` ($\pm 10^{-3}\ \text{dB}$).

### Benchmark 5 — 19-Stage Dual-Conversion Receiver & Rapp 1 dB Compression
- **Setup**: Built-in `2–18 GHz Dual-Conversion Wideband Receiver` (`19` stages, `4` operating states, $10\ \text{GHz} \to 3.6\ \text{GHz} \to 400\ \text{MHz}$).
- **Verified Results**:
  - Nominal Gain = $\mathbf{+26.40\ \text{dB}}$; High-Gain delta = $\mathbf{+10.00\ \text{dB}}$; Strong-Signal delta = $\mathbf{-34.00\ \text{dB}}$; Hot Corner delta = $\mathbf{-4.70\ \text{dB}}$.
  - Stage NF% and IIP3% bottleneck shares each sum to $\mathbf{100.000\%}$ ($\pm 10^{-4}$).
  - At $P_{\text{in}} = \text{IP1dB}_{\text{tot}}$, `SweepInputPower` compresses by $\mathbf{1.00 \pm 0.02\ \text{dB}}$.
- **Automated Tests**: `golden_19_stage_dual_conversion_tracks_two_ifs`, `bottleneck_contributions_sum_to_100_and_pin_sweep_compresses_at_ip1db`.

### Benchmark 6 — Mixer Half-IF Spur & S-Parameter Redheffer Cascade
- **Spur Detection**: RF $9.8\text{–}10.8\ \text{GHz}$, LO $11.2\ \text{GHz}$, IF $1.2\ \text{GHz} \pm 250\ \text{MHz}$ detects the $2 f_{\text{RF}} - 2 f_{\text{LO}}$ half-IF in-band spur; rejects physically impossible LO targets ($f_{\text{LO}} < 10\ \text{MHz}$).
- **Redheffer Star Product**: Cascading two matched $3.0\ \text{dB}$ attenuators yields $S_{21} = \mathbf{-6.000000\ \text{dB}}$ ($\pm 10^{-6}\ \text{dB}$); Touchstone `LNA_2_18GHz_sample.s2p` samples $S_{21}(10\ \text{GHz}) = \mathbf{19.10 \pm 0.05\ \text{dB}}$.
- **Automated Tests**: `spur_detects_2x2_half_if_and_rejects_impossible_lo_targets`, `sparam_touchstone_parser_and_t_matrix_cascade_and_active_state_s2p_delta`.

### Benchmark 7 — Analytical LO Phase Noise Integral & Reciprocal Mixing
- **Setup**: Flat SSB phase noise $-100\ \text{dBc/Hz}$ integrated over $[1\ \text{kHz},\, 101\ \text{kHz}]$ ($\Delta f = 100\ \text{kHz}$), blocker $-30\ \text{dBm}$ at $100\ \text{kHz}$ offset, $B = 1\ \text{MHz}$, thermal $\text{MDS} = -110\ \text{dBm}$.
- **Analytical Result**:
  - DSB Integrated PN: $10\log_{10}(2 \times 10^{-10} \times 10^5) = \mathbf{-46.9897\ \text{dBc}}$
  - RMS Phase Error: $\sqrt{2 \times 10^{-5}} \times \frac{180}{\pi} = \mathbf{0.2562^\circ}$
  - Reciprocal Noise: $-30 - 100 + 60 = -70\ \text{dBm} \implies \text{Desense} \approx \mathbf{40.00\ \text{dB}}$
  - Dual identical LOs add $\mathbf{+3.0103\ \text{dB}}$; $2\times$ frequency multiplier adds $\mathbf{+6.0206\ \text{dB}}$.
- **Automated Test**: `phase_noise_analytical_integral_multiplier_and_dual_lo`.

---

## 3. Extended Verification Coverage Summary

| Verification Suite | Scope | Count / Gate | Entry Point |
|---|---|---|---|
| **Golden RF Physics & Edge Cases** | Friis NF, IIP3/IIP2, Rapp compression, PIN limiters, SFBs, narrowband 455 kHz & 10 Hz spans, 3-conversion chains, swept-LO WhatIF, S2P $75\ \Omega$ renorm, Schur passivity, Rollett $K$ / $\mu_1$ | Included in 189 Core tests | `csharp/RFPlanner.Tests/` |
| **Live Excel Formula Equivalence** | Independently parses and evaluates exported `.xlsx` cascade formulas against `CascadeEngine` across RX, TX, bypass, limiter & incomplete-spec scenarios | `c4_excel_live_formula_evaluator_matches_cascade_engine_across_all_scenarios` | `Cycle4FormulaAndEngineTests.cs` |
| **Fuzz & Storage Security** | 200 random RF chains, XML special-character export fuzzing, malformed Touchstone `.s2p`, adversarial `.rfplib.zip` path-traversal & quota fuzzing, 50-chain project roundtrip fuzz | Included in 189 Core tests | `Cycle3AdversarialFuzzTests.cs`, `Cycle5CoreAndFuzzTests.cs` |
| **Desktop WPF UI, Layout & DPI** | Headless WPF tests for all 7 analysis views, 3 editor dialogs, Light/Dark palettes, 960–1600 px responsive widths, narrow-window right-edge non-clipping, undo/redo 200-step fuzz | 146 Desktop tests | `csharp/RFPlanner.App.Tests/` |
| **Bilingual & Invariant Math Parity** | Verifies identical RF math under comma-decimal thread locales (`de-DE`), `.rfp.json` ZH↔EN roundtrip, and zero CJK leaks in English UI, charts, CSV, HTML, XLSX, DOCX, SVG, Draw.io | Core & Desktop localization suites | `LocalizationTests.cs`, `LocalizationDesktopTests.cs` |
| **Static UI & WCAG AA Gates** | Zero hardcoded hex brushes outside palettes, `FontSize >= 10`, semantic `*TextBrush` foregrounds, WCAG AA $\ge 4.5:1$ contrast, Light/Dark resource key parity, ClearType preservation, `< 1000` lines/file modularity ceiling | 7 automated gates (0 violations) | `tools/check-ui-literals.ps1` |
