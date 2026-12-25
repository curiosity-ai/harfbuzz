# HarfBuzz.Net — work plan

Port of HarfBuzz (C++, `.references/harfbuzz/src`) to pure C#. The shaping pipeline
(`hb_shape` → `hb-ot-shape` → GSUB/GPOS → complex shapers → fallback) is a line-by-line
port; font parsing for outlines/rasterization (`Tables/`, `Raster/`) predates it and
comes from the GPUI C# port.

## Status

**The port is complete**: everything in HarfBuzz 15.2 is ported except the native-library integrations (CoreText,
DirectWrite, Uniscribe, GDI, FreeType, cairo, glib/gobject, ICU, graphite2, wasm, and fontconfig/GLFW in util/); each
remaining difference is recorded below with its reason (search for "Recorded"). In brief:

- Shaping: hb-shape / hb-ot-shape with every complex shaper, normalization and fallback; OpenType GSUB/GPOS/GDEF,
  BASE, JSTF, MATH, feature variations, including the beyond-64k (MediumTypes) formats; AAT morx/mort, kerx/kern,
  trak, ankr, feat, ltag; legacy kern.
- Fonts: hb-face / hb-font / hb-ot-font, cmap (with DMAP), metrics, variations (fvar, avar 1/2, gvar, HVAR/VVAR/MVAR,
  cvar), glyf/GLYF, CFF, CFF2 and VARC outlines, COLRv0/v1, CPAL, sbix, CBDT/CBLC, SVG, synthetic slant/bold, every
  table sanitizer HarfBuzz runs; the beyond-64k tables (MAXP, HHEA/HMTX, VHEA/VMTX, GLYF/LOCA, GVAR, VORG 2).
- Libraries: hb-subset (every table, instancing, CFF2→CFF1, repacker with subtable splitting, the experimental entry
  points and hb_subset_depend), hb-raster, hb-vector (SVG, PDF), hb-gpu (encoders and shader sources).
- Public `hb_*` API: 445 functions ported, 106 not applicable by design (GC lifetime, user data, deprecated aliases;
  see "hb_* coverage"), 0 missing.
- For GPUI, not part of HarfBuzz: `TextShaper`/`FontFace`, font collection and matching, and the swash-compatible
  `GlyphRasterizer`/`ColorGlyphRasterizer` with TrueType/CFF/auto hinting.

Validation: the upstream suites pass in full (shaping in-house 5716/5716, aots 276/276, text-rendering-tests 437/437;
subset 1132/1132 byte-identical, repack_tests 7/7; vector 29/29 documents), the upstream `test/api`, `src/test-*` and
`graph/test-*` programs that apply are ported to xUnit, and `tests/HarfBuzz.NativeTests` compares the port with a
native 15.2 built from `.references` (`HB_ORACLE_LIB`): cmap, metrics, outlines, color, variations, shaping,
vertical kerning, sanitizer, layout and face API, buffer (de)serialization, raster, vector, GPU, subset and depend,
including corruption fuzzers, all with 0 mismatches (the subset fuzz: seeds 1-12 at 10 mutations per table, ~101 000
subsets each). Test count: 1628 (1590 in HarfBuzz.Tests, 38 in HarfBuzz.NativeTests), 0 failing; 8 skipped without
the oracle, 3 with it. The Release build has 0 warnings.

Performance: shaping runs at 0.95–1.26× the time of native HarfBuzz 15.0 (HarfBuzzSharp) in the same process across
the benchmark workloads; steady-state shaping allocates nothing (see Performance for the method and per-workload
numbers).

## Validation

Run with `dotnet test --solution HarfBuzz.slnx -c Release` (suite results are written to
`tests/HarfBuzz.Tests/bin/Release/net11.0/TestResults/shape-*.txt`), or
`dotnet run --project tools/HbShape -c Release -- --suite in-house [file-filter]`.
Only the test files listed (not `disabled_*`) in each suite's `meson.build` run, with the
same extra options as `run-tests.py`. `ShapeSuiteTests` fails if a suite drops below its
baseline; raise the baselines with the numbers here.

| Suite (`.references/harfbuzz/test/shape/data/…`) | Passing |
|---|---|
| in-house | 5716/5716 (100%), 173 skipped (unsupported options, and lines under `@shapers=` directives without `ot`, as run-tests.py skips them) |
| aots | 276/276 (100%) |
| text-rendering-tests | 437/437 (100%) |
| GPUI reference cases (`tests/HarfBuzz.Tests/HarfBuzzReference.txt`, via `TextShaper`) | all pass |
| Unicode BidiTest.txt / BidiCharacterTest.txt (`BidiConformanceTests`; full files opt-in) | all pass |

### Differential tests against native HarfBuzz (`tests/HarfBuzz.NativeTests`)

HarfBuzzSharp 15.0.0.100 (native HarfBuzz 15.0) is referenced by the test and benchmark
projects only (`tests/Directory.Packages.props`). The corpus is the bundled fonts, every font of
`.references/harfbuzz/test/{shape/data/*,api}/fonts` (905 faces) and the machine's system fonts
(382 faces here, reported but not counted). Shaping runs 40 seeded random strings per font
(`HB_NATIVE_SEED`, `HB_NATIVE_ITERATIONS`, `HB_NATIVE_FONTS`) with random direction, language,
cluster level and features, and prints a minimal reproducer per mismatching font in
`TestResults/native-*.txt`. Each test fails if more fonts mismatch than its baseline. The fuzz is
deterministic: strings are seeded from a stable hash of the font name (it used `HashCode.Combine`,
which is seeded randomly per process, so every run shaped different strings), and a mismatch is
confirmed and minimized on a fresh native font, so native 15.0's v-origin cache cannot make a
result depend on earlier calls. Native timeouts are reported and not counted as matches.

| Check (repository fonts) | Fonts matching native 15.0 | Baseline |
|---|---|---|
| cmap (U+0000–U+1FFFF, VS) | 903/905 | 2 |
| metrics (advances, h/v origins, extents) | 880/905 | 25 |
| outlines (`hb_font_draw_glyph`) | 902/905 | 3 |
| shaping fuzz (seed 1) | 629/905 (1 native timeout) | 275 |
| color (`ColorFonts`: CPAL palettes, COLRv0 layers, COLRv1 paint traces at the default and a named instance, sbix/CBDT PNGs at 3 ppems) | 899/905 | 6 |
| variations (`VariableGlyphs`: gvar/CFF2/VARC outlines, advances, extents at named instance 1) | 904/905 | 1 |
| vertical kerning (`VerticalKerningMatchesNative`: 2 736 shapes, TTB/BTT/LTR × feature sets, see Gaps) | 2 659/2 736 cases | 77 |
| sanitize (`CorruptFontsMatchNative`: 10 274 corrupted variants of 235 corpus faces, see below) | 202/235 | 33 |

Every remaining difference is a 15.0 → 15.2 change (triaged with `scripts/hbref.cc`,
`scripts/triage-native.py` and `scripts/triage-metrics-native.py`): the managed output equals 15.2.
Color (6): CBDT format 19 images (4 fonts; 15.2 added them) and linear gradients with P1 or P2 at P0 that
15.2 no longer paints (2). Variations (1): an anchored composite that 15.0 places differently from 15.2. Outlines (3):
that composite, `varc-deep-nesting.ttf` (15.2 stops a too-deep VARC graph by spending the budget) and
`cff1_seac_dotsection.otf` glyph 3, whose seac components 15.2 draws and 15.0 does not. Variable glyf
extents are compared within a unit because 15.0 rounds them where 15.2 floors and ceils. Metrics (25):
VARC/COLR v-origins 499 vs 500, CBDT format 19, rounding of CFF2, CFF and glyf v-origins and extents
(the 6 CFF1 differences of the old `Tables/CffTable` decoder are gone with the hb-ot-cff1 port). cmap (2):
Simp/TradArabicTest U+063B, which 15.0 maps through the Arabic PUA tables and 15.2 does not.

Sanitize: `SanitizerDifferentialTests` builds a text digest of everything a face exposes (face count,
upem, glyph count, table tags, cmap and UVS lookups, h/v advances, extents, glyf outlines, fvar axes and
instances, CPAL palettes, COLR layers and paint traces, PNG glyphs) for every color, variable or collection
face of the corpus and every 12th other one, each with 6 seeded corruptions of the sfnt directory and of
each of cmap, glyf, loca, hmtx, hhea, vmtx, head, maxp, fvar, CPAL, COLR, sbix (cut lengths, overwritten
header fields, random u32/u8), and compares it with native HarfBuzz through raw `hb_*` bindings
(`OracleNative.cs`). `HB_ORACLE_LIB` points those bindings at another build: with a shared library of
`.references/harfbuzz` (15.2: `g++ -O1 -fPIC -c src/harfbuzz.cc; g++ -shared -Wl,-Bsymbolic`) every variant
of seeds 1–7 (12 mutations) matches except a truncated VARC table (VARC is not sanitized yet, see Gaps); the
33 fonts that differ from 15.0 all match 15.2 (COLR/VARC extents rounding, CBDT format 19, glyf fixes).
`HB_SANITIZE_FILE=font` writes both digests of one file (`TestResults/sanitize-*.txt`).

Shaping: `scripts/triage-native.py` finds **no** mismatch left where the managed output differs from
15.2: all 360 reproducers are 15.0 → 15.2 changes (dotted-circle insertion after spaces,
unsafe-to-concat flags, fallback positioning, and every AAT font that mismatches: 15.2 changed
kerx/morx behavior to match CoreText). Native 15.0 also hangs on one in-house font (timeout, reported)
and its v-origin cache makes some results depend on earlier calls.

### Performance (`benchmarks/HarfBuzz.Benchmarks`, µs per shape call, 4-core container)

| Workload | chars | before | after | change | native 15.0 | 15.2 clang -O2 | ratio 15.0 / 15.2 |
|---|---|---|---|---|---|---|---|
| latin-paragraph (Plex) | 116 | 8.06 | 6.36 | −21% | 6.82 | 6.32 | 1.07 / 1.16 |
| latin-word | 5 | 0.572 | 0.446 | −22% | 0.45 | 0.38 | 0.93 / 1.08 |
| code-ligatures (Lilex) | 88 | 32.2 | 27.4 | −13% | 21.7 | 23.9 | 1.31 / 1.16 |
| cff-latin (Inter) | 44 | 3.49 | 3.18 | −8% | 2.43 | 2.31 | 1.26 / 1.39 |
| arabic (Noto Naskh) | 60 | 5.27 | 4.87 | −8% | 4.50 | 4.32 | 1.11 / 1.15 |
| devanagari (Noto Sans) | 61 | 12.7 | 12.0 | −7% | 10.1 | 11.0 | 1.22 / 1.12 |
| thai (Noto Sans) | 45 | 4.85 | 4.47 | −8% | 4.41 | 3.87 | 1.01 / 1.11 |
| nastaliq (Noto Nastaliq Urdu) | 65 | 53.8 | 49.9 | −7% | 38.8 | 39.8 | 1.32 / 1.29 |
| roboto-var (Roboto-Variable, wght=700) | 116 | 17.8 | 7.26 | −59% | 5.79 | 5.39 | 1.19 / 1.35 |
| aat-tamil (in-house morx font) | 48 | 11.9 | 9.59 | −20% | 7.43 | 7.02 | 1.29 / 1.34 |

Method (this session had the machine to itself). Before/after: both builds load into one process in separate
`AssemblyLoadContext`s and run interleaved ~20 ms rounds after 3.2 s of warm-up (so host-level drift hits both
equally); a workload's number is the median over 7 such processes (alternating which build loads first) of the
median per-round time, the change the median of the per-process ratios (spread ±1–2%, code-ligatures ±4% from
per-process PGO decisions). Separate fresh processes alternating builds were too noisy here: the same build drifts
±15% between half-second windows in one process (the host, not the JIT). "Before" is 8bfc813 (preview.11).
Native: the benchmark's own HarfBuzzSharp 15.0 column (ratio from the same process as the managed number) and a
clang -O2 build of `.references/harfbuzz` 15.2 (`harfbuzz.cc`, a C driver doing the same calls with UTF-8 input),
run right after it; medians of 5 rounds. gcc -O2 15.2 is ~10–15% slower than both (code-ligatures 27.3 µs), so
the native column depends on the compiler as much as the remaining gap does. `perf` works for profiling with
`DOTNET_PerfMapEnabled=1` (perf maps and jitdump; `perf inject --jit` then annotates JIT code).

Profiles of native 15.2 and of the port now have the same shape and close shares (apply_forward 20–33%,
pair/chain-rule application, PairPosFormat2 ~22% of cff-latin in both); what is left is codegen (register
pressure in the inlined apply loop, data-dependent font-table loads) rather than a missing cache or algorithm.

What made shaping fast, in order of effect (all exact: no shaping output changes):
- per-subtable mapping caches (`MappingCache`, `hb_cache_t<16,8,8>`): first-glyph coverage of every
  subtable (first 32 of a lookup), PairPosFormat2 class definitions; second-glyph digests per ligature
  set and pair set (HarfBuzz's `external_cache_t`s)
- face-level cmap (unicode → glyph) and GDEF glyph-props caches; cmap/hmtx no longer search the table
  directory on every call
- `R.U16/U32` check their range once and read unaligned; GSUB/GPOS/GDEF bytes are an array segment
  (`TableBytes`) instead of `ReadOnlyMemory.Span` on every access
- lookups skipped when their second glyphs miss the buffer digest (`digest_second`, unless
  unsafe-to-concat flags are produced)
- bitmap pre-filters before the decomposition, composition and mirroring binary searches
- (Chain)ContextFormat2 class caches (`ContextCache`, nastaliq 78–83 → 51 µs): HarfBuzz's syllable-byte
  class cache for each lookup's costliest format 2 subtable while it is applied forward (`cache_enter`; not
  while a syllabic shaper keeps syllables, `Buffer.SyllableAllocated`; substituted glyphs get 255 again),
  mapping caches for input and lookahead classes, and per-rule-set first-class digests. Beyond HarfBuzz
  (same answers): ContextFormat2 and chain backtrack classes also get mapping caches, classes that do not fit
  the syllable byte's nibbles fall back to them, and the rule-set loops look the first two glyphs' classes up
  once instead of per rule. One deliberate difference: HarfBuzz tests the digest before looking at the second
  glyph, which skips the slow path a skippable second glyph takes and can change unsafe-to-concat flags; here
  the digest is tested after it, so output stays as before. `ContextCacheTests` shape random strings with and
  without the caches (`ApplyContext.ClassCachesDisabled`) and a crafted font for the invalidation.
- `PositionDefault` sets the advances in one pass (`Font.GetGlyphHAdvances`, hb's `get_glyph_h_advances`): hmtx
  read through `TableBytes` with the scale hoisted (latin-paragraph −4%)
- Indic consonant positions (`consonant_position_from_face`: up to eight would-substitute tests per consonant)
  cached per plan by (consonant, virama) glyph pair with the operations they charged, used when the buffer
  still has those operations, so max-ops behavior is unchanged (devanagari −10%; `ContextCacheTests`)

This session (all exact; measured as above, change on the workloads it moved):
- variable fonts: `Font.VarCache` per font and coordinate array — hb-ot-font's advance caches (`hb_cache_t<24,16>`,
  horizontal and vertical) and region scalar caches (`hb_scalar_cache_t`) for HVAR/VVAR and for the GDEF store
  that GPOS device/variation deltas use (HarfBuzz keeps that one per apply context; the scalars are the same).
  Entries are single words set to their only possible value, so threads share them without locks; a new
  coordinate array (every `SetVariations`) gets a new cache (roboto-var −59%; `VariableFontTests` pins 15.2 output
  across coordinate changes and checks steady-state allocation)
- AAT: per-subtable class caches (`hb_aat_class_cache_t`, a `MappingCache` block on each morx/kerx subtable
  accelerator) in `StateTable.GetClass` (aat-tamil −20%; `AatTests.ClassCachesGiveTheSameOutputWarm`)
