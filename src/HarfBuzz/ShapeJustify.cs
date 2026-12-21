// Port of hb_shape_justify (hb-shape.cc, experimental in HarfBuzz) and solve_itp (hb-algs.hh).
namespace HarfBuzz;

public static partial class Shaper
{
    private static readonly Tag s_jstfAxis = Tag.Create('j', 's', 't', 'f');
    private static readonly Tag s_wdthAxis = Tag.Create('w', 'd', 't', 'h');

    /// <summary>
    /// <c>hb_shape_justify</c>: <see cref="ShapeFull"/>, then varies the font's 'jstf' (else 'wdth') axis so the
    /// buffer's advance falls between <paramref name="minTargetAdvance"/> and <paramref name="maxTargetAdvance"/>.
    /// Pass the buffer's advance shaped at the default instance in <paramref name="advance"/> if known, else 0;
    /// it comes back as the advance reached. <paramref name="varTag"/> and <paramref name="varValue"/> are the axis
    /// and value used (tag 0 when no variation was needed or possible). The font's variations are left at that
    /// value. False if all shapers failed. HarfBuzz marks this API experimental.
    /// </summary>
    public static bool ShapeJustify(Font font, Buffer buffer, ReadOnlySpan<Feature> features, ReadOnlySpan<string> shapers,
        float minTargetAdvance, float maxTargetAdvance, ref float advance, out Tag varTag, out float varValue)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(buffer);
        varTag = default;
        varValue = 0f;

        /* If default advance already matches target, nothing to do. Shape and return. */
        if (minTargetAdvance <= advance && advance <= maxTargetAdvance)
        {
            return ShapeFull(font, buffer, features, shapers);
        }

        /* Choose variation tag to use for justification. */
        Tag tag = default;
        OtVarAxisInfo axis = default;
        foreach (Tag t in (ReadOnlySpan<Tag>)[s_jstfAxis, s_wdthAxis])
        {
            if (OtVar.TryFindAxisInfo(font.Face, t, out axis))
            {
                tag = varTag = t;
                break;
            }
        }

        /* If no suitable variation axis found, can't justify.  Just shape and return. */
        if (tag.Value == 0)
        {
            varTag = default;
            varValue = 0f;
            if (!ShapeFull(font, buffer, features, shapers))
            {
                return false;
            }
            advance = BufferAdvance(buffer);
            return true;
        }

        /* Copy buffer text as we need it so we can shape multiple times. */
        GlyphInfo[] text = buffer.Info.AsSpan(0, buffer.Len).ToArray();

        /* If default advance was not provided to us, calculate it. */
        if (advance == 0)
        {
            font.SetVariation(tag, axis.DefaultValue);
            if (!ShapeFull(font, buffer, features, shapers))
            {
                return false;
            }
            advance = BufferAdvance(buffer);
        }

        /* Do this again, in case advance was just calculated. */
        if (minTargetAdvance <= advance && advance <= maxTargetAdvance)
        {
            varTag = default;
            varValue = 0f;
            return true;
        }

        /* Prepare for running the solver. */
        double a, b, ya, yb;
        if (advance < minTargetAdvance)
        {
            /* Need to expand. */
            ya = advance;
            a = axis.DefaultValue;
            b = axis.MaxValue;

            /* Shape for maximum expansion to use as the solver's other starting point. */
            font.SetVariation(tag, (float)b);
            ResetBuffer(buffer, text);
            if (!ShapeFull(font, buffer, features, shapers))
            {
                return false;
            }
            yb = BufferAdvance(buffer);
            /* If the maximum expansion is less than max target, there's nothing to solve for. */
            if (yb <= maxTargetAdvance)
            {
                varValue = (float)b;
                advance = (float)yb;
                return true;
            }
        }
        else
        {
            /* Need to shrink. */
            yb = advance;
            a = axis.MinValue;
            b = axis.DefaultValue;

            font.SetVariation(tag, (float)a);
            ResetBuffer(buffer, text);
            if (!ShapeFull(font, buffer, features, shapers))
            {
                return false;
            }
            ya = BufferAdvance(buffer);
            /* If the maximum shrinkage is more than min target, there's nothing to solve for. */
            if (ya >= minTargetAdvance)
            {
                varValue = (float)a;
                advance = (float)ya;
                return true;
            }
        }

