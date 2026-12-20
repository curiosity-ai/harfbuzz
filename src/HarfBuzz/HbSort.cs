// Port of hb_qsort_inline, hb_qsort_loop and hb_heapsort_inline (hb-algs.hh): HarfBuzz's own unstable sort.
// Where equal elements can be told apart afterwards (post's glyph names, which a font can repeat), the order
// of equal elements must be HarfBuzz's, so this is the same algorithm step for step.
namespace HarfBuzz;

internal static class HbSort
{
    /// <summary>Comparison by reference, C qsort convention (negative when <paramref name="a"/> sorts first).</summary>
    public interface IComparer<T>
    {
        int Compare(in T a, in T b);
    }

    /// <summary><c>hb_qsort_inline</c>: introsort partitioning down to ranges of 24, then one insertion-sort pass.</summary>
    public static void Sort<T, TComparer>(Span<T> items, in TComparer compar)
        where TComparer : IComparer<T>
    {
        int nel = items.Length;
        Loop(items, compar, 2 * BitStorage((uint)nel));
        for (int pi = 1; pi < nel; pi++)
        {
            for (int pj = pi; pj > 0 && compar.Compare(items[pj - 1], items[pj]) > 0; pj--)
            {
                (items[pj - 1], items[pj]) = (items[pj], items[pj - 1]);
            }
        }
    }

    private static int BitStorage(uint v) => v == 0 ? 0 : 32 - System.Numerics.BitOperations.LeadingZeroCount(v);

    private static void Loop<T, TComparer>(Span<T> b, in TComparer compar, int depthLimit)
        where TComparer : IComparer<T>
    {
        int @base = 0, nel = b.Length;
        while (nel > 24)
        {
            if (depthLimit == 0)
            {
                HeapSort(b.Slice(@base, nel), compar);
                return;
            }
            depthLimit--;
            int last = @base + nel - 1;
            int mid = @base + (nel / 2);
            // Median-of-three pivot, parked at last - 1.
            if (compar.Compare(b[@base], b[mid]) > 0)
            {
                (b[@base], b[mid]) = (b[mid], b[@base]);
            }
            if (compar.Compare(b[mid], b[last]) > 0)
            {
                (b[mid], b[last]) = (b[last], b[mid]);
                if (compar.Compare(b[@base], b[mid]) > 0)
                {
                    (b[@base], b[mid]) = (b[mid], b[@base]);
                }
            }
            (b[mid], b[last - 1]) = (b[last - 1], b[mid]);
            int pivot = last - 1;
            // Two-way Hoare partition with the median-of-three sentinels.
            int i = @base, j = last - 1;
            while (true)
            {
                while (compar.Compare(b[++i], b[pivot]) < 0)
                {
                }
                while (compar.Compare(b[--j], b[pivot]) > 0)
                {
                }
                if (i >= j)
                {
                    break;
                }
                (b[i], b[j]) = (b[j], b[i]);
            }
            (b[i], b[last - 1]) = (b[last - 1], b[i]);
            // Recurse on the smaller side, loop on the larger.
            int left = i - @base;
            int right = nel - left - 1;
            if (left < right)
            {
                Loop(b.Slice(@base, left), compar, depthLimit);
                @base = i + 1;
                nel = right;
            }
            else
            {
                Loop(b.Slice(i + 1, right), compar, depthLimit);
                nel = left;
            }
        }
    }

    private static void HeapSort<T, TComparer>(Span<T> b, in TComparer compar)
        where TComparer : IComparer<T>
    {
        int nel = b.Length;
        if (nel < 2)
        {
            return;
        }
        for (int i = nel / 2; i-- > 0;)
        {
            SiftDown(b, i, nel, compar);
        }
        for (int end = nel; --end > 0;)
        {
            (b[0], b[end]) = (b[end], b[0]);
            SiftDown(b, 0, end, compar);
        }
    }

    private static void SiftDown<T, TComparer>(Span<T> b, int root, int end, in TComparer compar)
        where TComparer : IComparer<T>
    {
        for (int child; (child = (2 * root) + 1) < end; root = child)
        {
            if (child + 1 < end && compar.Compare(b[child], b[child + 1]) < 0)
            {
                child++;
            }
            if (compar.Compare(b[root], b[child]) >= 0)
            {
                break;
            }
            (b[root], b[child]) = (b[child], b[root]);
        }
    }
}
