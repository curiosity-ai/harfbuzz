# HarfBuzz.Net — work plan

Port of HarfBuzz (C++, `.references/harfbuzz/src`) to pure C#. The shaping pipeline
(`hb_shape` → `hb-ot-shape` → GSUB/GPOS → complex shapers → fallback) is a line-by-line
port; font parsing for outlines/rasterization (`Tables/`, `Raster/`) predates it and
comes from the GPUI C# port.

## Validation

Run with `dotnet test --solution HarfBuzz.slnx -c Release` (suite results are written to
`tests/HarfBuzz.Tests/bin/Release/net11.0/TestResults/shape-*.txt`), or
`dotnet run --project tools/HbShape -c Release -- --suite in-house [file-filter]`.
Only the test files listed (not `disabled_*`) in each suite's `meson.build` run, with the
same extra options as `run-tests.py`. `ShapeSuiteTests` fails if a suite drops below its
baseline; raise the baselines with the numbers here.

| Suite (`.references/harfbuzz/test/shape/data/…`) | Passing |
|---|---|
| in-house | 5498/5736 (95.9%), 153 skipped (unsupported options) |
| aots | 276/276 (100%) |
| text-rendering-tests | 334/437 (76.4%); every failure is a MORX/MORT (AAT) test |
| GPUI reference cases (`tests/HarfBuzz.Tests/HarfBuzzReference.txt`, via `TextShaper`) | all pass |
| Unicode BidiTest.txt / BidiCharacterTest.txt (`BidiConformanceTests`; full files opt-in) | all pass |

### Differential tests against native HarfBuzz (`tests/HarfBuzz.NativeTests`)

HarfBuzzSharp 15.0.0.100 (native HarfBuzz 15.0) is referenced by the test and benchmark
projects only (`tests/Directory.Packages.props`). The corpus is the bundled fonts, every font of
`.references/harfbuzz/test/{shape/data/*,api}/fonts` (904 faces) and the machine's system fonts
(382 faces here, reported but not counted). Shaping runs 40 seeded random strings per font
(`HB_NATIVE_SEED`, `HB_NATIVE_ITERATIONS`, `HB_NATIVE_FONTS`) with random direction, language,
cluster level and features, and prints a minimal reproducer per mismatching font in
`TestResults/native-*.txt`. Each test fails if more fonts mismatch than its baseline.

| Check (repository fonts) | Fonts matching native 15.0 | Baseline |
|---|---|---|
| cmap (U+0000–U+1FFFF, VS) | 901/904 | 3 |
| metrics (advances, h/v origins, extents) | 818/904 | 86 |
| outlines (`hb_font_draw_glyph`) | 821/904 (one AAT font not counted) | 82 |
| shaping fuzz | ~651/904 (92 AAT fonts not counted) | 258 |
| color (`ColorFonts`: CPAL palettes, COLRv0 layers, COLRv1 paint traces at the default and a named instance, sbix/CBDT PNGs at 3 ppems) | 896/904 | 8 |
| variations (`VariableGlyphs`: gvar outlines, advances, extents at named instance 1) | 890/904 | 14 |

The 8 color differences are all 15.0 → 15.2 changes or the sanitizer: CBDT format 19 images (5 fonts;
15.2 added them), linear gradients with P1 or P2 at P0 that 15.2 no longer paints (2), and a truncated
color line that the sanitizer drops (1). The 14 variation differences are VARC glyphs (10), COLR glyph
extents (3) and an anchored composite that 15.0 places differently from 15.2 (1). Variable glyf extents
are compared within a unit because 15.0 rounds them where 15.2 floors and ceils.

Most remaining shaping differences are not port bugs: `scripts/hbref.cc` (HarfBuzz 15.2 from
`.references`, the spec) agrees with the managed output for ~75% of them
(`scripts/triage-native.py`), i.e. they are 15.0 → 15.2 changes (dotted-circle insertion after
spaces, unsafe-to-concat flags, fallback positioning). Native 15.0 also hangs on one in-house
font (timeout, reported) and its v-origin cache makes some results depend on earlier calls.
Real gaps behind the rest: glyph extents of CFF2, COLR/CBDT/sbix and VARC glyphs (they feed
vertical origins and fallback mark positioning), glyf outline/extents rounding and the
hmtx-lsb shift of glyf points, the HarfBuzz sanitizer (broken fonts such as HarfBust), Mac
cmap encodings, and feature variations.

### Performance (`benchmarks/HarfBuzz.Benchmarks`, µs per shape call, 4-core container)

| Workload | chars | managed | native 15.0 | ratio |
|---|---|---|---|---|
| latin-paragraph (Plex) | 116 | 34.2 | 7.0 | 4.9 |
| latin-word | 5 | 1.3 | 0.5 | 2.6 |
| code-ligatures (Lilex) | 88 | 49.5 | 22.7 | 2.2 |
| cff-latin (Inter) | 44 | 7.5 | 2.6 | 2.9 |
| arabic (Noto Naskh) | 60 | 12.0 | 4.4 | 2.7 |
| devanagari (Noto Sans) | 61 | 26.9 | 11.3 | 2.4 |
| thai (Noto Sans) | 45 | 10.1 | 4.5 | 2.3 |

