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
        private string _png;            // the picture as PNG for the translator
        private GraphicResult _last;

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
            _cells.Value = Math.Max(4, Math.Min(200, s.EffectiveCells > 0 ? s.EffectiveCells - s.MarginLeft - s.MarginRight : 30));
            _lines.Value = Math.Max(3, Math.Min(200, s.EffectiveLines > 0 ? s.EffectiveLines - s.MarginTop - s.MarginBottom - 1 : 24));
            try { foreach (string p in PrinterSettings.InstalledPrinters) _printer.Items.Add(p); } catch { }
            _printer.Text = (s.Embosser ?? "").Length > 0 ? s.Embosser : _printer.Items.Cast<string>().FirstOrDefault(p => p.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0) ?? "";
            _threshold.Enabled = false;
            _autoThreshold.CheckedChanged += (o, e) => _threshold.Enabled = !_autoThreshold.Checked;
            _kind.SelectedIndexChanged += (o, e) => ShowKind();
            _info.AccessibleName = "ผลภาพนูน";
            _preview.AccessibleName = "ภาพตัวอย่างจุดนูน";
            _pitch.DecimalPlaces = 0;

            var choose = new Button { Text = "เลือกภาพ... (&O)", AutoSize = true };
            choose.Click += (o, e) => ChoosePicture();
            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true };
            var filePanel = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            filePanel.Controls.Add(_file); filePanel.Controls.Add(choose);
            Row(t, "ไฟล์ภาพ", filePanel);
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
            Row(t, "ระยะห่างจุดภาพ (0.1 มม., Index = 20) (&D)", _pitch);
            Row(t, "เครื่องพิมพ์สำหรับภาพความละเอียดสูง (&Y)", _printer);
            Row(t, "", _info);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Bottom };
            var close = new Button { Text = "ปิด", AutoSize = true, DialogResult = DialogResult.Cancel };
            foreach (var b in new[] { _previewBtn, _insertBtn, _saveBtn, _embossBtn, _testBtn, close }) buttons.Controls.Add(b);
            _insertBtn.Visible = insert != null;
            _previewBtn.Click += (o, e) => Run(() => Make());
            _insertBtn.Click += (o, e) => Run(InsertMarker);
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
            _cells.Enabled = _lines.Enabled = !High;
            _pitch.Enabled = _printer.Enabled = _testBtn.Enabled = High;
            _saveBtn.Enabled = !High;
            _insertBtn.Enabled = !High;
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
            var opts = TactileLogic.Options(TactileLogic.Modes[_mode.SelectedIndex], _autoThreshold.Checked ? (int?)null : (int)_threshold.Value, (int)_thicken.Value, _invert.Checked);
            _insert(TactileLogic.Marker(_png, opts, _title.Text));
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
            using (var pd = new PrintDocument())
            {
                pd.PrinterSettings.PrinterName = _printer.Text;
                pd.DocumentName = title + " (ภาพนูน)";
                pd.OriginAtMargins = false;
                pd.PrintPage += (o, e) =>
                {
                    var g = e.Graphics;
                    g.PageUnit = GraphicsUnit.Millimeter;
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    float hx = e.PageSettings.HardMarginX * 0.254f, hy = e.PageSettings.HardMarginY * 0.254f;
                    const float r = 0.75f;      // 1.5 mm black circle per dot
                    foreach (var d in res.Dots)
                        g.FillEllipse(Brushes.Black, (float)d.X - hx - r, (float)d.Y - hy - r, 2 * r, 2 * r);
                    e.HasMorePages = false;
                };
                pd.Print();
            }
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
