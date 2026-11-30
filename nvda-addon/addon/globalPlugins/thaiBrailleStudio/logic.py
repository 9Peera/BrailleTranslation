# -*- coding: utf-8 -*-
# ThaiBraille Studio NVDA add-on — pure logic (no NVDA or wx imports, unit-tested outside NVDA).
# Copyright (C) 2026 Peera Pilarit. Licensed under the GNU General Public License version 2.
"""Six-key chord entry, braille preview model and source mapping used by the NVDA add-on."""
from __future__ import annotations

BLANK = "⠀"

# Perkins-style keys on a computer keyboard: F=1 D=2 S=3 J=4 K=5 L=6, A=7, ;=8.
CHORD_BITS = {"f": 1, "d": 2, "s": 4, "j": 8, "k": 16, "l": 32, "a": 64, ";": 128}

# ---- translation: main language; Thai grade + English code for Thai, or the language's grade.
# Same choices as TableCatalog in the translator (a test checks the file names).
THAI_GRADES = (
	("g1", "ไทยเกรด 1 (ค่าเริ่มต้น)", "Thai grade 1 (default)"),
	("g2", "ไทยเกรด 2 (อักษรย่อ)", "Thai grade 2 (contracted)"),
	("g0", "ไทยเกรด 0 (แปลตามอักษรตัวพิมพ์)", "Thai grade 0 (letter for letter, as in print)"),
)
ENGLISH = (
	("ueb-g1", "อังกฤษ UEB เกรด 1 (ไม่ย่อ)", "English UEB grade 1 (uncontracted)"),
	("ueb-g2", "อังกฤษ UEB เกรด 2 (ย่อ)", "English UEB grade 2 (contracted)"),
	("ebae-g1", "อังกฤษแบบอเมริกันเดิม (EBAE) เกรด 1", "English EBAE grade 1"),
	("ebae-g2", "อังกฤษแบบอเมริกันเดิม (EBAE) เกรด 2", "English EBAE grade 2"),
	("comp", "อักษรเบรลล์คอมพิวเตอร์ (รหัส อีเมล เว็บไซต์)", "computer braille (code, e-mail, web addresses)"),
)
_DEFAULT_ENGLISH = {"g0": "ueb-g1", "g1": "ueb-g1", "g2": "ueb-g2"}
_THAI_FILE = {"g0": "th-g0.utb", "g1": "th-g1.utb", "g2": "th-g2.ctb"}

# id, Thai name, English name, ((table, Thai grade name, English grade name), ...)
LANGUAGES = (
	("th", "ไทย (ค่าเริ่มต้น)", "Thai (default)", ()),
	("lo", "ลาว", "Lao", (("lo-g1.utb", "ไม่ย่อ", "uncontracted"),)),
	("km", "กัมพูชา (เขมร)", "Khmer", (("km-g1.utb", "ไม่ย่อ", "uncontracted"),)),
	("my", "พม่า", "Burmese", (("my-g1.utb", "ไม่ย่อ", "uncontracted"), ("my-g2.ctb", "ย่อ", "contracted"))),
	("vi", "เวียดนาม", "Vietnamese", (("vi-vn-g0.utb", "ไม่ย่อ", "uncontracted"), ("vi-vn-g1.ctb", "ย่อบางส่วน", "partly contracted"), ("vi-vn-g2.ctb", "ย่อเต็ม", "contracted"))),
	("ms", "มลายู", "Malay", (("ms-my-g2.ctb", "ย่อ", "contracted"),)),
	("id", "อินโดนีเซีย", "Indonesian", (("id-g1.utb", "ไม่ย่อ", "uncontracted"),)),
	("fil", "ฟิลิปปินส์ (ตากาล็อก)", "Filipino", (("fil-g2.ctb", "ย่อ", "contracted"),)),
	("en", "อังกฤษ", "English", (("en-ueb-g1.ctb", "UEB เกรด 1", "UEB grade 1"), ("en-ueb-g2.ctb", "UEB เกรด 2", "UEB grade 2"),
		("en-us-g1.ctb", "EBAE เกรด 1", "EBAE grade 1"), ("en-us-g2.ctb", "EBAE เกรด 2", "EBAE grade 2"))),
	("zh", "จีนกลาง (แผ่นดินใหญ่)", "Chinese (mainland)", (("zh-chn.ctb", "อักษรเบรลล์จีนปัจจุบัน", "current Chinese braille"),)),
	("zh-tw", "จีนกลาง (ไต้หวัน)", "Chinese (Taiwan)", (("zh-tw.ctb", "จู้อิน", "Zhuyin"),)),
	("yue", "กวางตุ้ง (ฮ่องกง)", "Cantonese (Hong Kong)", (("zh-hk.ctb", "ฮ่องกง", "Hong Kong"),)),
	("ja", "ญี่ปุ่น", "Japanese", (("ja-rokutenkanji.utb", "6 จุด", "6-dot"), ("ja-kantenji.utb", "คันจิ 8 จุด (คันเท็นจิ)", "8-dot kanji (Kantenji)"))),
	("ko", "เกาหลี", "Korean", (("ko-g1.ctb", "ไม่ย่อ", "uncontracted"), ("ko-g2.ctb", "ย่อ", "contracted"),
		("ko-2006-g1.ctb", "ไม่ย่อ มาตรฐานปี 2006", "uncontracted, 2006 standard"), ("ko-2006-g2.ctb", "ย่อ มาตรฐานปี 2006", "contracted, 2006 standard"))),
)

