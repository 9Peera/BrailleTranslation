"""Copy the liblouis tables needed by the Thai tables (resolving `include` recursively).
Usage: python collect_tables.py <liblouis/tables dir> <dest dir>"""
import re, shutil, sys, os
src, dst = sys.argv[1], sys.argv[2]
roots = ["th-g0.utb", "th-g1.utb", "th-g2.ctb", "th-comp8-backward.utb", "unicode.dis", "en-us-brf.dis", "braille-patterns.cti"]
seen, todo = set(), list(roots)
while todo:
    t = todo.pop()
    if t in seen: continue
    seen.add(t)
    with open(os.path.join(src, t), encoding="utf-8", errors="replace") as f:
        for line in f:
            m = re.match(r"\s*include\s+(\S+)", line)
            if m: todo.append(m.group(1))
os.makedirs(dst, exist_ok=True)
for t in sorted(seen): shutil.copy(os.path.join(src, t), os.path.join(dst, t))
print(len(seen), "tables:", " ".join(sorted(seen)))
