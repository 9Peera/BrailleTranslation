# -*- coding: utf-8 -*-
"""Tests for the ThaiBraille Studio NVDA add-on that run without NVDA.

1. Pure logic (chords, preview model, source mapping).
2. Packaging checks (Thai catalogue complete, client copy in sync, .mo compiles, add-on zip layout).
3. The real add-on modules imported against minimal NVDA/wx stand-ins, driving the full flow
   against a running BrailleCore service (tbs). Set TBS_EXE, or it looks for a built tbs.

Run: python nvda-addon/tests/test_logic.py
"""
import importlib
import os
import re
import sys
import tempfile
import threading
import time
import types
import zipfile

if hasattr(sys.stdout, "reconfigure"):
	sys.stdout.reconfigure(encoding="utf-8", errors="replace")  # Windows consoles default to cp1252

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
REPO = os.path.dirname(ROOT)
PKG_DIR = os.path.join(ROOT, "addon", "globalPlugins", "thaiBrailleStudio")
sys.path.insert(0, ROOT)
sys.path.insert(0, os.path.join(ROOT, "addon", "globalPlugins"))

results = []


def test(fn):
	try:
		fn()
		results.append((fn.__name__, None))
		print("  ✓ " + fn.__name__)
	except Exception as e:  # noqa: BLE001
		import traceback
		results.append((fn.__name__, e))
		print("  ✗ %s\n      %s" % (fn.__name__, traceback.format_exc().strip().replace("\n", "\n      ")))
	return fn


# ---------------------------------------------------------------- NVDA / wx stand-ins
def install_stubs():
	import builtins
	builtins._ = lambda s: s
	mods = {}

	def mod(name, **attrs):
		m = types.ModuleType(name)
		m.__dict__.update(attrs)
		sys.modules[name] = m
		mods[name] = m
		return m

	mod("addonHandler", initTranslation=lambda: None)
	spoken = []
	browsed = []
	mod("ui", message=lambda s: spoken.append(s), browseableMessage=lambda text, title=None, *a, **k: browsed.append((text, title)))

	class Section(dict):
		pass

	class Conf(dict):
		def __init__(self):
			super().__init__()
			self.spec = {}

		def __getitem__(self, k):
			if k not in self:
				spec = self.spec[k]
				sec = Section()
				for key, v in spec.items():
					m = re.match(r"(\w+)\(default=([^,)]*)", v)
					kind, default = m.group(1), m.group(2).strip("'")
					sec[key] = {"integer": int, "boolean": lambda x: x == "True"}.get(kind, str)(default)
				dict.__setitem__(self, k, sec)
			return dict.__getitem__(self, k)

	mod("config", conf=Conf())
	mod("globalPluginHandler", GlobalPlugin=type("GlobalPlugin", (), {"__init__": lambda self: None, "terminate": lambda self: None}))
	mod("logHandler", log=types.SimpleNamespace(warning=print, error=print, debugWarning=lambda *a, **k: None))

	def script(**kw):
		def deco(f):
			f.scriptInfo = kw
			return f
		return deco
	mod("scriptHandler", script=script)
	mod("languageHandler", getLanguage=lambda: "th")
	focus = {}
	mod("api", getFocusObject=lambda: focus["obj"], getClipData=lambda: focus.get("clip", ""))
	mod("textInfos", POSITION_SELECTION="selection", POSITION_ALL="all", UNIT_PARAGRAPH="paragraph",
		UNIT_CHARACTER="character", TextInfo=object)

	class W:
		def __init__(self, *a, **k):
			pass
	wx = mod("wx", Dialog=W, TextCtrl=W, CallAfter=lambda f, *a, **k: f(*a, **k), CallLater=lambda ms, f, *a: f(*a))
	wx.__getattr__ = lambda name: 0  # constants such as wx.ID_OK
	gui = mod("gui", mainFrame=types.SimpleNamespace(prePopup=lambda: None, postPopup=lambda: None))
	sd = mod("gui.settingsDialogs", NVDASettingsDialog=types.SimpleNamespace(categoryClasses=[]), SettingsPanel=W)
	gh = mod("gui.guiHelper", BoxSizerHelper=W, ButtonHelper=W, BORDER_FOR_DIALOGS=10)
	nc = mod("gui.nvdaControls")
	gui.settingsDialogs, gui.guiHelper, gui.nvdaControls = sd, gh, nc
	return spoken, focus, browsed


