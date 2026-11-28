# -*- coding: utf-8 -*-
"""Builds thaiBrailleStudio-<version>.nvda-addon (standard library only).

    python build_addon.py --out dist [--core dist/tbs]

--core bundles a published BrailleCore (tbs.exe + data) into the add-on's core/ folder, so users need
only the add-on and the .NET 8 runtime.
"""
from __future__ import annotations

import argparse
import ast
import html
import os
import re
import shutil
import struct
import sys
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
ADDON = os.path.join(HERE, "addon")
PKG = os.path.join(ADDON, "globalPlugins", "thaiBrailleStudio")
CLIENT_SRC = os.path.join(HERE, "..", "clients", "python", "tbs_client.py")


def read_manifest_version() -> str:
	with open(os.path.join(ADDON, "manifest.ini"), encoding="utf-8") as f:
		m = re.search(r"^version\s*=\s*(\S+)", f.read(), re.M)
	return m.group(1)


def sync_client() -> None:
	"""The add-on ships its own copy of the shared Python client."""
	shutil.copyfile(CLIENT_SRC, os.path.join(PKG, "tbs_client.py"))


def parse_po(path: str) -> dict[str, str]:
	"""Minimal .po reader (msgid/msgstr with continuation lines; no plurals or contexts)."""
	entries, msgid, msgstr, cur = {}, None, None, None
	def unq(s: str) -> str:
		return ast.literal_eval(s)
	with open(path, encoding="utf-8") as f:
		for raw in f:
			line = raw.strip()
			if not line or line.startswith("#"):
				continue
			if line.startswith("msgid "):
				if msgid is not None:
					entries[msgid] = msgstr
				msgid, msgstr, cur = unq(line[6:]), "", "id"
			elif line.startswith("msgstr "):
				msgstr, cur = unq(line[7:]), "str"
			elif line.startswith('"'):
				if cur == "id":
					msgid += unq(line)
				else:
					msgstr += unq(line)
	if msgid is not None:
		entries[msgid] = msgstr
	return entries


def write_mo(entries: dict[str, str], path: str) -> None:
	"""GNU .mo writer (same layout as CPython's Tools/i18n/msgfmt.py)."""
	keys = sorted(k for k, v in entries.items() if v or k == "")
	ids = strs = b""
	offsets = []
	for k in keys:
		kb, vb = k.encode("utf-8"), entries[k].encode("utf-8")
		offsets.append((len(ids), len(kb), len(strs), len(vb)))
		ids += kb + b"\0"
		strs += vb + b"\0"
	n = len(keys)
	keystart = 7 * 4 + 16 * n
	valuestart = keystart + len(ids)
	koffsets, voffsets = [], []
	for o1, l1, o2, l2 in offsets:
		koffsets += [l1, o1 + keystart]
		voffsets += [l2, o2 + valuestart]
	out = struct.pack("Iiiiiii", 0x950412DE, 0, n, 7 * 4, 7 * 4 + n * 8, 0, 0)
	out += struct.pack("%di" % len(koffsets), *koffsets)
	out += struct.pack("%di" % len(voffsets), *voffsets)
	out += ids + strs
	with open(path, "wb") as f:
		f.write(out)


def compile_translations() -> list[str]:
	done = []
	for lang in os.listdir(os.path.join(ADDON, "locale")):
		po = os.path.join(ADDON, "locale", lang, "LC_MESSAGES", "nvda.po")
		if os.path.isfile(po):
			write_mo(parse_po(po), po[:-3] + ".mo")
			done.append(lang)
	return done


def markdown_to_html(md: str, title: str, lang: str) -> str:
	"""Tiny Markdown subset: #-headings, paragraphs, - lists, `code`, **bold**, tables kept as lists."""
	def inline(s: str) -> str:
		s = html.escape(s)
		s = re.sub(r"`([^`]+)`", r"<code>\1</code>", s)
		s = re.sub(r"\*\*([^*]+)\*\*", r"<strong>\1</strong>", s)
		return s
	out, in_list, para = [], False, []
	def flush():
		nonlocal para
		if para:
			out.append("<p>" + inline(" ".join(para)) + "</p>")
			para = []
	for line in md.splitlines():
		m = re.match(r"^(#{1,4})\s+(.*)", line)
		if m:
			flush()
			if in_list:
				out.append("</ul>"); in_list = False
			n = len(m.group(1))
			out.append("<h%d>%s</h%d>" % (n, inline(m.group(2)), n))
		elif re.match(r"^\s*[-*]\s+", line):
			flush()
			if not in_list:
				out.append("<ul>"); in_list = True
			out.append("<li>" + inline(re.sub(r"^\s*[-*]\s+", "", line)) + "</li>")
		elif not line.strip():
			flush()
			if in_list:
				out.append("</ul>"); in_list = False
		else:
			para.append(line.strip())
	flush()
	if in_list:
		out.append("</ul>")
	return ('<!DOCTYPE html>\n<html lang="%s"><head><meta charset="utf-8"><title>%s</title></head><body>\n%s\n</body></html>\n'
		% (lang, html.escape(title), "\n".join(out)))


def render_docs() -> None:
	for lang in os.listdir(os.path.join(ADDON, "doc")):
		md = os.path.join(ADDON, "doc", lang, "readme.md")
		if os.path.isfile(md):
			with open(md, encoding="utf-8") as f:
				text = f.read()
			with open(md[:-3] + ".html", "w", encoding="utf-8") as f:
				f.write(markdown_to_html(text, "ThaiBraille Studio", lang))


def build(out_dir: str, core: str | None) -> str:
	sync_client()
	compile_translations()
	render_docs()
	os.makedirs(out_dir, exist_ok=True)
	target = os.path.join(out_dir, "thaiBrailleStudio-%s.nvda-addon" % read_manifest_version())
	with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as z:
		for root, dirs, files in os.walk(ADDON):
			dirs[:] = [d for d in dirs if d != "__pycache__"]
			for name in files:
				if name.endswith((".pyc", ".po")) or (name.endswith(".md") and "doc" in root):
					continue
				full = os.path.join(root, name)
				z.write(full, os.path.relpath(full, ADDON))
		if core:
			for root, dirs, files in os.walk(core):
				for name in files:
					if name.endswith(".pdb"):
						continue
					full = os.path.join(root, name)
					z.write(full, os.path.join("core", os.path.relpath(full, core)))
	return target


if __name__ == "__main__":
	ap = argparse.ArgumentParser()
	ap.add_argument("--out", default=os.path.join(HERE, "..", "dist"))
	ap.add_argument("--core", help="published BrailleCore folder (tbs.exe + data) to bundle")
	a = ap.parse_args()
	path = build(a.out, a.core)
	print("built", path, os.path.getsize(path), "bytes")
	sys.exit(0)
