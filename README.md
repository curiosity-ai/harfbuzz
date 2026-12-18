# HarfBuzz.Net

A pure C# port of [HarfBuzz](https://harfbuzz.github.io/), the OpenType text shaping
engine, for .NET 11 on Windows, Linux and macOS. No native libraries: AOT and
trimming compatible.

Status: work in progress — see [TODO.md](TODO.md). The upstream C++ sources this
port follows are kept in [.references/harfbuzz](.references/harfbuzz).

```sh
dotnet build HarfBuzz.slnx
dotnet test --solution HarfBuzz.slnx
./pack.sh          # builds artifacts/packages/HarfBuzz.Net.*.nupkg
```

Licensed under the same "Old MIT" license as HarfBuzz ([COPYING](COPYING)).