class FakeTextInfo:
	"""Paragraph/character based TextInfo over a string, like NVDA's for Notepad."""

	def __init__(self, text, start=0, end=None, log=None):
		self.full, self.start, self.end = text, start, len(text) if end is None else end
		self.log = log if log is not None else []

	@property
	def text(self):
		return self.full[self.start:self.end]

	@property
	def isCollapsed(self):
		return self.start == self.end

	def copy(self):
		return FakeTextInfo(self.full, self.start, self.end, self.log)

	def collapse(self):
		self.end = self.start

	def move(self, unit, n):
		pos = self.start
		for _i in range(n):
			if unit == "paragraph":
				nxt = self.full.find("\n", pos)
				pos = len(self.full) if nxt < 0 else nxt + 1
			else:
				pos += 1
				if self.full[pos - 1:pos + 1] == "\r\n":
					pos += 1
		self.start = self.end = pos
		return n

	def updateCaret(self):
		self.log.append(self.start)


class FakeObj:
	def __init__(self, text, selection=None):
		self.text, self.selection, self.moves = text, selection, []
		self.appModule = types.SimpleNamespace(appName="notepad")
		self.name = "test.txt - Notepad"
		self.treeInterceptor = None

	def makeTextInfo(self, pos):
		if pos == "selection":
			s, e = self.selection or (0, 0)
			return FakeTextInfo(self.text, s, e, self.moves)
		return FakeTextInfo(self.text, 0, None, self.moves)

	def setFocus(self):
		pass


spoken, focus, browsed = install_stubs()
logic = importlib.import_module("thaiBrailleStudio.logic")


# ---------------------------------------------------------------- logic
@test
def chord_accumulator_six_keys():
	c = logic.ChordAccumulator()
	for k in "fdjk":
		assert c.key_down(k)
	assert c.key_up("f") is None and c.key_up("d") is None and c.key_up("j") is None
	assert c.key_up("k") == "⠛"
	assert not c.key_down("a"), "dot 7 only in eight-dot mode"
	assert not c.key_down("x")
	c8 = logic.ChordAccumulator(eight_dot=True)
	c8.key_down("a"); c8.key_down(";")
	c8.key_up("a")
	assert c8.key_up(";") == chr(0x2800 + 64 + 128)


@test
def cell_editor_and_speech():
	e = logic.CellEditor()
	e.add("⠛"); e.space(); e.add("⠥")
	assert e.text == "⠛⠀⠥" and e.dots == "1245-0-136"
	assert e.backspace() == "⠥"
	assert logic.speak_cell("⠛") == "จุด 1 2 4 5"
	assert logic.speak_cell("⠀") == "ช่องว่าง"
	assert logic.speak_cell("⠛", thai=False) == "dots 1 2 4 5"
	assert logic.dots_to_cells("1245-136-0") == "⠛⠥⠀"
	assert logic.cells_to_dots(logic.dots_to_cells("2345-16-1245")) == "2345-16-1245"


@test
def offset_to_para_col_ignores_cr():
	t = "ab\r\ncd\nef"
	assert logic.offset_to_para_col(t, 0) == (0, 0)
	assert logic.offset_to_para_col(t, 4) == (1, 0)
	assert logic.offset_to_para_col(t, 5) == (1, 1)
	assert logic.offset_to_para_col(t, 8) == (2, 1)


