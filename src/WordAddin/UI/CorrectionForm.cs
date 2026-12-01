using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin.UI
{
    /// <summary>
    /// Correct a mistranslated word: type the right braille as dot numbers ("1245 136") or with six keys
    /// (F D S J K L, A = 7, ; = 8, Space = blank cell, Backspace = remove a cell), or type the correct print word.
    /// </summary>
    public sealed class CorrectionForm : Form
    {
        private readonly TextBox _word = new TextBox();
        private readonly RadioButton _braille = new RadioButton { Text = "อักษรเบรลล์ที่ถูกต้อง (&B)", Checked = true, AutoSize = true };
        private readonly RadioButton _text = new RadioButton { Text = "คำที่ถูกต้อง (ใช้ | แบ่งคำ เช่น ถูก|วาง) (&T)", AutoSize = true };
        private readonly CheckBox _sixKey = new CheckBox { Text = "พิมพ์แบบ 6 จุด F D S J K L (&K)", Checked = true, AutoSize = true };
        private readonly TextBox _value = new TextBox();
        private readonly Label _cells = new Label { AutoSize = true, Font = new Font(InkRtf.BrailleFont, 20f) };
        private readonly ComboBox _scope = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly HashSet<int> _down = new HashSet<int>();
        private int _chord;

        private static readonly string[] Scopes = { "Once", "Document", "User", "Organization" };
        private static readonly string[] ScopeNames = { "ครั้งนี้เท่านั้น", "เอกสารนี้ (เก็บไว้ในไฟล์ Word)", "ผู้ใช้ (ทุกเอกสาร)", "องค์กร (ทุกคนที่ใช้ฐานคำแก้เดียวกัน)" };

        public string Word { get { return _word.Text.Trim(); } }
        public bool IsBraille { get { return _braille.Checked; } }
        public string Value { get { return _value.Text; } }
        public string Scope { get { return Scopes[Math.Max(0, _scope.SelectedIndex)]; } }

        public CorrectionForm(string word, string table)
        {
            Text = "แก้คำแปลอักษรเบรลล์ (" + table + ")";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);

            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 380));
            _word.Text = word ?? ""; _word.Width = 370;
            _value.Width = 370; _value.AccessibleName = "อักษรเบรลล์หรือคำที่ถูกต้อง";
            _scope.Items.AddRange(ScopeNames); _scope.SelectedIndex = 2; _scope.Width = 370;

            Row(t, "คำในต้นฉบับ (&W)", _word);
            var kinds = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            kinds.Controls.Add(_braille); kinds.Controls.Add(_text); kinds.Controls.Add(_sixKey);
            Row(t, "แก้ด้วย", kinds);
            Row(t, "จุดหรือคำ (&V)", _value);
            Row(t, "อักษรเบรลล์", _cells);
            Row(t, "ใช้กับ (&S)", _scope);

            var ok = new Button { Text = "บันทึก", DialogResult = DialogResult.None, AutoSize = true };
            var cancel = new Button { Text = "ยกเลิก", DialogResult = DialogResult.Cancel, AutoSize = true };
            ok.Click += (s, e) => Accept();
            var bp = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
            bp.Controls.Add(cancel); bp.Controls.Add(ok);
            t.Controls.Add(bp, 1, t.RowCount); t.RowCount++;
            Controls.Add(t);
            AcceptButton = ok; CancelButton = cancel;

            _braille.CheckedChanged += (s, e) => { _sixKey.Enabled = _braille.Checked; _value.Clear(); Preview(); };
            _value.KeyDown += ValueKeyDown;
            _value.KeyUp += ValueKeyUp;
            _value.TextChanged += (s, e) => Preview();
            Shown += (s, e) => { if (_word.Text.Length > 0) _value.Focus(); };
        }

        private static void Row(TableLayoutPanel t, string label, Control c)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 8, 0) }, 0, t.RowCount);
            t.Controls.Add(c, 1, t.RowCount);
            t.RowCount++;
        }

        private bool SixKeyMode { get { return _braille.Checked && _sixKey.Checked; } }

        private void ValueKeyDown(object sender, KeyEventArgs e)
        {
            if (!SixKeyMode || e.Control || e.Alt) return;
            int dot = WordText.ChordDot((int)e.KeyCode);
            if (dot > 0) { _down.Add(dot); _chord |= 1 << (dot - 1); e.SuppressKeyPress = true; e.Handled = true; return; }
            if (e.KeyCode == Keys.Space) { AppendCell("0"); e.SuppressKeyPress = true; return; }
            if (e.KeyCode == Keys.Back)
            {
                var v = _value.Text; int i = v.LastIndexOf('-');
                _value.Text = i < 0 ? "" : v.Substring(0, i);
                _value.SelectionStart = _value.Text.Length;
                e.SuppressKeyPress = true; return;
            }
            if (e.KeyCode != Keys.Tab && e.KeyCode != Keys.Enter && e.KeyCode != Keys.Escape && !IsNavigation(e.KeyCode)) e.SuppressKeyPress = true;
        }

        private static bool IsNavigation(Keys k)
        {
            return k == Keys.Left || k == Keys.Right || k == Keys.Home || k == Keys.End || k == Keys.Up || k == Keys.Down
                || k == Keys.ShiftKey || k == Keys.ControlKey || k == Keys.Menu;
        }

        private void ValueKeyUp(object sender, KeyEventArgs e)
        {
            if (!SixKeyMode) return;
            int dot = WordText.ChordDot((int)e.KeyCode);
            if (dot == 0) return;
            _down.Remove(dot);
            e.Handled = true;
            if (_down.Count == 0 && _chord != 0)
            {
                var digits = "";
                for (int i = 0; i < 8; i++) if ((_chord & (1 << i)) != 0) digits += (i + 1).ToString();
                _chord = 0;
                AppendCell(digits);
            }
        }

        private void AppendCell(string digits)
        {
            _value.Text = _value.Text.Length == 0 ? digits : _value.Text + "-" + digits;
            _value.SelectionStart = _value.Text.Length;
        }

        private void Preview()
        {
            if (!_braille.Checked) { _cells.Text = ""; return; }
            try { _cells.Text = _value.Text.Trim().Length == 0 ? "" : WordText.DotsToCells(_value.Text); }
            catch { _cells.Text = "?"; }
            _cells.AccessibleName = _value.Text;
        }

        private void Accept()
        {
            try
            {
                WordText.ValidateWord(_word.Text);
                if (_braille.Checked) WordText.NormalizeDots(_value.Text);
                else if (_value.Text.Trim().Length == 0 || _value.Text.Trim().Contains(" ")) throw new ArgumentException("พิมพ์คำที่ถูกต้องเป็นคำเดียว (ใช้ | แบ่งคำ)");
                DialogResult = DialogResult.OK;
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _value.Focus();
            }
        }
    }
}
