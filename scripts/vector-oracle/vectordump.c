/* Oracle for tests/HarfBuzz.Tests/HbVector/VectorReferenceTests.cs: draws and paints every glyph
 * of a font to SVG and PDF with hb-vector and prints a hash of each document.
 * vectordump font size maxglyphs */
#include <hb.h>
#include <hb-ot.h>
#include <hb-vector.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <zlib.h>

static unsigned long long fnv (const unsigned char *p, size_t n, unsigned long long h)
{ for (size_t i = 0; i < n; i++) { h ^= p[i]; h *= 1099511628211ULL; } return h; }

static int deflated (const char *p, unsigned n)
{
  static const char key[] = "/Filter /FlateDecode\n/Length";
  size_t k = sizeof key - 1;
  for (unsigned i = 0; i + k <= n; i++) if (!memcmp (p + i, key, k)) return 1;
  return 0;
}

/* A deflated image stream (zlib's bytes differ from the managed deflater's): hash the inflated
 * data in place of the stream and its /Length, and stop at the xref table, whose offsets move. */
static unsigned long long canonical_hash (const char *p, unsigned n)
{
  static const char key[] = "/Filter /FlateDecode\n/Length ";
  static const char kw[] = " >>\nstream\n";
  size_t k = sizeof key - 1;
  unsigned long long h = 1469598103934665603ULL;
  unsigned end = n;
  for (unsigned i = n; i-- > 0;) if (i + 6 <= n && !memcmp (p + i, "\nxref\n", 6)) { end = i; break; }
  unsigned pos = 0;
  while (pos < end)
  {
    unsigned i = pos;
    while (i + k <= end && memcmp (p + i, key, k)) i++;
    if (i + k > end) break;
    h = fnv ((const unsigned char *) p + pos, i + k - pos, h);
    unsigned j = i + k; unsigned long len = strtoul (p + j, NULL, 10);
    while (p[j] >= '0' && p[j] <= '9') j++;
    h = fnv ((const unsigned char *) p + j, sizeof kw - 1, h);
    j += sizeof kw - 1;
    uLongf out_len = 64u << 20; unsigned char *out = malloc (out_len);
    if (uncompress (out, &out_len, (const unsigned char *) p + j, len) != Z_OK) out_len = 0;
    h = fnv (out, out_len, h);
    free (out);
    pos = j + len;
  }
  return fnv ((const unsigned char *) p + pos, end - pos, h);
}

static void dump (const char *tag, unsigned gid, int ok, hb_blob_t *blob, long long budget)
{
  unsigned n = 0; const char *p = blob ? hb_blob_get_data (blob, &n) : NULL;
  int z = p ? deflated (p, n) : 0;
  unsigned long long h = z ? canonical_hash (p, n) : fnv ((const unsigned char *) p, n, 1469598103934665603ULL);
  if (z) printf ("%s;%u;%d;z;%016llx;%lld\n", tag, gid, ok, h, budget);
  else printf ("%s;%u;%d;%u;%016llx;%lld\n", tag, gid, ok, n, h, budget);
}

int main (int argc, char **argv)
{
  hb_blob_t *blob = hb_blob_create_from_file (argv[1]);
  hb_face_t *face = hb_face_create (blob, 0);
  hb_font_t *font = hb_font_create (face);
  int size = atoi (argv[2]);
  unsigned maxg = argc > 3 ? atoi (argv[3]) : 400;
  hb_font_set_scale (font, size * 64, size * 64);
  unsigned n = hb_face_get_glyph_count (face);
  if (n > maxg) n = maxg;
  for (int fmt = 0; fmt < 2; fmt++)
  {
    hb_vector_format_t f = fmt ? HB_VECTOR_FORMAT_PDF : HB_VECTOR_FORMAT_SVG;
    hb_vector_draw_t *d = hb_vector_draw_create_or_fail (f);
    hb_vector_paint_t *p = hb_vector_paint_create_or_fail (f);
    for (int variant = 0; variant < 2; variant++)
    for (unsigned g = 0; g < n; g++)
    {
      float t[6] = {1, 0, 0, 1, 0, 0};
      if (variant) { t[0] = 0.9f; t[1] = 0.3f; t[2] = -0.2f; t[3] = 1.1f; t[4] = 5.5f * 64; t[5] = -3.25f * 64; }
      hb_vector_extents_mode_t mode = variant ? HB_VECTOR_EXTENTS_MODE_EXPAND : HB_VECTOR_EXTENTS_MODE_NONE;
      char tag[16];
      hb_glyph_extents_t ge; int has = hb_font_get_glyph_extents (font, g, &ge);

      hb_vector_draw_set_scale_factor (d, 64, 64);
      hb_vector_draw_set_transform (d, t[0], t[1], t[2], t[3], t[4], t[5]);
      hb_vector_draw_set_precision (d, variant ? 3 : 2);
      hb_vector_draw_set_background (d, variant ? HB_COLOR (0x10, 0x20, 0x30, 0x40) : HB_COLOR (0, 0, 0, 0));
      if (!variant)
      {
        if (has) hb_vector_draw_set_glyph_extents (d, &ge);
        else { hb_vector_extents_t ex = {-4, -4, 8, 8}; hb_vector_draw_set_extents (d, &ex); }
      }
      int ok = hb_vector_draw_glyph_or_fail (d, font, g, mode);
      long long rem = hb_draw_get_budget_remaining (hb_vector_draw_get_funcs (d), d);
      snprintf (tag, sizeof tag, "%cd%d", fmt ? 'p' : 's', variant);
      hb_blob_t *b = hb_vector_draw_render (d);
      dump (tag, g, ok, b, rem);
      hb_blob_destroy (b);
      hb_vector_draw_clear (d);

      hb_vector_paint_set_scale_factor (p, 64, 64);
      hb_vector_paint_set_transform (p, t[0], t[1], t[2], t[3], t[4], t[5]);
      hb_vector_paint_set_precision (p, variant ? 3 : 2);
      hb_vector_paint_set_foreground (p, variant ? HB_COLOR (0x80, 0x40, 0x20, 0xC0) : HB_COLOR (0, 0, 0, 255));
      hb_vector_paint_set_background (p, variant ? HB_COLOR (0x10, 0x20, 0x30, 0x40) : HB_COLOR (0, 0, 0, 0));
      if (!variant)
      {
        if (has) hb_vector_paint_set_glyph_extents (p, &ge);
        else { hb_vector_extents_t ex = {-4, -4, 8, 8}; hb_vector_paint_set_extents (p, &ex); }
      }
      ok = hb_vector_paint_glyph_or_fail (p, font, g, mode);
      rem = hb_paint_get_budget_remaining (hb_vector_paint_get_funcs (p), p);
      snprintf (tag, sizeof tag, "%cp%d", fmt ? 'p' : 's', variant);
      b = hb_vector_paint_render (p);
      dump (tag, g, ok, b, rem);
      hb_blob_destroy (b);
      hb_vector_paint_clear (p);
    }
    hb_vector_draw_destroy (d);
    hb_vector_paint_destroy (p);
  }
  return 0;
}
