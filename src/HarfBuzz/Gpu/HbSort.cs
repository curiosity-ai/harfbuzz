// Port of hb_qsort_inline / hb_qsort_loop / hb_heapsort_inline (hb-algs.hh): HarfBuzz's own
// introsort. It is not stable, so encoders whose output depends on the order of equal keys
// (the hb-gpu band lists) use it to stay byte-identical with HarfBuzz.
using System.Numerics;

namespace HarfBuzz.Gpu;

/// <summary>A comparison in the C qsort convention, on a struct so it inlines.</summary>
internal interface IHbComparer<T>
{
    int Compare(in T a, in T b);
}

internal static class HbSort
{
    /// <summary><c>hb_qsort_inline</c>: introsort down to ranges of 24, then one insertion-sort pass.</summary>
    public static void QSortInline<T, TCmp>(Span<T> items, in TCmp cmp)
        where TCmp : struct, IHbComparer<T>
    {
        int nel = items.Length;
        QSortLoop(items, cmp, 2u * BitStorage((uint)nel));
        for (int pi = 1; pi < nel; pi++)
        {
            for (int pj = pi; pj > 0 && cmp.Compare(items[pj - 1], items[pj]) > 0; pj--)
            {
                (items[pj - 1], items[pj]) = (items[pj], items[pj - 1]);
            }
        }
    }

    private static uint BitStorage(uint v) => v == 0 ? 0u : 32u - (uint)BitOperations.LeadingZeroCount(v);

    private static void QSortLoop<T, TCmp>(Span<T> b, in TCmp cmp, uint depthLimit)
        where TCmp : struct, IHbComparer<T>
    {
        int nel = b.Length;
        int baseIdx = 0;
        while (nel > 24)
        {
            Span<T> s = b.Slice(baseIdx, nel);
            if (depthLimit == 0)
            {
                HeapSort(s, cmp);
                return;
            }
            depthLimit--;

            int last = nel - 1;
            int mid = nel / 2;

            // Median-of-three pivot, parked at last-1.
            if (cmp.Compare(s[0], s[mid]) > 0)
            {
                (s[0], s[mid]) = (s[mid], s[0]);
            }
            if (cmp.Compare(s[mid], s[last]) > 0)
            {
                (s[mid], s[last]) = (s[last], s[mid]);
                if (cmp.Compare(s[0], s[mid]) > 0)
                {
                    (s[0], s[mid]) = (s[mid], s[0]);
                }
            }
            (s[mid], s[last - 1]) = (s[last - 1], s[mid]);
            int pivot = last - 1;

            // Two-way Hoare partition; median-of-three left sentinels at both ends.
            int i = 0, j = last - 1;
            while (true)
            {
                while (cmp.Compare(s[++i], s[pivot]) < 0)
                {
                }
                while (cmp.Compare(s[--j], s[pivot]) > 0)
                {
                }
                if (i >= j)
                {
                    break;
                }
                (s[i], s[j]) = (s[j], s[i]);
            }
            (s[i], s[last - 1]) = (s[last - 1], s[i]);

            // Recurse on the smaller side, loop on the larger.
            int left = i;
            int right = nel - left - 1;
            if (left < right)
            {
                QSortLoop(s[..left], cmp, depthLimit);
                baseIdx += i + 1;
                nel = right;
            }
            else
            {
                QSortLoop(s.Slice(i + 1, right), cmp, depthLimit);
                nel = left;
            }
        }
    }

    private static void HeapSort<T, TCmp>(Span<T> b, in TCmp cmp)
        where TCmp : struct, IHbComparer<T>
    {
        int nel = b.Length;
        if (nel < 2)
        {
            return;
        }
        for (int i = nel / 2; i-- > 0;)
        {
            SiftDown(b, i, nel, cmp);
        }
        for (int end = nel; --end > 0;)
        {
            (b[0], b[end]) = (b[end], b[0]);
            SiftDown(b, 0, end, cmp);
        }
    }

    private static void SiftDown<T, TCmp>(Span<T> b, int root, int end, in TCmp cmp)
        where TCmp : struct, IHbComparer<T>
    {
        for (int child; (child = (2 * root) + 1) < end; root = child)
        {
            if (child + 1 < end && cmp.Compare(b[child], b[child + 1]) < 0)
            {
                child++;
            }
            if (cmp.Compare(b[root], b[child]) >= 0)
            {
                break;
            }
            (b[root], b[child]) = (b[child], b[root]);
        }
    }
}
