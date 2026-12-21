// Port of test/api/test-font.c. Font funcs are FontFuncs subclasses; HarfBuzz's "empty" funcs object and a
// newly created one both map to the base class, which forwards to the parent or answers like the empty font.
// Not ported: the HB_FONT_FUNCS environment tests (FreeType backend), the Fontations tests, user data and
// destroy callbacks (managed lifetime), and the legacy trampoline setters (no C callbacks).
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822

public sealed class FontTests
{
    private static readonly byte[] s_testData = "test\0data\0"u8.ToArray();
    private static readonly Tag s_head = Tag.Create("head");

    private static Face TestFace() => new(s_testData);

    [Fact]
    public void test_face_empty()
    {
        Face empty = new(ReadOnlyMemory<byte>.Empty);
        Assert.True(empty.ReferenceTable(s_head).IsEmpty);
        Assert.Equal(1000, empty.Upem);
    }

    [Fact]
    public void test_face_create()
    {
        Face face = TestFace();
        Assert.True(face.ReferenceTable(s_head).IsEmpty);
        Assert.Equal(1000, face.Upem);
    }

    private static readonly Tag[] s_testTags = [Tag.Create("abcd"), Tag.Create("efgh")];

    private static ReadOnlyMemory<byte> GetTable(Tag tag) => Array.IndexOf(s_testTags, tag) >= 0 ? s_testData : ReadOnlyMemory<byte>.Empty;

    [Fact]
    public void test_face_createfortables()
    {
        Face face = Face.CreateForTables(GetTable);
        Assert.True(face.ReferenceTable(s_head).IsEmpty);
        ReadOnlyMemory<byte> blob = face.ReferenceTable(Tag.Create("abcd"));
        Assert.False(blob.IsEmpty);
        Assert.Equal(s_testData, blob.ToArray());
        Assert.Equal(1000, face.Upem);
    }

    [Fact]
    public void test_face_referenceblob()
    {
        Face face = Face.CreateForTables(GetTable, s_testTags);
        ReadOnlyMemory<byte> blob = face.Data;
        Assert.False(blob.IsEmpty);

        face = new Face(blob);
        Assert.Equal(s_testTags.Length, face.GetTableTags(0, [], out _));
        foreach (Tag tag in s_testTags)
        {
            Assert.False(face.ReferenceTable(tag).IsEmpty);
        }
    }

    private static void TestFontNilFuncs(Font font)
    {
        int upem = font.Face.Upem;
        Assert.False(font.TryGetGlyphContourPoint(17, 2, out int x, out int y));
        Assert.Equal(0, x);
        Assert.Equal(0, y);

        Assert.Equal(upem, font.GetGlyphHAdvance(17));

        font.TryGetGlyphExtents(17, out GlyphExtents extents);
        Assert.Equal(default, extents);

        Assert.False(font.TryGetGlyph(17, 2, out uint glyph));
        Assert.Equal(0u, glyph);
    }

    [Fact]
    public void test_fontfuncs_nil()
    {
        Face face = TestFace();
        Assert.False(face.IsImmutable);
        var font = new Font(face);
        Assert.True(face.IsImmutable);

        font.SetFuncs(new FontFuncs());
        TestFontNilFuncs(font);

        Font subfont = Font.CreateSubFont(font);
        TestFontNilFuncs(subfont);
    }

    private sealed class Funcs1 : FontFuncs
    {
        public override bool GetGlyphContourPoint(Font font, uint glyph, uint pointIndex, out int x, out int y)
        {
            (bool ok, x, y) = glyph switch
            {
                1 => (true, 2, 3),
                2 => (true, 4, 5),
                _ => (false, 0, 0),
            };
            return ok;
        }

        public override int GetGlyphHAdvance(Font font, uint glyph) => glyph == 1 ? 8 : 0;
    }

    private sealed class Funcs2 : FontFuncs
    {
        public override bool GetGlyphContourPoint(Font font, uint glyph, uint pointIndex, out int x, out int y)
        {
            if (glyph == 1)
            {
                x = 6;
                y = 7;
                return true;
            }
            x = y = 0;
            return font.Parent!.TryGetGlyphContourPoint(glyph, pointIndex, out x, out y);
        }
    }

