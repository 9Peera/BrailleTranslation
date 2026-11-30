using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ThaiBraille.Client;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin.UI
{
    public enum PreviewAction { None, GoToSource, InkPrint }

    /// <summary>
    /// Braille preview: Enter goes to the source in Word, F2 corrects the word under the caret, F8 / Shift+F8 move
    /// between words to check, Ctrl+D shows the dots of the current cell.
    /// </summary>
    public sealed class PreviewForm : Form
    {
        private readonly BrailleHost _host;
        private readonly SourceSnapshot _snap;
        private readonly TextBox _braille = new TextBox();
        private readonly ListBox _review = new ListBox();
        private readonly Label _summary = new Label();
        private readonly TextBox _where = new TextBox();
        private readonly List<int[]> _rows = new List<int[]>();   // row -> {page index, line index} or null for headings

        public TranslateResult Result { get; private set; }
        public PreviewAction ChosenAction { get; private set; }
        public int GoToStart { get; private set; }
        public int GoToLength { get; private set; }

        public PreviewForm(BrailleHost host, SourceSnapshot snap, TranslateResult result)
        {
            _host = host; _snap = snap; Result = result; GoToStart = -1;
            Text = "ตัวอย่างอักษรเบรลล์ — " + snap.Title;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1000, 680);
            MinimumSize = new Size(640, 420);
            KeyPreview = true;
            Font = new Font("Tahoma", 10f);

            _summary.Dock = DockStyle.Top; _summary.Height = 28; _summary.TextAlign = ContentAlignment.MiddleLeft; _summary.Padding = new Padding(6, 0, 0, 0);

            _braille.Multiline = true; _braille.ReadOnly = true; _braille.WordWrap = false; _braille.ScrollBars = ScrollBars.Both;
            _braille.Font = new Font(InkRtf.BrailleFont, 18f); _braille.BackColor = Color.White; _braille.Dock = DockStyle.Fill;
            _braille.AccessibleName = "อักษรเบรลล์"; _braille.HideSelection = false; _braille.TabIndex = 0;
            _braille.AccessibleDescription = "Enter ไปต้นฉบับ · F2 แก้คำ · F4 รูปแบบย่อหน้า · F8 จุดที่ควรตรวจถัดไป · F9 มุมมองคู่ · Ctrl+D ตำแหน่ง";
            _braille.KeyDown += BrailleKeyDown;
            _braille.KeyUp += (s, e) => UpdateWhere();
            _braille.MouseUp += (s, e) => UpdateWhere();

            var reviewLabel = new Label { Text = "คำที่ควรตรวจ (&R)", Dock = DockStyle.Top, Height = 24 };
            _review.Dock = DockStyle.Fill; _review.AccessibleName = "คำที่ควรตรวจ"; _review.IntegralHeight = false;
            _review.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ShowReviewItem(); } };
            _review.DoubleClick += (s, e) => ShowReviewItem();
            var right = new Panel { Dock = DockStyle.Right, Width = 300, Padding = new Padding(6, 0, 0, 0) };
            right.Controls.Add(_review); right.Controls.Add(reviewLabel);

            _where.ReadOnly = true; _where.Dock = DockStyle.Bottom; _where.AccessibleName = "ตำแหน่ง"; _where.TabStop = true;

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(4), WrapContents = false, AutoScroll = true };
            buttons.Controls.Add(MakeButton("ไปยังต้นฉบับ (Enter)", GoToSource));
            buttons.Controls.Add(MakeButton("แก้คำ (F2)", CorrectAtCaret));
            buttons.Controls.Add(MakeButton("พิมพ์อักษรเบรลล์...", () => Safe(() => _host.Emboss(this, Result, _snap.Title))));
            buttons.Controls.Add(MakeButton("พิมพ์เครื่องพิมพ์ปกติ", () => { ChosenAction = PreviewAction.InkPrint; Close(); }));
            buttons.Controls.Add(MakeButton("มุมมองคู่ (F9)", ToggleDual));
            buttons.Controls.Add(MakeButton("แก้ไขอักษรเบรลล์...", () => Safe(() => _host.ShowEditor(this, null,
                Result.Pages.SelectMany((p, i) => (i > 0 ? new[] { BrailleEditorForm.PageBreak } : new string[0]).Concat(p.Lines.Select(l => l.Cells))),
                _snap.Title + ".brf"))));
            buttons.Controls.Add(MakeButton("บันทึก BRF...", () => Safe(() => _host.Save(this, Result, "brf", _snap))));
            buttons.Controls.Add(MakeButton("บันทึก PEF...", () => Safe(() => _host.Save(this, Result, "pef", _snap))));
            buttons.Controls.Add(MakeButton("บันทึกข้อความเบรลล์...", () => Safe(() => _host.Save(this, Result, "txt", _snap))));
            buttons.Controls.Add(MakeButton("ตั้งค่า...", () => Safe(() => { _host.ShowSettings(this); Retranslate(); })));
            buttons.Controls.Add(MakeButton("แจ้งปัญหา...", () => Safe(ReportFromPreview)));
            var close = MakeButton("ปิด", Close);
            buttons.Controls.Add(close);
            CancelButton = close;

            Controls.Add(_braille);
            Controls.Add(right);
            Controls.Add(_where);
            Controls.Add(buttons);
            Controls.Add(_summary);
            Fill(0);
            Shown += (s, e) => { _braille.Focus(); _braille.Select(0, 0); UpdateWhere(); };
        }

        /// <summary>Report from the preview: the source around the caret and the braille page the caret is on.</summary>
        private void ReportFromPreview()
        {
            int line = _braille.GetLineFromCharIndex(_braille.SelectionStart);
            int page = 0, row = 0;
            for (int p = 0; p < Result.Pages.Count; p++)
            {
                int n = Result.Pages[p].Lines.Count + (p > 0 ? 1 : 0);
                if (row + n > line) { page = p; break; }
                row += n; page = p;
            }
            var braille = string.Join("\n", Result.Pages[page].Lines.Select(l => (l.Cells ?? "").TrimEnd('\u2800')));
            var src = _snap.Text ?? "";
            var firstSpan = Result.Pages[page].Lines.SelectMany(l => l.Spans).FirstOrDefault();
            int at = firstSpan != null ? firstSpan.Start : 0;
            int from = Math.Max(0, Math.Min(at, src.Length) - 200);
            var text = src.Substring(from, Math.Min(1500, src.Length - from));
            _host.ReportProblem(this, "", text, "หน้า " + Result.Pages[page].Number + "\n" + braille);
        }

        private Button MakeButton(string text, System.Action click)
        {
            var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(4, 0, 4, 0) };
            b.Click += (s, e) => click();
            return b;
        }

        private bool _dual;

        /// <summary>F9: each braille line followed by its print (for a sighted teacher checking, or a reader learning braille).</summary>
        private void ToggleDual()
        {
            int row = CurrentRow;
            int[] at = row >= 0 && row < _rows.Count ? _rows[row] : null;
            _dual = !_dual;
            Fill(0);
            if (at != null)
            {
                int r = _rows.FindIndex(x => x != null && x[0] == at[0] && x[1] == at[1]);
                if (r >= 0) { _braille.SelectionStart = _braille.GetFirstCharIndexFromLine(r); _braille.ScrollToCaret(); }
            }
            _where.Text = _dual ? "มุมมองคู่: ใต้บรรทัดอักษรเบรลล์มีตัวพิมพ์ (F9 ปิด)" : "แสดงอักษรเบรลล์อย่างเดียว (F9 มุมมองคู่)";
        }

        private void Safe(System.Action a)
        {
            try { a(); }
            catch (Exception ex) { _host.ShowError(ex); }
        }

        private void Fill(int keepRow)
        {
            _rows.Clear();
            var lines = new List<string>();
            for (int p = 0; p < Result.Pages.Count; p++)
            {
                // Pages are separated by an empty line only: a printed "── หน้า n ──" header has no braille form and
                // shows as junk cells on a braille display. The position box below says which page the caret is on.
                if (p > 0) { lines.Add(""); _rows.Add(null); }
                for (int l = 0; l < Result.Pages[p].Lines.Count; l++)
                {
                    var line = Result.Pages[p].Lines[l];
                    lines.Add(line.Cells); _rows.Add(new[] { p, l });
                    // dual view: the print of the line under it (the same row for Enter, F2 and the position)
                    if (_dual)
                    {
                        var print = WordText.LineSource(_snap.Text, line.Spans.Select(s => (s.Start, s.Length)));
                        if (print.Length > 0) { lines.Add(print); _rows.Add(new[] { p, l, 1 }); }
                    }
                }
            }
            _braille.Lines = lines.ToArray();
            _review.Items.Clear();
            foreach (var r in Result.Review) _review.Items.Add(new ReviewEntry(r));
            var parts = new List<string> { string.Format("{0} หน้า {1} บรรทัด", Result.PageCount, Result.LineCount) };
            int checks = Result.Checks.Count, words = Result.Review.Count - checks;
            if (words > 0) parts.Add("ต้องตรวจ " + words + " คำ");
            if (checks > 0) parts.Add("ตรวจก่อนพิมพ์ " + checks + " เรื่อง (F8)");
            if (Result.Volumes.Count > 1) parts.Add(Result.Volumes.Count + " เล่ม");
            if (Result.HardSplits > 0) parts.Add("ตัดกลางคำ " + Result.HardSplits + " ครั้ง");
            if (Result.AppliedRuleIds.Count > 0) parts.Add("ใช้คำแก้ " + Result.AppliedRuleIds.Count + " ครั้ง");
            var fmt = FormatSummary(Result);
            if (fmt.Length > 0) parts.Add(fmt);
            _summary.Text = string.Join(" · ", parts);
            if (keepRow > 0 && keepRow < _braille.Lines.Length)
            {
                _braille.SelectionStart = _braille.GetFirstCharIndexFromLine(keepRow);
                _braille.ScrollToCaret();
            }
        }

        private sealed class ReviewEntry
        {
            public readonly ReviewItem Item;
            public ReviewEntry(ReviewItem i) { Item = i; }
            public override string ToString() { return WordText.ReviewLabel(Item.Text, Item.Flags); }
        }

        // ---- caret ↔ source

        private int CurrentRow { get { return _braille.GetLineFromCharIndex(_braille.SelectionStart); } }

        private bool Caret(out BrailleLine line, out int page, out int cell)
        {
            line = null; page = 0; cell = 0;
            int row = CurrentRow;
            if (row < 0 || row >= _rows.Count || _rows[row] == null) return false;
            page = _rows[row][0];
            line = Result.Pages[page].Lines[_rows[row][1]];
            cell = _braille.SelectionStart - _braille.GetFirstCharIndexFromLine(row);
            return true;
        }

        private static CellSpan SpanAt(BrailleLine line, int cell)
        {
            CellSpan best = null;
            foreach (var s in line.Spans)
            {
                if (cell >= s.Cell && cell < s.Cell + Math.Max(1, s.Cells)) return s;
                if (s.Cell <= cell) best = s;
            }
            return best ?? line.Spans.FirstOrDefault();
        }

        private void UpdateWhere()
        {
            BrailleLine line; int page, cell;
            if (!Caret(out line, out page, out cell)) { _where.Text = ""; return; }
            var text = string.Format("หน้า {0} บรรทัด {1} ช่อง {2}", Result.Pages[page].Number, _rows[CurrentRow][1] + 1, cell + 1);
            if (cell < line.Cells.Length) text += ": จุด " + WordText.CellDots(line.Cells[cell]);
            var span = SpanAt(line, cell);
            if (span != null && span.Start >= 0 && span.Start + span.Length <= _snap.Text.Length)
                text += " — " + _snap.Text.Substring(span.Start, span.Length).Trim();
            _where.Text = text;
        }

        private void BrailleKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; GoToSource(); }
            else if (e.KeyCode == Keys.F2) { e.SuppressKeyPress = true; CorrectAtCaret(); }
            else if (e.KeyCode == Keys.F8) { e.SuppressKeyPress = true; NextReview(e.Shift ? -1 : 1); }
            else if (e.KeyCode == Keys.F4) { e.SuppressKeyPress = true; LayoutAtCaret(); }
            else if (e.KeyCode == Keys.F9) { e.SuppressKeyPress = true; ToggleDual(); }
            else if (e.Control && e.KeyCode == Keys.D) { e.SuppressKeyPress = true; UpdateWhere(); _where.Focus(); }
        }

        private void GoToSource()
        {
            BrailleLine line; int page, cell;
            if (!Caret(out line, out page, out cell)) return;
            var span = SpanAt(line, cell);
            if (span == null) return;
            GoToStart = span.Start; GoToLength = span.Length;
            ChosenAction = PreviewAction.GoToSource;
            Close();
        }

        private void CorrectAtCaret()
        {
            BrailleLine line; int page, cell;
            string word = "";
            if (Caret(out line, out page, out cell))
            {
                var span = SpanAt(line, cell);
                if (span != null && span.Start >= 0 && span.Start + span.Length <= _snap.Text.Length)
                    word = _snap.Text.Substring(span.Start, span.Length).Trim();
            }
            Safe(() =>
            {
                if (_host.Correct(this, _snap, word)) Retranslate();
            });
        }

        /// <summary>"จัดรูปแบบ: ยุบช่องว่าง 14 · รวมบรรทัด 6 · หัวเรื่อง 3 · รายการ 5 · ชิดซ้าย 2 · แก้เอง 1"</summary>
        public static string FormatSummary(TranslateResult r)
        {
            var names = new[] { "spacesCollapsed", "ยุบช่องว่าง", "linesJoined", "รวมบรรทัด", "headings", "หัวเรื่อง", "listItems", "รายการ", "blocks", "ชิดซ้าย", "overrides", "แก้เอง" };
            var parts = new List<string>();
            for (int i = 0; i < names.Length; i += 2)
            {
                int n;
                if (r.FormatStats.TryGetValue(names[i], out n) && n > 0) parts.Add(names[i + 1] + " " + n);
            }
            return parts.Count == 0 ? "" : "จัดรูปแบบ: " + string.Join(" · ", parts);
        }

        /// <summary>F4: correct the layout of the paragraph at the caret (or start/join a paragraph at this source line).</summary>
        private void LayoutAtCaret()
        {
            BrailleLine line; int page, cell;
            if (!Caret(out line, out page, out cell) || line.Paragraph < 0) { _where.Text = "วางเคอร์เซอร์บนบรรทัดข้อความก่อน"; return; }
            var span = SpanAt(line, cell);
            int here = span != null ? span.Start : -1;
            // The paragraph's first source line (a joined paragraph may span several).
            var first = Result.Pages.SelectMany(p => p.Lines).First(l => l.Paragraph == line.Paragraph && l.Spans.Count > 0);
            int start = first.Spans.Where(s => s.Length > 0).Select(s => s.Start).DefaultIfEmpty(here).Min();
            string paraKey = SourceLineKey(start), lineKey = SourceLineKey(here);
            if (paraKey.Length == 0) { _where.Text = "หาข้อความต้นฉบับของบรรทัดนี้ไม่พบ"; return; }
            var current = _host.LayoutCorrections(_snap).Where(kv => kv.Key == paraKey || kv.Key == lineKey).Select(kv => kv.Value).FirstOrDefault();
            using (var f = new LayoutForm(paraKey, current))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Kind == null) return;
                var kind = f.Kind;
                Safe(() =>
                {
                    if (kind == "break" || kind == "join") _host.SetLayout(_snap, lineKey, kind);
                    else { _host.SetLayout(_snap, lineKey, "auto"); _host.SetLayout(_snap, paraKey, kind); }
                    Retranslate();
                });
            }
        }

        /// <summary>The key of the source line containing <paramref name="at"/>: its first words, spaces collapsed.</summary>
        private string SourceLineKey(int at)
        {
            var src = _snap.Text ?? "";
            if (at < 0 || at >= src.Length) return "";
            int a = src.LastIndexOf('\n', Math.Max(0, at - 1));
            a = a < 0 ? 0 : a + 1;
            if (at > 0 && src[at - 1] == '\n') a = at;
            int b = src.IndexOf('\n', a); if (b < 0) b = src.Length;
            var t = System.Text.RegularExpressions.Regex.Replace(src.Substring(a, b - a), @"\s+", " ").Trim();
            return t.Length > 30 ? t.Substring(0, 30) : t;
        }

        private void Retranslate()
        {
            int row = CurrentRow;
            Result = _host.Translate(_snap);
            Fill(row);
            UpdateWhere();
        }

        private void NextReview(int dir)
        {
            if (_review.Items.Count == 0) { _where.Text = "ไม่มีคำที่ต้องตรวจ"; return; }
            int i = _review.SelectedIndex + dir;
            if (i < 0) i = _review.Items.Count - 1;
            if (i >= _review.Items.Count) i = 0;
            _review.SelectedIndex = i;
            ShowReviewItem();
        }

        private void ShowReviewItem()
        {
            var entry = _review.SelectedItem as ReviewEntry;
            if (entry == null) return;
            for (int row = 0; row < _rows.Count; row++)
            {
                if (_rows[row] == null) continue;
                var line = Result.Pages[_rows[row][0]].Lines[_rows[row][1]];
                foreach (var s in line.Spans)
                    if (entry.Item.Start >= s.Start && entry.Item.Start < s.Start + Math.Max(1, s.Length))
                    {
                        _braille.Focus();
                        _braille.Select(_braille.GetFirstCharIndexFromLine(row) + s.Cell, Math.Max(1, s.Cells));
                        _braille.ScrollToCaret();
                        UpdateWhere();
                        return;
                    }
            }
        }
    }
}