- subtables whose first-coverage cache already holds "not covered" for the glyph are skipped before dispatch
  (every subtable's apply starts with that coverage and returns false; latin −11–14%, cff-latin −7%, others −2–3%)
- each subtable's type and format resolved to a `SubtableKind` when its lookup loads, one switch per apply
  (`apply_to<Format>`; −2–5% except cff-latin)
- skipping iterator `Next`/`Prev` match the first glyph inline with the skipped run out of line (`next_slow`;
  −1–5%), and the match dispatch is inlined (−1–2% on the context-heavy workloads)
- the lookup scan in `ApplyForward` is `SetDigest.FindFirst`, a small loop that keeps the digest in registers
  (code-ligatures −6.5%); the subtable accelerators are one array of structs (`LookupInfo.Accels`, latin −2.5%)
- the face remembers its last shape plan (`Face.LastShapePlan`, no key hashing; latin-word −6%) and
  `Script.HorizontalDirection` uses a plain binary search

Tried without gain (reverted): a per-map array of lookup digests for `ApplyStages`; an empty digest for null subtables instead of an offset
test; hoisting the cmap out of the normalizer's loop; an out-of-line candidate-subtable scan (2–6% slower);
splitting `GetClass` into inline syllable hits and an out-of-line slow path. Earlier: hoisting the lookup
digest/mask/props into locals in `ApplyForward`; passing the lookup and subtable index to `ApplySubst`/`ApplyPos`
for the context caches (a reference store per subtable: write barrier).

Remaining ideas (each a few % at most): mapping caches for ChainContextFormat3's lookahead/backtrack coverages
(HarfBuzz does not cache them; code-ligatures spends ~5% in those searches); cff-latin's 62-subtable chain lookup
walks every subtable digest per candidate glyph, as HarfBuzz does, with more spills.

Glyph rasterization (`GlyphRasterizer`, IBM Plex Sans 'g' at 32 px, bounds + mask): 9.1 → 6.6 µs in
0.1.0-preview.4/5, with bit-identical masks (`RasterizerGoldenTests`): flattened segments reach
`CoverageRasterizer.AddLine` without interface dispatch (`CoverageLines` struct sink), `AddLine` uses native
min/max/float→int (its values are in range) and a single-row fast path, curve points are computed four at a
time, and the canvas is not cleared twice. Most of the time is `AddLine` itself (~250 segments for that glyph at 0.01 px tolerance).

No in-house failures remain. directwrite.tests:5 and harfbust.tests:6 are DirectWrite/HarfRust
expectations under `@shapers=` directives without `ot`, which run-tests.py does not run with the ot
shaper either.

### Hinting (`Raster/Hinting/`, `GlyphHinting.Smooth`)

A port of what swash 0.2.10 (GPUI's Linux rasterizer, `.hint(true)`) runs through skrifa 0.40.0 with
`HintingMode::Smooth { lcd_subpixel: Horizontal, preserve_linear_metrics: true }`: the TrueType
bytecode interpreter (FreeType v40 with backward compatibility: only y moves), skrifa's FreeType-style
glyf scaler (26.6 points, phantom points, composites) and CFF hinting (blue zones, stem hints, hint maps,
FreeType's DICT number parsing). `HintingOracleTests` compare outlines with swash fixtures written by
`scripts/hinting-oracle/generate.sh` (a Rust program pinned to GPUI's crate versions); every point is
equal. Swept by hand against the oracle (all glyphs, 3–7 sizes incl. 19.5 and 26): IBM Plex Sans ×4,
Lilex ×3, Noto Sans Arabic/Hebrew/Devanagari, DejaVu, Liberation, FreeSans, Droid Sans Fallback (TrueType);
Inter, Noto Sans CJK SC, Source Han Sans subset, URW base35, FDArrayTest257 (CFF) — no differences.
GPUI's bundled Noto Sans Devanagari 2.007 (ttfautohint 1.8.4; fixture `tt-devanagari`, a subset with the original
glyph ids) is equal at every glyph and 19 sizes from 10 to 64 px incl. GPUI's 20/30 px, and its 20 px masks at the four
subpixel offsets are within the coverage tolerance of swash's. The Devanagari stems that differ in GPUI's text_scripts
parity scene are not a hinting difference: Rust GPUI's `CosmicTextSystem::new` loads the system fonts, and its fallback
picks Debian's Noto Sans Devanagari 2.001 (`/usr/share/fonts/truetype/noto`, other outlines and hinting, दु 520 units
wide instead of 531) over the bundled 2.007; Arabic and Hebrew likewise. The port's render with the system copies of
those three fonts differs from Rust's only in the wrapped Arabic card (and one pixel).
Cost: Plex 'g'/'h' at 32 px bounds + mask 4.75 → 5.75 µs; CJK 4.72 → 5.08 µs.

Glyf fonts without instructions (maxp `maxSizeOfInstructions` 0, no fpgm/prep) take skrifa's automatic
hinter (`Raster/Hinting/AutoHint/`, FreeType's autofit as skrifa ports it), as swash's `Engine::AutoFallback`
does; CFF fonts always take the CFF hinter. Ported: the nominal shaper mode swash gets (skrifa without its
`autohint_shaping` feature, i.e. FreeType without HarfBuzz: glyph styles from the cmap through skrifa's own
charmap selection and iterators; skrifa's best-effort GSUB coverage is opt-in, see below), the 60 scripts / 90
styles / coverage ranges (converted by `scripts/extract-autohint-styles.py` from skrifa's generated tables),
per-style standard widths and blue zones (latin incl. "long" Hebrew zones and neutral zones; cjk fills/flats;
indic without blues), outline analysis (near/weak points, directions, segments, edges, links, serifs), latin
and cjk edge hinting (blue snapping, stem widths, lowercase m, serifs, cjk stem centering) and IP/IUP-like
point interpolation. Unscaled style metrics are computed once per font on first use and shared by all sizes
and threads (skrifa recomputes them per hinting instance; same results). Fixtures `autohint-*` cover dehinted
IBM Plex Sans (regular, italic), Noto IKEA Hebrew/Latin, Noto Sans Devanagari/Arabic, Noto Nastaliq, Noto Sans
Oriya and a Tibetan font (indic), M+ 1 (cjk) and a format 13 cmap font (every glyph falls back to the cjk
style), 3–13 sizes from 8 to 48 px incl. 19.5/21/28. Swept by hand (`HINTING_SWEEP_DIR`, every glyph, 2–18
sizes): those fonts plus dehinted Noto Sans/Italic, Noto Serif Bold, DejaVu Sans/Serif Bold, Liberation
Sans/Mono, Noto Sans Hebrew/Thai/Georgian/Arabic/Devanagari, Noto Naskh Arabic, Droid Sans Fallback (12k
glyphs), Noto Sans Oriya Bold/Limbu/Syloti Nagri/Yi/Symbols2, Noto Serif Tibetan/Tangut, Mada and Estedad
(default instance), a 20k-glyph CJK test font and GPUI's tofu/fallback/color test fonts: about 531,000
outlines, all equal. Cost (bounds + mask at 32 px, one loop): dehinted Plex 'g'/'h' 5.0 → 8.9 µs, M+ 1 '永国'
4.7 → 9.8 µs (interpreter-hinted Plex in the same loop: 6.9 → 10.7 µs).

Also as skrifa: implied `seac` in CFF charstrings (accent then base from the Top DICT charset, fresh stem
hints for each; CID-keyed fonts fail), CFF2 (32-bit INDEXes, FDSelect format 4, `blend`/`vsindex` in
charstrings and Private DICTs through read-fonts' BlendState over the item variation store) and variation
instances: `HintingCoords` normalizes a face's `Variations` exactly as swash's `normalized_coords` (Fixed
math, avar; GPUI's coordinates), all-zero coordinates are the default location, and glyf outlines get gvar
deltas before interpretation (dense/sparse tuples, FreeType's interpolation of untouched points, composite
offsets and phantom points, HVAR-style phantom rounding), the interpreter's unscaled points the rounded
deltas, the CVT cvar deltas; unhinted and autohinted instances take the same deltas (unscaled, rounded).
`ColorGlyphRasterizer`'s `GlyphHinting` overloads draw COLRv0 glyphs as swash's `Source::ColorOutline`
with `hint(true)` (GPUI's emoji path): hinted layers, swash's image placement from the layers' points and its
8-bit blit. Fixtures: `cff1-seac*`, `cff-three`, `selawik-var-*`, `roboto-var-wdth`, `comfortaa-var`,
`cvar-gvar-*`, `cff2-*`, `autohint-mplus-var`, `colr-*` (layers point for point; images with exact placement
and pixels within 32 levels — our coverage rasterizer is not zeno's, which the same masks show for plain text).
Swept by hand: URW Nimbus Sans/C059/Bookman with accented glyphs rewritten as seac; Selawik, Roboto, Comfortaa,
Noto Sans Hebrew VF and M+ 1 VF at 2–3 instances; AdobeVFPrototype (default and 3 instances), a 60-axis CFF2
store; BungeeColor, Twemoji, colr-table, colr-shared-layers, RocherColorGX, GPUI's color and variable test
fonts (color images) — about 60,000 outlines/images, all equal. Not ported because swash's options never use
them: hdmx widths, COLRv1 (swash draws only COLRv0 layers in color; `ColorGlyphRasterizer` paints v1 unhinted).

`GlyphHinter.Mode` selects FreeType's `FT_LOAD_TARGET_LIGHT` (`Light`) or `FT_LOAD_TARGET_MONO` (`Mono`) instead of swash's
target (`Subpixel`, the default and unchanged), and `HintedOutline.Advance` is the advance FreeType gives with it. Compared
with FreeType 2.13.2 (`scripts/hinting-oracle/freetype.c`): fixtures `freetype-*`, and by hand every glyph of the test
suite's Plex, Lilex, Noto (instructed and dehinted) and Inter fonts at 11 whole sizes from 8 to 48 px in both modes: all
TrueType outlines and advances equal. One Inter (CFF) glyph lacks a zero-length line that FreeType keeps, in every mode.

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
- [x] Fallback mark positioning/spacing, zero-width marks, legacy `kern` (formats 0-3, OpenType and
      Apple headers, through the shared `KerxTable`, including format 1 state machines)
- [x] AAT (`OT/Aat/`): morx/mort (rearrangement, contextual, ligature, noncontextual, insertion;
      chains with feature flags compiled per cluster range by `AatMapBuilder`, hb-aat-map), kerx
      formats 0/1/2/4/6 (ankr anchors, control-point and coordinate actions, cross-stream), trak,
      feat, ltag; hb-ot-shape integration (morx instead of GSUB with the "dumber" shaper, kerx instead
      of GPOS, trak with STAT, deleted-glyph removal). Tables are sanitized at load like HarfBuzz
      (a failing morx/kerx reads as absent); the subtable glyph sets of the C++ accelerators are
      ported because their skips change results (`AatAccel.cs`). Font contour points are disabled,
      as in HarfBuzz's OpenType font functions (`Font.TryGetGlyphContourPoint` returns false).
      ankr is sanitized whole (every GlyphAnchors the lookup reaches; one failing record drops the
      table). The `hb_aat_layout_*` queries are public as `AatLayoutInfo` (has substitution /
      positioning / tracking, `GetFeatureTypes`, `FeatureTypeGetNameId`,
      `FeatureTypeGetSelectorInfos`); `AatDifferentialTests` compares them, and shaping with
      corrupted ankr tables, against native on the corpus AAT fonts
- [x] Sanitizer (`OT/Sanitizer.cs`, hb-sanitize: ops accounting, 64-bit check_struct, visit_subtables)
      for GSUB/GPOS/GDEF (`OT/Layout/LayoutSanitize.cs`, with `lazy_some_gpos`), CBLC/CBDT, avar and SVG:
      a failing table reads as empty as in 15.2, which never edits (HarfBust's GSUB, color-fonts.tests:27)
- [x] dfont (Mac resource fork) collections (`Face`, hb-open-file); plain sfnt data ignores the face index
- [x] CFF (`OT/Cff1.cs`, hb-ot-cff1 + hb-cff1-interp-cs) on the `OT/Cff2.cs` interpreter: charset/encoding
      checks, FDSelect 0/3, private DICTs, glyph names, std_code_to_glyph, seac (outlines and extents),
      dotsection; `Tables/CffTable` is gone and `FontFace` draws CFF through the port
- [x] Synthetic slant/bold (`SyntheticOutline.cs`, hb-outline: recording pen, slant about the h origin,
      FreeType's EmboldenXY) in `Font.DrawGlyph`, synthetic extents from paint, then draw, then the OT
      extents; COLR paints through an unsynthetic sub-font (`Font.Unsynthetic`)
- [x] SVG table: `OtColor.HasSvg`, `GlyphReferenceSvg`, document index/range, paint_glyph's image call
- [x] Mac cmap: MacRoman (with unicode_to_macroman's 16-bit truncation) and other Mac subtables (ASCII);
      Arabic fallback's Windows-1256 path (`ArabicWin1256.Generated.cs`)
- [x] Nested lookups set and restore the nested lookup's props (mark filtering set) as
      dispatch_recurse_func does; no corpus difference remains
- [x] Variations: fvar, avar (v1 and v2), HVAR/VVAR/MVAR, item variation store; FeatureVariations 1.0
      and 1.1 (`LookupVariationRecord`s, their true conditions in the shape-plan key; null conditions
      are true; `OT/Layout/Conditions.cs` is shared with VARC)
- [x] CFF2 (`OT/Cff2.cs`, hb-ot-cff2 + hb-cff2-interp-cs + the hb-cff charstring interpreter): DICTs,
      CFF2 INDEX, FDSelect 0/3/4, blend/vsindex over the CFF2 ItemVariationStore, op/call/budget
      limits, `hb_draw_session_t` semantics; outlines and extents at any coordinates
- [x] VARC (`OT/Varc.cs`): variable composites with MultiItemVariationStore/SparseVarRegionList
      deltas, TupleValues, conditions, axis/transform variations, decycler and budgets; leaves drawn
      by glyf, CFF2 or CFF; `hb_ot_draw_glyph_or_fail` and `hb_ot_get_glyph_extents` order
- [x] `FontFace` draws TrueType and CFF2 outlines through the port (glyf points shifted so that
      xMin = lsb, as HarfBuzz does; header bounds moved likewise)
- [x] gvar (`OT/Glyf.cs` `Gvar`, port of `apply_deltas_to_points`: shared/private point numbers,
      packed deltas, intermediate regions, IUP of untouched points): varied glyf outlines, phantom
      points (advances/origins without HVAR) and extents; `Font.DrawGlyph` (`hb_font_draw_glyph`,
      quadratic path builder); `FontFace.WithVariations` instances (shaping, outlines, bounds,
      advances, weight) and `FontFace.VariationAxes` for callers such as GPUI
- [x] Color (`OT/Color/`, `Paint.cs`, `OtColor.cs`): CPAL, COLRv0 layers, the COLRv1 paint graph
      (all 32 formats + PaintGlyph 33, variable paints, clip boxes, `hb_decycler_t` cycle detection,
      nesting/edge limits), sbix and CBDT/CBLC PNG glyphs (formats 17/18/19, index formats 1/2/3/5,
      strike choice) and their extents; `Font.PaintGlyph`/`TryPaintGlyph` (`hb_font_paint_glyph`)
      over a struct `IPaintFuncs`; `hb_ot_color_*` as `OtColor`; COLR glyph extents (`PaintExtents.cs`:
      hb-paint-extents, hb-paint-bounded and the hb-geometry boxes), the `hb_paint_bounded` check for
      v1 glyphs without a clip box, the `HB_BUDGET_GLYPH` paint budget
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
      cached per thread, recursion match positions are kept per nesting depth, and the shape-plan
      key compares user features through a per-thread probe (`SteadyStateShapingWithUserFeaturesDoesNotAllocate`);
      the Indic shaper compares script tags, not strings (`SteadyStateIndicShapingDoesNotAllocate`; it allocated
      64 bytes per syllable, devanagari 1.22 → 1.13× native)

## Gaps / next

- [x] Hinting: the autohinter's `autohint_shaping` (hb-rest): skrifa 0.40's `ShaperMode::BestEffort`
      (outline/autohint/shape.rs) as `AutoHint/AhShaper.cs`, opt-in through `GlyphHinter.AutohintShaping =
      AutohintShaping.BestEffort` (default `Nominal`, what GPUI's swash build does): GSUB outputs of a style's
      scripts and features get that style (glyph style map steps 1, 3a, 3b, read-fonts' script tags and table
      validation), feature styles shape their blue characters with the feature's single substitutions, and
      multi-character clusters keep all their glyphs. Verified against swash built with skrifa's feature
      (`scripts/hinting-oracle/shaping/`, `gen_shaping` in generate.sh): fixtures `autohint-shaping-plex-*` (every
      glyph; 70 of them differ from the nominal mode) and a by-hand sweep of every glyph of the 168 instruction-less
      glyf fonts with a GSUB in the test corpora at 9/13/24 px, all equal (one font with an empty glyf table is
      drawn by swash and refused by `TtOutlines`, in both modes; not a shaping difference)
- Recorded, not a HarfBuzz difference: hinted color images (`ColorGlyphRasterizer` with `GlyphHinting`, the swash
  emulation for GPUI) are within 32 levels of swash's, not bit-exact: the coverage rasterizer is not zeno; the hinted
  layer points are equal.
- [x] AAT leftovers: the per-subtable class caches were done on hb-speed (see Performance); `hb_aat_layout_select_language`
      is internal to HarfBuzz and not needed here (the shape-plan cache keys on the language, so the morx language
      selector is part of the plan)
- [x] Color: SVG documents. HarfBuzz 15.2 only hands them out: `hb_ot_color_glyph_reference_svg` and paint_glyph's
      `image` call with `HB_PAINT_IMAGE_FORMAT_SVG` (`SVG::accelerator_t::paint_glyph`); hb-raster paints BGRA/PNG images
      only, hb-vector embeds PNG only, and svg.hh's document cache (`get_or_create_doc_cache`, gzip-normalized blobs) has
      no caller in 15.2. The port does the same (`OtColor.GlyphReferenceSvg`, the image call), so nothing is left to
      port. The two synthetic-slant edge cases were fixed on hb-gaps and are covered against 15.2: a nested
      PaintColrGlyph in a synthetic font paints through the parent with its slant (`PaintingTheSubFontAppliesTheParentSlant`),
      and `colr-transform-no-inverse` glyph 7's NaN bounds union like `hb_min`/`hb_max` (`NaNPaintExtentsUnionLikeHbMin`);
      `ColorFonts`' synthetic slant/bold sweep (extents and paint traces) matches 15.2 on all 1322 corpus fonts
- [x] Sanitizer emulation for the sfnt directory (`OpenTypeFontFile::sanitize`: table records, TTC
      directories incl. version 1.1/2 headers, dfont resources; a failure empties the blob, so no faces or
      tables), head, maxp (any 1.x version), OS/2 (per-version tails), cmap (every subtable; format 15),
      fvar, CPAL, sbix, COLR (v0 records, base glyph/layer/clip lists, every paint format with
      HarfBuzz's recursion limit and PaintComposite's ops, color lines, delta-set map, variation store),
      gvar (`sanitize_shallow`). Found by the corruption fuzz and fixed along the way: tables are found by
      binary search from 16 directory entries on (`find_table_index`), cmap encoding records by HarfBuzz's
      binary search, the last format 14 (or a format 15) subtable is the UVS one, format 4 ignores its
      length field, OS/2 typo metrics need `has_data`, glyf composite records must fit whole (24-bit gids
      only in GLYF), components are walked with HarfBuzz's decycler and glyph budget, a broken loca entry is
      `Glyph ()` with gid -1 for its phantom metrics, header xMin/yMax count for empty glyphs, coordinates
      accumulate in int, gvar data is clamped to the table and its glyph count is the face's, point and
      delta runs past their count fail, a COLR base glyph record with a null paint is a (Null) paint, a null
      Affine2x3 is zeros, stop alpha rounds half away from zero, and a variable font starts with one
      normalized coordinate per axis (`_hb_font_init_variations`, also the face index's named instance).
      GSUB/GPOS/GDEF, CBLC/CBDT, avar and SVG were already sanitized (the beyond-64k MediumTypes layout formats
      are sanitized and applied since hb-be, see "Beyond-64k and paint funcs")
- [x] Sanitizers: VARC, HVAR/VVAR/MVAR and post were added on hb-gaps; CFF and CFF2 now too (hb-rest): the CFF2
      accelerator sanitizes its variation store (`CFF2ItemVariationStore::sanitize`, a failing one is the Null store whose
      blends take no deltas), and DICT reals parse through a port of `hb_number_parser_t` (`NumberParser.cs`, `parse_bcd`:
      a malformed real is a DICT error that invalidates the accelerator). The sanitizer fuzz corrupts CFF and CFF2 as
      well: seeds 1-4 match 15.2 with 0 mismatches
- [x] One live budget per draw session, as `hb_draw_session_t::get_budget`: VARC records and every glyf,
      CFF2 and CFF leaf they reach spend the VARC context's budget; `Font.DrawGlyph` threads it through
      VARC, glyf, CFF2 and CFF; glyf charges HarfBuzz's `get_points`/`load_points` costs and gvar's (shared
      and private point numbers, one per tuple region walk, one per point of an applied tuple), drops
      all-zero coordinates at the top, and VARC evaluates regions through `hb_scalar_cache_t` (a cached
      region is not charged again; children share it at the same coordinates). The COLR paint context
      uses the paint funcs' budget when they have one (`hb_paint_extents`), so color stops, the glyph
      clips' outline loading and their segments spend one budget. `DrawBudgetTests` compare the spent
      budget with HarfBuzz 15.2 (draw funcs with `get_budget_remaining`) on every VARC, CFF2 and gvar test
      font at the default and two other coordinates: all equal
- [x] Vertical kerning, as HarfBuzz does it: only `vert` is on by default in vertical text, `vkrn` (when
      the client asks) is the kerning feature there, GPOS applies it, and without it in GPOS the legacy
      kern table's vertical (and cross-stream) subtables apply; kerx/kern AAT subtables follow their
      coverage bits. Already matched HarfBuzz 15.2; now covered by `VerticalKerningTests` (built fonts with
      GPOS kern/vkrn, kern tables with horizontal, vertical and cross-stream subtables, and the corpus fonts
      with vertical kerning: 2 736 cases equal to 15.2, pinned 15.2 outputs; 77 differ from 15.0, which did
      not apply the kern table in vertical text and had the cross-stream kern bugs 15.2 fixed)
- [x] `AatTests.SteadyStateAatShapingDoesNotAllocate` saw 88 bytes: the one-time on-stack-replacement
      transition on the second call of a Tier-0 looping method (gone with `DOTNET_TC_QuickJitForLoops=0`);
      the test now warms up three rounds before measuring
- [x] Shaping speed: 7–22% faster on every workload, 59% on a variable font, 20% on AAT; now 0.93–1.32× native
      15.0 and 1.08–1.39× a clang -O2 15.2 build. What is left is codegen, not caches (see Performance)
- Rule, not a task: `[module: SkipLocalsInit]` is on, so every `stackalloc` must be fully written before it is read
  (a missing `Clear()` in the map builder once made required features flaky)
- [x] Subsetting (hb-subset): ported, see the next section

## Subsetting (hb-subset) — `src/HarfBuzz/Subset/`

Public API: `SubsetInput` (unicodes, glyphs, name ids/languages, layout features/scripts, drop and
no-subset tables, `SubsetFlags`, axis pinning: `PinAxisLocation`, `PinAxisToDefault`, `PinAllAxesToDefault`,
`SetAxisRange`), `SubsetPlan.Create`, `Subsetter.Subset(face, input)` → font bytes, `Subsetter.SubsetFace`.
`tools/HbSubset` is an hb-subset-like CLI (`--suite name|all`, `--dump suite index dir` writes actual and
expected fonts for ttx diffs).

Validation: `SubsetSuiteTests` runs every upstream `test/subset/data/tests/*.tests` suite of meson.build
(1132 font comparisons, byte for byte against `expected/`, as `run-tests.py`; fonttools is not used as a
fallback) with per-suite baselines. **1132 / 1132 byte-identical**: every suite is at 100 %.

- [x] Serializer (`hb_serialize_context_t`: push/pop_pack with dedup, links of every width/whence,
      virtual links, snapshots, zerocopy, repack_last), plan (`hb_subset_plan_t`: unicode/gid closure,
      cmap UVS, glyf composites, CFF seac, layout closure through the api branch's `LayoutClosure`,
      pruning features/langsys, duplicate features, name id closure), driver (`hb-subset.cc` table order,
      dependencies, buffer growth, face builder with checksums)
- [x] Tables: glyf/loca, cmap (4/12/14, format 4 overflow retry), hmtx/vmtx + hhea/vhea, maxp, head, OS/2
      (unicode ranges), post, name, hdmx, sbix, CBLC/CBDT, GSUB/GPOS/GDEF (every lookup type, extension,
      context/chain context, ClassDef/Coverage format selection, FeatureVariations format-1 conditions,
      GDEF var store), HVAR/VVAR, gvar/GVAR, fvar/avar/MVAR/cvar passthrough, CFF (subroutine subsetting,
      desubroutinize, hint dropping, charset/encoding/FDSelect), VORG
- [x] Repacker (`hb-repacker.hh`, `graph/graph.hh`, `graph/serialize.hh`): shortest-distance sort with
      priorities, 32-bit spaces, isolation, duplication of shared children, GSUB/GPOS extension promotion;
      `RepackSuiteTests` runs upstream's `repack_tests` (6 of 7 succeed with valid GSUB/GPOS)
- [x] Repacker subtable splitting (`RepackerSplit.cs`: `_presplit_subtables_if_needed`, `Lookup::split_subtables_if_needed`
      / `add_sub_tables`, `graph/pairpos-graph.hh` formats 1/2, `markbasepos-graph.hh`, `ligature-graph.hh`,
      `coverage-graph.hh`, `classdef-graph.hh` with `class_def_size_estimator_t`, `split-helpers.hh`, and the graph
      helpers `move_child(ren)`, `mutable_index_for_child`, `remap_child`, `unshare_duplicate_children`); all 7
      `repack_tests` pass and are byte-identical with native 15.2
- [x] CFF2 without instancing (`Cff/Cff2Subset.cs`: blend operands, vsindex prefixes, subroutine subsetting,
      desubroutinize, hint dropping, FDSelect 3/4, var store copy); the instantiate_cff2*/downgrade_cff2
      suites and the CFF2→CFF1 downgrade need the instancer
- [x] CFF charstring work budget shared by the plan (`cff_budget`: seac closure, flattening, subroutine
      subsetting), subroutine-count limit, DMAP subsetting and DMAP-aware plan cmap
- [x] Instancer: axis normalization (fvar + avar v1, 2.14 rounding), `rebase_tent` solver, tuple variations
      (`Var/TupleInstancer.cs`: change_axis_limits, merge, inferred deltas, IUP optimization
      `Instancer/Iup.cs`, shared points/tuples compile), `item_variations_t` (`Var/ItemVariations.cs`: region
      tuples, instancing, optimized re-encoding with VarIdx map, region list/VarData serialize); full and partial
      instancing of glyf/gvar (`Tables/GlyfInstancer.cs`, `Var/GvarSubset.cs`), cvar→cvt, HVAR/VVAR, MVAR, GDEF
      var store + GPOS/GDEF device deltas, FeatureVariations (collect_feature_substitutes_with_variations,
      condition formats 1-5 classified/evaluated), COLRv1 (paint value deltas, scale→transform rewrites,
      non-negative radial gradients, instanced var store and delta-set index map), CFF2 full and partial
      instancing (`Cff/Cff2Instancing.cs`: per-VarData region transforms, folded defaults, rewritten
      charstring and Private DICT blends, instanced CFF2 var store; full instances resolve blends
      at the instance; absolute-coordinate rounding `cff2_cs_rounding_t` with deltas, Private DICT blends,
      `update_instance_metrics_map_from_cff2`), STAT, fvar, avar v1,
      OS/2/hhea/post metrics, head bbox
- [x] CFF2→CFF1 downgrade (`Cff/Cff2ToCff1.cs`: `hb-subset-cff2-to-cff1.hh`, `serialize_cff2_to_cff1`,
      `hb-cff-specializer.hh`, `hb-cff-width-optimizer.hh`, command capture in the flatten pass)
- [x] avar2 partial instancing (`SubsetPlanAvar2.cs`: `_compute_avar2_reachable_ranges`, self-contained pins,
      `_hb_avar2_region_is_dead`, `collect_dead_regions`; `Tables/AvarSubset.cs`: `_subset_avar2` with rebased
      regions, privatized shared rows, offset-compensation knots and `_avar2_estimate_offset_error`; gvar
      `cull_tuple_variations` / `cull_unreachable`); `SubsetAvar2Tests` ports test-subset-avar2.c (19/19), and the
      TestAvar2Instance.ttf instances of those tests are byte-identical with native 15.2 hb-subset
- [x] VARC (`Tables/VarcSubset.cs`: `VARC::closure_glyphs`, `VARC::subset` / `varc_subset_plan_t` with record
      recompilation, ConditionList / Condition serialize and `collect_var_indices`, MultiItemVariationStore /
      SparseVarRegionList / MultiVarData subset with axis remapping; instancing an axis VARC references fails as
      upstream); `SubsetVarcTests` ports test-subset-varc.c (13/13); the upstream VARC test fonts subset
      byte-identically with native 15.2. FDSelect sanitizing uses the face glyph count (VARC fonts whose CharStrings
      INDEX is shorter than the face)
- [x] BASE instancing (`BASE::subset_varstore`: instanced store, remapped `base_variation_idx_map`); the
      NotoSansCJK-VF / NotoSerifHK BASE instances are byte-identical with native 15.2
- [x] cvar partial instancing (`cvar::subset`: decompile, instantiate, compile without shared points); the
      Muli, Comfortaa, Selawik and TestCVARGVAR instances are byte-identical with native 15.2
- [x] Layout conditions (`Layout/LayoutConditions.cs`): `Condition::collect_var_indices` with
      `layout_condition_values`, GSUB/GPOS `collect_feature_variation_indices`, `instantiate_condition_values`
      (private scaled rows, int16 bias regions) and the remapped `layout_condition_idx_value_map`,
      `Condition::subset_lookup_condition` (formats 0-5, constant folding) in ConditionSet subsetting,
      FeatureVariations 1.1 LookupVariationRecord / FeatureLookupsTable / LookupConditionRecord / LookupIndexList
      subset and closure, `_collect_instanced_lookup_variations`; the upstream feature-variation-* API test fonts
      and the in-house lookup-variations font subset and instance byte-identically with native 15.2
- [x] COLR (v0, v1 paints, layer/clip lists, var store, delta-set index map, instancing) and CPAL
- [x] MATH (closure, variation indices), BASE (variation indices, instancing)
- [x] SVG and kern: HarfBuzz 15.2 does not subset them (they are dropped, or passed through with
      `PassthroughUnrecognized`), as here
- [x] `repack_tests` (`RepackSuiteTests`) and `test/api/test-subset*.c` on a C-shaped shim
      (`tests/HarfBuzz.Tests/Upstream/HbApi.Subset.cs`, `Upstream/Subset/*Tests.cs`): cmap, glyf, hmtx, vmtx,
      hdmx, os2, post, nameids, sbix, cbdt, gpos, hvar, vvar, drop-tables, cff1 (33/33), cff2, avar2, varc, colr
      (17/17): 0 failing, 0 skipped
- [x] `hb_subset_serialize_or_fail` (`SubsetSerialize.SerializeOrFail`, hb-subset-serialize.cc); `RepackerTests` ports
      src/test-repacker.cc (all 60 tests: graph operations, sorting, duplication, isolation, spaces, extension
      promotion incl. 1.2 LookupList2, PairPos 1/2, MarkBasePos and LigatureSubst splits, sanitize overflows) and
      `SubsetRepackerApiTests` test/api/test-subset-repacker.c (2/2)
- [x] `SubsetMathTests` (test-subset-math.c, 1/1), `SubsetGvarTests` (test-subset-gvar.c, 9/9)
- [x] `SubsetTests` ports test-subset.c (all non-experimental tests, 64 cases; the HB_EXPERIMENTAL_API ones are in
      `SubsetExperimentalTests`, see below). Fixes found on the way: ClassDef formats 3/4 subsetting (beyond-64k GDEF), a listed table without
      data fails the subset as in `_hb_subset_table`, FeatureVariations ConditionValue deltas in double (and none at
      all-zero coordinates) both in the plan and in shaping (`ItemVariationStore.GetDelta<T>`), and faces from
      `Face.CreateForTables` probe the subsetter's beyond-64k tables (MAXP, GLYF, ...)
- [x] Beyond-64k tables: HHEA/VHEA with their 32-bit numberOfLongMetrics (HMTX/VMTX subset), GLYF/LOCA/MAXP and
      cmap 15 (on the merged beyond-64k reading); the 4 beyond-64k API tests pass. `Face.ReferenceBlob` now sorts
      the table directory by tag and sets head.checkSumAdjustment (as `serialize_single`), and the subsetter
      assembles its output through `Face.CreateBuilder` (its private face builder is gone)
- [x] Non-lazy GPOS sanitize before subsetting (`LayoutSanitize.SanitizeGsubGpos(..., lazySomeGpos: false)`: value
      Device tables, CursivePos and AnchorMatrix anchors); a GSUB/GPOS source table that fails fails the subset
- [x] Readers unified with the main library: `LayoutClosure.SubtableIntersects` dispatches through Extension
      subtables itself (as `ExtensionFormat1::dispatch`; the subsetter's wrapper is gone), DeltaSetIndexMap map/count
      (`DeltaSetIndexMap.Map` / `GetMapCount`), ItemVariationStore double deltas (`GetDelta<T>`), the subsetter's
      face builder (`Face.CreateBuilder`; the test shim already used it). STAT/fvar/CPAL `collect_name_ids` are
      subset-only (no main-library counterpart)
- [x] Readers unified with the library (hb-rest), each with the subset suites byte-identical and outlines/shaping unchanged
      (NativeTests outlines, colour and sanitize fuzz equal to 15.2): the plan's cmap queries are the face's
      `CmapAccelerator` (which gains `closure_glyphs`, `closure_symbol_unicodes`, `collect_variation_non_default_unicodes`
      and a per-subtable `CollectSubtableUnicodes` for `cmap::subset`; the subsetter's cmap reader is gone); every table
      handler's private sanitizer is replaced by `_hb_subset_table`'s gate over the library's (GDEF, cmap, post, name, maxp,
      sbix, gvar); the CFF accelerators use the library's Charset/Encoding/FDSelect sanitizers (CFF1 FDSelect formats 0/3
      only, as `CFF1FDSelect`) and real-number parser; gvar/cvar reading and the instancer share `OT/TupleVariation.cs`
      (`decompile_points`, `TupleValues::decompile`, `calculate_scalar`); `VarStoreReader` lives next to
      `ItemVariationStore`; the glyf instancer reads simple glyphs with the library's `Glyf.ReadSimple`. Kept separate, on
      purpose: the subset CFF accelerators (HarfBuzz has its own `cff1/cff2::accelerator_subset_t`, whose opsets keep each
      DICT's op strings for re-serialization), the instancer's `Glyph::get_points` walk (it also fills head/maxp info,
      composite contour counts and points-with-deltas, which the drawing walk does not pay for), the subset glyf/loca
      reader (it reads through `ReferenceTable`, so faces from `Face.CreateForTables` subset; the face accelerator reads
      the file blob), and `TupleVariationReader.Iterator`/`TupleInstancer` (`tuple_variations_t`, subset-only)
- [x] Fidelity (hb-rest): `_hb_subset_table` fails the subset when the source table fails sanitize. `OT/TableSanitize.cs`
      is a per-tag `hb_sanitize_context_t ().reference_table<T>` over the library's sanitizers (plus head, hdmx, post,
      VORG, cvar), cached by `Face.ReferenceSanitizedTable`; `Subsetter.RunSubset` runs it first, CFF/CFF2 fail on an
      invalid accelerator, and the plan reads the sanitized STAT/fvar/CPAL/COLR/GDEF/MVAR as 15.2's plan does (the table
      handlers' own sanitizers are gone). `SubsetDifferentialTests` (NativeTests, needs `HB_ORACLE_LIB` = a 15.2 build of
      `harfbuzz-subset.cc`) corrupts every subset table of the 395 subset/api test fonts and compares
      `hb_subset_or_fail` (null or not, bytes) in two modes: seeds 1-4 at 6 mutations per table (~62 000 subsets each,
      ~18 000 failing natively) all equal. Fixed on the way, all 15.2 behavior: unknown STAT axis values, COLR paints and
      ClipBoxes subset to null offsets (`default_return_value`), NN offsets (STAT axis values and design axes, COLR base
      glyph records), glyf glyphs shorter than the header are EMPTY and broken loca entries are `Glyph ()` with gid -1,
      the cubic flag is cleared outside GLYF, CPAL colors past numColorRecords are Null, unsorted Coverage/ClassDef
      ranges sort by first/last/value, a CFF2 blend over no regions leaves a plain number, CFF subroutine tokens
      coalesce when hints are not analyzed (keeping an explicit CFF2 endchar), and a failing condition freezes the
      variation-index set (hb_set_t's error state). `SubsetSanitizeTests` pins 12 such cases with 15.2's results
- [x] Subset fidelity under the heavy fuzz (hb-last): the last mismatch (`SourceSansVariable-Roman-nohvar-41,C1.ttf`,
      seed 10: a corrupt loca makes glyph 1 a composite of glyph 2 and glyph 2 one of glyph 1) was the glyf instancer's
      cycle check, which refused a glyph as soon as an ancestor had it. `Glyph::get_points` uses `hb_decycler_t`
      (Floyd's tortoise and hare), which only stops once the tortoise meets a repeated glyph, so the cycle is walked a
      few times: that sets the bounding box and maxComponentDepth (4). The instancer now runs the same decycler
      (`SubsetSanitizeTests` `glyf-composite-cycle`). Heavy fuzz after the fix (10 mutations per table, ~101 000
      subsets per seed over the 396 subset/api fonts, context-format6.ttf included): seeds 1-12, 0 mismatches. Fixed
      earlier from that fuzz: cmap 4 delta-to-zero mappings, caret devices, MATH extendedShapeCoverage, CFF INDEX
      sizes and items, ligature coverage
- [x] Beyond-64k layout subsetting (hb-last), as 15.2 (`HB_NO_BEYOND_64K` is off by default): every MediumTypes
      GSUB/GPOS subtable format is subset with its field sizes (`Ty` in `Layout/LayoutSubset.cs`: Types::size and
      Types::LOffset): SingleSubst 3/4, Multiple/Alternate/Ligature/ReverseChainSingle 2, Context 4-6 and
      ChainContext 4-5 (RuleSet<Types> with 16-bit rule offsets, ClassRuleSet<Types> with 16-bit classes, and the
      chain equivalents), SinglePos 3/4, PairPos 3/4, Cursive/MarkBase/MarkLig/MarkMark 2 (MarkBase's AnchorMatrix rows
      are Types::HBUINT, MarkMark's and LigatureAttach's 16-bit); Coverage 3/4 write their 24-bit counts and indices;
      SingleSubst/SinglePos pick formats 3/4 for 24-bit glyph ids. GSUB/GPOS 1.2 keep the version and write the lists
      behind scriptList2/featureList2 (a 16-bit LookupList stays behind lookupList, LookupList2 stays 32-bit);
      GDEF 1.4 grows the header to `get_size ()` and writes 1.4 with the 32-bit offsets (ligCaretList2 is
      LigCaretList<MediumTypes>) when the source sets one, else the version GDEF::subset picks; the GPOS/GDEF
      variation-index walks and `get_mark_glyph_sets` read the same. The repacker already handled these formats
      (graph sanitize of Coverage/ClassDef 3/4, the 24-bit PairPos/MarkBasePos/LigatureSubst formats left unsplit,
      LookupList2 extension promotion); `ClassDefGraphTests` ports src/graph/test-classdef-graph.cc (6/6, the
      beyond-64k size estimates and ClassDef format 3 values included). Validation: `context-format6.ttf` is back in
      the subset fuzz; `SubsetBeyond64kTests` subsets the 488 fonts of the beyond-64k shaping fixture (upper/ and
      shift/, the latter with every glyph id past 65535) and context-format6.ttf in three modes (mode 1 retains gids,
      so 24-bit ids are written) against 15.2's output hashes (`Fonts/Beyond64k/subset-expected.txt`, 1467 subsets,
      written by NativeTests' `PinBeyond64kSubsets`); `HB_SUBSET_DIFF_DIRS` points the corruption fuzz at other
      fonts: the fixture fonts (seeds 1-2 at 6 mutations, 67 000 subsets each) and fontTools conversions of the
      subset/api layout fonts (195 upper, 87 shift; seeds 1-3 at 6 mutations) give 0 mismatches. Upstream has no
      beyond-64k subset tests or expected fonts other than test-subset-cbdt's glyph map (ported)
- [x] `hb_subset_depend_from_face_or_fail` (hb-rest; HB_EXPERIMENTAL_API in 15.2): `Subset/Depend/SubsetDepend`
      (`FromFaceOrFail`, `LookupGlyph`/`GetEntries`, `LookupSet`), marked `[Experimental("HBEXP001")]`. The builder
      (`DependBuilder`, hb-depend-data.hh: edges deduplicated without their flags, ligature/context sets interned by
      content with discarded sets reused, the lookup → feature map incl. feature substitutes and lookup variation
      records, `HB_BUDGET_DEPEND` and the edge limit), the GSUB walk (`OT/Layout/GsubDepend.cs`, hb_depend_context_t:
      active-glyph frames and their interned indices, recursion paths and memoized recursions, the glyph-set,
      context-set and cached-context-set caches, every (Chain)Context format incl. MediumTypes, Reverse chain), MATH,
      COLR v0/v1 (ops budget), glyf/GLYF composites, CFF seac and VARC. `SubsetDependTests` ports test-ot-depend.c
      (16/16); `DependDifferentialTests` (NativeTests, `HB_ORACLE_LIB` = 15.2 built with `HB_EXPERIMENTAL_API`)
      compares every glyph's edges in order and every set by index on the 396 subset/api fonts and corrupt variants
      of the tables the graph reads: seeds 1-11 (~16 000 graphs, ~28M edges each) equal, and the 540 test/fuzzing fonts
      (`HB_DEPEND_DIFF_DIR`) with their corrupt variants, seeds 1-3, equal. Found on the way, both shared with the
      subsetter's seac closure: the subset CFF INDEX reader rejected a last offset of 0, which `CFFIndex::sanitize`
      accepts (an empty range), and `get_seac_components` lacked 15.2's `_cff1_charstring_may_end_in_seac` /
      `subrs_may_end_in_seac` precheck (a charstring that cannot end in an endchar with seac operands is not
      interpreted)
- [x] The other HB_EXPERIMENTAL_API subset entry points (hb-rest): `SubsetExperimental.InputToStringOrFail`
      (`hb_subset_input_to_string_or_fail`, C `%g` for axis values) and `Cff{,2}GetCharstringData` /
      `Cff{,2}GetCharstringsIndex`; `SubsetExperimentalTests` ports test-subset.c's 8 experimental tests

### Gaps closed on hb-gaps (supersedes the matching items above)

- [x] Every differential suite runs against native **15.2** too: with `HB_ORACLE_LIB` set to a shared build of
      `.references/harfbuzz`, HarfBuzzSharp itself and the tests' raw imports bind to it (`OracleNative.RegisterResolver`)
      and every baseline is 0 (`Baselines.For`). Seeds 1–10: cmap, metrics, outlines, color (now also with synthetic
      slant/bold: extents and paint traces, 15.2 only), variations, shaping (incl. the 382 system fonts), vertical
      kerning and sanitize all match 15.2 with 0 mismatches. Fixed on the way:
  - rule-set digests of (Chain)ContextFormat2 are tested right after the first glyph, before the second, as
    HarfBuzz does (a skippable second glyph no longer takes the slow path, so other unsafe-to-concat ranges), and
    the ligature/pair/rule-set digests exist only for the first 8 subtables of a lookup (HarfBuzz's external
    caches); they are output, not only caches, so `ClassCachesDisabled` keeps them (Noto Sans Javanese fuzz case)
  - paint/VARC extents use `hb_min`/`hb_max` (`a <= b ? a : b`) in union, intersect and add_point: NaN bounds from
    overflowing transforms now give HarfBuzz's box (`colr-transform-no-inverse` glyph 7 without its clip box)
  - VARC is sanitized (`VARC::sanitize`: coverage, MultiItemVariationStore with SparseVarRegionList and
    MultiVarData, ConditionList, the axis-indices TupleList and glyph-record CFF2Indexes); a truncated VARC table
    is dropped as in 15.2
  - a sub-font (the unsynthetic font COLR paints through) paints through its parent, with the parent's slant
    (`hb_font_paint_glyph_or_fail_default`): a color_glyph callback that paints the nested glyph gets HarfBuzz's
    second slant
- [x] DMAP (`cmap_accelerator_t`): a DMAP table, sanitized as a cmap, overrides the cmap for nominal glyphs and
      is searched first for variation glyphs (a not-found variant falls back to the cmap's, a default one to the
      combined nominal lookup); `SanitizerTests.DmapOverridesTheCmap` ports upstream `test_subset_DMAP`'s font
      checks plus a truncated DMAP, both checked against 15.2. (The face-level collect_unicodes/mapping DMAP union
      came later with the public API work: `Face.CollectUnicodes`/`CollectNominalGlyphMapping`.)
- [x] Outlines bit-identical to 15.2's floats (GPU oracle's `drawbold` varc-6868 difference gone): gvar tuples that
      apply to all points add straight onto the points when no tuple has private point numbers
      (`decompile_deltas_add_to_points`), VARC leaves are drawn scaled and then through a transforming pen
      (`x0 + xx * x + xy * y`), and `translate` adds `xx * x + xy * y` to `x0` in one step. Swept with
      `scripts/drawbits.cc` vs `HbShape --debug-drawbits`: every VARC test font glyph, and the first 25 glyphs of every
      gvar/CFF2 font in api/ and text-rendering-tests at two locations, bit for bit (`OutlinesAreBitIdenticalToHarfBuzz`)
- [x] Sanitizers for HVAR, VVAR and MVAR (`HVARVVAR::sanitize`, `MVAR::sanitize`); post already behaved as its
      sanitizer, and its glyph-from-name now sorts with a port of `hb_qsort_inline` (`HbSort`) and binary-searches as
      HarfBuzz does, so a repeated name finds HarfBuzz's glyph; `TryGetGlyphName` ends a name at a NUL byte (strncpy).
      The sanitize fuzz now also corrupts VARC, HVAR, VVAR, MVAR, avar, gvar, post, OS/2 and vhea, and its digest adds
      glyph names and every glyph at a variation location (advances, extents, v-origins, outlines, font extents).
      Against 15.2: seeds 1–7 all match (16 326 variants of 239 faces per seed). Against 15.0 the baseline is now 104
      (the Validation table's 33 predates the larger digest). Fixed on the way, all exact 15.2 behavior:
  - with variation coordinates, glyf extents come from the points only (no header fallback when gvar fails)
  - `calculate_scalar` zeroes a tuple on a zero coordinate before it looks at an intermediate region; a shared tuple
    is missing only when `(index + 1) * axisCount` exceeds the shared tuples (never with zero axes)
  - a null GlyphVariationData data offset is HarfBuzz's Null object: shared point numbers fail there and tuple data is
    out of range (15.2 compares a Null-pool pointer with the blob's end, so its result depends on where the allocator
    put the font; the fuzz skips those glyphs' variation lines, `NullGvarDataOffset`)
  - HVAR/VVAR and glyf-phantom variable advances clamp to unsigned and wrap through hb_position_t as in C++
- Supersedes the Performance section's note that rule-set digests are tested after the second glyph: they are now
  tested where HarfBuzz tests them (output, not only speed), and exist for the first 8 subtables only.
- [x] Not done on hb-gaps at the time, both done since:
  - (Done since on hb-speed, see Performance.) Shaping speed (the 1.2–1.55× gap) and the AAT per-subtable class caches: both are speed-only, and this container
    (4 cores shared with four other agents, load ~3) gave ±10–30% run-to-run spread on alternating before/after runs
    (`perf` is not usable on this kernel for instruction counts), so 1–5% changes could not be shown. A
    ChainContextFormat3 lookahead/backtrack coverage cache (exact, mapping-cache blocks 1–2) was tried on
    code-ligatures and reverted unmeasured. The digest changes above were checked for regressions in the same noise.
  - (Done since on hb-rest, see Gaps.) Hinting `autohint_shaping` (skrifa's BestEffort shaper: GSUB-based style coverage and feature-shaped blue
    strings, `outline/autohint/shape.rs`, ~700 lines plus read-fonts' script/lang-sys selection): possible as an
    opt-in, but GPUI's swash pins skrifa without it, so it has no consumer, and it needs a second oracle build
    with the feature; left for a session that needs it.

## GPU text (hb-gpu)

`src/HarfBuzz/Gpu/`, namespace `HarfBuzz.Gpu`: HarfBuzz's GPU text library (hb-gpu.h, since 14.0),
which encodes glyphs into blobs of RGBA16I texels that its fragment shaders render directly, without a
glyph atlas bitmap: `GpuDraw` (Slug coverage of an outline), `GpuPaint` (COLRv0/v1 and monochrome glyphs
as an op stream with clip outlines and gradient blobs, premultiplied RGBA), `GpuShaders` (the GLSL, WGSL,
MSL and HLSL sources, as the C API returns them), `GpuBlob` (recyclable encode output), `GpuBudget`.

| C++ | C# |
|---|---|
| hb-gpu.h, hb-gpu.cc (`hb_gpu_shader_source`) | `Gpu/GpuShaders.cs` |
| hb-gpu-draw.cc, hb-gpu-draw.hh | `Gpu/GpuDraw.cs` |
| hb-gpu-cu2qu.hh (and glibc's `hypot`, which its tolerance tests depend on) | `Gpu/Cu2Qu.cs` |
| hb-gpu-paint.cc, hb-gpu-paint.hh (with `hb_paint_reduce_linear_anchors`, `hb_paint_normalize_color_line`) | `Gpu/GpuPaint.cs` |
| hb-gpu-{,vertex-,draw-fragment-,paint-fragment-}*.{glsl,wgsl,msl,hlsl} | `Gpu/GpuShaderSources.Generated.cs` (`scripts/gen-gpu-shaders.py`) |
| `hb_blob_t::recycle_*` (hb-blob.hh) | `Gpu/GpuBlob.cs` |
| `hb_qsort_inline` (hb-algs.hh; not stable, so band order needs it) | `Gpu/HbSort.cs` |

- [x] Encoders ported line by line; COLR walks spend the paint session's budget (`Colr.PaintGlyph` uses
      `GpuPaint`'s live budget, as for `hb_paint_extents`); steady-state encoding with recycled blobs
      allocates nothing (`GpuAllocationTests`)
- [x] `test/api/test-gpu.cc`: all 36 tests ported (`GpuDrawTests`, `GpuPaintTests`); reference counting,
      user data and the `hb_draw_funcs_t` singleton have no C# counterpart (the encoders implement
      `IGlyphOutlineSink` / `IPaintFuncs`), and `test_recycle_blob_immutable` (hb_blob_t sub-blobs) became
      `BlobNotRecycledKeepsItsData`. The `hb_draw_*` state functions and `hb_draw_line`/`rectangle`/`circle`
      the tests use are a test helper (`tests/HarfBuzz.Tests/Gpu/HbDrawState.cs`), not public API
- [x] Byte-for-byte against native hb-gpu 15.2 (`scripts/gpu-oracle.cc`, built from `.references`):
      `GpuOracleTests` encode the first 400 glyphs of 698 fonts (api, fuzzing color fonts, in-house,
      text-rendering-tests) in 5 modes (draw at upem, at scale 128, synthetic bold; paint; paint with palette 1
      and a custom color): 2 827/2 828 font modes equal. The one left, `drawbold` of `varc-6868.ttf`, is an
      outline difference, not the encoder's: `Font.DrawGlyph` gives VARC glyph 1 a few float ulps off 15.2
      and emboldening moves a point across a quarter-unit rounding boundary. `GpuScenarioTests` (310 direct
      sequences: shapes, random cubic/quadratic contours, transformed clips, all gradients, groups, path and
      rectangle clips) all equal
- [x] The blobs render: `GpuShaderEvaluationTests` transcribe `_hb_gpu_slug_single` and the LAYER_SOLID path
      of `hb_gpu_paint` to C# and compare with supersampled winding coverage (mean error < 0.03);
      `GpuShaderCompileTests` compile the assembled GLSL (draw, paint; vertex, fragment) with glslangValidator
      when installed
- Recorded, not ported: `hb_gpu_draw_get_funcs`/`hb_gpu_paint_get_funcs` as objects (the encoders are the sinks
  themselves), user data (attach state to your own objects), the hb-gpu demo (`util/hb-gpu-demo`: GLFW/OpenGL, a native
  integration). WGSL/MSL/HLSL sources are embedded verbatim but only GLSL is compiled in tests (no naga/tint/dxc here)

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
| hb-aat-layout public queries (hb-aat.h) | `AatLayoutInfo.cs` |
| hb-paint, hb-ot-color, OT/Color/{COLR,CPAL,CBDT,sbix} | `Paint.cs`, `OtColor.cs`, `OT/Color/*.cs` |
| hb-paint-extents, hb-paint-bounded, hb-geometry | `PaintExtents.cs` |
| hb-ot-cff2-table, hb-cff2-interp-cs, hb-cff-interp-{common,cs-common} | `OT/Cff2.cs` |
| OT/Var/VARC, MultiItemVariationStore, TupleValues | `OT/Varc.cs` |
| Condition* (hb-ot-layout-common) | `OT/Layout/Conditions.cs` |
| hb-raster-paint, hb-paint-extents (simplified) | `Raster/ColorGlyphRasterizer.cs` |
| hb-ot-layout, hb-ot-layout-common | `OT/Layout/OtLayout.cs`, `OT/Layout/LayoutCommon.cs` |
| hb-ot-layout-gsubgpos (apply context, skippy iter, context lookups) | `OT/Layout/ApplyContext.cs`, `OT/Layout/WouldApply.cs` |
| hb-ot-layout-gsub-table, hb-ot-layout-gpos-table | `OT/Layout/Gsub.cs`, `OT/Layout/Gpos.cs` |
| hb-ot-kern-table, hb-kern | `OT/Layout/Kern.cs`, `OT/Aat/Kerx.cs` |
| hb-aat-layout-common (lookups, state tables, driver), hb-aat-layout (feature mapping, entry points) | `OT/Aat/AatCommon.cs`, `OT/Aat/AatLayout.cs` |
| hb-aat-layout-morx-table | `OT/Aat/Morx.cs` (accelerator glyph sets: `OT/Aat/AatAccel.cs`) |
| hb-aat-layout-kerx-table, ankr, trak, feat, ltag | `OT/Aat/Kerx.cs`, `OT/Aat/AatLayout.cs` |
| hb-aat-map | `OT/Aat/AatMap.cs` |
| hb-ot-map | `OT/Shape/Map.cs` |
| hb-ot-shape | `OT/Shape/OtShape.cs` |
| hb-ot-shape-normalize | `OT/Shape/Normalize.cs` |
| hb-ot-shape-fallback | `OT/Shape/Fallback.cs` |
| hb-ot-shaper-* | `OT/Shape/*Shaper*.cs`, `OT/Shape/*Machine*.cs`, `OT/Shape/*.Generated.cs` |
| hb-ot-cff1-table, hb-cff1-interp-cs | `OT/Cff1.cs` |
| hb-sanitize | `OT/Sanitizer.cs`, `OT/Layout/LayoutSanitize.cs`, `OT/Color/ColorSanitize.cs` (COLR, CPAL, sbix) |
| hb-open-file (OpenTypeFontFile, TTC, dfont sanitize) | `OT/OpenFile.cs`, `Face.cs` |
| hb-outline | `SyntheticOutline.cs` |
| OT/Color/svg | `OT/Color/Svg.cs` |
| glyf outlines (GPUI front end), name, head/hhea/maxp/OS2 | `Tables/*.cs` |
| hb-draw, hb-raster-draw | `Outline.cs`, `Raster/*.cs` |
| util/hb-shape | `tools/HbShape`, `tests/HarfBuzz.Tests/ShapeSuite/HbShape.cs` |
| hb-subset*, hb-repacker, graph/*, hb-ot-*-table subset() methods | `Subset/` (see "Subsetting (hb-subset)") |
| util/hb-subset | `tools/HbSubset`, `tests/HarfBuzz.Tests/SubsetSuite/` |
| hb-number, hb-number-parser (hb_parse_int/double), hb-common string parsing | `NumberParser.cs`, `Common.cs` (`Parser`) |
| hb-raster*, hb-vector*, hb-gpu* | `Raster/HbRaster/`, `Vector/`, `Gpu/` (see their sections) |
| (not HarfBuzz) pixel-space convenience shaper and font matching for GPUI | `Shaping/TextShaper.cs`, `FontFace.cs`, `Collection/` |

The other util/ programs are not ported as programs: hb-view (cairo), hb-fc (fontconfig), hb-ft-raster(-all)
(FreeType) and the hb-gpu demo are native integrations; hb-info, hb-raster, hb-vector, hb-gpu, hb-subset-depend and
the *-all drivers are GOption (glib) front ends over library calls that are ported and tested directly
(`OtLayoutInfo`/`OtName`/... for hb-info, `HbRaster`, `HbVector`, `Gpu`, `SubsetDepend`).

## hb-raster and hb-vector (`Raster/HbRaster/`, `Vector/`)

Ports of HarfBuzz 15.2's output libraries, with the public API of hb-raster.h and hb-vector.h.
They are separate from `GlyphRasterizer`/`ColorGlyphRasterizer`, which match swash for GPUI and are
unchanged (their golden tests pass). Neither library renders SVG-in-OpenType glyphs in 15.2 (raster
paints BGRA/PNG images, vector SVG embeds PNG images), so neither does the port.

| C++ | C# |
|---|---|
| hb-raster-image.cc, hb-raster.hh (PNG via libpng) | `Raster/HbRaster/RasterImage.cs`, `PngCodec.cs` (managed PNG codec emulating libpng's checks) |
| hb-raster-draw.cc (24.8 edges, area/cover sweep, flattening, budgets) | `Raster/HbRaster/RasterDraw.cs` |
| hb-raster-paint.cc (surfaces, clips, gradients, images, composite modes) | `Raster/HbRaster/RasterPaint.cs` |
| hb-vector-buf.hh | `Vector/VectorBuffer.cs` |
| hb-vector-path.cc/hh, hb-vector-internal.hh | `Vector/VectorPath.cs`, `VectorDraw.cs` (`VectorInternal`) |
| hb-vector-draw.cc | `Vector/VectorDraw.cs` |
| hb-vector-paint.cc/hh | `Vector/VectorPaint.cs` |
| hb-vector-paint-svg.cc | `Vector/VectorPaint.Svg.cs` |
| hb-vector-paint-pdf.cc, hb-vector-paint-pdf-image.hh, hb-zlib (System.IO.Compression) | `Vector/VectorPaint.Pdf.cs` |
| hb-draw.cc state machine, hb_draw_line/rectangle/circle | `DrawState.cs` (`DrawStateMachine`, `DrawSession`, `DrawShapes`) |
| hb-paint.cc color-line helpers shared by raster and vector | `PaintHelpers.cs`, `HbFloat.cs` (hb's `roundf` is `floor (x + .5)`) |

Shared changes: CFF1/CFF2/VARC interpreters add their budget spend to the caller's budget instead of
overwriting it (a sink that charges while drawing, as the raster flattener does, kept its charges
lost); COLR uses a class paint funcs' own live budget (`IPaintBudget`) and `fill_glyph` (`IPaintFillGlyph`).

Validation (all pass, `HbRaster`/`HbVector` test namespaces):
- `RasterReferenceTests`: draw and paint of every glyph (≤400) of 37 fonts (`scripts/raster-oracle/fonts.txt`),
  upright and sheared, against native 15.2 built from `.references` (`scripts/raster-oracle/rasterdump.c`):
  extents, pixel hash and budget left are bit-exact.
- `RasterApiTests` (test/api/test-raster.cc, 33 cases) and `RasterPaintInternalTests` (src/test-raster-paint.cc).
- `VectorGoldenTests`: test/vector basic.tests and varc.tests (29 SVG/PDF documents) byte for byte, through a
  port of util/vector-output.hh.
- `VectorReferenceTests`: SVG and PDF draw and paint of every glyph (≤160) of the same 37 fonts against
  native 15.2 (`scripts/vector-oracle/vectordump.c`): 9 232 documents, length, hash and budget.
- Ports of every test/vector/test-vector-*.c program (`Vector*Tests`). src/test-vector.cc tests
  `hb_vector_t`, the container, not hb-vector: nothing to port.

Tolerances: PDF image streams that hb deflates (`compress2 (Z_BEST_SPEED)`, images of 256 bytes or
more) are deflated with `ZLibStream` (zlib-ng), whose bytes differ: such documents (28 of the 9 232)
are compared by their inflated streams, with `/Length` and the xref table left out. `RasterImage.SerializeToPngOrFail`
writes the same pixels as libpng but not the same PNG bytes. `render` returns a new `byte[]`, so there is
no `recycle_blob`.

## Beyond-64k and paint funcs (hb-be)

HarfBuzz 15.2 builds with beyond-64k support unless HB_MINI (`HB_NO_BEYOND_64K` is only set by hb-config.hh
under HB_MINI), so the port always has it, matching the default build.

Ported, by C++ file:
- hb-ot-maxp-table.hh / hb-ot-dual.hh: MAXP (24-bit glyph count) wins over maxp when it sanitizes
  (`Face.LoadGlyphCount`); the dual accelerators prefer HHEA/HMTX, VHEA/VMTX, GVAR, GLYF+LOCA when present
  (`OtFace.MetricsAccelerator`, `OtFace.Gvar`, `OT/Glyf.cs`).
- OT/glyf (glyf.hh, SimpleGlyph.hh, CompositeGlyph.hh, path-builder.hh): GLYF cubic contours (FLAG_CUBIC only
  in GLYF), path builder cubic pairing, 24-bit composite glyph ids; GVAR's 24-bit glyph count and data offsets.
- hb-open-file.hh: extended TTC headers (already present); hb-ot-vorg-table.hh: VORG version 2 (24-bit ids).
- hb-ot-layout-common.hh / Coverage*.hh / ClassDef*.hh: Coverage formats 3/4, ClassDef formats 3/4; GSUBGPOS
  1.2 scriptList2/featureList2/lookupList2 (`LookupOffsetSize`); GDEF 1.4 offset2s (glyph classes, attach list,
  LigCaretList2, mark attach classes, mark glyph sets).
- OT/Layout/GSUB/*, OT/Layout/GPOS/*, hb-ot-layout-gsubgpos.hh: every MediumTypes subtable format applied, not
  only accepted: Single/Multiple/Alternate/Ligature/ReverseChain substitution, Single/Pair/Cursive/MarkBase/
  MarkLig/MarkMark positioning, ContextFormat4–6 and ChainContextFormat4–5 with their mixed offset/value sizes
  (RuleSet<Types> = 16-bit rule offsets with Types glyphs, ClassRuleSet = Types offsets with 16-bit classes).
  Hot paths are generic over `ILayoutTypes` (`OT/Layout/LayoutTypes.cs`: `SmallTypes`, `MediumTypes`); cold
  code (closure, collect, would-apply, sanitize) takes the sizes at run time. Digests/caches, sanitize
  (`LayoutSanitize.cs`), closure/collect/intersects (`Closure.cs`), would-substitute, glyph alternates, carets.
- hb-ot-layout-base-table.hh: BaseCoord format 4 (already read); hb-ot-layout-jstf-table.hh: JSTF 1.1
  scriptList2 (`BaseJstf.cs`, 24-bit extender glyphs; sanitize of the list after scriptList).
- Found by the new layout-sanitize fuzz and fixed (all formats, not only beyond-64k): GPOS apply-time lazy
  sanitize of anchors, devices and cursive anchors (`ApplyContext.LazySanitize`, upstream's lazy_some_gpos);
  null Rule/ChainRule offsets read as HarfBuzz's Null objects; a null Extension offset; Coverage collect on
  unknown formats; GDEF `mark_glyph_set_bitmaps` (bit vector over [min, max] when narrower than 512 glyphs,
  built by collect_coverage, so broken unsorted coverage answers as upstream's does).
- hb-paint.h / hb-paint.cc / COLR.hh: `IPaintFuncs.FillGlyph`, `PushGroupFor`, `PushClipPathStart`,
  `PushClipPathEnd` are default interface methods with HarfBuzz's nil behaviour (decompose into clip/color/
  unclip; push_group; null; nothing). COLR calls `FillGlyph` for COLRv0 layers and solid PaintGlyph, and
  `PushGroupFor(SrcOver)` / `PushGroupFor(mode)` around PaintComposite's backdrop and source, as 15.2 does.
  On a struct that does not implement them the default runs on the caller's copy, not a boxed one
  (`PaintFuncsExtensions.FillGlyph/PushGroupFor` detect the default once per struct type), so struct state
  and existing implementers (ColorGlyphRasterizer, GpuPaint, PaintExtents) see exactly the old calls. The
  internal `IPaintFillGlyph` is gone: RasterPaint/VectorPaint's FillGlyph and the PushClipPath methods of
  RasterPaint/VectorPaint/GpuPaint now implement the interface methods.

Tests: `Upstream/BeyondGlyphCountTests.cs` (test-be-num-glyphs.c, test-be-glyph-advance.c: 6/6),
`Upstream/OtLayoutTests.cs` (the two beyond-64k test-ot-layout cases), `Upstream/JstfTests.cs` (src/test-jstf.cc),
`Upstream/PaintTests.cs` (test-paint.c: the 29 results-paint traces, OpenType flavor, plus the
push_clip_path and fill_glyph API cases), `PaintFuncsTests.cs` (defaults vs overrides, struct state),
`ShapeSuite/Beyond64kShapingTests.cs`: the shaping suite has no beyond-64k fonts, so
`scripts/beyond64k/` converts test/shape/data fonts with fontTools' `beyond64k.upper_tables` ("upper": tables
renamed to the uppercase beyond-64k ones; "shift": layout tables rewritten to the MediumTypes formats) and
pins the native 15.2 hb-shape output; the 488 fonts and 1663 cases are in `Fonts/Beyond64k/beyond64k.tar.br`.
C# vs upstream expectations on the converted suites: in-house 5716/5716, text-rendering 437/437, aots
274/276 (two cmap4 cases that native misses identically, a fontTools artifact); vs native pins, shift
in-house 5468/5468 and text-rendering 372/372.

Native (15.2 oracle built from .references with hb-features.h from the .in minus #mesondefine lines, see
`scripts/beyond64k/build.sh`; `HB_NATIVE_EXTRA_FONTS=<dirs>` adds the converted fonts as group "extra"):
layout API differential baseline 15.2 is now 0 (context format 6 fixed); cmap, color, face API, metrics,
outlines, shaping, variations, vertical kerning and sanitize seeds 1–6 all 0 mismatches with the extra fonts;
SanitizerDifferentialTests also corrupts MAXP/HHEA/HMTX/GLYF/LOCA/GVAR/VHEA/VMTX/VORG. New
`LayoutSanitizeDifferentialTests` corrupts GSUB/GPOS/GDEF (cuts and 8/16/24/32-bit writes;
`HB_LAYOUT_MUTATIONS`, `HB_LAYOUT_DUMP`) and compares layout digests and shaping: seeds 1–13 at 8 mutations, 0
mismatches. `ColorFontsFullPaintFuncs` compares paint traces with fill_glyph and push_group_for set on both
sides: 0 mismatches on 1322 fonts.

Left: nothing in this area. (The FreeType flavor of test-paint and its helper tests — budgets, sweep tiles,
color-line normalization — are not ported here.)

## Public API (hb-api)

The public, non-subset `hb_*` API of HarfBuzz 15.2 (every function declared in `src/*.h` except
hb-subset*, hb-raster*, hb-vector*, hb-gpu* and the native integrations: ft, glib, icu, coretext,
directwrite, gdi, uniscribe, graphite2, cairo, wasm, fontations, harfrust, gobject).

Ported, by C++ file:
- hb-ot-layout.cc / hb-ot-layout-base-table.hh / hb-ot-layout-gsubgpos.hh: `OtLayoutInfo` (glyph classes,
  attach points, ligature carets, script/language/feature enumeration and selection, required feature,
  feature lookups with variations, collect features/lookups, lookup collect glyphs, would-substitute,
  substitute closures (`OT/Layout/Closure.cs`), glyph alternates, optical bounds, size params, feature name
  ids and characters, font extents, BASE baselines with fallback, JSTF extender glyphs, tag conversion).
- hb-ot-math.cc / hb-ot-math-table.hh: `OtMath` (+ `OT/Layout/MathTable.cs`, sanitized).
- hb-ot-name.cc / hb-ot-name-table.hh / hb-ot-name-language-static.hh: `OtName`, `OtNameId`
  (`OT/NameAccelerator.cs`, `OT/NameLanguage*.cs`).
- hb-ot-meta.cc: `OtMeta`. hb-style.cc (with STAT): `OtStyle`. hb-ot-var.cc: `OtVar`. hb-ot-metrics.cc:
  `OtMetricsInfo`. hb-ot-fetch.cc: `OtFetch`. hb-version: `HarfBuzzVersion`. hb-common.cc gaps (feature and
  variation to string, direction strings, `Language.Matches`, the full `Script` list).
- hb-buffer.cc / hb-buffer-serialize.cc / hb-buffer-deserialize-*.rl: `Buffer` (immutability, `Diff`,
  `Append`, `AddUtf8`/`AddLatin1`, `CreateSimilar`, serialize to text/JSON, Ragel deserializers ported table
  for table, `NotifyChanged`).
- hb-font.cc: `Font` (variations: named instances, design/normalized coords; serial, `NotifyChanged`,
  immutability of every setter and up the parent lineage; synthetic getters; batch advances/origins;
  kerning/extents/contour point for direction; glyph names with HarfBuzz's truncation; `SetFuncsUsing`,
  `CreateWithoutFuncs`), `FontFuncs` (overridable font functions with HarfBuzz's parent forwarding and
  empty-font answers).
- hb-face.cc / hb-face-builder.cc: `Face` (create-or-fail, loaders, face for tables, builder with sorting,
  table tags, collect unicodes / nominal mapping / variation selectors, DMAP union).
- hb-shape-plan.cc / hb-ot-shape.cc public part / hb-shape.cc: `HarfBuzz.Shaping.ShapePlan` (create,
  cached with HarfBuzz's key incl. the morx language selector, execute, collect lookups, feature tags,
  glyphs closure), `Shaper.ShapeJustify` (with `solve_itp`).
- hb-set.cc / hb-map.cc: `Set`, `Map`.
- Draw/paint/GPU helpers (`DrawState.cs`, `PaintHelpers.cs`, `HbFloat.cs`, `GpuDraw`, `GpuPaint`) come from
  the hb-raster/hb-vector/hb-gpu merges and are listed below as ported.

Upstream tests ported (`tests/HarfBuzz.Tests/Upstream`, 348 test cases, all passing): test-baseline,
test-base-minmax, test-buffer, test-collect-unicodes, test-common, test-version, test-extents, test-face,
test-font-scale, test-font (22 of 32: the HB_FONT_FUNCS/FreeType, Fontations, user-data and legacy
trampoline cases do not apply), test-get-table-tags (not the ct/ft cases), test-glyph-names, test-map,
test-ot-alternates, test-ot-ligature-carets, test-ot-collect-glyphs, test-ot-extents-cff, test-ot-face,
test-ot-fetch, test-ot-glyphname, test-ot-layout, test-ot-math, test-ot-meta,
test-ot-metrics, test-ot-metrics-tt-var, test-ot-name, test-ot-nullable-output, test-ot-tag,
test-paged-getters (not the deprecated hb_ot_var_get_axes), test-set, test-shape-justify,
test-shape-plan, test-shape (not the HarfRust case), test-style, test-unicode (properties, script round
trip, normalization; not the unicode-funcs object cases), test-var-coords, test-be-glyph-advance,
test-be-num-glyphs, test-jstf (src/) and test-paint (OpenType flavor; hb-be). Native differential tests against 15.2 (`tests/HarfBuzz.NativeTests`,
skipped unless `HB_ORACLE_LIB` is 15.2): layout API (`LayoutApiDifferentialTests`), face API on 904 faces
(name, MATH, meta, var, style, glyph names, classes, carets, metrics, baselines; 0 mismatches), buffer
serialize/deserialize (~3000 inputs; 0 mismatches).

Left:
- [x] Beyond-64k (HB_NO_BEYOND_64K off in 15.2): done on hb-be, see "Beyond-64k and paint funcs (hb-be)".
- [x] `IPaintFuncs` push_clip_path_start/end, push_group_for and fill_glyph: default interface methods, called by
      COLR where 15.2 calls them; done on hb-be, see "Beyond-64k and paint funcs (hb-be)".
- Recorded API differences (intentional, results unchanged): `Font.SetFuncs(null)` selects the OpenType functions
  (`hb_font_set_funcs (font, NULL)` installs empty funcs; here a base `FontFuncs` instance is the forwarding/empty set
  and a C# null is more naturally "the default"); a face from `Face.CreateForTables` asks its callback up front for the
  tables HarfBuzz reads (and the subsetter probes) and compiles them into an sfnt, then asks lazily only through
  `ReferenceTable` for other tags, where HarfBuzz asks on every table reference. The tables and every answer are the
  same; only the callback's call pattern differs.

### hb_* coverage
Totals: 445 ported, 106 n/a, 0 missing (of 551).

#### hb-aat-layout.h

| hb function | C# | status |
|---|---|---|
| `hb_aat_layout_get_feature_types` | `AatLayoutInfo.GetFeatureTypes` | ported |
| `hb_aat_layout_feature_type_get_name_id` | `AatLayoutInfo.FeatureTypeGetNameId` | ported |
| `hb_aat_layout_feature_type_get_selector_infos` | `AatLayoutInfo.FeatureTypeGetSelectorInfos` | ported |
| `hb_aat_layout_has_substitution` | `AatLayoutInfo.HasSubstitution` | ported |
| `hb_aat_layout_has_positioning` | `AatLayoutInfo.HasPositioning` | ported |
| `hb_aat_layout_has_tracking` | `AatLayoutInfo.HasTracking` | ported |

#### hb-blob.h

| hb function | C# | status |
|---|---|---|
| `hb_blob_create` | `ReadOnlyMemory<byte> / Memory<byte>` | n/a: blobs are ReadOnlyMemory<byte> (slicing, Length, Span) |
| `hb_blob_create_or_fail` | `ReadOnlyMemory<byte> / Memory<byte>` | n/a: blobs are ReadOnlyMemory<byte> (slicing, Length, Span) |
| `hb_blob_create_from_file` | `File.ReadAllBytes / Face.FromFile, Face.TryCreateFromFile` | n/a |
| `hb_blob_create_from_file_or_fail` | `File.ReadAllBytes / Face.FromFile, Face.TryCreateFromFile` | n/a |
| `hb_blob_create_sub_blob` | `ReadOnlyMemory<byte> / Memory<byte>` | n/a: blobs are ReadOnlyMemory<byte> (slicing, Length, Span) |
| `hb_blob_copy_writable_or_fail` | `ReadOnlyMemory<byte> / Memory<byte>` | n/a: blobs are ReadOnlyMemory<byte> (slicing, Length, Span) |
| `hb_blob_get_empty` | `ReadOnlyMemory<byte>.Empty` | n/a: blobs are ReadOnlyMemory<byte> |
| `hb_blob_reference` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_blob_destroy` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_blob_set_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_blob_get_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_blob_make_immutable` | `ReadOnlyMemory<byte>` | n/a: read-only by type |
| `hb_blob_is_immutable` | `ReadOnlyMemory<byte>` | n/a: read-only by type |
| `hb_blob_get_length` | `ReadOnlyMemory<byte> / Memory<byte>` | n/a: blobs are ReadOnlyMemory<byte> (slicing, Length, Span) |
| `hb_blob_get_data` | `ReadOnlyMemory<byte> / Memory<byte>` | n/a: blobs are ReadOnlyMemory<byte> (slicing, Length, Span) |
| `hb_blob_get_data_writable` | `ReadOnlyMemory<byte> / Memory<byte>` | n/a: blobs are ReadOnlyMemory<byte> (slicing, Length, Span) |

#### hb-buffer.h

| hb function | C# | status |
|---|---|---|
| `hb_glyph_info_get_glyph_flags` | `GlyphInfo.Flags` | ported |
| `hb_segment_properties_equal` | `SegmentProperties (record struct equality / GetHashCode)` | ported |
| `hb_segment_properties_hash` | `SegmentProperties (record struct equality / GetHashCode)` | ported |
| `hb_segment_properties_overlay` | `SegmentPropertiesExtensions.Overlay` | ported |
| `hb_buffer_create` | `new Buffer()` | ported |
| `hb_buffer_create_similar` | `Buffer.CreateSimilar` | ported |
| `hb_buffer_reset` | `Buffer.Reset` | ported |
| `hb_buffer_get_empty` | `Buffer.Empty` | ported |
| `hb_buffer_reference` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_buffer_destroy` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_buffer_set_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_buffer_get_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_buffer_set_content_type` | `Buffer.ContentType` | ported |
| `hb_buffer_get_content_type` | `Buffer.ContentType` | ported |
| `hb_buffer_set_unicode_funcs` |  | n/a: Unicode functions are the static UnicodeFuncs |
| `hb_buffer_get_unicode_funcs` |  | n/a: Unicode functions are the static UnicodeFuncs |
| `hb_buffer_set_direction` | `Buffer.Direction` | ported |
| `hb_buffer_get_direction` | `Buffer.Direction` | ported |
| `hb_buffer_set_script` | `Buffer.Script` | ported |
| `hb_buffer_get_script` | `Buffer.Script` | ported |
| `hb_buffer_set_language` | `Buffer.Language` | ported |
| `hb_buffer_get_language` | `Buffer.Language` | ported |
| `hb_buffer_set_segment_properties` | `Buffer.SegmentProperties` | ported |
| `hb_buffer_get_segment_properties` | `Buffer.SegmentProperties` | ported |
| `hb_buffer_guess_segment_properties` | `Buffer.GuessSegmentProperties` | ported |
| `hb_buffer_set_flags` | `Buffer.Flags` | ported |
| `hb_buffer_get_flags` | `Buffer.Flags` | ported |
| `hb_buffer_set_cluster_level` | `Buffer.ClusterLevel` | ported |
| `hb_buffer_get_cluster_level` | `Buffer.ClusterLevel` | ported |
| `hb_buffer_set_replacement_codepoint` | `Buffer.ReplacementCodepoint` | ported |
| `hb_buffer_get_replacement_codepoint` | `Buffer.ReplacementCodepoint` | ported |
| `hb_buffer_set_invisible_glyph` | `Buffer.InvisibleGlyph` | ported |
| `hb_buffer_get_invisible_glyph` | `Buffer.InvisibleGlyph` | ported |
| `hb_buffer_set_not_found_glyph` | `Buffer.NotFoundGlyph` | ported |
| `hb_buffer_get_not_found_glyph` | `Buffer.NotFoundGlyph` | ported |
| `hb_buffer_set_not_found_variation_selector_glyph` | `Buffer.NotFoundVariationSelectorGlyph` | ported |
| `hb_buffer_get_not_found_variation_selector_glyph` | `Buffer.NotFoundVariationSelectorGlyph` | ported |
| `hb_buffer_set_random_state` | `Buffer.RandomState` | ported |
| `hb_buffer_get_random_state` | `Buffer.RandomState` | ported |
| `hb_buffer_clear_contents` | `Buffer.ClearContents` | ported |
| `hb_buffer_pre_allocate` | `Buffer.PreAllocate` | ported |
| `hb_buffer_allocation_successful` | `Buffer.Ok` | ported |
| `hb_buffer_reverse` | `Buffer.Reverse()` | ported |
| `hb_buffer_reverse_range` | `Buffer.Reverse(start, end)` | ported |
| `hb_buffer_reverse_clusters` | `Buffer.ReverseClusters` | ported |
| `hb_buffer_add` | `Buffer.Add` | ported |
| `hb_buffer_add_utf8` | `Buffer.AddUtf8` | ported |
| `hb_buffer_add_utf16` | `Buffer.AddUtf16` | ported |
| `hb_buffer_add_utf32` | `Buffer.AddUtf32` | ported |
| `hb_buffer_add_latin1` | `Buffer.AddLatin1` | ported |
| `hb_buffer_add_codepoints` | `Buffer.AddCodepoints` | ported |
| `hb_buffer_append` | `Buffer.Append` | ported |
| `hb_buffer_set_length` | `Buffer.SetLength` | ported |
| `hb_buffer_get_length` | `Buffer.Length` | ported |
| `hb_buffer_get_glyph_infos` | `Buffer.GlyphInfos` | ported |
| `hb_buffer_get_glyph_positions` | `Buffer.GlyphPositions` | ported |
| `hb_buffer_has_positions` | `Buffer.HasPositions` | ported |
| `hb_buffer_normalize_glyphs` | `Buffer.NormalizeGlyphs` | ported |
| `hb_buffer_serialize_format_from_string` | `Buffer.ParseSerializeFormat` | ported |
| `hb_buffer_serialize_format_to_string` | `Buffer.SerializeFormatToString` | ported |
| `hb_buffer_serialize_list_formats` | `Buffer.SerializeFormats` | ported |
| `hb_buffer_serialize_glyphs` | `Buffer.SerializeGlyphs` | ported |
| `hb_buffer_serialize_unicode` | `Buffer.SerializeUnicode` | ported |
| `hb_buffer_serialize` | `Buffer.Serialize` | ported |
| `hb_buffer_deserialize_glyphs` | `Buffer.DeserializeGlyphs` | ported |
| `hb_buffer_deserialize_unicode` | `Buffer.DeserializeUnicode` | ported |
| `hb_buffer_deserialize_glyphs2` | `Buffer.DeserializeGlyphs (out consumed)` | ported |
| `hb_buffer_deserialize_unicode2` | `Buffer.DeserializeUnicode (out consumed)` | ported |
| `hb_buffer_diff` | `Buffer.Diff` | ported |
| `hb_buffer_set_message_func` | `Buffer.MessageFunc` | ported |
| `hb_buffer_changed` | `Buffer.NotifyChanged` | ported |

#### hb-common.h

| hb function | C# | status |
|---|---|---|
| `hb_tag_from_string` | `Tag.FromString` | ported |
| `hb_tag_to_string` | `Tag.ToString` | ported |
| `hb_direction_from_string` | `DirectionExtensions.Parse` | ported |
| `hb_direction_to_string` | `DirectionExtensions.ToHbString` | ported |
| `hb_language_from_string` | `Language.FromString` | ported |
| `hb_language_to_string` | `Language.ToString` | ported |
| `hb_language_get_default` | `Language.Default` | ported |
| `hb_language_matches` | `Language.Matches` | ported |
| `hb_script_from_iso15924_tag` | `Script.FromIso15924Tag` | ported |
| `hb_script_from_string` | `Script.Parse` | ported |
| `hb_script_to_iso15924_tag` | `Script.Tag` | ported |
| `hb_script_get_horizontal_direction` | `Script.HorizontalDirection` | ported |
| `hb_feature_from_string` | `Feature.TryParse` | ported |
| `hb_feature_to_string` | `Feature.ToString` | ported |
| `hb_variation_from_string` | `Variation.TryParse` | ported |
| `hb_variation_to_string` | `Variation.ToString` | ported |
| `hb_color_get_alpha` | `Color.Alpha` | ported |
| `hb_color_get_red` | `Color.Red` | ported |
| `hb_color_get_green` | `Color.Green` | ported |
| `hb_color_get_blue` | `Color.Blue` | ported |
| `hb_malloc` |  | n/a: managed memory |
| `hb_calloc` |  | n/a: managed memory |
| `hb_realloc` |  | n/a: managed memory |
| `hb_free` |  | n/a: managed memory |

#### hb-deprecated.h

| hb function | C# | status |
|---|---|---|
| `hb_font_funcs_set_glyph_func` | `FontFuncs.GetNominalGlyph / GetVariationGlyph` | n/a: deprecated; override the FontFuncs methods |
| `hb_unicode_funcs_set_eastasian_width_func` |  | n/a: deprecated, unused by HarfBuzz |
| `hb_unicode_eastasian_width` |  | n/a: deprecated, unused by HarfBuzz |
| `hb_unicode_funcs_set_decompose_compatibility_func` |  | n/a: deprecated, unused by HarfBuzz |
| `hb_unicode_decompose_compatibility` |  | n/a: deprecated, unused by HarfBuzz |
| `hb_font_funcs_set_glyph_v_kerning_func` |  | n/a: deprecated; vertical kerning is always 0 (Font.GetGlyphKerningForDirection) |
| `hb_font_get_glyph_v_kerning` |  | n/a: deprecated; vertical kerning is always 0 (Font.GetGlyphKerningForDirection) |
| `hb_font_funcs_set_glyph_shape_func` | `FontFuncs.DrawGlyph / Font.DrawGlyph` | n/a: deprecated aliases of draw_glyph |
| `hb_font_funcs_set_draw_glyph_func` | `FontFuncs.DrawGlyph / Font.DrawGlyph` | n/a: deprecated aliases of draw_glyph |
| `hb_font_funcs_set_paint_glyph_func` | `FontFuncs.PaintGlyph` | n/a: deprecated alias of paint_glyph_or_fail |
| `hb_font_get_glyph_shape` | `FontFuncs.DrawGlyph / Font.DrawGlyph` | n/a: deprecated aliases of draw_glyph |
| `hb_font_set_face` |  | n/a: deprecated no-op; Font.Face is read-only |

#### hb-draw.h

| hb function | C# | status |
|---|---|---|
| `hb_draw_funcs_set_move_to_func` | `IGlyphOutlineSink (implement on a struct)` | ported: callbacks are interface methods |
| `hb_draw_funcs_set_line_to_func` | `IGlyphOutlineSink (implement on a struct)` | ported: callbacks are interface methods |
| `hb_draw_funcs_set_quadratic_to_func` | `IGlyphOutlineSink (implement on a struct)` | ported: callbacks are interface methods |
| `hb_draw_funcs_set_cubic_to_func` | `IGlyphOutlineSink (implement on a struct)` | ported: callbacks are interface methods |
| `hb_draw_funcs_set_close_path_func` | `IGlyphOutlineSink (implement on a struct)` | ported: callbacks are interface methods |
| `hb_draw_funcs_set_set_budget_func` | `GpuDraw / DrawSession budgets (hb-gpu merge)` | ported |
| `hb_draw_funcs_set_get_budget_func` | `GpuDraw / DrawSession budgets (hb-gpu merge)` | ported |
| `hb_draw_funcs_set_get_budget_remaining_func` | `GpuDraw / DrawSession budgets (hb-gpu merge)` | ported |
| `hb_draw_funcs_create` | `IGlyphOutlineSink (implement on a struct)` | ported: callbacks are interface methods |
| `hb_draw_funcs_get_empty` | `IGlyphOutlineSink (implement on a struct)` | ported: callbacks are interface methods |
| `hb_draw_funcs_reference` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_draw_funcs_destroy` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_draw_funcs_set_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_draw_funcs_get_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_draw_funcs_make_immutable` |  | n/a: interface implementations have no mutable state of HarfBuzz's |
| `hb_draw_funcs_is_immutable` |  | n/a: interface implementations have no mutable state of HarfBuzz's |
| `hb_draw_set_budget` | `GpuDraw.SetBudget / Budget / BudgetRemaining (hb-gpu merge)` | ported |
| `hb_draw_get_budget` | `GpuDraw.SetBudget / Budget / BudgetRemaining (hb-gpu merge)` | ported |
| `hb_draw_get_budget_remaining` | `GpuDraw.SetBudget / Budget / BudgetRemaining (hb-gpu merge)` | ported |
| `hb_draw_move_to` | `DrawSession / DrawStateMachine (DrawState.cs, hb-raster merge)` | ported |
| `hb_draw_line_to` | `DrawSession / DrawStateMachine (DrawState.cs, hb-raster merge)` | ported |
| `hb_draw_quadratic_to` | `DrawSession / DrawStateMachine (DrawState.cs, hb-raster merge)` | ported |
| `hb_draw_cubic_to` | `DrawSession / DrawStateMachine (DrawState.cs, hb-raster merge)` | ported |
| `hb_draw_close_path` | `DrawSession / DrawStateMachine (DrawState.cs, hb-raster merge)` | ported |
| `hb_draw_line` | `DrawShapes.Line / Rectangle / Circle (hb-raster merge)` | ported |
| `hb_draw_rectangle` | `DrawShapes.Line / Rectangle / Circle (hb-raster merge)` | ported |
| `hb_draw_circle` | `DrawShapes.Line / Rectangle / Circle (hb-raster merge)` | ported |

#### hb-face.h

| hb function | C# | status |
|---|---|---|
| `hb_face_count` | `Face.Count` | ported |
| `hb_face_create` | `new Face(data, index)` | ported |
| `hb_face_create_or_fail` | `Face.TryCreate` | ported |
| `hb_face_create_or_fail_using` | `Face.TryCreate(data, index, loader)` | ported |
| `hb_face_create_from_file_or_fail` | `Face.TryCreateFromFile(path, index, null)` | ported |
| `hb_face_create_from_file_or_fail_using` | `Face.TryCreateFromFile(path, index, loader)` | ported |
| `hb_face_list_loaders` | `Face.Loaders` | ported |
| `hb_face_create_for_tables` | `Face.CreateForTables` | ported |
| `hb_face_get_empty` | `new Face(ReadOnlyMemory<byte>.Empty)` | ported |
| `hb_face_reference` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_face_destroy` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_face_set_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_face_get_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_face_make_immutable` | `Face.MakeImmutable` | ported |
| `hb_face_is_immutable` | `Face.IsImmutable` | ported |
| `hb_face_reference_table` | `Face.ReferenceTable` | ported |
| `hb_face_reference_blob` | `Face.ReferenceBlob / Face.Data` | ported |
| `hb_face_set_index` | `Face.SetIndex` | ported |
| `hb_face_get_index` | `Face.Index` | ported |
| `hb_face_set_upem` | `Face.SetUpem` | ported |
| `hb_face_get_upem` | `Face.Upem` | ported |
| `hb_face_set_glyph_count` | `Face.SetGlyphCount` | ported |
| `hb_face_get_glyph_count` | `Face.GlyphCount` | ported |
| `hb_face_set_get_table_tags_func` | `Face.CreateForTables(referenceTable, tableTags)` | ported: tags given up front |
| `hb_face_get_table_tags` | `Face.GetTableTags` | ported |
| `hb_face_collect_unicodes` | `Face.CollectUnicodes` | ported |
| `hb_face_collect_nominal_glyph_mapping` | `Face.CollectNominalGlyphMapping` | ported |
| `hb_face_collect_variation_selectors` | `Face.CollectVariationSelectors` | ported |
| `hb_face_collect_variation_unicodes` | `Face.CollectVariationUnicodes` | ported |
| `hb_face_builder_create` | `Face.CreateBuilder` | ported |
| `hb_face_builder_add_table` | `Face.BuilderAddTable` | ported |
| `hb_face_builder_sort_tables` | `Face.BuilderSortTables` | ported |

#### hb-font.h

| hb function | C# | status |
|---|---|---|
| `hb_font_funcs_create` | `new FontFuncs() / subclass of FontFuncs` | ported: unset methods forward to the parent or answer like the empty font |
| `hb_font_funcs_get_empty` | `new FontFuncs() / subclass of FontFuncs` | ported: unset methods forward to the parent or answer like the empty font |
| `hb_font_funcs_reference` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_font_funcs_destroy` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_font_funcs_set_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_font_funcs_get_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_font_funcs_make_immutable` |  | n/a: a FontFuncs subclass has no HarfBuzz-owned state to freeze |
| `hb_font_funcs_is_immutable` |  | n/a: a FontFuncs subclass has no HarfBuzz-owned state to freeze |
| `hb_font_funcs_set_font_h_extents_func` | `override FontFuncs.GetFontHExtents` | ported |
| `hb_font_funcs_set_font_v_extents_func` | `override FontFuncs.GetFontVExtents` | ported |
| `hb_font_funcs_set_nominal_glyph_func` | `override FontFuncs.GetNominalGlyph` | ported |
| `hb_font_funcs_set_nominal_glyphs_func` | `override FontFuncs.GetNominalGlyphs` | ported |
| `hb_font_funcs_set_variation_glyph_func` | `override FontFuncs.GetVariationGlyph` | ported |
| `hb_font_funcs_set_glyph_h_advance_func` | `override FontFuncs.GetGlyphHAdvance` | ported |
| `hb_font_funcs_set_glyph_v_advance_func` | `override FontFuncs.GetGlyphVAdvance` | ported |
| `hb_font_funcs_set_glyph_h_advances_func` | `override FontFuncs.GetGlyphHAdvances` | ported |
| `hb_font_funcs_set_glyph_v_advances_func` | `override FontFuncs.GetGlyphVAdvances` | ported |
| `hb_font_funcs_set_glyph_h_origin_func` | `override FontFuncs.GetGlyphHOrigin` | ported |
| `hb_font_funcs_set_glyph_v_origin_func` | `override FontFuncs.GetGlyphVOrigin` | ported |
| `hb_font_funcs_set_glyph_h_origins_func` | `override FontFuncs.GetGlyphHOrigin / GetGlyphVOrigin` | ported: the batch getters loop over the single ones |
| `hb_font_funcs_set_glyph_v_origins_func` | `override FontFuncs.GetGlyphHOrigin / GetGlyphVOrigin` | ported: the batch getters loop over the single ones |
| `hb_font_funcs_set_glyph_h_kerning_func` | `override FontFuncs.GetGlyphHKerning` | ported |
| `hb_font_funcs_set_glyph_extents_func` | `override FontFuncs.GetGlyphExtents` | ported |
| `hb_font_funcs_set_glyph_contour_point_func` | `override FontFuncs.GetGlyphContourPoint` | ported |
| `hb_font_funcs_set_glyph_name_func` | `override FontFuncs.GetGlyphName` | ported |
| `hb_font_funcs_set_glyph_from_name_func` | `override FontFuncs.GetGlyphFromName` | ported |
| `hb_font_funcs_set_draw_glyph_or_fail_func` | `override FontFuncs.DrawGlyph` | ported |
| `hb_font_funcs_set_paint_glyph_or_fail_func` | `override FontFuncs.PaintGlyph` | ported |
| `hb_font_get_h_extents` | `Font.TryGetHExtents` | ported |
| `hb_font_get_v_extents` | `Font.TryGetVExtents` | ported |
| `hb_font_get_nominal_glyph` | `Font.TryGetNominalGlyph` | ported |
| `hb_font_get_variation_glyph` | `Font.TryGetVariationGlyph` | ported |
| `hb_font_get_nominal_glyphs` | `Font.GetNominalGlyphs` | ported |
| `hb_font_get_glyph_h_advance` | `Font.GetGlyphHAdvance` | ported |
| `hb_font_get_glyph_v_advance` | `Font.GetGlyphVAdvance` | ported |
| `hb_font_get_glyph_h_advances` | `Font.GetGlyphHAdvances` | ported |
| `hb_font_get_glyph_v_advances` | `Font.GetGlyphVAdvances` | ported |
| `hb_font_get_glyph_h_origin` | `Font.TryGetGlyphHOrigin` | ported |
| `hb_font_get_glyph_v_origin` | `Font.TryGetGlyphVOrigin` | ported |
| `hb_font_get_glyph_h_origins` | `Font.TryGetGlyphHOrigins` | ported |
| `hb_font_get_glyph_v_origins` | `Font.TryGetGlyphVOrigins` | ported |
| `hb_font_get_glyph_h_kerning` | `Font.GetGlyphHKerning` | ported |
| `hb_font_get_glyph_extents` | `Font.TryGetGlyphExtents` | ported |
| `hb_font_get_glyph_contour_point` | `Font.TryGetGlyphContourPoint` | ported |
| `hb_font_get_glyph_name` | `Font.TryGetGlyphName` | ported |
| `hb_font_get_glyph_from_name` | `Font.TryGetGlyphFromName` | ported |
| `hb_font_draw_glyph_or_fail` | `Font.DrawGlyph` | ported |
| `hb_font_paint_glyph_or_fail` | `Font.TryPaintGlyph` | ported |
| `hb_font_get_glyph` | `Font.TryGetGlyph` | ported |
| `hb_font_get_extents_for_direction` | `Font.GetExtentsForDirection` | ported |
| `hb_font_get_glyph_advance_for_direction` | `Font.GetGlyphAdvanceForDirection` | ported |
| `hb_font_get_glyph_advances_for_direction` | `Font.GetGlyphAdvancesForDirection` | ported |
| `hb_font_get_glyph_origin_for_direction` | `Font.GetGlyphOriginForDirection` | ported |
| `hb_font_add_glyph_origin_for_direction` | `Font.AddGlyphOriginForDirection` | ported |
| `hb_font_subtract_glyph_origin_for_direction` | `Font.SubtractGlyphOriginForDirection` | ported |
| `hb_font_get_glyph_kerning_for_direction` | `Font.GetGlyphKerningForDirection` | ported |
| `hb_font_get_glyph_extents_for_origin` | `Font.TryGetGlyphExtentsForOrigin` | ported |
| `hb_font_get_glyph_contour_point_for_origin` | `Font.TryGetGlyphContourPointForOrigin` | ported |
| `hb_font_glyph_to_string` | `Font.GlyphToString` | ported |
| `hb_font_glyph_from_string` | `Font.TryGlyphFromString` | ported |
| `hb_font_draw_glyph` | `Font.DrawGlyph` | ported |
| `hb_font_paint_glyph` | `Font.PaintGlyph` | ported |
| `hb_font_create` | `new Font(face)` | ported |
| `hb_font_create_without_funcs_or_fail` | `Font.CreateWithoutFuncs` | ported |
| `hb_font_create_sub_font` | `Font.CreateSubFont` | ported |
| `hb_font_get_empty` | `new Font(new Face(ReadOnlyMemory<byte>.Empty))` | ported: no shared singleton |
| `hb_font_reference` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_font_destroy` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_font_set_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_font_get_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_font_make_immutable` | `Font.MakeImmutable` | ported |
| `hb_font_is_immutable` | `Font.IsImmutable` | ported |
| `hb_font_get_serial` | `Font.Serial` | ported |
| `hb_font_changed` | `Font.NotifyChanged` | ported |
| `hb_font_set_parent` | `Font.SetParent` | ported |
| `hb_font_get_parent` | `Font.Parent (null for the empty font)` | ported |
| `hb_font_get_face` | `Font.Face` | ported |
| `hb_font_set_funcs` | `Font.SetFuncs (null: OpenType funcs)` | ported |
| `hb_font_set_funcs_data` |  | n/a: font data lives in the FontFuncs subclass |
| `hb_font_set_funcs_using` | `Font.SetFuncsUsing` | ported |
| `hb_font_list_funcs` | `Font.FuncsList` | ported |
| `hb_font_set_scale` | `Font.SetScale / Font.Scale` | ported |
| `hb_font_get_scale` | `Font.SetScale / Font.Scale` | ported |
| `hb_font_set_ppem` | `Font.SetPpem` | ported |
| `hb_font_get_ppem` | `Font.XPpem, YPpem` | ported |
| `hb_font_set_ptem` | `Font.Ptem` | ported |
| `hb_font_get_ptem` | `Font.Ptem` | ported |
| `hb_font_is_synthetic` | `Font.IsSynthetic` | ported |
| `hb_font_set_synthetic_bold` | `Font.SetSyntheticBold` | ported |
| `hb_font_get_synthetic_bold` | `Font.SyntheticBold` | ported |
| `hb_font_set_synthetic_slant` | `Font.SetSyntheticSlant` | ported |
| `hb_font_get_synthetic_slant` | `Font.SyntheticSlant` | ported |
| `hb_font_set_variations` | `Font.SetVariations` | ported |
| `hb_font_set_variation` | `Font.SetVariation` | ported |
| `hb_font_set_var_coords_design` | `Font.SetVariationCoordsDesign` | ported |
| `hb_font_get_var_coords_design` | `Font.VarCoordsDesign` | ported |
| `hb_font_set_var_coords_normalized` | `Font.SetVariationCoordsNormalized` | ported |
| `hb_font_get_var_coords_normalized` | `Font.VarCoordsNormalized` | ported |
| `hb_font_set_var_named_instance` | `Font.SetVariationNamedInstance` | ported |
| `hb_font_get_var_named_instance` | `Font.VarNamedInstance` | ported |

#### hb-map.h

| hb function | C# | status |
|---|---|---|
| `hb_map_create` | `new Map()` | ported |
| `hb_map_get_empty` | `new Map()` | ported |
| `hb_map_reference` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_map_destroy` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_map_set_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_map_get_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_map_allocation_successful` | `Map (always true)` | n/a: managed allocation throws instead |
| `hb_map_copy` | `Map.Copy` | ported |
| `hb_map_clear` | `Map.Clear` | ported |
| `hb_map_is_empty` | `Map.IsEmpty` | ported |
| `hb_map_get_population` | `Map.Population` | ported |
| `hb_map_is_equal` | `Map.IsEqual` | ported |
| `hb_map_hash` | `Map.Hash` | ported |
| `hb_map_set` | `Map.Set` | ported |
| `hb_map_get` | `Map.Get` | ported |
| `hb_map_del` | `Map.Remove` | ported |
| `hb_map_has` | `Map.Has` | ported |
| `hb_map_update` | `Map.Update` | ported |
| `hb_map_next` | `Map.Next` | ported |
| `hb_map_keys` | `Map.Keys` | ported |
| `hb_map_values` | `Map.Values` | ported |

#### hb-ot-color.h

| hb function | C# | status |
|---|---|---|
| `hb_ot_color_has_palettes` | `OtColor.HasPalettes` | ported |
| `hb_ot_color_palette_get_count` | `OtColor.PaletteCount` | ported |
| `hb_ot_color_palette_get_name_id` | `OtColor.PaletteNameId` | ported |
| `hb_ot_color_palette_color_get_name_id` | `OtColor.PaletteColorNameId` | ported |
| `hb_ot_color_palette_get_flags` | `OtColor.PaletteFlags` | ported |
| `hb_ot_color_palette_get_colors` | `OtColor.GetPaletteColors` | ported |
| `hb_ot_color_has_layers` | `OtColor.HasLayers` | ported |
| `hb_ot_color_glyph_get_layers` | `OtColor.GetGlyphLayers` | ported |
| `hb_ot_color_has_paint` | `OtColor.HasPaint` | ported |
| `hb_ot_color_glyph_has_paint` | `OtColor.GlyphHasPaint` | ported |
| `hb_ot_color_has_svg` | `OtColor.HasSvg` | ported |
| `hb_ot_color_get_svg_document_count` | `OtColor.GetSvgDocumentCount` | ported |
| `hb_ot_color_glyph_get_svg_document_index` | `OtColor.TryGetGlyphSvgDocumentIndex` | ported |
| `hb_ot_color_get_svg_document_glyph_range` | `OtColor.TryGetSvgDocumentGlyphRange` | ported |
| `hb_ot_color_glyph_reference_svg` | `OtColor.GlyphReferenceSvg` | ported |
| `hb_ot_color_has_png` | `OtColor.HasPng` | ported |
| `hb_ot_color_glyph_reference_png` | `OtColor.GlyphReferencePng` | ported |

#### hb-ot-deprecated.h

| hb function | C# | status |
|---|---|---|
| `hb_ot_layout_table_choose_script` | `OtLayoutInfo.TableSelectScript` | n/a: deprecated |
| `hb_ot_layout_script_find_language` | `OtLayoutInfo.ScriptSelectLanguage` | n/a: deprecated |
| `hb_ot_tags_from_script` | `OtLayoutInfo.TagsFromScriptAndLanguage` | n/a: deprecated |
| `hb_ot_tag_from_language` | `OtLayoutInfo.TagsFromScriptAndLanguage` | n/a: deprecated |
| `hb_ot_var_get_axes` | `OtVar.GetAxisInfos / TryFindAxisInfo` | n/a: deprecated |
| `hb_ot_var_find_axis` | `OtVar.GetAxisInfos / TryFindAxisInfo` | n/a: deprecated |

#### hb-ot-fetch.h

| hb function | C# | status |
|---|---|---|
| `hb_ot_fetch_bits` | `OtFetch.GetBits` | ported |
| `hb_ot_fetch_number` | `OtFetch.GetNumber` | ported |

#### hb-ot-font.h

| hb function | C# | status |
|---|---|---|
| `hb_ot_font_set_funcs` | `Font.SetOpenTypeFuncs` | ported |

#### hb-ot-layout.h

| hb function | C# | status |
|---|---|---|
| `hb_ot_tags_from_script_and_language` | `OtLayoutInfo.TagsFromScriptAndLanguage` | ported |
| `hb_ot_tag_to_script` | `OtLayoutInfo.TagToScript` | ported |
| `hb_ot_tag_to_language` | `OtLayoutInfo.TagToLanguage` | ported |
| `hb_ot_tags_to_script_and_language` | `OtLayoutInfo.TagsToScriptAndLanguage` | ported |
| `hb_ot_layout_has_glyph_classes` | `OtLayoutInfo.HasGlyphClasses` | ported |
| `hb_ot_layout_get_glyph_class` | `OtLayoutInfo.GetGlyphClass` | ported |
| `hb_ot_layout_get_glyphs_in_class` | `OtLayoutInfo.GetGlyphsInClass` | ported |
| `hb_ot_layout_get_attach_points` | `OtLayoutInfo.GetAttachPoints` | ported |
| `hb_ot_layout_get_ligature_carets` | `OtLayoutInfo.GetLigatureCarets` | ported |
| `hb_ot_layout_table_get_script_tags` | `OtLayoutInfo.GetScriptTags` | ported |
| `hb_ot_layout_table_find_script` | `OtLayoutInfo.TableFindScript` | ported |
| `hb_ot_layout_table_select_script` | `OtLayoutInfo.TableSelectScript` | ported |
| `hb_ot_layout_table_get_feature_tags` | `OtLayoutInfo.GetFeatureTags` | ported |
| `hb_ot_layout_script_get_language_tags` | `OtLayoutInfo.GetLanguageTags` | ported |
| `hb_ot_layout_script_select_language` | `OtLayoutInfo.ScriptSelectLanguage` | ported |
| `hb_ot_layout_script_select_language2` | `OtLayoutInfo.ScriptSelectLanguage` | ported |
| `hb_ot_layout_language_get_required_feature_index` | `OtLayoutInfo.TryGetRequiredFeature` | ported |
| `hb_ot_layout_language_get_required_feature` | `OtLayoutInfo.TryGetRequiredFeature` | ported |
| `hb_ot_layout_language_get_feature_indexes` | `OtLayoutInfo.GetFeatureIndexes` | ported |
| `hb_ot_layout_language_get_feature_tags` | `OtLayoutInfo.GetFeatureTags` | ported |
| `hb_ot_layout_language_find_feature` | `OtLayoutInfo.LanguageFindFeature` | ported |
| `hb_ot_layout_feature_get_lookups` | `OtLayoutInfo.GetFeatureLookups` | ported |
| `hb_ot_layout_table_get_lookup_count` | `OtLayoutInfo.GetLookupCount` | ported |
| `hb_ot_layout_collect_features` | `OtLayoutInfo.CollectFeatures` | ported |
| `hb_ot_layout_collect_features_map` | `OtLayoutInfo.CollectFeaturesMap` | ported |
| `hb_ot_layout_collect_lookups` | `OtLayoutInfo.CollectLookups` | ported |
| `hb_ot_layout_lookup_collect_glyphs` | `OtLayoutInfo.LookupCollectGlyphs` | ported |
| `hb_ot_layout_table_find_feature_variations` | `OtLayoutInfo.TableFindFeatureVariations` | ported |
| `hb_ot_layout_feature_with_variations_get_lookups` | `OtLayoutInfo.GetFeatureWithVariationsLookups` | ported |
| `hb_ot_layout_has_substitution` | `OtLayoutInfo.HasSubstitution` | ported |
| `hb_ot_layout_lookup_get_glyph_alternates` | `OtLayoutInfo.GetGlyphAlternates` | ported |
| `hb_ot_layout_lookup_collect_glyph_alternates` | `OtLayoutInfo.CollectGlyphAlternates` | ported |
| `hb_ot_layout_lookup_would_substitute` | `OtLayoutInfo.LookupWouldSubstitute` | ported |
| `hb_ot_layout_lookup_substitute_closure` | `OtLayoutInfo.LookupSubstituteClosure` | ported |
| `hb_ot_layout_lookups_substitute_closure` | `OtLayoutInfo.LookupsSubstituteClosure` | ported |
| `hb_ot_layout_has_positioning` | `OtLayoutInfo.HasPositioning` | ported |
| `hb_ot_layout_get_size_params` | `OtLayoutInfo.TryGetSizeParams` | ported |
| `hb_ot_layout_lookup_get_optical_bound` | `OtLayoutInfo.GetOpticalBound` | ported |
| `hb_ot_layout_feature_get_name_ids` | `OtLayoutInfo.TryGetFeatureNameIds` | ported |
| `hb_ot_layout_feature_get_characters` | `OtLayoutInfo.GetFeatureCharacters` | ported |
| `hb_ot_layout_get_font_extents` | `OtLayoutInfo.GetFontExtents` | ported |
| `hb_ot_layout_get_font_extents2` | `OtLayoutInfo.GetFontExtents` | ported |
| `hb_ot_layout_get_horizontal_baseline_tag_for_script` | `OtLayoutInfo.GetHorizontalBaselineTagForScript` | ported |
| `hb_ot_layout_get_baseline` | `OtLayoutInfo.TryGetBaseline` | ported |
| `hb_ot_layout_get_baseline2` | `OtLayoutInfo.TryGetBaseline` | ported |
| `hb_ot_layout_get_baseline_with_fallback` | `OtLayoutInfo.GetBaselineWithFallback` | ported |
| `hb_ot_layout_get_baseline_with_fallback2` | `OtLayoutInfo.GetBaselineWithFallback` | ported |
| `hb_ot_layout_get_extender_glyphs` | `OtLayoutInfo.GetExtenderGlyphs` | ported |

#### hb-ot-math.h

| hb function | C# | status |
|---|---|---|
| `hb_ot_math_has_data` | `OtMath.HasData` | ported |
| `hb_ot_math_get_constant` | `OtMath.GetConstant` | ported |
| `hb_ot_math_get_glyph_italics_correction` | `OtMath.GetGlyphItalicsCorrection` | ported |
| `hb_ot_math_get_glyph_top_accent_attachment` | `OtMath.GetGlyphTopAccentAttachment` | ported |
| `hb_ot_math_is_glyph_extended_shape` | `OtMath.IsGlyphExtendedShape` | ported |
| `hb_ot_math_get_glyph_kerning` | `OtMath.GetGlyphKerning` | ported |
| `hb_ot_math_get_glyph_kernings` | `OtMath.GetGlyphKernings` | ported |
| `hb_ot_math_get_glyph_variants` | `OtMath.GetGlyphVariants` | ported |
| `hb_ot_math_get_min_connector_overlap` | `OtMath.GetMinConnectorOverlap` | ported |
| `hb_ot_math_get_glyph_assembly` | `OtMath.GetGlyphAssembly` | ported |

#### hb-ot-meta.h

| hb function | C# | status |
|---|---|---|
| `hb_ot_meta_get_entry_tags` | `OtMeta.GetEntryTags` | ported |
| `hb_ot_meta_reference_entry` | `OtMeta.ReferenceEntry` | ported |

#### hb-ot-metrics.h

| hb function | C# | status |
|---|---|---|
| `hb_ot_metrics_get_position` | `OtMetricsInfo.TryGetPosition` | ported |
| `hb_ot_metrics_get_position_with_fallback` | `OtMetricsInfo.GetPositionWithFallback` | ported |
| `hb_ot_metrics_get_variation` | `OtMetricsInfo.GetVariation` | ported |
| `hb_ot_metrics_get_x_variation` | `OtMetricsInfo.GetXVariation` | ported |
| `hb_ot_metrics_get_y_variation` | `OtMetricsInfo.GetYVariation` | ported |

#### hb-ot-name.h

| hb function | C# | status |
|---|---|---|
| `hb_ot_name_list_names` | `OtName.ListNames` | ported |
| `hb_ot_name_get_utf8` | `OtName.GetUtf8` | ported |
| `hb_ot_name_get_utf16` | `OtName.GetUtf16` | ported |
| `hb_ot_name_get_utf32` | `OtName.GetUtf32` | ported |

#### hb-ot-shape.h

| hb function | C# | status |
|---|---|---|
| `hb_ot_shape_glyphs_closure` | `ShapePlan.GlyphsClosure` | ported |
| `hb_ot_shape_plan_collect_lookups` | `ShapePlan.CollectLookups` | ported |
| `hb_ot_shape_plan_get_feature_tags` | `ShapePlan.GetFeatureTags` | ported |
| `hb_ot_shape_get_buffer_format_serial` | `ShapePlan.BufferFormatSerial` | ported |

#### hb-ot-var.h

| hb function | C# | status |
|---|---|---|
| `hb_ot_var_has_data` | `OtVar.HasData` | ported |
| `hb_ot_var_get_axis_count` | `OtVar.GetAxisCount` | ported |
| `hb_ot_var_get_axis_infos` | `OtVar.GetAxisInfos` | ported |
| `hb_ot_var_find_axis_info` | `OtVar.TryFindAxisInfo` | ported |
| `hb_ot_var_get_named_instance_count` | `OtVar.GetNamedInstanceCount` | ported |
| `hb_ot_var_named_instance_get_subfamily_name_id` | `OtVar.GetNamedInstanceSubfamilyNameId` | ported |
| `hb_ot_var_named_instance_get_postscript_name_id` | `OtVar.GetNamedInstancePostscriptNameId` | ported |
| `hb_ot_var_named_instance_get_design_coords` | `OtVar.GetNamedInstanceDesignCoords` | ported |
| `hb_ot_var_normalize_variations` | `OtVar.NormalizeVariations` | ported |
| `hb_ot_var_normalize_coords` | `OtVar.NormalizeCoords` | ported |

#### hb-paint.h

| hb function | C# | status |
|---|---|---|
| `hb_paint_funcs_set_set_budget_func` | `GpuPaint budgets; internal IPaintBudget` | ported |
| `hb_paint_funcs_set_get_budget_func` | `GpuPaint budgets; internal IPaintBudget` | ported |
| `hb_paint_funcs_set_get_budget_remaining_func` | `GpuPaint budgets; internal IPaintBudget` | ported |
| `hb_paint_funcs_create` | `IPaintFuncs (implement on a struct)` | ported: callbacks are interface methods |
| `hb_paint_funcs_get_empty` | `IPaintFuncs (implement on a struct)` | ported: callbacks are interface methods |
| `hb_paint_funcs_reference` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_paint_funcs_destroy` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_paint_funcs_set_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_paint_funcs_get_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_paint_funcs_make_immutable` |  | n/a: interface implementations have no HarfBuzz-owned state |
| `hb_paint_funcs_is_immutable` |  | n/a: interface implementations have no HarfBuzz-owned state |
| `hb_paint_set_budget` | `GpuPaint.SetBudget / Budget / BudgetRemaining (hb-gpu merge)` | ported |
| `hb_paint_get_budget` | `GpuPaint.SetBudget / Budget / BudgetRemaining (hb-gpu merge)` | ported |
| `hb_paint_get_budget_remaining` | `GpuPaint.SetBudget / Budget / BudgetRemaining (hb-gpu merge)` | ported |
| `hb_color_line_get_color_stops` | `ColorLine.GetColorStops` | ported |
| `hb_color_line_get_extend` | `ColorLine.Extend` | ported |
| `hb_paint_funcs_set_push_transform_func` | `IPaintFuncs.PushTransform` | ported |
| `hb_paint_funcs_set_pop_transform_func` | `IPaintFuncs.PopTransform` | ported |
| `hb_paint_funcs_set_color_glyph_func` | `IPaintFuncs.ColorGlyph` | ported |
| `hb_paint_funcs_set_fill_glyph_func` | `IPaintFuncs.FillGlyph` | ported: default method decomposes into PushClipGlyph, Color, PopClip |
| `hb_paint_funcs_set_push_clip_glyph_func` | `IPaintFuncs.PushClipGlyph` | ported |
| `hb_paint_funcs_set_push_clip_rectangle_func` | `IPaintFuncs.PushClipRectangle` | ported |
| `hb_paint_funcs_set_push_clip_path_start_func` | `IPaintFuncs.PushClipPathStart` | ported: default method returns null (RasterPaint, VectorPaint, GpuPaint implement it) |
| `hb_paint_funcs_set_push_clip_path_end_func` | `IPaintFuncs.PushClipPathEnd` | ported: default method does nothing |
| `hb_paint_funcs_set_pop_clip_func` | `IPaintFuncs.PopClip` | ported |
| `hb_paint_funcs_set_color_func` | `IPaintFuncs.Color` | ported |
| `hb_paint_funcs_set_image_func` | `IPaintFuncs.Image` | ported |
| `hb_paint_funcs_set_linear_gradient_func` | `IPaintFuncs.LinearGradient` | ported |
| `hb_paint_funcs_set_radial_gradient_func` | `IPaintFuncs.RadialGradient` | ported |
| `hb_paint_funcs_set_sweep_gradient_func` | `IPaintFuncs.SweepGradient` | ported |
| `hb_paint_funcs_set_push_group_func` | `IPaintFuncs.PushGroup` | ported |
| `hb_paint_funcs_set_push_group_for_func` | `IPaintFuncs.PushGroupFor` | ported: default method calls PushGroup |
| `hb_paint_funcs_set_pop_group_func` | `IPaintFuncs.PopGroup` | ported |
| `hb_paint_funcs_set_custom_palette_color_func` | `IPaintFuncs.CustomPaletteColor` | ported |
| `hb_paint_push_transform` | `IPaintFuncs.PushTransform` | ported |
| `hb_paint_push_font_transform` |  | n/a: the walk passes font-scaled values (y up) and pushes its own transforms |
| `hb_paint_push_inverse_font_transform` |  | n/a: the walk passes font-scaled values (y up) and pushes its own transforms |
| `hb_paint_pop_transform` | `IPaintFuncs.PopTransform` | ported |
| `hb_paint_color_glyph` | `IPaintFuncs.ColorGlyph` | ported |
| `hb_paint_fill_glyph` | `IPaintFuncs.FillGlyph` | ported |
| `hb_paint_push_clip_glyph` | `IPaintFuncs.PushClipGlyph` | ported |
| `hb_paint_push_clip_rectangle` | `IPaintFuncs.PushClipRectangle` | ported |
| `hb_paint_push_clip_path_start` | `IPaintFuncs.PushClipPathStart` | ported |
| `hb_paint_push_clip_path_end` | `IPaintFuncs.PushClipPathEnd` | ported |
| `hb_paint_pop_clip` | `IPaintFuncs.PopClip` | ported |
| `hb_paint_color` | `IPaintFuncs.Color` | ported |
| `hb_paint_image` | `IPaintFuncs.Image` | ported |
| `hb_paint_linear_gradient` | `IPaintFuncs.LinearGradient` | ported |
| `hb_paint_radial_gradient` | `IPaintFuncs.RadialGradient` | ported |
| `hb_paint_sweep_gradient` | `IPaintFuncs.SweepGradient` | ported |
| `hb_paint_push_group` | `IPaintFuncs.PushGroup` | ported |
| `hb_paint_push_group_for` | `IPaintFuncs.PushGroupFor` | ported |
| `hb_paint_pop_group` | `IPaintFuncs.PopGroup` | ported |
| `hb_paint_custom_palette_color` | `IPaintFuncs.CustomPaletteColor` | ported |
| `hb_paint_reduce_linear_anchors` | `PaintHelpers (hb-raster merge)` | ported |
| `hb_paint_normalize_color_line` | `PaintHelpers (hb-raster merge)` | ported |
| `hb_paint_sweep_gradient_tiles` | `PaintHelpers (hb-raster merge)` | ported |

#### hb-set.h

| hb function | C# | status |
|---|---|---|
| `hb_set_create` | `new Set()` | ported |
| `hb_set_get_empty` | `new Set()` | ported |
| `hb_set_reference` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_set_destroy` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_set_set_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_set_get_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_set_allocation_successful` | `Set (always true)` | n/a: managed allocation throws instead |
| `hb_set_copy` | `Set.Copy` | ported |
| `hb_set_clear` | `Set.Clear` | ported |
| `hb_set_is_empty` | `Set.IsEmpty` | ported |
| `hb_set_invert` | `Set.Invert` | ported |
| `hb_set_is_inverted` | `Set.IsInverted` | ported |
| `hb_set_has` | `Set.Contains` | ported |
| `hb_set_add` | `Set.Add` | ported |
| `hb_set_add_range` | `Set.AddRange` | ported |
| `hb_set_add_sorted_array` | `Set.AddSorted` | ported |
| `hb_set_del` | `Set.Remove` | ported |
| `hb_set_del_range` | `Set.RemoveRange` | ported |
| `hb_set_is_equal` | `Set.IsEqual` | ported |
| `hb_set_intersects` | `Set.Intersects` | ported |
| `hb_set_hash` | `Set.Hash` | ported |
| `hb_set_is_subset` | `Set.IsSubset` | ported |
| `hb_set_set` | `Set.SetFrom` | ported |
| `hb_set_union` | `Set.Union` | ported |
| `hb_set_intersect` | `Set.Intersect` | ported |
| `hb_set_subtract` | `Set.Subtract` | ported |
| `hb_set_symmetric_difference` | `Set.SymmetricDifference` | ported |
| `hb_set_get_population` | `Set.Population` | ported |
| `hb_set_get_min` | `Set.Min` | ported |
| `hb_set_get_max` | `Set.Max` | ported |
| `hb_set_next` | `Set.Next` | ported |
| `hb_set_previous` | `Set.Previous` | ported |
| `hb_set_next_range` | `Set.NextRange` | ported |
| `hb_set_previous_range` | `Set.PreviousRange` | ported |
| `hb_set_next_many` | `Set.NextMany` | ported |

#### hb-shape-plan.h

| hb function | C# | status |
|---|---|---|
| `hb_shape_plan_create` | `ShapePlan.Create` | ported |
| `hb_shape_plan_create_cached` | `ShapePlan.CreateCached` | ported |
| `hb_shape_plan_create2` | `ShapePlan.Create (coords)` | ported |
| `hb_shape_plan_create_cached2` | `ShapePlan.CreateCached (coords)` | ported |
| `hb_shape_plan_get_empty` | `ShapePlan.Empty` | ported |
| `hb_shape_plan_reference` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_shape_plan_destroy` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_shape_plan_set_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_shape_plan_get_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_shape_plan_execute` | `ShapePlan.Execute` | ported |
| `hb_shape_plan_get_shaper` | `ShapePlan.Shaper` | ported |

#### hb-shape.h

| hb function | C# | status |
|---|---|---|
| `hb_shape` | `Shaper.Shape` | ported |
| `hb_shape_full` | `Shaper.ShapeFull` | ported |
| `hb_shape_justify` | `Shaper.ShapeJustify` | ported |
| `hb_shape_list_shapers` | `Shaper.ListShapers` | ported |

#### hb-style.h

| hb function | C# | status |
|---|---|---|
| `hb_style_get_value` | `OtStyle.GetValue` | ported |

#### hb-unicode.h

| hb function | C# | status |
|---|---|---|
| `hb_unicode_funcs_get_default` | `UnicodeFuncs (static)` | ported |
| `hb_unicode_funcs_create` |  | n/a: the Unicode functions are static data (UnicodeFuncs); no overriding |
| `hb_unicode_funcs_get_empty` |  | n/a: the Unicode functions are static data (UnicodeFuncs); no overriding |
| `hb_unicode_funcs_reference` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_unicode_funcs_destroy` |  | n/a: object lifetime is managed by the GC (no reference/destroy) |
| `hb_unicode_funcs_set_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_unicode_funcs_get_user_data` |  | n/a: no user data: attach state to your own objects |
| `hb_unicode_funcs_make_immutable` |  | n/a: the Unicode functions are static data (UnicodeFuncs); no overriding |
| `hb_unicode_funcs_is_immutable` |  | n/a: the Unicode functions are static data (UnicodeFuncs); no overriding |
| `hb_unicode_funcs_get_parent` |  | n/a: the Unicode functions are static data (UnicodeFuncs); no overriding |
| `hb_unicode_funcs_set_combining_class_func` |  | n/a: the Unicode functions are static data (UnicodeFuncs); no overriding |
| `hb_unicode_funcs_set_general_category_func` |  | n/a: the Unicode functions are static data (UnicodeFuncs); no overriding |
| `hb_unicode_funcs_set_mirroring_func` |  | n/a: the Unicode functions are static data (UnicodeFuncs); no overriding |
| `hb_unicode_funcs_set_script_func` |  | n/a: the Unicode functions are static data (UnicodeFuncs); no overriding |
| `hb_unicode_funcs_set_compose_func` |  | n/a: the Unicode functions are static data (UnicodeFuncs); no overriding |
| `hb_unicode_funcs_set_decompose_func` |  | n/a: the Unicode functions are static data (UnicodeFuncs); no overriding |
| `hb_unicode_combining_class` | `UnicodeFuncs.CombiningClass` | ported |
| `hb_unicode_general_category` | `UnicodeFuncs.GeneralCategory` | ported |
| `hb_unicode_mirroring` | `UnicodeFuncs.Mirroring` | ported |
| `hb_unicode_script` | `UnicodeFuncs.Script` | ported |
| `hb_unicode_compose` | `UnicodeFuncs.Compose` | ported |
| `hb_unicode_decompose` | `UnicodeFuncs.Decompose` | ported |

#### hb-version.h

| hb function | C# | status |
|---|---|---|
| `hb_version` | `HarfBuzzVersion.Major / Minor / Micro` | ported |
| `hb_version_string` | `HarfBuzzVersion.String` | ported |
| `hb_version_atleast` | `HarfBuzzVersion.AtLeast` | ported |