        /* Run the solver to find a var axis value that hits the desired width. */
        double epsilon = (b - a) / (1 << 14);
        bool failed = false;
        string[]? shaperList = shapers.IsEmpty ? null : shapers.ToArray();
        Feature[] featureList = features.ToArray();
        double F(double x)
        {
            font.SetVariation(tag, (float)x);
            ResetBuffer(buffer, text);
            if (!ShapeFull(font, buffer, featureList, shaperList))
            {
                failed = true;
                return minTargetAdvance;
            }
            return BufferAdvance(buffer);
        }

        double itp = SolveItp(F, a, b, epsilon, minTargetAdvance, maxTargetAdvance, ref ya, ref yb, out double y);
        if (failed)
        {
            return false;
        }
        varValue = (float)itp;
        advance = (float)y;
        return true;
    }

    /// <summary><c>buffer_advance</c>: the sum of the advances along the buffer's direction.</summary>
    private static float BufferAdvance(Buffer buffer)
    {
        float a = 0;
        ReadOnlySpan<GlyphPosition> pos = buffer.Pos.AsSpan(0, buffer.Len);
        bool horizontal = buffer.Direction.IsHorizontal();
        foreach (GlyphPosition p in pos)
        {
            a += horizontal ? p.XAdvance : p.YAdvance;
        }
        return a;
    }

    /// <summary><c>reset_buffer</c>: puts the original text back for another shaping pass.</summary>
    private static void ResetBuffer(Buffer buffer, GlyphInfo[] text)
    {
        buffer.Ensure(text.Length);
        buffer.HavePositions = false;
        buffer.Len = text.Length;
        text.CopyTo(buffer.Info, 0);
        buffer.ContentType = ContentType.Unicode;
    }

    /// <summary>
    /// <c>solve_itp</c>: the ITP method (after kurbo's), finding x in [a, b] where f(x) lands in [minY, maxY];
    /// <paramref name="y"/> is f at the returned x when one was found.
    /// </summary>
    internal static double SolveItp(Func<double, double> f, double a, double b, double epsilon, double minY, double maxY,
        ref double ya, ref double yb, out double y)
    {
        y = 0;
        // Guard against degenerate interval
        if (b - a <= 0.0)
        {
            y = ya;
            return a;
        }

        uint n1_2 = (uint)Math.Max(Math.Ceiling(Math.Log2((b - a) / epsilon)) - 1.0, 0.0);
        const uint n0 = 1; // Hardwired
        double k1 = 0.2 / (b - a); // Hardwired.
        uint nmax = n0 + n1_2;
        double scaledEpsilon = epsilon * (1ul << (int)nmax);
        double twoEpsilon = 2.0 * epsilon;
        while (b - a > twoEpsilon)
        {
            double x1_2 = 0.5 * (a + b);
            double r = scaledEpsilon - (0.5 * (b - a));
            double xf = yb != ya ? ((yb * a) - (ya * b)) / (yb - ya) : x1_2;
            double sigma = x1_2 - xf;
            double b_a = b - a;
            // This has k2 = 2 hardwired for efficiency.
            double delta = k1 * (b_a * b_a);
            int sigmaSign = sigma >= 0 ? +1 : -1;
            double xt = delta <= Math.Abs(x1_2 - xf) ? xf + (delta * sigmaSign) : x1_2;
            double xitp = Math.Abs(xt - x1_2) <= r ? xt : x1_2 - (r * sigmaSign);
            double yitp = f(xitp);
            if (yitp > maxY)
            {
                b = xitp;
                yb = yitp;
            }
            else if (yitp < minY)
            {
                a = xitp;
                ya = yitp;
            }
            else
            {
                y = yitp;
                return xitp;
            }
            scaledEpsilon *= 0.5;
        }
        return 0.5 * (a + b);
    }
}