    [Fact]
    public void test_font_create_without_funcs()
    {
        Face face = ApiFonts.Face("fonts/Roboto-Regular.abc.ttf");
        int upem = face.Upem;
        Font font = Font.CreateWithoutFuncs(face);
        Assert.False(font.IsImmutable);
        Assert.Same(face, font.Face);
        Assert.True(face.IsImmutable);
        Assert.Equal((upem, upem), font.Scale);

        Assert.False(font.TryGetNominalGlyph('a', out uint glyph));
        Assert.Equal(0u, glyph);

        font.SetFuncs(new Funcs1());
        Assert.Equal(8, font.GetGlyphHAdvance(1));
    }

    private static void ContourPoint(Font font, uint glyph, uint point, Direction direction, bool expected, int ex, int ey)
    {
        Assert.Equal(expected, font.TryGetGlyphContourPointForOrigin(glyph, point, direction, out int x, out int y));
        Assert.Equal(ex, x);
        Assert.Equal(ey, y);
    }

    [Fact]
    public void test_fontfuncs_subclassing()
    {
        var font1 = new Font(TestFace());
        font1.SetScale(10, 10);
        font1.SetFuncs(new Funcs1());

        ContourPoint(font1, 1, 2, Direction.LeftToRight, true, 2, 3);
        ContourPoint(font1, 2, 5, Direction.LeftToRight, true, 4, 5);
        ContourPoint(font1, 3, 7, Direction.RightToLeft, false, 0, 0);
        Assert.Equal(8, font1.GetGlyphHAdvance(1));
        Assert.Equal(0, font1.GetGlyphHAdvance(2));

        /* creating sub-font doesn't make the parent font immutable;
         * making a font immutable however makes its lineage immutable. */
        Font font2 = Font.CreateSubFont(font1);
        Font font3 = Font.CreateSubFont(font2);
        Assert.False(font1.IsImmutable);
        Assert.False(font2.IsImmutable);
        Assert.False(font3.IsImmutable);
        font3.MakeImmutable();
        Assert.True(font1.IsImmutable);
        Assert.True(font2.IsImmutable);
        Assert.True(font3.IsImmutable);

        // font1 is immutable now; rebuild the same lineage on a fresh one.
        font1 = new Font(TestFace());
        font1.SetScale(10, 10);
        font1.SetFuncs(new Funcs1());
        font2 = Font.CreateSubFont(font1);

        /* setup font2 to override some funcs */
        font2.SetFuncs(new Funcs2());
        ContourPoint(font2, 1, 2, Direction.LeftToRight, true, 6, 7);
        ContourPoint(font2, 2, 5, Direction.RightToLeft, true, 4, 5);
        ContourPoint(font2, 3, 7, Direction.LeftToRight, false, 0, 0);
        Assert.Equal(8, font2.GetGlyphHAdvance(1));
        Assert.Equal(0, font2.GetGlyphHAdvance(2));

        /* setup font3 to override scale */
        font3 = Font.CreateSubFont(font2);
        font3.SetScale(20, 30);
        ContourPoint(font3, 1, 2, Direction.RightToLeft, true, 6 * 2, 7 * 3);
        ContourPoint(font3, 2, 5, Direction.LeftToRight, true, 4 * 2, 5 * 3);
        ContourPoint(font3, 3, 7, Direction.LeftToRight, false, 0 * 2, 0 * 3);
        Assert.Equal(8 * 2, font3.GetGlyphHAdvance(1));
        Assert.Equal(0 * 2, font3.GetGlyphHAdvance(2));
    }

    private sealed class NoNominalGlyph : FontFuncs
    {
        public override bool GetNominalGlyph(Font font, uint unicode, out uint glyph)
        {
            glyph = 0;
            return false;
        }
    }

    private sealed class NoNominalGlyphs : FontFuncs
    {
        public override int GetNominalGlyphs(Font font, ReadOnlySpan<uint> unicodes, Span<uint> glyphs) => 0;
    }

    [Fact]
    public void test_fontfuncs_parallels()
    {
        var font0 = new Font(TestFace());
        Font font1 = Font.CreateSubFont(font0);
        font1.SetFuncs(new NoNominalGlyph());
        Font font2 = Font.CreateSubFont(font1);
        font2.SetFuncs(new NoNominalGlyphs());
        /* Just test that calling get_nominal_glyph doesn't infinite-loop. */
        font2.TryGetNominalGlyph(0x0020u, out _);
    }

