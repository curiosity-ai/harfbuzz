/* Prints FreeType's hinted outlines in the fixture format of HintingOracleTests, for GlyphHinter.Mode.
 * usage: freetype-oracle <font> <face-index> light|mono <ppem> <text:abc | gids:a-b,c>
 * `g <gid>` and the verbs (M L Q C Z) with points in 1/64 pixel, y up; then `a <gid> <hinted advance in 1/64 pixel>`. */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ft2build.h>
#include FT_FREETYPE_H
#include FT_FONT_FORMATS_H
#include FT_OUTLINE_H

/* FreeType closes a contour that ends on a curve point with a line to its start; `Z` stands for that line. */
typedef struct { int open, pending; FT_Vector start, line; } Path;

static void flush_line(Path *p)
{
    if (p->pending) printf(" L %ld %ld", p->line.x, p->line.y);
    p->pending = 0;
}

static void close_path(Path *p)
{
    if (p->pending && p->line.x == p->start.x && p->line.y == p->start.y) p->pending = 0;
    flush_line(p);
    if (p->open) printf(" Z");
    p->open = 0;
}

static int move_to(const FT_Vector *a, void *u)
{
    Path *p = u;
    close_path(p);
    p->open = 1;
    p->start = *a;
    printf(" M %ld %ld", a->x, a->y);
    return 0;
}

static int line_to(const FT_Vector *a, void *u) 
{
    Path *p = u;
    flush_line(p);
    p->pending = 1;
    p->line = *a;
    return 0;
}

static int conic_to(const FT_Vector *a, const FT_Vector *b, void *u)
{
    flush_line(u);
    printf(" Q %ld %ld %ld %ld", a->x, a->y, b->x, b->y);
    return 0;
}

static int cubic_to(const FT_Vector *a, const FT_Vector *b, const FT_Vector *c, void *u)
{
    flush_line(u);
    printf(" C %ld %ld %ld %ld %ld %ld", a->x, a->y, b->x, b->y, c->x, c->y);
    return 0;
}

static void check(FT_Error e, const char *what)
{
    if (e) { fprintf(stderr, "%s: FreeType error %d\n", what, e); exit(1); }
}

static void glyph(FT_Face face, FT_UInt gid, FT_Int32 flags)
{
    static const FT_Outline_Funcs funcs = { move_to, line_to, conic_to, cubic_to, 0, 0 };
    Path p = { 0 };
    check(FT_Load_Glyph(face, gid, flags), "load");
    printf("g %u", gid);
    check(FT_Outline_Decompose(&face->glyph->outline, &funcs, &p), "decompose");
    close_path(&p);
    printf("\n");
    if (!strcmp(FT_Get_Font_Format(face), "TrueType")) printf("a %u %ld\n", gid, face->glyph->metrics.horiAdvance);
}

int main(int argc, char **argv)
{
    FT_Library lib;
    FT_Face face;
    if (argc != 6) { fprintf(stderr, "usage: freetype-oracle font index light|mono ppem text:...|gids:...\n"); return 2; }
    check(FT_Init_FreeType(&lib), "init");
    check(FT_New_Face(lib, argv[1], atoi(argv[2]), &face), argv[1]);
    check(FT_Set_Char_Size(face, 0, (FT_F26Dot6)(atof(argv[4]) * 64), 72, 72), "size");
    FT_Int32 flags = FT_LOAD_NO_BITMAP | (strcmp(argv[3], "mono") ? FT_LOAD_TARGET_LIGHT : FT_LOAD_TARGET_MONO);
    char *s = argv[5] + 5;
    if (!strncmp(argv[5], "gids:", 5)) {
        for (char *t = strtok(s, ","); t; t = strtok(NULL, ",")) {
            char *dash = strchr(t, '-');
            int a = atoi(t), b = dash ? atoi(dash + 1) : a;
            for (; a <= b; a++) glyph(face, a, flags);
        }
        return 0;
    }
    while (*s) {
        unsigned char c = *s++;
        FT_ULong u = c;
        int n = c >= 0xF0 ? 3 : c >= 0xE0 ? 2 : c >= 0xC0 ? 1 : 0;
        if (n) u = c & (0x3F >> n);
        while (n--) u = u << 6 | (*s++ & 0x3F);
        glyph(face, FT_Get_Char_Index(face, u), flags);
    }
    return 0;
}