# Quick switch (NVDA+Alt+G): the common Thai + English choices.
PRESETS = ("th-g1.utb", "th-g1-ueb-g2.ctb", "th-g2.ctb", "th-g2-ueb-g1.ctb", "th-g0.utb", "th-g1-ebae-g1.ctb", "th-g1-comp.ctb")


def thai_table(grade, english=None):
	"""Thai grade (g0/g1/g2) + English key → table file; the defaults keep their original names."""
	if grade not in _THAI_FILE:
		grade = "g1"
	if english not in [e[0] for e in ENGLISH]:
		english = _DEFAULT_ENGLISH[grade]
	return _THAI_FILE[grade] if english == _DEFAULT_ENGLISH[grade] else "th-%s-%s.ctb" % (grade, english)


def split_thai(table):
	"""(grade, english) of a Thai table, or None."""
	for g in _THAI_FILE:
		for e, _th, _en in ENGLISH:
			if thai_table(g, e) == table:
				return (g, e)
	return None


def language_of(table):
	"""Index into LANGUAGES of the language a table is for (0 = Thai, also for unknown tables)."""
	if split_thai(table):
		return 0
	for i, lang in enumerate(LANGUAGES):
		if any(t[0] == table for t in lang[3]):
			return i
	return 0


def is_known_table(table):
	return language_of(table) != 0 or split_thai(table) is not None


def describe_table(table, thai=True, thai_table_for_others="th-g1.utb"):
	"""Short name of a translation: "ไทยเกรด 1 + อังกฤษ UEB เกรด 2", "ลาว ไม่ย่อ"."""
	k = 1 if thai else 2
	st = split_thai(table)
	if st:
		g = next(x for x in THAI_GRADES if x[0] == st[0])
		e = next(x for x in ENGLISH if x[0] == st[1])
		return "%s + %s" % (g[k].replace(" (ค่าเริ่มต้น)", "").replace(" (default)", ""), e[k])
	lang = LANGUAGES[language_of(table)]
	grade = next((t for t in lang[3] if t[0] == table), lang[3][0] if lang[3] else ("", "", ""))
	return "%s %s" % (lang[k], grade[k])


# ---- flexible page layout: the text sits left/centre/right (top/centre/bottom) or at a chosen margin, and the
# margin on the other side takes the rest of what the paper holds. Same rule as PageFit in Word/Studio.
H_ALIGNS = (
	("Paper", "ขอบซ้ายตามกระดาษ ที่เหลือไปอยู่ขอบขวา (ค่าเริ่มต้น)", "the paper's left margin, the rest to the right (default)"),
	("Centre", "กึ่งกลาง", "centred"),
	("Left", "ชิดซ้าย (ที่เหลือไปอยู่ขอบขวา)", "left (the rest goes to the right margin)"),
	("Right", "ชิดขวา (ที่เหลือไปอยู่ขอบซ้าย)", "right (the rest goes to the left margin)"),
	("Custom", "กำหนดขอบซ้ายเอง (ที่เหลือไปอยู่ขอบขวา)", "chosen left margin (the rest goes to the right)"),
)
V_ALIGNS = (
	("Paper", "ขอบบนตามกระดาษ ที่เหลือไปอยู่ขอบล่าง (ค่าเริ่มต้น)", "the paper's top margin, the rest to the bottom (default)"),
	("Centre", "กึ่งกลาง", "centred"),
	("Top", "ชิดบน (ที่เหลือไปอยู่ขอบล่าง)", "top (the rest goes to the bottom margin)"),
	("Bottom", "ชิดล่าง (ที่เหลือไปอยู่ขอบบน)", "bottom (the rest goes to the top margin)"),
	("Custom", "กำหนดขอบบนเอง (ที่เหลือไปอยู่ขอบล่าง)", "chosen top margin (the rest goes to the bottom)"),
)


