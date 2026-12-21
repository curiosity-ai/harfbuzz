# Mirror test/shape/data/<suite> with every font converted to the beyond-64k table family.
import sys, os, shutil, traceback
from fontTools.ttLib import TTFont, TTCollection
from fontTools.ttLib import beyond64k
src, dst = sys.argv[1], sys.argv[2]
for suite in ["in-house", "aots", "text-rendering-tests"]:
    s, d = os.path.join(src, suite), os.path.join(dst, suite)
    os.makedirs(os.path.join(d, "fonts"), exist_ok=True)
    shutil.copytree(os.path.join(s, "tests"), os.path.join(d, "tests"), dirs_exist_ok=True)
    shutil.copy(os.path.join(s, "meson.build"), d)
    for f in sorted(os.listdir(os.path.join(s, "fonts"))):
        sp, dp = os.path.join(s, "fonts", f), os.path.join(d, "fonts", f)
        if os.path.exists(dp): continue
        try:
            if f.lower().endswith((".ttc", ".otc")):
                c = TTCollection(sp)
                for font in c.fonts: beyond64k.upper_tables(font)
                c.save(dp)
            else:
                font = TTFont(sp)
                beyond64k.upper_tables(font)
                font.save(dp)
            print("ok", suite, f)
        except Exception as e:
            print("FAIL", suite, f, type(e).__name__, str(e)[:200])
            shutil.copy(sp, dp)
