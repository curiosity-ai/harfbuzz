// Port of the Condition tables of hb-ot-layout-common.hh (ConditionAxisRange, ConditionValue,
// ConditionAnd/Or/Negate), shared by FeatureVariations and VARC.
namespace HarfBuzz.OT.Layout;

/// <summary>The instancer side of <c>Condition::evaluate</c>: ConditionValue deltas and the work budget.</summary>
internal interface IConditionDeltas
{
    /// <summary><c>get_condition_delta</c>.</summary>
    double ConditionDelta(uint varIdx);

    /// <summary><c>charge_condition</c>: false when the budget is spent.</summary>
    bool ChargeCondition();
}

internal static class Conditions
{
    /// <summary><c>Condition::evaluate</c>; <paramref name="c"/> 0 is a null offset (the nil condition, true).</summary>
    public static bool Evaluate<TDeltas>(ReadOnlySpan<byte> t, int c, ReadOnlySpan<int> coords, ref TDeltas deltas, int depth)
        where TDeltas : IConditionDeltas, allows ref struct
    {
        // And/Or children may all share one subtree: charge every node visited.
        if (depth > 64 || !deltas.ChargeCondition())
        {
            return false;
        }
        if (c == 0)
        {
            // A null condition offset resolves to the nil Condition, whose reserved format 0 is True.
            return true;
        }
        switch (R.U16(t, c))
        {
            case 0:
                return true;
            case 1:
            {
                int axis = R.U16(t, c + 2);
                int coord = axis < coords.Length ? coords[axis] : 0;
                return R.I16(t, c + 4) <= coord && coord <= R.I16(t, c + 6);
            }
            case 2:
            {
                // ConditionValue: default value + delta must be > 0.
                int value = R.I16(t, c + 2);
                uint varIdx = R.U32(t, c + 4);
                return value + deltas.ConditionDelta(varIdx) > 0;
            }
            case 3:
            {
                int n = R.U8(t, c + 2);
                for (int i = 0; i < n; i++)
                {
                    int o = (int)R.U24(t, c + 3 + (i * 3));
                    if (!Evaluate(t, o == 0 ? 0 : c + o, coords, ref deltas, depth + 1))
                    {
                        return false;
                    }
                }
                return true;
            }
            case 4:
            {
                int n = R.U8(t, c + 2);
                for (int i = 0; i < n; i++)
                {
                    int o = (int)R.U24(t, c + 3 + (i * 3));
                    if (Evaluate(t, o == 0 ? 0 : c + o, coords, ref deltas, depth + 1))
                    {
                        return true;
                    }
                }
                return false;
            }
            case 5:
            {
                int o = (int)R.U24(t, c + 2);
                return !Evaluate(t, o == 0 ? 0 : c + o, coords, ref deltas, depth + 1);
            }
            default:
                return false;
        }
    }
}
