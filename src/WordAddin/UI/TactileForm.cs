using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ThaiBraille.Client;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin.UI
{
    /// <summary>
    /// ภาพนูน: turns a picture into raised dots, like TactileView — choose the picture, the filters (line drawing,
    /// filled areas, threshold, invert, line thickness, specks), a braille title; then insert it in the document,
    /// save or emboss it as braille cells, or print it at high resolution through the embosser's Windows driver.
    /// </summary>
    public sealed class TactileForm : Form
    {
        private readonly BrailleHost _host;
        private readonly Action<string> _insert;
        private readonly TextBox _file = new TextBox { Width = 330, ReadOnly = true };
        private readonly ComboBox _kind = Combo(TactileLogic.KindNames);
        private readonly ComboBox _mode = Combo(TactileLogic.ModeNames);
        private readonly CheckBox _autoThreshold = new CheckBox { Text = "ความเข้มอัตโนมัติ (&A)", AutoSize = true, Checked = true };
        private readonly NumericUpDown _threshold = new NumericUpDown { Minimum = 1, Maximum = 254, Value = 128, Width = 90 };
        private readonly CheckBox _invert = new CheckBox { Text = "กลับสี: ภาพเส้นสีอ่อนบนพื้นสีเข้ม (&V)", AutoSize = true };
        private readonly NumericUpDown _thicken = new NumericUpDown { Minimum = 0, Maximum = 5, Width = 90 };
        private readonly NumericUpDown _speck = new NumericUpDown { Minimum = 0, Maximum = 50, Value = 2, Width = 90 };
        private readonly TextBox _title = new TextBox { Width = 420 };
        private readonly NumericUpDown _cells = new NumericUpDown { Minimum = 4, Maximum = 200, Width = 90 };
        private readonly NumericUpDown _lines = new NumericUpDown { Minimum = 3, Maximum = 200, Width = 90 };
        private readonly NumericUpDown _pitch = new NumericUpDown { Minimum = 10, Maximum = 50, Value = 20, Width = 90 };
        private readonly ComboBox _printer = new ComboBox { Width = 330, DropDownStyle = ComboBoxStyle.DropDown };
        private readonly TextBox _info = new TextBox { ReadOnly = true, Multiline = true, Width = 520, Height = 64, ScrollBars = ScrollBars.Vertical };
        private readonly PictureBox _preview = new PictureBox { Width = 300, Height = 400, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle };
        private readonly Button _insertBtn = new Button { Text = "แทรกในเอกสาร (&I)", AutoSize = true };
        private readonly Button _saveBtn = new Button { Text = "บันทึก BRF... (&S)", AutoSize = true };
        private readonly Button _embossBtn = new Button { Text = "พิมพ์ภาพนูน (&E)", AutoSize = true };
        private readonly Button _testBtn = new Button { Text = "พิมพ์หน้าทดสอบ (&T)", AutoSize = true };
        private readonly Button _previewBtn = new Button { Text = "ดูผล (&P)", AutoSize = true };
        private readonly Button _choose = new Button { Text = "เลือกภาพ... (&O)", AutoSize = true };
        private readonly CheckBox _center = new CheckBox { Text = "จัดกึ่งกลางบรรทัด (&G)", AutoSize = true };
        private readonly CheckBox _newPage = new CheckBox { Text = "เริ่มหน้าอักษรเบรลล์ใหม่ (&J)", AutoSize = true };
        private readonly ComboBox _use = Combo(WordPictures.ModeNames);
        private readonly Label _useLabel = new Label { Text = "การแปลภาพนี้ (&U)", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 8, 0), Visible = false };
        private string _png;            // the picture as PNG for the translator
        private GraphicResult _last;
        private int _defaultCells, _defaultLines;
        private Func<PictureSetting, string, bool> _savePicture;   // a picture of the Word document: keeps its settings

        public TactileForm(BrailleHost host, Action<string> insert)
        {
            _host = host; _insert = insert;
            Text = "ภาพนูน — Thai Braille Studio";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);

            var s = host.Settings;
            _kind.SelectedIndex = 0; _mode.SelectedIndex = 0;
            _cells.Value = Math.Max(4, Math.Min(200, s.TextCells > 0 ? s.TextCells : 30));
            _lines.Value = Math.Max(3, Math.Min(200, s.TextLines > 1 ? s.TextLines - 1 : 24));
            try { foreach (string p in PrinterSettings.InstalledPrinters) _printer.Items.Add(p); } catch { }
            _printer.Text = (s.Embosser ?? "").Length > 0 ? s.Embosser : _printer.Items.Cast<string>().FirstOrDefault(p => p.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0) ?? "";
            _threshold.Enabled = false;
            _autoThreshold.CheckedChanged += (o, e) => _threshold.Enabled = !_autoThreshold.Checked && _mode.Enabled;
            _kind.SelectedIndexChanged += (o, e) => ShowKind();
            _info.AccessibleName = "ผลภาพนูน";
            _preview.AccessibleName = "ภาพตัวอย่างจุดนูน";
            _pitch.DecimalPlaces = 0;

            var choose = _choose;
            choose.Click += (o, e) => ChoosePicture();
            _defaultCells = (int)_cells.Value; _defaultLines = (int)_lines.Value;
            _use.SelectedIndex = 0; _use.Visible = false;
            _use.SelectedIndexChanged += (o, e) => ShowKind();
            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true };
            var filePanel = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            filePanel.Controls.Add(_file); filePanel.Controls.Add(choose);
            Row(t, "ไฟล์ภาพ", filePanel);
            t.Controls.Add(_useLabel, 0, t.RowCount); _use.AccessibleName = "การแปลภาพนี้";
            t.Controls.Add(_use, 1, t.RowCount); t.RowCount++;
            Row(t, "ชนิดภาพนูน (&K)", _kind);
            Row(t, "รูปแบบ (&M)", _mode);
            Row(t, "", _autoThreshold);
            Row(t, "ความเข้ม 1–254: ค่าสูง = ส่วนที่จางก็นูน (&H)", _threshold);
            Row(t, "", _invert);
            Row(t, "เพิ่มความหนาเส้น (จุด) (&W)", _thicken);
            Row(t, "ลบกลุ่มจุดที่เล็กกว่า (จุด) (&R)", _speck);
            Row(t, "ชื่อภาพ (อักษรเบรลล์ด้านบนภาพ) (&N)", _title);
            Row(t, "ความกว้าง (ตัวอักษร) (&C)", _cells);
            Row(t, "ความสูงไม่เกิน (บรรทัด) (&L)", _lines);
            Row(t, "", _center);
            Row(t, "", _newPage);
            Row(t, "ระยะห่างจุดภาพ (0.1 มม., Index = 20) (&D)", _pitch);
            Row(t, "เครื่องพิมพ์สำหรับภาพความละเอียดสูง (&Y)", _printer);
            Row(t, "", _info);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Bottom };
            var close = new Button { Text = "ปิด", AutoSize = true, DialogResult = DialogResult.Cancel };
            foreach (var b in new[] { _previewBtn, _insertBtn, _saveBtn, _embossBtn, _testBtn, close }) buttons.Controls.Add(b);
            _insertBtn.Visible = insert != null;
            _previewBtn.Click += (o, e) => Run(() => Make());
            _insertBtn.Click += (o, e) => Run(() => { if (_savePicture != null) SavePicture(); else InsertMarker(); });
            _saveBtn.Click += (o, e) => Run(SaveBrf);
            _embossBtn.Click += (o, e) => Run(Emboss);
            _testBtn.Click += (o, e) => Run(PrintTest);
            CancelButton = close;
            AcceptButton = _previewBtn;

            var main = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            main.Controls.Add(t); main.Controls.Add(_preview);
            var all = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            all.Controls.Add(main); all.Controls.Add(buttons);
            Controls.Add(all);
            ShowKind();
            _info.Text = "เลือกภาพก่อน (PNG, JPEG, BMP, GIF, TIFF) แล้วกด ดูผล หรือกด พิมพ์หน้าทดสอบ เพื่อตรวจการตั้งค่าเครื่องพิมพ์";
        }

        private bool High => _kind.SelectedIndex == 1;

        private void ShowKind()
        {
            bool dots = _savePicture == null || _use.SelectedIndex == 0;   // a picture described in words has no dots to set
            _cells.Enabled = _lines.Enabled = _center.Enabled = !High && dots;
            _mode.Enabled = _autoThreshold.Enabled = _invert.Enabled = _thicken.Enabled = _speck.Enabled = dots;
            _threshold.Enabled = dots && !_autoThreshold.Checked;
            _pitch.Enabled = _printer.Enabled = _testBtn.Enabled = High;
            _saveBtn.Enabled = !High && dots;
            _insertBtn.Enabled = !High || _savePicture != null;
        }

        /// <summary>
        /// A picture of the Word document (inserted in Word, or there already): the same tool, but "บันทึกการจัดรูปแบบ"
        /// keeps the settings with the document (the picture is translated where it is) instead of inserting a marker.
        /// </summary>
        public TactileForm(BrailleHost host, string picturePath, string pictureName, PictureSetting setting, string altText,
            Func<PictureSetting, string, bool> save) : this(host, null)
        {
            _savePicture = save;
            Text = "จัดรูปแบบภาพนูน: " + pictureName + " — Thai Braille Studio";
            _png = picturePath;
            _file.Text = pictureName;
            _choose.Visible = false;
            _use.Visible = _useLabel.Visible = true;
            _use.SelectedIndex = Math.Max(0, Array.IndexOf(WordPictures.Modes, setting.Mode));
            var o = TactileLogic.MarkerOptions.Parse(setting.Options);
            _mode.SelectedIndex = Math.Max(0, Array.IndexOf(TactileLogic.Modes, o.Mode));
            _autoThreshold.Checked = !o.Threshold.HasValue;
            if (o.Threshold.HasValue) _threshold.Value = o.Threshold.Value;
            _invert.Checked = o.Invert;
            _thicken.Value = o.Thicken;
            _speck.Value = Math.Min(_speck.Maximum, o.Speck);
            if (o.Cells.HasValue) _cells.Value = Math.Max(_cells.Minimum, Math.Min(_cells.Maximum, o.Cells.Value));
            if (o.Lines.HasValue) _lines.Value = Math.Max(_lines.Minimum, Math.Min(_lines.Maximum, o.Lines.Value));
            _center.Checked = o.Center;
            _newPage.Checked = o.NewPage;
            _title.Text = setting.Caption ?? altText ?? "";
            _title.AccessibleDescription = "คำอธิบายภาพ (Alt Text) ของรูปใน Word แสดงเป็นอักษรเบรลล์ด้านบนภาพ";
            _insertBtn.Text = "บันทึกการจัดรูปแบบ (&I)";
            _insertBtn.Visible = true;
            ShowKind();
            _info.Text = picturePath == null
                ? "อ่านรูปนี้เป็นภาพนูนไม่ได้ (ชนิดไฟล์ที่ไม่รองรับ) — เลือก \"เฉพาะคำอธิบายภาพ\" แล้วกด บันทึกการจัดรูปแบบ"
                : "ปรับการตั้งค่า กด ดูผล (Alt+P) เพื่อตรวจ แล้วกด บันทึกการจัดรูปแบบ (Alt+I) รูปจะถูกแปลเป็นภาพนูนตรงตำแหน่งในเอกสาร";
            if (picturePath != null) Shown += (o2, e2) => Run(() => Make());
        }

        /// <summary>The marker words for what is set in the form (size and position only when changed).</summary>
        private string MarkerWords()
        {
            var o = new TactileLogic.MarkerOptions
            {
                Mode = TactileLogic.Modes[_mode.SelectedIndex], Threshold = _autoThreshold.Checked ? (int?)null : (int)_threshold.Value,
                Thicken = (int)_thicken.Value, Invert = _invert.Checked, Speck = (int)_speck.Value,
                Cells = (int)_cells.Value != _defaultCells ? (int?)(int)_cells.Value : null,
                Lines = (int)_lines.Value != _defaultLines ? (int?)(int)_lines.Value : null,
                Center = _center.Checked, NewPage = _newPage.Checked,
            };
            return o.Format();
        }

        private void SavePicture()
        {
            var setting = new PictureSetting { Mode = WordPictures.Modes[Math.Max(0, _use.SelectedIndex)], Options = MarkerWords(), Caption = null };
            if (_savePicture(setting, _title.Text.Trim()))
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }

        private void Run(Action a)
        {
            var old = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            try { a(); }
            catch (Exception ex) { _host.ShowError(ex); }
            finally { Cursor.Current = old; }
        }

        private void ChoosePicture()
        {
            using (var d = new OpenFileDialog { Title = "เลือกภาพสำหรับทำภาพนูน", Filter = "ภาพ|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|ทุกไฟล์|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                Run(() =>
                {
                    _png = ForTranslator(d.FileName);
                    _file.Text = d.FileName;
                    if (_title.Text.Trim().Length == 0) _title.Text = Path.GetFileNameWithoutExtension(d.FileName);
                    Make();
                });
            }
        }

        /// <summary>PNG/BMP stay as they are; other pictures are saved as PNG in the graphics folder (kept for documents).</summary>
        private static string ForTranslator(string path)
        {
            if (TactileLogic.ReadableByTranslator(path)) return path;
            using (var img = Image.FromFile(path))
            {
                var name = Path.GetFileNameWithoutExtension(path) + "-" + Math.Abs((path + File.GetLastWriteTimeUtc(path).Ticks).GetHashCode()).ToString("x") + ".png";
                var target = Path.Combine(TactileLogic.GraphicsFolder(), name);
                img.Save(target, ImageFormat.Png);
                return target;
            }
        }

        private Dictionary<string, object> Options()
        {
            if (_png == null) throw new InvalidOperationException("ยังไม่ได้เลือกภาพ");
            var p = new Dictionary<string, object>
            {
                { "path", _png }, { "mode", TactileLogic.Modes[_mode.SelectedIndex] }, { "invert", _invert.Checked },
                { "thicken", (int)_thicken.Value }, { "minSpeck", (int)_speck.Value },
            };
            if (!_autoThreshold.Checked) p["threshold"] = (int)_threshold.Value;
            return p;
        }

        private GraphicResult Make()
        {
            var p = Options();
            var preview = Path.Combine(Path.GetTempPath(), "tbs-graphic-preview.png");
            p["preview"] = preview;
            if (High)
            {
                var size = PaperMm();
                p["widthMm"] = size.Width; p["heightMm"] = size.Height;
                p["pitchMm"] = (double)_pitch.Value / 10.0;
                if (_title.Text.Trim().Length > 0) p["title"] = _title.Text.Trim();
                p["profile"] = _host.Settings.ToProfile().ToJsonPublic();
                _last = _host.GraphicPage(p);
                _info.Text = "ภาพความละเอียดสูง กระดาษ " + size.Width.ToString("0") + " × " + size.Height.ToString("0") + " มม.: " + _last.Description;
            }
            else
            {
                p["cells"] = (int)_cells.Value; p["lines"] = (int)_lines.Value;
                _last = _host.GraphicCells(p);
                if (_autoThreshold.Checked) _threshold.Value = Math.Max(1, Math.Min(254, _last.Threshold));
                _info.Text = _last.Description + " · ความเข้มที่ใช้ " + _last.Threshold;
            }
            ShowPreview(preview);
            _info.Focus();
            return _last;
        }

        private void ShowPreview(string path)
        {
            try
            {
                if (_preview.Image != null) { _preview.Image.Dispose(); _preview.Image = null; }
                using (var fs = File.OpenRead(path)) _preview.Image = new Bitmap(Image.FromStream(fs));
            }
            catch { }
        }

        private void InsertMarker()
        {
            if (_png == null) throw new InvalidOperationException("ยังไม่ได้เลือกภาพ");
            _insert(TactileLogic.Marker(_png, MarkerWords(), _title.Text));
            DialogResult = DialogResult.OK;
            Close();
        }

        private List<string> CellRows()
        {
            var r = Make();
            var rows = new List<string>();
            var title = _title.Text.Trim();
            if (title.Length > 0) rows.AddRange(_host.BrailleLines(title, (int)_cells.Value));
            rows.AddRange(r.Lines);
            return rows;
        }

        private void SaveBrf()
        {
            var rows = CellRows();
            using (var d = new SaveFileDialog { Filter = "BRF|*.brf", FileName = (_title.Text.Trim().Length > 0 ? _title.Text.Trim() : "ภาพนูน") + ".brf" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                File.WriteAllText(d.FileName, TactileLogic.Brf(rows, Math.Max(1, _host.Settings.EffectiveLines)), System.Text.Encoding.ASCII);
                _info.Text = "บันทึกแล้ว: " + d.FileName;
            }
        }

        private void Emboss()
        {
            if (!High)
            {
                var rows = CellRows();
                _host.EmbossBrf(this, TactileLogic.Brf(rows, Math.Max(1, _host.Settings.EffectiveLines)), _title.Text.Trim().Length > 0 ? _title.Text.Trim() : "ภาพนูน");
                return;
            }
            var res = Make();
            PrintDots(res, _title.Text.Trim().Length > 0 ? _title.Text.Trim() : "ภาพนูน");
        }

        private void PrintTest()
        {
            var size = PaperMm();
            var res = _host.GraphicPage(new Dictionary<string, object>
            {
                { "test", true }, { "widthMm", size.Width }, { "heightMm", size.Height }, { "pitchMm", (double)_pitch.Value / 10.0 },
                { "profile", _host.Settings.ToProfile().ToJsonPublic() },
            });
            _info.Text = res.Description;
            PrintDots(res, "หน้าทดสอบภาพนูน");
        }

        /// <summary>The printer's paper in mm (portrait/landscape as set in the driver).</summary>
        private SizeF PaperMm()
        {
            try
            {
                var ps = new PrinterSettings { PrinterName = _printer.Text };
                if (ps.IsValid)
                {
                    var pg = ps.DefaultPageSettings;
                    float w = pg.PaperSize.Width * 0.254f, h = pg.PaperSize.Height * 0.254f;
                    return pg.Landscape ? new SizeF(h, w) : new SizeF(w, h);
                }
            }
            catch { }
            return new SizeF(210, 297);
        }

        /// <summary>Each raised dot is a small black circle; the embosser's driver turns black into dots.</summary>
        private void PrintDots(GraphicResult res, string title)
        {
            if (string.IsNullOrWhiteSpace(_printer.Text)) throw new InvalidOperationException("เลือกเครื่องพิมพ์ (เช่น Index Everest-D V5) ก่อน");
            var msg = string.Format("พิมพ์ภาพนูน {0} จุด ไปยัง \"{1}\"?\n\nตั้งค่าในไดรเวอร์ของเครื่อง (Printing Preferences) ให้พิมพ์ภาพ (graphics) และกระดาษตรงกับที่ใส่ในเครื่อง", res.Dots.Count, _printer.Text);
            if (MessageBox.Show(this, msg, Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            DriverPrinter.Print(_printer.Text, title + " (ภาพนูน)",
                new List<List<PointF>> { res.Dots.Select(d => new PointF((float)d.X, (float)d.Y)).ToList() });
            _info.Text = "ส่งภาพนูนไปยัง " + _printer.Text + " แล้ว: " + res.Description;
        }

        private static ComboBox Combo(string[] items)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
            c.Items.AddRange(items);
            return c;
        }

        private static void Row(TableLayoutPanel t, string label, Control c)
        {
            if (label.Length > 0)
            {
                t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 8, 0) }, 0, t.RowCount);
                if (string.IsNullOrEmpty(c.AccessibleName)) c.AccessibleName = label.Replace("(&", "(").Replace("&", "");
            }
            t.Controls.Add(c, 1, t.RowCount);
            t.RowCount++;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _preview.Image != null) _preview.Image.Dispose();
            base.Dispose(disposing);
        }
    }
}
