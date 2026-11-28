using System;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.Windows.Forms;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin.UI
{
    public sealed class SettingsForm : Form
    {
        private readonly ComboBox _table = Combo(AddinSettings.TableNames);
        private readonly ComboBox _paper = Combo(AddinSettings.PaperNames);
        private readonly NumericUpDown _width = Num(0, 200);
        private readonly NumericUpDown _lines = Num(0, 200);
        private readonly NumericUpDown _indent = Num(0, 10);
        private readonly ComboBox _pageNumbers = Combo(AddinSettings.PageNumberNames);
        private readonly CheckBox _space = new CheckBox { Text = "เว้นช่องระหว่างคำไทย (&W)", AutoSize = true };
        private readonly CheckBox _marks = new CheckBox { Text = "ทำเครื่องหมายจุด 7–8 ที่คำที่ควรตรวจ (เฉพาะตัวอย่าง) (&M)", AutoSize = true };
        private readonly CheckBox _interline = new CheckBox { Text = "พิมพ์ข้อความใต้บรรทัดอักษรเบรลล์ เมื่อพิมพ์ด้วยเครื่องพิมพ์ปกติ (&I)", AutoSize = true };
        private readonly ComboBox _embosser = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 360 };
        private readonly ComboBox _model = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 };
        private readonly ComboBox _embPaper = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 };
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

        public AddinSettings Result { get; private set; }

        public SettingsForm(AddinSettings s, Func<string> updateOcrNow = null, Func<string, string, string, string> testOcr = null)
        {
            Text = "ตั้งค่า Thai Braille Studio";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);

            _table.SelectedIndex = Math.Max(0, Array.IndexOf(AddinSettings.Tables, s.Table));
            _paper.SelectedIndex = Math.Max(0, Array.IndexOf(AddinSettings.Papers, s.Paper));
            _width.Value = s.Width; _lines.Value = s.Lines; _indent.Value = s.Indent;
            _pageNumbers.SelectedIndex = Math.Max(0, Array.IndexOf(AddinSettings.PageNumberModes, s.PageNumbers));
            _space.Checked = s.SpaceWords; _marks.Checked = s.ReviewMarks; _interline.Checked = s.Interline;
            try { foreach (string p in PrinterSettings.InstalledPrinters) _embosser.Items.Add(p); } catch { }
            _embosser.Text = s.Embosser ?? "";
            _model.Items.AddRange(Embossers.All);
            _model.SelectedItem = s.Model;
            FillPapers(s.EmbosserPaper);
            _duplex.Checked = s.Duplex;
            _model.SelectedIndexChanged += (o, e) => FillPapers(null);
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
            Row(t, "ตารางอักษรเบรลล์ (&G)", _table);
            Row(t, "ขนาดกระดาษ (&P)", _paper);
            Row(t, "รุ่นเครื่องพิมพ์อักษรเบรลล์ (&Y)", _model);
            Row(t, "กระดาษของเครื่อง (&A)", _embPaper);
            Row(t, "", _duplex);
            Row(t, "ช่องต่อบรรทัด (0 = ตามกระดาษของเครื่อง) (&C)", _width);
            Row(t, "บรรทัดต่อหน้า (0 = ตามกระดาษของเครื่อง) (&L)", _lines);
            Row(t, "ย่อหน้า (ช่อง) (&N)", _indent);
            Row(t, "เลขหน้า (&U)", _pageNumbers);
            Row(t, "", _space);
            Row(t, "", _marks);
            Row(t, "", _interline);
            Row(t, "เครื่องพิมพ์อักษรเบรลล์ (&E)", _embosser);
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
            Controls.Add(t);
            AcceptButton = ok; CancelButton = cancel;
        }

        private AddinSettings Collect()
        {
            var path = _server.Text.Trim();
            if (path.Length > 0 && !File.Exists(path))
                MessageBox.Show(this, "ไม่พบไฟล์ " + path + " — จะหาตัวแปลอัตโนมัติแทน", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return new AddinSettings
            {
                Table = AddinSettings.Tables[_table.SelectedIndex], Paper = AddinSettings.Papers[_paper.SelectedIndex],
                Width = (int)_width.Value, Lines = (int)_lines.Value, Indent = (int)_indent.Value,
                PageNumbers = AddinSettings.PageNumberModes[_pageNumbers.SelectedIndex],
                SpaceWords = _space.Checked, ReviewMarks = _marks.Checked, Interline = _interline.Checked,
                Embosser = _embosser.Text.Trim(), Copies = (int)_copies.Value, ServerPath = File.Exists(path) ? path : "",
                EmbosserId = SelectedModel.Id, EmbosserPaper = _embPaper.SelectedItem is EmbosserPaper ep ? ep.Id : "",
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
            _duplex.Enabled = m.Duplex;
            _width.Maximum = Math.Min(200, m.MaxCells);
            _lines.Maximum = Math.Min(200, m.MaxLines);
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

        private static void Row(TableLayoutPanel t, string label, Control c)
        {
            if (label.Length > 0)
                t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 8, 0) }, 0, t.RowCount);
            t.Controls.Add(c, 1, t.RowCount);
            t.RowCount++;
        }
    }
}
