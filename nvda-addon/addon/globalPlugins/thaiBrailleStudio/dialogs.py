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
		# Translators: button that reports a problem with this braille.
		self.reportButton = buttons.addButton(self, label=_("Report a &problem..."))
		closeButton = buttons.addButton(self, id=wx.ID_CLOSE, label=_("Close"))
		main.addItem(buttons)
		self.reportButton.Bind(wx.EVT_BUTTON, lambda e: self.plugin.report_problem(self.doc.text[:1500], self.model.text[:1500]))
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
		elif key == wx.WXK_F4:
			self.layout()
		else:
			evt.Skip()

	def layout(self):
		"""F4: correct the automatic layout of the paragraph at the caret (for this NVDA session)."""
		from . import set_layout
		row, col = self.caret()
		line = self.model.rows[row] if 0 <= row < len(self.model.rows) else None
		span = self.current_span()
		if line is None or span is None or line.get("paragraph", -1) < 0:
			# Translators: F4 away from text.
			ui.message(_("Put the caret on a line of text first"))
			return
		para_key, line_key = logic.layout_keys(self.result, self.doc.text, line, span["start"])
		names = [k[1] if _thai() else k[2] for k in logic.LAYOUT_KINDS]
		gui.mainFrame.prePopup()
		try:
			# Translators: title and prompt of the layout correction dialog; %s is the start of the paragraph.
			dlg = wx.SingleChoiceDialog(self, _("Lay out the paragraph “%s” as:") % para_key, _("Paragraph layout"), names)
			ok = dlg.ShowModal() == wx.ID_OK
			kind = logic.LAYOUT_KINDS[dlg.GetSelection()][0] if ok else None
			dlg.Destroy()
		finally:
			gui.mainFrame.postPopup()
		if not kind:
			return
		if kind in ("break", "join"):
			set_layout(line_key, kind)
		else:
			set_layout(line_key, "auto")
			set_layout(para_key, kind)
		# Translators: after a layout correction.
		ui.message(_("Layout changed, translating again"))
		self.plugin.translate(self.doc, self.refresh)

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
			if fmt == "brf" and result.get("tbs"):
				# the print text beside the BRF: reading the file back gives English words and names exactly
				with open(path + ".tbs", "w", encoding="utf-8", newline="") as f:
					f.write(result["tbs"])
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
			_("for the whole organisation")]))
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


