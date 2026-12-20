// Test oracle only: prints a glyph outline with every coordinate as its float bits, for bit-exact comparisons with
// `HbShape --debug-drawbits FONT GLYPH [normalized coords]`. Build against a shared library of .references/harfbuzz:
//   g++ -O1 -I.references/harfbuzz/src scripts/drawbits.cc -L DIR -l:libharfbuzz.so -o drawbits
// drawbits FONT GLYPH [normalized coords...]
#include "hb.h"
#include <cstdio>
#include <cstdlib>
#include <cstring>
static unsigned B (float f) { unsigned u; memcpy (&u, &f, 4); return u; }
static void mv (hb_draw_funcs_t *, void *, hb_draw_state_t *, float x, float y, void *) { printf ("M %08x %08x\n", B (x), B (y)); }
static void ln (hb_draw_funcs_t *, void *, hb_draw_state_t *, float x, float y, void *) { printf ("L %08x %08x\n", B (x), B (y)); }
static void qd (hb_draw_funcs_t *, void *, hb_draw_state_t *, float cx, float cy, float x, float y, void *) { printf ("Q %08x %08x %08x %08x\n", B (cx), B (cy), B (x), B (y)); }
static void cu (hb_draw_funcs_t *, void *, hb_draw_state_t *, float ax, float ay, float bx, float by, float x, float y, void *) { printf ("C %08x %08x %08x %08x %08x %08x\n", B (ax), B (ay), B (bx), B (by), B (x), B (y)); }
static void cl (hb_draw_funcs_t *, void *, hb_draw_state_t *, void *) { printf ("Z\n"); }
int main (int argc, char **argv)
{
  hb_font_t *font = hb_font_create (hb_face_create (hb_blob_create_from_file (argv[1]), 0));
  int coords[64]; int n = 0; for (int i = 3; i < argc && n < 64; i++) coords[n++] = atoi (argv[i]);
  if (n) hb_font_set_var_coords_normalized (font, coords, n);
  hb_draw_funcs_t *f = hb_draw_funcs_create ();
  hb_draw_funcs_set_move_to_func (f, mv, 0, 0); hb_draw_funcs_set_line_to_func (f, ln, 0, 0);
  hb_draw_funcs_set_quadratic_to_func (f, qd, 0, 0); hb_draw_funcs_set_cubic_to_func (f, cu, 0, 0);
  hb_draw_funcs_set_close_path_func (f, cl, 0, 0);
  hb_font_draw_glyph (font, atoi (argv[2]), f, nullptr);
}
