#!/usr/bin/env bash
# Regenerates tests/HarfBuzz.Tests/Hinting/*.txt: hinted outlines from swash 0.2.10 (skrifa 0.40.0), built
# with the same crate versions as GPUI's Cargo.lock (Cargo.lock here is that lock pruned to these crates).
# Each fixture holds, per size, one line per glyph: `g <id>` then the verbs (M L Q C Z) of swash's
# Outline with their points in 1/64 pixel (or as decimal pixels when not a 26.6 value), y up, as GPUI's render_glyph_image gets them with hint(true).
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd)"
out="$root/tests/HarfBuzz.Tests/Hinting"
fonts="$root/tests/HarfBuzz.Tests/Fonts"
(cd "$here" && cargo build --release --offline --quiet)
oracle="${CARGO_TARGET_DIR:-$here/target}/release/hinting-oracle"
latin='Hamburgefonstiv HO0123.,!?@&(/éÅßﬁ'
sizes="8 13 19.5 26 48"

# name font(relative to the repository root) face text [sizes]
gen() {
    local name=$1 font=$2 face=$3 text=$4 sz=${5:-$sizes}
    local file="$out/$name.txt"
    {
        echo "# swash 0.2.10 / skrifa 0.40.0 hinted outlines (scripts/hinting-oracle/generate.sh); do not edit"
        echo "font $font $face"
        for s in $sz; do
            echo "size $s"
            "$oracle" "$root/$font" "$face" "$s" "text:$text"
        done
    } > "$file"
    echo "wrote $file"
}

gen plex-regular tests/HarfBuzz.Tests/Fonts/ibm-plex-sans/IBMPlexSans-Regular.ttf 0 "$latin"
gen plex-italic tests/HarfBuzz.Tests/Fonts/ibm-plex-sans/IBMPlexSans-Italic.ttf 0 "$latin" "11 19.5"
gen lilex-regular tests/HarfBuzz.Tests/Fonts/lilex/Lilex-Regular.ttf 0 "$latin"
gen lilex-bold tests/HarfBuzz.Tests/Fonts/lilex/Lilex-Bold.ttf 0 "$latin" "11 19.5"
gen inter-cff tests/HarfBuzz.Tests/Fonts/inter/Inter-Regular-subset.otf 0 "$latin"
gen source-han-cid .references/harfbuzz/test/subset/data/fonts/SourceHanSans-Regular_subset.otf 0 '永中文字体渲染测试一二三国あいアイ의한' "9 13 19.5 26"
