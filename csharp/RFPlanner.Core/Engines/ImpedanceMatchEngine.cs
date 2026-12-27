using System.Numerics;

namespace RFPlanner.Core.Engines;

public enum MatchTopology { Auto, L, Pi, T }
public enum MatchResponse { Direct, LowPass, HighPass, Mixed }
public enum MatchElementKind { SeriesL, SeriesC, ShuntL, ShuntC }
public enum SmithArcType { ConstantR, ConstantG }

public sealed record ImpedanceMatchInput(
    double FrequencyMhz, Complex SourceOhm, Complex LoadOhm,
    MatchTopology Topology = MatchTopology.Auto, double LoadedQ = 3,
    double InductorQ = double.PositiveInfinity, double CapacitorQ = double.PositiveInfinity,
    double Z0Ohm = 50);

public sealed record MatchElement(MatchElementKind Kind, double Value)
{
    public bool IsSeries => Kind is MatchElementKind.SeriesL or MatchElementKind.SeriesC;
    public bool IsInductor => Kind is MatchElementKind.SeriesL or MatchElementKind.ShuntL;
    public string Unit => IsInductor ? "nH" : "pF";

    public string EngineeringValue => (IsInductor, Value) switch
    {
        (true, >= 1000) => $"{Value / 1000:G6} µH",
        (false, < 1) => $"{Value * 1000:G6} fF",
        _ => $"{Value:G6} {Unit}"
    };

    // Inductor loss is series resistance, capacitor loss is parallel conductance.
    internal Complex Branch(double omega, double inductorQ, double capacitorQ)
    {
        double magnitude = omega * Value * (IsInductor ? 1e-9 : 1e-12);
        Complex branch = new(magnitude / (IsInductor ? inductorQ : capacitorQ), magnitude);
        return IsInductor == IsSeries ? branch : 1 / branch;
    }
}

public readonly record struct SmithMatchPoint(Complex Z, Complex Gamma);
public sealed record SmithMatchStep(MatchElement Element, IReadOnlyList<SmithMatchPoint> Points)
{
    public SmithArcType Arc => Element.IsSeries ? SmithArcType.ConstantR : SmithArcType.ConstantG;
    public SmithMatchPoint Start => Points[0];
    public SmithMatchPoint End => Points[^1];
}

public readonly record struct MatchFrequencyPoint(double FrequencyMhz, Complex ZinOhm, Complex S11, double S21Db)
{
    public double S11Db => 20 * Math.Log10(Math.Max(S11.Magnitude, 1e-12));
    public double Vswr => (1 + Math.Min(S11.Magnitude, 1.0 - 1e-12)) / Math.Max(1 - S11.Magnitude, 1e-12);
}

/// <summary>Steps are ordered from load to source. The ideal arcs end at conjugate(Zs).
/// DesignPoint and Sweep include component losses, with fixed complex port impedances.</summary>
public sealed record ImpedanceMatchSolution(
    ImpedanceMatchInput Input, MatchTopology Topology, MatchResponse Response, double LoadedQ,
    double? VirtualResistanceOhm, IReadOnlyList<SmithMatchStep> Steps,
    IReadOnlyList<MatchFrequencyPoint> Sweep, double LowMhz, double HighMhz)
{
    public MatchFrequencyPoint DesignPoint => Sweep[Sweep.Count / 2];
    public double InsertionLossDb => -DesignPoint.S21Db;
    public double FractionalBandwidth => (HighMhz - LowMhz) / Input.FrequencyMhz;
    public bool BandwidthLimited => LowMhz == Sweep[0].FrequencyMhz || HighMhz == Sweep[^1].FrequencyMhz;
}

public static class ImpedanceMatchEngine
{
    public static double MinimumQ(double rs, double rl) =>
        Math.Sqrt(Math.Max(rs, rl) / Math.Min(rs, rl) - 1);

    /// <summary>
    /// Computes the exact minimum design Loaded Q (larger L-section Q) for complex terminations:
    /// Pi networks match parallel resistances Rp = |Z|^2 / Re(Z); T networks match series resistances Re(Z).
    /// </summary>
    public static double MinimumQ(Complex source, Complex load, MatchTopology topology)
    {
        if (topology == MatchTopology.Pi)
        {
            double rps = ParallelResistance(source);
            double rpl = ParallelResistance(load);
            return MinimumQ(rps, rpl);
        }
        return MinimumQ(source.Real, load.Real);
    }

