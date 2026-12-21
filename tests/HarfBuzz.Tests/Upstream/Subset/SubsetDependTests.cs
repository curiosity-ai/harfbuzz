// Port of test/api/test-ot-depend.c (hb_subset_depend_*, HB_EXPERIMENTAL_API in 15.2): 16 tests.
#pragma warning disable HBEXP001
using HarfBuzz.Subset.Depend;
using Xunit;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream.Subset;

public sealed class SubsetDependTests
{
    private const uint Invalid = uint.MaxValue;
    private static readonly uint GSUB = T("GSUB");

    private static uint T(string tag) => Tag.Create(tag).Value;

    private static SubsetDepend Depend(string font)
    {
        SubsetDepend? depend = SubsetDepend.FromFaceOrFail(hb_test_open_font_file(font));
        Assert.NotNull(depend);
        return depend;
    }

    /// <summary>
    /// <c>find_dependency</c>: an edge source → target from <paramref name="tableTag"/>; a non-zero
    /// <paramref name="layoutTag"/> filters on it, a zero one receives the found edge's.
    /// </summary>
    private static bool FindDependency(SubsetDepend depend, uint source, uint target, uint tableTag, ref uint layoutTag, out uint ligatureSet)
    {
        uint filter = layoutTag;
        ligatureSet = Invalid;
        foreach (SubsetDependEntry entry in depend.GetEntries(source))
        {
            if (entry.TableTag != tableTag || entry.Dependent != target || (filter != 0 && entry.LayoutTag != filter))
            {
                continue;
            }
            layoutTag = entry.LayoutTag;
            ligatureSet = entry.LigatureSetIndex;
            return true;
        }
        return false;
    }

    private static bool FindDependency(SubsetDepend depend, uint source, uint target, uint tableTag)
    {
        uint none = 0;
        return FindDependency(depend, source, target, tableTag, ref none, out _);
    }

    [Fact]
    public void test_depend_glyf()
    {
        SubsetDepend depend = Depend("fonts/NotoSans-Bold.ttf");
        // glyf composite: Aacute (131) → A (36) and acute (118).
        Assert.True(FindDependency(depend, 131, 36, T("glyf")));
        Assert.True(FindDependency(depend, 131, 118, T("glyf")));
    }

    [Fact]
    public void test_depend_cff()
    {
        SubsetDepend depend = Depend("fonts/cff1_seac.C0.otf");
        // CFF seac: glyph 2 → base (1) and accent (3).
        Assert.True(FindDependency(depend, 2, 1, T("CFF ")));
        Assert.True(FindDependency(depend, 2, 3, T("CFF ")));
    }

    [Fact]
    public void test_depend_colr()
    {
        SubsetDepend depend = Depend("fonts/COLRv0.extents.ttf");
        Assert.True(FindDependency(depend, 13, 10, T("COLR")));

        depend = Depend("fonts/test_glyphs-glyf_colr_1.ttf");
        // A v0 layer, PaintGlyph (format 10), and a PaintGlyph of the base glyph's own outline (not an edge).
        Assert.True(FindDependency(depend, 168, 176, T("COLR")));
        Assert.True(FindDependency(depend, 12, 176, T("COLR")));
        Assert.False(FindDependency(depend, 8, 8, T("COLR")));
    }

    private static bool ColrDependSucceeds(byte[] colr, uint numGlyphs)
    {
        Face face = hb_face_builder_create();
        face.BuilderAddTable(new Tag(T("COLR")), (byte[])colr.Clone());
        hb_face_set_glyph_count(face, numGlyphs);
        return SubsetDepend.FromFaceOrFail(face) is not null;
    }

