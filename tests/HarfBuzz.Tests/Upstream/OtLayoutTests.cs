// Port of test/api/test-ot-layout.c (HarfBuzz builds with beyond-64k support unless HB_MINI, so the GDEF 1.4
// and ContextFormat4 cases run). Not ported: test_ot_layout_gdef_unsupported_version (an mmap guard page test
// of C reads past a table).
using static HarfBuzz.Tests.Upstream.ApiFonts;

namespace HarfBuzz.Tests.Upstream;

public sealed class OtLayoutTests
{
    private static readonly Tag Gsub = Tags.Gsub, Gpos = Tags.Gpos;

    private static uint[] All(Func<int, Span<Tag>, (int Total, int Count)> get, int expectedTotal)
    {
        var r = new List<uint>();
        var buf = new Tag[255];
        int offset = 0, count = buf.Length;
        while (count == buf.Length)
        {
            (int total, count) = get(offset, buf);
            Assert.Equal(expectedTotal, total);
            offset += count;
            r.AddRange(buf.Take(count).Select(t => t.Value));
        }
        return [.. r];
    }

    [Fact]
    public void test_ot_layout_gdef_1_4_offset2()
    {
        byte[] gdef =
        [
            0x00, 0x01, 0x00, 0x04, // version 1.4
            0x00, 0x26, // glyphClassDefOffset
            0x00, 0x00, // attachListOffset
            0x00, 0x00, // ligCaretListOffset
            0x00, 0x00, // markAttachClassDefOffset
            0x00, 0x00, // markGlyphSetsDefOffset
            0x00, 0x00, 0x00, 0x00, // itemVarStoreOffset
            0x00, 0x00, 0x00, 0x2E, // glyphClassDefOffset2
            0x00, 0x00, 0x00, 0x00, // attachListOffset2
            0x00, 0x00, 0x00, 0x00, // ligCaretListOffset2
            0x00, 0x00, 0x00, 0x00, // markAttachClassDefOffset2
            0x00, 0x00, 0x00, 0x00, // markGlyphSetsDefOffset2
            0x00, 0x01, 0x00, 0x05, // legacy ClassDef format 1, glyph 5
            0x00, 0x01, 0x00, 0x01, // one glyph in class 1
            0x00, 0x01, 0x00, 0x05, // ClassDef2 format 1, glyph 5
            0x00, 0x01, 0x00, 0x03, // one glyph in class 3
        ];
        Face face = HarfBuzz.Face.CreateBuilder();
        Assert.True(face.BuilderAddTable(Tags.Gdef, gdef));
        Assert.True(OtLayoutInfo.HasGlyphClasses(face));
        Assert.Equal(GlyphClass.Mark, OtLayoutInfo.GetGlyphClass(face, 5));
    }