TABLE_STYLES = (
	("Auto", "ตาราง: เป็นคอลัมน์เมื่อพอดีบรรทัด ไม่พอดีจึงเรียงเป็นรายการ (ค่าเริ่มต้น)", "tables: columns when they fit, else listed (default)"),
	("Columns", "ตาราง: เป็นคอลัมน์เสมอ", "tables: always columns"),
	("Listed", "ตาราง: เรียงเป็นรายการ แต่ละแถว แล้ว หัวคอลัมน์: ค่า", "tables: listed, each row then heading: value"),
)
NOTE_PLACEMENTS = (
	("Paragraph", "เชิงอรรถ: หลังย่อหน้าที่อ้างถึง (ค่าเริ่มต้น)", "footnotes: after the paragraph (default)"),
	("Chapter", "เชิงอรรถ: ท้ายบท", "footnotes: at the end of the chapter"),
	("End", "เชิงอรรถ: รวมไว้ท้ายเอกสาร", "footnotes: all at the end"),
	("Inline", "เชิงอรรถ: แทรกในข้อความ ในวงเล็บ", "footnotes: in the text, in parentheses"),
)


def _place(capacity, size, align, custom, nice_a, nice_size, binding):
	extra = max(0, capacity - size)
	if align in ("Left", "Top"):
		a = 0
	elif align in ("Right", "Bottom"):
		a = extra
	elif align == "Centre":
		a = (extra + 1) // 2
	elif align == "Custom":
		a = max(0, min(extra, custom))
	else:
		# the paper's own left (top) margin, binding side included for booklets; the other side takes the rest
		a = min(extra, nice_a)
	return a, extra - a


def page_fit(paper_id, width=0, lines=0, h_align="Paper", v_align="Paper", left=0, top=0):
	"""The page as laid out: {cells, lines, left, right, top, bottom, paperCells, paperLines, clamped}."""
	p = next((x for x in PAPERS if x[0] == paper_id), PAPERS[0])
	t, b, l, r = p[3]
	cells_cap, lines_cap, booklet = p[4]
	def_w, def_h = cells_cap - l - r, lines_cap - t - b
	w = width if width > 0 else def_w
	h = lines if lines > 0 else def_h
	clamped = w > cells_cap or h > lines_cap
	w, h = max(1, min(w, cells_cap)), max(1, min(h, lines_cap))
	a, c = _place(cells_cap, w, h_align, left, l, def_w, booklet)
	tt, bb = _place(lines_cap, h, v_align, top, t, def_h, False)
	return {"cells": w, "lines": h, "left": a, "right": c, "top": tt, "bottom": bb,
		"paperCells": cells_cap, "paperLines": lines_cap, "clamped": clamped}


def describe_fit(f, thai=True):
	if thai:
		s = "ข้อความ %d ตัวอักษร × %d บรรทัด · ขอบซ้าย %d ขวา %d · ขอบบน %d ล่าง %d · กระดาษพิมพ์ได้ %d × %d" % (
			f["cells"], f["lines"], f["left"], f["right"], f["top"], f["bottom"], f["paperCells"], f["paperLines"])
		return s + (" — ขนาดที่ตั้งไว้เกินกระดาษ จึงลดให้พอดี" if f["clamped"] else "")
	s = "text %d × %d · margins left %d right %d top %d bottom %d · paper holds %d × %d" % (
		f["cells"], f["lines"], f["left"], f["right"], f["top"], f["bottom"], f["paperCells"], f["paperLines"])
	return s + (" — the size was larger than the paper and was reduced" if f["clamped"] else "")


