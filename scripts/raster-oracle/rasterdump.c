#include <hb.h>
#include <hb-ot.h>
#include <hb-raster.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static unsigned long long fnv (const unsigned char *p, size_t n, unsigned long long h)
{ for (size_t i = 0; i < n; i++) { h ^= p[i]; h *= 1099511628211ULL; } return h; }

static void dump (const char *tag, unsigned gid, int ok, hb_raster_image_t *img, long long budget)
{
  if (!img) { printf ("%s;%u;%d;null;%lld\n", tag, gid, ok, budget); return; }
  hb_raster_extents_t e; hb_raster_image_get_extents (img, &e);
  unsigned bpp = hb_raster_image_get_format (img) == HB_RASTER_FORMAT_BGRA32 ? 4 : 1;
  const unsigned char *buf = hb_raster_image_get_buffer (img);
  unsigned long long h = 1469598103934665603ULL;
  for (unsigned y = 0; y < e.height; y++) h = fnv (buf + (size_t) y * e.stride, (size_t) e.width * bpp, h);
  printf ("%s;%u;%d;%d %d %u %u %u;%016llx;%lld\n", tag, gid, ok, e.x_origin, e.y_origin, e.width, e.height, e.stride, h, budget);
}

int main (int argc, char **argv)
{
  /* rasterdump font size maxglyphs */
  hb_blob_t *blob = hb_blob_create_from_file (argv[1]);
  hb_face_t *face = hb_face_create (blob, 0);
  hb_font_t *font = hb_font_create (face);
  int size = atoi (argv[2]);
  unsigned maxg = argc > 3 ? atoi (argv[3]) : 400;
  hb_font_set_scale (font, size * 64, size * 64);
  unsigned n = hb_face_get_glyph_count (face);
  if (n > maxg) n = maxg;
  hb_raster_draw_t *d = hb_raster_draw_create_or_fail ();
  hb_raster_paint_t *p = hb_raster_paint_create_or_fail ();
  for (int variant = 0; variant < 2; variant++)
  for (unsigned g = 0; g < n; g++)
  {
    float t[6] = {1, 0, 0, 1, 0, 0};
    if (variant) { t[0] = 0.9f; t[1] = 0.3f; t[2] = -0.2f; t[3] = 1.1f; t[4] = 5.5f * 64; t[5] = -3.25f * 64; }
    char tag[16];
    hb_glyph_extents_t ge; int has = hb_font_get_glyph_extents (font, g, &ge);
    hb_raster_draw_set_scale_factor (d, 64, 64);
    hb_raster_draw_set_transform (d, t[0], t[1], t[2], t[3], t[4], t[5]);
    if (has) hb_raster_draw_set_glyph_extents (d, &ge);
    int ok = hb_raster_draw_glyph_or_fail (d, font, g);
    long long rem = hb_draw_get_budget_remaining (hb_raster_draw_get_funcs (d), d);
    snprintf (tag, sizeof tag, "d%d", variant);
    hb_raster_image_t *img = hb_raster_draw_render (d);
    dump (tag, g, ok, img, rem);
    hb_raster_draw_recycle_image (d, img);

    hb_raster_paint_set_scale_factor (p, 64, 64);
    hb_raster_paint_set_transform (p, t[0], t[1], t[2], t[3], t[4], t[5]);
    hb_raster_paint_set_foreground (p, HB_COLOR (0x80, 0x40, 0x20, 0xC0));
    if (has) hb_raster_paint_set_glyph_extents (p, &ge);
    else { hb_raster_extents_t ex = {-4, -4, 8, 8, 0}; hb_raster_paint_set_extents (p, &ex); }
    ok = 1; hb_raster_paint_glyph (p, font, g);
    rem = hb_paint_get_budget_remaining (hb_raster_paint_get_funcs (p), p);
    snprintf (tag, sizeof tag, "p%d", variant);
    img = hb_raster_paint_render (p);
    dump (tag, g, ok, img, rem);
    hb_raster_paint_recycle_image (p, img);
  }
  return 0;
}