SAMPLE = {
	"pages": [
		{"number": 1, "lines": [
			{"cells": "⠀⠀⠛⠥⠀", "spans": [{"cell": 2, "cells": 2, "start": 0, "length": 3, "flags": [], "ruleId": None}]},
			{"cells": "⠁⠃⠀⠉", "spans": [
				{"cell": 0, "cells": 2, "start": 4, "length": 2, "flags": ["SegmentationDisputed"], "ruleId": None},
				{"cell": 3, "cells": 1, "start": 7, "length": 1, "flags": [], "ruleId": 5}]},
		]},
		{"number": 2, "lines": [{"cells": "⠉", "spans": [{"cell": 0, "cells": 1, "start": 9, "length": 1, "flags": [], "ruleId": None}]}]},
	],
	"review": [{"start": 4, "length": 2, "text": "ถูก", "kind": "ThaiWord", "flags": ["SegmentationDisputed"]}],
	"appliedRuleIds": [5], "stats": {"pages": 2, "lines": 3, "hardSplits": 0},
}


@test
def preview_model_text_and_mapping():
	m = logic.PreviewModel(SAMPLE)
	assert m.text.split("\n") == ["⠀⠀⠛⠥", "⠁⠃⠀⠉", "", "⠉"]
	assert m.source_at(0, 2) == 0 and m.source_at(0, 3) == 0
	assert m.source_at(0, 0) == 0, "indent maps to the first word"
	assert m.source_at(1, 2) == 7, "blank maps to the next word"
	assert m.source_at(2, 0) == -1, "page separator"
	assert m.source_at(3, 0) == 9
	assert m.position_text(3, 0) == "หน้า 2 บรรทัด 1 ช่อง 1"
	assert m.position_text(1, 3, thai=False) == "page 1 line 2 cell 4"
	assert m.span_at(1, 1)["start"] == 4


@test
def summary_and_review_labels():
	assert logic.summary_text(SAMPLE) == "2 หน้า 3 บรรทัด, ต้องตรวจ 1 คำ, ใช้คำแก้ 1 ครั้ง"
	assert logic.review_label(SAMPLE["review"][0]) == "ถูก — ตัวตัดคำเห็นไม่ตรงกัน"
	assert logic.review_label(SAMPLE["review"][0], thai=False) == "ถูก — segmentation disputed"


@test
def layout_corrections_and_format_summary():
	assert logic.format_summary({"spacesCollapsed": 3, "linesJoined": 2, "headings": 0}) == "จัดรูปแบบ: ยุบช่องว่าง 3 · รวมบรรทัด 2"
	assert logic.format_summary({}) == ""
	assert logic.key_of("  บทที่   1\tเริ่ม ") == "บทที่ 1 เริ่ม"
	text = "บรรทัดหนึ่ง\nบรรทัด   สอง ต่อ\nสาม"
	assert logic.source_line_key(text, text.index("สอง")) == "บรรทัด สอง ต่อ"
	result = {"pages": [{"lines": [
		{"paragraph": 0, "spans": [{"start": 0, "length": 5}]},
		{"paragraph": 0, "spans": [{"start": text.index("สอง"), "length": 3}]},
	]}]}
	para, line = logic.layout_keys(result, text, result["pages"][0]["lines"][1], text.index("สอง"))
	assert (para, line) == ("บรรทัดหนึ่ง", "บรรทัด สอง ต่อ"), (para, line)
	assert [k[0] for k in logic.LAYOUT_KINDS][-1] == "auto"


@test
def validate_word_rejects_phrases():
	assert logic.validate_word(" ตาก ") == "ตาก"
	for bad in ("", "สอง คำ"):
		try:
			logic.validate_word(bad)
			raise AssertionError("accepted %r" % bad)
		except ValueError:
			pass