def back_review_text(reviews, thai=True):
	"""The words of a read-back file that read both as Thai and as English, as a section after the text."""
	if not reviews:
		return ""
	if thai:
		head = "\n\nคำที่อ่านได้ทั้งไทยและอังกฤษ %d คำ (โปรแกรมเลือกให้จากคำรอบข้าง):" % len(reviews)
		items = ["%s (หรือ %s)" % (r["text"], r["alternative"]) for r in reviews]
	else:
		head = "\n\nWords that read both as Thai and as English: %d (chosen from the words around them):" % len(reviews)
		items = ["%s (or %s)" % (r["text"], r["alternative"]) for r in reviews]
	return head + "\n" + "\n".join(items)


def next_preset(table):
	"""The next quick-switch choice after table (wraps; an unlisted table goes to the first)."""
	i = PRESETS.index(table) if table in PRESETS else -1
	return PRESETS[(i + 1) % len(PRESETS)]


def nice_margins(w, h, cells, lines, booklet):
	"""Default margins (top, bottom, left, right): the text area centred with about half an inch (12.7 mm) on
	every side, 10 mm on booklet pages with one cell more on the binding side. Same rule as the translator."""
	import math
	side = 10 if booklet else 12.7
	tc = max(1, min(cells, math.floor((w - 2 * side) / 6.2) - (1 if booklet else 0)))
	tl = max(1, min(lines, math.floor((h - 2 * side) / 10.0)))
	ex, ey = cells - tc, lines - tl
	left = (ex + 1) // 2
	right = ex - left
	if booklet and right > 0:
		left, right = left + 1, right - 1
	top = (ey + 1) // 2
	return (top, ey - top, left, right)


# Paper types: id, Thai name, English name, default margins (top, bottom, left, right). The same table as
# BrailleProfile.Papers in the translator (page size in mm, cells × lines that fit).
_IN = 25.4
_P, _L, _B = ("แนวตั้ง", "portrait"), ("แนวนอน", "landscape"), ("บุ๊กเล็ต (แผ่นแนวนอน พับครึ่ง)", "booklet (landscape sheet folded in half)")
PAPERS = tuple((pid, "%s — %s" % (th, o[0]), "%s — %s" % (en, o[1]), nice_margins(w, h, c, l, o is _B), (c, l, o is _B)) for pid, th, en, o, w, h, c, l in (
	("a4", "A4 (210 × 297 มม.)", "A4 (210 × 297 mm)", _P, 210, 297, 32, 28),
	("a4-landscape", "A4 (297 × 210 มม.)", "A4 (297 × 210 mm)", _L, 297, 210, 46, 19),
	("a3", "A3 (297 × 420 มม.)", "A3 (297 × 420 mm)", _P, 297, 420, 46, 41),
	("a3-landscape", "A3 (420 × 297 มม.)", "A3 (420 × 297 mm)", _L, 420, 297, 66, 28),
	("letter", "Letter (8.5 × 11 นิ้ว)", "Letter (8.5 × 11 in)", _P, 8.5 * _IN, 11 * _IN, 33, 26),
	("letter-landscape", "Letter (11 × 8.5 นิ้ว)", "Letter (11 × 8.5 in)", _L, 11 * _IN, 8.5 * _IN, 43, 20),
	("braille-11x11.5", "กระดาษอักษรเบรลล์ 11 × 11.5 นิ้ว", "Braille paper 11 × 11.5 in", _P, 11 * _IN, 11.5 * _IN, 43, 27),
	("braille-11.5x11", "กระดาษอักษรเบรลล์ 11.5 × 11 นิ้ว", "Braille paper 11.5 × 11 in", _L, 11.5 * _IN, 11 * _IN, 45, 26),
	("tractor-11x8.5", "กระดาษต่อเนื่อง 11 × 8.5 นิ้ว", "Tractor feed 11 × 8.5 in", _L, 11 * _IN, 8.5 * _IN, 43, 20),
	("a4-booklet", "A4 (แผ่น 297 × 210 มม. หน้าละ 148 × 210 มม.)", "A4 (sheet 297 × 210 mm, pages 148 × 210 mm)", _B, 148.5, 210, 23, 19),
	("a3-booklet", "A3 (แผ่น 420 × 297 มม. หน้าละ 210 × 297 มม.)", "A3 (sheet 420 × 297 mm, pages 210 × 297 mm)", _B, 210, 297, 33, 29),
	("letter-booklet", "Letter (แผ่น 11 × 8.5 นิ้ว หน้าละ 5.5 × 8.5 นิ้ว)", "Letter (sheet 11 × 8.5 in, pages 5.5 × 8.5 in)", _B, 5.5 * _IN, 8.5 * _IN, 21, 19),
	("tabloid-booklet", "11 × 17 นิ้ว (หน้าละ 8.5 × 11 นิ้ว)", "11 × 17 in (pages 8.5 × 11 in)", _B, 8.5 * _IN, 11 * _IN, 33, 26),
	("braille-booklet", "กระดาษอักษรเบรลล์ (แผ่น 11.5 × 11 นิ้ว หน้าละ 5.75 × 11 นิ้ว)", "Braille paper (sheet 11.5 × 11 in, pages 5.75 × 11 in)", _B, 146, 11 * _IN, 22, 26),
))

