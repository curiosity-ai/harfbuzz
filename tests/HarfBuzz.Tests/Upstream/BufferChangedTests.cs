// hb_buffer_changed (no upstream test): a message callback that rewrites glyphs calls NotifyChanged so the
// shaper's glyph digest (which lets lookups skip a buffer) follows the new glyphs.
namespace HarfBuzz.Tests.Upstream;

public sealed class BufferChangedTests
{
    private static int ShapeWithRewrite(bool notify)
    {
        var font = new Font(ApiFonts.Face("fonts/NotoSans-Bold.ttf"));
        Assert.True(font.TryGetNominalGlyph('f', out uint f));
        var buffer = new Buffer();
        buffer.AddUtf8("xi"u8);
        buffer.GuessSegmentProperties();
        bool done = false;
        buffer.MessageFunc = (b, _, message) =>
        {
            if (!done && message.StartsWith("start lookup", StringComparison.Ordinal))
            {
                done = true;
                b.GlyphInfos[0].Codepoint = f; // 'x' becomes 'f', so "fi" can ligate
                if (notify)
                {
                    b.NotifyChanged();
                }
            }
            return true;
        };
        Shaper.Shape(font, buffer);
        Assert.True(done);
        return buffer.Length;
    }

    [Fact]
    public void NotifyChangedInsideMessageRefreshesDigest()
    {
        Assert.Equal(1, ShapeWithRewrite(notify: true));
        Assert.Equal(2, ShapeWithRewrite(notify: false));
    }

    [Fact]
    public void NotifyChangedOutsideMessageDoesNothing()
    {
        var buffer = new Buffer();
        buffer.AddUtf8("a"u8);
        buffer.NotifyChanged();
        Assert.Equal(1, buffer.Length);
    }
}
