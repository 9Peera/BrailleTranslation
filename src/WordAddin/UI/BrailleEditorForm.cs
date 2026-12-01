using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin.UI
{
    /// <summary>
    /// Braille editor: open, write and correct braille cell by cell with six keys (F D S J K L, like a Perkins
    /// brailler; A and ; for dots 7–8), hear the print of the line under the caret, and save as BRF or Unicode
    /// braille. A page break is a line holding only "␌" (Ctrl+Enter).
    /// </summary>
    public sealed class BrailleEditorForm : Form
    {
        public const string PageBreak = "␌";
        private readonly BrailleHost _host;
        private readonly TextBox _text = new TextBox();
        private readonly TextBox _print = new TextBox();
        private readonly TextBox _where = new TextBox();
        private readonly CheckBox _sixKey = new CheckBox { Text = "พิมพ์ 6 จุด F D S J K L (&6)", AutoSize = true, Checked = true };
        private readonly HashSet<int> _held = new HashSet<int>();
        private int _chord;
        private string _path;
        private bool _dirty;
        private int _lastLine = -1;

        public BrailleEditorForm(BrailleHost host, string path = null, IEnumerable<string> lines = null, string title = null)
        {
            _host = host;
            Font = new Font("Tahoma", 10f);
            Size = new Size(980, 680);
            MinimumSize = new Size(600, 400);
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;

            _text.Multiline = true; _text.WordWrap = false; _text.ScrollBars = ScrollBars.Both; _text.AcceptsReturn = true;
            _text.Font = new Font(InkRtf.BrailleFont, 18f); _text.Dock = DockStyle.Fill; _text.HideSelection = false;
            _text.AccessibleName = "อักษรเบรลล์";
            _text.AccessibleDescription = "F D S J K L = จุด 1–6 กดพร้อมกันแล้วปล่อย · Space ช่องว่าง · Ctrl+Enter ขึ้นหน้าใหม่ · F6 ฟังตัวพิมพ์ของบรรทัด · Ctrl+S บันทึก";
            _text.KeyDown += TextKeyDown;
            _text.KeyUp += TextKeyUp;
            _text.KeyPress += (s, e) => { if (_sixKey.Checked && !char.IsControl(e.KeyChar)) e.Handled = true; };
            _text.TextChanged += (s, e) => { _dirty = true; UpdateWhere(); };
            _text.MouseUp += (s, e) => UpdateWhere();

            _print.ReadOnly = true; _print.Dock = DockStyle.Bottom; _print.AccessibleName = "ตัวพิมพ์ของบรรทัดนี้"; _print.Font = new Font("Tahoma", 12f);
            _where.ReadOnly = true; _where.Dock = DockStyle.Bottom; _where.AccessibleName = "ตำแหน่ง";

            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, WrapContents = false, AutoScroll = true, Padding = new Padding(4) };
            bar.Controls.Add(Btn("เปิด... (Ctrl+O)", OpenFile));
            bar.Controls.Add(Btn("บันทึก (Ctrl+S)", () => SaveFile(false)));
            bar.Controls.Add(Btn("บันทึกเป็น...", () => SaveFile(true)));
            bar.Controls.Add(Btn("แปลทั้งหมดเป็นตัวพิมพ์ (Ctrl+T)", ToPrint));
            bar.Controls.Add(Btn("พิมพ์อักษรเบรลล์... (Ctrl+P)", Emboss));
            bar.Controls.Add(_sixKey);

            Controls.Add(_text);
            Controls.Add(_print);
            Controls.Add(_where);
            Controls.Add(bar);

            if (path != null) LoadFile(path);
            else if (lines != null) { _text.Lines = lines.ToArray(); _dirty = false; }
            _title = title ?? (path == null ? "เอกสารใหม่" : Path.GetFileName(path));
            UpdateTitle();
            Shown += (s, e) => { _text.Focus(); UpdateWhere(); };
            FormClosing += (s, e) => { if (!ConfirmDiscard()) e.Cancel = true; };
        }

        private string _title;

        private Button Btn(string text, Action a)
        {
            var b = new Button { Text = text, AutoSize = true };
            b.Click += (s, e) => Safe(a);
            return b;
        }

        private void Safe(Action a)
        {
            try { a(); }
            catch (Exception ex) { _host.ShowError(ex); }
        }

        private void UpdateTitle() { Text = (_dirty ? "* " : "") + _title + " — แก้ไขอักษรเบรลล์"; }

        // ------------------------------------------------------------------ six-key entry

        private void TextKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.S) { e.SuppressKeyPress = true; Safe(() => SaveFile(false)); return; }
            if (e.Control && e.KeyCode == Keys.O) { e.SuppressKeyPress = true; Safe(OpenFile); return; }
            if (e.Control && e.KeyCode == Keys.T) { e.SuppressKeyPress = true; Safe(ToPrint); return; }
            if (e.Control && e.KeyCode == Keys.P) { e.SuppressKeyPress = true; Safe(Emboss); return; }
            if (e.KeyCode == Keys.F6) { e.SuppressKeyPress = true; SpeakLine(); return; }
            if (e.Control && e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Insert("\r\n" + PageBreak + "\r\n"); return; }
            if (!_sixKey.Checked || e.Control || e.Alt) return;
            int dot = WordText.ChordDot((int)e.KeyCode);
            if (dot > 0)
            {
                e.SuppressKeyPress = true;
                _held.Add(dot);
                _chord |= 1 << (dot - 1);
                return;
            }
            if (e.KeyCode == Keys.Space) { e.SuppressKeyPress = true; Insert("⠀"); }
        }

        private void TextKeyUp(object sender, KeyEventArgs e)
        {
            int dot = WordText.ChordDot((int)e.KeyCode);
            if (_sixKey.Checked && dot > 0)
            {
                e.SuppressKeyPress = true;
                _held.Remove(dot);
                // the cell is written when the last key of the chord is released
                if (_held.Count == 0 && _chord != 0) { Insert(((char)(0x2800 + _chord)).ToString()); _chord = 0; }
                return;
            }
            UpdateWhere();
        }

        private void Insert(string s)
        {
            _text.SelectedText = s;
            _text.ScrollToCaret();
            UpdateWhere();
        }

        private int CaretLine => _text.GetLineFromCharIndex(_text.SelectionStart);

        private void UpdateWhere()
        {
            int line = CaretLine;
            int col = _text.SelectionStart - _text.GetFirstCharIndexFromLine(line);
            var lines = _text.Lines;
            string cur = line < lines.Length ? lines[line] : "";
            int page = 1 + lines.Take(line).Count(l => l == PageBreak);
            int lineInPage = 0;
            for (int i = Math.Min(line, lines.Length) - 1; i >= 0 && lines[i] != PageBreak; i--) lineInPage++;
            lineInPage++;
            string dots = col < cur.Length ? Dots(cur[col]) : "สุดบรรทัด";
            // as you see: a line holds the text area; with the margins inside the pages: the whole paper
            int width = _host.Settings.MarginsAtPrint ? _host.Settings.TextCells : _host.Settings.EffectiveCells;
            var warn = width > 0 && cur.Length > width ? string.Format(" — ยาวเกิน {0} ช่อง", width) : "";
            _where.Text = string.Format("หน้า {0} บรรทัด {1} ช่อง {2} จาก {3} · {4}{5}", page, Math.Max(1, lineInPage), col + 1, cur.Length, dots, warn);
            if (line != _lastLine) { _lastLine = line; UpdatePrint(cur); }
            UpdateTitle();
        }

        private static string Dots(char c)
        {
            if (c < '⠀' || c > '⣿') return c == '␌' ? "ขึ้นหน้าใหม่" : "ไม่ใช่อักษรเบรลล์";
            int b = c - 0x2800;
            if (b == 0) return "ช่องว่าง";
            var d = Enumerable.Range(1, 8).Where(i => (b & (1 << (i - 1))) != 0);
            return "จุด " + string.Join("-", d);
        }

        private void UpdatePrint(string cells)
        {
            try
            {
                _print.Text = cells.Trim('⠀').Length == 0 || cells == PageBreak ? "" : _host.BackTranslateCells(cells);
            }
            catch (Exception ex) { _print.Text = "(แปลกลับไม่ได้: " + ex.Message + ")"; }
        }

        private void SpeakLine()
        {
            _lastLine = -1;
            UpdateWhere();
            // focus the print box for a moment so the screen reader reads it; Escape or Tab comes back
            _print.Focus();
            _print.SelectAll();
        }

        // ------------------------------------------------------------------ files

        private void LoadFile(string path)
        {
            var ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            var lines = new List<string>();
            if (ext == ".pef")
            {
                var doc = System.Xml.Linq.XDocument.Load(path);
                bool first = true;
                foreach (var page in doc.Descendants().Where(e => e.Name.LocalName == "page"))
                {
                    if (!first) lines.Add(PageBreak);
                    first = false;
                    lines.AddRange(page.Elements().Where(e => e.Name.LocalName == "row").Select(r => r.Value));
                }
            }
            else
            {
                var raw = File.ReadAllText(path, ext == ".brf" ? Encoding.ASCII : Encoding.UTF8).Replace("\r\n", "\n").Replace('\r', '\n');
                bool brf = ext == ".brf" || !raw.Any(ch => ch >= '⠀' && ch <= '⣿');
                var pages = raw.Split('\f');
                for (int p = 0; p < pages.Length; p++)
                {
                    if (p > 0) lines.Add(PageBreak);
                    var pl = pages[p].Split('\n').ToList();
                    if (p == pages.Length - 1) while (pl.Count > 0 && pl[pl.Count - 1].Length == 0) pl.RemoveAt(pl.Count - 1);
                    lines.AddRange(pl.Select(l => brf ? FromBrf(l) : l));
                }
            }
            _text.Lines = lines.ToArray();
            _path = path; _title = Path.GetFileName(path);
            _dirty = false;
            UpdateTitle();
        }

        public static string FromBrf(string line)
        {
            var sb = new StringBuilder(line.Length);
            foreach (var ch in line)
            {
                int i = TactileLogic.BrfTable.IndexOf(char.ToUpperInvariant(ch));
                sb.Append(i >= 0 ? (char)(0x2800 + i) : '⠀');
            }
            return sb.ToString();
        }

        /// <summary>The text as BRF: pages split at "␌" lines, dots 7–8 dropped.</summary>
        public static string ToBrf(IEnumerable<string> lines)
        {
            var sb = new StringBuilder();
            foreach (var l in lines)
            {
                if (l == PageBreak) { sb.Append('\f'); continue; }
                foreach (var c in l.TrimEnd('⠀')) sb.Append(c >= '⠀' && c <= '⣿' ? TactileLogic.BrfTable[(c - 0x2800) & 0x3F] : ' ');
                sb.Append("\r\n");
            }
            return sb.ToString();
        }

        private void OpenFile()
        {
            if (!ConfirmDiscard()) return;
            using (var d = new OpenFileDialog { Filter = "อักษรเบรลล์ (*.brf;*.pef;*.txt)|*.brf;*.pef;*.txt|ทุกไฟล์|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) LoadFile(d.FileName);
        }

        private bool SaveFile(bool ask)
        {
            var path = _path;
            if (ask || path == null || path.EndsWith(".pef", StringComparison.OrdinalIgnoreCase))
            {
                using (var d = new SaveFileDialog { Filter = "Braille Ready File (*.brf)|*.brf|ข้อความอักษรเบรลล์ Unicode (*.txt)|*.txt",
                    FileName = Path.GetFileNameWithoutExtension(_title) })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return false;
                    path = d.FileName;
                }
            }
            if (path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                File.WriteAllText(path, string.Join("\r\n", _text.Lines.Select(l => l == PageBreak ? "\f" : l)), new UTF8Encoding(true));
            else
            {
                File.WriteAllText(path, ToBrf(_text.Lines), Encoding.ASCII);
                // the print kept beside it no longer matches the edited lines everywhere; reading back still uses it
                // for the lines that did not change
            }
            _path = path; _title = Path.GetFileName(path); _dirty = false;
            UpdateTitle();
            return true;
        }

        private bool ConfirmDiscard()
        {
            if (!_dirty || _text.TextLength == 0) return true;
            var r = MessageBox.Show(this, "บันทึกการแก้ไขก่อนไหม?", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return SaveFile(false);
            return true;
        }

        private void ToPrint()
        {
            var tmp = Path.Combine(Path.GetTempPath(), "tbs-editor-" + Guid.NewGuid().ToString("N") + ".brf");
            File.WriteAllText(tmp, ToBrf(_text.Lines), Encoding.ASCII);
            try
            {
                var res = _host.BackTranslateDetailed(tmp);
                var text = _host.CheckBackReading(this, res);
                var outPath = Path.Combine(Path.GetTempPath(), Path.GetFileNameWithoutExtension(_title) + " (ตัวพิมพ์).txt");
                File.WriteAllText(outPath, text, new UTF8Encoding(true));
                System.Diagnostics.Process.Start("notepad.exe", "\"" + outPath + "\"");
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        private void Emboss()
        {
            var brf = ToBrf(_text.Lines);
            _host.EmbossBrf(this, brf, _title, _host.Settings.MarginsAtPrint);
        }
    }
}
