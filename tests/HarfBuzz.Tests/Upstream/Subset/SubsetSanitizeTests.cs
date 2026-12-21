using System.Buffers.Binary;
using System.Security.Cryptography;
using HarfBuzz.Subset;
using HarfBuzz.Tests.ShapeSuite;

namespace HarfBuzz.Tests.Upstream.Subset;

/// <summary>
/// <c>hb_subset_or_fail</c> on corrupt fonts, as HarfBuzz 15.2: a source table that fails its sanitize fails the subset
/// (<c>_hb_subset_table</c>), and a subset that succeeds is byte-identical with 15.2's. Each case corrupts an upstream
/// test font; the expected results (failure, or the first 8 bytes of the output's SHA-256) come from a 15.2 build with
/// hb-subset (<c>tests/HarfBuzz.NativeTests</c>' <c>SubsetDifferentialTests</c> runs the same comparison as a fuzz).
/// Mode 0 keeps U+0020..U+007E and glyphs 0-3; mode 1 also sets RETAIN_GIDS | NO_HINTING | DESUBROUTINIZE |
/// NAME_LEGACY and pins every axis to its default; mode 2 is mode 0 with glyphs 0-1999.
/// </summary>
public sealed class SubsetSanitizeTests
{
    private static string TestDir => Path.GetDirectoryName(Path.GetDirectoryName(ShapeTestFiles.ReferenceRoot))!;