    private sealed class ContourPointPpemGuard : FontFuncs
    {
        public int Calls;

        public override bool GetGlyphContourPoint(Font font, uint glyph, uint pointIndex, out int x, out int y)
        {
            Calls++;
            x = glyph == 1 ? 300 : 0;
            y = glyph == 1 ? 500 : 0;
            return true;
        }
    }

    [Fact]
    public void test_gpos_contour_point_ppem_guard()
    {
        var parent = new Font(ApiFonts.Face("fonts/gpos-contour-ppem.ttf"));
        parent.SetOpenTypeFuncs();
        Font font = Font.CreateSubFont(parent);
        var funcs = new ContourPointPpemGuard();
        font.SetFuncs(funcs);
        (uint XPpem, uint YPpem, int X, int Y)[] cases =
        [
            (0, 0, -200, 580),
            (12, 0, -300, 580),
            (0, 12, -200, 500),
            (12, 12, -300, 500),
        ];
        for (int i = 0; i < cases.Length; i++)
        {
            funcs.Calls = 0;
            font.SetPpem(cases[i].XPpem, cases[i].YPpem);
            var buffer = new Buffer();
            buffer.AddUtf8("A\u0301"u8.Length == 0 ? [] : System.Text.Encoding.UTF8.GetBytes("A\u0301"));
            buffer.GuessSegmentProperties();
            /* Exercise the OT AnchorFormat2 callback guard. */
            Assert.True(Shaper.ShapeFull(font, buffer, [], ["ot"]));
            Assert.Equal(2, buffer.Length);
            Assert.Equal(cases[i].X, buffer.GlyphPositions[1].XOffset);
            Assert.Equal(cases[i].Y, buffer.GlyphPositions[1].YOffset);
            Assert.Equal(i != 0 ? 2 : 0, funcs.Calls);
        }
    }

    [Fact]
    public void test_font_empty()
    {
        var fromEmpty = new Font(new Face(ReadOnlyMemory<byte>.Empty));
        Assert.Null(fromEmpty.Parent);
        Assert.False(fromEmpty.IsImmutable);
        Assert.Throws<ArgumentNullException>(() => new Font(null!));
    }

    [Fact]
    public void test_font_properties()
    {
        Face face = TestFace();
        var font = new Font(face);

        /* Check face */
        Assert.Same(face, font.Face);
        Assert.Null(font.Parent); // HarfBuzz: the empty font
        Font subfont = Font.CreateSubFont(font);
        Assert.Same(font, subfont.Parent);
        subfont.SetParent(null);
        Assert.Null(subfont.Parent);
        subfont.SetParent(font);
        Assert.Same(font, subfont.Parent);
        subfont.SetParent(null);
        subfont.MakeImmutable();
        Assert.Null(subfont.Parent);
        subfont.SetParent(font);
        Assert.Null(subfont.Parent);

        /* Check scale */
        int upem = font.Face.Upem;
        Assert.Equal((upem, upem), font.Scale);
        font.SetScale(17, 19);
        Assert.Equal((17, 19), font.Scale);

        /* Check ppem */
        Assert.Equal(0u, font.XPpem);
        Assert.Equal(0u, font.YPpem);
        font.SetPpem(17, 19);
        Assert.Equal(17u, font.XPpem);
        Assert.Equal(19u, font.YPpem);

        /* Check ptem */
        Assert.Equal(0f, font.Ptem);
        font.Ptem = 42;
        Assert.Equal(42f, font.Ptem);

        /* Check immutable */
        Assert.False(font.IsImmutable);
        font.MakeImmutable();
        Assert.True(font.IsImmutable);

        font.SetScale(10, 12);
        Assert.Equal((17, 19), font.Scale);
        font.SetPpem(10, 12);
        Assert.Equal(17u, font.XPpem);
        Assert.Equal(19u, font.YPpem);
        font.XPpem = 1;
        font.Ptem = 1;
        Assert.Equal(17u, font.XPpem);
        Assert.Equal(42f, font.Ptem);

        /* sub_font now */
        subfont = Font.CreateSubFont(font);
        Assert.Same(font, subfont.Parent);
        Assert.Same(face, subfont.Face);

        /* scale */
        Assert.Equal((17, 19), subfont.Scale);
        subfont.SetScale(10, 12);
        Assert.Equal((10, 12), subfont.Scale);
        Assert.Equal((17, 19), font.Scale);

        /* ppem */
        Assert.Equal(17u, subfont.XPpem);
        Assert.Equal(19u, subfont.YPpem);
        subfont.SetPpem(10, 12);
        Assert.Equal(10u, subfont.XPpem);
        Assert.Equal(12u, subfont.YPpem);
        Assert.Equal(17u, font.XPpem);
        Assert.Equal(19u, font.YPpem);
    }

