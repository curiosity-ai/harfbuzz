#!/usr/bin/env bash
# Regenerates tests/HarfBuzz.Tests/Hinting/*.txt: hinted outlines from swash 0.2.10 (skrifa 0.40.0), built
# with the same crate versions as GPUI's Cargo.lock (Cargo.lock here is that lock pruned to these crates).
# Fonts without TrueType instructions are hinted by skrifa's automatic hinter (Engine::AutoFallback), so the
# autohint-* fixtures cover it (latin, cjk and indic writing systems). Set CARGO_TARGET_DIR to build elsewhere.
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
    local spec="text:$text"
    [[ $text == gids:* ]] && spec=${text#gids:}
    {
        echo "# swash 0.2.10 / skrifa 0.40.0 hinted outlines (scripts/hinting-oracle/generate.sh); do not edit"
        echo "font $font $face"
        for s in $sz; do
            echo "size $s"
            "$oracle" "$root/$font" "$face" "$s" "$spec"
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

# Automatic hinter (glyf fonts without instructions).
ah_sizes="8 11 12 13 16 18 19.5 21 24 26 28 36 48"
u=tests/HarfBuzz.Tests/Fonts/unhinted
r=.references/harfbuzz/test
gen autohint-plex-regular $u/IBMPlexSans-Regular-unhinted.ttf 0 "$latin 456789 mnwxyz ĦŁøÆŒ" "$ah_sizes"
gen autohint-plex-italic $u/IBMPlexSans-Italic-unhinted.ttf 0 "$latin" "9 13 19.5 24"
gen autohint-ikea-latin-hebrew $r/subset/data/fonts/NotoIKEAHebrewLatin-Regular.ttf 0 "$latin שלום עולם אבגדהוזחטיכלמנסעפצקרת ЖизньПривет" "8 12 13 18 19.5 24 26 48"
gen autohint-devanagari $u/NotoSansDevanagari-Regular-unhinted.ttf 0 'नमस्ते दुनिया कखगघङचछजझञटठडढणतथदधनपफबभमयरलवशषसह १२३ Hamburg' "8 13 19.5 24 48"
gen autohint-arabic $u/NotoSansArabic-Regular-unhinted.ttf 0 'ابتثجحخدذرزسشصضطظعغفقكلمنهوي ٠١٢٣ ـ Hamburg' "8 13 19.5 24 48"
gen autohint-nastaliq $r/api/fonts/NotoNastaliqUrdu-Regular.ttf 0 'ابتثجحخدذرزسشصضطظعغفقكلمنهوی ۱۲۳' "13 19.5 26"
gen autohint-oriya $u/NotoSansOriya-Regular-subset.ttf 0 'କଖଗଘଙଚଛଜଝଞଟଠଡଢଣତଥଦଧନପଫବଭମଯରଲଳଵଶଷସହ ୦୧୨ Hamburg' "8 13 19.5 24 48"
gen autohint-tibetan $r/shape/data/in-house/fonts/a02a7f0ad42c2922cb37ad1358c9df4eb81f1bca.ttf 0 'ཀཁགངཅཆཇཉཏཐདནཔཕབམཙཚཛཝཞཟའཡརལཤསཧཨ ༠༡༢' "9 13 19.5 26"
gen autohint-mplus-cjk $r/subset/data/fonts/MPLUS1-Variable.ttf 0 '永中文字体渲染测试一二三国田囗他们你來あいアイ Hamburg 0123' "8 12 13 16 19.5 24 26 48"
gen autohint-cjk-fallback $r/shape/data/text-rendering-tests/fonts/TestCMAP13.ttf 0 gids:0-4 "8 13 24"