PRINT_PAGES = ("None", "Line", "TopCorner", "Both")
PRINT_PAGE_MARKER = "[[หน้า %s]]"

FLAG_TEXT = {
	"SegmentationDisputed": ("ตัวตัดคำเห็นไม่ตรงกัน", "segmentation disputed"),
	"UnknownWord": ("ไม่มีในพจนานุกรม", "not in dictionary"),
	"LowOcrConfidence": ("OCR ไม่มั่นใจ", "low OCR confidence"),
	"FormatJoined": ("รวมบรรทัดเป็นย่อหน้าเดียว (F4 แก้)", "lines joined into one paragraph (F4 to change)"),
	"FormatHeading": ("โปรแกรมเดาว่าเป็นหัวเรื่อง (F4 แก้)", "guessed heading (F4 to change)"),
	"FormatList": ("โปรแกรมเดาว่าเป็นรายการข้อ (F4 แก้)", "guessed list item (F4 to change)"),
}

# Layout corrections offered by F4 in the preview: kind, Thai, English.
LAYOUT_KINDS = (
	("body", "ย่อหน้า (บรรทัดแรกเริ่มเซลล์ที่ 3)", "paragraph (first line at cell 3)"),
	("block", "ไม่ใช่ย่อหน้า: ชิดซ้ายทุกบรรทัด", "not a paragraph: every line at cell 1"),
	("heading1", "หัวเรื่องระดับ 1 (กึ่งกลางบรรทัด)", "heading level 1 (centred)"),
	("heading2", "หัวเรื่องระดับ 2 (เริ่มเซลล์ที่ 5)", "heading level 2 (cell 5)"),
	("heading3", "หัวเรื่องระดับ 3 (เริ่มเซลล์ที่ 1)", "heading level 3 (cell 1)"),
	("list", "รายการข้อ (ข้อแรกเซลล์ที่ 1 บรรทัดต่อเซลล์ที่ 3)", "list item (cell 1, runovers at cell 3)"),
	("break", "เริ่มย่อหน้าใหม่ที่บรรทัดนี้ของต้นฉบับ", "start a paragraph at this source line"),
	("join", "รวมบรรทัดนี้ของต้นฉบับเข้ากับย่อหน้าด้านบน", "join this source line to the paragraph above"),
	("auto", "ให้โปรแกรมจัดเอง (ลบการแก้ของย่อหน้านี้)", "let the program decide (remove the correction)"),
)
FORMAT_MODES = ("Auto", "Original")
RUNNING_HEAD_MARKER = "[[หัวกระดาษ %s]]"


def cell_dots(cell: str) -> str:
	"""'⠛' -> '1245'; blank -> '0'."""
	bits = ord(cell) - 0x2800
	if not 0 <= bits <= 0xFF:
		raise ValueError("not a braille cell: %r" % cell)
	return "".join(str(d + 1) for d in range(8) if bits & (1 << d)) or "0"


def speak_cell(cell: str, thai: bool = True) -> str:
	"""Spoken form for NVDA: 'จุด 1 2 4 5' / 'ช่องว่าง'."""
	dots = cell_dots(cell)
	if dots == "0":
		return "ช่องว่าง" if thai else "blank"
	return ("จุด " if thai else "dots ") + " ".join(dots)


