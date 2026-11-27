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
	"paper": "string(default='braille-11x11.5')",
	"width": "integer(default=0, min=0, max=200)",
	"lines": "integer(default=0, min=0, max=200)",
	"pageNumbers": "string(default='None')",
	"spaceWords": "boolean(default=False)",
	"reviewMarks": "boolean(default=True)",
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


def profile_from_config() -> dict:
	c = conf()
	p = {
		"table": c["table"],
		"paper": c["paper"],
		"pageNumbers": c["pageNumbers"],
		"spaceWords": c["spaceWords"],
		"reviewMarks": c["reviewMarks"],
	}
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
