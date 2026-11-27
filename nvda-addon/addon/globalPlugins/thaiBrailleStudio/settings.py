# -*- coding: utf-8 -*-
# ThaiBraille Studio NVDA add-on — settings panel (NVDA menu > Preferences > Settings).
# Copyright (C) 2026 Peera Pilarit. Licensed under the GNU General Public License version 2.
from __future__ import annotations

import addonHandler
import config
import wx
from gui import guiHelper, nvdaControls
from gui.settingsDialogs import SettingsPanel

from . import logic

addonHandler.initTranslation()

PAGE_NUMBERS = ("None", "BottomRight", "TopRight")


class ThaiBrailleSettingsPanel(SettingsPanel):
	# Translators: settings category name.
	title = _("ThaiBraille Studio")

	def makeSettings(self, settingsSizer):
		from . import CONF_SECTION, is_thai_ui
		c = config.conf[CONF_SECTION]
		thai = is_thai_ui()
		h = guiHelper.BoxSizerHelper(self, sizer=settingsSizer)

		# Translators: label of the braille table choice.
		self.table = h.addLabeledControl(_("Braille &table"), wx.Choice,
			choices=[t[1] if thai else t[2] for t in logic.TABLES])
		self.table.SetSelection(next((i for i, t in enumerate(logic.TABLES) if t[0] == c["table"]), 1))

		# Translators: label of the paper size choice.
		self.paper = h.addLabeledControl(_("&Paper"), wx.Choice,
			choices=[p[1] if thai else p[2] for p in logic.PAPERS])
		self.paper.SetSelection(next((i for i, p in enumerate(logic.PAPERS) if p[0] == c["paper"]), 0))

		# Translators: label; 0 means use the paper size.
		self.width = h.addLabeledControl(_("Cells per line (0 = from paper)"),
			nvdaControls.SelectOnFocusSpinCtrl, min=0, max=200, initial=c["width"])
		# Translators: label; 0 means use the paper size.
		self.lines = h.addLabeledControl(_("Lines per page (0 = from paper)"),
			nvdaControls.SelectOnFocusSpinCtrl, min=0, max=200, initial=c["lines"])

		# Translators: label of the page number position choice.
		self.pageNumbers = h.addLabeledControl(_("Braille page &numbers"), wx.Choice, choices=[
			# Translators: page number option.
			_("none"),
			# Translators: page number option.
			_("bottom right"),
			# Translators: page number option.
			_("top right")])
		self.pageNumbers.SetSelection(PAGE_NUMBERS.index(c["pageNumbers"]) if c["pageNumbers"] in PAGE_NUMBERS else 0)

		# Translators: checkbox.
		self.spaceWords = h.addItem(wx.CheckBox(self, label=_("Put a blank cell between Thai &words")))
		self.spaceWords.SetValue(c["spaceWords"])
		# Translators: checkbox.
		self.reviewMarks = h.addItem(wx.CheckBox(self, label=_("Mark words to review with dots 7 and 8 in the &preview")))
		self.reviewMarks.SetValue(c["reviewMarks"])

		# Translators: label of the path to tbs.exe (empty = bundled copy).
		self.serverPath = h.addLabeledControl(_("BrailleCore program (tbs.exe, empty = built in)"), wx.TextCtrl, value=c["serverPath"])
		# Translators: button to browse for tbs.exe.
		browse = h.addItem(wx.Button(self, label=_("&Browse...")))
		browse.Bind(wx.EVT_BUTTON, self.on_browse)

	def on_browse(self, evt):
		with wx.FileDialog(self, _("BrailleCore program"), wildcard="tbs.exe|tbs.exe", style=wx.FD_OPEN | wx.FD_FILE_MUST_EXIST) as fd:
			if fd.ShowModal() == wx.ID_OK:
				self.serverPath.SetValue(fd.GetPath())

	def onSave(self):
		from . import CONF_SECTION
		c = config.conf[CONF_SECTION]
		c["table"] = logic.TABLES[self.table.GetSelection()][0]
		c["paper"] = logic.PAPERS[self.paper.GetSelection()][0]
		c["width"] = self.width.GetValue()
		c["lines"] = self.lines.GetValue()
		c["pageNumbers"] = PAGE_NUMBERS[self.pageNumbers.GetSelection()]
		c["spaceWords"] = self.spaceWords.GetValue()
		c["reviewMarks"] = self.reviewMarks.GetValue()
		c["serverPath"] = self.serverPath.GetValue().strip()