def cells_to_dots(cells: str) -> str:
	return "-".join(cell_dots(c) for c in cells)


def dots_to_cells(dots: str) -> str:
	out = []
	for group in dots.replace("/", "-").replace(" ", "-").split("-"):
		if not group:
			continue
		bits = 0
		for d in group:
			if d == "0":
				continue
			if not "1" <= d <= "8":
				raise ValueError("invalid dot %r" % d)
			bits |= 1 << (int(d) - 1)
		out.append(chr(0x2800 + bits))
	return "".join(out)


class ChordAccumulator:
	"""Collects simultaneously pressed braille keys; a cell is produced when all keys are released.

	key_down/key_up take lower-case key names ('f', 'd', ..., ';'). Returns the finished cell from
	key_up when the last key of a chord is released, otherwise None.
	"""

	def __init__(self, eight_dot: bool = False):
		self.eight_dot = eight_dot
		self._down: set[str] = set()
		self._bits = 0

	@staticmethod
	def is_braille_key(key: str) -> bool:
		return key in CHORD_BITS

	def key_down(self, key: str) -> bool:
		if key not in CHORD_BITS or (not self.eight_dot and key in ("a", ";")):
			return False
		self._down.add(key)
		self._bits |= CHORD_BITS[key]
		return True

	def key_up(self, key: str) -> str | None:
		if key not in self._down:
			return None
		self._down.discard(key)
		if self._down:
			return None
		bits, self._bits = self._bits, 0
		return chr(0x2800 + bits) if bits else None

	def reset(self) -> None:
		self._down.clear()
		self._bits = 0


class CellEditor:
	"""The braille being typed in the correction dialog (six-key entry)."""

	def __init__(self, initial: str = ""):
		self.cells = list(initial)

	def add(self, cell: str) -> str:
		self.cells.append(cell)
		return cell

	def space(self) -> str:
		return self.add(BLANK)

	def backspace(self) -> str | None:
		return self.cells.pop() if self.cells else None

	@property
	def text(self) -> str:
		return "".join(self.cells)

	@property
	def dots(self) -> str:
		return cells_to_dots(self.text) if self.cells else ""


def offset_to_para_col(text: str, offset: int) -> tuple[int, int]:
	"""Converts a UTF-16 offset in the source text into (paragraph, column), ignoring CR.

	NVDA moves reliably by paragraph and character, while raw offsets drift on CRLF documents.
	"""
	para = col = 0
	units = 0
	for ch in text:
		if units >= offset:
			break
		units += 2 if ord(ch) > 0xFFFF else 1
		if ch == "\n":
			para += 1
			col = 0
		elif ch != "\r":
			col += 1
	return para, col


class PreviewModel:
	"""Text shown in the preview dialog and the map from (line, column) back to the source.

	Built from the service's translate result. Each braille line becomes one text line; a page
	separator line is inserted between pages.
	"""

	def __init__(self, result: dict, page_label: str = "หน้า"):
		self.result = result
		self.rows: list[dict | None] = []   # per text line: braille line dict, or None for separators
		self.row_page: list[int] = []
		lines: list[str] = []
		for pi, page in enumerate(result.get("pages", [])):
			if pi > 0:
				# An empty line only: text such as "--- Page 2 ---" shows as junk cells on a braille display.
				lines.append("")
				self.rows.append(None)
				self.row_page.append(page["number"])
			for ln in page["lines"]:
				lines.append(ln["cells"].rstrip(BLANK))
				self.rows.append(ln)
				self.row_page.append(page["number"])
		self.text = "\n".join(lines)
		self.review = result.get("review", [])

	@property
	def page_count(self) -> int:
		return len(self.result.get("pages", []))

	def line_in_page(self, row: int) -> int:
		"""1-based braille line number within its page (layout lines count, as on paper)."""
		page = self.row_page[row]
		n = 0
		for r in range(row + 1):
			if self.row_page[r] == page and self.rows[r] is not None:
				n += 1
		return n

	def source_at(self, row: int, col: int) -> int:
		"""Source offset for a caret position, or -1 (separator, indent, page number)."""
		if not 0 <= row < len(self.rows) or self.rows[row] is None:
			return -1
		spans = self.rows[row]["spans"]
		for s in spans:
			if s["cell"] <= col < s["cell"] + max(1, s["cells"]):
				return s["start"]
		# Caret on a blank between words: use the next word on the line, else the previous one.
		after = [s for s in spans if s["cell"] >= col]
		if after:
			return after[0]["start"]
		return spans[-1]["start"] if spans else -1

	def span_at(self, row: int, col: int) -> dict | None:
		if not 0 <= row < len(self.rows) or self.rows[row] is None:
			return None
		for s in self.rows[row]["spans"]:
			if s["cell"] <= col < s["cell"] + max(1, s["cells"]):
				return s
		return None

	def position_text(self, row: int, col: int, thai: bool = True) -> str:
		if not 0 <= row < len(self.rows) or self.rows[row] is None:
			return ""
		page, line = self.row_page[row], self.line_in_page(row)
		if thai:
			return "หน้า %d บรรทัด %d ช่อง %d" % (page, line, col + 1)
		return "page %d line %d cell %d" % (page, line, col + 1)


