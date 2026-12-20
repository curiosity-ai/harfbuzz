# Mirror test/shape/data/<suite> with every TrueType font's glyphs moved past 65535: N empty glyphs are
# inserted after .notdef, then the font is converted to the beyond-64k tables (fontTools ttLib.beyond64k).
import sys, os, shutil
from multiprocessing import Pool
from fontTools.ttLib import TTFont, newTable
from fontTools.ttLib import beyond64k
from fontTools.ttLib.tables._g_l_y_f import Glyph
from fontTools.ttLib.tables._c_m_a_p import cmap_format_12
N = 65536

def shift(sp, dp):
    font = TTFont(sp, lazy=False)
    if 'glyf' not in font or 'CFF ' in font or 'CFF2' in font:
        raise Exception('not glyf')
    for tag in list(font.keys()):
        if tag != 'GlyphOrder':
            font[tag]
    order = font.getGlyphOrder()
    dummies = ['be64k.%d' % i for i in range(N)]
    neworder = [order[0]] + dummies + order[1:]
    glyf = font['glyf']
    for d in dummies:
        glyf.glyphs[d] = Glyph()
    for tag in ('hmtx', 'vmtx'):
        if tag in font:
            for d in dummies:
                font[tag].metrics[d] = (0, 0)
    if 'gvar' in font:
        for d in dummies:
            font['gvar'].variations[d] = []
    for tag in ('hdmx', 'LTSH', 'VDMX', 'kern', 'morx', 'mort', 'kerx', 'trak', 'ankr', 'feat', 'just', 'lcar', 'opbd', 'prop', 'bsln', 'DSIG', 'EBDT', 'EBLC', 'sbix', 'CBDT', 'CBLC', 'SVG ', 'VORG', 'MATH', 'cvar', 'fpgm', 'prep', 'cvt ', 'gasp', 'avar' if False else ''):
        if tag in font:
            del font[tag]
    best = font.getBestCmap()
    cmap = font['cmap']
    sub = cmap_format_12(12); sub.platformID = 3; sub.platEncID = 10; sub.language = 0; sub.cmap = dict(best)
    cmap.tables = [sub]
    font['post'].formatType = 3.0
    font.setGlyphOrder(neworder)
    glyf.glyphOrder = neworder
    font['maxp'].numGlyphs = len(neworder)
    beyond64k.upper_tables(font)
    font.save(dp)

def job(a):
    suite, f, sp, dp = a
    try:
        shift(sp, dp)
        return 'ok %s %s' % (suite, f)
    except Exception as e:
        return 'FAIL %s %s %s %s' % (suite, f, type(e).__name__, str(e)[:150])

if __name__ == '__main__':
    src, dst = sys.argv[1], sys.argv[2]
    jobs = []
    for suite in ['in-house', 'aots', 'text-rendering-tests']:
        s, d = os.path.join(src, suite), os.path.join(dst, suite)
        os.makedirs(os.path.join(d, 'fonts'), exist_ok=True)
        shutil.copytree(os.path.join(s, 'tests'), os.path.join(d, 'tests'), dirs_exist_ok=True)
        shutil.copy(os.path.join(s, 'meson.build'), d)
        for f in sorted(os.listdir(os.path.join(s, 'fonts'))):
            if not f.lower().endswith('.ttf'): continue
            dp = os.path.join(d, 'fonts', f)
            if os.path.exists(dp): continue
            jobs.append((suite, f, os.path.join(s, 'fonts', f), dp))
    with Pool(3) as p:
        for r in p.imap_unordered(job, jobs):
            print(r, flush=True)