Per-subtable coverage digests and lookup skipping by buffer digest (as in HarfBuzz's
accelerators) made this 2–8× faster; HarfBuzz's per-lookup caches (coverage/class caches,
hot subtable cache) are not ported yet.

Glyph rasterization (`GlyphRasterizer`, IBM Plex Sans 'g' at 32 px, bounds + mask): 9.1 → 6.6 µs in
0.1.0-preview.4/5, with bit-identical masks (`RasterizerGoldenTests`): flattened segments reach
`CoverageRasterizer.AddLine` without interface dispatch (`CoverageLines` struct sink), `AddLine` uses native
min/max/float→int (its values are in range) and a single-row fast path, curve points are computed four at a
time, and the canvas is not cleared twice. Most of the time is `AddLine` itself (~250 segments for that glyph at 0.01 px tolerance).

Remaining in-house failures by file: aat-kerx 170, aat-morx 22, aat-trak 17,
aat-kern-cross-stream 14, variations 6, kern-vertical 4, color-fonts 1, directwrite 1,
kern-format1 1, harfbust 1, collections 1.

## Done

- [x] `.tests` runner (hb-shape emulation incl. `--features`, `--variations`, `--direction`,
      `--script`, `--language`, cluster levels, `--font-size/--font-ptem`, `--ned`,
      `--show-flags`, `--verify`, `--unsafe-to-concat`, `--safe-to-insert-tatweel`, …)
- [x] Public API shaped like hb: Face, Font (scale, ppem, ptem, variations, synthetic
      slant/bold), Buffer (direction, script, language, cluster levels, flags, contexts,
      max-len/max-ops, glyph flags), Feature/Variation parsing, `Shaper.Shape/ShapeFull`,
      shape-plan cache per face
- [x] Buffer semantics: clusters, merge/unsafe-to-break/unsafe-to-concat/tatweel flags,
      pre/post context, default-ignorable handling