# ---------------------------------------------------------------- packaging
@test
def translation_choices():
	from thaiBrailleStudio import logic as m
	assert m.thai_table("g1") == "th-g1.utb" and m.thai_table("g2") == "th-g2.ctb"
	assert m.thai_table("g1", "ueb-g2") == "th-g1-ueb-g2.ctb" and m.thai_table("g2", "ueb-g1") == "th-g2-ueb-g1.ctb"
	assert m.split_thai("th-g0-comp.ctb") == ("g0", "comp") and m.split_thai("lo-g1.utb") is None
	assert m.LANGUAGES[m.language_of("ko-2006-g2.ctb")][0] == "ko" and m.language_of("th-g2-ebae-g2.ctb") == 0
	assert m.describe_table("th-g1-ueb-g2.ctb") == "ไทยเกรด 1 + อังกฤษ UEB เกรด 2 (ย่อ)"
	assert m.describe_table("id-g1.utb", thai=False) == "Indonesian uncontracted"
	assert m.next_preset("th-g1.utb") == "th-g1-ueb-g2.ctb" and m.next_preset(m.PRESETS[-1]) == m.PRESETS[0]
	assert all(m.is_known_table(t) for t in m.PRESETS) and not m.is_known_table("xx.utb")
	tables = os.listdir(os.path.join(ROOT, "..", "data", "tables"))
	for lang in m.LANGUAGES:
		for t in lang[3]:
			assert t[0] in tables, t[0]
	for g, _a, _b in m.THAI_GRADES:
		for e, _c, _d in m.ENGLISH:
			assert m.thai_table(g, e) in tables, (g, e)


@test
def back_review_section():
	from thaiBrailleStudio import logic as m
	assert m.back_review_text([]) == ""
	t = m.back_review_text([{"text": "กด", "alternative": "good"}])
	assert "1 คำ" in t and "กด (หรือ good)" in t
	assert "good" in m.back_review_text([{"text": "กด", "alternative": "good"}], thai=False)


@test
def flexible_page_layout():
	from thaiBrailleStudio import logic as m
	# A4 holds 32 × 28; a 30-cell text placed left leaves 2 cells on the right, placed right the reverse
	f = m.page_fit("a4", 30, 0, "Left", "Paper")
	assert (f["left"], f["right"], f["cells"]) == (0, 2, 30), f
	f = m.page_fit("a4", 30, 0, "Right", "Paper")
	assert (f["left"], f["right"]) == (2, 0), f
	# moving the top margin up gives the room to the bottom, the text keeps its lines
	f = m.page_fit("a4", 0, 26, "Paper", "Custom", 0, 0)
	assert (f["top"], f["bottom"], f["lines"]) == (0, 2, 26), f
	f = m.page_fit("a4", 0, 26, "Paper", "Custom", 0, 9)
	assert (f["top"], f["bottom"]) == (2, 0), f        # a margin larger than the room is held to it
	# the paper default: balanced margins; too large is reduced
	t, b, l, r = m.PAPERS[0][3]
	f = m.page_fit("a4")
	assert (f["top"], f["bottom"], f["left"], f["right"]) == (t, b, l, r)
	f = m.page_fit("a4", 99, 0)
	assert f["cells"] == 32 and f["clamped"] and f["left"] == 0 and f["right"] == 0
	assert "ขอบซ้าย 0 ขวา 0" in m.describe_fit(f)


def source_msgids():
	ids = set()
	for name in os.listdir(PKG_DIR):
		if name.endswith(".py") and name != "tbs_client.py":
			with open(os.path.join(PKG_DIR, name), encoding="utf-8") as f:
				ids.update(m.group(1) for m in re.finditer(r'\b_\(\s*"((?:[^"\\]|\\.)*)"', f.read()))
	return ids


@test
def thai_catalogue_is_complete():
	import build_addon
	po = build_addon.parse_po(os.path.join(ROOT, "addon", "locale", "th", "LC_MESSAGES", "nvda.po"))
	missing = sorted(i for i in source_msgids() if not po.get(i))
	assert not missing, "untranslated: %s" % missing
	unused = sorted(k for k in po if k and k not in source_msgids())
	assert not unused, "stale entries: %s" % unused
	for k, v in po.items():
		assert set(re.findall(r"\{\w+\}", k)) == set(re.findall(r"\{\w+\}", v)), "placeholders differ: %r" % k


@test
def mo_file_loads_with_gettext():
	import gettext
	import build_addon
	with tempfile.TemporaryDirectory() as d:
		os.makedirs(os.path.join(d, "th", "LC_MESSAGES"))
		po = build_addon.parse_po(os.path.join(ROOT, "addon", "locale", "th", "LC_MESSAGES", "nvda.po"))
		build_addon.write_mo(po, os.path.join(d, "th", "LC_MESSAGES", "nvda.mo"))
		t = gettext.translation("nvda", localedir=d, languages=["th"])
		assert t.gettext("Translating to braille") == "กำลังแปลเป็นอักษรเบรลล์"
		assert t.gettext("Saved {file}").format(file="x") == "บันทึกแล้ว x"


