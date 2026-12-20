// Port of test/api/test-buffer.c. Not ported: unicode funcs and user data / destroy callbacks (C object
// lifetime; C# buffers have no hb_unicode_funcs_t or user data) and the NULL-array returns of empty getters.
using System.Text;
using static HarfBuzz.Tests.Upstream.ApiFonts;

namespace HarfBuzz.Tests.Upstream;

public sealed class BufferTests
{
    private static readonly byte[] s_utf8 = [(byte)'a', (byte)'b', 0xF0, 0xA0, 0x80, 0x80, (byte)'d', (byte)'e', (byte)'f', (byte)'g'];
    private static readonly char[] s_utf16 = ['a', 'b', (char)0xD840, (char)0xDC00, 'd', 'e', 'f', 'g'];
    private static readonly uint[] s_utf32 = ['a', 'b', 0x20000, 'd', 'e', 'f', 'g'];

    public enum BufferType { Empty, OneByOne, Utf32, Utf16, Utf8 }

    public static TheoryData<BufferType> BufferTypes => [BufferType.Empty, BufferType.OneByOne, BufferType.Utf32, BufferType.Utf16, BufferType.Utf8];

    private static Buffer Fixture(BufferType type)
    {
        var b = new Buffer();
        switch (type)
        {
            case BufferType.Empty:
                break;
            case BufferType.OneByOne:
                for (uint i = 1; i < s_utf32.Length - 1; i++)
                {
                    b.Add(s_utf32[i], i);
                }
                break;
            case BufferType.Utf32:
                b.AddUtf32(s_utf32, 1, s_utf32.Length - 2);
                break;
            case BufferType.Utf16:
                b.AddUtf16(s_utf16, 1, s_utf16.Length - 2);
                break;
            case BufferType.Utf8:
                b.AddUtf8(s_utf8, 1, s_utf8.Length - 2);
                break;
        }
        return b;
    }

    [Theory]
    [MemberData(nameof(BufferTypes))]
    public void test_buffer_properties(BufferType type)
    {
        Buffer b = Fixture(type);
        Assert.Equal(Direction.Invalid, b.Direction);
        Assert.Equal(Script.Invalid, b.Script);
        Assert.True(b.Language.IsInvalid);

        b.Direction = Direction.RightToLeft;
        Assert.Equal(Direction.RightToLeft, b.Direction);
        b.Script = Script.Arabic;
        Assert.Equal(Script.Arabic, b.Script);
        b.Language = Language.FromString("fa");
        Assert.Equal(Language.FromString("Fa"), b.Language);
        b.Flags = BufferFlags.BeginningOfText;
        Assert.Equal(BufferFlags.BeginningOfText, b.Flags);
        b.ReplacementCodepoint = uint.MaxValue;
        Assert.Equal(uint.MaxValue, b.ReplacementCodepoint);

        // clear_contents clears these properties ...
        b.ClearContents();
        Assert.Equal(Direction.Invalid, b.Direction);
        Assert.Equal(Script.Invalid, b.Script);
        Assert.True(b.Language.IsInvalid);
        // ... but not these.
        Assert.NotEqual(BufferFlags.Default, b.Flags);
        Assert.NotEqual(Buffer.DefaultReplacementCodepoint, b.ReplacementCodepoint);

        b.Direction = Direction.RightToLeft;
        b.Script = Script.Arabic;
        b.Language = Language.FromString("fa");
        b.Flags = BufferFlags.BeginningOfText;
        b.ReplacementCodepoint = uint.MaxValue;
        b.Reset();
        Assert.Equal(Direction.Invalid, b.Direction);
        Assert.Equal(Script.Invalid, b.Script);
        Assert.True(b.Language.IsInvalid);
        Assert.Equal(BufferFlags.Default, b.Flags);
        Assert.Equal(Buffer.DefaultReplacementCodepoint, b.ReplacementCodepoint);
    }

