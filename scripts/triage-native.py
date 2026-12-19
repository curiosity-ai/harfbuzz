# Classifies TestResults/native-*.txt mismatches of HarfBuzz.NativeTests against HarfBuzz 15.2
# (scripts/hbref.cc, set HBREF to the built binary): equal to the managed output means the
# difference is between native 15.0 (HarfBuzzSharp) and the 15.2 spec, not a port bug.
import sys, subprocess, re
lines = open(sys.argv[1]).read().split('\n')
import os
hbref = os.environ.get('HBREF', './hbref')
same=0; bug=[]
section_aat=False
for i,l in enumerate(lines):
    if l.startswith('# AAT'): section_aat=True
    if l.startswith('# Native'): section_aat=True
    m = re.match(r'^(\S+)#(\d+) \[[^\]]+\]: ([^;]+);([^;]*);([^;]+);(\[.*\])$', l)
    if not m or section_aat: continue
    path, idx, _, opts, unis, native = m.groups()
    managed = lines[i+1].strip()[len('managed: '):]
    d='-'; lang='-'; cl='0'; feats='-'
    for o in opts.split():
        k,v=o.split('=',1)
        if k=='--direction': d=v
        elif k=='--language': lang=v
        elif k=='--cluster-level': cl=v
        elif k=='--features': feats=v
    ref = subprocess.run([hbref, path, idx, unis, d, lang, cl, feats], capture_output=True, text=True).stdout.strip()
    if ref == managed: same+=1
    else: bug.append((path.split('/')[-1], opts, unis, native, ref, managed))
print(f"version differences (15.2 == managed): {same}; real mismatches vs 15.2: {len(bug)}")
for b in bug: print(' | '.join(b))
