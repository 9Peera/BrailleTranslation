# -*- coding: utf-8 -*-
# ThaiBraille Studio NVDA add-on.
# Copyright (C) 2026 Peera Pilarit. Licensed under the GNU General Public License version 2.
"""Translate text from any application (Notepad, Notepad++, Word, browsers) into Thai braille with
BrailleCore, review it in an accessible preview that braille displays show cell for cell, jump back
to the source word with routing keys or Enter, correct words with six-key entry or by typing the
right word, and save BRF/PEF files for embossers."""
from __future__ import annotations

import os
import threading

import addonHandler
import api
import config
import globalPluginHandler
import gui
import textInfos
import ui
import wx
from logHandler import log
from scriptHandler import script

from . import logic
from .tbs_client import BrailleCoreClient, BrailleCoreError

addonHandler.initTranslation()

CONF_SECTION = "thaiBrailleStudio"
CONF_SPEC = {
	"serverPath": "string(default='')",
	"table": "string(default='th-g1.utb')",
	"thaiTable": "string(default='th-g1.utb')",
	"paper": "string(default='braille-11x11.5')",
	"width": "integer(default=0, min=0, max=200)",
	"lines": "integer(default=0, min=0, max=200)",
	"pageNumbers": "string(default='TopLeft')",
	"printPages": "string(default='TopCorner')",
	"reportContact": "string(default='')",
	"format": "string(default='Auto')",
	"runningHead": "string(default='')",
	"runningHeadFirstPage": "boolean(default=False)",
	# margins of the default paper (braille-11x11.5); choosing another paper type sets its own
	"marginTop": "integer(default=1, min=0, max=20)",
	"marginBottom": "integer(default=0, min=0, max=20)",
	"marginLeft": "integer(default=2, min=0, max=20)",
	"marginRight": "integer(default=1, min=0, max=20)",
	# flexible layout: where the text sits; the other margin takes the rest (marginLeft/marginTop when "Custom")
	"hAlign": "string(default='Paper')",
	"tables": "string(default='Auto')",
	"notes": "string(default='Paragraph')",
	"vAlign": "string(default='Paper')",
	"spaceWords": "boolean(default=False)",
	"reviewMarks": "boolean(default=True)",
	"ocrEngine": "string(default='auto')",
	"ocrUrl": "string(default='')",
	"ocrModel": "string(default='')",
	# shared folder of the team's corrections; empty = the one set in Word / Thai Braille Studio
	"teamFolder": "string(default='')",
	# as you see: pages and BRF/PEF files are the text area at the top left, every page full; margins come when embossing
	"marginsAtPrint": "boolean(default=True)",
}
config.conf.spec[CONF_SECTION] = CONF_SPEC

ADDON_DIR = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))


def conf():
	return config.conf[CONF_SECTION]


def is_thai_ui() -> bool:
	try:
		import languageHandler
		return languageHandler.getLanguage().startswith("th")
	except Exception:  # noqa: BLE001 - language lookup must never break the add-on
		return True


def find_server() -> str | None:
	"""tbs.exe: configured path, then the copy bundled in the add-on, then Program Files."""
	candidates = [
		conf()["serverPath"],
		os.path.join(ADDON_DIR, "core", "tbs.exe"),
		os.path.join(os.environ.get("ProgramFiles", r"C:\Program Files"), "ThaiBraille Studio", "tbs.exe"),
	]
	for c in candidates:
		if c and os.path.isfile(c):
			return c
	return None


# Layout corrections made with F4 in the preview during this NVDA session: [{"key", "kind"}].
LAYOUT: list[dict] = []


def set_layout(key: str, kind: str):
	global LAYOUT
	LAYOUT = [o for o in LAYOUT if o["key"] != key]
	if key and kind != "auto":
		LAYOUT.append({"key": key, "kind": kind})


def team_folder() -> str:
	"""The team's shared corrections folder: NVDA's own setting, else the one set in Word / Thai Braille Studio."""
	own = conf()["teamFolder"].strip()
	if own:
		return own
	try:
		import winreg
		with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Software\ThaiBrailleStudio\Word") as k:
			return str(winreg.QueryValueEx(k, "TeamFolder")[0]).strip()
	except Exception:
		return ""


