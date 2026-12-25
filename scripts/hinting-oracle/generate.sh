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
# The same oracle built with skrifa's autohint_shaping feature (shaping/Cargo.toml), for the autohint-shaping-*
# fixtures (GlyphHinter.AutohintShaping = BestEffort); GPUI's swash build has the feature off.
(cd "$here/shaping" && cargo build --release --offline --quiet)
shaping_oracle="${CARGO_TARGET_DIR:-$here/shaping/target}/release/hinting-oracle-shaping"
shaping=0
latin='Hamburgefonstiv HO0123.,!?@&(/éÅßﬁ'
sizes="8 13 19.5 26 48"

# name font(relative to the repository root) face glyphs(text, or gids:a-b,c) [sizes] [oracle options: --var tag=v,... --color]
# A `var tag=v,...` line tells the test to draw WithVariations at those design-space values; the oracle's
# `coords` lines are swash's normalized coordinates for them (GPUI's normalized_coords), which the hinter must match.
gen() {
    local name=$1 font=$2 face=$3 glyphs=$4 sz=${5:-$sizes}
    shift 5 2>/dev/null || shift $#
    local spec="text:$glyphs"
    [[ $glyphs == gids:* ]] && spec=${glyphs#gids:}
    local file="$out/$name.txt"
    {
        echo "# swash 0.2.10 / skrifa 0.40.0 hinted outlines (scripts/hinting-oracle/generate.sh); do not edit"
        echo "font $font $face"
        [[ $shaping == 1 ]] && echo "shaping"
        local a=("$@")
        for ((k = 0; k < ${#a[@]}; k++)); do
            [[ ${a[k]} == --var ]] && echo "var ${a[k+1]}"
            [[ ${a[k]} == --color ]] && echo "color"
        done
        for s in $sz; do
            echo "size $s"
            "$oracle" "$root/$font" "$face" "$s" "$spec" "$@"
        done
    } > "$file"
    echo "wrote $file"
}

# gen with the autohint_shaping oracle; the fixture's `shaping` line makes the test hint in that mode.
gen_shaping() {
    local saved=$oracle
    oracle=$shaping_oracle shaping=1
    gen "$@"
    oracle=$saved shaping=0
}

gen plex-regular tests/HarfBuzz.Tests/Fonts/ibm-plex-sans/IBMPlexSans-Regular.ttf 0 "$latin"
gen plex-italic tests/HarfBuzz.Tests/Fonts/ibm-plex-sans/IBMPlexSans-Italic.ttf 0 "$latin" "11 19.5"
gen lilex-regular tests/HarfBuzz.Tests/Fonts/lilex/Lilex-Regular.ttf 0 "$latin"
gen lilex-bold tests/HarfBuzz.Tests/Fonts/lilex/Lilex-Bold.ttf 0 "$latin" "11 19.5"
# GPUI's bundled Noto Sans Devanagari 2.007 (ttfautohint 1.8.4 instructions, interpreter): the text_scripts sample's
# glyphs (conjuncts and matras by id) and the consonants at GPUI's 20 px (1x) and 30 px (1.5x).
gen tt-devanagari tests/HarfBuzz.Tests/HintingFonts/NotoSansDevanagari-Regular-hinted-subset.ttf 0 gids:31,40,56-88,256,490,545 "13 19.5 20 30"
gen inter-cff tests/HarfBuzz.Tests/Fonts/inter/Inter-Regular-subset.otf 0 "$latin"
gen source-han-cid .references/harfbuzz/test/subset/data/fonts/SourceHanSans-Regular_subset.otf 0 '永中文字体渲染测试一二三国あいアイ의한' "9 13 19.5 26"

# Implied seac (endchar with accent/base codes) in CFF: Latin and CID-keyed (fails like skrifa: no charset).
t=.references/harfbuzz/test
gen cff1-seac $t/api/fonts/cff1_seac.otf 0 gids:0-6 "8 13 19.5 26 48"
gen cff1-seac-cid $t/api/fonts/cff1_cid_seac.otf 0 gids:0-6 "13 26"
gen cff-three $t/shape/data/text-rendering-tests/fonts/TestCFFThree.otf 0 gids:0-6 "11 19.5"

# Variation instances (gvar deltas before interpretation, cvar, HVAR phantom rounding, avar), drawn at
# GPUI-style normalized coordinates (--var); wght=400 is the default location (no deltas).
tr=$t/shape/data/text-rendering-tests/fonts
gen selawik-var-700 $tr/Selawik-variable.ttf 0 "$latin" "8 13 19.5 26" --var wght=700
gen selawik-var-350-opsz $tr/Selawik-variable.ttf 0 "$latin" "11 19.5" --var wght=350,opsz=60
gen selawik-var-400 $tr/Selawik-variable.ttf 0 "$latin" "13" --var wght=400
gen roboto-var-wdth $t/subset/data/fonts/Roboto-Variable.ttf 0 "$latin" "9 13 19.5 26" --var wght=650,wdth=80
gen comfortaa-var $t/subset/data/fonts/Comfortaa-Regular-new.ttf 0 "$latin" "10 13 19.5" --var wght=567.5
gen cvar-gvar-one $tr/TestCVARGVAROne.ttf 0 gids:0-4 "12 20 33" --var wght=150,wdth=80,opsz=40
gen cvar-gvar-two $tr/TestCVARGVARTwo.ttf 0 gids:0-4 "12 20 33" --var wght=60,opsz=72

# CFF2 (blend and vsindex in charstrings and Private DICTs), at the default location and at instances;
# cff2-large-store has 60 axes, of which swash normalizes the first 32.
af=$t/api/fonts
gen cff2-adobe-vf-default $t/subset/data/fonts/AdobeVFPrototype.otf 0 "$latin" "8 13 19.5 26"
gen cff2-adobe-vf $t/subset/data/fonts/AdobeVFPrototype.otf 0 "$latin" "8 13 19.5 26" --var wght=700,CNTR=50
gen cff2-adobe-vsindex $af/AdobeVFPrototype_vsindex.otf 0 gids:0-3 "11 19.5" --var wght=300,CNTR=100
gen cff2-testvf $af/TestCFF2VF.otf 0 gids:0-4 "12 20" --var wght=750
gen cff2-large-store $af/cff2-large-store.otf 0 gids:0-200 "13" --var wght=1,X010=0.7,X040=0.5
gen cff2-private-blends $af/cff2_long_private_blends.otf 0 gids:0-2 "13 26" --var wght=800
gen cff2-blend-groups $af/cff2-private-blend-groups.otf 0 gids:0-1 "13 26" --var wght=0.6
gen cff2-rounding $af/cff2-rounding.otf 0 gids:0-24 "11 17" --var wght=555,slnt=-6
gen cff2-noto-cjk-vf $t/shape/data/in-house/fonts/NotoSansCJK-VF.abc.otf 0 gids:0-3 "13 26" --var wght=500

# COLRv0 glyphs as GPUI draws emoji (Render with Source::ColorOutline(0) and hint(true)): hinted layers,
# swash's image placement and blit. Fonts with TrueType instructions (the interpreter path).
gen colr-twemoji $af/TwemojiMozilla.subset.ttf 0 gids:0-6 "13 19.5 32" --color --color-image 0,0
gen colr-chromacheck $af/chromacheck-colr.ttf 0 gids:0-1 "16 26" --color --color-image 0,0
gen colr-bungee $t/subset/data/fonts/BungeeColor-Regular.ttf 0 "$latin" "13 19.5" --color --color-image 0,0

# Automatic hinter (glyf fonts without instructions).
ah_sizes="8 11 12 13 16 18 19.5 21 24 26 28 36 48"
u=tests/HarfBuzz.Tests/HintingFonts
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

# The automatic hinter at variation instances (outlines and style metrics varied), and autohinted COLRv0 layers.
gen autohint-mplus-var $r/subset/data/fonts/MPLUS1-Variable.ttf 0 '永中文字国あいアイ Hamburgefonstiv 0123' "9 13 19.5 26" --var wght=650
# Best-effort autohint shaping: GSUB outputs take the styles of their scripts and features (every glyph of Plex).
gen_shaping autohint-shaping-plex-regular $u/IBMPlexSans-Regular-unhinted.ttf 0 gids:0-414 "13 19.5"
gen_shaping autohint-shaping-plex-italic $u/IBMPlexSans-Italic-unhinted.ttf 0 gids:0-194 "13"
gen colr-autohint-table $r/subset/data/fonts/colr-table.ttf 0 gids:0-60 "13 19.5" --color --color-image 0,0
gen colr-autohint-rocher $r/api/fonts/RocherColorGX.abc.ttf 0 gids:0-19 "16 26" --var BVEL=30,SHDW=60 --color --color-image 0,0

# GlyphHinter.Mode = Light and Mono against FreeType itself (freetype.c; written with 2.13.2). FreeType must be built without
# HarfBuzz, as distributions do (its autohinter then maps characters through the cmap, AutohintShaping.Nominal).
"$here/generate-freetype.sh"
