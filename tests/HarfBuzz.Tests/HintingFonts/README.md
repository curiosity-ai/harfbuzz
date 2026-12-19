Unhinted TrueType fonts for the automatic hinter's oracle tests (`HintingOracleTests`, fixtures written by
`scripts/hinting-oracle/generate.sh`). Subsets made with fontTools' `pyftsubset` (`--no-hinting` drops the
TrueType instructions, so skrifa/swash hint them with the autohinter; `--layout-features=''` keeps only the
nominal glyphs):

- `IBMPlexSans-*-unhinted.ttf`: IBM Plex Sans (../Fonts/ibm-plex-sans), Latin. License: LICENSE-IBMPlexSans.txt (OFL 1.1).
- `NotoSansDevanagari-Regular-unhinted.ttf`, `NotoSansArabic-Regular-unhinted.ttf`: Noto Sans Devanagari / Arabic
  (Debian fonts-noto-core), Basic Latin plus the script's block.
- `NotoSansOriya-Regular-subset.ttf`: Noto Sans Oriya (already unhinted), Basic Latin and Oriya.

The Noto fonts are Copyright 2015-2020 Google Inc. / Google LLC (see their name tables), licensed under the
SIL Open Font License 1.1 (OFL.txt).