    [Fact]
    public void test_ot_layout_lookups_substitute_closure_context_format4()
    {
        // Lookup 0 is a SequenceContextFormat4 (24-bit glyph ids) with the single rule "1 2", applying lookup 1 at
        // position 1. Lookup 1 is a SingleSubst 2 -> 3. Closing over {1, 2} must add glyph 3.
        byte[] gsub =
        [
            0x00, 0x01, 0x00, 0x00, // version 1.0
            0x00, 0x0A, // scriptListOffset
            0x00, 0x0C, // featureListOffset
            0x00, 0x0E, // lookupListOffset
            0x00, 0x00, // ScriptList: no scripts
            0x00, 0x00, // FeatureList: no features
            0x00, 0x02, 0x00, 0x06, 0x00, 0x2F, // LookupList: two lookups
            0x00, 0x05, 0x00, 0x00, 0x00, 0x01, 0x00, 0x08, // Lookup 0: type 5, one subtable
            0x00, 0x04, // SequenceContextFormat4
            0x00, 0x00, 0x00, 0x0C, // coverageOffset
            0x00, 0x00, 0x01, // ruleSetCount
            0x00, 0x00, 0x12, // ruleSetOffsets[0]
            0x00, 0x01, 0x00, 0x01, 0x00, 0x01, // Coverage format 1, glyph 1
            0x00, 0x01, 0x00, 0x04, // RuleSet: one rule
            0x00, 0x02, 0x00, 0x01, // Rule: inputCount 2, lookupCount 1
            0x00, 0x00, 0x02, // input[1] = glyph 2
            0x00, 0x01, 0x00, 0x01, // LookupRecord: sequenceIndex 1, lookup 1
            0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x00, 0x08, // Lookup 1: type 1, one subtable
            0x00, 0x01, 0x00, 0x06, 0x00, 0x01, // SingleSubstFormat1, delta +1
            0x00, 0x01, 0x00, 0x01, 0x00, 0x02, // Coverage format 1, glyph 2
        ];
        byte[] maxp = [0x00, 0x00, 0x50, 0x00, 0x00, 0x04]; // version 0.5, 4 glyphs
        Face face = HarfBuzz.Face.CreateBuilder();
        Assert.True(face.BuilderAddTable(Gsub, gsub));
        Assert.True(face.BuilderAddTable(Tag.Create("maxp"), maxp));
        var lookups = new Set();
        lookups.Add(0);
        var glyphs = new Set();
        glyphs.Add(1);
        glyphs.Add(2);
        OtLayoutInfo.LookupsSubstituteClosure(face, lookups, glyphs);
        Assert.True(glyphs.Has(3));
        Assert.Equal(3u, glyphs.Population);
    }

    [Fact]
    public void test_ot_layout_table_get_script_tags()
    {
        Face face = Face("fonts/NotoNastaliqUrdu-Regular.ttf");
        uint[] gsub = All((o, b) => (OtLayoutInfo.GetScriptTags(face, Gsub, o, b, out int c), c), 3);
        Assert.Equal([T("arab"), T("dflt"), T("latn")], gsub);
        uint[] gpos = All((o, b) => (OtLayoutInfo.GetScriptTags(face, Gpos, o, b, out int c), c), 1);
        Assert.Equal([T("arab")], gpos);
    }

    [Fact]
    public void test_ot_layout_table_find_script()
    {
        Face face = Face("fonts/NotoNastaliqUrdu-Regular.ttf");
        Assert.True(OtLayoutInfo.TableFindScript(face, Gsub, "arab", out int index));
        Assert.Equal(0, index);
        Assert.True(OtLayoutInfo.TableFindScript(face, Gsub, "dflt", out index));
        Assert.Equal(1, index);
        Assert.True(OtLayoutInfo.TableFindScript(face, Gsub, "latn", out index));
        Assert.Equal(2, index);
        Assert.True(OtLayoutInfo.TableFindScript(face, Gpos, "arab", out index));
        Assert.Equal(0, index);
        Assert.False(OtLayoutInfo.TableFindScript(face, Gpos, "dflt", out index));
        Assert.Equal(0xFFFF, index);
        Assert.False(OtLayoutInfo.TableFindScript(face, Gpos, "latn", out index));
        Assert.Equal(0xFFFF, index);
    }

    [Fact]
    public void test_ot_layout_table_get_feature_tags()
    {
        Face face = Face("fonts/NotoNastaliqUrdu-Regular.ttf");
        uint[] gsub = All((o, b) => (OtLayoutInfo.GetFeatureTags(face, Gsub, o, b, out int c), c), 14);
        Assert.Equal(14, gsub.Length);
        Assert.Equal(T("ccmp"), gsub[0]);
        Assert.Equal(T("isol"), gsub[10]);
        Assert.Equal(T("rlig"), gsub[13]);
        uint[] gpos = All((o, b) => (OtLayoutInfo.GetFeatureTags(face, Gpos, o, b, out int c), c), 3);
        Assert.Equal([T("curs"), T("mark"), T("mkmk")], gpos);
    }

