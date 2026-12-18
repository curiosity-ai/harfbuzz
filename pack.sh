#!/usr/bin/env sh
# Builds the NuGet package into artifacts/packages (used as a local feed until it is published).
set -e
cd "$(dirname "$0")"
dotnet pack src/HarfBuzz/HarfBuzz.csproj -c Release -o artifacts/packages "$@"