    [Fact]
    public void test_depend_colr_budget()
    {
        {
            const int NUM_GLYPHS = 2048, LAYERS = 14 + (NUM_GLYPHS * 6);
            var colr = new byte[LAYERS + (NUM_GLYPHS * 4)];
            colr[7] = 14;
            colr[10] = LAYERS >> 8;
            colr[11] = LAYERS & 0xFF;
            colr[12] = NUM_GLYPHS >> 8;
            for (int i = 0; i < NUM_GLYPHS; i++)
            {
                int record = 14 + (i * 6);
                colr[record] = (byte)(i >> 8);
                colr[record + 1] = (byte)(i & 0xFF);
                colr[record + 4] = NUM_GLYPHS >> 8;
            }
            colr[3] = 1;
            Assert.True(ColrDependSucceeds(colr, NUM_GLYPHS));
            colr[2] = NUM_GLYPHS >> 8;
            colr[3] = 0;
            Assert.False(ColrDependSucceeds(colr, NUM_GLYPHS));
        }
        {
            const int NUM_GLYPHS = 64, NUM_PAINTS = 255, BASE_GLYPHS = 34, LAYERS = BASE_GLYPHS + 4 + (NUM_GLYPHS * 6),
                PAINTS = LAYERS + 4 + (NUM_PAINTS * 4);
            var colr = new byte[PAINTS + (NUM_PAINTS * 6)];
            colr[1] = 1;
            colr[17] = BASE_GLYPHS;
            colr[20] = LAYERS >> 8;
            colr[21] = LAYERS & 0xFF;
            for (int i = 0; i < NUM_GLYPHS; i++)
            {
                int record = BASE_GLYPHS + 4 + (i * 6);
                colr[record + 1] = (byte)i;
                colr[record + 4] = (PAINTS - BASE_GLYPHS) >> 8;
                colr[record + 5] = (PAINTS - BASE_GLYPHS) & 0xFF;
            }
            colr[LAYERS + 3] = NUM_PAINTS;
            for (int i = 0; i < NUM_PAINTS; i++)
            {
                int offset = PAINTS - LAYERS + (i * 6);
                colr[LAYERS + 4 + (i * 4) + 2] = (byte)(offset >> 8);
                colr[LAYERS + 4 + (i * 4) + 3] = (byte)(offset & 0xFF);
                colr[PAINTS + (i * 6)] = 1;
                colr[PAINTS + (i * 6) + 1] = NUM_PAINTS;
            }
            colr[BASE_GLYPHS + 3] = 1;
            Assert.True(ColrDependSucceeds(colr, NUM_GLYPHS));
            colr[BASE_GLYPHS + 3] = NUM_GLYPHS;
            Assert.False(ColrDependSucceeds(colr, NUM_GLYPHS));
        }
    }

    [Fact]
    public void test_depend_math()
    {
        SubsetDepend depend = Depend("fonts/MathTestFontFull.otf");
        // arrowup (31) → its size variant uni2191_size2 (68) and assembly parts bottom (62) and vertical (64).
        Assert.True(FindDependency(depend, 31, 68, T("MATH")));
        Assert.True(FindDependency(depend, 31, 62, T("MATH")));
        Assert.True(FindDependency(depend, 31, 64, T("MATH")));
    }