    [Fact]
    public void test_ot_layout_script_get_language_tags()
    {
        Face face = Face("fonts/Estedad-VF.ttf");
        Assert.Equal([T("FAR "), T("KUR ")], All((o, b) => (OtLayoutInfo.GetLanguageTags(face, Gsub, 0, o, b, out int c), c), 2));
        Assert.Equal([T("FAR "), T("KUR ")], All((o, b) => (OtLayoutInfo.GetLanguageTags(face, Gpos, 1, o, b, out int c), c), 2));
    }

    [Fact]
    public void test_ot_layout_language_get_feature_tags()
    {
        Face face = Face("fonts/Estedad-VF.ttf");
        Assert.Equal([T("calt"), T("fina"), T("init"), T("liga"), T("medi"), T("rlig")],
            All((o, b) => (OtLayoutInfo.GetFeatureTags(face, Gsub, 0, 0, o, b, out int c), c), 6));
        Assert.Equal([T("kern"), T("mark"), T("mkmk")],
            All((o, b) => (OtLayoutInfo.GetFeatureTags(face, Gpos, 1, 0, o, b, out int c), c), 3));
    }

    private sealed class Writer(int size)
    {
        public readonly byte[] Data = new byte[size];
        public int P;

        public void U16(uint v)
        {
            Data[P++] = (byte)(v >> 8);
            Data[P++] = (byte)v;
        }
    }

    [Fact]
    public void test_ot_layout_lookups_substitute_closure_budget()
    {
        const uint CHAINS = 1000, STRIDE = 56, SETS = 9000, COMPS = 64;
        const uint firstChain = 1;
        const uint firstComp = firstChain + (CHAINS * STRIDE);
        const uint ligGlyph = firstComp + SETS;
        const uint lookupCount = 2 + CHAINS;
        const uint singleSize = 8 + 6 + 4 + (6 * CHAINS);
        const uint ligatureSize = 8 + 6 + (2 * SETS) + 10 + 10 + 4 + (2 * (COMPS - 1));
        const uint contextSize = 8 + 16 + 10;
        const uint lookupList = 14;
        const uint tableSize = lookupList + 2 + (2 * lookupCount) + singleSize + ligatureSize + (CHAINS * contextSize);
        const uint gsubSize = tableSize + 32768;
        var p = new Writer((int)gsubSize);

        p.U16(1); p.U16(0);
        p.U16(10); p.U16(12); p.U16(lookupList);
        p.U16(0);
        p.U16(0);
        p.U16(lookupCount);
        uint lookup = 2 + (2 * lookupCount);
        p.U16(lookup); lookup += singleSize;
        p.U16(lookup); lookup += ligatureSize;
        for (uint i = 0; i < CHAINS; i++)
        {
            p.U16(lookup); lookup += contextSize;
        }

        p.U16(1); p.U16(0); p.U16(1); p.U16(8);
        p.U16(1); p.U16(6); p.U16(2);
        p.U16(2); p.U16(CHAINS);
        for (uint i = 0; i < CHAINS; i++)
        {
            uint start = firstChain + (i * STRIDE);
            p.U16(start); p.U16(start + STRIDE - 4); p.U16(i * (STRIDE - 3));
        }

        p.U16(4); p.U16(0); p.U16(1); p.U16(8);
        p.U16(1); p.U16(6 + (2 * SETS)); p.U16(SETS);
        for (uint i = 0; i < SETS; i++)
        {
            p.U16(6 + (2 * SETS) + 10);
        }
        p.U16(2); p.U16(1);
        p.U16(firstComp); p.U16(firstComp + SETS - 1); p.U16(0);
        p.U16(4);
        for (uint i = 0; i < 4; i++)
        {
            p.U16(10);
        }
        p.U16(ligGlyph); p.U16(COMPS);
        for (uint i = 1; i < COMPS; i++)
        {
            p.U16(firstComp + i);
        }

        for (uint i = 0; i < CHAINS; i++)
        {
            uint start = firstChain + (i * STRIDE);
            p.U16(5); p.U16(0); p.U16(1); p.U16(8);
            p.U16(3); p.U16(1); p.U16(2); p.U16(16);
            p.U16(0); p.U16(0);
            p.U16(0); p.U16(1);
            p.U16(2); p.U16(1);
            p.U16(start); p.U16(start + STRIDE - 1); p.U16(0);
        }
        Assert.Equal((int)tableSize, p.P);

        Face face = Face.CreateBuilder();
        Assert.True(face.BuilderAddTable(Gsub, p.Data));
        face.SetGlyphCount((int)ligGlyph + 1);
        Assert.Equal((int)lookupCount, OtLayoutInfo.GetLookupCount(face, Gsub));

        var glyphs = new Set();
        for (uint i = 0; i < CHAINS; i++)
        {
            glyphs.Add(firstChain + (i * STRIDE));
        }
        glyphs.AddRange(firstComp, firstComp + SETS - 1);

        OtLayoutInfo.LookupsSubstituteClosure(face, null, glyphs);

        for (uint i = 0; i < CHAINS; i++)
        {
            Assert.True(glyphs.Has(firstChain + (i * STRIDE) + 2));
        }
        Assert.True(glyphs.Has(ligGlyph));
    }

