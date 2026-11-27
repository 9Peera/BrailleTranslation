# -*- coding: utf-8 -*-
# ThaiBraille Studio NVDA add-on — preview and correction dialogs.
# Copyright (C) 2026 Peera Pilarit. Licensed under the GNU General Public License version 2.
from __future__ import annotations

import addonHandler
import gui
import ui
import wx
from gui import guiHelper

from . import logic

addonHandler.initTranslation()

# Braille keys by Windows virtual-key code, so six-key entry works with Thai and English layouts.
VK_TO_KEY = {0x46: "f", 0x44: "d", 0x53: "s", 0x4A: "j", 0x4B: "k", 0x4C: "l", 0x41: "a", 0xBA: ";"}


def _thai() -> bool:
	from . import is_thai_ui
	return is_thai_ui()


class PreviewDialog(wx.Dialog):
	"""Braille preview. The braille text shows exactly the cells that will be embossed; NVDA's Thai and
	English braille tables pass Unicode braille through unchanged, so a braille display shows the same dots.
	Enter or a routing key + Enter jumps to the source word."""

	def __init__(self, parent, plugin, doc, result: dict):
		# Translators: title of the braille preview dialog.
		super().__init__(parent, title=_("Braille preview — ThaiBraille Studio"), style=wx.DEFAULT_DIALOG_STYLE | wx.RESIZE_BORDER)
		self.plugin = plugin
		self.doc = doc
		self.result = result
		self.model = logic.PreviewModel(result, page_label=_("Page"))

		main = guiHelper.BoxSizerHelper(self, orientation=wx.VERTICAL)
		self.summary = main.addItem(wx.StaticText(self, label=logic.summary_text(result, _thai())))
		self.braille = main.addLabeledControl(
			# Translators: label of the braille text in the preview.
			_("&Braille"), wx.TextCtrl,
			style=wx.TE_MULTILINE | wx.TE_READONLY | wx.TE_DONTWRAP | wx.TE_RICH2, size=(640, 320))
		self.braille.SetValue(self.model.text)
		self.braille.Bind(wx.EVT_KEY_DOWN, self.on_braille_key)

		self.reviewList = main.addLabeledControl(
			# Translators: label of the list of words that need checking.
			_("Words to &review"), wx.ListBox, choices=[logic.review_label(i, _thai()) for i in self.model.review])
		self.reviewList.Bind(wx.EVT_KEY_DOWN, self.on_review_key)

		buttons = guiHelper.ButtonHelper(wx.HORIZONTAL)
		# Translators: button that moves the caret to the source word.
		self.gotoButton = buttons.addButton(self, label=_("&Go to source word"))
		# Translators: button that opens the correction dialog.
		self.correctButton = buttons.addButton(self, label=_("&Correct word..."))
		# Translators: button that saves BRF/PEF files.
		self.saveButton = buttons.addButton(self, label=_("&Save braille file..."))
		closeButton = buttons.addButton(self, id=wx.ID_CLOSE, label=_("Close"))
		main.addItem(buttons)
		self.gotoButton.Bind(wx.EVT_BUTTON, lambda e: self.goto_source())
		self.correctButton.Bind(wx.EVT_BUTTON, lambda e: self.correct())
		self.saveButton.Bind(wx.EVT_BUTTON, lambda e: self.save())
		closeButton.Bind(wx.EVT_BUTTON, lambda e: self.Close())
		self.Bind(wx.EVT_CLOSE, self.on_close)
		self.EscapeId = wx.ID_CLOSE

		sizer = wx.BoxSizer(wx.VERTICAL)
		sizer.Add(main.sizer, border=guiHelper.BORDER_FOR_DIALOGS, flag=wx.ALL | wx.EXPAND, proportion=1)
		self.SetSizerAndFit(sizer)
		self.CentreOnScreen()
		self.braille.SetFocus()
		self.braille.SetInsertionPoint(0)

	# ---------- caret mapping ----------
	def caret(self) -> tuple[int, int]:
		ok, col, row = self.braille.PositionToXY(self.braille.GetInsertionPoint())
		return (row, col) if ok else (-1, -1)

	def current_span(self):
		if self.FindFocus() is self.reviewList:
			i = self.reviewList.GetSelection()
			if i != wx.NOT_FOUND:
				item = self.model.review[i]
				return {"start": item["start"], "length": item["length"]}
		row, col = self.caret()
		span = self.model.span_at(row, col)
		if span is None:
			start = self.model.source_at(row, col)
			return None if start < 0 else {"start": start, "length": 0}
		return span

	# ---------- actions ----------
	def on_braille_key(self, evt):
		key, mods = evt.GetKeyCode(), evt.GetModifiers()
		if key in (wx.WXK_RETURN, wx.WXK_NUMPAD_ENTER) and mods == wx.MOD_NONE:
			self.goto_source()
		elif key == ord("D") and mods == wx.MOD_CONTROL:
			row, col = self.caret()
			line = self.braille.GetLineText(row) if row >= 0 else ""
			cell = line[col] if 0 <= col < len(line) else logic.BLANK
			ui.message(logic.speak_cell(cell, _thai()))
		elif key == ord("P") and mods == wx.MOD_CONTROL:
			row, col = self.caret()
			ui.message(self.model.position_text(row, col, _thai()))
		elif key == wx.WXK_F2:
			self.correct()
		else:
			evt.Skip()

	def on_review_key(self, evt):
		if evt.GetKeyCode() in (wx.WXK_RETURN, wx.WXK_NUMPAD_ENTER):
			self.goto_source()
		elif evt.GetKeyCode() == wx.WXK_F2:
			self.correct()
		else:
			evt.Skip()

	def goto_source(self):
		span = self.current_span()
		if span is None or self.doc.start is None:
			# Translators: when the caret is not on a word that came from the document.
			ui.message(_("No source word here"))
			return
		word = self.doc.word_at(span["start"], span["length"])
		self.Close()
		wx.CallLater(150, self._move, span["start"], word)

	def _move(self, offset: int, word: str):
		if self.doc.move_caret(offset):
			ui.message(word)
		else:
			# Translators: when the caret cannot be moved in the source application.
			ui.message(_("Could not move to the source word"))

	def correct(self):
		span = self.current_span()
		word = self.doc.word_at(span["start"], span["length"]) if span else ""
		cells = ""
		if span and "cell" in span:
			row, _col = self.caret()
			line = self.braille.GetLineText(row)
			cells = line[span["cell"]:span["cell"] + span["cells"]]
		dlg = CorrectionDialog(self, word, cells)
		gui.mainFrame.prePopup()
		try:
			if dlg.ShowModal() != wx.ID_OK:
				return
			kind, value, scope, w = dlg.values()
		finally:
			dlg.Destroy()
			gui.mainFrame.postPopup()
		try:
			self.plugin.add_correction(w, kind, value, scope)
		except ValueError as e:
			ui.message(str(e))
			return
		except Exception as e:  # noqa: BLE001 - surface service errors to the user
			ui.message(_("Could not save the correction: {error}").format(error=e))
			return
		# Translators: after saving a correction.
		ui.message(_("Correction saved, translating again"))
		self.plugin.translate(self.doc, self.refresh)

	def refresh(self, result: dict):
		self.result = result
		self.model = logic.PreviewModel(result, page_label=_("Page"))
		pos = self.braille.GetInsertionPoint()
		self.braille.SetValue(self.model.text)
		self.braille.SetInsertionPoint(min(pos, self.braille.GetLastPosition()))
		self.summary.SetLabel(logic.summary_text(result, _thai()))
		self.reviewList.Set([logic.review_label(i, _thai()) for i in self.model.review])
		ui.message(logic.summary_text(result, _thai()))

	def save(self):
		# Translators: file type filter in the save dialog.
		wildcard = _("Braille ready file (*.brf)|*.brf|Portable Embosser Format (*.pef)|*.pef|Unicode braille text (*.txt)|*.txt")
		with wx.FileDialog(self, _("Save braille file"), wildcard=wildcard, style=wx.FD_SAVE | wx.FD_OVERWRITE_PROMPT) as fd:
			if fd.ShowModal() != wx.ID_OK:
				return
			path = fd.GetPath()
		fmt = {".brf": "brf", ".pef": "pef"}.get(path[-4:].lower(), "unicode")
		from . import profile_from_config
		profile = profile_from_config()
		profile["reviewMarks"] = False  # marks are for the screen and display only, never for paper
		profile["markdown"] = self.doc.markdown
		plugin = self.plugin

		def work():
			return plugin.client().translate(self.doc.text, doc_rules=plugin.session_rules or None, outputs=[fmt], **profile)

		def done(result):
			data = result.get(fmt) or ""
			with open(path, "w", encoding="ascii" if fmt == "brf" else "utf-8", newline="") as f:
				f.write(data)
			# Translators: after saving a braille file.
			ui.message(_("Saved {file}").format(file=path))

		plugin.run_in_background(work, done, _("Could not save the braille file"))

	def on_close(self, evt):
		self.plugin.preview_closed()
		self.Destroy()


