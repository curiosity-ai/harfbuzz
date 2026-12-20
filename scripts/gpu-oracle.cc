// Test oracle only (never a dependency): native hb-gpu from .references, producing the expected
// encodings of tests/HarfBuzz.Tests/Gpu/gpu-oracle.txt. Build (harfbuzz.cc does not include hb-gpu):
//   R=.references/harfbuzz/src
//   g++ -O1 -std=c++17 -I$R scripts/gpu-oracle.cc $R/harfbuzz.cc $R/hb-gpu.cc $R/hb-gpu-draw.cc $R/hb-gpu-paint.cc -o gpu-oracle -lm
// gpu-oracle [--glyphs] root font...   (font paths relative to root; --glyphs prints one line per glyph)
// gpu-oracle --scenarios roboto.ttf     (encoders driven directly: shapes, random cubics, paint sequences)
//
// Each font gets one line per mode: mode;font;glyph count;FNV-1a 64 of every glyph's result, where a
// glyph's result is its encoded length (0xFFFFFFFF for a null blob), its four extents and the bytes.
#include "hb.h"
#include "hb-ot.h"
#include "hb-gpu.h"
#include <cstdio>
#include <cstdint>
#include <cstring>
#include <string>
#include <cmath>

static const unsigned MAX_GLYPHS = 400;
static bool per_glyph = false;

struct fnv_t
{
  uint64_t h = 0xcbf29ce484222325ull;
  void bytes (const void *p, size_t n)
  {
    const uint8_t *b = (const uint8_t *) p;
    for (size_t i = 0; i < n; i++) { h ^= b[i]; h *= 0x100000001b3ull; }
  }
  void u32 (uint32_t v) { uint8_t b[4] = {(uint8_t) v, (uint8_t) (v >> 8), (uint8_t) (v >> 16), (uint8_t) (v >> 24)}; bytes (b, 4); }
};

static void add_result (fnv_t &all, hb_blob_t *blob, const hb_glyph_extents_t &ext,
			const char *mode, const char *font, unsigned gid)
{
  fnv_t one;
  unsigned len = blob ? hb_blob_get_length (blob) : 0xFFFFFFFFu;
  for (fnv_t *f : {&all, &one})
  {
    f->u32 (len);
    f->u32 ((uint32_t) ext.x_bearing); f->u32 ((uint32_t) ext.y_bearing);
    f->u32 ((uint32_t) ext.width); f->u32 ((uint32_t) ext.height);
    if (blob) f->bytes (hb_blob_get_data (blob, nullptr), hb_blob_get_length (blob));
  }
  if (per_glyph)
    printf ("  %s;%s;%u;%d;%016llx\n", mode, font, gid, (int) len, (unsigned long long) one.h);
}