@test
def add_on_package_layout():
	import build_addon
	with tempfile.TemporaryDirectory() as d:
		path = build_addon.build(d, None)
		names = set(zipfile.ZipFile(path).namelist())
	for required in ("manifest.ini", "locale/th/manifest.ini", "locale/th/LC_MESSAGES/nvda.mo",
			"globalPlugins/thaiBrailleStudio/__init__.py", "globalPlugins/thaiBrailleStudio/tbs_client.py",
			"doc/th/readme.html", "doc/en/readme.html"):
		assert required in names, "missing " + required
	assert not any(n.endswith((".pyc", ".po")) for n in names)
	with open(os.path.join(REPO, "clients", "python", "tbs_client.py"), "rb") as a, open(os.path.join(PKG_DIR, "tbs_client.py"), "rb") as b:
		assert a.read() == b.read(), "add-on client copy is out of sync"


@test
def all_modules_compile():
	import py_compile
	for name in os.listdir(PKG_DIR):
		if name.endswith(".py"):
			py_compile.compile(os.path.join(PKG_DIR, name), doraise=True)


@test
def dialogs_and_settings_import():
	dialogs = importlib.import_module("thaiBrailleStudio.dialogs")
	settings = importlib.import_module("thaiBrailleStudio.settings")
	assert dialogs.VK_TO_KEY[0x46] == "f" and dialogs.VK_TO_KEY[0xBA] == ";"
	assert dialogs.CorrectionDialog.SCOPES == ("Once", "User", "Organization")
	assert settings.PAGE_NUMBERS == ("None", "BottomRight", "TopRight", "TopLeft")


# ---------------------------------------------------------------- full flow with a real service
def find_tbs():
	if os.environ.get("TBS_EXE"):
		return os.environ["TBS_EXE"]
	exe = "tbs.exe" if sys.platform == "win32" else "tbs"
	for rel in (("dist", "tbs", exe), ("src", "BrailleCore.Cli", "bin", "Release", "net8.0", exe),
			("src", "BrailleCore.Cli", "bin", "Debug", "net8.0", exe)):
		p = os.path.join(REPO, *rel)
		if os.path.isfile(p):
			return p
	return None


TBS = find_tbs()


