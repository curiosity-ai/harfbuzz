# Beyond-64k conversions of the subset/api test fonts that have layout tables, for the subset differential fuzz
# (HB_SUBSET_DIFF_DIRS=<out>/upper:<out>/shift in tests/HarfBuzz.NativeTests). Needs fontTools >= 4.69.
#   upper/  GSUB, GPOS and GDEF converted to the beyond-64k formats (fontTools ttLib.beyond64k.upper_tables);
#   shift/  every glyph moved past 65535 and every table converted (mkshift.py), for fonts under 300 kB.
# Usage: python3 -I scripts/beyond64k/mksubset.py .references/harfbuzz <out>
import sys, os
from multiprocessing import Pool
from fontTools.ttLib import TTFont
from fontTools.ttLib import beyond64k
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mkshift
R, OUT = sys.argv[1], sys.argv[2]

def job(a):
    kind, sp = a
    dp = os.path.join(OUT, kind, os.path.basename(sp))
    if os.path.exists(dp): return 'skip ' + dp
    try:
        if kind == 'upper':
            f = TTFont(sp)
            tabs = [t for t in ('GSUB', 'GPOS', 'GDEF') if t in f]
            beyond64k.upper_tables(f, tables=tabs)
            f.save(dp)
        else:
            mkshift.shift(sp, dp)
        return 'ok ' + dp
    except Exception as e:
        return 'FAIL %s %s %s' % (dp, type(e).__name__, str(e)[:150])

if __name__ == '__main__':
    jobs = []
    for d in ('test/subset/data/fonts', 'test/api/fonts'):
        for f in sorted(os.listdir(os.path.join(R, d))):
            p = os.path.join(R, d, f)
            if not f.lower().endswith(('.ttf', '.otf')) or os.path.getsize(p) >= (1 << 20): continue
            try:
                if not any(t in TTFont(p, lazy=True) for t in ('GSUB', 'GPOS', 'GDEF')): continue
            except Exception:
                continue
            jobs.append(('upper', p))
            if os.path.getsize(p) < 300000: jobs.append(('shift', p))
    for kind in ('upper', 'shift'): os.makedirs(os.path.join(OUT, kind), exist_ok=True)
    with Pool(4) as pool:
        for r in pool.imap_unordered(job, jobs): print(r, flush=True)