class SixKeyCtrl(wx.TextCtrl):
	"""Six-key braille entry: press F D S J K L together for one cell; Space = blank cell,
	Backspace = delete a cell. Every cell is spoken as its dots."""

	def __init__(self, parent, initial: str = ""):
		super().__init__(parent, value=initial, style=wx.TE_READONLY, size=(320, -1))
		self.editor = logic.CellEditor(initial)
		self.chords = logic.ChordAccumulator(eight_dot=False)
		self.Bind(wx.EVT_KEY_DOWN, self.on_down)
		self.Bind(wx.EVT_KEY_UP, self.on_up)
		self.Bind(wx.EVT_CHAR, lambda e: None)  # swallow characters; cells are built from key codes

	def _key(self, evt) -> str | None:
		return VK_TO_KEY.get(evt.GetRawKeyCode()) or VK_TO_KEY.get(evt.GetKeyCode())

	def on_down(self, evt):
		code = evt.GetKeyCode()
		if code in (wx.WXK_TAB, wx.WXK_ESCAPE, wx.WXK_RETURN, wx.WXK_NUMPAD_ENTER) or evt.GetModifiers() not in (wx.MOD_NONE, wx.MOD_SHIFT):
			evt.Skip()
			return
		if code == wx.WXK_SPACE:
			self._show(self.editor.space())
		elif code == wx.WXK_BACK:
			removed = self.editor.backspace()
			self.SetValue(self.editor.text)
			# Translators: spoken when a cell is deleted in six-key entry.
			ui.message(_("Deleted {cell}").format(cell=logic.speak_cell(removed, _thai())) if removed else _("Empty"))
		else:
			key = self._key(evt)
			if key is None or not self.chords.key_down(key):
				evt.Skip()

	def on_up(self, evt):
		key = self._key(evt)
		cell = self.chords.key_up(key) if key else None
		if cell:
			self._show(self.editor.add(cell))
		else:
			evt.Skip()

	def _show(self, cell: str):
		self.SetValue(self.editor.text)
		self.SetInsertionPointEnd()
		ui.message(logic.speak_cell(cell, _thai()))


