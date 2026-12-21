# Classifies TestResults/native-*.txt mismatches of HarfBuzz.NativeTests against HarfBuzz 15.2
# (scripts/hbref.cc, set HBREF to the built binary): equal to the managed output means the
# difference is between native 15.0 (HarfBuzzSharp) and the 15.2 spec, not a port bug.
import sys, subprocess, re
import os
hbref = os.environ.get('HBREF', './hbref')
for l in open(sys.argv[1]):
    m = re.match(r'^(\S+)#(\d+) \[([^\]]+)\]: glyph (\d+): (.*)$', l.strip())
    if not m: 
        if l.startswith('# Native'): break
        continue
    path, idx, grp, g, msg = m.groups()
    ref = subprocess.run([hbref,'--metrics',path,idx,g],capture_output=True,text=True).stdout.strip()
    print(f"{path.split('/')[-1]} g{g}: {msg[:150]}\n    15.2: {ref}")
