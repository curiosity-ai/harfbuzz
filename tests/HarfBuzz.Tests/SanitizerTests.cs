using System.Buffers.Binary;
using HarfBuzz.Tests.ShapeSuite;

namespace HarfBuzz.Tests;

/// <summary>
/// The sanitizer emulation: malformed tables are dropped (or the blob emptied) exactly where HarfBuzz
/// 15.2's <c>hb_sanitize_context_t</c> drops them. Expected values were checked against a build of
/// <c>.references/harfbuzz</c> (set <c>HB_SANITIZE_TEST_DUMP</c> to write the fonts these tests build;
/// <c>tests/HarfBuzz.NativeTests</c> compares corrupted corpus fonts against native HarfBuzz).
/// </summary>
public sealed class SanitizerTests
{
    private static string ApiFont(string name) =>
        Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ShapeTestFiles.ReferenceRoot))!, "api", "fonts", name);

    // ---- a minimal sfnt builder ----

    private static byte[] Be16(params int[] values)
    {
        var b = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(i * 2), (ushort)values[i]);
        }
        return b;
    }

    private static byte[] Cat(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    private static byte[] Be32(params uint[] values)
    {
        var b = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(i * 4), values[i]);
        }
        return b;
    }

    private static byte[] Head(int upem = 1000, uint magic = 0x5F0F3CF5, int length = 54)
    {
        var h = new byte[54];
        BinaryPrimitives.WriteUInt32BigEndian(h, 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(12), magic);
        BinaryPrimitives.WriteUInt16BigEndian(h.AsSpan(18), (ushort)upem);
        return h[..length];
    }

    private static byte[] Maxp(int glyphs, uint version = 0x00005000)
    {
        byte[] m = new byte[version == 0x00005000 ? 6 : 32];
        BinaryPrimitives.WriteUInt32BigEndian(m, version);
        BinaryPrimitives.WriteUInt16BigEndian(m.AsSpan(4), (ushort)glyphs);
        return m;
    }

    /// <summary>A format 4 subtable mapping one code point to one glyph (plus the 0xFFFF sentinel).</summary>
    private static byte[] Format4(int cp, int glyph, int lengthField = -1)
    {
        byte[] f = Be16(4, 0, 0, 4, 4, 1, 0, /* end */ cp, 0xFFFF, /* pad */ 0, /* start */ cp, 0xFFFF,
            /* delta */ (glyph - cp) & 0xFFFF, 1, /* range offset */ 0, 0);
        BinaryPrimitives.WriteUInt16BigEndian(f.AsSpan(2), (ushort)(lengthField < 0 ? f.Length : lengthField));
        return f;
    }

    /// <summary>A cmap with the given encoding records (in this order) and their subtables.</summary>
    private static byte[] Cmap(params (int Platform, int Encoding, byte[] Subtable)[] records)
    {
        var header = new List<byte>(Be16(0, records.Length));
        var body = new List<byte>();
        int offset = 4 + (records.Length * 8);
        foreach ((int platform, int encoding, byte[] subtable) in records)
        {
            header.AddRange(Be16(platform, encoding));
            header.AddRange(Be32((uint)(offset + body.Count)));
            body.AddRange(subtable);
        }
        return [.. header, .. body];
    }

    /// <summary>An sfnt with the tables in the order given (offsets 4-aligned; no checksums).</summary>
    private static byte[] Sfnt(params (string Tag, byte[] Data)[] tables) => Sfnt(0x00010000, 0, tables);

    private static byte[] Sfnt(uint version, int baseOffset, params (string Tag, byte[] Data)[] tables)
    {
        int offset = 12 + (tables.Length * 16);
        var directory = new List<byte>(Be32(version));
        directory.AddRange(Be16(tables.Length, 0, 0, 0));
        var data = new List<byte>();
        foreach ((string tag, byte[] bytes) in tables)
        {
            directory.AddRange(Be32(Tag.Create(tag).Value, 0, (uint)(baseOffset + offset + data.Count), (uint)bytes.Length));
            data.AddRange(bytes);
            while (data.Count % 4 != 0)
            {
                data.Add(0);
            }
        }
        return [.. directory, .. data];
    }

    private static Face Open(byte[] font, string name, int index = 0)
    {
        string? dump = Environment.GetEnvironmentVariable("HB_SANITIZE_TEST_DUMP");
        if (!string.IsNullOrEmpty(dump))
        {
            Directory.CreateDirectory(dump);
            File.WriteAllBytes(Path.Combine(dump, name + ".ttf"), font);
        }
        return new Face(font, index);
    }

    private static (string, byte[])[] Basic(byte[] cmap) => [("cmap", cmap), ("head", Head()), ("maxp", Maxp(4))];

    private static bool Nominal(Face face, uint cp, out uint glyph) => new Font(face).TryGetNominalGlyph(cp, out glyph);

    // ---- OpenTypeFontFile::sanitize ----

    [Fact]
    public void TruncatedTableDirectoryEmptiesTheBlob()
    {
        byte[] font = Sfnt(Basic(Cmap((3, 1, Format4('A', 1)))));
        Assert.True(Nominal(Open(font, "dir-ok"), 'A', out _));
        // Seven more table records than the file holds: BinSearchArrayOf<TableRecord> fails, so
        // hb_face_create replaces the blob with the empty one (no tables, glyphs or faces at all).
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(4), 10);
        Face face = Open(font, "dir-truncated");
        Assert.Empty(face.TableTags);
        Assert.Equal(0, face.GlyphCount);
        Assert.Equal(1000, face.Upem);
        Assert.Equal(0, Face.Count(font));
        Assert.False(Nominal(face, 'A', out _));
    }

    [Fact]
    public void SixteenOrMoreTablesAreBinarySearched()
    {
        // find_table_index uses lfind below 16 tables (unsorted directories work) and bfind from 16 on.
        var filler = Enumerable.Range(0, 13).Select(i => ($"zz{(char)('a' + i)}{(char)('a' + i)}", new byte[4])).ToList();
        (string, byte[])[] unsorted = [("maxp", Maxp(7)), ("head", Head(upem: 2048)), .. filler];
        Assert.Equal(7, Open(Sfnt(unsorted), "dir-15-unsorted").GlyphCount);
        Face sixteen = Open(Sfnt([.. unsorted, ("zzzz", new byte[4])]), "dir-16-unsorted");
        Assert.Equal(16, sixteen.TableTags.Count());
        Assert.Equal(0, sixteen.GlyphCount); // 'maxp' sorts after 'head' but sits first: bfind misses it.
        Assert.Equal(2048, sixteen.Upem); // bfind happens to land on 'head'.
        Face sorted = Open(Sfnt([("head", Head(upem: 2048)), ("maxp", Maxp(7)), .. filler, ("zzzz", new byte[4])]), "dir-16-sorted");
        Assert.Equal(7, sorted.GlyphCount);
        Assert.Equal(2048, sorted.Upem);
    }

    private static byte[] Ttc(uint version, params byte[][] faces)
    {
        int header = 12 + (faces.Length * 4);
        var bytes = new List<byte>(Be32(0x74746366, version, (uint)faces.Length));
        int offset = header;
        foreach (byte[] f in faces)
        {
            bytes.AddRange(Be32((uint)offset));
            offset += f.Length;
        }
        foreach (byte[] f in faces)
        {
            bytes.AddRange(f);
        }
        return [.. bytes];
    }

    [Fact]
    public void CollectionsAreSanitizedWhole()
    {
        byte[] a = Sfnt(0x00010000, 20, ("head", Head()), ("maxp", Maxp(3)));
        byte[] b = Sfnt(0x00010000, 20 + a.Length, ("head", Head()), ("maxp", Maxp(5)));
        byte[] ttc = Ttc(0x00010000, a, b);
        Assert.Equal(2, Face.Count(ttc));
        Assert.Equal(3, Open(ttc, "ttc-ok", 0).GlyphCount);
        Assert.Equal(5, Open(ttc, "ttc-ok", 1).GlyphCount);

        // The second directory runs past the end: the whole collection is rejected, the good face too.
        byte[] cut = ttc[..(ttc.Length - b.Length + 20)];
        Assert.Equal(0, Face.Count(cut));
        Assert.Empty(Open(cut, "ttc-cut", 0).TableTags);

        // Major versions other than 1 and 2 have no faces (the header itself is fine).
        byte[] v3 = (byte[])ttc.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(v3.AsSpan(4), 0x00030000);
        Assert.Equal(0, Face.Count(v3));
        Assert.Empty(Open(v3, "ttc-v3", 0).TableTags);
    }

    // ---- head, maxp, OS/2 ----

    [Fact]
    public void HeadAndMaxpFollowTheirSanitizers()
    {
        // head::sanitize needs all 54 bytes; maxp version 1.x takes any minor version.
        Assert.Equal(1000, Open(Sfnt(("head", Head(upem: 2048, length: 53)), ("maxp", Maxp(3))), "head-53").Upem);
        Assert.Equal(1000, Open(Sfnt(("head", Head(upem: 2048, magic: 0)), ("maxp", Maxp(3))), "head-magic").Upem);
        Assert.Equal(2048, Open(Sfnt(("head", Head(upem: 2048)), ("maxp", Maxp(3))), "head-ok").Upem);
        Assert.Equal(9, Open(Sfnt(("head", Head()), ("maxp", Maxp(9, 0x00011000))), "maxp-1.1").GlyphCount);
    }

    [Fact]
    public void TruncatedOs2IsIgnoredForFontExtents()
    {
        // OS/2 version 1 with USE_TYPO_METRICS but only 80 of its 86 bytes: OS2::sanitize fails, so the
        // extents come from hhea.
        byte[] os2 = new byte[86];
        BinaryPrimitives.WriteUInt16BigEndian(os2, 1);
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(4), 400); // usWeightClass: has_data
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(62), 1 << 7);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(68), 900);
        byte[] hhea = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(hhea, 0x00010000);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(4), 700);
        var whole = new Font(Open(Sfnt(("OS/2", os2), ("head", Head()), ("hhea", hhea), ("maxp", Maxp(1))), "os2-ok"));
        Assert.True(whole.TryGetHExtents(out FontExtents e));
        Assert.Equal(900, e.Ascender);
        var cut = new Font(Open(Sfnt(("OS/2", os2[..80]), ("head", Head()), ("hhea", hhea), ("maxp", Maxp(1))), "os2-cut"));
        Assert.True(cut.TryGetHExtents(out e));
        Assert.Equal(700, e.Ascender);
    }

    // ---- cmap ----

    [Fact]
    public void OneBadCmapSubtableDropsTheWholeTable()
    {
        byte[] good = Cmap((3, 1, Format4('A', 1)));
        Assert.True(Nominal(Open(Sfnt(Basic(good)), "cmap-ok"), 'A', out uint g));
        Assert.Equal(1u, g);
        // A (3,10) format 12 subtable claiming 1000 groups: the format 4 subtable is fine, but the
        // sanitizer rejects the table, so nothing maps.
        byte[] bad = Cmap((3, 1, Format4('A', 1)), (3, 10, Be16(12, 0, 0, 28, 0, 0, 0, 1000, 0, 'A', 0, 'A', 0, 2)));
        Assert.False(Nominal(Open(Sfnt(Basic(bad)), "cmap-bad-format12"), 'A', out _));
    }

    [Fact]
    public void CmapEncodingRecordsAreBinarySearched()
    {
        // Records out of order: (1,0) before (0,3). find_subtable's bsearch never finds (0,3), so the
        // MacRoman subtable is the best one.
        byte[] cmap = Cmap((1, 0, Format4('A', 2)), (0, 3, Format4('A', 1)));
        Assert.True(Nominal(Open(Sfnt(Basic(cmap)), "cmap-unsorted"), 'A', out uint g));
        Assert.Equal(2u, g);
    }

    [Fact]
    public void CmapFormat4IgnoresItsLengthField()
    {
        // The format 4 accelerator bounds the glyph id array by the bytes to the end of cmap.
        Assert.True(Nominal(Open(Sfnt(Basic(Cmap((3, 1, Format4('A', 3, lengthField: 0))))), "cmap-format4-length0"), 'A', out uint g));
        Assert.Equal(3u, g);
    }

    [Fact]
    public void TheLastFormat14SubtableIsUsed()
    {
        static byte[] Format14(int glyph) =>
            Cat(Be16(14), Be32(21, 1), [0x00, 0xFE, 0x00], Be32(0, 21), Be32(1), [0x00, 0x00, (byte)'A'], Be16(glyph));
        byte[] cmap = Cmap((0, 3, Format4('A', 1)), (0, 5, Format14(2)), (0, 5, Format14(3)));
        var font = new Font(Open(Sfnt(Basic(cmap)), "cmap-two-format14"));
        Assert.True(font.TryGetVariationGlyph('A', 0xFE00, out uint g));
        Assert.Equal(3u, g);
    }

    // ---- fvar ----

    private static byte[] Fvar(int firstAxis = 16, int instanceSize = 8)
    {
        byte[] axis = Cat(Be32(Tag.Create("wght").Value, 100 << 16, 400 << 16, 900 << 16), Be16(0, 256));
        byte[] instance = Cat(Be16(257, 0), Be32(700 << 16));
        return Cat(Be16(1, 0, firstAxis, 2, 1, 20, 1, instanceSize), axis, instance);
    }

    [Theory]
    [InlineData(16, 8, true)]
    [InlineData(0, 8, false)] // a null axis offset fails: the Null AxisRecord is outside the blob
    [InlineData(16, 6, false)] // instanceSize < axisCount * 4 + 4
    public void FvarSanitizer(int firstAxis, int instanceSize, bool valid)
    {
        var face = Open(Sfnt(("fvar", Fvar(firstAxis, instanceSize)), ("head", Head()), ("maxp", Maxp(1))), $"fvar-{firstAxis}-{instanceSize}");
        Assert.Equal(valid ? 1 : 0, new OT.Var.Fvar(face).AxisCount);
        Assert.Equal(valid ? 1 : 0, new OT.Var.Fvar(face).InstanceCount);
    }

    // ---- gvar ----

    /// <summary>
    /// <c>TupleVariationHeader::calculate_scalar</c> zeroes a tuple on a zero coordinate before it looks at an
    /// intermediate region, even an invalid one (whose axis is otherwise skipped). Found by the corruption fuzz:
    /// varc-ac01-conditional with a corrupted gvar offset makes a VARC leaf read such tuples, whose data runs past
    /// the glyph; HarfBuzz 15.2 never applies them and draws the glyph (extents -17,746,847,-840).
    /// </summary>
    [Fact]
    public void ZeroCoordinateZeroesIntermediateTuples()
    {
        byte[] data = File.ReadAllBytes(ApiFont("varc-ac01-conditional.ttf"));
        int n = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4));
        for (int i = 0; i < n; i++)
        {
            int r = 12 + (i * 16);
            if (BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(r)) == Tag.Create("gvar").Value)
            {
                int off = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(r + 8));
                BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(off + 14), 65532);
                BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(off + 26), 255);
            }
        }
        var font = new Font(new Face(data));
        Assert.True(font.TryGetGlyphExtents(1, out GlyphExtents e));
        Assert.Equal(new GlyphExtents(-17, 746, 847, -840), e);
    }

    // ---- DMAP ----

    // test-subset-cmap.c test_subset_DMAP: a cmap and a DMAP that overrides it.
    private static readonly byte[] DmapCmap =
    [
        0, 0, 0, 2,
        0, 3, 0, 10, 0, 0, 0, 20,
        0, 0, 0, 5, 0, 0, 0, 48,
        0, 12, 0, 0, 0, 0, 0, 28,
        0, 0, 0, 0, 0, 0, 0, 1,
        0, 0, 0, (byte)'A', 0, 0, 0, (byte)'B', 0, 0, 0, 1,
        0, 14, 0, 0, 0, 40, 0, 0, 0, 1,
        0, 0xFE, 0x0F, 0, 0, 0, 0, 0, 0, 0, 21,
        0, 0, 0, 3,
        0, 0, (byte)'A', 0, 3,
        0, 0, (byte)'B', 0, 3,
        0, 0, (byte)'C', 0, 3,
    ];

    private static readonly byte[] DmapTable =
    [
        0, 0, 0, 2,
        0, 3, 0, 10, 0, 0, 0, 20,
        0, 0, 0, 5, 0, 0, 0, 60,
        0, 12, 0, 0, 0, 0, 0, 40,
        0, 0, 0, 0, 0, 0, 0, 2,
        0, 0, 0, (byte)'A', 0, 0, 0, (byte)'A', 0, 0, 0, 4,
        0, 0, 0, (byte)'C', 0, 0, 0, (byte)'C', 0, 0, 0, 5,
        0, 14, 0, 0, 0, 38, 0, 0, 0, 1,
        0, 0xFE, 0x0F, 0, 0, 0, 21, 0, 0, 0, 29,
        0, 0, 0, 1, 0, 0, (byte)'B', 0,
        0, 0, 0, 1, 0, 0, (byte)'A', 0, 6,
    ];

    /// <summary>
    /// <c>cmap_accelerator_t</c>: DMAP mappings win over the cmap for nominal and variation glyphs; a DMAP that
    /// fails the cmap sanitizer is ignored (upstream test_subset_DMAP; the cut table checked against 15.2).
    /// </summary>
    [Fact]
    public void DmapOverridesTheCmap()
    {
        byte[] maxp = [0, 0, 0x50, 0, 0, 7];
        var font = new Font(Open(Sfnt(("DMAP", DmapTable), ("cmap", DmapCmap), ("maxp", maxp)), "dmap"));
        Assert.Equal((true, 4u), (font.TryGetNominalGlyph('A', out uint g), g));
        Assert.Equal((true, 2u), (font.TryGetNominalGlyph('B', out g), g));
        Assert.Equal((true, 5u), (font.TryGetNominalGlyph('C', out g), g));
        Assert.Equal((true, 6u), (font.TryGetVariationGlyph('A', 0xFE0F, out g), g));
        Assert.Equal((true, 2u), (font.TryGetVariationGlyph('B', 0xFE0F, out g), g));
        Assert.Equal((true, 3u), (font.TryGetVariationGlyph('C', 0xFE0F, out g), g));

        var cut = new Font(Open(Sfnt(("DMAP", DmapTable[..^1]), ("cmap", DmapCmap), ("maxp", maxp)), "dmap-cut"));
        Assert.Equal((true, 1u), (cut.TryGetNominalGlyph('A', out g), g));
        Assert.False(cut.TryGetNominalGlyph('C', out _));
        Assert.Equal((true, 3u), (cut.TryGetVariationGlyph('A', 0xFE0F, out g), g));
        Assert.Equal((true, 3u), (cut.TryGetVariationGlyph('C', 0xFE0F, out g), g));
        Assert.False(font.TryGetNominalGlyph('D', out _));
    }

    // ---- VARC ----

    /// <summary>Sets the length of table <paramref name="tag"/> in a single-face sfnt directory.</summary>
    private static byte[] WithTableLength(byte[] font, string tag, Func<int, int> length)
    {
        byte[] d = (byte[])font.Clone();
        int n = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(4));
        for (int i = 0; i < n; i++)
        {
            int r = 12 + (i * 16);
            if (BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(r)) == Tag.Create(tag).Value)
            {
                BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(r + 12), (uint)length((int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(r + 12))));
            }
        }
        return d;
    }

    /// <summary>
    /// <c>VARC::sanitize</c>: a VARC table one byte short of its glyph records' CFF2Index is dropped, so the
    /// composite glyph has neither VARC extents nor an outline (HarfBuzz 15.2: extents 50,803,837,-885 and
    /// 0,0,0,0), and a cut one falls back to glyf.
    /// </summary>
    [Fact]
    public void TruncatedVarcIsDropped()
    {
        byte[] data = File.ReadAllBytes(ApiFont("varc-ac00-ac01.ttf"));
        var font = new Font(new Face(data));
        Assert.True(font.TryGetGlyphExtents(1, out GlyphExtents e));
        Assert.Equal(new GlyphExtents(50, 803, 837, -885), e);
        var cut = new Font(new Face(WithTableLength(data, "VARC", l => l - 1)));
        Assert.True(cut.TryGetGlyphExtents(1, out e));
        Assert.Equal(default, e);
        var counter = new ContourCounter();
        cut.DrawGlyph(1, ref counter);
        Assert.Equal(0, counter.Contours);
        // Only the header: the offsets point past the end.
        Assert.True(new Font(new Face(WithTableLength(data, "VARC", _ => 24))).TryGetGlyphExtents(1, out e));
        Assert.Equal(default, e);

        // A file cut inside VARC (the corruption fuzz's variant): the table is dropped, and the glyph's own glyf
        // outline gives the extents (HarfBuzz 15.2: 90,698,750,-733).
        byte[] longer = File.ReadAllBytes(ApiFont("varc-coverage-longer.ttf"));
        Assert.True(new Font(new Face(longer.AsMemory(0, 1081))).TryGetGlyphExtents(10, out e));
        Assert.Equal(new GlyphExtents(90, 698, 750, -733), e);
    }

    // ---- CPAL, sbix ----

    [Fact]
    public void CpalWithColorRecordsPastTheEndIsDropped()
    {
        byte[] cpal = Cat(Be16(0, 2, 1, 2), Be32(14), Be16(0), Be32(0xFF0000FF, 0x00FF00FF));
        Assert.Equal(1, OtColor.PaletteCount(Open(Sfnt(("CPAL", cpal), ("head", Head()), ("maxp", Maxp(1))), "cpal-ok")));
        Assert.Equal(0, OtColor.PaletteCount(Open(Sfnt(("CPAL", cpal[..^1]), ("head", Head()), ("maxp", Maxp(1))), "cpal-cut")));
    }

    [Fact]
    public void SbixStrikesNeedAnOffsetPerGlyph()
    {
        // One strike with offsets for 3 glyphs (+1): fine for 3 glyphs, rejected for 4.
        byte[] sbix = Cat(Be16(1, 1), Be32(1, 12), Be16(72, 72), Be32(20, 20, 20, 20));
        Assert.True(OtColor.HasPng(Open(Sfnt(("head", Head()), ("maxp", Maxp(3)), ("sbix", sbix)), "sbix-3")));
        Assert.False(OtColor.HasPng(Open(Sfnt(("head", Head()), ("maxp", Maxp(4)), ("sbix", sbix)), "sbix-4")));
    }

    // ---- COLR ----

    private static int TableOffset(byte[] font, string tag)
    {
        int n = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (int i = 0; i < n; i++)
        {
            int rec = 12 + (i * 16);
            if (BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(rec)) == Tag.Create(tag).Value)
            {
                return (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(rec + 8));
            }
        }
        throw new InvalidOperationException(tag);
    }

    [Fact]
    public void TruncatedColorLineDropsColr()
    {
        // colr-short-colorline.ttf: a color line whose stops run past the table. HarfBuzz 15.2 rejects
        // the whole COLR (15.0 painted it).
        var face = new Face(File.ReadAllBytes(ApiFont("colr-short-colorline.ttf")));
        Assert.False(OtColor.HasPaint(face));
        Assert.False(OtColor.GlyphHasPaint(face, 1));
    }

    [Fact]
    public void NullBaseGlyphPaintIsStillAPaint()
    {
        // A BaseGlyphPaintRecord with a null paint offset is HarfBuzz's Null paint: the glyph has paint
        // (and paints nothing inside its clip box).
        byte[] font = File.ReadAllBytes(ApiFont("colr-color-line-no-length.ttf"));
        int colr = TableOffset(font, "COLR");
        int list = colr + (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(colr + 14));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(list + 4)));
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(list + 6), 0);
        Face face = Open(font, "colr-null-paint");
        Assert.True(OtColor.GlyphHasPaint(face, 1));
        var calls = new Calls();
        new Font(face).PaintGlyph(1, ref calls, 0, Color.Black);
        Assert.Equal(["clip_rect", "pop_clip"], calls.Items.Where(c => c is not ("transform" or "pop_transform")));
    }

    [Fact]
    public void ColorStopAlphaRoundsHalfAwayFromZero()
    {
        // colr-negative-radii.ttf with the color records at CPAL offset 4: the one color is 00 01 00 01
        // (alpha 1); a stop with alpha 0.5 gets roundf (0.5) = 1, not banker's 0.
        byte[] font = File.ReadAllBytes(ApiFont("colr-negative-radii.ttf"));
        int cpal = TableOffset(font, "CPAL");
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(cpal + 8), 4);
        var calls = new Calls();
        new Font(Open(font, "colr-alpha-rounding")).PaintGlyph(1, ref calls, 0, Color.Black);
        Assert.Contains("radial 00010000 00010001 00010001", calls.Items);
    }

    private struct Calls() : IPaintFuncs
    {
        public readonly List<string> Items = [];

        public readonly void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy) => Items.Add("transform");

        public readonly void PopTransform() => Items.Add("pop_transform");

        public readonly bool ColorGlyph(uint glyph, Font font) => false;

        public readonly void PushClipGlyph(uint glyph, Font font) => Items.Add("clip_glyph");

        public readonly void PushClipRectangle(float xMin, float yMin, float xMax, float yMax) => Items.Add("clip_rect");

        public readonly void PopClip() => Items.Add("pop_clip");

        public readonly void Color(bool isForeground, Color color) => Items.Add("color");

        public readonly bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents) => true;

        public readonly void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2) => Items.Add("linear");

        public readonly void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1) =>
            Items.Add("radial " + string.Join(' ', colorLine.Stops.ToArray().Select(s => s.Color.Value.ToString("X8", System.Globalization.CultureInfo.InvariantCulture))));

        public readonly void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle) => Items.Add("sweep");

        public readonly void PushGroup() => Items.Add("group");

        public readonly void PopGroup(CompositeMode mode) => Items.Add("pop_group");

        public readonly bool CustomPaletteColor(uint colorIndex, out Color color)
        {
            color = default;
            return false;
        }
    }

    // ---- glyf, gvar ----

    /// <summary>head/maxp/hhea/hmtx/loca/glyf for the given glyphs (short loca).</summary>
    private static byte[] GlyfFont(params byte[][] glyphs)
    {
        var glyf = new List<byte>();
        var loca = new List<int>();
        foreach (byte[] g in glyphs)
        {
            loca.Add(glyf.Count / 2);
            glyf.AddRange(g);
            if (glyf.Count % 2 != 0)
            {
                glyf.Add(0);
            }
        }
        loca.Add(glyf.Count / 2);
        byte[] hhea = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(hhea, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), (ushort)glyphs.Length);
        byte[] hmtx = [.. Enumerable.Range(0, glyphs.Length).SelectMany(_ => Be16(500, 0))];
        return Sfnt(("glyf", [.. glyf]), ("head", Head()), ("hhea", hhea), ("hmtx", hmtx), ("loca", Be16([.. loca])), ("maxp", Maxp(glyphs.Length)));
    }

    /// <summary>A one-contour triangle (all on-curve points, word coordinates).</summary>
    private static byte[] Triangle(int x0, int x1) => Cat(Be16(1, x0, 0, x1, 100, 2, 0), [1, 1, 1], Be16(x0, x1 - x0, -(x1 - x0) / 2, 0, 0, 100));

    private static byte[] Composite(params (int Flags, int Glyph, byte[] Args)[] components) =>
        Cat(Be16(0xFFFF, 0, 0, 0, 0), [.. components.SelectMany(c => Cat(Be16(c.Flags, c.Glyph), c.Args))]);

    private static int Contours(Font font, uint glyph)
    {
        var sink = new ContourCounter();
        font.DrawGlyph(glyph, ref sink);
        return sink.Contours;
    }

    private struct ContourCounter : IGlyphOutlineSink
    {
        public int Contours;

        public void MoveTo(float x, float y) => Contours++;

        public readonly void LineTo(float x, float y) { }

        public readonly void QuadraticTo(float cx, float cy, float x, float y) { }

        public readonly void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) { }

        public readonly void Close() { }
    }

    [Fact]
    public void CompositeRecordsThatDoNotFitEndTheComponents()
    {
        const int ArgsAreXy = 0x2, Words = 0x1, More = 0x20;
        // Two components, the second claiming word arguments the glyph does not hold.
        byte[] ok = Composite((ArgsAreXy | More, 1, [0, 0]), (ArgsAreXy, 1, [10, 0]));
        byte[] cut = Composite((ArgsAreXy | More, 1, [0, 0]), (ArgsAreXy | Words, 1, [10, 0]));
        Assert.Equal(2, Contours(new Font(Open(GlyfFont([], Triangle(0, 100), ok), "glyf-composite-ok")), 2));
        Assert.Equal(1, Contours(new Font(Open(GlyfFont([], Triangle(0, 100), cut), "glyf-composite-cut")), 2));
    }

    [Fact]
    public void ComponentCyclesAreSkippedNotFailed()
    {
        const int ArgsAreXy = 0x2, More = 0x20;
        // Glyph 2 = triangle (glyph 1) + glyph 3; glyph 3 = glyph 2: the decycler skips the cycle and
        // the outline keeps every triangle it reached (a too-deep nesting would fail the whole glyph).
        byte[] two = Composite((ArgsAreXy | More, 1, [0, 0]), (ArgsAreXy, 3, [0, 0]));
        byte[] three = Composite((ArgsAreXy, 2, [0, 0]));
        Assert.True(Contours(new Font(Open(GlyfFont([], Triangle(0, 100), two, three), "glyf-cycle")), 2) > 0);
    }

    [Fact]
    public void LargeCoordinatesAccumulateAsIntegers()
    {
        // read_points sums deltas in int: 1000 points stepping by 32767 reach 3.3e7, past float precision.
        int n = 1000;
        var flags = Enumerable.Repeat((byte)0x21, n).ToArray(); // on-curve, x word, y same
        byte[] glyph = Cat(Be16(1, 0, 0, 0, 0, n - 1, 0), flags, Be16([.. Enumerable.Repeat(32767, n)]));
        var font = new Font(Open(GlyfFont([], glyph), "glyf-big"));
        var sink = new LastPoint();
        font.DrawGlyph(1, ref sink);
        Assert.Equal(32767f * n, sink.MaxX);
    }

    private struct LastPoint : IGlyphOutlineSink
    {
        public float MaxX;

        public void MoveTo(float x, float y) => MaxX = Math.Max(MaxX, x);

        public void LineTo(float x, float y) => MaxX = Math.Max(MaxX, x);

        public void QuadraticTo(float cx, float cy, float x, float y) => MaxX = Math.Max(MaxX, Math.Max(cx, x));

        public readonly void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) { }

        public readonly void Close() { }
    }
}
