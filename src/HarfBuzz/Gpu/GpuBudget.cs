// Port of the work-budget constants and helper used by hb-gpu (HB_BUDGET_DEFAULT,
// HB_BUDGET_UNLIMITED in hb-common.h; HB_BUDGET_GLYPH and hb_budget_spend in hb-limits.hh).
namespace HarfBuzz.Gpu;

/// <summary>Work-budget values of <see cref="GpuDraw.SetBudget"/> and <see cref="GpuPaint.SetBudget"/>.</summary>
public static class GpuBudget
{
    /// <summary><c>HB_BUDGET_DEFAULT</c>: HarfBuzz's per-glyph default (<see cref="Glyph"/>).</summary>
    public const long Default = long.MinValue;

    /// <summary><c>HB_BUDGET_UNLIMITED</c>: no limit.</summary>
    public const long Unlimited = long.MaxValue;

    /// <summary><c>HB_BUDGET_GLYPH</c>: the budget of one glyph rendering session by default.</summary>
    public const long Glyph = 1L << 24;

    /// <summary><c>hb_budget_spend</c>: charges <paramref name="cost"/> × <paramref name="mult"/>; false once spent.</summary>
    internal static bool Spend(ref long budget, uint cost, uint mult = 1)
    {
        budget -= (long)cost * mult;
        return budget >= 0;
    }
}
