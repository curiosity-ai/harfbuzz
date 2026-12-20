// Port of hb-subset-instancer-solver.cc / .hh (itself a port of fontTools' varLib/instancer/solver.py).
// All arithmetic is in float, as in HarfBuzz.
namespace HarfBuzz.Subset.Instancer;

internal static class Solver
{
    private const float Epsilon = 1f / (1 << 14);

    private static AxisRange ReverseNegate(AxisRange v) => new(-v.Maximum, -v.Middle, -v.Minimum);

    private static (double Negative, double Positive) ReverseDistances((double Negative, double Positive) v) => (v.Positive, v.Negative);

    private static float SupportScalar(float coord, AxisRange tent)
    {
        float start = tent.Minimum, peak = tent.Middle, end = tent.Maximum;
        if (start > peak || peak > end) return 1f;
        if (start < 0 && end > 0 && peak != 0) return 1f;
        if (peak == 0 || coord == peak) return 1f;
        if (coord <= start || end <= coord) return 0f;
        if (coord < peak) return (coord - start) / (peak - start);
        return (end - coord) / (end - peak);
    }

    private static void Solve(AxisRange tent, AxisRange axisLimit, List<(float Scalar, AxisRange Tent)> output, bool negative = false)
    {
        output.Clear();
        float axisMin = axisLimit.Minimum, axisDef = axisLimit.Middle, axisMax = axisLimit.Maximum;
        float lower = tent.Minimum, peak = tent.Middle, upper = tent.Maximum;

        if (axisDef > peak)
        {
            Solve(ReverseNegate(tent), ReverseNegate(axisLimit), output, !negative);
            for (int i = 0; i < output.Count; i++) output[i] = (output[i].Scalar, ReverseNegate(output[i].Tent));
            return;
        }

        if (axisMax <= lower && axisMax < peak) return;

        if (axisMax < peak)
        {
            float mult = SupportScalar(axisMax, tent);
            tent = new AxisRange(lower, axisMax, axisMax);
            Solve(tent, axisLimit, output);
            for (int i = 0; i < output.Count; i++) output[i] = (output[i].Scalar * mult, output[i].Tent);
            return;
        }

        float gain = SupportScalar(axisDef, tent);
        output.Add((gain, default));

        float outGain = SupportScalar(axisMax, tent);
        if (gain >= outGain)
        {
            float crossing = peak + ((1 - gain) * (upper - peak));
            AxisRange loc = new(Math.Max(lower, axisDef), peak, crossing);
            float scalar = 1f;
            output.Add((scalar - gain, loc));
            if (upper >= axisMax)
            {
                output.Add((outGain - gain, new AxisRange(crossing, axisMax, axisMax)));
            }
            else
            {
                if (upper == axisDef) upper += Epsilon;
                output.Add((0f - gain, new AxisRange(crossing, upper, axisMax)));
                output.Add((0f - gain, new AxisRange(upper, axisMax, axisMax)));
            }
        }
        else
        {
            if (axisMax == peak) upper = peak;
            // Case 3 is disabled upstream (OTS); always case 4.
            output.Add((1f - gain, new AxisRange(Math.Max(axisDef, lower), peak, axisMax)));
            if (peak < axisMax) output.Add((outGain - gain, new AxisRange(peak, axisMax, axisMax)));
        }

        if (lower <= axisMin)
        {
            float scalar = SupportScalar(axisMin, tent);
            output.Add((scalar - gain, new AxisRange(axisMin, axisMin, axisDef)));
        }
        else
        {
            if (lower == axisDef) lower -= Epsilon;
            output.Add((0f - gain, new AxisRange(axisMin, lower, axisDef)));
            output.Add((0f - gain, new AxisRange(axisMin, axisMin, lower)));
        }
    }

    /// <summary><c>renormalizeValue</c>.</summary>
    public static float RenormalizeValue(float v, AxisRange triple, (double Negative, double Positive) dist, bool extrapolate = true)
    {
        float lower = triple.Minimum, def = triple.Middle, upper = triple.Maximum;
        if (!(lower <= def && def <= upper)) return Math.Clamp(v, -1f, 1f);
        if (!extrapolate) v = Math.Clamp(v, lower, upper);
        if (v == def) return 0f;
        if (def < 0f) return -RenormalizeValue(-v, ReverseNegate(triple), ReverseDistances(dist), extrapolate);
        if (v > def)
        {
            float positiveRange = upper - def;
            if (positiveRange == 0) return 1f;
            return (v - def) / positiveRange;
        }
        if (lower >= 0f)
        {
            float negativeRange = def - lower;
            if (negativeRange == 0) return -1f;
            return (v - def) / negativeRange;
        }
        float dn = (float)dist.Negative, dp = (float)dist.Positive;
        float totalDistance = (dn * -lower) + (dp * def);
        if (totalDistance == 0) return 0f;
        float vDistance = v >= 0f ? (def - v) * dp : (-v * dn) + (dp * def);
        return -vDistance / totalDistance;
    }

    public static double RenormalizeValue(double v, AxisRange triple, (double Negative, double Positive) dist, bool extrapolate) =>
        RenormalizeValue((float)v, triple, dist, extrapolate);

    /// <summary><c>rebase_tent</c>.</summary>
    public static void RebaseTent(AxisRange tent, AxisRange axisLimit, (double Negative, double Positive) dist, List<(float Scalar, AxisRange Tent)> output)
    {
        output.Clear();
        if (!(-1f <= axisLimit.Minimum && axisLimit.Minimum <= axisLimit.Middle && axisLimit.Middle <= axisLimit.Maximum && axisLimit.Maximum <= 1f) ||
            !(-2f <= tent.Minimum && tent.Minimum <= tent.Middle && tent.Middle <= tent.Maximum && tent.Maximum <= 2f) ||
            tent.Middle == 0f)
            return;
        List<(float, AxisRange)> sols = [];
        Solve(tent, axisLimit, sols);
        foreach ((float s, AxisRange t) in sols)
        {
            if (s == 0) continue;
            if (t == default)
            {
                output.Add((s, t));
                continue;
            }
            output.Add((s, new AxisRange(RenormalizeValue(t.Minimum, axisLimit, dist), RenormalizeValue(t.Middle, axisLimit, dist), RenormalizeValue(t.Maximum, axisLimit, dist))));
        }
    }
}