def review_label(item: dict, thai: bool = True) -> str:
	reasons = [FLAG_TEXT.get(f, (f, f))[0 if thai else 1] for f in item.get("flags", [])]
	return "%s — %s" % (item.get("text", ""), ", ".join(reasons))


def summary_text(result: dict, thai: bool = True) -> str:
	st = result.get("stats", {})
	pages, lines = st.get("pages", 0), st.get("lines", 0)
	review = len(result.get("review", []))
	applied = len(result.get("appliedRuleIds", []))
	if thai:
		parts = ["%d หน้า %d บรรทัด" % (pages, lines)]
		if review:
			parts.append("ต้องตรวจ %d คำ" % review)
		if applied:
			parts.append("ใช้คำแก้ %d ครั้ง" % applied)
		if st.get("hardSplits"):
			parts.append("ตัดกลางคำ %d ครั้ง" % st["hardSplits"])
		fmt = format_summary(st.get("format", {}), True)
		if fmt:
			parts.append(fmt)
	else:
		parts = ["%d pages, %d lines" % (pages, lines)]
		if review:
			parts.append("%d words to review" % review)
		if applied:
			parts.append("%d corrections applied" % applied)
		if st.get("hardSplits"):
			parts.append("%d hard word splits" % st["hardSplits"])
		fmt = format_summary(st.get("format", {}), False)
		if fmt:
			parts.append(fmt)
	return ", ".join(parts)


_FORMAT_NAMES = (
	("spacesCollapsed", "ยุบช่องว่าง", "spaces collapsed"), ("linesJoined", "รวมบรรทัด", "lines joined"),
	("headings", "หัวเรื่อง", "headings"), ("listItems", "รายการ", "list items"), ("blocks", "ชิดซ้าย", "flush left"),
	("overrides", "แก้เอง", "corrected"),
)


def format_summary(stats: dict, thai: bool = True) -> str:
	"""'จัดรูปแบบ: ยุบช่องว่าง 14 · รวมบรรทัด 6 …' from the translate result's stats.format."""
	parts = ["%s %d" % (th if thai else en, stats[k]) for k, th, en in _FORMAT_NAMES if stats.get(k)]
	if not parts:
		return ""
	return ("จัดรูปแบบ: " if thai else "layout: ") + " · ".join(parts)


def key_of(text: str) -> str:
	"""Key of a layout correction: the first 30 characters of a paragraph, spaces collapsed (as the translator)."""
	import re
	t = re.sub(r"\s+", " ", text or "").strip()
	return t[:30]


def source_line_key(text: str, at: int) -> str:
	"""Key of the source line containing offset at."""
	if not text or not 0 <= at < len(text):
		return ""
	a = text.rfind("\n", 0, at) + 1
	b = text.find("\n", a)
	if b < 0:
		b = len(text)
	return key_of(text[a:b])


def layout_keys(result: dict, text: str, line: dict, at: int) -> tuple[str, str]:
	"""(key of the paragraph's first source line, key of the source line at the caret) for an F4 correction."""
	para = line.get("paragraph", -1)
	start = at
	for page in result.get("pages", []):
		for ln in page["lines"]:
			if ln.get("paragraph", -1) == para and para >= 0:
				starts = [s["start"] for s in ln["spans"] if s.get("length", 0) > 0]
				if starts:
					start = min(starts)
					return source_line_key(text, start), source_line_key(text, at)
	return source_line_key(text, start), source_line_key(text, at)