    [Fact]
    public void test_ot_layout_collect_lookup_variations()
    {
        Face face = Face("../shape/data/in-house/fonts/4e9f0bc6a8f25b5fd3547bbc17423ce8cedb915f.ttf");
        var lookups = new Set();
        OtLayoutInfo.CollectLookups(face, Gsub, null, null, ["liga"], lookups);
        Assert.Equal(4u, lookups.Population);
        Assert.True(lookups.Has(0));
        Assert.True(lookups.Has(1));
        Assert.True(lookups.Has(2));
        Assert.True(lookups.Has(5));

        lookups.Clear();
        OtLayoutInfo.CollectLookups(face, Gpos, null, null, ["kern"], lookups);
        Assert.Equal(2u, lookups.Population);
        Assert.True(lookups.Has(0));
        Assert.True(lookups.Has(1));
    }

    [Fact]
    public void test_ot_layout_get_extender_glyphs()
    {
        Face face = Face("fonts/jstf.ttf");
        Assert.Equal(5, OtLayoutInfo.GetExtenderGlyphs(face, Script.Arabic, Language.Invalid, 0, [], out _));
        {
            uint[] buffer = new uint[2];
            int offset = 0, size = 2;
            while (size == 2)
            {
                buffer[0] = buffer[1] = uint.MaxValue;
                OtLayoutInfo.GetExtenderGlyphs(face, Script.Arabic, Language.Invalid, offset, buffer, out size);
                offset += size;
            }
            Assert.Equal(6u, buffer[0]);
            Assert.Equal(uint.MaxValue, buffer[1]);
        }
        {
            uint[] buffer = new uint[6];
            buffer[5] = uint.MaxValue;
            OtLayoutInfo.GetExtenderGlyphs(face, Script.Arabic, Language.Invalid, 0, buffer, out _);
            Assert.Equal([2u, 3, 4, 5, 6, uint.MaxValue], buffer);
        }
        Assert.Equal(5, OtLayoutInfo.GetExtenderGlyphs(face, Script.Arabic, Language.FromString("fa"), 0, [], out _));
        Assert.Equal(0, OtLayoutInfo.GetExtenderGlyphs(face, Script.Bengali, Language.Invalid, 0, [], out _));
        {
            uint[] glyph = [uint.MaxValue];
            Assert.Equal(5, OtLayoutInfo.GetExtenderGlyphs(face, Script.Arabic, Language.Invalid, 5, glyph, out int count));
            Assert.Equal(0, count);
            Assert.Equal(uint.MaxValue, glyph[0]);
            Assert.Equal(5, OtLayoutInfo.GetExtenderGlyphs(face, Script.Arabic, Language.Invalid, 6, glyph, out count));
            Assert.Equal(0, count);
            Assert.Equal(0, OtLayoutInfo.GetExtenderGlyphs(face, Script.Bengali, Language.Invalid, 0, glyph, out count));
            Assert.Equal(0, count);
            Assert.Equal(0, OtLayoutInfo.GetExtenderGlyphs(new Face(ReadOnlyMemory<byte>.Empty), Script.Arabic, Language.Invalid, 0, glyph, out count));
            Assert.Equal(0, count);
            Assert.Equal(uint.MaxValue, glyph[0]);
        }
    }

