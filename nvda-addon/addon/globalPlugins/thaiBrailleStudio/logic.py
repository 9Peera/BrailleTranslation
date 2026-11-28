# -*- coding: utf-8 -*-
# ThaiBraille Studio NVDA add-on — pure logic (no NVDA or wx imports, unit-tested outside NVDA).
# Copyright (C) 2026 Peera Pilarit. Licensed under the GNU General Public License version 2.
"""Six-key chord entry, braille preview model and source mapping used by the NVDA add-on."""
from __future__ import annotations

BLANK = "⠀"

# Perkins-style keys on a computer keyboard: F=1 D=2 S=3 J=4 K=5 L=6, A=7, ;=8.
CHORD_BITS = {"f": 1, "d": 2, "s": 4, "j": 8, "k": 16, "l": 32, "a": 64, ";": 128}

TABLES = (
	("th-g0.utb", "ไทยไม่ย่อ", "Thai uncontracted"),
	("th-g1.utb", "ไทยย่อบางส่วน", "Thai partly contracted"),
	("th-g2.ctb", "ไทยย่อเต็ม", "Thai fully contracted"),
)

PAPERS = (
	("braille-11x11.5", "กระดาษเบรลล์ 11 x 11.5 นิ้ว", "Braille paper 11 x 11.5 in"),
	("a4", "A4 แนวตั้ง", "A4 portrait"),
	("a4-landscape", "A4 แนวนอน", "A4 landscape"),
	("letter", "Letter", "Letter"),
	("tractor-11x8.5", "กระดาษต่อเนื่อง 11 x 8.5 นิ้ว", "Tractor feed 11 x 8.5 in"),
)

FLAG_TEXT = {
	"SegmentationDisputed": ("ตัวตัดคำเห็นไม่ตรงกัน", "segmentation disputed"),
	"UnknownWord": ("ไม่มีในพจนานุกรม", "not in dictionary"),
	"LowOcrConfidence": ("OCR ไม่มั่นใจ", "low OCR confidence"),
}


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
				lines.append("--- %s %d ---" % (page_label, page["number"]))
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
	else:
		parts = ["%d pages, %d lines" % (pages, lines)]
		if review:
			parts.append("%d words to review" % review)
		if applied:
			parts.append("%d corrections applied" % applied)
		if st.get("hardSplits"):
			parts.append("%d hard word splits" % st["hardSplits"])
	return ", ".join(parts)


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