def profile_from_config() -> dict:
	c = conf()
	fit = logic.page_fit(c["paper"], c["width"], c["lines"], c["hAlign"], c["vAlign"], c["marginLeft"], c["marginTop"])
	p = {
		"table": c["table"] if logic.is_known_table(c["table"]) else "th-g1.utb",
		"thaiTable": c["thaiTable"] if logic.split_thai(c["thaiTable"]) else "th-g1.utb",
		"paper": c["paper"],
		"pageNumbers": c["pageNumbers"],
		"printPages": c["printPages"],
		# margins from the flexible layout (the text never runs off the paper)
		"marginTop": fit["top"],
		"marginBottom": fit["bottom"],
		"marginLeft": fit["left"],
		"marginRight": fit["right"],
		"spaceWords": c["spaceWords"],
		"reviewMarks": c["reviewMarks"],
		"format": c["format"] if c["format"] in logic.FORMAT_MODES else "Auto",
		"runningHeadFirstPage": c["runningHeadFirstPage"],
		"tables": c["tables"] if c["tables"] in [t[0] for t in logic.TABLE_STYLES] else "Auto",
		"notes": c["notes"] if c["notes"] in [n[0] for n in logic.NOTE_PLACEMENTS] else "Paragraph",
	}
	if c["runningHead"].strip():
		p["runningHead"] = c["runningHead"].strip()
	if c["marginsAtPrint"]:
		p["marginsAtPrint"] = True
	team = team_folder()
	if team:
		p["teamFolder"] = team
	if LAYOUT:
		p["formatOverrides"] = list(LAYOUT)
	if c["width"]:
		p["width"] = c["width"]
	if c["lines"]:
		p["lines"] = c["lines"]
	return p


class SourceDocument:
	"""The text that was translated and where it came from, so the caret can be moved back to it."""

	def __init__(self, text: str, start: textInfos.TextInfo | None, obj, markdown: bool = False):
		self.text = text
		self.start = start
		self.obj = obj
		self.markdown = markdown

	def word_at(self, offset: int, length: int) -> str:
		return self.text[offset:offset + length]

	def move_caret(self, offset: int) -> bool:
		if self.start is None:
			return False
		para, col = logic.offset_to_para_col(self.text, offset)
		pos = self.start.copy()
		try:
			if para:
				pos.move(textInfos.UNIT_PARAGRAPH, para)
			if col:
				pos.move(textInfos.UNIT_CHARACTER, col)
			try:
				self.obj.setFocus()
			except Exception:  # noqa: BLE001 - some objects cannot take focus; the caret move still helps
				pass
			pos.updateCaret()
			return True
		except (RuntimeError, NotImplementedError, LookupError):
			log.debugWarning("ThaiBraille Studio: could not move caret", exc_info=True)
			return False