    public static TheoryData<string, string, string, string, int, string?> Cases => new()
    {
        // GDEF and OS/2 that fail their sanitize fail the whole subset.
        { "gdef-cut", "subset/data/fonts/AlegreyaSans-BlackItalic.ttf", "GDEF", "cut:782", 0, null },
        { "os2-cut", "subset/data/fonts/Roboto-Regular.abc.ttf", "OS/2", "cut:34", 0, null },
        // STAT's axis value offset array is an NN offset; an unknown axis value format is kept as a null offset.
        { "stat-nn-offset", "api/fonts/TestCFF2VF.otf", "STAT", "24:260,12:1", 1, "faaaeaf44fefd705" },
        // An unknown COLR paint format subsets to a null paint (hb_subset_context_t::default_return_value).
        { "colr-unknown-paint", "api/fonts/colr-clip-rounding.ttf", "COLR", "36:3,48:36,12:2", 0, "ae97f936489ee82a" },
        // Unsorted Coverage ranges sort by first, last, then value (RangeRecord::cmp_range).
        { "gpos-unsorted-coverage", "subset/data/fonts/Muli-ABC.ttf", "GPOS", "116:8", 0, "54a2f085437b72e6" },
        // A blend over a VarData without regions leaves a plain number (blend_arg_t::blending).
        { "cff2-blend-no-regions", "api/fonts/cff2_dehint_vsindex.otf", "CFF2", "", 1, "aeebaf8f5080eb81" },
        // Coalesced charstring tokens keep the bytes of an explicit CFF2 endchar.
        { "cff2-explicit-endchar", "api/fonts/cff2_dehint_vsindex.otf", "CFF2", "86:3601", 0, "138e9241d211b707" },
        // A glyph shorter than its header is EMPTY (the Null GlyphHeader) and copied as is.
        { "glyf-short-glyph", "subset/data/fonts/AlegreyaSans-BlackItalic.ttf", "loca", "10:4,38:275,60:65528", 0, "5f65a58369980867" },
        // Outside GLYF the cubic flag is cleared as the points are read (SimpleGlyph::read_flags).
        { "glyf-cubic-flag", "subset/data/fonts/AnekBangla-subset.ttf", "glyf", "28:b248", 1, "443a6e577f068292" },
        // CPAL color records past numColorRecords are the Null color.
        { "cpal-past-records", "api/fonts/adwaita.ttf", "CPAL", "6:1", 2, "961819a9c6dbfd6c" },
        // An unknown ClipBox format subsets to a null clip box.
        { "colr-clipbox-unknown", "subset/data/fonts/COLRv1-alpha.ttf", "COLR", "129:b70", 2, "03dec372953d5255" },
        // COLR's base glyph records are at an NN offset: 0 is the start of the table.
        { "colr-nn-base-glyphs", "api/fonts/colr-phantom-rows.ttf", "COLR", "2:2", 0, "2eb3a9378997be76" },
        // A caret whose device table is not copied (an out-of-range variation index) is dropped (CaretValueFormat3::subset).
        { "caret-null-device", "subset/data/fonts/AnekBangla-subset.ttf", "GDEF", "130:8", 0, "1e50ddef08a83b78" },
        // cmap 4 collect_mapping skips glyph array zeros only: a delta that wraps to glyph 0 still maps.
        { "cmap-delta-to-zero", "api/fonts/feature-variation-universal.ttf", "cmap", "14:65535,44:65531", 0, "a914efb10691fed0" },
        // MathGlyphInfo's extendedShapeCoverage takes at most num_glyphs coverage entries (hb_take).
        { "math-coverage-take", "api/fonts/MathTestFontPartial3.otf", "MATH", "20:8,34:51,48:5", 0, "5585b7128e01ba79" },
        // An INDEX whose last offset is 0 has a size past the table (CFFIndex::get_size), so the Top DICT INDEX is Null.
        { "cff-name-last-offset-zero", "subset/data/fonts/gpos5_font1.otf", "CFF ", "4:7", 0, null },
        // A corrupt loca makes glyph 1 a composite of glyph 2, which is a composite of glyph 1: instancing walks the
        // cycle until hb_decycler_t's tortoise meets a repeated glyph (not at the first repeat), which sets the bounding
        // box and maxp's maxComponentDepth (4).
        { "glyf-composite-cycle", "api/fonts/SourceSansVariable-Roman-nohvar-41,C1.ttf", "loca", "0:65532,2:40", 1, "8efd10169c8e0f05" },
        // A Font DICT INDEX item with reversed offsets is the null bytes, which fail hb_ubytes_t::sanitize.
        { "cff2-reversed-fdarray", "api/fonts/cff2-nested-delta.otf", "CFF2", "121:b160", 0, null },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void CorruptFontSubsetsLikeHarfBuzz(string name, string font, string tag, string spec, int mode, string? expected)
    {
        byte[] data = Corrupt(File.ReadAllBytes(Path.Combine(TestDir, font)), tag, spec);
        var face = new Face(data);
        var input = new SubsetInput();
        input.Unicodes.AddRange(0x20, 0x7E);
        input.Glyphs.AddRange(0, mode == 2 ? 1999u : 3u);
        if (mode == 1)
        {
            input.Flags = SubsetFlags.RetainGids | SubsetFlags.NoHinting | SubsetFlags.Desubroutinize | SubsetFlags.NameLegacy;
            input.PinAllAxesToDefault(face);
        }
        byte[]? output = Subsetter.Subset(face, input);
        string? actual = output is null ? null : Convert.ToHexStringLower(SHA256.HashData(output))[..16];
        Assert.True(expected == actual, $"{name}: expected {expected ?? "failure"}, got {actual ?? "failure"}");
    }

    /// <summary>Applies <c>off:u16</c>, <c>off:bBYTE</c> and <c>cut:LENGTH</c> (the table record's length) to table <paramref name="tag"/>.</summary>
    private static byte[] Corrupt(byte[] d, string tag, string spec)
    {
        int n = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(4));
        for (int i = 0; i < n; i++)
        {
            int rec = 12 + (i * 16);
            if (new Tag(BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(rec))).ToString() != tag)
            {
                continue;
            }
            int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(rec + 8));
            foreach (string part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] kv = part.Split(':');
                if (kv[0] == "cut")
                {
                    BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(rec + 12), uint.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture));
                }
                else if (kv[1].StartsWith('b'))
                {
                    d[offset + int.Parse(kv[0], System.Globalization.CultureInfo.InvariantCulture)] = byte.Parse(kv[1][1..], System.Globalization.CultureInfo.InvariantCulture);
                }
                else
                {
                    BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(offset + int.Parse(kv[0], System.Globalization.CultureInfo.InvariantCulture)),
                        ushort.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }
        return d;
    }

    // Not a corruption: LigatureSubst keeps a covered glyph only for a ligature whose glyph and components are all
    // retained (LigatureSet::intersects_lig_glyph), not for one whose components are missing. Expected: 15.2's
    // subset of these code points.
    [Fact]
    public void LigatureCoverageNeedsComponents()
    {
        var face = new Face(File.ReadAllBytes(Path.Combine(TestDir, "subset/data/fonts/bad-gsub.otf")));
        var input = new SubsetInput();
        foreach (uint u in (uint[])[0x61, 0x62, 0x63, 0x64, 0x65, 0x67, 0x68, 0x69, 0x6b, 0x6c, 0x6d, 0x6e, 0x7a]) input.Unicodes.Add(u);
        byte[]? result = Subsetter.Subset(face, input);
        Assert.NotNull(result);
        Assert.Equal("d66877f483b10933", Convert.ToHexStringLower(SHA256.HashData(result))[..16]);
    }
}