class ReportDialog(wx.Dialog):
	"""Problem report: the user says what happened; versions, settings, the text and braille and recent errors go
	along. Opens a filled-in e-mail (mail program, else Gmail in the browser) or GitHub issue."""

	def __init__(self, parent, plugin, text: str = "", braille: str = "", description: str = ""):
		# Translators: title of the problem report dialog.
		super().__init__(parent, title=_("Report a problem — ThaiBraille Studio"))
		import config
		self.plugin = plugin
		self.text = text
		self.braille = braille
		main = guiHelper.BoxSizerHelper(self, orientation=wx.VERTICAL)
		self.what = main.addLabeledControl(
			# Translators: label of the problem description (a line is enough).
			_("&What happened? A line is enough, e.g. what you were doing and what you got"),
			wx.TextCtrl, style=wx.TE_MULTILINE, size=(480, 110))
		self.what.SetValue(description)
		self.contact = main.addLabeledControl(
			# Translators: label of the optional contact field.
			_("Name, e-mail or phone to reach you (optional)"), wx.TextCtrl)
		self.contact.SetValue(config.conf["thaiBrailleStudio"]["reportContact"])
		# Translators: checkbox that attaches the selected text and its braille.
		self.attach = wx.CheckBox(self, label=_("&Attach the text and braille in question"))
		self.attach.SetValue(True)
		self.attach.Show(bool(text or braille))
		main.addItem(self.attach)
		# Translators: what a problem report contains; %s is the e-mail address.
		info = _("Goes to %s with the program version, settings and recent errors (never the API key). A filled-in e-mail opens: just send it.")
		main.addItem(wx.StaticText(self, label=info % logic.SUPPORT_EMAIL))
		buttons = guiHelper.ButtonHelper(wx.HORIZONTAL)
		# Translators: button that sends the report by e-mail.
		send = buttons.addButton(self, label=_("&Send by e-mail"))
		# Translators: button that sends the report as a GitHub issue.
		github = buttons.addButton(self, label=_("Send on &GitHub"))
		# Translators: button that shows the whole report.
		view = buttons.addButton(self, label=_("&View what is sent"))
		cancel = buttons.addButton(self, id=wx.ID_CANCEL, label=_("Cancel"))
		main.addItem(buttons)
		send.Bind(wx.EVT_BUTTON, lambda e: self.run("email"))
		github.Bind(wx.EVT_BUTTON, lambda e: self.run("github"))
		view.Bind(wx.EVT_BUTTON, lambda e: self.run("view"))
		cancel.Bind(wx.EVT_BUTTON, lambda e: self.Destroy())
		self.EscapeId = wx.ID_CANCEL
		sizer = wx.BoxSizer(wx.VERTICAL)
		sizer.Add(main.sizer, border=guiHelper.BORDER_FOR_DIALOGS, flag=wx.ALL | wx.EXPAND)
		self.SetSizerAndFit(sizer)
		self.CentreOnScreen()
		self.what.SetFocus()

	def params(self) -> dict:
		import config
		from . import profile_from_config
		attach = self.attach.IsShown() and self.attach.GetValue()
		p = {
			"description": self.what.GetValue().strip(),
			"contact": self.contact.GetValue().strip(),
			"app": self.plugin.app_name(),
			"settings": logic.report_settings(config.conf["thaiBrailleStudio"]),
			"profile": profile_from_config(),
		}
		if attach and self.text:
			p["text"] = self.text[:1500]
		if attach and self.braille:
			p["braille"] = self.braille
		return p

	def run(self, how: str):
		if not self.what.GetValue().strip():
			# Translators: shown when the description is empty.
			gui.messageBox(_("Please say what happened (a line is enough)."), self.GetTitle(), wx.OK, self)
			self.what.SetFocus()
			return
		import config
		import threading
		params = self.params()
		config.conf["thaiBrailleStudio"]["reportContact"] = params["contact"]

		def worker():
			try:
				r = self.plugin.client().call("report.build", params)
				wx.CallAfter(self.done, how, r)
			except Exception as e:  # noqa: BLE001 - shown to the user
				wx.CallAfter(gui.messageBox, str(e), self.GetTitle(), wx.OK | wx.ICON_ERROR)

		threading.Thread(target=worker, name="ThaiBrailleStudio-report", daemon=True).start()

	def done(self, how: str, r: dict):
		import api
		import os
		import webbrowser
		if how == "view":
			ui.browseableMessage(r["body"], _("What is sent"))
			return
		api.copyToClip(r["subject"] + "\r\n\r\n" + r["body"].replace("\n", "\r\n"))
		if how == "github":
			webbrowser.open(r["github"])
			# Translators: after opening the GitHub issue page.
			what = _("The GitHub issue page is open (sign in to GitHub): check it and press Submit new issue.")
		elif logic.mail_program_registered():
			os.startfile(r["mailto"])
			# Translators: after opening the mail program; %s is the e-mail address.
			what = _("Your mail program is open with a message to %s: check it and send.") % r["to"]
		else:
			webbrowser.open(r["gmail"])
			# Translators: after opening Gmail; %s is the e-mail address.
			what = _("Gmail is open in the browser with a message to %s: check it and press Ctrl+Enter to send.") % r["to"]
		self.Destroy()
		# Translators: where the full report is; %s is the file path.
		where = _("The full report is on the clipboard (Ctrl+V) and saved in: %s") % r["file"]
		gui.messageBox(what + "\n\n" + where, _("Report a problem"), wx.OK)