    [Fact]
    public void test_buffer_create_similar()
    {
        var b = new Buffer
        {
            Flags = BufferFlags.BeginningOfText | BufferFlags.EndOfText,
            ClusterLevel = ClusterLevel.Characters,
            ReplacementCodepoint = 0x25CC,
            InvisibleGlyph = 3,
            NotFoundGlyph = 4,
            NotFoundVariationSelectorGlyph = 5,
            RandomState = 23,
        };
        b.AddUtf8("abc"u8);

        Buffer similar = Buffer.CreateSimilar(b);
        Assert.NotSame(b, similar);
        Assert.Equal(0, similar.Length);
        Assert.Equal(ContentType.Invalid, similar.ContentType);
        Assert.Equal(BufferFlags.BeginningOfText | BufferFlags.EndOfText, similar.Flags);
        Assert.Equal(ClusterLevel.Characters, similar.ClusterLevel);
        Assert.Equal(0x25CCu, similar.ReplacementCodepoint);
        Assert.Equal(3u, similar.InvisibleGlyph);
        Assert.Equal(4u, similar.NotFoundGlyph);
        Assert.Equal(5u, similar.NotFoundVariationSelectorGlyph);
        Assert.Equal(1u, similar.RandomState);

        b.ClearContents();
        Assert.Equal(0, b.Length);
        Assert.Equal(ContentType.Invalid, b.ContentType);
        Assert.Equal(BufferFlags.BeginningOfText | BufferFlags.EndOfText, b.Flags);
        Assert.Equal(ClusterLevel.Characters, b.ClusterLevel);
        Assert.Equal(0x25CCu, b.ReplacementCodepoint);
        Assert.Equal(3u, b.InvisibleGlyph);
        Assert.Equal(4u, b.NotFoundGlyph);
        Assert.Equal(5u, b.NotFoundVariationSelectorGlyph);
        Assert.Equal(1u, b.RandomState);

        b.RandomState = 23;
        b.Reset();
        Assert.Equal(0, b.Length);
        Assert.Equal(ContentType.Invalid, b.ContentType);
        Assert.Equal(BufferFlags.Default, b.Flags);
        Assert.Equal(ClusterLevel.MonotoneGraphemes, b.ClusterLevel);
        Assert.Equal(Buffer.DefaultReplacementCodepoint, b.ReplacementCodepoint);
        Assert.Equal(0u, b.InvisibleGlyph);
        Assert.Equal(0u, b.NotFoundGlyph);
        Assert.Equal(uint.MaxValue, b.NotFoundVariationSelectorGlyph);
        Assert.Equal(1u, b.RandomState);
    }

    private static int ShapeBufferMessage(Buffer buffer, Font font)
    {
        buffer.AddUtf8("fi"u8);
        buffer.GuessSegmentProperties();
        Shaper.Shape(font, buffer);
        return buffer.Length;
    }

    [Fact]
    public void test_buffer_message_lifetime()
    {
        Font font = Font("fonts/Roboto-Regular.gsub.fi.ttf");
        var buffer = new Buffer();
        int first = 0, second = 0;
        buffer.MessageFunc = (_, _, message) => { first++; return !message.StartsWith("start lookup", StringComparison.Ordinal); };
        Assert.Equal(2, ShapeBufferMessage(buffer, font));
        Assert.True(first > 0);
        int calls = first;

        buffer.ClearContents();
        Assert.Equal(2, ShapeBufferMessage(buffer, font));
        Assert.True(first > calls);
        calls = first;

        buffer.Reset();
        Assert.Equal(2, ShapeBufferMessage(buffer, font));
        Assert.True(first > calls);

        buffer.MessageFunc = (_, _, message) => { second++; return !message.StartsWith("start lookup", StringComparison.Ordinal); };
        buffer.ClearContents();
        Assert.Equal(2, ShapeBufferMessage(buffer, font));
        Assert.True(second > 0);
        calls = second;

        buffer.MessageFunc = null;
        buffer.ClearContents();
        Assert.Equal(1, ShapeBufferMessage(buffer, font));
        Assert.Equal(calls, second);
    }

