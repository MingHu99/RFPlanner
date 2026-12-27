using System.Numerics;
using RFPlanner.Core.Engines;
using static RFPlanner.Tests.TestHarness;

namespace RFPlanner.Tests;

internal static class ImpedanceMatchTests
{
    public static void RunAll()
    {
        RunTest("match_L_golden_both_orientations", () =>
        {
            double omega = 2 * Math.PI * 1e9;
            foreach (var (rs, rl) in new[] { (50, 200), (200, 50) })
            {
                var solutions = ImpedanceMatchEngine.Synthesize(new(1000, rs, rl, MatchTopology.L));
                Assert(solutions.Count == 2, "Expected both signs");
                foreach (var solution in solutions)
                {
                    Verify(solution);
                    Assert(solution.Steps[0].Element.IsSeries == (rl < rs), "L orientation");
                    AssertNear(solution.LoadedQ, Math.Sqrt(3), 1e-12, "L Q");
                    var series = solution.Steps.Single(s => s.Element.IsSeries).Element;
                    var shunt = solution.Steps.Single(s => !s.Element.IsSeries).Element;
                    double x = 50 * Math.Sqrt(3), b = Math.Sqrt(3) / 200;
                    if (solution.Response == MatchResponse.LowPass)
                    {
                        AssertNear(series.Value, x / omega * 1e9, 1e-10, "Series nH");
                        AssertNear(shunt.Value, b / omega * 1e12, 1e-10, "Shunt pF");
                    }
                    else
                    {
                        Assert(solution.Response == MatchResponse.HighPass, "High pass");
                        AssertNear(series.Value, 1e12 / (omega * x), 1e-10, "Series pF");
                        AssertNear(shunt.Value, 1e9 / (omega * b), 1e-10, "Shunt nH");
                    }
                }
            }
        });

        RunTest("match_complex_Smith_regions_and_tangency", () =>
        {
            var input = new ImpedanceMatchInput(915, new(50, 50), new(30, 40), MatchTopology.L, Z0Ohm: 75);
            var all = ImpedanceMatchEngine.Synthesize(input);
            Assert(all.Count == 4 && all.Count(s => s.Steps[0].Element.IsSeries) == 2, "Both regions overlap");
            foreach (var s in all) Verify(s);
            var pa = ImpedanceMatchEngine.Synthesize(input with { SourceOhm = 50, LoadOhm = new(12, -18) });
            Assert(pa.Count == 2 && pa.All(s => s.Steps[0].Element.IsSeries), "Forbidden shunt-first");
            foreach (var s in pa) Verify(s);
            var tangent = ImpedanceMatchEngine.Synthesize(input with { SourceOhm = 50, LoadOhm = new(50, 20) });
            Assert(tangent.Count == 2 && tangent.Count(s => s.Steps.Count == 1) == 1, "Unique cancellation");
            foreach (var s in tangent) Verify(s);
        });

        RunTest("match_Pi_T_virtual_resistance_and_mixed_branches", () =>
        {
            foreach (var topology in new[] { MatchTopology.Pi, MatchTopology.T })
            foreach (var (source, load) in new (Complex, Complex)[] { (50, 200), (new(30, 21), new(12, -18)) })
            {
                var input = new ImpedanceMatchInput(2400, source, load, topology, 3);
                var solutions = ImpedanceMatchEngine.Synthesize(input);
                Assert(solutions.Count == 4 && solutions.Count(s => s.Response == MatchResponse.Mixed) == 2,
                    "All sign pairs, including mixed");
                bool pi = topology == MatchTopology.Pi;
                double rps = source.Real + source.Imaginary * source.Imaginary / source.Real;
                double rpl = load.Real + load.Imaginary * load.Imaginary / load.Real;
                double rv = pi ? Math.Max(rps, rpl) / 10 : Math.Min(source.Real, load.Real) * 10;
                foreach (var s in solutions)
                {
                    Verify(s);
                    AssertNear(s.VirtualResistanceOhm!.Value, rv, 1e-10, "Virtual resistance");
                    Assert(s.Steps.Select(step => step.Element.IsSeries).SequenceEqual(new[] { !pi, pi, !pi }), "Order");
                    var junction = s.Steps[0].End.Z;
                    AssertNear(pi ? junction.Real : 1 / (1 / junction).Real, rv, 1e-8, "Junction");
                }
            }
        });

        RunTest("match_finite_Q_exact_loss_and_power_waves", () =>
        {
            var input = new ImpedanceMatchInput(1000, 50, 200, InductorQ: 30, CapacitorQ: 100);
            var all = ImpedanceMatchEngine.Synthesize(input);
            Assert(all.Count == 10, "Auto topology count");
            foreach (var solution in all)
            {
                Verify(solution, ideal: false);
                Assert(solution.InsertionLossDb is > 0 and < 10, "Passive insertion loss");
                Assert(solution.DesignPoint.S11.Magnitude > 0, "Finite Q mismatch");
            }
            var low = all.Single(s => s.Topology == MatchTopology.L && s.Response == MatchResponse.LowPass);
            double x = 50 * Math.Sqrt(3), b = Math.Sqrt(3) / 200;
            Complex y = new(1.0 / 200 + b / 100, b);
            Complex zin = new Complex(x / 30, x) + 1 / y;
            AssertNear((low.DesignPoint.ZinOhm - zin).Magnitude, 0, 1e-10, "Lossy Zin");
            double gain = 4 * 50 / (200 * Math.Pow(((zin + 50) * y).Magnitude, 2));
            AssertNear(low.InsertionLossDb, -10 * Math.Log10(gain), 1e-10, "Transducer loss");
        });

        RunTest("match_direct_Q_bounds_and_narrow_band", () =>
        {
            var input = new ImpedanceMatchInput(433, new(50, 20), new(50, -20), MatchTopology.L);
            var direct = ImpedanceMatchEngine.Synthesize(input).Single();
            Verify(direct);
            Assert(direct.Steps.Count == 0 && direct.BandwidthLimited, "Direct match");
            double minQ = ImpedanceMatchEngine.MinimumQ(50, 200);
            AssertNear(minQ, Math.Sqrt(3), 1e-12, "Qmin");
            foreach (var topology in new[] { MatchTopology.Pi, MatchTopology.T })
            {
                var request = input with { SourceOhm = 50, LoadOhm = 200, Topology = topology };
                foreach (double q in new[] { 0, minQ, double.NaN })
                    Reject(request with { LoadedQ = q });
                var narrow = ImpedanceMatchEngine.Synthesize(request with { LoadedQ = 200 }).First();
                Assert(narrow.FractionalBandwidth is > 0 and < 0.01, "Refine sub-bin bandwidth");
            }
            Reject(input with { FrequencyMhz = 0 });
            Reject(input with { LoadOhm = -1 });
            Reject(input with { InductorQ = 0 });
            Reject(input with { Z0Ohm = double.NaN });
        });
    }

