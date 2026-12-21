using HarfBuzz.OT.Layout;
using HarfBuzz.Subset;
using HarfBuzz.Subset.Layout;
using Estimator = HarfBuzz.Subset.Repacker.ClassDefSizeEstimator;

namespace HarfBuzz.Tests.Upstream.Subset;

/// <summary>
/// Port of src/graph/test-classdef-graph.cc: the repacker's <c>class_def_size_estimator_t</c> against the sizes that
/// <c>ClassDef_serialize</c> / <c>Coverage_serialize</c> really write (including the beyond-64k formats 3 and 4), ClassDef
/// format 3's 24-bit class values, and <c>ClassDef::intersects_class</c>.
/// </summary>
public sealed class ClassDefGraphTests
{
    private static int ActualClassDefSize(List<(uint Gid, uint Klass)> glyphAndClass)
    {
        var s = new Serializer(new byte[100], 100);
        s.StartSerialize();
        LayoutSubset.ClassDefSerialize(s, glyphAndClass);
        s.EndSerialize();
        Assert.False(s.InError);
        return s.CopyBytes().Length;
    }

    private static int ActualCoverageSize(List<uint> glyphs)
    {
        var s = new Serializer(new byte[100], 100);
        s.StartSerialize();
        LayoutSubset.CoverageSerialize(s, glyphs);
        s.EndSerialize();
        Assert.False(s.InError);
        return s.CopyBytes().Length;
    }

    private static List<(uint, uint)> Filter(List<(uint Gid, uint Klass)> map, params uint[] classes) =>
        [.. map.Where(p => classes.Contains(p.Klass)).OrderBy(p => p.Gid)];

    private static void CheckAddClassDefSize(Estimator estimator, List<(uint Gid, uint Klass)> map, uint klass, params uint[] klasses)
    {
        uint result = estimator.AddClassDefSize(klass);
        List<(uint Gid, uint Klass)> filtered = Filter(map, klasses);
        Assert.Equal(ActualClassDefSize(filtered), (int)result);
        Assert.Equal(ActualCoverageSize([.. filtered.Select(p => p.Gid)]), (int)estimator.CoverageSize);
    }

    private static void CheckAddClassDefSize(List<(uint Gid, uint Klass)> list, uint klass)
    {
        var estimator = new Estimator(list);
        uint result = estimator.AddClassDefSize(klass);
        List<(uint Gid, uint Klass)> filtered = Filter(list, klass);
        Assert.Equal(ActualClassDefSize(filtered), (int)result);
        Assert.Equal(ActualCoverageSize([.. filtered.Select(p => p.Gid)]), (int)estimator.CoverageSize);
    }

    [Fact]
    public void ClassAndCoverageSizeEstimates()
    {
        List<(uint, uint)> empty = [];
        CheckAddClassDefSize(empty, 0);
        CheckAddClassDefSize(empty, 1);

        CheckAddClassDefSize([(5, 0)], 0);

        List<(uint, uint)> consecutive = [(4, 0), (5, 0), (6, 1), (7, 1), (8, 2), (9, 2), (10, 2), (11, 2)];
        CheckAddClassDefSize(consecutive, 0);
        CheckAddClassDefSize(consecutive, 1);
        CheckAddClassDefSize(consecutive, 2);

        List<(uint, uint)> nonConsecutive = [(4, 0), (6, 0), (8, 1), (10, 1), (9, 2), (10, 2), (11, 2), (13, 2)];
        CheckAddClassDefSize(nonConsecutive, 0);
        CheckAddClassDefSize(nonConsecutive, 1);
        CheckAddClassDefSize(nonConsecutive, 2);

        List<(uint, uint)> multipleRanges = [(4, 0), (5, 0), (6, 1), (7, 1), (9, 1), (11, 1), (12, 1), (13, 1)];
        CheckAddClassDefSize(multipleRanges, 0);
        CheckAddClassDefSize(multipleRanges, 1);

        // Beyond 64k: 24-bit glyph ids and class values.
        CheckAddClassDefSize([(0x10000, 1), (0x10001, 1)], 1);
        CheckAddClassDefSize([(0x10000, 1), (0x10002, 1)], 1);
        CheckAddClassDefSize([(5, 0x10000)], 0x10000);
    }

    [Fact]
    public void ClassDefFormat3Values()
    {
        byte[] data =
        [
            0x00, 0x00, // padding: offset 0 is the Null object
            0x00, 0x03, // format
            0x00, 0x00, 0x05, // startGlyphID
            0x00, 0x00, 0x02, // glyphCount
            0x00, 0x00, 0x01, // classValue[0]
            0x01, 0x00, 0x00, // classValue[1]
        ];
        Assert.Equal(1u, ClassDef.Get(data, 2, 5));
        Assert.Equal(0x10000u, ClassDef.Get(data, 2, 6));
        var glyphs = new Set();
        glyphs.Add(6);
        Assert.True(ClassDefSet.IntersectsClass(data, 2, glyphs, 0x10000));
    }