    public static IReadOnlyList<ImpedanceMatchSolution> Synthesize(ImpedanceMatchInput input)
    {
        Complex source = input.SourceOhm, load = input.LoadOhm;
        double rs = source.Real, rl = load.Real;
        if (!Complex.IsFinite(source) || !Complex.IsFinite(load) || rs <= 0 || rl <= 0 ||
            !double.IsFinite(input.FrequencyMhz) || input.FrequencyMhz <= 0 ||
            !double.IsFinite(input.Z0Ohm) || input.Z0Ohm <= 0 ||
            !(input.InductorQ > 0) || !(input.CapacitorQ > 0) || !Enum.IsDefined(input.Topology))
            throw new ArgumentOutOfRangeException(nameof(input));

        double q = input.LoadedQ;
        double rps = ParallelResistance(source);
        double rpl = ParallelResistance(load);
        bool validPiQ = double.IsFinite(q) && q > MinimumQ(rps, rpl);
        bool validTQ = double.IsFinite(q) && q > MinimumQ(rs, rl);
        if ((input.Topology == MatchTopology.Pi && !validPiQ) || (input.Topology == MatchTopology.T && !validTQ))
            throw new ArgumentOutOfRangeException(nameof(input.LoadedQ));

        double omega = 2 * Math.PI * input.FrequencyMhz * 1e6;
        var solutions = new List<ImpedanceMatchSolution>();
        void Add(MatchTopology topology, double loadedQ, double? rv, params BranchSpec[] branches)
        {
            var elements = new List<MatchElement>();
            foreach (var branch in branches)
            {
                if (branch.Amount == 0) continue;
                bool inductor = branch.Series == (branch.Amount > 0);
                double magnitude = Math.Abs(branch.Amount);
                double value = (branch.Amount > 0 ? magnitude : 1 / magnitude) / omega * (inductor ? 1e9 : 1e12);
                if (!double.IsFinite(value) || value <= 0) return;
                var kind = (branch.Series, inductor) switch
                {
                    (true, true) => MatchElementKind.SeriesL,
                    (true, false) => MatchElementKind.SeriesC,
                    (false, true) => MatchElementKind.ShuntL,
                    _ => MatchElementKind.ShuntC
                };
                elements.Add(new(kind, value));
            }

            // A vanishing middle branch collapses a three-element topology.
            if (topology != MatchTopology.L && elements.Count != 3) return;
            if (elements.Count < 2 && solutions.Any(s => s.Steps.Count == elements.Count &&
                (elements.Count == 0 || s.Steps[0].Element.Kind == elements[0].Kind))) return;

            var steps = Trajectory(input, elements, omega);
            Complex end = steps.Count == 0 ? load : steps[^1].End.Z;
            if (!Complex.IsFinite(end) || (end - Complex.Conjugate(source)).Magnitude > 1e-8 * rs) return;

            var sweep = new MatchFrequencyPoint[121];
            for (int i = 0; i < sweep.Length; i++)
            {
                var point = Evaluate(input, elements, input.FrequencyMhz * (0.5 + i / 120.0));
                if (!Complex.IsFinite(point.ZinOhm) || !Complex.IsFinite(point.S11) ||
                    point.S11.Magnitude >= 1 || !double.IsFinite(point.S21Db)) return;
                sweep[i] = point;
            }

            var response = elements.Count == 0 ? MatchResponse.Direct :
                elements.All(e => e.IsInductor == e.IsSeries) ? MatchResponse.LowPass :
                elements.All(e => e.IsInductor != e.IsSeries) ? MatchResponse.HighPass : MatchResponse.Mixed;
            solutions.Add(new(input, topology, response, loadedQ, rv, steps, sweep,
                BandEdge(input, elements, sweep, -1), BandEdge(input, elements, sweep, 1)));
        }

        if (input.Topology is MatchTopology.Auto or MatchTopology.L)
        {
            if (load == Complex.Conjugate(source))
                Add(MatchTopology.L, 0, null);
            else
            {
                // Shunt first requires Rs <= 1/Gl. Series first requires Rl <= 1/Gs.
                foreach (var half in Halves(load, rs, shuntFirst: true))
                    Add(MatchTopology.L, half.Q, null, new(false, half.Outer),
                        new(true, Difference(half.Inner, source.Imaginary)));
                foreach (var half in Halves(load, ParallelResistance(source), shuntFirst: false))
                    Add(MatchTopology.L, half.Q, null, new(true, half.Outer),
                        new(false, Difference(half.Inner, (1 / source).Imaginary)));
            }
        }

        // Standard Bowick / ADI Loaded Q convention (Q = max(Q1, Q2) of the two back-to-back L-sections):
        // Pi: Rv = max(RpS, RpL) / (1 + Q^2) < min(RpS, RpL); T: Rv = min(Rs, Rl) * (1 + Q^2) > max(Rs, Rl).
        if (validPiQ && input.Topology is MatchTopology.Auto or MatchTopology.Pi)
            Combine(MatchTopology.Pi, Math.Max(rps, rpl) / (1 + q * q), shuntFirst: true);
        if (validTQ && input.Topology is MatchTopology.Auto or MatchTopology.T)
            Combine(MatchTopology.T, Math.Min(rs, rl) * (1 + q * q), shuntFirst: false);
        return solutions;

        void Combine(MatchTopology topology, double rv, bool shuntFirst)
        {
            foreach (var left in Halves(load, rv, shuntFirst))
            foreach (var right in Halves(source, rv, shuntFirst))
                Add(topology, q, rv, new(!shuntFirst, left.Outer),
                    new(shuntFirst, Difference(left.Inner, -right.Inner)), new(!shuntFirst, right.Outer));
        }
    }

