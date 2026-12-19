// Dev-time generator for src/HarfBuzz/OT/Shape/ArabicWin1256.Generated.cs: prints the bytes of
// hb-ot-shaper-arabic-win1256.hh's arabic_win1256_gsub_lookups (manifest at offset 0).
//   g++ -std=c++17 -I.references/harfbuzz/src scripts/dump-arabic-win1256.cc -o w1256 && ./w1256
#define TABLE_NAME arabic_win1256_gsub_lookups
#include "hb-ot-shaper-arabic-win1256.hh"
#include <cstdio>
int main () {
  const unsigned char *p = (const unsigned char *) &arabic_win1256_gsub_lookups;
  unsigned n = sizeof (arabic_win1256_gsub_lookups);
  unsigned m = (const unsigned char *) &arabic_win1256_gsub_lookups.manifest - p;
  printf ("%u %u\n", n, m);
  for (unsigned i = 0; i < n; i++) printf ("%u%s", p[i], i + 1 < n ? ", " : "\n");
}
