# HarfBuzz.Net

A pure C# port of [HarfBuzz](https://harfbuzz.github.io/), the OpenType text shaping
engine, for .NET 11 on Windows, Linux and macOS. No native libraries: AOT and
trimming compatible.

Status: complete. Everything in HarfBuzz 15.2 is ported except the native-library
integrations (CoreText, DirectWrite, Uniscribe, GDI, FreeType, cairo, glib/gobject, ICU,
graphite2, wasm): shaping (OpenType incl. the beyond-64k formats, AAT, every complex
shaper), fonts (outlines, metrics, variations, color, sanitizers), the public `hb_*` API,
hb-subset, hb-raster, hb-vector and hb-gpu. The upstream C++ sources this port follows are
kept in [.references/harfbuzz](.references/harfbuzz); [TODO.md](TODO.md) maps C++ files to
C# and records every remaining difference with its reason.

Validation: the upstream shaping suites (in-house 5716/5716, aots 276/276,
text-rendering-tests 437/437) and subset suites (1132/1132 byte-identical) pass in full,
the applicable upstream API tests are ported to xUnit, and differential tests and corruption
fuzzers against a native 15.2 build find 0 mismatches. 1628 tests, 0 failing. Shaping runs at
0.95–1.26× the time of native HarfBuzz 15.0 in the same process and allocates nothing in
steady state.

```sh
dotnet build HarfBuzz.slnx
dotnet test --solution HarfBuzz.slnx
./pack.sh          # builds artifacts/packages/HarfBuzz.Net.*.nupkg
```

Releases: the Azure DevOps pipeline [.devops/build-nuget.yml](.devops/build-nuget.yml) builds,
packs and pushes `HarfBuzz.Net` to NuGet on every merge to `main`, with a CalVer version
(`yy.M.<build id>`). It runs no tests; run them locally.

Licensed under the same "Old MIT" license as HarfBuzz ([COPYING](COPYING)).