    [Fact]
    public void FontSerialAndSyntheticGetters()
    {
        var font = new Font(TestFace());
        uint serial = font.Serial;
        font.SetScale(font.Scale.X, font.Scale.Y);
        Assert.Equal(serial, font.Serial); // no change, no bump
        font.SetScale(10, 10);
        Assert.NotEqual(serial, font.Serial);
        serial = font.Serial;
        font.NotifyChanged();
        Assert.NotEqual(serial, font.Serial);

        Assert.False(font.IsSynthetic);
        font.SetSyntheticBold(0.02f, 0.03f, false);
        Assert.True(font.IsSynthetic);
        Assert.Equal((0.02f, 0.03f, false), font.SyntheticBold);
        font.SetSyntheticBold(0, 0, true);
        font.SetSyntheticSlant(0.2f);
        Assert.True(font.IsSynthetic);
        Assert.Equal(0.2f, font.SyntheticSlant);

        font.MakeImmutable();
        serial = font.Serial;
        font.NotifyChanged();
        Assert.Equal(serial, font.Serial);

        Assert.Equal(["ot"], Font.FuncsList);
        var other = new Font(TestFace());
        Assert.True(other.SetFuncsUsing(null));
        Assert.True(other.SetFuncsUsing(""));
        Assert.True(other.SetFuncsUsing("ot"));
        Assert.False(other.SetFuncsUsing("ft"));
        Assert.False(font.SetFuncsUsing("ot"));
    }

    [Fact]
    public void test_scaled_glyph_extents_round_outward()
    {
        var font = new Font(ApiFonts.Face("fonts/Roboto-Regular.abc.ttf"));
        (int XScale, int YScale, int XBearing, int YBearing, int Width, int Height)[] cases =
        [
            (13, 13, 0, 7, 7, -8),
            (-13, 13, 0, 7, -7, -8),
            (13, -13, 0, -7, 7, 8),
            (-13, -13, 0, -7, -7, 8),
            (0, 13, 0, 7, 0, -8),
            (13, 0, 0, 0, 7, 0),
            (0, 0, 0, 0, 0, 0),
        ];
        Assert.True(font.TryGetNominalGlyph('a', out uint glyph));
        foreach (var c in cases)
        {
            font.SetScale(c.XScale, c.YScale);
            Assert.True(font.TryGetGlyphExtents(glyph, out GlyphExtents extents));
            Assert.Equal(new GlyphExtents(c.XBearing, c.YBearing, c.Width, c.Height), extents);
        }
    }

    private sealed class ExtremeExtents : FontFuncs
    {
        public override bool GetGlyphExtents(Font font, uint glyph, out GlyphExtents extents)
        {
            extents = new GlyphExtents(int.MaxValue, int.MaxValue, 100, 100);
            return true;
        }
    }

    private static Font EmptyFaceFont(FontFuncs funcs)
    {
        var font = new Font(new Face(ReadOnlyMemory<byte>.Empty));
        font.SetFuncs(funcs);
        return font;
    }

    [Fact]
    public void test_synthetic_glyph_extents_overflow()
    {
        Font font = EmptyFaceFont(new ExtremeExtents());
        font.SetScale(2048, 2048);
        font.SetSyntheticSlant(0.25f);
        font.SetSyntheticBold(0.05f, 0.05f, true);
        Assert.True(font.TryGetGlyphExtents(1, out _));
    }

    private sealed class NearMax : FontFuncs
    {
        public override int GetGlyphHAdvance(Font font, uint glyph) => int.MaxValue - 1;

        public override int GetGlyphVAdvance(Font font, uint glyph) => int.MaxValue - 1;

        public override bool GetGlyphHOrigin(Font font, uint glyph, out int x, out int y)
        {
            x = y = int.MaxValue - 1;
            return true;
        }

