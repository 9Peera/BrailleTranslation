#!/usr/bin/env python3
"""Builds the manual for the package from docs/manual.md:
  manual.html          — opened with F1 (accessible HTML, Thai, headings and anchors like GitHub's)
  manual-braille.md    — text for the braille edition (tbs translate … -o manual.brf)

usage: make_manual.py docs/manual.md <out-dir>
"""
import re
import sys
import unicodedata
from pathlib import Path


def slug(text, separator="-"):
    """GitHub's heading anchors: lower case, letters/marks/digits kept (Thai vowel signs too), spaces → '-'."""
    text = text.strip().lower()
    kept = "".join(c for c in text if c in "- " or unicodedata.category(c)[0] in "LMN" or unicodedata.category(c) == "Pc")
    return kept.replace(" ", separator)


def html(md_text, title):
    import markdown
    from markdown.extensions.toc import TocExtension
    body = markdown.markdown(md_text, extensions=["tables", "fenced_code", "sane_lists", TocExtension(slugify=slug, permalink=False)])
    return f"""<!DOCTYPE html>
<html lang="th">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{title}</title>
<style>
  body {{ font-family: "Leelawadee UI", Tahoma, "Noto Sans Thai", sans-serif; font-size: 1.15rem; line-height: 1.7;
         max-width: 52rem; margin: 0 auto; padding: 1rem 1.5rem 4rem; color: #1a1a1a; background: #fff; }}
  h1 {{ font-size: 2rem; }} h2 {{ margin-top: 2.5rem; border-bottom: 2px solid #ddd; padding-bottom: .3rem; }}
  table {{ border-collapse: collapse; margin: 1rem 0; }} th, td {{ border: 1px solid #999; padding: .35rem .7rem; text-align: left; vertical-align: top; }}
  th {{ background: #f0f0f0; }} code, pre {{ font-family: Consolas, monospace; background: #f4f4f4; }}
  pre {{ padding: .8rem; overflow-x: auto; }} a {{ color: #0645ad; }} :focus {{ outline: 3px solid #e8a000; }}
  .skip {{ position: absolute; left: -999px; }} .skip:focus {{ left: 1rem; top: 1rem; background: #fff; padding: .5rem; }}
  @media (prefers-color-scheme: dark) {{ body {{ background: #121212; color: #eee; }} th {{ background: #333; }}
    code, pre {{ background: #222; }} a {{ color: #8ab4f8; }} h2 {{ border-color: #444; }} }}
</style>
</head>
<body>
<a class="skip" href="#main">ข้ามไปเนื้อหา</a>
<main id="main">
{body}
</main>
</body>
</html>
"""


def braille_text(md_text):
    """Plain text for the braille edition: no table of contents (the book makes its own), no link or code
    syntax, and the document markers written (( … )) so they are shown, not acted on."""
    lines = md_text.splitlines()
    out, skip = [], False
    for line in lines:
        if line.startswith("## "):
            skip = line.strip() == "## สารบัญ"
        if skip or line.startswith("```"):
            continue
        out.append(line)
    t = "\n".join(out)
    t = re.sub(r"\[([^\]]+)\]\((#[^)]*|https?://[^)]*)\)", r"\1", t)   # links → their text
    t = t.replace("**", "").replace("`", "")
    t = t.replace("[[", "((").replace("]]", "))").replace(" › ", " > ")
    note = ("ฉบับอักษรเบรลล์: เครื่องหมายที่พิมพ์ในเอกสาร ซึ่งเขียนด้วยวงเล็บเหลี่ยมสองชั้น "
            "แสดงในฉบับนี้เป็นวงเล็บสองชั้น เช่น ((หน้า 12))\n\n")
    first_heading_end = t.find("\n") + 1
    return t[:first_heading_end] + "\n" + note + t[first_heading_end:]


def main():
    src, out = Path(sys.argv[1]), Path(sys.argv[2])
    out.mkdir(parents=True, exist_ok=True)
    md_text = src.read_text(encoding="utf-8")
    title = md_text.splitlines()[0].lstrip("# ").strip()
    (out / "manual.html").write_text(html(md_text, title), encoding="utf-8")
    (out / "manual-braille.md").write_text(braille_text(md_text), encoding="utf-8")
    # every in-page link must have its heading
    anchors = {slug(m.group(1)) for m in re.finditer(r"^#{1,6}\s+(.+)$", md_text, re.M)}
    broken = [a for a in re.findall(r"\]\(#([^)]+)\)", md_text) if a not in anchors]
    if broken:
        sys.exit("broken links in manual: " + ", ".join(broken))
    print(f"manual: {out / 'manual.html'}, {out / 'manual-braille.md'}")


if __name__ == "__main__":
    main()
