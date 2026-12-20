# Builds the beyond-64k shaping fixture: a tar of the selected converted fonts and their pinned .tests lines.
import os, gzip, re, tarfile, shutil
def fonts_of(root, pat):
    res = set()
    for t in os.listdir(root + '/tests'):
        if not re.match(pat, t): continue
        for line in open(root + '/tests/' + t, encoding='utf8'):
            if line.startswith(('#', '@')) or ';' not in line: continue
            p = os.path.normpath(os.path.join(root, 'tests', line.split(';')[0]))
            if os.path.exists(p): res.add(p)
    return res
pat = r'(indic|use|arabic|myanmar|khmer|context|cursive|ligature|mark|reverse|zero-width|positioning|hangul|mongolian|tibetan|syllable|unsafe|kern-format2|default-ignorables|simple|sinhala|tamil|kannada|telugu|bengali|devanagari|malayalam|oriya|gujarati|gurmukhi|javanese|balinese)'
groups = [('upper/in-house', pat, False, 2500), ('shift/in-house', pat, True, 1500), ('upper/aots', r'(gsub|gpos|lookupflag|classdef)', False, 99999),
          ('upper/text-rendering-tests', r'.', False, 6000), ('shift/text-rendering-tests', r'.', True, 6000)]
out = 'pack'
shutil.rmtree(out, ignore_errors=True)
lines = 0
for root, p2, big, lim in groups:
    fs = fonts_of(root, p2)
    if big: fs = [p for p in fs if os.path.getsize(p) > 100000]
    fs = set(p for p in fs if len(gzip.compress(open(p, 'rb').read(), 6)) <= lim)
    os.makedirs(os.path.join(out, root, 'fonts'), exist_ok=True)
    os.makedirs(os.path.join(out, root, 'tests'), exist_ok=True)
    for p in fs: shutil.copy(p, os.path.join(out, root, 'fonts'))
    for t in sorted(os.listdir(root + '/tests')):
        if not re.match(p2, t): continue
        keep = []
        for line in open(root + '/tests/' + t, encoding='utf8'):
            line = line.rstrip('\n')
            if line.startswith('#') or not line.strip(): continue
            if line.startswith('@'): keep.append(line); continue
            if ';' not in line: continue
            p = os.path.normpath(os.path.join(root, 'tests', line.split(';')[0]))
            if p in fs: keep.append(line); lines += 1
        if any(not l.startswith('@') for l in keep):
            open(os.path.join(out, root, 'tests', t), 'w', encoding='utf8').write('\n'.join(keep) + '\n')
with tarfile.open('beyond64k.tar', mode='w', format=tarfile.USTAR_FORMAT) as tf:
    for dp, dn, fn in sorted(os.walk(out)):
        dn.sort()
        for f in sorted(fn):
            full = os.path.join(dp, f)
            ti = tf.gettarinfo(full, arcname=os.path.relpath(full, out))
            ti.mtime = 0; ti.uid = ti.gid = 0; ti.uname = ti.gname = ''
            with open(full, 'rb') as fh: tf.addfile(ti, fh)
print('lines', lines)