    [Fact]
    public void test_depend_gsub_formats()
    {
        uint layoutTag = 0;
        SubsetDepend source = Depend("fonts/SourceSansPro-Regular.otf");
        // AlternateSubst: A (2) → A.sc (1217).
        Assert.True(FindDependency(source, 2, 1217, GSUB));
        // LigatureSubst: uni0302 (1829) → uni03020300 (1910), with the ligature's glyphs as its set.
        Assert.True(FindDependency(source, 1829, 1910, GSUB, ref layoutTag, out uint ligatureSet));
        Assert.NotEqual(Invalid, ligatureSet);
        var ligSet = new Set();
        Assert.True(source.LookupSet(ligatureSet, ligSet));
        Assert.True(ligSet.Has(1823));
        Assert.True(ligSet.Has(1829));

        SubsetDepend qahiri = Depend("fonts/Qahiri-Regular.ttf");
        Assert.True(FindDependency(qahiri, 47, 463, GSUB)); // ReverseChainSingleSubst
        Assert.True(FindDependency(qahiri, 53, 52, GSUB)); // ContextSubst format 3 → SingleSubst
        Assert.True(FindDependency(qahiri, 159, 162, GSUB)); // ChainContextSubst format 1 → SingleSubst
        Assert.True(FindDependency(qahiri, 154, 155, GSUB)); // the same lookup called twice
        Assert.True(FindDependency(qahiri, 47, 51, GSUB)); // multiple subtables (lookup 28 → 3)
        Assert.True(FindDependency(qahiri, 212, 220, GSUB)); // the same lookup twice in a context

        SubsetDepend notoSans = Depend("fonts/NotoSans-Bold.ttf");
        // ContextSubst format 1 → LigatureSubst: uni092C (3893) → baprehalfdeva (4156) under half.
        layoutTag = T("half");
        Assert.True(FindDependency(notoSans, 3893, 4156, GSUB, ref layoutTag, out _));
        // Sequential accumulation: uni093C (3948) → rrvocalicvowelsignnuktaleftdeva (4017) under blws.
        layoutTag = T("blws");
        Assert.True(FindDependency(notoSans, 3948, 4017, GSUB, ref layoutTag, out ligatureSet));
        Assert.NotEqual(Invalid, ligatureSet);
        ligSet = new Set();
        Assert.True(notoSans.LookupSet(ligatureSet, ligSet));
        Assert.True(ligSet.Has(3969));

        SubsetDepend context = Depend("fonts/ContextFormat2-Depend-Test.ttf");
        Assert.True(FindDependency(context, 252, 255, GSUB)); // ContextSubst format 2 → MultipleSubst
        Assert.True(FindDependency(context, 281, 282, GSUB)); // ChainContextSubst format 2 → SingleSubst
        Assert.False(FindDependency(context, 416, 268, GSUB)); // contextual filtering

        source = Depend("fonts/SourceSansPro-Regular.otf");
        // ChainContextSubst format 3 → MultipleSubst: Ecircumflex (92) → E (6) under ccmp.
        layoutTag = T("ccmp");
        Assert.True(FindDependency(source, 92, 6, GSUB, ref layoutTag, out _));
    }

    [Fact]
    public void test_depend_varc()
    {
        SubsetDepend depend = Depend("fonts/varc-ac00-ac01.ttf");
        Assert.True(FindDependency(depend, 1, 3, T("VARC")));
        Assert.True(FindDependency(depend, 1, 5, T("VARC")));
    }

    /// <summary>Big-endian writer (<c>PUT16</c>, <c>PUT24</c>, <c>PUT32</c>).</summary>
    private sealed class W
    {
        public readonly List<byte> B = [];

        public W P16(uint v)
        {
            B.Add((byte)(v >> 8));
            B.Add((byte)v);
            return this;
        }

        public W P24(uint v)
        {
            B.Add((byte)(v >> 16));
            return P16(v);
        }

        public W P32(uint v) => P16(v >> 16).P16(v);

        public W Raw(string s)
        {
            foreach (char ch in s) B.Add((byte)ch);
            return this;
        }
    }