- [x] Unicode: UCD properties (general category, ccc, mirroring, script, bidi class,
      brackets, decompositions/compositions) generated by `scripts/GenerateUnicodeData.cs`;
      UAX #9 bidi (`Unicode/BidiParagraph.cs`); normalization (`hb-ot-shape-normalize`);
      `Unicode/TextItemizer.cs` splits a paragraph into (script, bidi level) runs for callers
      (UAX #24 with Common/Inherited and paired-bracket resolution) — not part of HarfBuzz
- [x] OpenType layout: GSUB 1–8, GPOS 1–9, context/chain formats 1–3, GDEF classes and
      mark glyph sets, lookup flags, feature variations, required features, stage pauses
- [x] Shapers: default, Arabic (joining, mset, STCH, fallback via synthesized lookups),
      Hebrew, Thai/Lao, Hangul, Indic, Khmer, Myanmar, USE, syllable helpers, vowel
      constraints (state machines ported from the Ragel output by `scripts/port-ragel-machine.py`)
- [x] Fallback mark positioning/spacing, zero-width marks, legacy `kern` (formats 0/2/3)
- [x] Variations: fvar, avar (v1), HVAR/VVAR/MVAR, item variation store
- [x] gvar (`OT/Glyf.cs` `Gvar`, port of `apply_deltas_to_points`: shared/private point numbers,
      packed deltas, intermediate regions, IUP of untouched points): varied glyf outlines, phantom
      points (advances/origins without HVAR) and extents; `Font.DrawGlyph` (`hb_font_draw_glyph`,
      quadratic path builder); `FontFace.WithVariations` instances (shaping, outlines, bounds,
      advances, weight) and `FontFace.VariationAxes` for callers such as GPUI
- [x] Color (`OT/Color/`, `Paint.cs`, `OtColor.cs`): CPAL, COLRv0 layers, the COLRv1 paint graph
      (all 32 formats + PaintGlyph 33, variable paints, clip boxes, `hb_decycler_t` cycle detection,
      nesting/edge limits), sbix and CBDT/CBLC PNG glyphs (formats 17/18/19, index formats 1/2/3/5,
      strike choice) and their extents; `Font.PaintGlyph`/`TryPaintGlyph` (`hb_font_paint_glyph`)
      over a struct `IPaintFuncs`; `hb_ot_color_*` as `OtColor`
- [x] `Raster/ColorGlyphRasterizer.cs` (simplified hb-raster-paint + hb-paint-extents): color glyphs to
      premultiplied BGRA — clip masks from glyph outlines and rectangles, solid fills, linear/radial/
      sweep gradients (premultiplied interpolation, pad/repeat/reflect), images through a pluggable
      `IPaintImageDecoder` (PNG decoding is the caller's), groups with all W3C composite modes
- [x] `TextShaper`/`FontFace` convenience front end used by GPUI, now over the full port
      (the earlier simplified engine under `Layout/` is gone); `TextShaper.Shape(text, itemOffset,
      itemLength, ...)` shapes an item with the surrounding text as pre/post context
      (`hb_buffer_add_utf16`), so Arabic joining survives font changes inside a word
- [x] Differential tests against HarfBuzzSharp (cmap, metrics, outlines, seeded shaping fuzz
      with minimal reproducers) and managed-vs-native benchmarks
- [x] `Buffer.MessageFunc` (`hb_buffer_set_message_func`) lookup tracing, used with
      `scripts/hbref.cc` to bisect differences lookup by lookup
- [x] Steady-state shaping allocates nothing in optimized builds
      (`ShapingTests.SteadyStateShapingDoesNotAllocate`, skipped in Debug because unoptimized
      code allocates a stub per `ReadOnlySpan<T>` static-data read): apply contexts are
      cached per thread, recursion match positions are kept per nesting depth

## Gaps / next

- [ ] AAT: morx/mort, kerx, trak, ankr, feat, ltag; `kern` format 1 (state machine)
- [ ] avar2; CFF2 blend (variable CFF2 outlines); VARC
- [ ] Feature-variation condition bug in variations.tests (wrong record chosen at default coords);
      `FeatureVariations` 1.1 `LookupVariationRecord`
- [ ] Color: COLR glyph extents (hb-paint-extents for `hb_font_get_glyph_extents`), SVG glyphs,
      the paint budget (`HB_BUDGET_GLYPH`), the `hb_paint_bounded` check for v1 glyphs without a
      clip box, synthetic slant/bold in `Font.DrawGlyph`
- [ ] Nested mark filtering sets, vertical kerning, dfont resource-fork collections
- [ ] Arabic fallback `win1256` legacy font path
- [ ] Close the differential-test gaps listed above (CFF2 outlines/extents, color glyph
      extents, VARC, glyf lsb shift, sanitizer) and lower the baselines
- [ ] Shaping speed: port the lookup accelerator caches (coverage/class-def caches, hot
      subtable), then profile the remaining 2–5× gap to native
- [ ] Remaining per-call allocations: the shape-plan cache key builds a string when user
      features are given
- [ ] `[module: SkipLocalsInit]` is on: every `stackalloc` must be fully written before it
      is read (a missing `Clear()` in the map builder made required features flaky)
- [ ] Subsetting (hb-subset) — out of scope unless needed

## C++ → C# map

| C++ | C# |
|---|---|
| hb-shape, hb-shaper, hb-shape-plan (key/cache) | `Shaper.cs`, `OT/Shape/ShapePlan.cs` |
| hb-blob, hb-face | `Face.cs`, `FontData.cs` |
| hb-font, hb-ot-font | `Font.cs`, `OT/OtMetrics.cs` |
| hb-buffer | `Buffer.cs` |
| hb-common (tags, direction, script, language, features, variations) | `Common.cs`, `Tag.cs` |
| hb-unicode, hb-ucd | `Unicode/UnicodeFuncs.cs`, `Unicode/UnicodeProperties.cs`, `Unicode/*.Generated.cs` |
| hb-ot-face, hb-ot-cmap-table | `OT/OtFace.cs`, `OT/ArabicPua.Generated.cs` |
| hb-ot-tag | `OT/OtTag.cs`, `OT/OtTagTable.Generated.cs` |
| hb-ot-var-*, item variation store | `OT/Var.cs` |
| hb-ot-glyf-table (accelerator), OT/glyf/path-builder, hb-ot-var-gvar-table | `OT/Glyf.cs` |
| hb-paint, hb-ot-color, OT/Color/{COLR,CPAL,CBDT,sbix} | `Paint.cs`, `OtColor.cs`, `OT/Color/*.cs` |
| hb-raster-paint, hb-paint-extents (simplified) | `Raster/ColorGlyphRasterizer.cs` |
| hb-ot-layout, hb-ot-layout-common | `OT/Layout/OtLayout.cs`, `OT/Layout/LayoutCommon.cs` |
| hb-ot-layout-gsubgpos (apply context, skippy iter, context lookups) | `OT/Layout/ApplyContext.cs`, `OT/Layout/WouldApply.cs` |
| hb-ot-layout-gsub-table, hb-ot-layout-gpos-table | `OT/Layout/Gsub.cs`, `OT/Layout/Gpos.cs` |
| hb-ot-kern-table | `OT/Layout/Kern.cs` |
| hb-ot-map | `OT/Shape/Map.cs` |
| hb-ot-shape | `OT/Shape/OtShape.cs` |
| hb-ot-shape-normalize | `OT/Shape/Normalize.cs` |
| hb-ot-shape-fallback | `OT/Shape/Fallback.cs` |
| hb-ot-shaper-* | `OT/Shape/*Shaper*.cs`, `OT/Shape/*Machine*.cs`, `OT/Shape/*.Generated.cs` |
| glyf/CFF outlines, name, head/hhea/maxp/OS2 | `Tables/*.cs` |
| hb-draw, hb-raster-draw | `Outline.cs`, `Raster/*.cs` |
| util/hb-shape | `tools/HbShape`, `tests/HarfBuzz.Tests/ShapeSuite/HbShape.cs` |
| (not HarfBuzz) pixel-space convenience shaper and font matching for GPUI | `Shaping/TextShaper.cs`, `FontFace.cs`, `Collection/` |
