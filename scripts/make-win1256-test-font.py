# Writes tests/HarfBuzz.Tests/Fonts/win1256/Win1256Test.ttf: 256 box glyphs, the character of each
# Windows-1256 byte (>= 0x20) mapped to the glyph with that byte's number, no GSUB, so HarfBuzz's
# Arabic fallback takes its Windows-1256 path. Needs fontTools.
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
import sys

names = ['.notdef'] + ['g%d' % i for i in range(1, 256)]
fb = FontBuilder(1000, isTTF=True)
fb.setupGlyphOrder(names)
cmap = {}
for b in range(256):
    try:
        u = bytes([b]).decode('cp1256')
    except UnicodeDecodeError:
        continue
    if b >= 0x20 and b != 0x7f:
        cmap.setdefault(ord(u), names[b])
fb.setupCharacterMap(cmap)
def box():
    p = TTGlyphPen(None)
    p.moveTo((0, 0)); p.lineTo((0, 100)); p.lineTo((100, 100)); p.lineTo((100, 0)); p.closePath()
    return p.glyph()
fb.setupGlyf({n: box() for n in names})
fb.setupHorizontalMetrics({n: (500, 0) for n in names})
fb.setupHorizontalHeader(ascent=800, descent=-200)
fb.setupNameTable({'familyName': 'Win1256Test', 'styleName': 'Regular'})
fb.setupOS2()
fb.setupPost()
fb.save(sys.argv[1] if len(sys.argv) > 1 else 'tests/HarfBuzz.Tests/Fonts/win1256/Win1256Test.ttf')