class GlobalPlugin(globalPluginHandler.GlobalPlugin):
	# Translators: input gestures category.
	scriptCategory = _("ThaiBraille Studio")

	def __init__(self):
		super().__init__()
		from . import settings
		settings.plugin = self
		self._settingsPanel = settings.ThaiBrailleSettingsPanel
		gui.settingsDialogs.NVDASettingsDialog.categoryClasses.append(self._settingsPanel)
		self._client: BrailleCoreClient | None = None
		self._clientExe: str | None = None
		self.session_rules: list[dict] = []
		self._preview = None
		self._busy = False

	def terminate(self):
		try:
			gui.settingsDialogs.NVDASettingsDialog.categoryClasses.remove(self._settingsPanel)
		except ValueError:
			pass
		if self._preview:
			try:
				self._preview.Destroy()
			except RuntimeError:
				pass
		if self._client:
			self._client.close()
		super().terminate()

	# ---------- service ----------
	def client(self) -> BrailleCoreClient:
		exe = find_server()
		if self._client is None or exe != self._clientExe:
			if self._client:
				self._client.close()
			self._client = BrailleCoreClient(server_exe=exe)
			self._clientExe = exe
		return self._client

	def run_in_background(self, work, done, failed_message: str):
		"""Runs work() off the main thread; done(result) is called on the GUI thread."""
		if self._busy:
			# Translators: spoken when a translation is already running.
			ui.message(_("Still working, please wait"))
			return
		self._busy = True

		def worker():
			try:
				result = work()
			except BrailleCoreError as e:
				log.warning("ThaiBraille Studio: %s", e)
				wx.CallAfter(ui.message, "%s: %s" % (failed_message, e))
			except Exception:  # noqa: BLE001 - report every failure to the user instead of failing silently
				log.error("ThaiBraille Studio failure", exc_info=True)
				wx.CallAfter(ui.message, failed_message)
			else:
				wx.CallAfter(done, result)
			finally:
				self._busy = False

		threading.Thread(target=worker, name="ThaiBrailleStudio", daemon=True).start()

	def translate(self, doc: SourceDocument, done):
		profile = profile_from_config()
		profile["markdown"] = doc.markdown

		def work():
			return self.client().translate(doc.text, doc_rules=self.session_rules or None, **profile)

		# Translators: reported when translation fails.
		self.run_in_background(work, done, _("Braille translation failed"))

	# ---------- grabbing text ----------
	@staticmethod
	def grab_text(obj) -> SourceDocument | None:
		ti_obj = obj
		ti_holder = getattr(obj, "treeInterceptor", None)
		if ti_holder is not None and not getattr(ti_holder, "passThrough", True):
			ti_obj = ti_holder
		try:
			ti = ti_obj.makeTextInfo(textInfos.POSITION_SELECTION)
			if ti.isCollapsed:
				ti = ti_obj.makeTextInfo(textInfos.POSITION_ALL)
		except (RuntimeError, NotImplementedError, LookupError):
			return None
		start = ti.copy()
		start.collapse()
		app = getattr(getattr(obj, "appModule", None), "appName", "") or ""
		name = (getattr(obj, "windowText", "") or getattr(obj, "name", "") or "").lower()
		markdown = name.endswith(".md") or ".md " in name or (app == "notepad++" and ".md" in name)
		return SourceDocument(ti.text, start, obj, markdown)

	# ---------- scripts ----------
	@script(
		# Translators: input gesture description.
		description=_("Translates the selection, or the whole document, into braille and opens the braille preview"),
		gesture="kb:NVDA+alt+b",
	)
	def script_translateDocument(self, gesture):
		doc = self.grab_text(api.getFocusObject())
		if doc is None or not doc.text.strip():
			# Translators: spoken when there is no text to translate.
			ui.message(_("No text to translate here"))
			return
		# Translators: spoken while translating.
		ui.message(_("Translating to braille"))
		self.translate(doc, lambda result: self.show_preview(doc, result))

	@script(
		# Translators: input gesture description.
		description=_("Switches to the next common translation (Thai grade with English grade)"),
		gesture="kb:NVDA+alt+g",
	)
	def script_nextTranslation(self, gesture):
		c = conf()
		c["table"] = logic.next_preset(c["table"])
		# Translators: spoken after switching the translation; %s is e.g. "Thai grade 1 + English UEB grade 2".
		ui.message(_("Translation: %s") % logic.describe_table(c["table"], is_thai_ui()))

	@script(
		# Translators: input gesture description.
		description=_("Reports a problem to the developer (the selected text and its braille can go along)"),
		gesture="kb:NVDA+alt+shift+r",
	)
	def script_reportProblem(self, gesture):
		text = ""
		try:
			info = api.getFocusObject().makeTextInfo(textInfos.POSITION_SELECTION)
			text = info.text if not info.isCollapsed else ""
		except (RuntimeError, NotImplementedError, LookupError, AttributeError):
			text = ""
		wx.CallAfter(self.report_problem, text)

	def report_problem(self, text: str = "", braille: str = "", description: str = ""):
		from . import dialogs
		gui.mainFrame.prePopup()
		try:
			d = dialogs.ReportDialog(gui.mainFrame, self, text=text, braille=braille, description=description)
			d.Show()
		finally:
			gui.mainFrame.postPopup()

	def app_name(self) -> str:
		try:
			import buildVersion
			nvda = buildVersion.version
		except Exception:  # noqa: BLE001
			nvda = "?"
		try:
			addon = addonHandler.getCodeAddon().version
		except Exception:  # noqa: BLE001
			addon = "?"
		return "NVDA %s, ส่วนเสริม ThaiBraille Studio %s" % (nvda, addon)

	@script(
		# Translators: input gesture description.
		description=_("Inserts a running head ([[หัวกระดาษ …]]) at the cursor, from the next braille page on"),
		gesture="kb:NVDA+alt+shift+h",
	)
	def script_insertRunningHead(self, gesture):
		obj = api.getFocusObject()
		try:
			caret = obj.makeTextInfo(textInfos.POSITION_CARET)
			before = obj.makeTextInfo(textInfos.POSITION_ALL)
			before.setEndPoint(caret, "endToStart")
			text = before.text
		except (RuntimeError, NotImplementedError, LookupError, AttributeError):
			ui.message(_("Not in an editable text field"))
			return
		import re
		found = re.findall(r"\[\[\s*(?:หัวกระดาษ|header)([^\]\n]{0,80})\]\]", text, re.I)
		suggested = found[-1].strip() if found else conf()["runningHead"]
		wx.CallAfter(self.ask_running_head, suggested)

	def ask_running_head(self, suggested: str):
		gui.mainFrame.prePopup()
		try:
			# Translators: prompt and title of the running head dialog.
			value = wx.GetTextFromUser(_("Running head from the next braille page (empty = none):"), _("Running head"), suggested, gui.mainFrame)
		finally:
			gui.mainFrame.postPopup()
		if value is None:
			return
		import re
		value = re.sub(r"[\[\]\r\n]+", " ", value).strip()[:80]
		marker = logic.RUNNING_HEAD_MARKER % value if value else "[[หัวกระดาษ]]"

		def send():
			import brailleInput
			brailleInput.handler.sendChars(marker)
			ui.message(_("Inserted %s") % marker)

		wx.CallLater(250, send)

	@script(
		# Translators: input gesture description.
		description=_("Inserts a print page reference ([[หน้า n]]) at the cursor"),
		gesture="kb:NVDA+alt+p",
	)
	def script_insertPrintPage(self, gesture):
		obj = api.getFocusObject()
		try:
			caret = obj.makeTextInfo(textInfos.POSITION_CARET)
			before = obj.makeTextInfo(textInfos.POSITION_ALL)
			before.setEndPoint(caret, "endToStart")
			text = before.text
		except (RuntimeError, NotImplementedError, LookupError, AttributeError):
			# Translators: spoken when the focus is not a text field.
			ui.message(_("Not in an editable text field"))
			return
		wx.CallAfter(self.ask_print_page, logic.next_print_page(text))

	def ask_print_page(self, suggested: str):
		gui.mainFrame.prePopup()
		try:
			# Translators: prompt and title of the print page reference dialog.
			label = wx.GetTextFromUser(_("Print page number that starts here:"), _("Print page reference"), suggested, gui.mainFrame)
		finally:
			gui.mainFrame.postPopup()
		label = (label or "").strip().replace(" ", "")[:12]
		if not label:
			return
		marker = logic.PRINT_PAGE_MARKER % label

		def send():
			import brailleInput
			brailleInput.handler.sendChars(marker)
			# Translators: spoken after inserting a print page reference, e.g. "Inserted [[หน้า 12]]".
			ui.message(_("Inserted %s") % marker)

		wx.CallLater(250, send)   # after the focus is back in the document

	@script(
		# Translators: input gesture description.
		description=_("Translates the text on the clipboard into braille and opens the braille preview"),
		gesture="kb:NVDA+alt+shift+b",
	)
	def script_translateClipboard(self, gesture):
		try:
			text = api.getClipData()
		except OSError:
			text = ""
		if not text or not text.strip():
			# Translators: spoken when the clipboard has no text.
			ui.message(_("There is no text on the clipboard"))
			return
		doc = SourceDocument(text, None, None)
		# Translators: spoken while translating.
		ui.message(_("Translating to braille"))
		self.translate(doc, lambda result: self.show_preview(doc, result))

	@script(
		# Translators: input gesture description.
		description=_("Opens a document (PDF, scanned page, EPUB, DAISY, Word, web page) to translate into braille, or a braille file (BRF, PEF) to read as print"),
		gesture="kb:NVDA+alt+o",
	)
	def script_openDocument(self, gesture):
		wx.CallAfter(self.choose_document)

	def choose_document(self):
		dlg = wx.FileDialog(
			gui.mainFrame,
			# Translators: title of the open-document dialog.
			_("Open a document or a braille file"),
			wildcard=logic.OPEN_WILDCARD,
			style=wx.FD_OPEN | wx.FD_FILE_MUST_EXIST,
		)
		gui.mainFrame.prePopup()
		try:
			ok = dlg.ShowModal() == wx.ID_OK
			path = dlg.GetPath() if ok else ""
		finally:
			dlg.Destroy()
			gui.mainFrame.postPopup()
		if path:
			self.open_document(path)

	def open_document(self, path: str):
		c = conf()
		table = c["table"]
		if logic.is_braille_file(path):
			# Translators: spoken while a braille file is read back into print.
			ui.message(_("Reading braille file"))

			def work():
				return self.client().back_translate(path=path, table=table)

			def done(result):
				# Translators: title of the window with a back-translated braille file.
				text = result["text"] + logic.back_review_text(result.get("review") or [], is_thai_ui())
				ui.browseableMessage(text, _("Braille file as print: {name}").format(name=os.path.basename(path)))

			# Translators: reported when back-translation fails.
			self.run_in_background(work, done, _("Could not read the braille file"))
			return
		ocr = {"engine": c["ocrEngine"], "url": c["ocrUrl"], "model": c["ocrModel"]}
		# Translators: spoken while a document is imported.
		ui.message(_("Importing document"))

		def work():
			imp = self.client().import_document(path, ocr)
			profile = profile_from_config()
			profile["markdown"] = True
			return imp, self.client().translate(imp["text"], doc_rules=self.session_rules or None, **profile)

		def done(pair):
			imp, result = pair
			if imp.get("warnings"):
				ui.message(logic.import_summary(imp))
			doc = SourceDocument(imp["text"], None, None, markdown=True)
			self.show_preview(doc, result)
			self.update_ocr_later(ocr)

		# Translators: reported when importing fails.
		self.run_in_background(work, done, _("Could not import the document"))

	_ocrChecked = False

	def update_ocr_later(self, ocr: dict):
		"""Once a session, in the background: bring OCR models and the Typhoon prompt up to date (at most daily)."""
		if GlobalPlugin._ocrChecked:
			return
		GlobalPlugin._ocrChecked = True

		def worker():
			try:
				params = {"ifDue": True}
				params.update({k: v for k, v in ocr.items() if v and k in ("url", "model")})
				self.client().call("ocr.update", params)
			except Exception:  # noqa: BLE001 - an update check must never disturb the user
				log.debugWarning("ThaiBraille Studio: OCR update check failed", exc_info=True)

		threading.Thread(target=worker, name="ThaiBrailleStudio-ocr", daemon=True).start()

	# ---------- preview ----------
	def show_preview(self, doc: SourceDocument, result: dict):
		from . import dialogs
		if self._preview:
			try:
				self._preview.Destroy()
			except RuntimeError:
				pass
		self._preview = dialogs.PreviewDialog(gui.mainFrame, self, doc, result)
		gui.mainFrame.prePopup()
		self._preview.Show()
		gui.mainFrame.postPopup()

	def preview_closed(self):
		self._preview = None

	def add_correction(self, word: str, kind: str, value: str, scope: str):
		"""Stores a correction. kind 'Braille': value is dots ("1245-136"); kind 'Text': corrected word
		('|' = word break). scope: 'Once' (this NVDA session), 'User' or 'Organization'."""
		word = logic.validate_word(word)
		table = conf()["table"]
		if scope == "Once":
			result = logic.dots_to_cells(value) if kind == "Braille" else value
			self.session_rules = [r for r in self.session_rules if r["Source"] != word]
			self.session_rules.append(logic.session_rule(word, kind, result, table))
			return
		if kind == "Braille":
			self.client().add_braille_correction(word, value, table, scope=scope)
		else:
			self.client().add_text_correction(word, value, scope=scope)