    [Fact]
    public void test_ot_layout_gpos_mark_base_rescan_budget()
    {
        const int LookupRecords = 20, Marks = 32768;
        byte[] gdef = [0x00, 0x01, 0x00, 0x00, 0x00, 0x0C, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x02, 0x00, 0x01, 0x00, 0x03];
        byte[] cmap = [0x00, 0x00, 0x00, 0x01, 0x00, 0x03, 0x00, 0x0A, 0x00, 0x00, 0x00, 0x0C, 0x00, 0x0C, 0x00, 0x00, 0x00, 0x00, 0x00, 0x1C,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x6D, 0x00, 0x00, 0x00, 0x6D, 0x00, 0x00, 0x00, 0x02];
        byte[] maxp = [0x00, 0x00, 0x50, 0x00, 0x00, 0x03];
        byte[] head =
        [
            0x00, 0x01, 0x00, 0x00, 0x00, 0x0A, 0x00, 0x1E, 0x00, 0x2C,
            0x00, 0x01, (byte)'D', (byte)'F', (byte)'L', (byte)'T', 0x00, 0x08,
            0x00, 0x04, 0x00, 0x00,
            0x00, 0x00, 0xFF, 0xFF, 0x00, 0x01, 0x00, 0x00,
            0x00, 0x01, (byte)'m', (byte)'a', (byte)'r', (byte)'k', 0x00, 0x08,
            0x00, 0x00, 0x00, 0x01, 0x00, 0x00,
            0x00, 0x02, 0x00, 0x06, 0x00, 0x6E,
            0x00, 0x07, 0x00, 0x00, 0x00, 0x01, 0x00, 0x08,
            0x00, 0x03, 0x00, 0x02, 0x00, LookupRecords, 0x00, 0x5A, 0x00, 0x5A,
        ];
        byte[] tail =
        [
            0x00, 0x01, 0x00, 0x01, 0x00, 0x02,
            0x00, 0x04, 0x00, 0x00, 0x00, 0x01, 0x00, 0x08,
            0x00, 0x01, 0x00, 0x0C, 0x00, 0x12, 0x00, 0x01, 0x00, 0x18, 0x00, 0x24,
            0x00, 0x01, 0x00, 0x01, 0x00, 0x02,
            0x00, 0x01, 0x00, 0x01, 0x00, 0x01,
            0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x01, 0x00, 0x04, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00,
        ];
        byte[] gpos = new byte[head.Length + (4 * LookupRecords) + tail.Length];
        head.CopyTo(gpos, 0);
        tail.CopyTo(gpos, head.Length + (4 * LookupRecords));
        for (int outOfOrder = 0; outOfOrder < 2; outOfOrder++)
        {
            for (int i = 0; i < LookupRecords; i++)
            {
                int r = head.Length + (4 * i);
                gpos[r] = 0;
                gpos[r + 1] = (byte)(outOfOrder != 0 ? i & 1 : i >= LookupRecords / 2 ? 1 : 0);
                gpos[r + 2] = 0;
                gpos[r + 3] = 1;
            }
            Face face = Face.CreateBuilder();
            Assert.True(face.BuilderAddTable("GDEF", gdef));
            Assert.True(face.BuilderAddTable(Gpos, (byte[])gpos.Clone()));
            Assert.True(face.BuilderAddTable("cmap", cmap));
            Assert.True(face.BuilderAddTable("maxp", maxp));
            var font = new Font(face);
            var buffer = new Buffer();
            for (uint i = 0; i < Marks; i++)
            {
                buffer.Add(0x6D, i);
            }
            buffer.ContentType = ContentType.Unicode;
            buffer.GuessSegmentProperties();
            Shaper.ShapeFull(font, buffer, [], ["ot"]);
            if (outOfOrder != 0)
            {
                Assert.False(buffer.Ok);
            }
            else
            {
                Assert.True(buffer.Ok);
                Assert.Equal(Marks, buffer.Length);
            }
        }
    }