    private static Face CreateFeatureVariationsFace(uint numFeatures, uint numRecords, uint numSubstitutions)
    {
        uint lookupListOffset = 14;
        uint scriptListOffset = lookupListOffset + 6 + (2 * 20);
        uint featureListOffset = scriptListOffset + 18 + ((numFeatures - 1) * 2);
        uint variationsOffset = featureListOffset + 2 + (numFeatures * 6) + 4;
        uint substitutionsSize = 6 + (numSubstitutions * 6);
        uint gsubSize = variationsOffset + 8 + (numRecords * 8) + substitutionsSize + (2 * 6);
        var p = new W();
        p.P16(1).P16(1).P16(scriptListOffset).P16(featureListOffset).P16(lookupListOffset).P32(variationsOffset);
        p.P16(2).P16(6).P16(6 + 20);
        for (uint i = 0; i < 2; i++)
        {
            p.P16(1).P16(0).P16(1).P16(8);
            p.P16(1).P16(6).P16(1);
            p.P16(1).P16(1).P16(1 + (2 * i));
        }
        p.P16(1).P32(T("DFLT")).P16(8);
        p.P16(4).P16(0);
        p.P16(0).P16(0xFFFF).P16(numFeatures - 1);
        for (uint i = 0; i < numFeatures - 1; i++) p.P16(i);
        p.P16(numFeatures);
        for (uint i = 0; i < numFeatures; i++) p.P32(i != 0 ? T("bbbb") : T("aaaa")).P16(2 + (numFeatures * 6));
        p.P16(0).P16(0);
        p.P16(1).P16(0).P32(numRecords);
        for (uint i = 0; i < numRecords; i++) p.P32(0).P32(8 + (numRecords * 8));
        p.P16(1).P16(0).P16(numSubstitutions);
        p.P16(0).P32(substitutionsSize);
        p.P16(numFeatures - 1).P32(substitutionsSize + 6);
        for (uint i = 2; i < numSubstitutions; i++) p.P16(0xFFFF).P32(0);
        for (uint i = 0; i < 2; i++) p.P16(0).P16(1).P16(i);
        Assert.Equal((int)gsubSize, p.B.Count);
        Face face = hb_face_builder_create();
        Assert.True(face.BuilderAddTable(new Tag(GSUB), p.B.ToArray()));
        Assert.True(face.BuilderAddTable(new Tag(T("maxp")), new byte[] { 0x00, 0x00, 0x50, 0x00, 0x00, 0x05 }));
        return face;
    }

    [Fact]
    public void test_depend_feature_variations()
    {
        SubsetDepend? depend = SubsetDepend.FromFaceOrFail(CreateFeatureVariationsFace(8000, 40000, 90));
        Assert.NotNull(depend);
        uint tag = T("aaaa");
        Assert.True(FindDependency(depend, 1, 2, GSUB, ref tag, out _));
        tag = T("bbbb");
        Assert.False(FindDependency(depend, 1, 2, GSUB, ref tag, out _));
        Assert.False(FindDependency(depend, 3, 4, GSUB));
    }

    [Fact]
    public void test_depend_gsub_recursion_limit() =>
        Assert.Null(SubsetDepend.FromFaceOrFail(hb_test_open_font_file("../fuzzing/fonts/gsub-context-lookup-permutations.ttf")));

    [Fact]
    public void test_depend_context_format6()
    {
        SubsetDepend depend = Depend("fonts/context-format6.ttf");
        Assert.True(FindDependency(depend, 2, 3, GSUB));
    }

    private static Face CreateChainContextFace(uint numGlyphs, uint numCoverages, uint lastGlyph)
    {
        uint coveragesOffset = 12 + (numCoverages * 2);
        uint gsubSize = 10 + 20 + 14 + 12 + coveragesOffset + 6 + (numCoverages * 14);
        var p = new W();
        p.P16(1).P16(0).P16(10).P16(10 + 20).P16(10 + 20 + 14);
        p.P16(1).Raw("DFLT").P16(8);
        p.P16(4).P16(0);
        p.P16(0).P16(0xFFFF).P16(1).P16(0);
        p.P16(1).Raw("test").P16(8);
        p.P16(0).P16(1).P16(0);
        p.P16(1).P16(4);
        p.P16(6).P16(0).P16(1).P16(8);
        p.P16(3);
        p.P16(numCoverages);
        for (uint i = 0; i < numCoverages; i++) p.P16(coveragesOffset + 6 + (i * 14));
        p.P16(1).P16(coveragesOffset);
        p.P16(0);
        p.P16(0);
        p.P16(1).P16(1).P16(1);
        for (uint i = 0; i < numCoverages; i++)
        {
            p.P16(4).P24(1);
            p.P24(i).P24(lastGlyph - i).P24(0);
        }
        Assert.Equal((int)gsubSize, p.B.Count);
        Face face = hb_face_builder_create();
        Assert.True(face.BuilderAddTable(new Tag(GSUB), p.B.ToArray()));
        hb_face_set_glyph_count(face, numGlyphs);
        return face;
    }

