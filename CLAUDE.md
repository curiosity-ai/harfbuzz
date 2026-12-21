# HarfBuzz for .NET — working notes

This repository is a port of [HarfBuzz](https://github.com/harfbuzz/harfbuzz), the text
shaping engine, from C++ to pure C# on **.NET 11**, for **Windows, Linux and macOS**.
It ships as the NuGet package `HarfBuzz.Net` and is the shaping engine of the C#
GPUI port (https://github.com/theolivenbaum/gpui).

The original C++ sources live in [`.references/harfbuzz`](.references/harfbuzz) and
are the specification. When behavior is unclear, read the C++ there, not memory.
Do not edit anything under `.references/` except to refresh it from upstream (its
CI workflows are kept disabled with a `.disabled` suffix). Its own `AGENTS.md` and
`CLAUDE.md` describe the C++ project, not this one.

The work plan and status live in [TODO.md](TODO.md). Update it in the same commit
as the work it tracks.

## Layout

```
HarfBuzz.slnx                 solution
src/HarfBuzz                  the library (package HarfBuzz.Net), namespace HarfBuzz
  Buffer, Face, Font, Shaper  hb-buffer, hb-face, hb-font, hb-shape (public hb-like API)
  Unicode/                    UCD tables (generated), hb-unicode funcs, UAX #9 bidi
  OT/                         hb-ot-face/cmap/tag/var/glyf/metrics
  OT/Layout/                  GSUB/GPOS/GDEF apply (hb-ot-layout*), legacy kern
  OT/Aat/                     AAT: morx/mort, kerx (and kern's state machines), trak, ankr, feat, ltag (hb-aat-*)
  OT/Shape/                   map, shape plan, pipeline, normalization, fallback, complex shapers (hb-ot-shape*)
  Tables/                     sfnt parsers used for outlines/rasterization (glyf, CFF, name, ...)
  Raster/                     outlines → coverage (hb-raster*, hb-draw)
  Raster/Hinting/             swash/skrifa-compatible hinting (TrueType interpreter, CFF/CFF2 hints, AutoHint/, variations); oracle in scripts/hinting-oracle
  Gpu/                        hb-gpu: GPU text encoders (GpuDraw, GpuPaint) and their shader sources
  Shaping/TextShaper.cs       pixel-space convenience shaper used by GPUI (not HarfBuzz API)
  Collection/                 font discovery and matching (not part of HarfBuzz; used by GPUI)
tests/HarfBuzz.Tests          xUnit v3 tests (Microsoft Testing Platform), incl. the upstream .tests suites
tests/HarfBuzz.NativeTests    differential tests against native HarfBuzz (HarfBuzzSharp, tests only)
benchmarks/HarfBuzz.Benchmarks  managed vs native shaping benchmarks
tools/HbShape                 hb-shape-like CLI: `--suite in-house [filter]` runs a suite
scripts/                      generators for the *.Generated.cs tables (run at dev time)
.references/harfbuzz          upstream C++ HarfBuzz (spec + test data under test/shape/data)
pack.sh                       builds the package into artifacts/packages
```

C++ file → C# file mapping is in TODO.md.

## Building, testing, packing

The container installs the SDK at `/root/.dotnet` (not on PATH by default):

```sh
export PATH=/root/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet build HarfBuzz.slnx
dotnet test --solution HarfBuzz.slnx
dotnet test --solution HarfBuzz.slnx -c Release   # allocation test and suites; Debug skips the former
./pack.sh            # → artifacts/packages/HarfBuzz.Net.<version>.nupkg
dotnet run -c Release --project benchmarks/HarfBuzz.Benchmarks   # managed vs native µs per shape
```

`tests/HarfBuzz.NativeTests` compares the port with native HarfBuzz through the
HarfBuzzSharp NuGet package (cmap, metrics, outlines, seeded shaping fuzz with minimal
reproducers in `TestResults/native-*.txt`). HarfBuzzSharp is a **test/benchmark-only**
dependency: its versions live in `tests/Directory.Packages.props`, which the library never
imports, and `src/HarfBuzz` must stay pure managed. To tell port bugs from 15.0 → 15.2
differences, build `scripts/hbref.cc` against `.references` and run
`scripts/triage-native.py` on the results file.

Until the package is published, GPUI consumes the locally built `.nupkg` from a
local feed in its repository (see GPUI's `nuget.config`). After changing the
library, bump `<Version>` in `src/HarfBuzz/HarfBuzz.csproj`, run `./pack.sh`, and
copy the package into GPUI's local feed.

The conformance oracle is HarfBuzz's own test suite in
`.references/harfbuzz/test/shape/data/{in-house,aots,text-rendering-tests}`: each
`tests/*.tests` line is `font;options;unicodes;expected`. The C++ library may be
built from `.references/harfbuzz` (meson, or `g++ -O2 src/harfbuzz.cc` +
`util/hb-shape.cc`) **only** as a test oracle; it is never a runtime, build or
package dependency of the C# library.

All projects target `net11.0`, build with `TreatWarningsAsErrors`, and are
AOT/trim compatible (no reflection, no `dynamic`, no runtime code generation).

## Coding rules

- **Faithful port.** Keep HarfBuzz's algorithms, ordering and edge-case behavior
  (cluster merging, mark attachment, normalization order, lookup flags, fallback
  positioning). Name C# types after the C++ ones (`hb_buffer_t` → `Buffer`,
  `OT::Layout::GSUB_impl::LigatureSubstFormat1` → `LigatureSubstFormat1`), and put a
  `// Port of hb-xxx.cc` line on top of each file.
- **Public API.** A C#-idiomatic surface mirroring hb's: `Blob`, `Face`, `Font`,
  `Buffer`, `Feature`, `Variation`, `Shape(font, buffer, features)`, `GlyphInfo`,
  `GlyphPosition`, draw/paint callbacks. Keep it stable once published.
- **Modern C#.** File-scoped namespaces, `readonly record struct` for small values,
  `ref struct` table views over `ReadOnlySpan<byte>`, `static abstract` interface
  members, `[InlineArray]`, `BinaryPrimitives` for big-endian reads, collection
  expressions, exhaustive `switch` on enums.
- **Allocations.** Parsing is zero-copy over the font bytes. Shaping must not
  allocate per call in steady state: reuse buffers, pool scratch arrays
  (`ArrayPool<T>`), `stackalloc` small bounded buffers, cache shape plans.
  The module has `[SkipLocalsInit]`: a `stackalloc` buffer is garbage until written,
  so `Clear()` it whenever the C++ relies on zero-initialization. Check allocation
  tests in Release (Debug JIT allocates for `ReadOnlySpan<T>` static data).
  Glyph drawing uses struct/static callbacks, not closures.
- **SIMD** where it pays off (rasterization accumulation, coverage conversion,
  set/digest operations) with a scalar fallback.
- **Robustness.** Fonts are untrusted input: every offset and count is bounds-checked;
  malformed data degrades like HarfBuzz (null-object pattern), never throws from
  shaping, never loops unbounded (honor HarfBuzz's max-ops/max-len limits).
- **Unsafe** only with a `// SAFETY:` comment.
- **Tests.** Write the regression test first; port the relevant `.tests` cases.
  Break the code under test by hand once to see a new test fail.