static void run (const char *root, const char *rel)
{
  std::string path = std::string (root) + "/" + rel;
  hb_blob_t *blob = hb_blob_create_from_file_or_fail (path.c_str ());
  if (!blob) return;
  hb_face_t *face = hb_face_create (blob, 0);
  hb_blob_destroy (blob);
  unsigned n = hb_face_get_glyph_count (face);
  if (n > MAX_GLYPHS) n = MAX_GLYPHS;
  bool color = hb_ot_color_has_paint (face) || hb_ot_color_has_layers (face);

  hb_gpu_draw_t *draw = hb_gpu_draw_create_or_fail ();
  hb_gpu_paint_t *paint = hb_gpu_paint_create_or_fail ();

  const char *modes[] = {"draw", "draw128", "drawbold", "paint", "paintpal"};
  for (const char *mode : modes)
  {
    bool is_paint = !strncmp (mode, "paint", 5);
    unsigned count = is_paint && !color ? (n < 16 ? n : 16) : n;
    if (!strcmp (mode, "paintpal") && !color) continue;
    hb_font_t *font = hb_font_create (face);
    if (!strcmp (mode, "draw128")) hb_font_set_scale (font, 128, 128);
    if (!strcmp (mode, "drawbold")) hb_font_set_synthetic_bold (font, 0.02f, 0.01f, false);
    hb_gpu_paint_reset (paint);
    if (!strcmp (mode, "paintpal"))
    {
      hb_gpu_paint_set_palette (paint, 1);
      hb_gpu_paint_set_custom_palette_color (paint, 0, HB_COLOR (0x10, 0x20, 0xF0, 0x80));
    }
    fnv_t all;
    for (unsigned gid = 0; gid < count; gid++)
    {
      hb_glyph_extents_t ext = {0, 0, 0, 0};
      hb_blob_t *b;
      if (is_paint)
      {
	hb_gpu_paint_glyph (paint, font, gid);
	b = hb_gpu_paint_encode (paint, &ext);
      }
      else
      {
	hb_gpu_draw_glyph (draw, font, gid);
	b = hb_gpu_draw_encode (draw, &ext);
      }
      add_result (all, b, ext, mode, rel, gid);
      hb_blob_destroy (b);
    }
    printf ("%s;%s;%u;%016llx\n", mode, rel, count, (unsigned long long) all.h);
    hb_font_destroy (font);
  }

  hb_gpu_paint_destroy (paint);
  hb_gpu_draw_destroy (draw);
  hb_face_destroy (face);
}


/* ---- Scenarios: the encoders driven through their callbacks, as GpuScenarioTests does. ---- */

static uint32_t lcg_state = 1;
static float rnd (float lo, float hi)
{
  lcg_state = lcg_state * 1664525u + 1013904223u;
  return lo + (hi - lo) * (float) ((lcg_state >> 8) & 0xFFFF) / 65535.f;
}

static void scenario_line (const char *name, hb_blob_t *blob, const hb_glyph_extents_t &ext)
{
  fnv_t f;
  unsigned len = blob ? hb_blob_get_length (blob) : 0xFFFFFFFFu;
  f.u32 (len);
  f.u32 ((uint32_t) ext.x_bearing); f.u32 ((uint32_t) ext.y_bearing);
  f.u32 ((uint32_t) ext.width); f.u32 ((uint32_t) ext.height);
  if (blob) f.bytes (hb_blob_get_data (blob, nullptr), hb_blob_get_length (blob));
  printf ("scenario;%s;%d;%016llx\n", name, (int) len, (unsigned long long) f.h);
}

static unsigned two_stops (hb_color_line_t *, void *, unsigned start, unsigned *count,
			   hb_color_stop_t *stops, void *)
{
  static const hb_color_stop_t all[3] = {
    { 0.75f, 0, HB_COLOR (255, 0, 0, 255) },
    { 0.25f, 1, HB_COLOR (0, 0, 0, 128) },
    { 0.5f, 0, HB_COLOR (0, 200, 100, 30) },
  };
  if (count)
  {
    unsigned n = 0;
    for (unsigned i = start; i < 3 && n < *count; i++)
      stops[n++] = all[i];
    *count = n;
  }
  return 3;
}
static hb_paint_extend_t reflect (hb_color_line_t *, void *, void *) { return HB_PAINT_EXTEND_REFLECT; }