    [Fact]
    public void test_depend_gsub_context_set_glyphs()
    {
        SubsetDepend? depend = SubsetDepend.FromFaceOrFail(CreateChainContextFace(1000, 4, 0xFFFFFF));
        Assert.NotNull(depend);
        var set = new Set();
        uint numSets = 0;
        for (uint index = 0; depend.LookupSet(index, set); index++)
        {
            foreach (uint g in set)
            {
                if ((g & 0x80000000u) == 0)
                {
                    Assert.True(g < 1000);
                }
            }
            numSets++;
        }
        Assert.True(numSets >= 4);
        Assert.True(depend.LookupSet(0, set));
        Assert.Equal(1000u, set.Population);
        Assert.Equal(999u, set.Max);
    }

    [Fact]
    public void test_depend_gsub_set_budget() => Assert.Null(SubsetDepend.FromFaceOrFail(CreateChainContextFace(1000, 600, 0xFFFFFF)));

    private static Face CreateFanoutFace(uint coveredGlyphs, uint alternates, uint features)
    {
        uint scriptListLen = 18 + (2 * features);
        uint featureListLen = 8 + (6 * features);
        var g = new W();
        g.P16(1).P16(0).P16(10).P16(10 + scriptListLen).P16(10 + scriptListLen + featureListLen);
        g.P16(1).Raw("DFLT").P16(8).P16(4).P16(0).P16(0).P16(0xFFFF).P16(features);
        for (uint i = 0; i < features; i++) g.P16(i);
        g.P16(features);
        for (uint i = 0; i < features; i++)
        {
            g.B.AddRange([(byte)'f', (byte)('0' + (i / 100 % 10)), (byte)('0' + (i / 10 % 10)), (byte)('0' + (i % 10))]);
            g.P16(2 + (6 * features));
        }
        g.P16(0).P16(1).P16(0);
        g.P16(1).P16(4).P16(3).P16(0).P16(1).P16(8).P16(1).P16(6 + (2 * coveredGlyphs)).P16(coveredGlyphs);
        for (uint i = 0; i < coveredGlyphs; i++) g.P16(6 + (2 * coveredGlyphs) + 10);
        g.P16(2).P16(1).P16(1).P16(coveredGlyphs).P16(0).P16(alternates);
        for (uint i = 1; i <= alternates; i++) g.P16(i);
        var maxp = new W().P16(0).P16(0x5000).P16(Math.Max(coveredGlyphs, alternates) + 1);
        Face face = hb_face_builder_create();
        face.BuilderAddTable(new Tag(GSUB), g.B.ToArray());
        face.BuilderAddTable(new Tag(T("maxp")), maxp.B.ToArray());
        return face;
    }

    [Fact]
    public void test_depend_edge_limit()
    {
        SubsetDepend? depend = SubsetDepend.FromFaceOrFail(CreateFanoutFace(16, 16, 4));
        Assert.NotNull(depend);
        Assert.Equal(16 * 4, depend.GetEntryCount(16));
        uint layoutTag = T("f003");
        Assert.True(FindDependency(depend, 16, 1, GSUB, ref layoutTag, out _));
    }

    private static Face CreateGsubFace(uint numSubsts, uint numFeatures, uint tagStep)
    {
        uint scriptListSize = 18 + (numFeatures * 2);
        uint featureListSize = 2 + (numFeatures * 6) + 6;
        uint gsubSize = 10 + scriptListSize + featureListSize + 28;
        var p = new W();
        p.P16(1).P16(0).P16(10).P16(10 + scriptListSize).P16(10 + scriptListSize + featureListSize);
        p.P16(1).P32(T("DFLT")).P16(8).P16(4).P16(0).P16(0).P16(0xFFFF).P16(numFeatures);
        for (uint i = 0; i < numFeatures; i++) p.P16(i);
        p.P16(numFeatures);
        for (uint i = 0; i < numFeatures; i++) p.P32(1 + (i * tagStep)).P16(2 + (numFeatures * 6));
        p.P16(0).P16(1).P16(0);
        p.P16(1).P16(4).P16(1).P16(0).P16(1).P16(8).P16(1).P16(6).P16(1).P16(2).P16(1).P16(1).P16(numSubsts).P16(0);
        Assert.Equal((int)gsubSize, p.B.Count);
        Face face = hb_face_builder_create();
        Assert.True(face.BuilderAddTable(new Tag(GSUB), p.B.ToArray()));
        Assert.True(face.BuilderAddTable(new Tag(T("maxp")), new W().P16(0).P16(0x5000).P16(numSubsts + 2).B.ToArray()));
        return face;
    }

