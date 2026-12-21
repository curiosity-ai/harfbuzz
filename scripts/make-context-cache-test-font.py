# Writes tests/HarfBuzz.Tests/ShapingFonts/ContextClassCacheTest.ttf, for ContextCacheTests: one
# ChainContextSubstFormat2 lookup (so it uses HarfBuzz's syllable-byte class cache) whose backtrack and
# lookahead share a class definition. Shaping "xaa" (glyphs x, a, a):
#   at x:      input [x] lookahead [A] [none] fails at the second lookahead, after caching a's class (A)
#   at a (1):  backtrack [B] input [a] fails; input [a] lookahead [A] substitutes a -> b
#   at a (2):  backtrack [B] input [a] matches only if b's class is looked up again (B), substituting a -> d
# so the result is x b d, or x b a when a substituted glyph keeps the class cached for the glyph it replaced.
# Needs fontTools.
import sys
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import newTable
from fontTools.ttLib.tables import otTables as ot

names = ['.notdef', 'x', 'a', 'b', 'd']
fb = FontBuilder(1000, isTTF=True)
fb.setupGlyphOrder(names)
fb.setupCharacterMap({ord('x'): 'x', ord('a'): 'a', ord('b'): 'b', ord('d'): 'd'})


def box():
    p = TTGlyphPen(None)
    p.moveTo((0, 0)); p.lineTo((0, 100)); p.lineTo((100, 100)); p.lineTo((100, 0)); p.closePath()
    return p.glyph()


fb.setupGlyf({n: box() for n in names})
fb.setupHorizontalMetrics({n: (500, 0) for n in names})
fb.setupHorizontalHeader(ascent=800, descent=-200)
fb.setupNameTable({'familyName': 'ContextClassCacheTest', 'styleName': 'Regular'})
fb.setupOS2()
fb.setupPost()


def coverage(glyphs):
    c = ot.Coverage()
    c.glyphs = glyphs
    return c


def class_def(cls, mapping):
    c = cls()
    c.classDefs = dict(mapping)
    return c


def single(mapping):
    s = ot.SingleSubst()
    s.mapping = mapping
    return lookup(1, [s])


def lookup(kind, subtables):
    l = ot.Lookup()
    l.LookupType = kind
    l.LookupFlag = 0
    l.SubTable = subtables
    l.SubTableCount = len(subtables)
    return l


def record(sequence, lookup_index):
    r = ot.SubstLookupRecord()
    r.SequenceIndex = sequence
    r.LookupListIndex = lookup_index
    return r


def rule(backtrack, input_rest, lookahead, records):
    r = ot.ChainSubClassRule()
    r.Backtrack = backtrack
    r.BacktrackGlyphCount = len(backtrack)
    r.Input = input_rest
    r.InputGlyphCount = len(input_rest) + 1
    r.LookAhead = lookahead
    r.LookAheadGlyphCount = len(lookahead)
    r.SubstLookupRecord = records
    r.SubstCount = len(records)
    return r


def rule_set(rules):
    s = ot.ChainSubClassSet()
    s.ChainSubClassRule = rules
    s.ChainSubClassRuleCount = len(rules)
    return s


A, B, NONE = 1, 2, 3  # backtrack/lookahead classes (NONE: no glyph)
X, IA = 1, 2  # input classes
chain = ot.ChainContextSubst()
chain.Format = 2
chain.Coverage = coverage(['x', 'a'])
shared = {'a': A, 'b': B}
chain.BacktrackClassDef = class_def(ot.BacktrackClassDef, shared)
chain.InputClassDef = class_def(ot.InputClassDef, {'x': X, 'a': IA})
chain.LookAheadClassDef = class_def(ot.LookAheadClassDef, shared)
chain.ChainSubClassSet = [
    None,
    rule_set([rule([], [], [A, NONE], [record(0, 2)])]),
    rule_set([rule([B], [], [], [record(0, 2)]), rule([], [], [A], [record(0, 1)])]),
]
chain.ChainSubClassSetCount = len(chain.ChainSubClassSet)

gsub = ot.GSUB()
gsub.Version = 0x00010000
gsub.LookupList = ot.LookupList()
gsub.LookupList.Lookup = [lookup(6, [chain]), single({'a': 'b'}), single({'a': 'd', 'x': 'x'})]
gsub.LookupList.LookupCount = 3
feature = ot.Feature()
feature.FeatureParams = None
feature.LookupListIndex = [0]
feature.LookupCount = 1
record_ = ot.FeatureRecord()
record_.FeatureTag = 'calt'
record_.Feature = feature
gsub.FeatureList = ot.FeatureList()
gsub.FeatureList.FeatureRecord = [record_]
gsub.FeatureList.FeatureCount = 1
langsys = ot.LangSys()
langsys.LookupOrder = None
langsys.ReqFeatureIndex = 0xFFFF
langsys.FeatureIndex = [0]
langsys.FeatureCount = 1
script = ot.Script()
script.DefaultLangSys = langsys
script.LangSysRecord = []
script.LangSysCount = 0
script_record = ot.ScriptRecord()
script_record.ScriptTag = 'DFLT'
script_record.Script = script
gsub.ScriptList = ot.ScriptList()
gsub.ScriptList.ScriptRecord = [script_record]
gsub.ScriptList.ScriptCount = 1
fb.font['GSUB'] = newTable('GSUB')
fb.font['GSUB'].table = gsub
fb.save(sys.argv[1] if len(sys.argv) > 1 else 'tests/HarfBuzz.Tests/ShapingFonts/ContextClassCacheTest.ttf')
