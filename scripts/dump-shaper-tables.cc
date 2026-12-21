// Dev-time generator input: dumps HarfBuzz's generated per-codepoint shaper tables (Indic/Khmer/Myanmar
// categories and positions, USE categories, Arabic joining types) and its UCD properties so that
// scripts/generate-shaper-tables.py can emit equivalent C# tables. Build against .references/harfbuzz:
//   g++ -O1 -std=c++17 -I.references/harfbuzz/src scripts/dump-shaper-tables.cc -o dump && ./dump > tables.txt
// This program is never part of the C# build.
#include "harfbuzz.cc"
#include <cstdio>

int main ()
{
  hb_unicode_funcs_t *ufuncs = hb_unicode_funcs_get_default ();
  for (unsigned u = 0; u <= 0x10FFFF; u++)
  {
    uint16_t indic = hb_indic_get_categories (u);
    unsigned use = hb_use_get_category (u);
    unsigned jt = joining_type (u);
    unsigned gc = hb_unicode_general_category (ufuncs, u);
    unsigned ccc = hb_unicode_combining_class (ufuncs, u);
    unsigned mirror = hb_unicode_mirroring (ufuncs, u);
    unsigned script = hb_unicode_script (ufuncs, u);
    hb_codepoint_t a = 0, b = 0;
    bool dec = hb_unicode_decompose (ufuncs, u, &a, &b);
    printf ("%X %X %X %X %X %X %X %08X %X %X %X\n", u, indic, use, jt, gc, ccc, mirror, script, dec, a, b);
  }
  return 0;
}