    [Fact]
    public void test_depend_gsub_high_bit_tags()
    {
        SubsetDepend? depend = SubsetDepend.FromFaceOrFail(CreateGsubFace(64, 2048, 1u << 20));
        Assert.NotNull(depend);
        uint tag = 1 + (2047u << 20);
        Assert.Equal(2048, depend.GetEntryCount(64));
        Assert.True(FindDependency(depend, 64, 65, GSUB, ref tag, out _));
    }

    [Fact]
    public void test_depend_lookup_glyph_null_array()
    {
        SubsetDepend depend = Depend("fonts/NotoSans-Bold.ttf");
        int total = depend.LookupGlyph(131, 0, default, out int count);
        Assert.True(total > 0);
        Assert.Equal(0, count);
        var entries = new SubsetDependEntry[total];
        Assert.Equal(total, depend.LookupGlyph(131, total, entries, out count));
        Assert.Equal(0, count);
        Assert.Equal(total, depend.LookupGlyph(131, 0, entries.AsSpan(0, 0), out count));
        Assert.Equal(0, count);
        Assert.Equal(0, depend.LookupGlyph(0xFFFFFFu, 0, entries, out count));
        Assert.Equal(0, count);
    }

    private static bool HasContextDependency(SubsetDepend depend, uint source, uint target, uint layoutTag, uint ctxA, uint ctxB)
    {
        var set = new Set();
        var sub = new Set();
        foreach (SubsetDependEntry entry in depend.GetEntries(source))
        {
            if (entry.TableTag != GSUB || entry.Dependent != target || entry.LayoutTag != layoutTag || entry.ContextSetIndex == Invalid)
            {
                continue;
            }
            set.Clear();
            if (!depend.LookupSet(entry.ContextSetIndex, set))
            {
                continue;
            }
            bool hasA = set.Has(ctxA), hasB = set.Has(ctxB);
            foreach (uint elem in set)
            {
                if ((elem & SubsetDepend.ContextSetFlag) == 0)
                {
                    continue;
                }
                sub.Clear();
                if (!depend.LookupSet(elem & 0x7FFFFFFFu, sub))
                {
                    continue;
                }
                hasA |= sub.Has(ctxA);
                hasB |= sub.Has(ctxB);
            }
            if (hasA && hasB)
            {
                return true;
            }
        }
        return false;
    }

    [Fact]
    public void test_depend_chain_context_format2_shared_rule()
    {
        SubsetDepend depend = Depend("fonts/NotoSansSogdian-Regular.subset.ttf");
        uint calt = T("calt");
        Assert.True(HasContextDependency(depend, 8, 20, calt, 4, 5));
        Assert.True(HasContextDependency(depend, 9, 19, calt, 4, 5));
        Assert.True(HasContextDependency(depend, 8, 20, calt, 10, 11));
        Assert.True(HasContextDependency(depend, 9, 19, calt, 10, 11));
    }

    // Beyond test-ot-depend.c: a charstring that cannot end in seac (_cff1_charstring_may_end_in_seac) is not
    // interpreted, so the seac this fuzzer font hides after its endchar is no edge (as in 15.2).
    [Fact]
    public void CffSeacNeedsTrailingEndchar()
    {
        SubsetDepend depend = Depend("../fuzzing/fonts/clusterfuzz-testcase-minimized-hb-subset-fuzzer-5707809174585344");
        Assert.False(FindDependency(depend, 810, 588, T("CFF ")));
    }
}
