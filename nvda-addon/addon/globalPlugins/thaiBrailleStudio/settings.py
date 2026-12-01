# -*- coding: utf-8 -*-
# ThaiBraille Studio NVDA add-on — settings panel (NVDA menu > Preferences > Settings).
# Copyright (C) 2026 Peera Pilarit. Licensed under the GNU General Public License version 2.
from __future__ import annotations

import threading
import webbrowser

import addonHandler
import config
import gui
import wx
from gui import guiHelper, nvdaControls
from gui.settingsDialogs import SettingsPanel

from . import logic

addonHandler.initTranslation()

PAGE_NUMBERS = ("None", "BottomRight", "TopRight", "TopLeft")

# Set by the global plugin so the panel can reach the translator service (saving the key, testing).
plugin = None


class ThaiBrailleSettingsPanel(SettingsPanel):
	# Translators: settings category name.
	title = _("ThaiBraille Studio")

	def makeSettings(self, settingsSizer):
		from . import CONF_SECTION, is_thai_ui
		c = config.conf[CONF_SECTION]
		thai = is_thai_ui()
		h = guiHelper.BoxSizerHelper(self, sizer=settingsSizer)

		# Translation: main language; Thai grade and the English code for Thai, or the grade of another language.
		self._thai = thai
		k = 1 if thai else 2
		# Translators: label of the main language of the document.
		self.lang = h.addLabeledControl(_("Main &language of the document"), wx.Choice, choices=[l[k] for l in logic.LANGUAGES])
		# Translators: label of the Thai braille grade (also used for Thai words inside another language).
		self.thaiGrade = h.addLabeledControl(_("Thai gra&de"), wx.Choice, choices=[g[k] for g in logic.THAI_GRADES])
		# Translators: label of the braille code for English words in Thai text.
		self.english = h.addLabeledControl(_("&English words in the document"), wx.Choice, choices=[e[k] for e in logic.ENGLISH])
		# Translators: label of the braille grade of the chosen language (when it is not Thai).
		self.langGrade = h.addLabeledControl(_("Grade of the lang&uage"), wx.Choice, choices=[""])
		# Translators: label of the read-only line that says which translation is chosen.
		self.transInfo = h.addLabeledControl(_("Translation chosen"), wx.TextCtrl, style=wx.TE_READONLY)
		table = c["table"]
		li = logic.language_of(table)
		self.lang.SetSelection(li)
		st = logic.split_thai(table if li == 0 else c["thaiTable"]) or ("g1", "ueb-g1")
		self.thaiGrade.SetSelection(next(i for i, g in enumerate(logic.THAI_GRADES) if g[0] == st[0]))
		self.english.SetSelection(next(i for i, e in enumerate(logic.ENGLISH) if e[0] == st[1]))
		self._fill_lang_grades(None if li == 0 else table)
		self.lang.Bind(wx.EVT_CHOICE, lambda e: (self._fill_lang_grades(None), self._show_translation()))
		for ctl in (self.thaiGrade, self.english, self.langGrade):
			ctl.Bind(wx.EVT_CHOICE, lambda e: self._show_translation())
		self._show_translation()

		# Translators: label of the paper type choice (each type says portrait or landscape).
		self.paper = h.addLabeledControl(_("&Paper type"), wx.Choice,
			choices=[p[1] if thai else p[2] for p in logic.PAPERS])
		self.paper.SetSelection(next((i for i, p in enumerate(logic.PAPERS) if p[0] == c["paper"]), 0))

		# Translators: label; 0 means use the paper size.
		self.width = h.addLabeledControl(_("Characters per line (0 = from the selected paper)"),
			nvdaControls.SelectOnFocusSpinCtrl, min=0, max=200, initial=c["width"])
		# Translators: label; 0 means use the paper size.
		self.lines = h.addLabeledControl(_("Lines per page (0 = from the selected paper)"),
			nvdaControls.SelectOnFocusSpinCtrl, min=0, max=200, initial=c["lines"])

		# Flexible layout: where the text sits; the margin on the other side takes the rest.
		k = 1 if thai else 2
		# Translators: label of the horizontal position of the text on the page.
		self.hAlign = h.addLabeledControl(_("Text position across the page"), wx.Choice, choices=[a[k] for a in logic.H_ALIGNS])
		self.hAlign.SetSelection(next((i for i, a in enumerate(logic.H_ALIGNS) if a[0] == c["hAlign"]), 0))
		# Translators: margin label.
		self.marginLeft = h.addLabeledControl(_("Left margin (characters)"), nvdaControls.SelectOnFocusSpinCtrl, min=0, max=60, initial=c["marginLeft"])
		# Translators: label of the vertical position of the text on the page.
		self.vAlign = h.addLabeledControl(_("Text position down the page"), wx.Choice, choices=[a[k] for a in logic.V_ALIGNS])
		self.vAlign.SetSelection(next((i for i, a in enumerate(logic.V_ALIGNS) if a[0] == c["vAlign"]), 0))
		# Translators: margin label (lines).
		self.marginTop = h.addLabeledControl(_("Top margin (lines)"), nvdaControls.SelectOnFocusSpinCtrl, min=0, max=40, initial=c["marginTop"])
		# Translators: label of the table layout choice.
		self.tables = h.addLabeledControl(_("Tables layout (&I)"), wx.Choice, choices=[x[k] for x in logic.TABLE_STYLES])
		self.tables.SetSelection(next((i for i, x in enumerate(logic.TABLE_STYLES) if x[0] == c["tables"]), 0))
		# Translators: label of the footnote placement choice.
		self.notes = h.addLabeledControl(_("Footnotes placement (&J)"), wx.Choice, choices=[x[k] for x in logic.NOTE_PLACEMENTS])
		self.notes.SetSelection(next((i for i, x in enumerate(logic.NOTE_PLACEMENTS) if x[0] == c["notes"]), 0))
		# Translators: label of the read-only line that shows the page layout (text size and the four margins).
		self.fitInfo = h.addLabeledControl(_("Page layout"), wx.TextCtrl, style=wx.TE_READONLY)
		for ctl in (self.hAlign, self.vAlign):
			ctl.Bind(wx.EVT_CHOICE, lambda e: self._show_fit())
		for ctl in (self.marginLeft, self.marginTop, self.width, self.lines):
			ctl.Bind(wx.EVT_SPINCTRL, lambda e: self._show_fit())
		self.paper.Bind(wx.EVT_CHOICE, lambda e: (self.on_paper(e), self._show_fit()))
		self._show_fit()

		# Translators: label of the page number position choice.
		self.pageNumbers = h.addLabeledControl(_("Braille page &numbers"), wx.Choice, choices=[
			# Translators: page number option.
			_("none"),
			# Translators: page number option.
			_("bottom right"),
			# Translators: page number option.
			_("top right"),
			# Translators: page number position option (the default).
			_("top left")])
		self.pageNumbers.SetSelection(PAGE_NUMBERS.index(c["pageNumbers"]) if c["pageNumbers"] in PAGE_NUMBERS else 3)

		# Translators: label of the print page reference position choice.
		self.printPages = h.addLabeledControl(_("Print page &references"), wx.Choice, choices=[
			# Translators: print page reference option.
			_("none"),
			# Translators: print page reference option.
			_("a line of dots 3-6 and the print page number"),
			# Translators: print page reference option.
			_("top right of each braille page"),
			# Translators: print page reference option.
			_("both")])
		# Translators: label of the formatting choice.
		self.format = h.addLabeledControl(_("&Formatting"), wx.Choice, choices=[
			# Translators: formatting option (the default).
			_("automatic: one space between words, joined lines, paragraphs at cell 3, lists, headings"),
			# Translators: formatting option.
			_("as typed")])
		self.format.SetSelection(logic.FORMAT_MODES.index(c["format"]) if c["format"] in logic.FORMAT_MODES else 0)
		# Translators: label of the running head (centred on the top line of each page).
		self.runningHead = h.addLabeledControl(_("Running &head"), wx.TextCtrl, value=c["runningHead"])
		# Translators: checkbox.
		self.runningHeadFirstPage = h.addItem(wx.CheckBox(self, label=_("Running head on the first page too")))
		self.runningHeadFirstPage.SetValue(c["runningHeadFirstPage"])
		self.printPages.SetSelection(logic.PRINT_PAGES.index(c["printPages"]) if c["printPages"] in logic.PRINT_PAGES else 2)

		# Translators: checkbox.
		self.spaceWords = h.addItem(wx.CheckBox(self, label=_("Put a blank cell between Thai &words")))
		self.spaceWords.SetValue(c["spaceWords"])
		# Translators: checkbox.
		self.reviewMarks = h.addItem(wx.CheckBox(self, label=_("Mark words to review with dots 7 and 8 in the &preview")))
		self.reviewMarks.SetValue(c["reviewMarks"])
		# Translators: a check box in the settings; unchecked = the margins are inside every page and file (as before).
		self.marginsAtPrint = h.addItem(wx.CheckBox(self, label=_("As you see: pages start at the top left, the page &margins are added when embossing")))
		self.marginsAtPrint.SetValue(c["marginsAtPrint"])

		# Translators: label of the path to tbs.exe (empty = bundled copy).
		self.serverPath = h.addLabeledControl(_("BrailleCore program (tbs.exe, empty = built in)"), wx.TextCtrl, value=c["serverPath"])
		# Translators: button to browse for tbs.exe.
		browse = h.addItem(wx.Button(self, label=_("&Browse...")))
		browse.Bind(wx.EVT_BUTTON, self.on_browse)

		# ---- OCR for scanned PDFs and images
		self.ocrEngine = h.addLabeledControl(
			# Translators: label of the OCR engine choice.
			_("&OCR for scanned PDFs and images"), wx.Choice, choices=[
				# Translators: OCR engine option.
				_("automatic (Typhoon when set up, otherwise Tesseract)"),
				# Translators: OCR engine option.
				_("Typhoon OCR"),
				# Translators: OCR engine option.
				_("Tesseract (offline)"),
				# Translators: OCR engine option.
				_("no OCR")])
		self.ocrEngine.SetSelection(logic.OCR_ENGINES.index(c["ocrEngine"]) if c["ocrEngine"] in logic.OCR_ENGINES else 0)
		# Translators: label; empty means the opentyphoon.ai service.
		self.ocrUrl = h.addLabeledControl(_("Typhoon server (empty = api.opentyphoon.ai)"), wx.TextCtrl, value=c["ocrUrl"])
		# Translators: label; empty means the model chosen automatically.
		self.ocrModel = h.addLabeledControl(_("Typhoon model (empty = automatic)"), wx.TextCtrl, value=c["ocrModel"])
		# Translators: label of the API key field; empty keeps the saved key.
		self.ocrKey = h.addLabeledControl(_("Typhoon API &key (empty = keep the saved key)"), wx.TextCtrl, style=wx.TE_PASSWORD)
		# Translators: button that checks the Typhoon connection.
		test = h.addItem(wx.Button(self, label=_("&Test the Typhoon connection")))
		test.Bind(wx.EVT_BUTTON, self.on_test)
		# Translators: button that opens the step-by-step guide to connecting Typhoon OCR.
		guide = h.addItem(wx.Button(self, label=_("How to connect Typhoon OCR (&guide)")))
		guide.Bind(wx.EVT_BUTTON, lambda evt: webbrowser.open(logic.TYPHOON_GUIDE_URL))
		# Translators: button that opens the page where an API key is created.
		getKey = h.addItem(wx.Button(self, label=_("Get an API key (playground.opentyphoon.ai)")))
		getKey.Bind(wx.EVT_BUTTON, lambda evt: webbrowser.open(logic.TYPHOON_KEY_URL))
		# Translators: button that opens the problem report dialog.
		report = h.addItem(wx.Button(self, label=_("Report a problem...")))
		report.Bind(wx.EVT_BUTTON, lambda evt: plugin and plugin.report_problem())

	def on_paper(self, evt):
		"""A paper type brings its own well-centred margins; characters and lines follow the paper again."""
		top, bottom, left, right = logic.PAPERS[self.paper.GetSelection()][3]
		self.marginTop.SetValue(top)
		self.marginLeft.SetValue(left)
		self.hAlign.SetSelection(0)
		self.vAlign.SetSelection(0)
		self.width.SetValue(0)
		self.lines.SetValue(0)

	def _fit(self):
		return logic.page_fit(logic.PAPERS[self.paper.GetSelection()][0], self.width.GetValue(), self.lines.GetValue(),
			logic.H_ALIGNS[self.hAlign.GetSelection()][0], logic.V_ALIGNS[self.vAlign.GetSelection()][0],
			self.marginLeft.GetValue(), self.marginTop.GetValue())

	def _show_fit(self):
		h = logic.H_ALIGNS[self.hAlign.GetSelection()][0]
		v = logic.V_ALIGNS[self.vAlign.GetSelection()][0]
		self.marginLeft.Enable(h == "Custom")
		self.marginTop.Enable(v == "Custom")
		f = self._fit()
		if h != "Custom":
			self.marginLeft.SetValue(f["left"])
		if v != "Custom":
			self.marginTop.SetValue(f["top"])
		self.fitInfo.SetValue(logic.describe_fit(f, self._thai))

	def on_test(self, evt):
		if plugin is None:
			return
		params = {k: v for k, v in (("url", self.ocrUrl.GetValue().strip()), ("model", self.ocrModel.GetValue().strip()),
			("apiKey", self.ocrKey.GetValue().strip())) if v}

		def worker():
			try:
				r = plugin.client().call("ocr.test", params)
				text = ("✓ " if r.get("ok") else "✗ ") + r.get("message", "")
			except Exception as e:  # noqa: BLE001 - shown to the user
				text = str(e)
			# Translators: title of the Typhoon connection test result.
			wx.CallAfter(gui.messageBox, text, _("Typhoon OCR"), wx.OK | wx.ICON_INFORMATION)

		threading.Thread(target=worker, name="ThaiBrailleStudio-ocr-test", daemon=True).start()

	def _thai_table(self):
		return logic.thai_table(logic.THAI_GRADES[self.thaiGrade.GetSelection()][0], logic.ENGLISH[self.english.GetSelection()][0])

	def _table(self):
		lang = logic.LANGUAGES[self.lang.GetSelection()]
		if not lang[3]:
			return self._thai_table()
		return lang[3][max(0, min(len(lang[3]) - 1, self.langGrade.GetSelection()))][0]

	def _fill_lang_grades(self, table):
		lang = logic.LANGUAGES[self.lang.GetSelection()]
		k = 1 if self._thai else 2
		# Translators: shown as the grade when the main language is Thai.
		items = [t[k] for t in lang[3]] or [_("(the Thai grade above)")]
		self.langGrade.SetItems(items)
		self.langGrade.SetSelection(next((i for i, t in enumerate(lang[3]) if t[0] == table), 0))
		self.langGrade.Enable(len(lang[3]) > 1)
		self.english.Enable(not lang[3])

	def _show_translation(self):
		table = self._table()
		text = logic.describe_table(table, self._thai)
		if logic.split_thai(table) is None:
			# Translators: added when the main language is not Thai: Thai words use this grade.
			text += " · " + _("Thai words: %s") % logic.describe_table(self._thai_table(), self._thai).split(" + ")[0]
		self.transInfo.SetValue(text)

	def on_browse(self, evt):
		with wx.FileDialog(self, _("BrailleCore program"), wildcard="tbs.exe|tbs.exe", style=wx.FD_OPEN | wx.FD_FILE_MUST_EXIST) as fd:
			if fd.ShowModal() == wx.ID_OK:
				self.serverPath.SetValue(fd.GetPath())

	def onSave(self):
		from . import CONF_SECTION
		c = config.conf[CONF_SECTION]
		c["table"] = self._table()
		c["thaiTable"] = self._thai_table()
		c["paper"] = logic.PAPERS[self.paper.GetSelection()][0]
		c["width"] = self.width.GetValue()
		c["lines"] = self.lines.GetValue()
		c["pageNumbers"] = PAGE_NUMBERS[self.pageNumbers.GetSelection()]
		c["printPages"] = logic.PRINT_PAGES[self.printPages.GetSelection()]
		c["format"] = logic.FORMAT_MODES[self.format.GetSelection()]
		c["runningHead"] = self.runningHead.GetValue().strip()
		c["runningHeadFirstPage"] = self.runningHeadFirstPage.GetValue()
		f = self._fit()
		c["hAlign"] = logic.H_ALIGNS[self.hAlign.GetSelection()][0]
		c["tables"] = logic.TABLE_STYLES[self.tables.GetSelection()][0]
		c["notes"] = logic.NOTE_PLACEMENTS[self.notes.GetSelection()][0]
		c["vAlign"] = logic.V_ALIGNS[self.vAlign.GetSelection()][0]
		c["marginTop"] = self.marginTop.GetValue()
		c["marginLeft"] = self.marginLeft.GetValue()
		c["marginBottom"] = f["bottom"]
		c["marginRight"] = f["right"]
		c["spaceWords"] = self.spaceWords.GetValue()
		c["reviewMarks"] = self.reviewMarks.GetValue()
		c["marginsAtPrint"] = self.marginsAtPrint.GetValue()
		c["serverPath"] = self.serverPath.GetValue().strip()
		c["ocrEngine"] = logic.OCR_ENGINES[self.ocrEngine.GetSelection()]
		c["ocrUrl"] = self.ocrUrl.GetValue().strip()
		c["ocrModel"] = self.ocrModel.GetValue().strip()
		key = self.ocrKey.GetValue().strip()
		if key and plugin is not None:
			try:
				plugin.client().call("ocr.setKey", {"key": key})   # stored encrypted, shared with every program
			except Exception:  # noqa: BLE001
				from logHandler import log
				log.error("ThaiBraille Studio: could not save the Typhoon API key", exc_info=True)
