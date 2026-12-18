# HarfBuzz.Net — work plan

Port of HarfBuzz (C++, `.references/harfbuzz/src`) to pure C#. The starting point is
the managed OpenType parser/shaper/rasterizer written for the GPUI C# port
(matches native HarfBuzz on 957 of 960 reference cases for Latin/Arabic/Devanagari-ish
text with the bundled test fonts).

## Validation

| Suite (`.references/harfbuzz/test/shape/data/…`) | Status |
|---|---|
| in-house | not yet wired up |
| aots | not yet wired up |
| text-rendering-tests | not yet wired up |
| GPUI reference cases (`tests/HarfBuzz.Tests/HarfBuzzReference.txt`) | 957/960 |

## Plan

- [ ] Test runner for HarfBuzz `.tests` files (font;options;unicodes;expected), with
      hb-shape output formatting (`[gid=cluster@x,y+adv|…]`, `--no-glyph-names`, etc.)
- [ ] Public API shaped like hb: Blob, Face, Font (scale, ppem, variations), Buffer
      (direction, script, language, cluster level, flags), Feature/Variation parsing,
      `Shape`, GlyphInfo/GlyphPosition, `hb_ot_*` metrics, draw and paint funcs
- [ ] Buffer semantics: clusters, cluster levels, merge/unsafe-to-break/concat flags,
      pre/post context, max-len/max-ops
- [ ] Unicode: full UCD properties (general category, combining class, mirroring,
      script, vertical orientation) generated from upstream tables; normalization
      (hb-ot-shape-normalize: compose/decompose with font cmap awareness)
- [ ] OpenType layout: all GSUB (1–8) and GPOS (1–9) lookups, all context/chain-context
      formats, GDEF classes/mark glyph sets, lookup flags, feature variations,
      required features, `aalt`, stage pauses
- [ ] Shapers: default, Arabic (joining, mset, STCH, fallback), Hebrew, Thai/Lao,
      Hangul, Indic, Khmer, Myanmar, USE, Syllabic helpers
- [ ] Fallback mark positioning and spacing (hb-ot-shape-fallback), zero-width marks
- [ ] AAT: morx, kerx, trak, ankr, feat, ltag
- [ ] Variations: fvar, avar (incl. avar2), gvar, HVAR/VVAR, MVAR, CFF2 blend, item variation store
- [ ] CFF/CFF2 charstring interpreter (outlines + widths)
- [ ] Color: COLRv0/v1 paint, CPAL, CBDT/sbix/SVG glyph images
- [ ] Vertical layout: vhea/vmtx/VORG
- [ ] hb-raster / hb-draw: outline drawing callbacks and coverage rasterization
- [ ] Subsetting (hb-subset) — out of scope unless needed
- [ ] Benchmarks against native HarfBuzz (same fonts, same text)

## C++ → C# map

| C++ | C# |
|---|---|
| hb-blob, hb-face, hb-font | `FontData.cs`, `FontFace.cs` (to be split into Blob/Face/Font) |
| hb-buffer | `Layout/GlyphBuffer.cs` |
| hb-ot-layout-gsub/gpos/gdef, hb-ot-layout-common | `Layout/OpenTypeLayout.cs`, `Layout/LayoutCommon.cs` |
| hb-ot-shape, hb-ot-shaper-* | `Shaping/TextShaper.cs` |
| hb-ot-shape-normalize, hb-unicode | `Shaping/UnicodeNormalization*.cs` |
| hb-ot-cmap, glyf, cff, name, kern, head/hhea/maxp/OS2 | `Tables/*.cs` |
| hb-draw, hb-raster-draw | `Outline.cs`, `Raster/*.cs` |
