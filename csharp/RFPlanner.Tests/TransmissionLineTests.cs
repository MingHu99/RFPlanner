using RFPlanner.Core.Engines;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class TransmissionLineTests
{
    public static void RunAll()
    {
        RunTest("v110_tline_microstrip_ro4350b_fr4_rt5880_dispersion_and_synthesis", () =>
        {
            // 1. Rogers RO4350B 20 mil (H=0.508mm, er=3.66, T=0.035mm) @ 10 GHz: 50 Ohm microstrip W ≈ 1.08–1.15 mm
            var ro4350 = new TransmissionLineInput
            {
                Kind = TransmissionLineKind.Microstrip,
                Er = 3.66, TanD = 0.0037, HeightMm = 0.508, ThicknessMm = 0.035,
                WidthMm = 1.11, LengthMm = 10.0, FreqGhz = 10.0
            };
            var rRo = TransmissionLineEngine.Analyze(ro4350);
            Assert(rRo.IsValid, $"RO4350B analysis failed: {rRo.ErrorMessage}");
            Assert(rRo.Z0Ohm is >= 48.0 and <= 52.0, $"RO4350B 20mil W=1.11mm expected ~50 Ohm, got {rRo.Z0Ohm:F2} Ohm");
            Assert(rRo.ErEff > rRo.ErEffStatic && rRo.ErEff < ro4350.Er,
                $"Kirschning-Jansen dispersion must satisfy ε_eff(0) < ε_eff(f) < ε_r: got {rRo.ErEffStatic:F3}, {rRo.ErEff:F3}, {ro4350.Er}");
            Assert(rRo.ConductorLossDbPerCm > 0 && rRo.DielectricLossDbPerCm > 0,
                $"Loss components must be positive: αc={rRo.ConductorLossDbPerCm:F4}, αd={rRo.DielectricLossDbPerCm:F4}");
            AssertNear(rRo.TotalLossDb, rRo.TotalLossDbPerCm * 1.0, 1e-6, "10mm length loss must equal 1 cm attenuation");

            // 2. FR-4 1.6 mm (er=4.4, T=0.035mm) @ 1 GHz: 50 Ohm microstrip W ≈ 3.0 mm
            var fr4 = new TransmissionLineInput
            {
                Kind = TransmissionLineKind.Microstrip,
                Er = 4.4, TanD = 0.02, HeightMm = 1.6, ThicknessMm = 0.035,
                WidthMm = 3.0, LengthMm = 25.0, FreqGhz = 1.0
            };
            var synFr4 = TransmissionLineEngine.Synthesize(fr4, targetZOhm: 50.0, targetElecDeg: 90.0);
            Assert(synFr4.Ok, $"FR-4 50 Ohm synthesis failed: {synFr4.Error}");
            AssertNear(synFr4.Result.Z0Ohm, 50.0, 1e-3, $"Synthesized FR-4 Z0 must be 50.00 Ohm, got {synFr4.Result.Z0Ohm:F4}");
            AssertNear(synFr4.Result.ElectricalLengthDeg, 90.0, 1e-2, $"Synthesized λ/4 electrical length must be 90°, got {synFr4.Result.ElectricalLengthDeg:F3}");
            Assert(synFr4.WidthMm is >= 2.85 and <= 3.15, $"FR-4 1.6mm 50 Ohm width should be ~3.0 mm, got {synFr4.WidthMm:F3} mm");

            // 3. Monotonicity: higher frequency increases ε_eff(f) and total loss
            var lowF = ro4350.Clone(); lowF.FreqGhz = 1.0;
            var highF = ro4350.Clone(); highF.FreqGhz = 20.0;
            var rLow = TransmissionLineEngine.Analyze(lowF);
            var rHigh = TransmissionLineEngine.Analyze(highF);
            Assert(rHigh.ErEff > rLow.ErEff, "Dispersion must increase ε_eff with frequency");
            Assert(rHigh.TotalLossDbPerCm > rLow.TotalLossDbPerCm, "Attenuation must increase with frequency");
        });

        RunTest("v110_tline_coupled_cpwg_and_stripline_exact_physics_and_synthesis", () =>
        {
            // 1. Coupled Differential Microstrip (100 Ohm differential on RO4350B 20mil, S=0.25mm)
            var diffInp = new TransmissionLineInput
            {
                Kind = TransmissionLineKind.CoupledMicrostrip,
                Er = 3.66, TanD = 0.0037, HeightMm = 0.508, ThicknessMm = 0.035,
                WidthMm = 0.8, GapMm = 0.25, LengthMm = 10.0, FreqGhz = 10.0
            };
            var synDiff = TransmissionLineEngine.Synthesize(diffInp, targetZOhm: 100.0);
            Assert(synDiff.Ok, $"Coupled microstrip 100 Ohm synthesis failed: {synDiff.Error}");
            AssertNear(synDiff.Result.ZDiffOhm!.Value, 100.0, 1e-3, $"Synthesized Zdiff must be 100.0 Ohm, got {synDiff.Result.ZDiffOhm:F4}");
            Assert(synDiff.Result.Z0EvenOhm > synDiff.Result.Z0OddOhm, "Even-mode Z0e must exceed odd-mode Z0o");
            Assert(synDiff.Result.CouplingFactor is > 0.0 and < 1.0, $"Coupling k must be in (0,1), got {synDiff.Result.CouplingFactor}");

            // Large-spacing limit: coupled microstrip Z0e and Z0o converge to single-ended microstrip Z0
            var farCouple = diffInp.Clone(); farCouple.GapMm = 25.0; farCouple.FreqGhz = 0.01;
            var singleRef = farCouple.Clone(); singleRef.Kind = TransmissionLineKind.Microstrip;
            var rFar = TransmissionLineEngine.Analyze(farCouple);
            var rSingle = TransmissionLineEngine.Analyze(singleRef);
            Assert(Math.Abs(rFar.Z0EvenOhm!.Value - rSingle.Z0Ohm) < 0.8 && Math.Abs(rFar.Z0OddOhm!.Value - rSingle.Z0Ohm) < 0.8,
                $"Large-gap coupled modes must converge to single Z0={rSingle.Z0Ohm:F2}: Z0e={rFar.Z0EvenOhm:F2}, Z0o={rFar.Z0OddOhm:F2}");

            // 2. Grounded CPW (CBCPW) conformal mapping + synthesis
            var cpwgInp = new TransmissionLineInput
            {
                Kind = TransmissionLineKind.CoplanarWaveguideGrounded,
                Er = 3.66, TanD = 0.0037, HeightMm = 0.508, ThicknessMm = 0.035,
                WidthMm = 0.8, GapMm = 0.25, LengthMm = 10.0, FreqGhz = 10.0
            };
            var synCpwg = TransmissionLineEngine.Synthesize(cpwgInp, targetZOhm: 50.0);
            Assert(synCpwg.Ok, $"CPWG 50 Ohm synthesis failed: {synCpwg.Error}");
            AssertNear(synCpwg.Result.Z0Ohm, 50.0, 1e-3, $"CPWG synthesized Z0 must be 50.0 Ohm, got {synCpwg.Result.Z0Ohm:F4}");
            Assert(synCpwg.Result.ErEff > 1.0 && synCpwg.Result.ErEff < cpwgInp.Er, "CPWG ε_eff must lie strictly in (1, εr)");
            // Exact elliptic identity: K(1/sqrt(2)) / K'(1/sqrt(2)) == 1.0, and K(k)/K'(k) increases monotonically with k
            AssertNear(TransmissionLineEngine.EllipticRatioKOverKp(Math.Sqrt(0.5)), 1.0, 1e-12, "AGM elliptic ratio at k=1/√2 must equal 1");
            Assert(TransmissionLineEngine.EllipticRatioKOverKp(0.9) > 1.2 && TransmissionLineEngine.EllipticRatioKOverKp(0.1) < 0.7,
                "K(k)/K'(k) must increase monotonically with k");

            // 3. Symmetric Stripline (exact Cohn benchmark: T=0, B=1.0, W=0.5, er=4.0 => Z0 = 100.07/2 = 50.04 Ohm)
            var stripBench = new TransmissionLineInput
            {
                Kind = TransmissionLineKind.Stripline,
                Er = 4.0, TanD = 0.002, HeightMm = 1.0, ThicknessMm = 0.0,
                WidthMm = 0.5, LengthMm = 10.0, FreqGhz = 5.0
            };
            var rStrip = TransmissionLineEngine.Analyze(stripBench);
            Assert(rStrip.IsValid, $"Stripline analysis failed: {rStrip.ErrorMessage}");
            AssertNear(rStrip.Z0Ohm, 50.04, 0.25, $"Zero-t Stripline W/B=0.5 er=4 benchmark expected 50.04 Ohm, got {rStrip.Z0Ohm:F3}");
            AssertNear(rStrip.ErEff, 4.0, 1e-9, "Stripline homogeneous TEM ε_eff must equal εr");

            // Invalid stripline (T >= 0.8*B) cleanly rejected
            var badStrip = stripBench.Clone(); badStrip.ThicknessMm = 0.85;
            Assert(!TransmissionLineEngine.Analyze(badStrip).IsValid, "Stripline with T >= 0.8*B must be invalid");

            // 4. Regression: Stripline Wheeler conductor loss with T > 0 matches Cohn/Pozar (~0.042 dB/cm, no +19..50% double-recession)
            var stripLoss = new TransmissionLineInput
            {
                Kind = TransmissionLineKind.Stripline,
                Er = 4.0, TanD = 0.0, HeightMm = 1.0, ThicknessMm = 0.035,
                WidthMm = 0.5, LengthMm = 10.0, FreqGhz = 10.0, RoughnessUm = 0.0, ConductivitySm = 5.8e7
            };
            var rStripLoss = TransmissionLineEngine.Analyze(stripLoss);
            Assert(rStripLoss.IsValid && rStripLoss.ConductorLossDbPerCm is >= 0.038 and <= 0.046,
                $"Stripline conductor loss (B=1,W=0.5,T=0.035,10GHz) expected ~0.042 dB/cm, got {rStripLoss.ConductorLossDbPerCm:F5}");

            // 5. Regression: CPWG wide W/H > 18 asymptotic complementary modulus prevents k1 saturation & enables low-Z synthesis
            var wideCpwg = new TransmissionLineInput
            {
                Kind = TransmissionLineKind.CoplanarWaveguideGrounded,
                Er = 3.66, TanD = 0.0037, HeightMm = 0.254, ThicknessMm = 0.035,
                WidthMm = 0.254 * 40.0, GapMm = 0.25, LengthMm = 10.0, FreqGhz = 5.0
            };
            var rWideCpwg = TransmissionLineEngine.Analyze(wideCpwg);
            Assert(rWideCpwg.IsValid && rWideCpwg.Z0Ohm is >= 4.0 and <= 5.5,
                $"CPWG W/H=40 must not saturate at ~9.4 Ohm; expected ~4.6 Ohm, got {rWideCpwg.Z0Ohm:F2} Ohm");
            var synLowZ = TransmissionLineEngine.Synthesize(wideCpwg, targetZOhm: 8.0);
            Assert(synLowZ.Ok && Math.Abs(synLowZ.Result.Z0Ohm - 8.0) < 0.05,
                $"CPWG 8 Ohm synthesis must succeed after asymptotic fix, got Ok={synLowZ.Ok}, Z0={synLowZ.Result.Z0Ohm:F2}");

            // 6. Regression: Coupled microstrip extreme small g/u keeps physical ordering Z0o <= Z0e and emits domain notice
            var tinyCpl = new TransmissionLineInput
            {
                Kind = TransmissionLineKind.CoupledMicrostrip,
                Er = 3.66, TanD = 0.0037, HeightMm = 20.0, ThicknessMm = 0.035,
                WidthMm = 0.1, GapMm = 0.04, LengthMm = 10.0, FreqGhz = 1.0
            };
            var rTiny = TransmissionLineEngine.Analyze(tinyCpl);
            Assert(rTiny.IsValid && rTiny.Z0OddOhm <= rTiny.Z0EvenOhm + 1e-9 && rTiny.CouplingFactor >= 0.0,
                $"Extreme coupled microstrip must maintain Z0o <= Z0e and k >= 0 (Z0e={rTiny.Z0EvenOhm}, Z0o={rTiny.Z0OddOhm}, k={rTiny.CouplingFactor})");
            Assert(!string.IsNullOrEmpty(rTiny.WarningMessage), "Extreme coupled microstrip outside fit range must emit domain warning");

            // 7. Regression: Low-frequency electrical length synthesis exceeding 100,000 mm gives clear length-limit error
            var lowFreq = new TransmissionLineInput { Kind = TransmissionLineKind.Microstrip, Er = 3.66, TanD = 0.0037, HeightMm = 0.508, ThicknessMm = 0.035, WidthMm = 1.11, LengthMm = 10.0, FreqGhz = 0.0005 };
            var synLong = TransmissionLineEngine.Synthesize(lowFreq, targetZOhm: 50.0, targetElecDeg: 180.0);
            Assert(!synLong.Ok && (synLong.Error?.Contains("100,000", StringComparison.Ordinal) ?? false),
                $"Excessive synthesized length should report 100,000 mm limit, got '{synLong.Error}'");
        });
    }
}