def session_rule(word: str, kind: str, result: str, table: str) -> dict:
	"""A 'this session only' correction, sent with each request as a document rule."""
	return {
		"Kind": kind, "Source": word, "Result": result,
		"Table": table if kind == "Braille" else "*",
		"Scope": "Once", "Status": "Active",
	}


def validate_word(word: str) -> str:
	w = word.strip()
	if not w:
		raise ValueError("empty word")
	if any(ch.isspace() for ch in w):
		raise ValueError("a correction must be a single word")
	return w


# ---------- documents and braille files ----------
BRAILLE_EXTENSIONS = (".brf", ".pef")
DOCUMENT_EXTENSIONS = (".pdf", ".epub", ".docx", ".html", ".htm", ".xhtml", ".md", ".txt", ".opf", ".xml", ".zip",
	".png", ".jpg", ".jpeg", ".tif", ".tiff", ".bmp")
OPEN_WILDCARD = (
	"Documents|*.pdf;*.epub;*.docx;*.html;*.htm;*.xhtml;*.md;*.txt;ncc.html;*.opf;*.xml;*.zip;*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp|"
	"Braille (BRF, PEF)|*.brf;*.pef|All files|*.*"
)


def is_braille_file(path: str) -> bool:
	return path.lower().endswith(BRAILLE_EXTENSIONS)


def import_summary(imp: dict) -> str:
	"""Short spoken summary of an import: format, pages read with OCR, and the first warnings."""
	parts = [imp.get("format", "")]
	if imp.get("ocrPages"):
		parts.append(f"OCR {len(imp['ocrPages'])}")
	parts.extend(imp.get("warnings", [])[:2])
	return ". ".join(p for p in parts if p)


# ---------- Typhoon OCR ----------
TYPHOON_GUIDE_URL = "https://github.com/9Peera/BrailleTranslation/blob/main/docs/typhoon-ocr.md"
TYPHOON_KEY_URL = "https://playground.opentyphoon.ai"
OCR_ENGINES = ("auto", "typhoon", "tesseract", "none")


def next_print_page(text: str) -> str:
	"""The page after the last [[หน้า n]] marker in text ("1" if none; the same label if it is not a number)."""
	import re
	ms = re.findall(r"\[\[\s*(?:หน้าตาดี|หน้าอ้างอิงตาดี|หน้า|page|p)\s*([^\]\s]{1,12})\s*\]\]", text or "", re.I)
	if not ms:
		return "1"
	last = ms[-1].translate({0x0E50 + i: ord("0") + i for i in range(10)})
	return str(int(last) + 1) if last.isdigit() else ms[-1]


# ---------- problem reports ----------
SUPPORT_EMAIL = "9peera@gmail.com"
_BROWSERS = ("chrome", "msedgehtm", "firefox", "brave", "opera", "ie.http", "vivaldi", "html")
_SECRET = ("key", "token", "password", "secret", "protected")


def is_browser(prog_id_or_command: str) -> bool:
	s = (prog_id_or_command or "").lower()
	return any(b in s for b in _BROWSERS)


def mail_program_registered() -> bool:
	"""True when mailto: links open a mail program (Outlook, Thunderbird, Windows Mail), not a browser."""
	try:
		import winreg
	except ImportError:
		return False
	try:
		with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\mailto\UserChoice") as k:
			prog = winreg.QueryValueEx(k, "ProgId")[0]
			if prog:
				return not is_browser(prog)
	except OSError:
		pass
	try:
		with winreg.OpenKey(winreg.HKEY_CLASSES_ROOT, r"mailto\shell\open\command") as k:
			cmd = winreg.QueryValueEx(k, "")[0]
			return bool(cmd) and not is_browser(cmd)
	except OSError:
		return False


def report_settings(conf) -> dict:
	"""Settings for a problem report, as text; nothing that looks secret."""
	out = {}
	for k in conf:
		if k == "reportContact" or any(w in k.lower() for w in _SECRET):
			continue
		out[k] = str(conf[k])
	return out
