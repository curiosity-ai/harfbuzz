#!/usr/bin/env bash
# Regenerates tests/HarfBuzz.Tests/Hinting/freetype-*.txt with the system's FreeType (needs its headers, pkg-config and cc).
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd)"
oracle="$(mktemp)"
trap 'rm -f "$oracle"' EXIT
${CC:-cc} -O2 -Wall -Wextra "$here/freetype.c" -o "$oracle" $(pkg-config --cflags --libs freetype2)

# name font(relative to the repository root) mode text|gids sizes
gen() {
    local file="$root/tests/HarfBuzz.Tests/Hinting/freetype-$1.txt"
    {
        echo "# FreeType's hinted outlines and advances (scripts/hinting-oracle/generate-freetype.sh); do not edit"
        echo "font $2 0"
        echo "mode $3"
        for s in $5; do
            echo "size $s"
            "$oracle" "$root/$2" 0 "$3" "$s" "$4"
        done
    } > "$file"
    echo "wrote $file"
}

t=tests/HarfBuzz.Tests
latin='text:Hamburgefonstiv HO0123.,!?@&(/éÅßﬁ'
for mode in light mono; do
    # TrueType instructions (Light ignores them); Lilex is a fixed-width font.
    gen plex-$mode $t/Fonts/ibm-plex-sans/IBMPlexSans-Regular.ttf $mode "$latin" "8 12 13 20 48"
    gen lilex-$mode $t/Fonts/lilex/Lilex-Regular.ttf $mode "$latin" "9 13 20"
    # The automatic hinter: letters, digits of one width, marks without an advance.
    gen autohint-plex-$mode $t/HintingFonts/IBMPlexSans-Regular-unhinted.ttf $mode "$latin" "8 12 13 20 48"
    gen autohint-arabic-$mode $t/HintingFonts/NotoSansArabic-Regular-unhinted.ttf $mode gids:0-60 "8 13 24"
    # CFF hinting is the same in every mode.
    gen inter-cff-$mode $t/Fonts/inter/Inter-Regular-subset.otf $mode "$latin" "8 13 26"
done
