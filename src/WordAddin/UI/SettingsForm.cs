using System;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin.UI
{
    public sealed class SettingsForm : Form
    {
        // การแปล: main language; Thai grade + English code (Thai) or the language's grade (another language)
        private readonly ComboBox _lang = Combo(Translations.Languages.Select(l => l.Name).ToArray());
        private readonly ComboBox _thaiGrade = Combo(Translations.ThaiGradeNames);
        private readonly ComboBox _english = Combo(Translations.EnglishNames);
        private readonly ComboBox _langGrade = Combo(new string[0]);
        private readonly TextBox _transInfo = new TextBox { ReadOnly = true, Multiline = true, Height = 44, Width = 420, TabStop = true, BorderStyle = BorderStyle.None };
        private readonly Func<string, string, string> _sample;
        private readonly BookSettings _s0Book;   // kept as it is (edited in the หนังสือ window)
        private readonly NumericUpDown _width = Num(0, 200);
        private readonly NumericUpDown _lines = Num(0, 200);
        private readonly NumericUpDown _indent = Num(0, 10);
        private readonly NumericUpDown _mTop = Num(0, 40), _mLeft = Num(0, 60);
        // flexible layout: where the text sits; the margin on the other side takes the rest
        private readonly ComboBox _hAlign = Combo(PageFit.HAlignNames), _vAlign = Combo(PageFit.VAlignNames);
        private readonly ComboBox _pageNumbers = Combo(AddinSettings.PageNumberNames);
        private readonly ComboBox _printPages = Combo(AddinSettings.PrintPageNames);
        private readonly TextBox _shortcut = new TextBox { Width = 200, ShortcutsEnabled = false };
        private string _inkPaper;
        private readonly string _reportContact;
        private bool _loading = true;
        private readonly Label _paperInfo = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 2, 0, 6) };
        private readonly CheckBox _space = new CheckBox { Text = "เว้นช่องระหว่างคำไทย (&W)", AutoSize = true };
        private readonly CheckBox _marks = new CheckBox { Text = "ทำเครื่องหมายจุด 7–8 ที่คำที่ควรตรวจ (เฉพาะตัวอย่าง) (&M)", AutoSize = true };
        private readonly CheckBox _interline = new CheckBox { Text = "พิมพ์ข้อความตาดีใต้บรรทัดอักษรเบรลล์ เมื่อพิมพ์ด้วยเครื่องพิมพ์ปกติ (&I)", AutoSize = true };
        private readonly ComboBox _embosser = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 360 };
        private readonly ComboBox _model = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 };
        private readonly ComboBox _embPaper = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 };
        // ---- formatting
        private readonly ComboBox _format = Combo(AddinSettings.FormatNames);
        private readonly CheckBox _rSpaces = new CheckBox { Text = "ยุบช่องว่างที่ติดกันเหลือหนึ่งช่อง", AutoSize = true };
        private readonly CheckBox _rPunct = new CheckBox { Text = "ไม่เว้นช่องหน้าเครื่องหมาย , . ) และหลัง (", AutoSize = true };
        private readonly CheckBox _rJoin = new CheckBox { Text = "รวมบรรทัดที่ขาดกลางย่อหน้า (ข้อความจาก Notepad, PDF, OCR)", AutoSize = true };
        private readonly CheckBox _rHead = new CheckBox { Text = "หาหัวเรื่องอัตโนมัติ (บทที่ …, ชื่อเรื่อง, 1.1 …)", AutoSize = true };
        private readonly CheckBox _rList = new CheckBox { Text = "หารายการข้อ (1. ๑. ก. - •): ข้อแรกเซลล์ที่ 1 บรรทัดต่อเซลล์ที่ 3", AutoSize = true };
        private readonly CheckBox _rBlock = new CheckBox { Text = "ข้อความที่ไม่ใช่ย่อหน้า (บรรทัดสั้น) ชิดซ้าย", AutoSize = true };
        private readonly ComboBox _tables = Combo(AddinSettings.TableStyleNames), _notes = Combo(AddinSettings.NotePlacementNames);
        private readonly CheckBox _wordStyles = new CheckBox { Text = "Word: ใช้สไตล์หัวเรื่อง รายการ และข้อความอ้างอิงของเอกสาร", AutoSize = true };
        private readonly TextBox _head = new TextBox { Width = 320 };
        private readonly CheckBox _headTitle = new CheckBox { Text = "ใช้ชื่อเรื่องของเอกสาร Word เป็นหัวกระดาษ เมื่อไม่ได้พิมพ์ไว้", AutoSize = true };
        private readonly CheckBox _headFirst = new CheckBox { Text = "แสดงหัวกระดาษในหน้าแรกด้วย", AutoSize = true };
        private readonly TextBox _headKey = new TextBox { Width = 200, ShortcutsEnabled = false };
        private readonly CheckBox _duplex = new CheckBox { Text = "พิมพ์สองหน้า (interpoint) (&D)", AutoSize = true };
        private readonly NumericUpDown _copies = Num(1, 99);
        private readonly TextBox _server = new TextBox { Width = 280 };
        private readonly ComboBox _ocr = Combo(AddinSettings.OcrEngineNames);
        private readonly TextBox _ocrUrl = new TextBox { Width = 360 };
        private readonly TextBox _ocrModel = new TextBox { Width = 200 };
        private readonly TextBox _ocrKey = new TextBox { Width = 360, UseSystemPasswordChar = true };
        private readonly TextBox _tesseract = new TextBox { Width = 360 };
        private bool _keyChanged;
        private readonly CheckBox _autoOcr = new CheckBox { Text = "ตรวจและอัปเดต OCR อัตโนมัติวันละครั้ง (&U)", AutoSize = true };
        private readonly CheckBox _asSeen = new CheckBox
        {
            Text = "แสดงผลตามที่เห็น: หน้าเริ่มชิดซ้ายบน ระยะขอบใส่ตอนส่งพิมพ์ (ค่าเริ่มต้น) (&8)", AutoSize = true,
            AccessibleDescription = "ไม่เลือก = แบบเดิม: ระยะขอบอยู่ในหน้าตัวอย่างและในไฟล์ BRF/PEF",
        };
        private readonly ComboBox _pictures = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
        private readonly CheckBox _autoUpdate = new CheckBox { Text = "ตรวจหา Thai Braille Studio รุ่นใหม่อัตโนมัติสัปดาห์ละครั้ง (&6)", AutoSize = true };
        private readonly TextBox _team = new TextBox { Width = 280 };
        private bool _teamApprover;
        private string _lastUpdateCheck;

        public AddinSettings Result { get; private set; }

        public SettingsForm(AddinSettings s, Func<string> updateOcrNow = null, Func<string, string, string, string> testOcr = null, bool showShortcut = true,
            Func<string, string, string> sample = null)
        {
            _sample = sample;
            _s0Book = s.Book;
            Text = "ตั้งค่า Thai Braille Studio";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);

            SetTranslation(s.Table, s.ThaiTable);
            _lang.SelectedIndexChanged += (o, e) => { FillLangGrades(null); ShowTranslation(); };
            foreach (var c in new[] { _thaiGrade, _english, _langGrade }) c.SelectedIndexChanged += (o, e) => ShowTranslation();
            _transInfo.AccessibleName = "ผลการแปลที่เลือก และตัวอย่าง";
            _inkPaper = s.Paper;
            _reportContact = s.ReportContact;
            _width.Value = s.Width; _lines.Value = s.Lines; _indent.Value = s.Indent;
            _mTop.Value = Math.Min(_mTop.Maximum, s.MarginTop); _mLeft.Value = Math.Min(_mLeft.Maximum, s.MarginLeft);
            _hAlign.SelectedIndex = Math.Max(0, Array.IndexOf(PageFit.HAligns, s.HAlign));
            _vAlign.SelectedIndex = Math.Max(0, Array.IndexOf(PageFit.VAligns, s.VAlign));
            _pageNumbers.SelectedIndex = Math.Max(0, Array.IndexOf(AddinSettings.PageNumberModes, s.PageNumbers));
            _printPages.SelectedIndex = Math.Max(0, Array.IndexOf(AddinSettings.PrintPageModes, s.PrintPages));
            _shortcut.Text = s.PrintPageShortcut ?? "";
            _shortcut.AccessibleName = "คีย์ลัดแทรกหน้าอ้างอิงตาดีใน Word";
            _shortcut.AccessibleDescription = "กดคีย์ที่ต้องการ เช่น Ctrl+Alt+Shift+P (ต้องมี Ctrl หรือ Alt) · Backspace หรือ Delete = ไม่ใช้คีย์ลัด";
            _shortcut.KeyDown += (o, e) => OnShortcutKey(_shortcut, e);
            _shortcut.KeyPress += (o, e) => e.Handled = true;
            _headKey.Text = s.HeaderShortcut ?? "";
            _headKey.AccessibleName = "คีย์ลัดแทรกหัวกระดาษใน Word";
            _headKey.AccessibleDescription = _shortcut.AccessibleDescription;
            _headKey.KeyDown += (o, e) => OnShortcutKey(_headKey, e);
            _headKey.KeyPress += (o, e) => e.Handled = true;
            _format.SelectedIndex = Math.Max(0, Array.IndexOf(AddinSettings.FormatModes, s.Format));
            _rSpaces.Checked = s.CollapseSpaces; _rPunct.Checked = s.TidyPunctuation; _rJoin.Checked = s.JoinLines;
            _rHead.Checked = s.DetectHeadings; _rList.Checked = s.DetectLists; _rBlock.Checked = s.FlushLeftShortLines;
            _wordStyles.Checked = s.UseWordStyles;
            _tables.SelectedIndex = Math.Max(0, Array.IndexOf(AddinSettings.TableStyles, s.TableStyle));
            _notes.SelectedIndex = Math.Max(0, Array.IndexOf(AddinSettings.NotePlacements, s.NotePlacement));
            _format.SelectedIndexChanged += (o, e) => ShowRules();
            ShowRules();
            _head.Text = s.RunningHead ?? "";
            _head.AccessibleName = "หัวกระดาษ";
            _head.AccessibleDescription = "อยู่กึ่งกลางบรรทัดบนสุดของทุกหน้า เปลี่ยนกลางเอกสารได้ด้วย [[หัวกระดาษ …]]";
            _headTitle.Checked = s.RunningHeadFromTitle; _headFirst.Checked = s.RunningHeadFirstPage;
            _space.Checked = s.SpaceWords; _marks.Checked = s.ReviewMarks; _interline.Checked = s.Interline;
            try { foreach (string p in PrinterSettings.InstalledPrinters) _embosser.Items.Add(p); } catch { }
            _embosser.Text = s.Embosser ?? "";
            _model.Items.AddRange(Embossers.All);
            _model.SelectedItem = s.Model;
            FillPapers(s.EmbosserId == "generic" ? s.Paper : s.EmbosserPaper);
            _duplex.Checked = s.Duplex;
            _model.SelectedIndexChanged += (o, e) => FillPapers(null);
            _embPaper.SelectedIndexChanged += (o, e) => OnPaperChanged();
            foreach (var n in new[] { _mTop, _mLeft, _width, _lines }) n.ValueChanged += (o, e) => ShowPaperInfo();
            _hAlign.SelectedIndexChanged += (o, e) => ShowPaperInfo();
            _vAlign.SelectedIndexChanged += (o, e) => ShowPaperInfo();
            _copies.Value = Math.Max(1, s.Copies);
            _server.Text = s.ServerPath ?? "";
            _ocr.SelectedIndex = Math.Max(0, Array.IndexOf(AddinSettings.OcrEngines, s.OcrEngine));
            _ocrUrl.Text = s.OcrUrl ?? ""; _ocrModel.Text = s.OcrModel ?? ""; _tesseract.Text = s.TesseractPath ?? "";
            _ocrKey.Text = SettingsStore.LoadOcrKey().Length > 0 ? "********" : "";
            _ocrKey.TextChanged += (o, e) => _keyChanged = true;
            _ocrUrl.AccessibleName = "ที่อยู่เซิร์ฟเวอร์ Typhoon OCR (เว้นว่าง = api.opentyphoon.ai)";
            _ocrKey.AccessibleName = "API key ของ opentyphoon.ai";
            _tesseract.AccessibleName = "ตำแหน่ง tesseract.exe (เว้นว่าง = หาอัตโนมัติ)";

            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            Row(t, "ภาษาหลักของเอกสาร (&G)", _lang);
            Row(t, "เกรดภาษาไทย (&1)", _thaiGrade);
            Row(t, "คำภาษาอังกฤษในเอกสาร (&2)", _english);
            Row(t, "เกรดของภาษา (&3)", _langGrade);
            Row(t, "", _transInfo);
            Row(t, "เครื่องพิมพ์อักษรเบรลล์ (&Y)", _model);
            Row(t, "ชนิดกระดาษ (&P)", _embPaper);
            Row(t, "", _paperInfo);
            Row(t, "", _duplex);
            Row(t, "ตัวอักษรต่อบรรทัด (0 = ตามกระดาษที่เลือก) (&C)", _width);
            Row(t, "บรรทัดต่อหน้า (0 = ตามกระดาษที่เลือก) (&L)", _lines);
            Row(t, "ตำแหน่งข้อความแนวนอน (&V)", _hAlign);
            Row(t, "ระยะขอบซ้าย (ตัวอักษร) (&Z)", _mLeft);
            Row(t, "ตำแหน่งข้อความแนวตั้ง (&X)", _vAlign);
            Row(t, "ระยะขอบบน (บรรทัด) (&B)", _mTop);
            _asSeen.Checked = s.MarginsAtPrint;
            Row(t, "", _asSeen);
            _pictures.Items.AddRange(WordPictures.DefaultModeNames);
            _pictures.SelectedIndex = Math.Max(0, Array.IndexOf(WordPictures.DefaultModes, s.Pictures));
            Row(t, "รูปภาพใน Word ที่ยังไม่ได้จัดรูปแบบ (&9)", _pictures);
            Row(t, "ย่อหน้า (ตัวอักษร) (&N)", _indent);
            Row(t, "ตำแหน่งเลขหน้าอักษรเบรลล์ (&U)", _pageNumbers);
            Row(t, "ตำแหน่งหน้าอ้างอิงตาดี (&F)", _printPages);
            if (showShortcut) Row(t, "คีย์ลัดแทรกหน้าอ้างอิงตาดีใน Word (&H)", _shortcut);
            Row(t, "การจัดรูปแบบ (&J)", _format);
            foreach (var r in new[] { _rSpaces, _rPunct, _rJoin, _rHead, _rList, _rBlock }) Row(t, "", r);
            Row(t, "", _wordStyles);
            Row(t, "ตาราง (&4)", _tables);
            Row(t, "เชิงอรรถ (&5)", _notes);
            Row(t, "หัวกระดาษ (&Q)", _head);
            if (showShortcut) Row(t, "", _headTitle);
            Row(t, "", _headFirst);
            if (showShortcut) Row(t, "คีย์ลัดแทรกหัวกระดาษใน Word", _headKey);
            Row(t, "", _space);
            Row(t, "", _marks);
            Row(t, "", _interline);
            Row(t, "เลือกเครื่องพิมพ์อักษรเบรลล์ (&E)", _embosser);
            Row(t, "จำนวนชุด (&O)", _copies);
            var browse = new Button { Text = "เลือก...", AutoSize = true };
            browse.Click += (o, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "tbs.exe|tbs.exe|โปรแกรม (*.exe)|*.exe" })
                    if (d.ShowDialog(this) == DialogResult.OK) _server.Text = d.FileName;
            };
            var sp = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            sp.Controls.Add(_server); sp.Controls.Add(browse);
            _server.AccessibleName = "ตำแหน่งตัวแปล tbs.exe (เว้นว่าง = หาอัตโนมัติ)";
            Row(t, "ตัวแปล tbs.exe (ว่าง = อัตโนมัติ) (&S)", sp);

            Row(t, "OCR สำหรับ PDF สแกนและภาพ (&R)", _ocr);
            Row(t, "Typhoon: เซิร์ฟเวอร์ (ว่าง = opentyphoon.ai)", _ocrUrl);
            Row(t, "Typhoon: โมเดล (ว่าง = typhoon-ocr)", _ocrModel);
            Row(t, "Typhoon: API key (&K)", _ocrKey);
            var links = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            links.Controls.Add(Link("วิธีเชื่อมต่อ Typhoon OCR (คู่มือ)", TyphoonGuideUrl));
            links.Controls.Add(Link("ขอ API key ที่ playground.opentyphoon.ai", TyphoonKeyUrl));
            Row(t, "", links);
            Row(t, "Tesseract: tesseract.exe (ว่าง = อัตโนมัติ)", _tesseract);
            if (testOcr != null)
            {
                var test = new Button { Text = "ทดสอบการเชื่อมต่อ Typhoon (&T)", AutoSize = true };
                test.Click += (o, e) =>
                {
                    try
                    {
                        var key = _keyChanged ? _ocrKey.Text.Trim() : null;   // unchanged "********" = the saved key
                        MessageBox.Show(this, testOcr(_ocrUrl.Text.Trim(), key, _ocrModel.Text.Trim()), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                };
                Row(t, "", test);
            }
            _autoOcr.Checked = s.AutoUpdateOcr;
            Row(t, "", _autoOcr);
            _autoUpdate.Checked = s.AutoUpdate;
            Row(t, "", _autoUpdate);
            _team.Text = s.TeamFolder ?? ""; _teamApprover = s.TeamApprover; _lastUpdateCheck = s.LastUpdateCheck;
            _team.AccessibleName = "โฟลเดอร์คำแก้ร่วมของทีม (เว้นว่าง = ไม่ใช้)";
            var teamBrowse = new Button { Text = "เลือก...", AutoSize = true };
            teamBrowse.Click += (o, e) =>
            {
                using (var d = new FolderBrowserDialog { Description = "โฟลเดอร์ร่วมของทีมที่เก็บคำแก้ (เช่น \\\\server\\braille)", ShowNewFolderButton = true })
                    if (d.ShowDialog(this) == DialogResult.OK) _team.Text = d.SelectedPath;
            };
            var tp = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            tp.Controls.Add(_team); tp.Controls.Add(teamBrowse);
            Row(t, "โฟลเดอร์คำแก้ร่วมของทีม (&7)", tp);
            if (updateOcrNow != null)
            {
                var now = new Button { Text = "อัปเดต OCR ตอนนี้", AutoSize = true };
                now.Click += (o, e) =>
                {
                    try { MessageBox.Show(this, updateOcrNow(), Text, MessageBoxButtons.OK, MessageBoxIcon.Information); }
                    catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                };
                Row(t, "", now);
            }
            var ocrHint = new Label
            {
                AutoSize = true, MaximumSize = new Size(620, 0), ForeColor = SystemColors.GrayText,
                Text = "Typhoon OCR อ่านภาษาไทยได้แม่นที่สุด: ใช้ API key จาก opentyphoon.ai (ภาพหน้าเอกสารจะถูกส่งไปประมวลผลที่บริการนั้น) " +
                       "หรือรันโมเดลเองในเครื่องของโรงเรียนด้วย vLLM/Ollama แล้วใส่ที่อยู่เซิร์ฟเวอร์ (ไม่มีข้อมูลออกนอกเครื่อง). " +
                       "Tesseract ทำงานออฟไลน์ ติดตั้งพร้อมภาษาไทย (tha)",
            };
            t.Controls.Add(ocrHint, 0, t.RowCount); t.SetColumnSpan(ocrHint, 2); t.RowCount++;

            var hint = new Label
            {
                AutoSize = true, MaximumSize = new Size(620, 0), ForeColor = SystemColors.GrayText,
                Text = "เครื่อง Index: ติดตั้งไดรเวอร์ของ Index หรือคิวพิมพ์ \"Generic / Text Only\" บนพอร์ต USB/เครือข่ายของเครื่อง " +
                       "และตั้งตารางอักษรเบรลล์ที่เครื่องเป็น US computer braille (BRF). รุ่น V3, V4, V5 ส่วนเสริมส่งขนาดหน้า " +
                       "พิมพ์สองหน้า และจำนวนชุดไปให้เครื่องเอง; รุ่น V2 และ Blue-Bar ต้องตั้งขนาดหน้าที่แผงควบคุมของเครื่อง",
            };
            t.Controls.Add(hint, 0, t.RowCount); t.SetColumnSpan(hint, 2); t.RowCount++;

            var ok = new Button { Text = "ตกลง", AutoSize = true };
            var cancel = new Button { Text = "ยกเลิก", DialogResult = DialogResult.Cancel, AutoSize = true };
            ok.Click += (o, e) =>
            {
                Result = Collect();
                if (_keyChanged) SettingsStore.SaveOcrKey(_ocrKey.Text.Trim());
                DialogResult = DialogResult.OK;
            };
            var bp = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
            bp.Controls.Add(cancel); bp.Controls.Add(ok);
            t.Controls.Add(bp, 1, t.RowCount); t.RowCount++;
            // Taller than the screen: the settings scroll (the focused control is scrolled into view; Enter = OK, Esc = cancel).
            var size = t.GetPreferredSize(Size.Empty);
            int maxH = (int)(Screen.FromPoint(Cursor.Position).WorkingArea.Height * 0.85);
            if (size.Height + 60 > maxH)
            {
                AutoSize = false;
                t.Dock = DockStyle.Top;
                var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
                scroll.Controls.Add(t);
                Controls.Add(scroll);
                ClientSize = new Size(size.Width + SystemInformation.VerticalScrollBarWidth + Padding.Horizontal + 8, maxH - 40);
            }
            else Controls.Add(t);
            AcceptButton = ok; CancelButton = cancel;
            _loading = false;
            ShowPaperInfo();
        }

        private AddinSettings Collect()
        {
            var path = _server.Text.Trim();
            if (path.Length > 0 && !File.Exists(path))
                MessageBox.Show(this, "ไม่พบไฟล์ " + path + " — จะหาตัวแปลอัตโนมัติแทน", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            var paper = _embPaper.SelectedItem as EmbosserPaper;
            bool file = SelectedModel.Id == "generic";
            // For a braille file the paper type is also the ink paper; for an Index embosser the ink print keeps a
            // standard size (the embosser paper when it is one, else the last one chosen).
            var ink = paper != null && Array.IndexOf(AddinSettings.Papers, paper.Id) >= 0 ? paper.Id : (_inkPaper ?? "a4");
            return new AddinSettings
            {
                Table = SelectedTable(), ThaiTable = SelectedThaiTable(), Paper = ink,
                MarginTop = (int)_mTop.Value, MarginLeft = (int)_mLeft.Value,
                HAlign = PageFit.HAligns[Math.Max(0, _hAlign.SelectedIndex)], VAlign = PageFit.VAligns[Math.Max(0, _vAlign.SelectedIndex)],
                PrintPages = AddinSettings.PrintPageModes[Math.Max(0, _printPages.SelectedIndex)], PrintPageShortcut = _shortcut.Text.Trim(),
                ReportContact = _reportContact ?? "",
                TeamFolder = _team.Text.Trim(), TeamApprover = _teamApprover, AutoUpdate = _autoUpdate.Checked, LastUpdateCheck = _lastUpdateCheck ?? "",
                MarginsAtPrint = _asSeen.Checked,
                Pictures = WordPictures.DefaultModes[Math.Max(0, _pictures.SelectedIndex)],
                Format = AddinSettings.FormatModes[Math.Max(0, _format.SelectedIndex)],
                CollapseSpaces = _rSpaces.Checked, TidyPunctuation = _rPunct.Checked, JoinLines = _rJoin.Checked,
                DetectHeadings = _rHead.Checked, DetectLists = _rList.Checked, FlushLeftShortLines = _rBlock.Checked,
                UseWordStyles = _wordStyles.Checked, Book = _s0Book,
                TableStyle = AddinSettings.TableStyles[Math.Max(0, _tables.SelectedIndex)],
                NotePlacement = AddinSettings.NotePlacements[Math.Max(0, _notes.SelectedIndex)],
                RunningHead = _head.Text.Trim(), RunningHeadFromTitle = _headTitle.Checked, RunningHeadFirstPage = _headFirst.Checked,
                HeaderShortcut = _headKey.Text.Trim(),
                Width = (int)_width.Value, Lines = (int)_lines.Value, Indent = (int)_indent.Value,
                PageNumbers = AddinSettings.PageNumberModes[_pageNumbers.SelectedIndex],
                SpaceWords = _space.Checked, ReviewMarks = _marks.Checked, Interline = _interline.Checked,
                Embosser = _embosser.Text.Trim(), Copies = (int)_copies.Value, ServerPath = File.Exists(path) ? path : "",
                EmbosserId = SelectedModel.Id, EmbosserPaper = !file && paper != null ? paper.Id : "",
                Duplex = _duplex.Checked && SelectedModel.Duplex,
                OcrEngine = AddinSettings.OcrEngines[Math.Max(0, _ocr.SelectedIndex)], OcrUrl = _ocrUrl.Text.Trim(),
                OcrModel = _ocrModel.Text.Trim(), TesseractPath = _tesseract.Text.Trim(), AutoUpdateOcr = _autoOcr.Checked,
            };
        }

        private EmbosserModel SelectedModel { get { return _model.SelectedItem as EmbosserModel ?? Embossers.All[0]; } }

        private void FillPapers(string selectId)
        {
            var m = SelectedModel;
            _embPaper.Items.Clear();
            _embPaper.Items.AddRange(m.Papers);
            _embPaper.SelectedItem = Embossers.FindPaper(m, selectId);
            _width.Maximum = Math.Min(200, m.MaxCells);
            _lines.Maximum = Math.Min(200, m.MaxLines);
            OnPaperChanged();
        }

        /// <summary>A new paper type brings its own well-centred margins and fills the page (0 = from the paper).</summary>
        private void OnPaperChanged()
        {
            var p = _embPaper.SelectedItem as EmbosserPaper;
            if (p == null) return;
            if (!_loading)
            {
                _mTop.Value = Math.Min(_mTop.Maximum, p.Top); _mLeft.Value = Math.Min(_mLeft.Maximum, p.Left);
                _hAlign.SelectedIndex = 0; _vAlign.SelectedIndex = 0;
                _width.Value = 0; _lines.Value = 0;
            }
            _duplex.Enabled = SelectedModel.Duplex && !p.Booklet;
            ShowPaperInfo();
        }

        private void ShowPaperInfo()
        {
            var p = _embPaper.SelectedItem as EmbosserPaper;
            if (p == null) { _paperInfo.Text = ""; return; }
            string h = PageFit.HAligns[Math.Max(0, _hAlign.SelectedIndex)], v = PageFit.VAligns[Math.Max(0, _vAlign.SelectedIndex)];
            _mLeft.Enabled = h == "Custom";
            _mTop.Enabled = v == "Custom";
            var f = PageFit.Compute(p, (int)_width.Value, (int)_lines.Value, h, v, (int)_mLeft.Value, (int)_mTop.Value);
            // the chosen margin never pushes the text off the paper: show what is actually used
            if (h != "Custom") SetQuiet(_mLeft, f.Left);
            if (v != "Custom") SetQuiet(_mTop, f.Top);
            var text = f.Describe();
            if (p.Booklet) text += " · บุ๊กเล็ต: แผ่นแนวนอนพับครึ่ง หน้าละครึ่งแผ่น";
            _paperInfo.Text = text;
            _paperInfo.AccessibleName = text;
        }

        private void SetQuiet(NumericUpDown n, int value)
        {
            value = (int)Math.Max(n.Minimum, Math.Min(n.Maximum, value));
            if (n.Value != value) n.Value = value;   // ShowPaperInfo again: harmless, values are stable
        }

        /// <summary>The shortcut box records the keys pressed: Ctrl/Alt + a letter, digit or F-key.</summary>
        /// <summary>The rule boxes apply in "กำหนดเอง"; the other modes show what they do.</summary>
        private void ShowRules()
        {
            var mode = AddinSettings.FormatModes[Math.Max(0, _format.SelectedIndex)];
            foreach (var r in new[] { _rSpaces, _rPunct, _rJoin, _rHead, _rList, _rBlock })
            {
                r.Enabled = mode == "Custom";
                if (mode == "Auto") r.Checked = true;
                if (mode == "Original") r.Checked = false;
            }
        }

        private void OnShortcutKey(TextBox box, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Tab && !e.Control && !e.Alt) return;            // keep Tab for moving on
            e.SuppressKeyPress = true; e.Handled = true;
            if ((e.KeyCode == Keys.Back || e.KeyCode == Keys.Delete) && e.Modifiers == Keys.None) { box.Text = ""; return; }
            if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.Menu) return;
            var mods = (e.Control ? KeyShortcut.Mods.Ctrl : 0) | (e.Alt ? KeyShortcut.Mods.Alt : 0) | (e.Shift ? KeyShortcut.Mods.Shift : 0);
            var text = KeyShortcut.Format(mods, (int)e.KeyCode);
            KeyShortcut.Mods m; int k;
            if (KeyShortcut.TryParse(text, out m, out k)) { box.Text = text; box.SelectAll(); }
        }

        public const string TyphoonGuideUrl = "https://github.com/9Peera/BrailleTranslation/blob/main/docs/typhoon-ocr.md";
        public const string TyphoonKeyUrl = "https://playground.opentyphoon.ai";

        /// <summary>A link that opens in the browser (Tab reaches it, Enter or Space opens it).</summary>
        private LinkLabel Link(string text, string url)
        {
            var l = new LinkLabel { Text = text, AutoSize = true, TabStop = true, Margin = new Padding(0, 6, 16, 6) };
            l.AccessibleName = text;
            l.AccessibleDescription = url;
            l.LinkClicked += (o, e) =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
                catch (Exception ex) { MessageBox.Show(this, url + "\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            return l;
        }

        private static ComboBox Combo(string[] items)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 };
            c.Items.AddRange(items);
            return c;
        }

        private static NumericUpDown Num(int min, int max) { return new NumericUpDown { Minimum = min, Maximum = max, Width = 90 }; }

        private TranslationLanguage SelectedLanguage => Translations.Languages[Math.Max(0, _lang.SelectedIndex)];

        private string SelectedThaiTable() => Translations.ThaiTable(Translations.ThaiGrades[Math.Max(0, _thaiGrade.SelectedIndex)],
            Translations.English[Math.Max(0, _english.SelectedIndex)]);

        private string SelectedTable()
        {
            var l = SelectedLanguage;
            return l.Id == "th" ? SelectedThaiTable() : l.Tables[Math.Max(0, Math.Min(l.Tables.Length - 1, _langGrade.SelectedIndex))];
        }

        private void SetTranslation(string table, string thaiTable)
        {
            var lang = Translations.LanguageOf(table);
            _lang.SelectedIndex = Array.IndexOf(Translations.Languages, lang);
            var th = Translations.SplitThai(lang.Id == "th" ? table : thaiTable) ?? Tuple.Create("g1", "ueb-g1");
            _thaiGrade.SelectedIndex = Math.Max(0, Array.IndexOf(Translations.ThaiGrades, th.Item1));
            _english.SelectedIndex = Math.Max(0, Array.IndexOf(Translations.English, th.Item2));
            FillLangGrades(lang.Id == "th" ? null : table);
            ShowTranslation();
        }

        private void FillLangGrades(string table)
        {
            var l = SelectedLanguage;
            _langGrade.Items.Clear();
            _langGrade.Items.AddRange(l.Id == "th" ? new object[] { "(ใช้เกรดภาษาไทยด้านบน)" } : l.GradeNames.Cast<object>().ToArray());
            _langGrade.SelectedIndex = l.Id == "th" ? 0 : Math.Max(0, Array.IndexOf(l.Tables, table));
            _langGrade.Enabled = l.Id != "th" && l.Tables.Length > 1;
            // Thai grade stays available: it is used for Thai words inside another language too.
            _english.Enabled = l.Id == "th";
        }

        private void ShowTranslation()
        {
            var table = SelectedTable();
            var text = "ผลการแปล: " + Translations.Describe(table, SelectedThaiTable());
            if (_sample != null)
            {
                const string sampleThai = "แมวกินปลา The cat 123";
                var l = SelectedLanguage;
                var sampleText = l.Id == "th" ? sampleThai : SampleOf(l.Id);
                try { text += "\r\nตัวอย่าง: " + sampleText + " = " + _sample(table, sampleText); } catch { }
            }
            _transInfo.Text = text;
        }

        private static string SampleOf(string id)
        {
            switch (id)
            {
                case "lo": return "ສະບາຍດີ";
                case "km": return "ជំរាបសួរ";
                case "my": return "မင်္ဂလာပါ";
                case "vi": return "Xin chào";
                case "ms": case "id": return "Selamat pagi";
                case "fil": return "Magandang umaga";
                case "en": return "The cat and the dog";
                case "zh": case "zh-tw": case "yue": return "你好";
                case "ja": return "こんにちは";
                case "ko": return "안녕하세요";
                default: return "แมว";
            }
        }

        private static void Row(TableLayoutPanel t, string label, Control c)
        {
            if (label.Length > 0)
                t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 8, 0) }, 0, t.RowCount);
            t.Controls.Add(c, 1, t.RowCount);
            t.RowCount++;
        }
    }
}