    [Fact]
    public void RunningClassAndCoverageSizeEstimates()
    {
        List<(uint, uint)> consecutiveMap = [(1, 1), (2, 1), (3, 1), (4, 1), (5, 2), (6, 3), (7, 3), (8, 3), (9, 3), (10, 3), (11, 3), (12, 3)];
        var estimator1 = new Estimator(consecutiveMap);
        CheckAddClassDefSize(estimator1, consecutiveMap, 1, 1);
        CheckAddClassDefSize(estimator1, consecutiveMap, 2, 1, 2);
        CheckAddClassDefSize(estimator1, consecutiveMap, 2, 1, 2); // adding the same class again
        CheckAddClassDefSize(estimator1, consecutiveMap, 3, 1, 2, 3);
        estimator1.Reset();
        CheckAddClassDefSize(estimator1, consecutiveMap, 2, 2);
        CheckAddClassDefSize(estimator1, consecutiveMap, 3, 2, 3);

        List<(uint, uint)> nonConsecutiveMap = [(1, 1), (2, 1), (3, 1), (4, 1), (6, 2), (8, 2), (9, 3), (10, 3), (11, 3), (12, 3), (13, 3), (14, 3), (15, 3)];
        var estimator2 = new Estimator(nonConsecutiveMap);
        CheckAddClassDefSize(estimator2, nonConsecutiveMap, 1, 1);
        CheckAddClassDefSize(estimator2, nonConsecutiveMap, 2, 1, 2);
        CheckAddClassDefSize(estimator2, nonConsecutiveMap, 3, 1, 2, 3);
        estimator2.Reset();
        CheckAddClassDefSize(estimator2, nonConsecutiveMap, 2, 2);
        CheckAddClassDefSize(estimator2, nonConsecutiveMap, 3, 2, 3);
    }

    [Fact]
    public void RunningClassSizeEstimatesWithLocallyConsecutiveGlyphs()
    {
        List<(uint, uint)> map = [(1, 1), (6, 2), (7, 3)];
        var estimator = new Estimator(map);
        CheckAddClassDefSize(estimator, map, 1, 1);
        CheckAddClassDefSize(estimator, map, 2, 1, 2);
        CheckAddClassDefSize(estimator, map, 3, 1, 2, 3);
        estimator.Reset();
        CheckAddClassDefSize(estimator, map, 2, 2);
        CheckAddClassDefSize(estimator, map, 3, 2, 3);
    }

    [Fact]
    public void RunningCoverageSizeEstimatesWithInterleavedGlyphs()
    {
        List<(uint, uint)> map = [(0, 2), (1, 1), (2, 1), (3, 1), (4, 2), (5, 1), (6, 1), (7, 1), (8, 2), (10, 3)];
        // Class 2 extends and joins the coverage ranges of class 1.
        var estimator = new Estimator(map);
        CheckAddClassDefSize(estimator, map, 1, 1);
        CheckAddClassDefSize(estimator, map, 2, 1, 2);
        CheckAddClassDefSize(estimator, map, 3, 1, 2, 3);
        estimator.Reset();
        CheckAddClassDefSize(estimator, map, 2, 2);
        CheckAddClassDefSize(estimator, map, 1, 1, 2);
    }

    [Fact]
    public void ClassDefIntersectsClass()
    {
        // Range count, then first/last/class for each range: gaps, adjacent ranges, explicit class zero, ranges at gid 0.
        uint[][] cases =
        [
            [0, 0, 0, 0, 0, 0, 0],
            [1, 0, 3, 1, 0, 0, 0],
            [1, 0, 7, 1, 0, 0, 0],
            [2, 0, 1, 1, 4, 5, 2],
            [2, 0, 1, 1, 2, 3, 2],
            [2, 0, 1, 0, 4, 5, 2],
            [2, 1, 2, 1, 4, 5, 2],
        ];
        foreach (uint[] ranges in cases)
        {
            byte[] data = new byte[2 + 16];
            data[3] = 2;
            for (int i = 0; i < 7; i++)
            {
                data[4 + (i * 2)] = (byte)(ranges[i] >> 8);
                data[5 + (i * 2)] = (byte)ranges[i];
            }
            for (uint mask = 0; mask < 256; mask++)
            {
                var glyphs = new Set();
                for (uint g = 0; g < 8; g++)
                {
                    if ((mask & (1u << (int)g)) != 0)
                    {
                        glyphs.Add(g);
                    }
                }
                for (uint klass = 0; klass < 4; klass++)
                {
                    bool expected = false;
                    foreach (uint g in glyphs)
                    {
                        expected |= ClassDef.Get(data, 2, g) == klass;
                    }
                    Assert.Equal(expected, ClassDefSet.IntersectsClass(data, 2, glyphs, klass));
                }
            }
        }
    }
}
