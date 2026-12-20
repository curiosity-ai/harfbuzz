# Rewrites the .tests files of a converted test/shape/data copy so that each expectation is native hb-shape's
# output on the converted font (lines whose font was not converted are dropped).
import sys, os, subprocess
hb_shape, root = sys.argv[1], sys.argv[2]
minsize = int(sys.argv[3]) if len(sys.argv) > 3 else 100000
p = subprocess.Popen([hb_shape, '--batch'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, env=dict(os.environ, LC_ALL='C'))
def shape(cmd):
    p.stdin.write((';'.join(cmd) + '\n').encode()); p.stdin.flush()
    return p.stdout.readline().decode().strip()
total = 0
for suite in ['in-house', 'aots', 'text-rendering-tests']:
    d = os.path.join(root, suite, 'tests')
    for name in sorted(os.listdir(d)):
        path = os.path.join(d, name)
        out = []
        for line in open(path, encoding='utf8'):
            line = line.rstrip('\n')
            if not line.strip() or line.startswith('#') or line.startswith('@'):
                out.append(line); continue
            parts = line.split(';')
            if len(parts) != 4: out.append(line); continue
            font, options, unicodes, expected = parts
            fp = os.path.normpath(os.path.join(d, font))
            if font.startswith('/') or font.startswith('"/') or not os.path.exists(fp) or os.path.getsize(fp) < minsize:
                continue  # system font, or a font that was not converted (shift: converted fonts are large)
            def supported(o):
                for what, ok in (('--font-funcs', ('ot',)), ('--face-loader', ('ot',)), ('--shaper', ('ot', 'fallback'))):
                    if o.startswith(what):
                        return o.split('=', 1)[1] in ok if '=' in o else False
                return True
            if not all(supported(o) for o in options.split()):
                continue
            if expected != '*':
                opts = options.split()
                got = shape([fp, '--unicodes', unicodes] + opts + ['--verify', '--unsafe-to-concat', '--safe-to-insert-tatweel'])
                expected = got
            out.append(';'.join([font, options, unicodes, expected]))
            total += 1
        open(path, 'w', encoding='utf8').write('\n'.join(out) + '\n')
print('pinned', total)