class CorrectionDialog(wx.Dialog):
	"""Fix a word: type its braille with six keys, or type the right word (| separates words)."""

	SCOPES = ("Once", "User", "Organization")

	def __init__(self, parent, word: str, current_cells: str):
		# Translators: title of the correction dialog.
		super().__init__(parent, title=_("Correct braille translation"))
		main = guiHelper.BoxSizerHelper(self, orientation=wx.VERTICAL)
		# Translators: label of the word being corrected.
		self.word = main.addLabeledControl(_("&Word"), wx.TextCtrl, value=word)
		if current_cells:
			# Translators: shows the braille the table produced.
			main.addItem(wx.StaticText(self, label=_("Current braille: {cells} (dots {dots})").format(
				cells=current_cells, dots=logic.cells_to_dots(current_cells))))
		# Translators: choice between six-key braille and typing the right word.
		self.mode = main.addItem(wx.RadioBox(self, label=_("Correct by"), choices=[
			# Translators: correction mode.
			_("typing braille with six keys (F D S J K L)"),
			# Translators: correction mode.
			_("typing the correct word (use | to separate words)")]))
		# Translators: label of the six-key entry field.
		self.sixKey = main.addLabeledControl(_("&Braille (six keys)"), SixKeyCtrl, initial="")
		# Translators: label of the corrected word field.
		self.text = main.addLabeledControl(_("Correct &text"), wx.TextCtrl, value=word)
		self.scope = main.addItem(wx.RadioBox(self, label=_("Remember"), choices=[
			# Translators: correction scope.
			_("this session only"),
			# Translators: correction scope.
			_("for all my documents"),
			# Translators: correction scope.
			_("for the organisation (needs approval)")]))
		self.scope.SetSelection(1)
		main.addDialogDismissButtons(self.CreateButtonSizer(wx.OK | wx.CANCEL))
		self.mode.Bind(wx.EVT_RADIOBOX, lambda e: self._sync())
		self.Bind(wx.EVT_BUTTON, self.on_ok, id=wx.ID_OK)
		sizer = wx.BoxSizer(wx.VERTICAL)
		sizer.Add(main.sizer, border=guiHelper.BORDER_FOR_DIALOGS, flag=wx.ALL)
		self.SetSizerAndFit(sizer)
		self._sync()
		self.CentreOnScreen()

	def _sync(self):
		braille = self.mode.GetSelection() == 0
		self.sixKey.Enable(braille)
		self.text.Enable(not braille)

	def on_ok(self, evt):
		try:
			logic.validate_word(self.word.GetValue())
		except ValueError:
			# Translators: validation message.
			ui.message(_("Enter one word to correct"))
			self.word.SetFocus()
			return
		if self.mode.GetSelection() == 0 and not self.sixKey.editor.cells:
			# Translators: validation message.
			ui.message(_("Type the braille with F D S J K L first"))
			self.sixKey.SetFocus()
			return
		evt.Skip()

	def values(self) -> tuple[str, str, str, str]:
		"""(kind, value, scope, word): kind 'Braille' with dots, or 'Text' with the corrected word."""
		scope = self.SCOPES[self.scope.GetSelection()]
		word = self.word.GetValue().strip()
		if self.mode.GetSelection() == 0:
			return "Braille", self.sixKey.editor.dots, scope, word
		return "Text", self.text.GetValue().strip(), scope, word