    private sealed class SimpleKernFuncs(int advance) : FontFuncs
    {
        public override bool GetNominalGlyph(Font font, uint unicode, out uint glyph)
        {
            glyph = unicode == 'a' ? 1u : 2u;
            return unicode is 'a' or 'b';
        }

        public override int GetGlyphHAdvance(Font font, uint glyph) => advance != 0 ? advance : font.Scale.X / 2;
    }

    [Fact]
    public void test_ot_layout_simple_pair_advance()
    {
        byte[] header =
        [
            0x00, 0x01, 0x00, 0x00, 0x00, 0x0a, 0x00, 0x1e, 0x00, 0x2c, 0x00, 0x01,
            0x44, 0x46, 0x4c, 0x54, 0x00, 0x08, 0x00, 0x04, 0x00, 0x00, 0x00, 0x00,
            0xff, 0xff, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x6b, 0x65, 0x72, 0x6e,
            0x00, 0x08, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x00, 0x04,
            0x00, 0x02, 0x00, 0x00, 0x00, 0x01, 0x00, 0x08,
        ];
        byte[][] subtables =
        [
            [
                0x00, 0x01, 0x00, 0x12, 0x00, 0x04, 0x00, 0x00, 0x00, 0x01, 0x00, 0x0c,
                0x00, 0x01, 0x00, 0x02, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x01,
            ],
            [
                0x00, 0x02, 0x00, 0x18, 0x00, 0x04, 0x00, 0x00, 0x00, 0x1e, 0x00, 0x26,
                0x00, 0x02, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                0x00, 0x01, 0x00, 0x01, 0x00, 0x01, 0x00, 0x01, 0x00, 0x01, 0x00, 0x01,
                0x00, 0x01, 0x00, 0x01, 0x00, 0x02, 0x00, 0x01, 0x00, 0x01,
            ],
        ];
        int[] valueOffsets = [16, 22];
        int[] kerns = [0, -50, 50, -32768, 32767];
        int[] scales = [-2000, 0, 1000, 2000];
        int[] advances = [0, int.MaxValue - 10, int.MinValue + 10];
        Direction[] dirs = [Direction.LeftToRight, Direction.RightToLeft, Direction.TopToBottom, Direction.BottomToTop];
        var feature = new Feature("kern", 1);
        for (int f = 0; f < 2; f++)
        {
            foreach (int kern in kerns)
            {
                byte[] gpos = [.. header, .. subtables[f]];
                int offset = header.Length + valueOffsets[f];
                gpos[offset] = (byte)((uint)kern >> 8);
                gpos[offset + 1] = (byte)kern;
                Face face = Face.CreateBuilder();
                Assert.True(face.BuilderAddTable("GPOS", gpos));
                face.SetGlyphCount(3);
                face.SetUpem(1000);
                foreach (int advance in advances)
                {
                    var font = new Font(face);
                    font.SetFuncs(new SimpleKernFuncs(advance));
                    foreach (Direction dir in dirs)
                    {
                        foreach (int scale in scales)
                        {
                            font.SetScale(scale, scale);
                            var buffer = new Buffer { Flags = BufferFlags.ProduceUnsafeToConcat };
                            buffer.AddString("aabbaa");
                            buffer.GuessSegmentProperties();
                            buffer.Direction = dir;
                            Assert.True(Shaper.ShapeFull(font, buffer, [feature], ["ot"]));
                            Assert.True(buffer.Ok);
                            Assert.Equal(6, buffer.Length);
                            bool horizontal = dir.IsHorizontal();
                            int @base = horizontal ? (advance != 0 ? advance : scale / 2) : 0;
                            long adjusted = @base;
                            if (horizontal)
                            {
                                adjusted += (long)kern * scale / 1000;
                            }
                            adjusted = Math.Clamp(adjusted, int.MinValue, int.MaxValue);
                            int changed = 0, unsafeCount = 0;
                            for (int i = 0; i < buffer.Length; i++)
                            {
                                int xa = buffer.GlyphPositions[i].XAdvance;
                                Assert.True(xa == @base || xa == adjusted, $"f{f} kern {kern} adv {advance} {dir} scale {scale}: {xa}");
                                changed += xa != @base ? 1 : 0;
                                unsafeCount += (buffer.GlyphInfos[i].Flags & GlyphFlags.UnsafeToBreak) != 0 ? 1 : 0;
                            }
                            Assert.Equal(adjusted != @base ? 1 : 0, changed);
                            Assert.Equal(horizontal && kern != 0 ? 1 : 0, unsafeCount);
                        }
                    }
                }
            }
        }
    }

