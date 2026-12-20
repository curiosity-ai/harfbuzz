#!/bin/sh
# Rebuilds tests/HarfBuzz.Tests/Fonts/Beyond64k/beyond64k.tar.br (test oracle only; needs fontTools >= 4.69,
# glib headers and the .NET SDK). Run from the repository root; work files go to $1 (default /tmp/beyond64k).
set -e
W=${1:-/tmp/beyond64k}
R=$(pwd)/.references/harfbuzz
S=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$W" && cd "$W"
# Native 15.2 hb-shape from .references (default configuration: beyond-64k on).
[ -f harfbuzz.o ] || g++ -O1 -std=c++17 -fPIC -c "$R/src/harfbuzz.cc" -o harfbuzz.o
grep -v "#mesondefine" "$R/src/hb-features.h.in" > hb-features.h
[ -x hb-shape ] || g++ -O1 -std=c++17 -I. -I"$R/src" -I"$R/util" $(pkg-config --cflags glib-2.0) "$R/util/hb-shape.cc" harfbuzz.o -o hb-shape $(pkg-config --libs glib-2.0) -lm
python3 -I "$S/mkupper.py" "$R/test/shape/data" upper
python3 -I "$S/mkshift.py" "$R/test/shape/data" shift
python3 -I "$S/pin.py" ./hb-shape upper 0
python3 -I "$S/pin.py" ./hb-shape shift 100000
python3 -I "$S/pack.py"
dotnet run "$S/brotli.cs" -- beyond64k.tar "$OLDPWD/tests/HarfBuzz.Tests/Fonts/Beyond64k/beyond64k.tar.br"