@test
def plugin_flow_against_real_service():
	if not TBS:
		print("      (skipped: no tbs build found; set TBS_EXE)")
		return
	import uuid
	plugin_mod = importlib.import_module("thaiBrailleStudio")
	conf = plugin_mod.conf()
	conf["serverPath"] = TBS
	conf["width"] = 14
	conf["lines"] = 25
	conf["reviewMarks"] = False
	client_mod = importlib.import_module("thaiBrailleStudio.tbs_client")
	pipe = "tbs-addon-" + uuid.uuid4().hex[:8]
	orig = client_mod.BrailleCoreClient.__init__

	def init(self, pipe_name=None, server_exe=None, timeout=4.0):
		orig(self, pipe_name=pipe, server_exe=server_exe, timeout=timeout)
	client_mod.BrailleCoreClient.__init__ = init
	plugin_mod.BrailleCoreClient = client_mod.BrailleCoreClient

	p = plugin_mod.GlobalPlugin()
	shown = []
	p.show_preview = lambda doc, result: shown.append((doc, result))
	text = "บรรทัดแรก\r\nนักเรียนอ่านหนังสือ ถูกวาง ตาก"
	focus["obj"] = FakeObj(text)
	try:
		p.script_translateDocument(None)
		deadline = time.time() + 30
		while not shown and time.time() < deadline:
			time.sleep(0.05)
		assert shown, "no preview; spoken=%s" % spoken[-3:]
		doc, result = shown[-1]
		model = logic.PreviewModel(result)
		assert all(len(line) <= 2 + 14 for line in model.text.split("\n")), "14 characters of text after the 2-cell left margin"
		assert [r["text"] for r in result["review"] if r.get("kind") != "format"] == ["ถูก", "วาง"]

		# Go to source: caret on the second braille line, first cell -> "นักเรียน" in paragraph 2
		# The second text line (after the top margin and the page number at the top right, the defaults)
		text_rows = [i for i, r in enumerate(model.rows) if r and r["spans"]]
		offset = model.source_at(text_rows[1], 0)
		assert offset == text.index("นักเรียน"), offset
		assert doc.move_caret(offset)
		assert focus["obj"].moves[-1] == text.index("นักเรียน"), focus["obj"].moves

		# Session correction (six-key dots) for ตาก, then translate again: the override is used
		before = result
		p.add_correction("ตาก", "Braille", "1-12-14", "Once")
		shown.clear()
		p.translate(doc, lambda r: shown.append((doc, r)))
		deadline = time.time() + 30
		while not shown and time.time() < deadline:
			time.sleep(0.05)
		after = shown[-1][1]
		cells_after = "".join(l["cells"] for pg in after["pages"] for l in pg["lines"])
		assert "⠁⠃⠉" in cells_after, cells_after
		assert len(after["appliedRuleIds"]) == 1
		assert before is not after

		# Selection only: translate just the selected word, caret mapping relative to the selection
		sel_start = text.index("หนังสือ")
		focus["obj"] = FakeObj(text, selection=(sel_start, sel_start + len("หนังสือ")))
		shown.clear()
		p.script_translateDocument(None)
		deadline = time.time() + 30
		while not shown and time.time() < deadline:
			time.sleep(0.05)
		doc2, r2 = shown[-1]
		assert doc2.text == "หนังสือ"
		assert doc2.move_caret(0) and focus["obj"].moves[-1] == sel_start

		# Empty document: nothing sent to the service
		focus["obj"] = FakeObj("   ")
		p.script_translateDocument(None)
		assert spoken[-1] == "No text to translate here"

		# NVDA+Alt+O with a Word document: imported, translated with headings, preview without a source to jump to
		fixtures = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "tests", "fixtures", "import")
		shown.clear()
		p.open_document(os.path.join(fixtures, "sample.docx"))
		deadline = time.time() + 60
		while not shown and time.time() < deadline:
			time.sleep(0.05)
		assert shown, "no preview after import; spoken=%s" % spoken[-3:]
		doc3, r3 = shown[-1]
		assert doc3.text.startswith("# อักษรเบรลล์ไทย") and doc3.start is None
		heading = next(ln for ln in r3["pages"][0]["lines"] if ln["spans"])
		# as you see (default): page number on line 1 cell 1, no margin; the heading centred in the text area
		lines3 = [ln["cells"] for ln in r3["pages"][0]["lines"]]
		assert lines3[0].startswith("⠼") and heading["cells"].startswith("⠀"), "as you see, heading centred: %r" % lines3[:4]
		assert len(lines3) == r3["pages"][0].get("lineCount", len(lines3)) and len(set(len(pg["lines"]) for pg in r3["pages"])) == 1, "full pages"

		# NVDA+Alt+O with a BRF file: read back as print in a browseable window
		brf = p.client().translate("อักษรเบรลล์ไทย\nนักเรียนอ่านหนังสือ", outputs=["brf"], width=30, format="Original")["brf"]
		import tempfile
		path = os.path.join(tempfile.mkdtemp(), "a.brf")
		with open(path, "w", encoding="ascii", newline="") as f:
			f.write(brf)
		browsed.clear()
		p.open_document(path)
		deadline = time.time() + 60
		while not browsed and time.time() < deadline:
			time.sleep(0.05)
		assert browsed and browsed[-1][0] == "อักษรเบรลล์ไทย\nนักเรียนอ่านหนังสือ", browsed
	finally:
		try:
			p.client().call("shutdown")
		except Exception:  # noqa: BLE001
			pass
		p.terminate()


failed = [n for n, e in results if e]
print("\n%d passed, %d failed" % (len(results) - len(failed), len(failed)))
sys.exit(1 if failed else 0)