    private readonly record struct BranchSpec(bool Series, double Amount);
    private readonly record struct Half(double Outer, double Inner, double Q);

    private static double ParallelResistance(Complex z) => z.Real + z.Imaginary / z.Real * z.Imaginary;

    // Avoid spurious huge parts from roundoff in exact cancellation cases.
    private static double Difference(double a, double b) =>
        Math.Abs(a - b) <= 1e-14 * Math.Max(Math.Abs(a), Math.Abs(b)) ? 0 : a - b;

    // From either termination to a real junction. Solve Re(1/(G+jB))=Rv
    // or its dual Re(1/(R+jX))=1/Rv. A tangent has just one root.
    private static IEnumerable<Half> Halves(Complex z, double rv, bool shuntFirst)
    {
        double ratio = shuntFirst ? ParallelResistance(z) / rv : rv / z.Real;
        if (ratio < 1 - 1e-14 || !double.IsFinite(ratio)) yield break;
        double q = Math.Sqrt(Math.Max(0, Difference(ratio, 1)));
        Complex port = shuntFirst ? 1 / z : z;
        double scale = shuntFirst ? rv : 1 / rv;
        yield return new(Difference(q * port.Real, port.Imaginary), q * scale, q);
        if (q > 0) yield return new(Difference(-q * port.Real, port.Imaginary), -q * scale, q);
    }

    // Apply the triangular ABCD matrices directly to [Vload, Iload] = [Zl, 1].
    // Available source power is |Vin + Zs Iin|²/(4 Rs), delivered power is Rl.
    private static MatchFrequencyPoint Evaluate(ImpedanceMatchInput input, List<MatchElement> elements, double mhz)
    {
        Complex voltage = input.LoadOhm, current = Complex.One;
        double omega = 2 * Math.PI * mhz * 1e6;
        foreach (var element in elements)
        {
            var branch = element.Branch(omega, input.InductorQ, input.CapacitorQ);
            if (element.IsSeries) voltage += current * branch;
            else current += voltage * branch;
        }
        Complex drive = voltage + input.SourceOhm * current;
        Complex gamma = (voltage - Complex.Conjugate(input.SourceOhm) * current) / drive;
        double transmission = 2 * Math.Sqrt(input.SourceOhm.Real * input.LoadOhm.Real) / drive.Magnitude;
        return new(mhz, voltage / current, gamma, 20 * Math.Log10(Math.Min(1, transmission)));
    }

    // Contiguous -10 dB band containing f0, bounded by the sweep. Refine crossings
    // by re-evaluation to resolve even a passband narrower than one sweep interval.
    private static double BandEdge(ImpedanceMatchInput input, List<MatchElement> elements,
        MatchFrequencyPoint[] sweep, int direction)
    {
        int i = sweep.Length / 2;
        if (sweep[i].S11Db > -10) return input.FrequencyMhz;
        while (i + direction >= 0 && i + direction < sweep.Length)
        {
            double inside = sweep[i].FrequencyMhz;
            i += direction;
            if (sweep[i].S11Db <= -10) continue;
            double outside = sweep[i].FrequencyMhz;
            for (int iteration = 0; iteration < 36; iteration++)
            {
                double mid = (inside + outside) * 0.5;
                if (Evaluate(input, elements, mid).S11Db <= -10) inside = mid;
                else outside = mid;
            }
            return inside;
        }
        return sweep[i].FrequencyMhz;
    }

    private static List<SmithMatchStep> Trajectory(ImpedanceMatchInput input, List<MatchElement> elements, double omega)
    {
        var steps = new List<SmithMatchStep>();
        Complex z = input.LoadOhm;
        double z0 = input.Z0Ohm;
        SmithMatchPoint Point(Complex impedance) => new(impedance, (impedance - z0) / (impedance + z0));
        foreach (var element in elements)
        {
            // Uniform angular samples avoid long chords near the short/open ends.
            // In either domain only the imaginary part changes, fixing R or G.
            Complex start = element.IsSeries ? z : 1 / z;
            Complex end = start + element.Branch(omega, double.PositiveInfinity, double.PositiveInfinity);
            double scale = start.Real + (element.IsSeries ? z0 : 1 / z0);
            double a = Math.Atan(start.Imaginary / scale), b = Math.Atan(end.Imaginary / scale);
            var points = new SmithMatchPoint[33];
            points[0] = Point(z);
            for (int i = 1; i < 32; i++)
            {
                Complex sample = new(start.Real, scale * Math.Tan(a + (b - a) * i / 32));
                points[i] = Point(element.IsSeries ? sample : 1 / sample);
            }
            z = element.IsSeries ? end : 1 / end;
            points[^1] = Point(z);
            steps.Add(new(element, points));
        }
        return steps;
    }
}