    private static void Reject(ImpedanceMatchInput input)
    {
        try { ImpedanceMatchEngine.Synthesize(input); }
        catch (ArgumentOutOfRangeException) { return; }
        throw new InvalidOperationException("Accepted invalid input");
    }

    private static void Verify(ImpedanceMatchSolution solution, bool ideal = true)
    {
        var input = solution.Input;
        var target = Complex.Conjugate(input.SourceOhm);
        var z = input.LoadOhm;
        foreach (var step in solution.Steps)
        {
            Assert(step.Element.Value > 0 && step.Points.Count >= 25 && z == step.Start.Z, "Continuous arc");
            bool series = step.Arc == SmithArcType.ConstantR;
            Assert(series == step.Element.IsSeries, "R/G metadata");
            foreach (var point in step.Points)
            {
                var normalized = (1 + point.Gamma) / (1 - point.Gamma);
                AssertNear((normalized * input.Z0Ohm - point.Z).Magnitude, 0, 1e-8, "Gamma inversion");
                if (series) AssertNear(normalized.Real, z.Real / input.Z0Ohm, 1e-10, "Constant R");
                else AssertNear((1 / normalized).Real, (input.Z0Ohm / z).Real, 1e-10, "Constant G");
            }
            z = step.End.Z;
        }
        AssertNear((z - target).Magnitude, 0, 1e-8, "Arc endpoint");
        Assert(solution.Sweep.Count == 121 && solution.Sweep[0].FrequencyMhz == input.FrequencyMhz * 0.5 &&
            solution.Sweep[^1].FrequencyMhz == input.FrequencyMhz * 1.5, "Sweep range");
        foreach (var p in solution.Sweep)
        {
            var reflection = (p.ZinOhm - target) / (p.ZinOhm + input.SourceOhm);
            AssertNear((p.S11 - reflection).Magnitude, 0, 1e-10, "Power-wave S11");
            double power = Math.Pow(10, p.S21Db / 10) + p.S11.Magnitude * p.S11.Magnitude;
            Assert(p.Vswr >= 1 && power <= 1 + 1e-10, "Passive sweep");
            if (ideal) AssertNear(power, 1, 1e-10, "Energy conservation");
        }
        if (!ideal) return;
        Assert(solution.DesignPoint.S11Db < -60 && solution.FractionalBandwidth > 0, "Conjugate match");
        AssertNear((solution.DesignPoint.ZinOhm - target).Magnitude, 0, 1e-8, "Zin");
        AssertNear(solution.InsertionLossDb, 0, 1e-10, "Lossless IL");
    }
}
