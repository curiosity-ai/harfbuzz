// Test oracle only (never a dependency): native HarfBuzz from .references, for triaging
// differential-test mismatches against the spec version. Build:
//   g++ -O1 -std=c++17 -I.references/harfbuzz/src scripts/hbref.cc .references/harfbuzz/src/harfbuzz.cc -o hbref -lm
// hbref font index unicodes(U+XXXX,...) direction(or -) language(or -) clusterlevel features(comma or -)
// hbref --metrics font index glyph [variations]
#include "hb.h"
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <vector>
static hb_bool_t msg (hb_buffer_t *b, hb_font_t *, const char *m, void *)
{
  if (!getenv ("HBREF_TRACE")) return true;
  unsigned n; hb_glyph_info_t *info = hb_buffer_get_glyph_infos (b, &n);
  fprintf (stderr, "%s:", m);
  for (unsigned i = 0; i < n; i++) fprintf (stderr, " %u#%X", info[i].codepoint, info[i].mask & 7);
  fprintf (stderr, "\n");
  return true;
}
int main (int argc, char **argv)
{
  if ((argc == 5 || argc == 6) && !strcmp (argv[1], "--metrics"))
  {
    hb_face_t *face = hb_face_create (hb_blob_create_from_file (argv[2]), atoi (argv[3]));
    hb_font_t *font = hb_font_create (face);
    if (argc == 6)
    {
      // Optional variations, e.g. wght=700,wdth=80.
      std::vector<hb_variation_t> vars;
      for (char *t = strtok (strdup (argv[5]), ","); t; t = strtok (nullptr, ","))
      { hb_variation_t v; if (hb_variation_from_string (t, -1, &v)) vars.push_back (v); }
      hb_font_set_variations (font, vars.data (), vars.size ());
    }
    unsigned g = atoi (argv[4]);
    hb_position_t hx = 0, hy = 0, vx = 0, vy = 0;
    hb_bool_t ho = hb_font_get_glyph_h_origin (font, g, &hx, &hy);
    hb_bool_t vo = hb_font_get_glyph_v_origin (font, g, &vx, &vy);
    hb_glyph_extents_t e = {};
    hb_bool_t eo = hb_font_get_glyph_extents (font, g, &e);
    printf ("hadv %d vadv %d horigin %d (%d,%d) vorigin %d (%d,%d) extents %d (%d,%d,%d,%d)\n",
      hb_font_get_glyph_h_advance (font, g), hb_font_get_glyph_v_advance (font, g), ho, hx, hy, vo, vx, vy, eo, e.x_bearing, e.y_bearing, e.width, e.height);
    return 0;
  }
  if (argc < 8) { fprintf (stderr, "usage\n"); return 1; }
  hb_blob_t *blob = hb_blob_create_from_file (argv[1]);
  hb_face_t *face = hb_face_create (blob, atoi (argv[2]));
  hb_font_t *font = hb_font_create (face);
  hb_buffer_t *buf = hb_buffer_create ();
  for (char *t = strtok (strdup (argv[3]), ","); t; t = strtok (nullptr, ","))
  { unsigned u = strtoul (t + 2, nullptr, 16); hb_buffer_add (buf, u, hb_buffer_get_length (buf)); }
  hb_buffer_set_content_type (buf, HB_BUFFER_CONTENT_TYPE_UNICODE);
  hb_buffer_set_cluster_level (buf, (hb_buffer_cluster_level_t) atoi (argv[6]));
  hb_buffer_set_flags (buf, HB_BUFFER_FLAG_PRODUCE_UNSAFE_TO_CONCAT);
  if (strcmp (argv[4], "-")) hb_buffer_set_direction (buf, hb_direction_from_string (argv[4], -1));
  if (strcmp (argv[5], "-")) hb_buffer_set_language (buf, hb_language_from_string (argv[5], -1));
  hb_buffer_guess_segment_properties (buf);
  hb_buffer_set_message_func (buf, msg, nullptr, nullptr);
  std::vector<hb_feature_t> feats;
  if (strcmp (argv[7], "-")) { for (char *t = strtok (strdup (argv[7]), ","); t; t = strtok (nullptr, ",")) { hb_feature_t ft; if (hb_feature_from_string (t, -1, &ft)) feats.push_back (ft); } }
  hb_shape (font, buf, feats.data (), feats.size ());
  unsigned n; hb_glyph_info_t *info = hb_buffer_get_glyph_infos (buf, &n); hb_glyph_position_t *pos = hb_buffer_get_glyph_positions (buf, nullptr);
  printf ("[");
  for (unsigned i = 0; i < n; i++)
  {
    if (i) printf ("|");
    printf ("%u=%u", info[i].codepoint, info[i].cluster);
    if (pos[i].x_offset || pos[i].y_offset) printf ("@%d,%d", pos[i].x_offset, pos[i].y_offset);
    printf ("+%d", pos[i].x_advance);
    if (pos[i].y_advance) printf (",%d", pos[i].y_advance);
    unsigned fl = hb_glyph_info_get_glyph_flags (&info[i]);
    if (fl) printf ("#%X", fl);
  }
  printf ("]\n");
}