    private static void LargeCoverageOne(uint lookupType)
    {
        const uint NumGlyphs = 16000, Out1 = NumGlyphs + 1, Out2 = NumGlyphs + 2;
        const uint contextLen = 6 + (2 * NumGlyphs) + 4 + 8 + 10;
        const uint substLen = 6 + (2 * NumGlyphs) + 6 + 10;
        const uint gsubLen = 10 + 6 + 16 + contextLen + substLen;
        var p = new Writer((int)gsubLen);
        p.U16(1); p.U16(0);
        p.U16(0); p.U16(0);
        p.U16(10);
        p.U16(2);
        p.U16(6); p.U16(14);
        p.U16(5); p.U16(0);
        p.U16(1); p.U16(16);
        p.U16(lookupType); p.U16(0);
        p.U16(1); p.U16(8 + contextLen);
        p.U16(1); p.U16(contextLen - 10);
        p.U16(NumGlyphs);
        for (uint i = 0; i < NumGlyphs; i++)
        {
            p.U16(6 + (2 * NumGlyphs));
        }
        p.U16(1); p.U16(4);
        p.U16(1); p.U16(1);
        p.U16(0); p.U16(1);
        p.U16(2); p.U16(1);
        p.U16(1); p.U16(NumGlyphs); p.U16(0);
        p.U16(1); p.U16(substLen - 10);
        p.U16(NumGlyphs);
        for (uint i = 0; i < NumGlyphs; i++)
        {
            p.U16(6 + (2 * NumGlyphs));
        }
        p.U16(2); p.U16(Out1); p.U16(Out2);
        p.U16(2); p.U16(1);
        p.U16(1); p.U16(NumGlyphs); p.U16(0);
        Assert.Equal((int)gsubLen, p.P);

        Face face = Face.CreateBuilder();
        Assert.True(face.BuilderAddTable(Gsub, p.Data));
        face.SetGlyphCount((int)Out2 + 1);
        var glyphs = new Set();
        glyphs.AddRange(1, NumGlyphs);
        OtLayoutInfo.LookupsSubstituteClosure(face, null, glyphs);
        Assert.Equal(NumGlyphs + 2, glyphs.Population);
        Assert.True(glyphs.Has(Out1));
        Assert.True(glyphs.Has(Out2));
    }

    [Fact]
    public void test_ot_layout_lookups_substitute_closure_large_coverage()
    {
        LargeCoverageOne(2);
        LargeCoverageOne(3);
    }
}