        public override bool GetGlyphVOrigin(Font font, uint glyph, out int x, out int y)
        {
            x = y = int.MaxValue - 1;
            return true;
        }

        public override bool GetGlyphContourPoint(Font font, uint glyph, uint pointIndex, out int x, out int y)
        {
            x = y = int.MaxValue - 1;
            return true;
        }

        public override bool GetFontHExtents(Font font, out FontExtents extents)
        {
            extents = new FontExtents(int.MaxValue - 1, int.MinValue + 1, 0);
            return true;
        }

        public override bool GetFontVExtents(Font font, out FontExtents extents)
        {
            extents = new FontExtents(int.MaxValue - 1, int.MinValue + 1, 0);
            return true;
        }
    }

    [Fact]
    public void test_synthetic_bold_saturates()
    {
        Font font = EmptyFaceFont(new NearMax());
        font.SetScale(2048, 2048);
        font.SetSyntheticBold(0.05f, 0.05f, false);

        /* Every value is one short of INT32_MAX, and bold adds about 100 to it. */
        Assert.Equal(int.MaxValue, font.GetGlyphHAdvance(1));
        Assert.Equal(int.MaxValue, font.GetGlyphVAdvance(1));

        Span<int> a = stackalloc int[1];
        font.GetGlyphHAdvances([1], a);
        Assert.Equal(int.MaxValue, a[0]);
        font.GetGlyphVAdvances([1], a);
        Assert.Equal(int.MaxValue, a[0]);

        Assert.True(font.TryGetGlyphHOrigin(1, out int x, out int y));
        Assert.Equal(int.MaxValue, x);
        Assert.Equal(int.MaxValue, y);
        Assert.True(font.TryGetGlyphVOrigin(1, out x, out y));
        Assert.Equal(int.MaxValue, x);
        Assert.Equal(int.MaxValue, y);

        Span<int> xs = stackalloc int[1];
        Span<int> ys = stackalloc int[1];
        Assert.True(font.TryGetGlyphHOrigins([1], xs, ys));
        Assert.Equal(int.MaxValue, xs[0]);
        Assert.Equal(int.MaxValue, ys[0]);
        Assert.True(font.TryGetGlyphVOrigins([1], xs, ys));
        Assert.Equal(int.MaxValue, xs[0]);
        Assert.Equal(int.MaxValue, ys[0]);

        Assert.True(font.TryGetGlyphContourPoint(1, 0, out x, out _));
        Assert.Equal(int.MaxValue, x);

        Assert.True(font.TryGetHExtents(out FontExtents extents));
        Assert.Equal(int.MaxValue, extents.Ascender);
        Assert.True(font.TryGetVExtents(out extents));
        Assert.Equal(int.MaxValue, extents.Ascender);

        font.SetSyntheticBold(0.05f, 0.05f, true);
        Assert.True(font.TryGetVExtents(out extents));
        Assert.Equal(int.MaxValue, extents.Ascender);
        Assert.Equal(int.MinValue, extents.Descender);
    }

    [Fact]
    public void test_synthetic_slant_saturates()
    {
        Font font = EmptyFaceFont(new NearMax());
        font.SetScale(2048, 2048);
        font.SetSyntheticSlant(1f);
        Assert.True(font.TryGetGlyphContourPoint(1, 0, out int x, out int y));
        Assert.Equal(int.MaxValue, x);
        Assert.Equal(int.MaxValue - 1, y);
    }

    private sealed class Cancelling : FontFuncs
    {
        public override bool GetGlyphContourPoint(Font font, uint glyph, uint pointIndex, out int x, out int y)
        {
            x = -2000000000;
            y = 2000000000;
            return true;
        }
    }

    [Fact]
    public void test_synthetic_slant_cancelling()
    {
        Font font = EmptyFaceFont(new Cancelling());
        font.SetScale(2048, 2048);
        font.SetSyntheticSlant(2f);
        Assert.True(font.TryGetGlyphContourPoint(1, 0, out int x, out int y));
        Assert.Equal(2000000000, x);
        Assert.Equal(2000000000, y);
    }