    [Theory]
    [MemberData(nameof(BufferTypes))]
    public void test_buffer_contents(BufferType type)
    {
        Buffer b = Fixture(type);
        if (type == BufferType.Empty)
        {
            Assert.Equal(0, b.Length);
            return;
        }
        int len = b.Length;
        Span<GlyphInfo> glyphs = b.GlyphInfos;
        Assert.Equal(len, glyphs.Length);
        Assert.Equal(5, len);
        for (int i = 0; i < len; i++)
        {
            Assert.Equal(0u, glyphs[i].Mask);
        }
        for (int i = 0; i < len; i++)
        {
            uint cluster = (uint)(1 + i);
            if (i >= 2)
            {
                if (type == BufferType.Utf16)
                {
                    cluster++;
                }
                else if (type == BufferType.Utf8)
                {
                    cluster += 3;
                }
            }
            Assert.Equal(s_utf32[1 + i], glyphs[i].Codepoint);
            Assert.Equal(cluster, glyphs[i].Cluster);
        }

        void Check(Func<int, uint> expected)
        {
            Span<GlyphInfo> g = b.GlyphInfos;
            for (int i = 0; i < len; i++)
            {
                Assert.Equal(expected(i), g[i].Codepoint);
            }
        }

        b.Reverse();
        Check(i => s_utf32[len - i]);
        b.Reverse();
        Check(i => s_utf32[1 + i]);
        b.ReverseClusters();
        Check(i => s_utf32[len - i]);
        b.ReverseClusters();
        Check(i => s_utf32[1 + i]);

        // Now form a cluster and test again.
        b.GlyphInfos[2].Cluster = b.GlyphInfos[1].Cluster;
        b.Reverse();
        Check(i => s_utf32[len - i]);
        b.Reverse();
        Check(i => s_utf32[1 + i]);
        b.ReverseClusters();
        Check(i =>
        {
            int j = len - 1 - i;
            j = j == 1 ? 2 : j == 2 ? 1 : j;
            return s_utf32[1 + j];
        });
        b.ReverseClusters();
        Check(i => s_utf32[1 + i]);

        // Enlarge.
        Assert.True(b.SetLength(10));
        Assert.Equal(10, b.Length);
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(s_utf32[1 + i], b.GlyphInfos[i].Codepoint);
        }
        for (int i = 5; i < 10; i++)
        {
            Assert.Equal(0u, b.GlyphInfos[i].Codepoint);
        }
        // Shrink.
        Assert.True(b.SetLength(3));
        Assert.Equal(3, b.Length);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(s_utf32[1 + i], b.GlyphInfos[i].Codepoint);
        }
        Assert.True(b.Ok);
        b.Reset();
        Assert.Equal(0, b.Length);
    }

    [Theory]
    [MemberData(nameof(BufferTypes))]
    public void test_buffer_positions(BufferType type)
    {
        Buffer b = Fixture(type);
        int len = b.Length;
        Span<GlyphPosition> positions = b.GlyphPositions;
        Assert.Equal(len, positions.Length);
        foreach (GlyphPosition p in positions)
        {
            Assert.Equal(default, p);
        }
        b.Reset();
        Assert.Equal(0, b.Length);
    }

    [Fact]
    public void test_buffer_diff_positions()
    {
        var buffer = new Buffer();
        var reference = new Buffer();
        buffer.Add(1, 0);
        reference.Add(1, 0);
        buffer.ContentType = ContentType.Glyphs;
        reference.ContentType = ContentType.Glyphs;
        buffer.GlyphPositions[0].XAdvance = int.MinValue;
        reference.GlyphPositions[0].XAdvance = int.MaxValue;
        Assert.True((buffer.Diff(reference, uint.MaxValue, 1) & BufferDiffFlags.PositionMismatch) != 0);
    }

    private static void CheckAddedPositionsZero(Buffer b)
    {
        b.AddUtf8("a"u8);
        Span<GlyphPosition> pos = b.GlyphPositions;
        Assert.Equal(1, pos.Length);
        Assert.Equal(0, pos[0].XAdvance);
        b.AddUtf8("bcdefghijklmnopqrstuvwxyz"u8);
        b.Add('z', 0);
        pos = b.GlyphPositions;
        Assert.Equal(27, pos.Length);
        for (int i = 1; i < pos.Length; i++)
        {
            Assert.Equal(default, pos[i]);
        }
    }

    [Fact]
    public void test_buffer_added_positions()
    {
        var b = new Buffer();
        CheckAddedPositionsZero(b);
        Span<GlyphPosition> pos = b.GlyphPositions;
        for (int i = 0; i < pos.Length; i++)
        {
            pos[i] = new GlyphPosition { XAdvance = 1000 + i, YAdvance = 1000 + i, XOffset = 1000 + i, YOffset = 1000 + i };
        }
        b.Reset();
        CheckAddedPositionsZero(b);
        b.ClearContents();
        CheckAddedPositionsZero(b);
    }

    [Fact]
    public void test_buffer_allocation()
    {
        var b = new Buffer();
        Assert.Equal(0, b.Length);
        Assert.True(b.PreAllocate(100));
        Assert.Equal(0, b.Length);
        Assert.True(b.Ok);

        // A huge allocation fails.
        Assert.False(b.PreAllocate(int.MaxValue));
        Assert.Equal(0, b.Length);
        Assert.False(b.Ok);

        // A small one again.
        Assert.True(b.PreAllocate(50));
        Assert.Equal(0, b.Length);
        Assert.False(b.Ok);

        b.Reset();
        Assert.True(b.Ok);
        Assert.False(b.PreAllocate((int)((uint.MaxValue / 20) + 1)));
        Assert.False(b.Ok);
        b.Reset();
        Assert.True(b.Ok);
    }

    [Fact]
    public void test_buffer_utf8_conversion()
    {
        (byte[] Utf8, uint[] Codepoints)[] tests =
        [
            ([(byte)'a', 0xC3, 0x87], [uint.MaxValue]),
            ([(byte)'a', 0xC3, 0x87, (byte)'b'], [0xC7]),
            ([(byte)'a', (byte)'b', 0xC3, (byte)'c', (byte)'d'], ['b', uint.MaxValue, 'c']),
            ([(byte)'a', (byte)'b', 0xC3, 0xC2, 0xC1, (byte)'c', (byte)'d'], ['b', uint.MaxValue, uint.MaxValue, uint.MaxValue, 'c']),
        ];
        var b = new Buffer { ReplacementCodepoint = uint.MaxValue };
        foreach (var test in tests)
        {
            b.ClearContents();
            b.AddUtf8(test.Utf8, 1, test.Utf8.Length - 2);
            Assert.Equal(test.Codepoints, b.GlyphInfos.ToArray().Select(g => g.Codepoint));
        }
    }

    // Adapted from glib/glib/tests/utf8-validate.c.
    private static readonly (byte[] Utf8, int MaxLen, uint Offset, bool Valid)[] s_utf8ValidityTests =
    [
        ([97, 98, 99, 100, 101], -1, 5, true),
        ([97, 98, 99, 100, 101], 3, 3, true),
        ([97, 98, 99, 100, 101], 5, 5, true),
        ([194, 169, 194, 169, 194, 169], -1, 6, true),
        ([194, 169, 194, 169, 194, 169], 1, 0, false),
        ([194, 169, 194, 169, 194, 169], 2, 2, true),
        ([194, 169, 194, 169, 194, 169], 3, 2, false),
        ([194, 169, 194, 169, 194, 169], 4, 4, true),
        ([194, 169, 194, 169, 194, 169], 5, 4, false),
        ([194, 169, 194, 169, 194, 169], 6, 6, true),
        ([226, 137, 160, 226, 137, 160], -1, 6, true),
        ([226, 137, 160, 226, 137, 160], 1, 0, false),
        ([226, 137, 160, 226, 137, 160], 2, 0, false),
        ([226, 137, 160, 226, 137, 160], 3, 3, true),
        ([226, 137, 160, 226, 137, 160], 4, 3, false),
        ([226, 137, 160, 226, 137, 160], 5, 3, false),
        ([226, 137, 160, 226, 137, 160], 6, 6, true),
        ([206, 186, 225, 189, 185, 207, 131, 206, 188, 206, 181], -1, 11, true),
        ([0], -1, 0, true),
        ([194, 128], -1, 2, true),
        ([224, 160, 128], -1, 3, true),
        ([240, 144, 128, 128], -1, 4, true),
        ([248, 136, 128, 128, 128], -1, 0, false),
        ([252, 132, 128, 128, 128, 128], -1, 0, false),
        ([127], -1, 1, true),
        ([223, 191], -1, 2, true),
        ([239, 191, 191], -1, 0, true),
        ([244, 143, 191, 191], -1, 0, true),
        ([244, 144, 191, 191], -1, 0, false),
        ([247, 191, 191, 191], -1, 0, false),
        ([251, 191, 191, 191, 191], -1, 0, false),
        ([253, 191, 191, 191, 191, 191], -1, 0, false),
        ([237, 159, 191], -1, 3, true),
        ([237, 160, 128], -1, 0, false),
        ([237, 191, 191], -1, 0, false),
        ([238, 128, 128], -1, 3, true),
        ([239, 191, 189], -1, 3, true),
        ([244, 143, 191, 191], -1, 0, true),
        ([128], -1, 0, false),
        ([191], -1, 0, false),
        ([128, 191], -1, 0, false),
        ([128, 191, 128], -1, 0, false),
        ([128, 191, 128, 191], -1, 0, false),
        ([128, 191, 128, 191, 128], -1, 0, false),
        ([128, 191, 128, 191, 128, 191], -1, 0, false),
        ([128, 191, 128, 191, 128, 191, 128], -1, 0, false),
        ([128], -1, 0, false),
        ([129], -1, 0, false),
        ([130], -1, 0, false),
        ([131], -1, 0, false),
        ([132], -1, 0, false),
        ([133], -1, 0, false),
        ([134], -1, 0, false),
        ([135], -1, 0, false),
        ([136], -1, 0, false),
        ([137], -1, 0, false),
        ([138], -1, 0, false),
        ([139], -1, 0, false),
        ([140], -1, 0, false),
        ([141], -1, 0, false),
        ([142], -1, 0, false),
        ([143], -1, 0, false),
        ([144], -1, 0, false),
        ([145], -1, 0, false),
        ([146], -1, 0, false),
        ([147], -1, 0, false),
        ([148], -1, 0, false),
        ([149], -1, 0, false),
        ([150], -1, 0, false),
        ([151], -1, 0, false),
        ([152], -1, 0, false),
        ([153], -1, 0, false),
        ([154], -1, 0, false),
        ([155], -1, 0, false),
        ([156], -1, 0, false),
        ([157], -1, 0, false),
        ([158], -1, 0, false),
        ([159], -1, 0, false),
        ([160], -1, 0, false),
        ([161], -1, 0, false),
        ([162], -1, 0, false),
        ([163], -1, 0, false),
        ([164], -1, 0, false),
        ([165], -1, 0, false),
        ([166], -1, 0, false),
        ([167], -1, 0, false),
        ([168], -1, 0, false),
        ([169], -1, 0, false),
        ([170], -1, 0, false),
        ([171], -1, 0, false),
        ([172], -1, 0, false),
        ([173], -1, 0, false),
        ([174], -1, 0, false),
        ([175], -1, 0, false),
        ([176], -1, 0, false),
        ([177], -1, 0, false),
        ([178], -1, 0, false),
        ([179], -1, 0, false),
        ([180], -1, 0, false),
        ([181], -1, 0, false),
        ([182], -1, 0, false),
        ([183], -1, 0, false),
        ([184], -1, 0, false),
        ([185], -1, 0, false),
        ([186], -1, 0, false),
        ([187], -1, 0, false),
        ([188], -1, 0, false),
        ([189], -1, 0, false),
        ([190], -1, 0, false),
        ([191], -1, 0, false),
        ([192, 32], -1, 0, false),
        ([193, 32], -1, 0, false),
        ([194, 32], -1, 0, false),
        ([195, 32], -1, 0, false),
        ([196, 32], -1, 0, false),
        ([197, 32], -1, 0, false),
        ([198, 32], -1, 0, false),
        ([199, 32], -1, 0, false),
        ([200, 32], -1, 0, false),
        ([201, 32], -1, 0, false),
        ([202, 32], -1, 0, false),
        ([203, 32], -1, 0, false),
        ([204, 32], -1, 0, false),
        ([205, 32], -1, 0, false),
        ([206, 32], -1, 0, false),
        ([207, 32], -1, 0, false),
        ([208, 32], -1, 0, false),
        ([209, 32], -1, 0, false),
        ([210, 32], -1, 0, false),
        ([211, 32], -1, 0, false),
        ([212, 32], -1, 0, false),
        ([213, 32], -1, 0, false),
        ([214, 32], -1, 0, false),
        ([215, 32], -1, 0, false),
        ([216, 32], -1, 0, false),
        ([217, 32], -1, 0, false),
        ([218, 32], -1, 0, false),
        ([219, 32], -1, 0, false),
        ([220, 32], -1, 0, false),
        ([221, 32], -1, 0, false),
        ([222, 32], -1, 0, false),
        ([223, 32], -1, 0, false),
        ([224, 32], -1, 0, false),
        ([225, 32], -1, 0, false),
        ([226, 32], -1, 0, false),
        ([227, 32], -1, 0, false),
        ([228, 32], -1, 0, false),
        ([229, 32], -1, 0, false),
        ([230, 32], -1, 0, false),
        ([231, 32], -1, 0, false),
        ([232, 32], -1, 0, false),
        ([233, 32], -1, 0, false),
        ([234, 32], -1, 0, false),
        ([235, 32], -1, 0, false),
        ([236, 32], -1, 0, false),
        ([237, 32], -1, 0, false),
        ([238, 32], -1, 0, false),
        ([239, 32], -1, 0, false),
        ([240, 32], -1, 0, false),
        ([241, 32], -1, 0, false),
        ([242, 32], -1, 0, false),
        ([243, 32], -1, 0, false),
        ([244, 32], -1, 0, false),
        ([245, 32], -1, 0, false),
        ([246, 32], -1, 0, false),
        ([247, 32], -1, 0, false),
        ([248, 32], -1, 0, false),
        ([249, 32], -1, 0, false),
        ([250, 32], -1, 0, false),
        ([251, 32], -1, 0, false),
        ([252, 32], -1, 0, false),
        ([253, 32], -1, 0, false),
        ([32, 192], -1, 1, false),
        ([32, 224, 128], -1, 1, false),
        ([32, 240, 128, 128], -1, 1, false),
        ([32, 248, 128, 128, 128], -1, 1, false),
        ([32, 252, 128, 128, 128, 128], -1, 1, false),
        ([32, 223], -1, 1, false),
        ([32, 239, 191], -1, 1, false),
        ([32, 247, 191, 191], -1, 1, false),
        ([32, 251, 191, 191, 191], -1, 1, false),
        ([32, 253, 191, 191, 191, 191], -1, 1, false),
        ([32, 254, 32], -1, 1, false),
        ([32, 255, 32], -1, 1, false),
        ([32, 192, 175, 32], -1, 1, false),
        ([32, 224, 128, 175, 32], -1, 1, false),
        ([32, 240, 128, 128, 175, 32], -1, 1, false),
        ([32, 248, 128, 128, 128, 175, 32], -1, 1, false),
        ([32, 252, 128, 128, 128, 128, 175, 32], -1, 1, false),
        ([32, 193, 191, 32], -1, 1, false),
        ([32, 224, 159, 191, 32], -1, 1, false),
        ([32, 240, 143, 191, 191, 32], -1, 1, false),
        ([32, 248, 135, 191, 191, 191, 32], -1, 1, false),
        ([32, 252, 131, 191, 191, 191, 191, 32], -1, 1, false),
        ([32, 192, 128, 32], -1, 1, false),
        ([32, 224, 128, 128, 32], -1, 1, false),
        ([32, 240, 128, 128, 128, 32], -1, 1, false),
        ([32, 248, 128, 128, 128, 128, 32], -1, 1, false),
        ([32, 252, 128, 128, 128, 128, 128, 32], -1, 1, false),
        ([32, 237, 160, 128, 32], -1, 1, false),
        ([32, 237, 173, 191, 32], -1, 1, false),
        ([32, 237, 174, 128, 32], -1, 1, false),
        ([32, 237, 175, 191, 32], -1, 1, false),
        ([32, 237, 176, 128, 32], -1, 1, false),
        ([32, 237, 190, 128, 32], -1, 1, false),
        ([32, 237, 191, 191, 32], -1, 1, false),
        ([32, 237, 160, 128, 237, 176, 128, 32], -1, 1, false),
        ([32, 237, 160, 128, 237, 191, 191, 32], -1, 1, false),
        ([32, 237, 173, 191, 237, 176, 128, 32], -1, 1, false),
        ([32, 237, 173, 191, 237, 191, 191, 32], -1, 1, false),
        ([32, 237, 174, 128, 237, 176, 128, 32], -1, 1, false),
        ([32, 237, 174, 128, 237, 191, 191, 32], -1, 1, false),
        ([32, 237, 175, 191, 237, 176, 128, 32], -1, 1, false),
        ([32, 237, 175, 191, 237, 191, 191, 32], -1, 1, false),
        ([], -1, 0, true),
    ];

    [Fact]
    public void test_buffer_utf8_validity()
    {
        var b = new Buffer { ReplacementCodepoint = uint.MaxValue };
        foreach (var test in s_utf8ValidityTests)
        {
            int textBytes = Array.IndexOf(test.Utf8, (byte)0) is int z and >= 0 ? z : test.Utf8.Length;
            int segmentBytes = test.MaxLen == -1 ? textBytes : test.MaxLen;
            b.ClearContents();
            b.AddUtf8(test.Utf8.AsSpan(0, textBytes), 0, segmentBytes);
            Span<GlyphInfo> glyphs = b.GlyphInfos;
            int j = 0;
            while (j < glyphs.Length && glyphs[j].Codepoint != uint.MaxValue)
            {
                j++;
            }
            Assert.True(test.Valid ? j == glyphs.Length : j < glyphs.Length);
            if (!test.Valid)
            {
                Assert.Equal(test.Offset, glyphs[j].Cluster);
            }
        }
    }

    [Fact]
    public void test_buffer_utf16_conversion()
    {
        (char[] Utf16, uint[] Codepoints)[] tests =
        [
            (['A', 'M', '\u0430', '\u4E8C', (char)0xD800, (char)0xDF02, 'a'], [0x004D, 0x0430, 0x4E8C, 0x10302]),
            (['A', (char)0xD800, (char)0xDF02, 'a'], [0x10302]),
            (['A', (char)0xD800, (char)0xDF02], [uint.MaxValue]),
            (['A', 'a', (char)0xD800, (char)0xDF02], ['a', uint.MaxValue]),
            (['A', (char)0xD800, 'a', (char)0xDF02], [uint.MaxValue, 'a']),
            (['A', (char)0xDF00, 'a'], [uint.MaxValue]),
            (['A', 'a'], []),
        ];
        var b = new Buffer { ReplacementCodepoint = uint.MaxValue };
        foreach (var test in tests)
        {
            b.ClearContents();
            b.AddUtf16(test.Utf16, 1, test.Utf16.Length - 2);
            Assert.Equal(test.Codepoints, b.GlyphInfos.ToArray().Select(g => g.Codepoint));
        }
    }

    [Fact]
    public void test_buffer_utf16_growth()
    {
        char[] text = new char[300];
        for (int i = 0; i < text.Length; i += 3)
        {
            text[i] = (char)0xD83D;
            text[i + 1] = (char)0xDE00;
            text[i + 2] = 'a';
        }
        var buffer = new Buffer();
        buffer.AddUtf16(text);
        Span<GlyphInfo> info = buffer.GlyphInfos;
        Assert.Equal(200, info.Length);
        for (int i = 0; i < info.Length; i += 2)
        {
            Assert.Equal(0x1F600u, info[i].Codepoint);
            Assert.Equal((uint)(i / 2 * 3), info[i].Cluster);
            Assert.Equal('a', info[i + 1].Codepoint);
            Assert.Equal((uint)((i / 2 * 3) + 2), info[i + 1].Cluster);
        }
    }

    [Fact]
    public void test_buffer_utf32_conversion()
    {
        const uint R = unchecked((uint)-3);
        (uint[] Utf32, uint[] Codepoints)[] tests =
        [
            ([0x41, 0x004D, 0x0430, 0x4E8C, 0xD800, 0xDF02, 0x61], [0x004D, 0x0430, 0x4E8C, R, R]),
            ([0x41, 0x004D, 0x0430, 0x4E8C, 0x10302, 0x61], [0x004D, 0x0430, 0x4E8C, 0x10302]),
            ([0x41, 0xD800, 0xDF02, 0x61], [R, R]),
            ([0x41, 0xD800, 0xDF02], [R]),
            ([0x41, 0x61, 0xD800, 0xDF02], [0x61, R]),
            ([0x41, 0xD800, 0x61, 0xDF02], [R, 0x61]),
            ([0x41, 0xDF00, 0x61], [R]),
            ([0x41, 0x10FFFF, 0x61], [0x10FFFF]),
            ([0x41, 0x110000, 0x61], [R]),
            ([0x41, 0x61], []),
        ];
        var b = new Buffer { ReplacementCodepoint = R };
        foreach (var test in tests)
        {
            b.ClearContents();
            b.AddUtf32(test.Utf32, 1, test.Utf32.Length - 2);
            Assert.Equal(test.Codepoints, b.GlyphInfos.ToArray().Select(g => g.Codepoint));
        }
    }

    private static void TestEmpty(Buffer b)
    {
        Assert.Equal(0, b.Length);
        Assert.True(b.GlyphInfos.IsEmpty);
        Assert.True(b.GlyphPositions.IsEmpty);
    }

    [Fact]
    public void test_buffer_empty()
    {
        Buffer b = Buffer.Empty;
        Assert.Same(Buffer.Empty, b);
        Assert.False(b.Ok);
        TestEmpty(b);
        b.AddUtf32(s_utf32, 1, s_utf32.Length - 2);
        TestEmpty(b);
        b.Reverse();
        b.ReverseClusters();
        Assert.False(b.SetLength(10));
        TestEmpty(b);
        Assert.True(b.SetLength(0));
        TestEmpty(b);
        Assert.False(b.Ok);
        b.Reset();
        TestEmpty(b);
        Assert.False(b.Ok);

        // Setters must not write into the shared empty buffer.
        b.Direction = Direction.RightToLeft;
        b.NotFoundGlyph = 42;
        b.NotFoundVariationSelectorGlyph = 77;
        b.GuessSegmentProperties();
        Assert.Equal(Direction.Invalid, b.Direction);
        Assert.Equal(Script.Invalid, b.Script);
        Assert.True(b.Language.IsInvalid);
        Assert.Equal(0u, b.NotFoundGlyph);
        Assert.Equal(uint.MaxValue, b.NotFoundVariationSelectorGlyph);
    }

    [Fact]
    public void test_buffer_serialize_deserialize()
    {
        (string Contents, SerializeFormat Format, int ParsedLength, int NumItems, bool Success)[] tests =
        [
            ("<U+0640=0|U+0635=1>", SerializeFormat.Text, -1, 2, true),
            ("[{\"u\":1600,\"cl\":0},{\"u\":1589,\"cl\":1}]", SerializeFormat.Json, -1, 2, true),
            // Unfinished.
            ("[{\"u\":1600,\"cl\":0},{\"u\":1589,\"cl\":1}", SerializeFormat.Json, 36, 1, true),
            // Mixed glyphs/Unicodes -> parse fail.
            ("[{\"u\":1600,\"cl\":0},{\"g\":1589,\"cl\":1}]", SerializeFormat.Json, -1, 0, false),
            ("<U+0640=0|uni0635=1>", SerializeFormat.Text, -1, 0, false),
        ];
        foreach (var test in tests)
        {
            var b = new Buffer { ReplacementCodepoint = uint.MaxValue };
            bool ret = b.DeserializeUnicode(test.Contents, out int consumed, test.Format);
            if (test.Success)
            {
                Assert.Equal(test.NumItems, b.Length);
                if (test.ParsedLength != -1)
                {
                    Assert.Equal(test.ParsedLength, consumed);
                }
                else
                {
                    var sb = new StringBuilder();
                    b.Serialize(sb, 0, b.Length, null, test.Format, SerializeFlags.Default);
                    Assert.Equal(test.Contents, sb.ToString());
                }
            }
            else
            {
                Assert.False(ret);
            }
        }

        char[] buf = new char[1024];
        Buffer.Empty.Serialize(0, int.MaxValue, buf, out int n, null, SerializeFormat.Json, SerializeFlags.Default);
        Assert.Equal("[]", new string(buf, 0, n));
        Buffer.Empty.Serialize(0, int.MaxValue, buf, out n, null, SerializeFormat.Text, SerializeFlags.Default);
        Assert.Equal("!!", new string(buf, 0, n));
    }

    public enum DeserializeType { Unicode, Glyphs, GlyphNames }

    [Theory]
    [InlineData(DeserializeType.Glyphs)]
    [InlineData(DeserializeType.GlyphNames)]
    [InlineData(DeserializeType.Unicode)]
    public void test_buffer_deserialize2(DeserializeType type)
    {
        Font? font = type == DeserializeType.GlyphNames ? Font("fonts/adwaita.ttf") : null;
        (SerializeFormat Format, string Unicode, string Glyphs, bool Immutable)[] tests =
        [
            (SerializeFormat.Text, "<U+0041=0|U+0042=1>", "[1=0@2,3+4,5|2=1+6]", false),
            (SerializeFormat.Json, "[{\"u\":65,\"cl\":0},{\"u\":66,\"cl\":1}]", "[{\"g\":1,\"cl\":0,\"dx\":2,\"dy\":3,\"ax\":4,\"ay\":5},{\"g\":2,\"cl\":1}]", false),
            (SerializeFormat.Text, "<U+0041=0>", "[icon0=0+10]", false),
            (SerializeFormat.Json, "[{\"u\":65}]", "[{\"g\":\"icon0\",\"ax\":10}]", false),
            (SerializeFormat.Text, "<U+0041=0|U+0042=?>", "[1=0|2=?]", false),
            (SerializeFormat.Json, "[{\"u\":65},?]", "[{\"g\":1},?]", false),
            (SerializeFormat.Text, "<U+0041=0|U+0042=4294967296>", "[1=0|2=4294967296]", false),
            (SerializeFormat.Json, "[{\"u\":65},{\"u\":4294967296}]", "[{\"g\":1},{\"g\":2,\"ax\":2147483648}]", false),
            (SerializeFormat.Text, "", "", false),
            (SerializeFormat.Invalid, "<U+0041=0>", "[1=0]", false),
            (SerializeFormat.Text, "<U+0041=0>", "[1=0]", true),
            (SerializeFormat.Json, "[{\"u\":65}]", "[{\"g\":1}]", true),
        ];
        foreach (var test in tests)
        {
            string contents = type == DeserializeType.Unicode ? test.Unicode : test.Glyphs;
            for (int length = 0; length <= contents.Length; length++)
            {
                ReadOnlySpan<char> buf = contents.AsSpan(0, length);
                Buffer reference = test.Immutable ? Buffer.Empty : new Buffer();
                Buffer buffer = test.Immutable ? Buffer.Empty : new Buffer();
                for (int repeat = 0; repeat < 2; repeat++)
                {
                    bool expected = type != DeserializeType.Unicode
                        ? reference.DeserializeGlyphs(buf, out int end, font, test.Format)
                        : reference.DeserializeUnicode(buf, out end, test.Format);
                    bool result = type != DeserializeType.Unicode
                        ? buffer.DeserializeGlyphs(buf, out int consumed, font, test.Format)
                        : buffer.DeserializeUnicode(buf, out consumed, test.Format);
                    Assert.Equal(expected, result);
                    Assert.Equal(end, consumed);
                    Assert.Equal(reference.ContentType, buffer.ContentType);
                    Assert.Equal(reference.HasPositions, buffer.HasPositions);
                    Assert.Equal(BufferDiffFlags.Equal, buffer.Diff(reference, uint.MaxValue, 0));
                }
            }
        }
    }

    [Fact]
    public void test_buffer_serialize_no_advances()
    {
        Font font = Font("fonts/Roboto-Regular.ac.ttf");
        var buffer = new Buffer();
        buffer.AddUtf8("aaa"u8);
        buffer.GuessSegmentProperties();
        Shaper.Shape(font, buffer);
        int numGlyphs = buffer.Length;

        foreach ((SerializeFormat format, int size, string expected) in new[]
        {
            (SerializeFormat.Text, 32, "[gid1=0|gid1=1@1114,0|gid1=2@2228,0]"),
            (SerializeFormat.Json, 64, "[{\"g\":\"gid1\",\"cl\":0,\"dx\":0,\"dy\":0},{\"g\":\"gid1\",\"cl\":1,\"dx\":1114,\"dy\":0},{\"g\":\"gid1\",\"cl\":2,\"dx\":2228,\"dy\":0}]"),
        })
        {
            char[] test = new char[size];
            int start = 0;
            var sb = new StringBuilder();
            while (start < numGlyphs)
            {
                start += buffer.Serialize(start, numGlyphs, test, out int consumed, font, format, SerializeFlags.NoAdvances);
                if (consumed == 0)
                {
                    break;
                }
                sb.Append(test, 0, consumed);
            }
            Assert.Equal(expected, sb.ToString());
        }
    }

    // Glyph names supplied by font functions: glyph 1 is "f+space" ('+' opens the advances field) and
    // glyph 2 is "1", the decimal spelling of glyph 1's id.
    private sealed class DelimiterNames : FontFuncs
    {
        private static readonly string[] s_names = [".notdef", "f+space", "1", "A"];

        public override bool GetGlyphName(Font font, uint glyph, out string name)
        {
            name = glyph < s_names.Length ? s_names[glyph] : "";
            return glyph < s_names.Length;
        }

        public override bool GetGlyphFromName(Font font, ReadOnlySpan<char> name, out uint glyph)
        {
            for (glyph = 0; glyph < s_names.Length; glyph++)
            {
                if (name.SequenceEqual(s_names[glyph]))
                {
                    return true;
                }
            }
            return false;
        }
    }

    [Fact]
    public void test_buffer_serialize_glyph_name_delimiter()
    {
        var font = new Font(new Face(ReadOnlyMemory<byte>.Empty));
        font.SetFuncs(new DelimiterNames());
        var buffer = new Buffer();
        var roundTrip = new Buffer();
        Assert.True(buffer.DeserializeGlyphs("[gid1=3+600]", out _, font, SerializeFormat.Text));
        Assert.Equal(1, buffer.Length);
        Assert.Equal(1u, buffer.GlyphInfos[0].Codepoint);

        // The name cannot be written, so the record carries the gidDDD spelling.
        var sb = new StringBuilder();
        buffer.SerializeGlyphs(sb, 0, buffer.Length, font, SerializeFormat.Text, SerializeFlags.Default);
        Assert.Equal("[gid1=3+600]", sb.ToString());
        Assert.True(roundTrip.DeserializeGlyphs(sb.ToString(), out _, font, SerializeFormat.Text));
        Assert.Equal(1, roundTrip.Length);
        Assert.Equal(1u, roundTrip.GlyphInfos[0].Codepoint);

        // A name holding no delimiter is written as before.
        buffer.Reset();
        Assert.True(buffer.DeserializeGlyphs("[A=3+600]", out _, font, SerializeFormat.Text));
        Assert.Equal(3u, buffer.GlyphInfos[0].Codepoint);
        sb.Clear();
        buffer.SerializeGlyphs(sb, 0, buffer.Length, font, SerializeFormat.Text, SerializeFlags.Default);
        Assert.Equal("[A=3+600]", sb.ToString());
    }
}