static void scenarios (const char *roboto)
{
  hb_gpu_draw_t *draw = hb_gpu_draw_create_or_fail ();
  hb_draw_funcs_t *df = hb_gpu_draw_get_funcs (draw);
  hb_glyph_extents_t ext;
  hb_blob_t *b;
  hb_draw_state_t st = HB_DRAW_STATE_DEFAULT;

  hb_gpu_draw_set_scale (draw, 1000, 1000);
  hb_draw_line (df, draw, &st, 10.f, 10.f, 4.f, 50.f, 30.f, 2.f, HB_DRAW_LINE_CAP_BUTT);
  b = hb_gpu_draw_encode (draw, &ext); scenario_line ("line", b, ext); hb_blob_destroy (b);
  hb_draw_line (df, draw, &st, 10.f, 10.f, 4.f, 50.f, 10.f, NAN, HB_DRAW_LINE_CAP_SQUARE);
  b = hb_gpu_draw_encode (draw, &ext); scenario_line ("line-square", b, ext); hb_blob_destroy (b);
  hb_draw_rectangle (df, draw, &st, 0.f, 0.f, 20.f, 10.f, NAN);
  b = hb_gpu_draw_encode (draw, &ext); scenario_line ("rect", b, ext); hb_blob_destroy (b);
  hb_draw_rectangle (df, draw, &st, 0.f, 0.f, 20.f, 10.f, 2.f);
  b = hb_gpu_draw_encode (draw, &ext); scenario_line ("rect-stroke", b, ext); hb_blob_destroy (b);
  hb_draw_circle (df, draw, &st, 50.f, 50.f, 25.f, NAN);
  b = hb_gpu_draw_encode (draw, &ext); scenario_line ("circle", b, ext); hb_blob_destroy (b);
  hb_draw_circle (df, draw, &st, 50.f, 50.f, 25.f, 2.f);
  b = hb_gpu_draw_encode (draw, &ext); scenario_line ("circle-stroke", b, ext); hb_blob_destroy (b);
  hb_draw_circle (df, draw, &st, 0.3f, -7.1f, 1234.5f, 3.f);
  b = hb_gpu_draw_encode (draw, &ext); scenario_line ("circle-big", b, ext); hb_blob_destroy (b);

  /* Random cubic and quadratic contours. */
  for (unsigned i = 0; i < 300; i++)
  {
    float r = i < 100 ? 50.f : i < 200 ? 1000.f : 7000.f;
    unsigned segs = 1 + i % 7;
    st = HB_DRAW_STATE_DEFAULT;
    /* Random numbers drawn in order into locals: argument evaluation order is unspecified. */
    float v[6];
    v[0] = rnd (-r, r); v[1] = rnd (-r, r);
    hb_draw_move_to (df, draw, &st, v[0], v[1]);
    for (unsigned k = 0; k < segs; k++)
    {
      for (unsigned j = 0; j < 6; j++) v[j] = rnd (-r, r);
      switch ((i + k) % 3)
      {
      case 0: hb_draw_cubic_to (df, draw, &st, v[0], v[1], v[2], v[3], v[4], v[5]); break;
      case 1: hb_draw_quadratic_to (df, draw, &st, v[0], v[1], v[2], v[3]); break;
      default: hb_draw_line_to (df, draw, &st, v[0], v[1]); break;
      }
    }
    hb_draw_close_path (df, draw, &st);
    char name[32]; snprintf (name, sizeof name, "random-%u", i);
    b = hb_gpu_draw_encode (draw, &ext); scenario_line (name, b, ext); hb_blob_destroy (b);
  }

  /* Paint sequences. */
  hb_face_t *face = hb_face_create (hb_blob_create_from_file (roboto), 0);
  hb_font_t *font = hb_font_create (face);
  hb_codepoint_t a, bgl;
  hb_font_get_nominal_glyph (font, 'a', &a);
  hb_font_get_nominal_glyph (font, 'b', &bgl);
  hb_gpu_paint_t *p = hb_gpu_paint_create_or_fail ();
  hb_paint_funcs_t *pf = hb_gpu_paint_get_funcs (p);
  hb_color_line_t cl = {};
  cl.get_color_stops = two_stops;
  cl.get_extend = reflect;
  hb_gpu_paint_set_scale (p, 1000, 1000);

  /* Transformed glyph clips, every gradient, groups. */
  hb_paint_push_group (pf, p);
  hb_paint_push_transform (pf, p, 0.8f, 0.3f, -0.2f, 1.1f, 15.5f, -20.25f);
  hb_paint_push_clip_glyph (pf, p, a, font);
  hb_paint_color (pf, p, true, HB_COLOR (10, 20, 30, 200));
  hb_paint_push_transform (pf, p, 1.5f, 0.f, 0.f, 0.5f, 3.f, 4.f);
  hb_paint_linear_gradient (pf, p, &cl, 10.f, 20.f, 300.f, 40.f, 50.f, 400.f);
  hb_paint_radial_gradient (pf, p, &cl, 100.f, 100.f, 10.f, 200.f, 150.f, 300.f);
  hb_paint_sweep_gradient (pf, p, &cl, 250.f, 250.f, 0.3f, 4.5f);
  hb_paint_pop_transform (pf, p);
  hb_paint_push_clip_glyph (pf, p, bgl, font);
  hb_paint_push_group (pf, p);
  hb_paint_color (pf, p, false, HB_COLOR (200, 100, 50, 255));
  hb_paint_pop_group (pf, p, HB_PAINT_COMPOSITE_MODE_MULTIPLY);
  hb_paint_pop_clip (pf, p);
  hb_paint_pop_clip (pf, p);
  hb_paint_pop_transform (pf, p);
  hb_paint_pop_group (pf, p, HB_PAINT_COMPOSITE_MODE_XOR);
  b = hb_gpu_paint_encode (p, &ext); scenario_line ("paint-mixed", b, ext); hb_blob_destroy (b);

  /* A clip path, a rectangle-only layer, and a layer under a path clip and a glyph clip. */
  void *dd = nullptr;
  hb_draw_funcs_t *pdf = hb_paint_push_clip_path_start (pf, p, &dd);
  st = HB_DRAW_STATE_DEFAULT;
  hb_draw_circle (pdf, dd, &st, 300.f, 300.f, 200.f, NAN);
  hb_paint_push_clip_path_end (pf, p);
  hb_paint_push_clip_glyph (pf, p, a, font);
  hb_paint_color (pf, p, false, HB_COLOR (1, 2, 3, 4));
  hb_paint_pop_clip (pf, p);
  hb_paint_linear_gradient (pf, p, &cl, 0.f, 0.f, 100.f, 0.f, 0.f, 100.f);
  hb_paint_pop_clip (pf, p);
  hb_paint_push_transform (pf, p, 2.f, 0.f, 0.f, 2.f, 0.f, 0.f);
  hb_paint_push_clip_rectangle (pf, p, -50.f, -60.f, 70.f, 80.f);
  hb_paint_radial_gradient (pf, p, &cl, 0.f, 0.f, 5.f, 10.f, 10.f, 50.f);
  hb_paint_pop_clip (pf, p);
  hb_paint_pop_transform (pf, p);
  b = hb_gpu_paint_encode (p, &ext); scenario_line ("paint-paths", b, ext); hb_blob_destroy (b);

  /* Glyph painted through hb_gpu_paint_glyph under a custom palette (monochrome fallback). */
  hb_gpu_paint_set_custom_palette_color (p, 0, HB_COLOR (9, 9, 9, 9));
  hb_gpu_paint_glyph (p, font, a);
  b = hb_gpu_paint_encode (p, &ext); scenario_line ("paint-glyph", b, ext); hb_blob_destroy (b);

  hb_gpu_paint_destroy (p);
  hb_font_destroy (font);
  hb_face_destroy (face);
  hb_gpu_draw_destroy (draw);
}

int main (int argc, char **argv)
{
  if (argc == 3 && !strcmp (argv[1], "--scenarios")) { scenarios (argv[2]); return 0; }
  int i = 1;
  if (i < argc && !strcmp (argv[i], "--glyphs")) { per_glyph = true; i++; }
  if (i >= argc) { fprintf (stderr, "usage: gpu-oracle [--glyphs] root font...\n"); return 1; }
  const char *root = argv[i++];
  for (; i < argc; i++)
    run (root, argv[i]);
  return 0;
}