    [Fact]
    public void test_glyph_origin_offsets_saturate()
    {
        Font font = EmptyFaceFont(new NearMax());
        int x = 100, y = 100;
        font.AddGlyphOriginForDirection(1, Direction.LeftToRight, ref x, ref y);
        Assert.Equal(int.MaxValue, x);
        Assert.Equal(int.MaxValue, y);

        x = y = -100;
        font.SubtractGlyphOriginForDirection(1, Direction.LeftToRight, ref x, ref y);
        Assert.Equal(int.MinValue, x);
        Assert.Equal(int.MinValue, y);
    }

    [Fact]
    public void test_ot_vertical_fallback_saturates()
    {
        var font = new Font(ApiFonts.Face("fonts/mvar-huge-ascender.ttf"));
        font.SetOpenTypeFuncs();
        font.SetVariations([new Variation(Tag.Create("TEST"), 1f)]);

        font.TryGetHExtents(out FontExtents extents);
        Assert.Equal(int.MaxValue, extents.Ascender);
        Assert.Equal(int.MinValue, extents.Descender);

        Assert.Equal(int.MinValue, font.GetGlyphVAdvance(1));

        font.TryGetGlyphVOrigin(1, out _, out int y);
        /* y_bearing 500, height -500: centered within the saturated advance. */
        Assert.Equal(500 + ((int.MaxValue - 500) >> 1), y);
    }

    private sealed class SmallAdvance : FontFuncs
    {
        public override int GetGlyphHAdvance(Font font, uint glyph) => 100;
    }

    [Fact]
    public void test_synthetic_bold_extreme_strength()
    {
        Font font = EmptyFaceFont(new SmallAdvance());
        /* The strength does not fit in 32 bits, in either direction. */
        font.SetScale(2048, 2048);
        font.SetSyntheticBold(1e30f, 1e30f, false);
        Assert.Equal(int.MaxValue, font.GetGlyphHAdvance(1));
        font.SetSyntheticBold(-1e30f, -1e30f, false);
        Assert.Equal(100 - int.MaxValue, font.GetGlyphHAdvance(1));

        /* The magnitude of INT32_MIN does not fit either. */
        font.SetScale(int.MinValue, int.MinValue);
        font.SetSyntheticBold(1f, 1f, false);
        Assert.Equal(100 - int.MaxValue, font.GetGlyphHAdvance(1));
    }

    [Fact]
    public void test_font_float_scale_saturates()
    {
        var font = new Font(ApiFonts.Face("fonts/Mplus1p-Regular.660E.ttf"));
        font.SetScale(int.MaxValue, int.MaxValue);
        Assert.True(OtMetricsInfo.TryGetPosition(font, MetricsTag.HorizontalAscender, out int ascender));
        Assert.Equal(int.MaxValue, ascender);
        font.SetScale(int.MinValue, int.MinValue);
        Assert.True(OtMetricsInfo.TryGetPosition(font, MetricsTag.HorizontalAscender, out ascender));
        Assert.Equal(int.MinValue, ascender);
    }

    // test_font_set_face: hb_font_set_face is a deprecated no-op; Font.Face is read-only.

    [Fact]
    public void FontApiForDirectionHelpers()
    {
        var font = new Font(ApiFonts.Face("fonts/Roboto-Regular.abc.ttf"));
        Assert.True(font.TryGetNominalGlyph('a', out uint a));
        Assert.True(font.TryGetNominalGlyph('b', out uint b));
        Span<int> adv = stackalloc int[2];
        font.GetGlyphAdvancesForDirection(Direction.LeftToRight, [a, b], adv);
        Assert.Equal(font.GetGlyphHAdvance(a), adv[0]);
        Assert.Equal(font.GetGlyphHAdvance(b), adv[1]);
        font.GetGlyphAdvancesForDirection(Direction.TopToBottom, [a, b], adv);
        Assert.Equal(font.GetGlyphVAdvance(a), adv[0]);

        font.GetGlyphKerningForDirection(a, b, Direction.TopToBottom, out int kx, out int ky);
        Assert.Equal((0, 0), (kx, ky));

        Assert.True(font.TryGetGlyphExtents(a, out GlyphExtents e));
        Assert.True(font.TryGetGlyphExtentsForOrigin(a, Direction.TopToBottom, out GlyphExtents ev));
        font.GetGlyphOriginForDirection(a, Direction.TopToBottom, out int ox, out int oy);
        Assert.Equal(new GlyphExtents(e.XBearing - ox, e.YBearing - oy, e.Width, e.Height), ev);
    }
}
