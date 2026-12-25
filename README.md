# HarfBuzz.Net

Text shaping for .NET in pure C#: a complete port of [HarfBuzz](https://harfbuzz.github.io/), the engine that browsers, Android and
many desktop applications use to turn text into glyphs. There is no native library to ship.

```sh
dotnet add package HarfBuzz.Net
```

A font file does not say "draw this glyph for this letter". Letters join and change shape in Arabic, reorder in Devanagari, merge into
ligatures (`fi`, `=>`), carry stacked marks in Thai, and move closer together through kerning. Shaping applies those rules: it takes a
string and a font and returns the glyphs to draw, with their positions.

- **The same results as HarfBuzz 15.2.** The port follows the C++ code and passes HarfBuzz's own shaping and subsetting test suites.
- **Fast.** Shaping takes 1.0 to 1.4 times as long as the native library. See [Benchmarks](#benchmarks).
- **.NET 11 on Windows, Linux and macOS**, compatible with native AOT and trimming.

## What it does

| | |
|---|---|
| **Shaping** | OpenType (GSUB, GPOS) and Apple (AAT) layout, every script HarfBuzz supports, vertical text |
| **Fonts** | TrueType, CFF, CFF2, variable and colour fonts; metrics, outlines, names, math tables |
| **Subsetting** | Keep only the glyphs that a document needs; fix or limit the axes of a variable font |
| **Drawing** | Glyphs as pixels (with optional hinting), SVG, PDF, or data for GPU text shaders |
| **Finding fonts** | Installed fonts by family, weight and style, and a fallback for a missing character |

It does not break lines, split text into runs of one direction and script, or choose fonts for you. Those steps come before shaping, as
with HarfBuzz itself.

## Examples

### Shape text

```csharp
using HarfBuzz;
using Buffer = HarfBuzz.Buffer; // not System.Buffer

var font = new Font(Face.FromFile("IBMPlexSans-Regular.ttf"));

var buffer = new Buffer();
buffer.AddUtf16("Hello, office!");
buffer.GuessSegmentProperties(); // direction, script and language from the text

Shaper.Shape(font, buffer);

for (int i = 0; i < buffer.Length; i++)
{
    GlyphInfo glyph = buffer.GlyphInfos[i];
    GlyphPosition position = buffer.GlyphPositions[i];
    Console.WriteLine($"glyph {glyph.Codepoint} from character {glyph.Cluster}, advance {position.XAdvance}");
}
```

Positions are in font units unless you call `font.SetScale`. To shape more text, call `buffer.ClearContents()` and use the same objects
again, which avoids allocating memory for each call.

### Choose features, axes and language

```csharp
var font = new Font(Face.FromFile("Roboto-Variable.ttf"));
font.SetVariations([new Variation("wght", 700), new Variation("wdth", 85)]);
Shaper.Shape(font, buffer, [Feature.Parse("-liga"), Feature.Parse("tnum")]); // no ligatures, tabular figures
```

```csharp
buffer.AddUtf16("اللغة");
buffer.Direction = Direction.RightToLeft;
buffer.Script = Script.Arabic;
buffer.Language = Language.FromString("ar");
```

### Draw text as pixels

`TextShaper` works in pixels rather than font units, and `GlyphRasterizer` gives an 8-bit coverage mask for each glyph:

```csharp
using System.Numerics;
using HarfBuzz;
using HarfBuzz.Raster;
using HarfBuzz.Shaping;

FontFace face = FontFace.Load("IBMPlexSans-Regular.ttf");

float x = 0;
foreach (ShapedGlyph glyph in TextShaper.Shared.Shape("Hello", face, fontSize: 32))
{
    var origin = new Vector2(x + glyph.XOffset, -glyph.YOffset);
    var pixel = new Vector2(MathF.Floor(origin.X), MathF.Floor(origin.Y));

    // One byte per pixel. The bounds are relative to `pixel`, on the baseline.
    byte[] mask = GlyphRasterizer.Shared.Rasterize(face, glyph.Glyph, 32, origin - pixel, out RasterBounds bounds);
    // ... blend `mask` at (pixel.X + bounds.X, pixel.Y + bounds.Y)
    x += glyph.XAdvance;
}
```

### Export a glyph as SVG

```csharp
using HarfBuzz.Vector;

font.TryGetNominalGlyph('g', out uint glyph);

VectorDraw svg = VectorDraw.CreateOrFail(VectorFormat.Svg)!; // or VectorFormat.Pdf
svg.DrawGlyph(font, glyph, VectorExtentsMode.Expand);
File.WriteAllBytes("g.svg", svg.Render()!);
```

### Subset a font

```csharp
using HarfBuzz.Subset;

var input = new SubsetInput();
foreach (System.Text.Rune rune in "Hello, world".EnumerateRunes())
    input.Unicodes.Add((uint)rune.Value);

byte[]? subset = Subsetter.Subset(Face.FromFile("IBMPlexSans-Regular.ttf"), input); // 200 KB becomes 4 KB
```

### Coming from HarfBuzz or HarfBuzzSharp

Names follow the C API: `hb_buffer_t` is `Buffer`, `hb_shape` is `Shaper.Shape`, `hb_font_set_variations` is `Font.SetVariations`. Nothing
needs to be disposed or reference-counted.

## Benchmarks

Time to shape one text, against the native library (HarfBuzz 15.0 from the HarfBuzzSharp package) in the same process. Lower is better;
1.00 means as fast as native.

| Text | Font | Characters | HarfBuzz.Net | Native | Ratio |
|---|---|---|---|---|---|
| One word | IBM Plex Sans | 5 | 0.36 µs | 0.38 µs | 0.97 |
| Latin paragraph | IBM Plex Sans | 116 | 6.15 µs | 5.68 µs | 1.08 |
| Devanagari | Noto Sans Devanagari | 61 | 10.5 µs | 9.28 µs | 1.13 |
| Latin, CFF font | Inter | 44 | 2.64 µs | 2.23 µs | 1.19 |
| Thai | Noto Sans Thai | 45 | 4.37 µs | 3.67 µs | 1.19 |
| Arabic | Noto Naskh Arabic | 60 | 4.48 µs | 3.72 µs | 1.20 |
| Source code with ligatures | Lilex | 88 | 24.6 µs | 19.5 µs | 1.25 |
| Latin, variable font | Roboto, weight 700 | 116 | 6.25 µs | 4.81 µs | 1.30 |
| Tamil, Apple layout tables | HarfBuzz test font | 48 | 8.68 µs | 6.22 µs | 1.39 |
| Urdu Nastaliq | Noto Nastaliq Urdu | 65 | 50.8 µs | 37.6 µs | 1.41 |

- **What that means:** the Latin paragraph runs at about 19 million characters per second on one core.
- **Memory:** no allocation per call once warmed up.
- **Conditions:** December 2026, .NET 11.0.1, Linux, a virtual machine with an Intel Xeon at 2.30 GHz, other work running on its other
  cores. Each library first shapes the text for about five seconds, with pauses, until the JIT has finished optimizing. Then the two take
  turns in rounds of 2 ms. The numbers are the mean of the fastest quarter of 400 rounds, median of five processes. The JIT does not
  optimize the same way every time: the Latin paragraph took 1.36 times as long as native in one of the five processes.

The same texts on your machine (the Noto fonts are read from `/usr/share/fonts/truetype/noto`; texts whose font is missing are skipped):

```sh
dotnet run -c Release --project benchmarks/HarfBuzz.Benchmarks
```

That program times the two libraries one after the other, so run it on an idle machine.

## How it is tested

| Check | Result |
|---|---|
| HarfBuzz's shaping suites (in-house, AOTS, Unicode text-rendering-tests) | 6,429 of 6,429 |
| HarfBuzz's subsetting suites | 1,132 of 1,132 files identical byte for byte |
| Random text and damaged fonts, compared with a native build of HarfBuzz 15.2 (see TODO.md) | no differences |
| Hinting, compared with FreeType 2.13 | all TrueType outlines and widths equal in the fonts compared |

Fonts are treated as untrusted input: offsets and counts are checked, damaged tables are ignored the way HarfBuzz ignores them, and work
is limited.

Not ported: HarfBuzz's bridges to other native libraries (CoreText, DirectWrite, FreeType, ICU, Graphite, Cairo and the like).
[TODO.md](https://github.com/curiosity-ai/harfbuzz/blob/main/TODO.md) lists every remaining difference with its reason.

## Building

```sh
dotnet build HarfBuzz.slnx
dotnet test --solution HarfBuzz.slnx -c Release
./pack.sh    # artifacts/packages/HarfBuzz.Net.*.nupkg
```

The C++ sources that the port follows are in
[.references/harfbuzz](https://github.com/curiosity-ai/harfbuzz/tree/main/.references/harfbuzz), for reading and for their test data only.
[CLAUDE.md](https://github.com/curiosity-ai/harfbuzz/blob/main/CLAUDE.md) has the code layout and coding rules. Every merge to `main` that
changes the library publishes a package, with a version made of the date and build number (`yy.M.build`).

## Licence

The "Old MIT" licence of HarfBuzz: [COPYING](https://github.com/curiosity-ai/harfbuzz/blob/main/COPYING).
