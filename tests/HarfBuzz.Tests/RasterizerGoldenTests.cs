using System.Numerics;
using HarfBuzz.Raster;

namespace HarfBuzz.Tests;

/// <summary>
/// Locks the exact coverage the rasterizer produces (bounds and every mask byte) for many glyphs, sizes and
/// subpixel offsets: performance work on flattening and coverage accumulation must not change a single byte.
/// The hashes were recorded with the rasterizer of 0.1.0-preview.3; a deliberate change to the output updates them.
/// </summary>
public sealed class RasterizerGoldenTests
{
    [Theory]
    [InlineData("plex", 0x42C7009A1443EE08ul)]
    [InlineData("inter", 0x7C96C2185F8EFCC1ul)]
    [InlineData("lilex", 0x7BCF7337120C9500ul)]
    public void MasksAreUnchanged(string font, ulong expected)
    {
        FontFace face = font switch
        {
            "plex" => TestFonts.PlexRegular,
            "inter" => TestFonts.InterCff,
            "lilex" => TestFonts.LilexRegular,
            _ => throw new ArgumentOutOfRangeException(nameof(font)),
        };
        ulong hash = 0xcbf29ce484222325;
        void Mix(int value)
        {
            for (int i = 0; i < 4; i++)
            {
                hash = (hash ^ (byte)(value >> (8 * i))) * 0x100000001b3;
            }
        }

        var rasterizer = new GlyphRasterizer();
        var mask = new byte[256 * 256];
        int count = Math.Min(face.GlyphCount, 1000);
        foreach (float size in (ReadOnlySpan<float>)[9f, 16f * 2, 33.3f, 96f])
        {
            foreach (var offset in (ReadOnlySpan<Vector2>)[Vector2.Zero, new Vector2(0.25f, 0.5f)])
            {
                for (int g = 0; g < count; g++)
                {
                    var glyph = new GlyphId((ushort)g);
                    RasterBounds bounds = rasterizer.GetRasterBounds(face, glyph, size, offset);
                    Mix(bounds.X);
                    Mix(bounds.Y);
                    Mix(bounds.Width);
                    Mix(bounds.Height);
                    if (bounds.IsEmpty || bounds.Width * bounds.Height > mask.Length)
                    {
                        continue;
                    }
                    Span<byte> span = mask.AsSpan(0, bounds.Width * bounds.Height);
                    span.Clear();
                    Mix(rasterizer.Rasterize(face, glyph, size, offset, bounds, span, bounds.Width) ? 1 : 0);
                    foreach (byte b in span)
                    {
                        hash = (hash ^ b) * 0x100000001b3;
                    }
                }
            }
        }
        Assert.Equal($"{expected:X16}", $"{hash:X16}");
    }
}
